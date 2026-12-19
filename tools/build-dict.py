"""Builds Linguix's offline dictionary: linguix-dict.dat (next to the app).

Sources (free, open licences - see README):
  kaikki.org Persian + Pashto extracts of English Wiktionary   (CC BY-SA)  -> Persian/Pashto <-> English
  Open English WordNet 2024                                      (CC BY 4.0) -> definitions, examples, synonyms, IPA
  open-dict-data ipa-dict en_US / en_UK                          (MIT)       -> extra IPA

Usage:  python tools/build-dict.py <folder with the downloaded sources>
        expects: persian.jsonl pashto.jsonl wordnet.xml.gz ipa_us.txt ipa_uk.txt

File format (all integers little-endian):
  "LXD1"  int32 sectionCount
  per section: byte nameLen, name (ascii), int32 count, int64 indexOffset
  index:  count x int64 record offsets, records sorted by key (ordinal)
  record: uint16 keyBytes, key (utf-8), int32 dataBytes, data (raw deflate of utf-8 text)
  data:   fields separated by \\x1f, list items by \\x1e, "pos\\x1dtext" pairs inside items
"""
import collections
import gzip
import json
import os
import re
import struct
import sys
import xml.etree.ElementTree as ET
import zlib

FS, LS, PS = "\x1f", "\x1e", "\x1d"
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
WN_POS = {"n": "noun", "v": "verb", "a": "adjective", "s": "adjective", "r": "adverb"}

# Wiktionary sense tags that mean "not the everyday word"
OLD_TAGS = {"archaic", "obsolete", "historical", "literary", "dated", "rare", "poetic", "Classical-Persian",
            "dialectal", "Tajik", "Early-New-Persian", "Middle-Persian", "Judeo-Persian", "nonstandard", "uncommon"}
SOFT_TAGS = {"colloquial", "informal", "slang", "vulgar", "figuratively"}
KEEP_REGIONS = {"Iran", "Dari", "Afghanistan"}


def norm_fa(s):
    """Persian/Pashto lookup key: unify Arabic letter variants, drop vowel marks, tatweel and half-spaces."""
    s = s.replace("ي", "ی").replace("ى", "ی").replace("ك", "ک")
    s = re.sub("[ً-ٰٟـ‌‍‎‏]", "", s)
    return re.sub(r"\s+", " ", s).strip()


def norm_en(s):
    return re.sub(r"\s+", " ", s.strip().lower().replace("’", "'"))


def good_en_key(k):
    return 0 < len(k) <= 40 and len(k.split()) <= 4 and re.match(r"^[a-z][a-z' .-]*$", k) is not None


# ---------------------------------------------------------------- Wiktionary (Persian / Pashto)
def load_wiktionary(path, script_re):
    native = {}                                  # key -> [word, romanization, [(pos, gloss)]]
    to_en = collections.defaultdict(list)        # english key -> [(score, pos, word)]
    for line in open(path, encoding="utf-8"):
        e = json.loads(line)
        word = e.get("word", "")
        pos = e.get("pos", "")
        if not re.search(script_re, word) or pos in ("name", "suffix", "prefix", "character", "symbol", "infix", "affix"):
            continue
        roman = next((f["form"] for f in e.get("forms", []) if "romanization" in f.get("tags", [])), "")
        sounds = len(e.get("sounds", []))
        # everyday words have rich pages (inflection tables, derived words, borrowings into other languages)
        richness = len(e.get("descendants", [])) + len(e.get("derived", [])) + len(e.get("related", [])) + min(len(e.get("forms", [])), 40) / 4.0
        common_bonus = min(4.0, richness * 0.25)
        key = norm_fa(word)
        # a second entry for the same spelling (e.g. سفر "book" after سفر "travel") is the less common meaning
        homograph = 3 if key in native else 0
        rec = native.setdefault(key, [word, roman, []])
        if not rec[1] and roman:
            rec[1] = roman

        real, forms = [], []
        for si, s in enumerate(e.get("senses", [])):
            glosses = s.get("glosses") or []
            if not glosses:
                continue
            g = glosses[-1] if len(glosses) > 1 and "form-of" not in s.get("tags", []) else glosses[0]
            (forms if ("form_of" in s or "alt_of" in s) else real).append((pos, g))
            if "form_of" in s or "alt_of" in s:
                continue
            tags = set(s.get("tags", []) + s.get("raw_tags", []))
            penalty = homograph
            if tags & OLD_TAGS:
                penalty += 6
            if tags & SOFT_TAGS:
                penalty += 2
            if any(t[:1].isupper() and t not in KEEP_REGIONS for t in tags):  # a local dialect (Isfahan, Kazerun...)
                penalty += 6
            clean = re.sub(r"\([^)]*\)", "", g)
            parts = [p for p in re.split(r"[;,]", clean) if p.strip()]
            for pi, part in enumerate(parts):
                k = norm_en(part)
                k = re.sub(r"^(to|a|an|the) ", "", k)
                if not good_en_key(k):
                    continue
                score = si * 2 + pi * 1.5 + penalty + max(0, 8 - sounds) * 0.5 - (2 if len(parts) == 1 else 0) - common_bonus
                to_en[k].append((score, pos, word))
        for item in real + forms:
            if len(rec[2]) < 6 and item not in rec[2]:
                rec[2].append(item)

    best = {}
    for k, cands in to_en.items():
        seen, out = set(), []
        for score, pos, word in sorted(cands):
            if word in seen:
                continue
            seen.add(word)
            out.append((pos, word))
            if len(out) == 6:
                break
        best[k] = out
    return native, best


# ---------------------------------------------------------------- WordNet
def load_wordnet(path):
    root = ET.parse(gzip.open(path)).getroot()
    lex = root.find("Lexicon")
    synsets = {}
    members = collections.defaultdict(list)
    for ss in lex.iter("Synset"):
        d = ss.find("Definition")
        synsets[ss.get("id")] = (WN_POS.get(ss.get("partOfSpeech"), ""), d.text if d is not None else "",
                                 [x.text for x in ss.findall("Example") if x.text])

    entries = collections.OrderedDict()   # lemma -> list of (pos, [synset ids])
    ipa = {}
    forms = {}
    for le in lex.iter("LexicalEntry"):
        lemma = le.find("Lemma")
        w = lemma.get("writtenForm")
        for sense in le.findall("Sense"):
            members[sense.get("synset")].append(w)
        if not w or w[:1].isupper():
            continue
        k = norm_en(w)
        if not good_en_key(k):
            continue
        sids = [s.get("synset") for s in le.findall("Sense")]
        entries.setdefault(k, []).append((WN_POS.get(lemma.get("partOfSpeech"), ""), sids))
        for p in lemma.findall("Pronunciation"):
            var = p.get("variety") or "US"
            ipa.setdefault((k, "GB" if var == "GB" else "US"), p.text)
        for f in le.findall("Form"):
            fk = norm_en(f.get("writtenForm", ""))
            if good_en_key(fk):
                forms.setdefault(fk, k)
    return entries, synsets, members, ipa, forms


def load_ipa(path):
    out = {}
    for line in open(path, encoding="utf-8"):
        if "\t" not in line:
            continue
        w, p = line.rstrip("\n").split("\t", 1)
        out.setdefault(norm_en(w), p.split(",")[0].strip().strip("/"))
    return out


# ---------------------------------------------------------------- writer
def pack(text):
    c = zlib.compressobj(9, zlib.DEFLATED, -15)
    return c.compress(text.encode("utf-8")) + c.flush()


def write(path, sections):
    with open(path, "wb") as f:
        f.write(b"LXD1" + struct.pack("<i", len(sections)))
        table_pos = f.tell()
        for name, recs in sections:
            f.write(struct.pack("<B", len(name)) + name.encode() + struct.pack("<iq", len(recs), 0))
        index_offsets = []
        for name, recs in sections:
            offsets = []
            for key in sorted(recs):
                offsets.append(f.tell())
                kb = key.encode("utf-8")
                data = pack(recs[key])
                f.write(struct.pack("<H", len(kb)) + kb + struct.pack("<i", len(data)) + data)
            index_offsets.append(f.tell())
            f.write(struct.pack("<%dq" % len(offsets), *offsets))
        f.seek(table_pos)
        for (name, recs), idx in zip(sections, index_offsets):
            f.write(struct.pack("<B", len(name)) + name.encode() + struct.pack("<iq", len(recs), idx))


def main():
    src = sys.argv[1]
    print("reading Wiktionary Persian...")
    fa_native, en_fa = load_wiktionary(os.path.join(src, "persian.jsonl"), "[؀-ۿ]")
    print("reading Wiktionary Pashto...")
    ps_native, en_ps = load_wiktionary(os.path.join(src, "pashto.jsonl"), "[؀-ۿ]")
    print("reading WordNet...")
    entries, synsets, members, wn_ipa, forms = load_wordnet(os.path.join(src, "wordnet.xml.gz"))
    ipa_us, ipa_uk = load_ipa(os.path.join(src, "ipa_us.txt")), load_ipa(os.path.join(src, "ipa_uk.txt"))

    en = {}
    keys = set(entries) | set(en_fa) | set(en_ps)
    for k in keys:
        defs, examples, syns = [], [], []
        groups = sorted(entries.get(k, []), key=lambda g: -len(g[1]))   # the part of speech with most senses first
        rank = 0
        while len(defs) < 4 and any(rank < len(g[1]) for g in groups):
            for pos, sids in groups:
                if rank < len(sids) and len(defs) < 4:
                    spos, d, exs = synsets.get(sids[rank], ("", "", []))
                    if d:
                        defs.append(pos + PS + d)
                    for x in exs:
                        if len(examples) < 3 and re.search(r"\b" + re.escape(k.split()[0][:max(3, len(k) - 2)]), x, re.I):
                            examples.append(x)
                    if rank < 3:
                        for m in members.get(sids[rank], []):
                            m2 = m.replace("_", " ")
                            if norm_en(m2) != k and m2 not in syns and len(syns) < 8:
                                syns.append(m2)
            rank += 1
        us = wn_ipa.get((k, "US")) or ipa_us.get(k, "")
        uk = wn_ipa.get((k, "GB")) or ipa_uk.get(k, "")
        fa = LS.join(p + PS + w for p, w in en_fa.get(k, []))
        ps = LS.join(p + PS + w for p, w in en_ps.get(k, []))
        en[k] = FS.join([us, uk, LS.join(defs), LS.join(examples), LS.join(syns), fa, ps, ""])

    # irregular forms ("went", "mice") point to their dictionary word
    for f, lemma in forms.items():
        if f not in en:
            en[f] = FS.join(["", "", "", "", "", "", "", lemma])

    def native_section(native):
        return {k: FS.join([w, roman, LS.join(p + PS + g for p, g in gl)]) for k, (w, roman, gl) in native.items() if gl}

    out = os.path.join(ROOT, "linguix-dict.dat")
    write(out, [("en", en), ("fa", native_section(fa_native)), ("ps", native_section(ps_native))])
    print("English words: %d (with Persian: %d, Pashto: %d)  Persian words: %d  Pashto words: %d" %
          (len(en), len(en_fa), len(en_ps), len(fa_native), len(ps_native)))
    print("written %s  (%.1f MB)" % (out, os.path.getsize(out) / 1048576.0))


if __name__ == "__main__":
    main()
