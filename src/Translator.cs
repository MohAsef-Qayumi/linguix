// Online lookups: Google translation, Wiktionary (IPA, examples, synonyms) and Tatoeba example sentences.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Linguix
{
    class TranslationResult
    {
        public string Query = "";
        public string Text = "";
        public string Source = "";
        public string Target = "";
        public string Phonetic = "";   // pronunciation spelling of the English text
        public List<string> DictLines = new List<string>();
        public List<string> Terms = new List<string>();     // main alternative translations of a word
        public List<string> Definitions = new List<string>();
        public string FirstDefinition = "";
        public string Error;
        public bool Detected;          // language was found by auto-detect
        public bool NetworkError;      // the online service could not be reached
        public int HttpStatus;         // error code the service answered with, 0 = no answer
        public bool Offline;           // answered from the built-in offline dictionary
        public string Note;            // extra line for the status bar
        public bool IsDictionaryWord { get { return DictLines.Count > 0 || Definitions.Count > 0; } }
    }

    class WordInfo
    {
        public string Ipa = "";
        public List<string> Examples = new List<string>();
        public List<string> Synonyms = new List<string>();
    }

    static class Translator
    {
        static readonly Dictionary<string, TranslationResult> cache = new Dictionary<string, TranslationResult>();
        static readonly Dictionary<string, WordInfo> wordCache = new Dictionary<string, WordInfo>();

        static readonly HashSet<string> NonLatinLangs = new HashSet<string> {
            "fa", "fa-AF", "ps", "ur", "ar", "hi", "ru", "tg", "zh-CN", "ja", "ko", "bn", "he", "el", "uk", "th" };

        public static bool HasNonLatinLetters(string s)
        {
            foreach (char c in s) if (char.IsLetter(c) && c > 0x024F) return true;
            return false;
        }

        public static bool IsSingleEnglishWord(string s)
        {
            return Regex.IsMatch(s.Trim(), @"^[A-Za-z][A-Za-z'\-]{0,40}$");
        }

        public static bool ForceOffline; // self-test only: behave as if there were no internet

        static string Download(string url)
        {
            if (ForceOffline) throw new WebException("offline (self-test)");
            using (var wc = new WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                wc.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0 Linguix";
                return wc.DownloadString(url);
            }
        }

        // Latin-alphabet languages to try when a single word can't be identified (e.g. "casa", "gracias")
        static readonly string[] LatinCandidates = { "es", "fr", "de", "it", "pt", "tr", "nl", "id", "uz", "pl", "sv" };

        public static TranslationResult Translate(string text, string target, bool toEnglish = false, bool auto = false)
        {
            var r = TranslateOnline(text, target, toEnglish, auto);
            if (!r.NetworkError) return r;
            // no internet: use the built-in dictionary (single words and short phrases)
            var offline = OfflineDict.Translate(text, target);
            if (offline != null) return offline;
            r.Error = ConnectionError(r.HttpStatus, OfflineDict.Available);
            return r;
        }

        // httpStatus: 0 = no answer at all; otherwise the service answered with an error (429 = too many requests)
        public static string ConnectionError(int httpStatus, bool hasDictionary)
        {
            string problem = httpStatus == 0 ? "No internet."
                           : httpStatus == 429 ? "The translation service is limiting requests. Try again later."
                           : "The translation service returned an error (" + httpStatus + ").";
            return problem + (hasDictionary ? " Offline, Linguix knows single words and short phrases \u2014 try one word." : "");
        }

        static TranslationResult TranslateOnline(string text, string target, bool toEnglish, bool auto)
        {
            bool nonLatin = HasNonLatinLetters(text);
            if (auto) return Detect(text, target, nonLatin);

            // English text -> target language; text already in another script -> English.
            // toEnglish: the chosen language -> English (needed for Latin-script languages like Spanish or Turkish).
            bool reverse = toEnglish ? !(NonLatinLangs.Contains(target) && !nonLatin) // English typed while in "Persian -> English": translate it the other way
                                     : nonLatin;
            string sl = reverse ? (toEnglish ? target : "auto") : "en";
            string tl = reverse ? "en" : target;
            return Fetch(text, sl, tl);
        }

        // Auto-detect: English -> the chosen language, anything else -> English.
        static TranslationResult Detect(string text, string target, bool nonLatin)
        {
            TranslationResult r;
            if (nonLatin) r = Fetch(text, "auto", "en");
            else if (!IsSingleEnglishWord(text))
            {
                // sentences: Google's detection is reliable
                var guess = Fetch(text, "auto", "en");
                r = guess.Error != null || guess.Source != "en" ? guess : Fetch(text, "en", target);
            }
            else
            {
                // single words: detection often fails ("reluctant" looks Latin), so ask the English dictionary first
                var asEnglish = Fetch(text, "en", target);
                if (asEnglish.Error != null || asEnglish.IsDictionaryWord) return asEnglish;
                var guess = Fetch(text, "auto", "en");
                if (guess.Error == null && guess.Source != "en" && Changed(text, guess.Text)) r = guess;
                else
                {
                    r = null;
                    var order = new List<string>();
                    if (!NonLatinLangs.Contains(target)) order.Add(target);
                    foreach (var c in LatinCandidates) if (!order.Contains(c)) order.Add(c);
                    foreach (var lang in order)
                    {
                        var t = Fetch(text, lang, "en");
                        if (t.Error == null && t.IsDictionaryWord && Changed(text, t.Text)) { r = t; break; }
                    }
                    if (r == null) return asEnglish; // a name or unknown word: treat it as English
                }
            }
            if (r.Target == "en") r.Detected = true;
            return r;
        }

        static bool Changed(string a, string b)
        {
            return !string.Equals(a.Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        public static string LanguageName(string code)
        {
            if (string.IsNullOrEmpty(code) || code == "auto") return "";
            try
            {
                var name = new System.Globalization.CultureInfo(code).EnglishName;
                int p = name.IndexOf(" (");
                return p > 0 ? name.Substring(0, p) : name;
            }
            catch { return code.ToUpperInvariant(); }
        }

        static TranslationResult Fetch(string text, string sl, string tl)
        {
            string key = sl + "|" + tl + "|" + text;
            lock (cache) { if (cache.ContainsKey(key)) return Copy(cache[key]); }

            var r = new TranslationResult { Query = text, Source = sl, Target = tl };
            try
            {
                string json = Download("https://translate.googleapis.com/translate_a/single?client=gtx&sl=" + sl + "&tl=" + tl +
                                       "&hl=en&dt=t&dt=bd&dt=md&dt=rm&dj=1&q=" + Uri.EscapeDataString(text));
                var root = new JavaScriptSerializer().DeserializeObject(json);

                var sb = new StringBuilder();
                foreach (var s in Items(Get(root, "sentences")))
                {
                    var t = Get(s, "trans") as string;
                    if (t != null) sb.Append(t);
                    var ipa = Get(s, "src_translit") as string;
                    if (ipa != null && sl == "en") r.Phonetic = ipa;
                }
                r.Text = sb.ToString().Trim();
                var src = Get(root, "src") as string;
                if (src != null) r.Source = src;

                foreach (var d in Items(Get(root, "dict")))
                {
                    var terms = new List<string>();
                    foreach (var t in Items(Get(d, "terms"))) { terms.Add(t as string); if (terms.Count == 6) break; }
                    foreach (var t in terms) if (r.Terms.Count < 4 && !r.Terms.Contains(t)) r.Terms.Add(t);
                    if (terms.Count > 0) r.DictLines.Add("‎" + Get(d, "pos") + ":‎  " + string.Join("، ", terms));
                }
                foreach (var d in Items(Get(root, "definitions")))
                {
                    foreach (var e in Items(Get(d, "entry")))
                    {
                        var gloss = Get(e, "gloss") as string;
                        if (gloss == null || r.Definitions.Count >= 4) continue;
                        if (r.FirstDefinition.Length == 0) r.FirstDefinition = gloss;
                        r.Definitions.Add("(" + Get(d, "pos") + ") " + gloss);
                    }
                }
                lock (cache) { if (cache.Count > 300) cache.Clear(); cache[key] = r; }
                r = Copy(r);
            }
            catch (WebException ex)
            {
                var http = ex.Response as HttpWebResponse;
                if (http != null) { r.HttpStatus = (int)http.StatusCode; http.Close(); }
                r.Error = ConnectionError(r.HttpStatus, false);
                r.NetworkError = true;
            }
            catch (Exception ex)
            {
                r.Error = "Translation failed: " + ex.Message;
            }
            return r;
        }

        // results are cached; callers get their own copy so flags like Detected don't leak between lookups
        static TranslationResult Copy(TranslationResult r)
        {
            return new TranslationResult
            {
                Query = r.Query, Text = r.Text, Source = r.Source, Target = r.Target, Phonetic = r.Phonetic,
                DictLines = r.DictLines, Terms = r.Terms, Definitions = r.Definitions, FirstDefinition = r.FirstDefinition, Error = r.Error, NetworkError = r.NetworkError
            };
        }

        // Real IPA, example sentences and synonyms for one English word.
        public static WordInfo LookupWord(string word)
        {
            word = word.Trim().ToLowerInvariant();
            lock (wordCache) { if (wordCache.ContainsKey(word)) return wordCache[word]; }
            var info = new WordInfo();
            bool online = false;

            try // Wiktionary-based free dictionary
            {
                var root = new JavaScriptSerializer().DeserializeObject(
                    Download("https://api.dictionaryapi.dev/api/v2/entries/en/" + Uri.EscapeDataString(word)));
                online = true;
                foreach (var entry in Items(root))
                {
                    var ipa = Get(entry, "phonetic") as string;
                    if (info.Ipa.Length == 0 && !string.IsNullOrEmpty(ipa)) info.Ipa = ipa.Trim('/', ' ');
                    foreach (var p in Items(Get(entry, "phonetics")))
                    {
                        var t = Get(p, "text") as string;
                        if (info.Ipa.Length == 0 && !string.IsNullOrEmpty(t)) info.Ipa = t.Trim('/', ' ');
                    }
                    foreach (var meaning in Items(Get(entry, "meanings")))
                    {
                        foreach (var def in Items(Get(meaning, "definitions")))
                        {
                            var ex = Get(def, "example") as string;
                            if (!string.IsNullOrEmpty(ex) && info.Examples.Count < 3 && !info.Examples.Contains(ex)) info.Examples.Add(ex);
                        }
                        foreach (var syn in Items(Get(meaning, "synonyms")))
                        {
                            var s = syn as string;
                            if (s != null && info.Synonyms.Count < 6 && !info.Synonyms.Contains(s)) info.Synonyms.Add(s);
                        }
                    }
                }
            }
            catch { }

            if (info.Examples.Count < 3)
            {
                try // Tatoeba: real sentences written by people
                {
                    var root = new JavaScriptSerializer().DeserializeObject(
                        Download("https://api.tatoeba.org/unstable/sentences?lang=eng&q=" + Uri.EscapeDataString(word) +
                                 "&limit=20&sort=random&word_count=6-16"));
                    online = true;
                    var exact = new List<string>();
                    var related = new List<string>();
                    foreach (var s in Items(Get(root, "data")))
                    {
                        var t = Get(s, "text") as string;
                        if (t == null) continue;
                        // the exact word first ("reluctant"), other forms ("reluctantly") after
                        if (Regex.IsMatch(t, @"\b" + Regex.Escape(word) + @"\b", RegexOptions.IgnoreCase)) exact.Add(t);
                        else if (Regex.IsMatch(t, @"\b" + Regex.Escape(word), RegexOptions.IgnoreCase)) related.Add(t);
                    }
                    exact.AddRange(related);
                    foreach (var c in exact)
                    {
                        if (info.Examples.Count >= 3) break;
                        if (!info.Examples.Contains(c)) info.Examples.Add(c);
                    }
                }
                catch { }
            }

            // a word the online dictionary doesn't know (404) still counts as "online"; a dead connection doesn't
            if (!online || (info.Ipa.Length == 0 && info.Examples.Count == 0 && info.Synonyms.Count == 0))
            {
                var off = OfflineDict.WordInfo(word);
                if (off != null)
                {
                    if (info.Ipa.Length == 0) info.Ipa = off.Ipa;
                    foreach (var x in off.Examples) if (info.Examples.Count < 3 && !info.Examples.Contains(x)) info.Examples.Add(x);
                    foreach (var x in off.Synonyms) if (info.Synonyms.Count < 6 && !info.Synonyms.Contains(x)) info.Synonyms.Add(x);
                }
                if (!online) return info; // don't cache: next time the internet may be back
            }
            lock (wordCache) { if (wordCache.Count > 300) wordCache.Clear(); wordCache[word] = info; }
            return info;
        }

        static object Get(object o, string key)
        {
            var d = o as IDictionary<string, object>;
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }

        static IEnumerable Items(object o)
        {
            var e = o as IEnumerable;
            if (e == null || o is string) return new object[0];
            return e;
        }
    }
}
