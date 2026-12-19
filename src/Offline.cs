// Offline dictionary: linguix-dict.dat next to the app (built by tools/build-dict.py).
// Words are found by binary search straight from the file, so it costs almost no memory.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Linguix
{
    class OfflineEntry
    {
        public string IpaUs = "", IpaUk = "", Redirect = "";
        public List<KeyValuePair<string, string>> Definitions = new List<KeyValuePair<string, string>>(); // pos, text
        public List<string> Examples = new List<string>(), Synonyms = new List<string>();
        public List<KeyValuePair<string, string>> Persian = new List<KeyValuePair<string, string>>(), Pashto = new List<KeyValuePair<string, string>>();
    }

    static class OfflineDict
    {
        public static string FilePath = Path.Combine(Program.AppDir, "linguix-dict.dat");
        public static string Accent = "US";
        static Dictionary<string, KeyValuePair<int, long>> sections; // name -> (count, index offset)
        static readonly object gate = new object();

        public static bool Available { get { return File.Exists(FilePath); } }

        // ------------------------------------------------------------ file access
        static bool Open(out FileStream fs)
        {
            fs = null;
            if (!Available) return false;
            try
            {
                fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096);
                if (sections == null)
                {
                    var br = new BinaryReader(fs);
                    if (Encoding.ASCII.GetString(br.ReadBytes(4)) != "LXD1") { fs.Dispose(); fs = null; return false; }
                    int n = br.ReadInt32();
                    var s = new Dictionary<string, KeyValuePair<int, long>>();
                    for (int i = 0; i < n; i++)
                    {
                        var name = Encoding.ASCII.GetString(br.ReadBytes(br.ReadByte()));
                        int count = br.ReadInt32();
                        long idx = br.ReadInt64();
                        s[name] = new KeyValuePair<int, long>(count, idx);
                    }
                    sections = s;
                }
                return true;
            }
            catch { if (fs != null) fs.Dispose(); fs = null; return false; }
        }

        static string ReadKey(BinaryReader br, FileStream fs, long indexOffset, int i, out long dataPos)
        {
            fs.Position = indexOffset + 8L * i;
            fs.Position = br.ReadInt64();
            int kl = br.ReadUInt16();
            var key = Encoding.UTF8.GetString(br.ReadBytes(kl));
            dataPos = fs.Position;
            return key;
        }

        static string Find(string section, string key)
        {
            lock (gate)
            {
                FileStream fs;
                if (!Open(out fs)) return null;
                using (fs)
                {
                    KeyValuePair<int, long> sec;
                    if (!sections.TryGetValue(section, out sec)) return null;
                    var br = new BinaryReader(fs);
                    int lo = 0, hi = sec.Key - 1;
                    while (lo <= hi)
                    {
                        int mid = (lo + hi) / 2;
                        long dataPos;
                        int c = string.CompareOrdinal(ReadKey(br, fs, sec.Value, mid, out dataPos), key);
                        if (c == 0)
                        {
                            fs.Position = dataPos;
                            var data = br.ReadBytes(br.ReadInt32());
                            using (var z = new DeflateStream(new MemoryStream(data), CompressionMode.Decompress))
                            using (var r = new StreamReader(z, Encoding.UTF8))
                                return r.ReadToEnd();
                        }
                        if (c < 0) lo = mid + 1; else hi = mid - 1;
                    }
                }
            }
            return null;
        }

        // ------------------------------------------------------------ keys
        public static string NormalizeNative(string s)
        {
            s = s.Replace('ي', 'ی').Replace('ى', 'ی').Replace('ك', 'ک');
            s = Regex.Replace(s, "[ً-ٰٟـ‌‍‎‏]", "");
            return Regex.Replace(s, @"\s+", " ").Trim();
        }

        static string NormalizeEnglish(string s)
        {
            return Regex.Replace(s.Trim().ToLowerInvariant().Replace('’', '\''), @"\s+", " ").Trim(' ', '.', ',', '!', '?', ';', ':', '"');
        }

        static List<KeyValuePair<string, string>> Pairs(string field)
        {
            var list = new List<KeyValuePair<string, string>>();
            foreach (var item in field.Split(new[] { '\x1e' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int p = item.IndexOf('\x1d');
                list.Add(p < 0 ? new KeyValuePair<string, string>("", item) : new KeyValuePair<string, string>(item.Substring(0, p), item.Substring(p + 1)));
            }
            return list;
        }

        static List<string> Items(string field)
        {
            return new List<string>(field.Split(new[] { '\x1e' }, StringSplitOptions.RemoveEmptyEntries));
        }

        static OfflineEntry ParseEnglish(string data)
        {
            var f = data.Split('\x1f');
            if (f.Length < 8) return null;
            return new OfflineEntry
            {
                IpaUs = f[0], IpaUk = f[1], Definitions = Pairs(f[2]), Examples = Items(f[3]), Synonyms = Items(f[4]),
                Persian = Pairs(f[5]), Pashto = Pairs(f[6]), Redirect = f[7]
            };
        }

        // "houses" -> house, "went" -> go, "reluctantly" -> reluctant ...
        public static OfflineEntry FindEnglish(string text, out string word)
        {
            word = NormalizeEnglish(text);
            if (word.Length == 0) return null;
            var tried = new HashSet<string>();
            foreach (var cand in Candidates(word))
            {
                if (!tried.Add(cand)) continue;
                var data = Find("en", cand);
                if (data == null) continue;
                var e = ParseEnglish(data);
                if (e == null) continue;
                string found = cand;
                if (e.Redirect.Length > 0)
                {
                    // an irregular form such as "went": use its dictionary word ("go")
                    found = e.Redirect;
                    var target = Find("en", found);
                    if (target == null) continue;
                    e = ParseEnglish(target);
                }
                if (e != null && (e.Definitions.Count > 0 || e.Persian.Count > 0 || e.Pashto.Count > 0)) { word = found; return e; }
            }
            return null;
        }

        static IEnumerable<string> Candidates(string w)
        {
            yield return w;
            if (w.Contains(" ")) yield break;
            if (w.EndsWith("ies")) yield return w.Substring(0, w.Length - 3) + "y";
            if (w.EndsWith("ves")) { yield return w.Substring(0, w.Length - 3) + "f"; yield return w.Substring(0, w.Length - 3) + "fe"; }
            if (w.EndsWith("es")) yield return w.Substring(0, w.Length - 2);
            if (w.EndsWith("s") && !w.EndsWith("ss")) yield return w.Substring(0, w.Length - 1);
            if (w.EndsWith("ied")) yield return w.Substring(0, w.Length - 3) + "y";
            foreach (var suf in new[] { "ed", "ing", "er", "est" })
            {
                if (!w.EndsWith(suf) || w.Length <= suf.Length + 2) continue;
                var stem = w.Substring(0, w.Length - suf.Length);
                yield return stem;
                yield return stem + "e";
                if (stem.Length > 2 && stem[stem.Length - 1] == stem[stem.Length - 2]) yield return stem.Substring(0, stem.Length - 1); // stopped -> stop
            }
            if (w.EndsWith("ily")) yield return w.Substring(0, w.Length - 3) + "y";
            if (w.EndsWith("ly")) yield return w.Substring(0, w.Length - 2);
            if (w.EndsWith("ier")) yield return w.Substring(0, w.Length - 3) + "y";
            if (w.EndsWith("iest")) yield return w.Substring(0, w.Length - 4) + "y";
        }

        // ------------------------------------------------------------ used by the translator when there is no internet
        public static TranslationResult Translate(string text, string lang)
        {
            text = text.Trim();
            if (text.Length == 0 || text.Length > 60) return null;
            var r = new TranslationResult { Query = text, Offline = true };

            if (Translator.HasNonLatinLetters(text))
            {
                // Persian / Pashto word -> English
                var key = NormalizeNative(text);
                string sec = lang == "ps" ? "ps" : "fa", other = sec == "ps" ? "fa" : "ps";
                string data = Find(sec, key);
                if (data == null) { data = Find(other, key); sec = other; }
                if (data == null) return null;
                var f = data.Split('\x1f');
                var glosses = f.Length > 2 ? Pairs(f[2]) : new List<KeyValuePair<string, string>>();
                if (glosses.Count == 0) return null;
                r.Source = sec; r.Target = "en";
                r.Text = glosses[0].Value;
                foreach (var g in glosses) r.DictLines.Add(g.Key + ":  " + g.Value);
                if (f.Length > 1 && f[1].Length > 0) r.Phonetic = f[1]; // romanization, e.g. kitāb
                return r;
            }

            string word;
            var e = FindEnglish(text, out word);
            if (e == null) return null;
            r.Source = "en"; r.Target = lang;
            r.Phonetic = Accent == "UK" && e.IpaUk.Length > 0 ? e.IpaUk : e.IpaUs.Length > 0 ? e.IpaUs : e.IpaUk;
            var terms = lang == "fa" || lang == "fa-AF" ? e.Persian : lang == "ps" ? e.Pashto : new List<KeyValuePair<string, string>>();
            if (terms.Count > 0)
            {
                r.Text = terms[0].Value;
                // group by part of speech: "noun:  خانه، منزل"
                var order = new List<string>();
                var byPos = new Dictionary<string, List<string>>();
                foreach (var t in terms)
                {
                    if (!byPos.ContainsKey(t.Key)) { byPos[t.Key] = new List<string>(); order.Add(t.Key); }
                    byPos[t.Key].Add(t.Value);
                    if (!r.Terms.Contains(t.Value) && r.Terms.Count < 4) r.Terms.Add(t.Value);
                }
                foreach (var pos in order) r.DictLines.Add("‎" + pos + ":‎  " + string.Join("، ", byPos[pos]));
            }
            else
            {
                r.Target = "en"; // no offline translation into this language: show the English meaning instead
                r.Text = e.Definitions.Count > 0 ? e.Definitions[0].Value : word;
                r.Note = "No offline " + Translator.LanguageName(lang) + " for this word — showing the English meaning.";
            }
            foreach (var d in e.Definitions)
            {
                if (r.FirstDefinition.Length == 0) r.FirstDefinition = d.Value;
                r.Definitions.Add("(" + d.Key + ") " + d.Value);
            }
            if (word != NormalizeEnglish(text)) r.Note = (r.Note ?? "") + (r.Note != null ? "  " : "") + "Showing the dictionary form “" + word + "”.";
            return r;
        }

        public static WordInfo WordInfo(string text)
        {
            string word;
            var e = FindEnglish(text, out word);
            if (e == null) return null;
            var info = new WordInfo { Ipa = Accent == "UK" && e.IpaUk.Length > 0 ? e.IpaUk : e.IpaUs.Length > 0 ? e.IpaUs : e.IpaUk };
            info.Examples.AddRange(e.Examples);
            info.Synonyms.AddRange(e.Synonyms);
            return info;
        }
    }
}
