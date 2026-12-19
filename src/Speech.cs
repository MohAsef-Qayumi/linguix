// Speaking (natural Google voices, Windows voice offline) and listening (pronunciation practice).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Speech.Recognition;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media;

namespace Linguix
{
    static class Speaker
    {
        static MediaPlayer player;
        static readonly Queue<string> queue = new Queue<string>();
        static int speakId;
        public static readonly string AudioDir = Path.Combine(Path.GetTempPath(), "Linguix");

        // must be called on the UI thread; status receives short messages for the user
        public static async void Speak(string text, string accent, bool slow, Action<string> status)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return;
            int id = ++speakId;
            if (player != null) player.Stop();
            queue.Clear();
            status("Loading pronunciation…");
            string lang = accent == "UK" ? "en-GB" : "en";
            List<string> files;
            try { files = await Task.Factory.StartNew(() => Download(text, lang, slow)); }
            catch { files = null; }
            if (id != speakId) return;
            status(null);
            if (files == null || files.Count == 0)
            {
                // no internet: the Windows voices (newer "OneCore" ones first, then the classic ones)
                KeyValuePair<string, string> local;
                try { local = await WindowsVoice(text, accent, slow); }
                catch { local = new KeyValuePair<string, string>(null, null); }
                if (id != speakId) return;
                if (local.Key == null) { SpeakOffline(text, accent, slow, status); return; }
                files = new List<string> { local.Key };
                status(local.Value);
            }
            if (player == null)
            {
                player = new MediaPlayer();
                player.MediaEnded += delegate { PlayNext(); };
                player.MediaFailed += delegate { PlayNext(); };
            }
            foreach (var f in files) queue.Enqueue(f);
            PlayNext();
        }

        static void PlayNext()
        {
            if (queue.Count == 0) return;
            player.Open(new Uri(queue.Dequeue()));
            player.Play();
        }

        static List<string> Download(string text, string lang, bool slow)
        {
            if (Translator.ForceOffline) throw new WebException("offline (self-test)");
            Directory.CreateDirectory(AudioDir);
            var files = new List<string>();
            foreach (var chunk in Split(text, 180))
            {
                string name;
                using (var md5 = System.Security.Cryptography.MD5.Create())
                    name = BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(lang + (slow ? "s" : "n") + chunk))).Replace("-", "");
                var path = Path.Combine(AudioDir, name + ".mp3");
                if (!File.Exists(path))
                {
                    string url = "https://translate.google.com/translate_tts?ie=UTF-8&client=tw-ob&tl=" + lang +
                                 "&ttsspeed=" + (slow ? "0.3" : "1") + "&q=" + Uri.EscapeDataString(chunk);
                    using (var wc = new WebClient())
                    {
                        wc.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0";
                        File.WriteAllBytes(path, wc.DownloadData(url));
                    }
                }
                files.Add(path);
            }
            return files;
        }

        // the speech service accepts ~200 characters at a time: split at sentence ends, commas, then spaces
        public static List<string> Split(string text, int max)
        {
            var parts = new List<string>();
            text = text.Trim();
            while (text.Length > max)
            {
                int cut = -1;
                foreach (var seps in new[] { ".!?;", ",:", " " })
                {
                    for (int i = max; i > max / 3; i--)
                        if (seps.IndexOf(text[i - 1]) >= 0) { cut = i; break; }
                    if (cut > 0) break;
                }
                if (cut <= 0) cut = max;
                parts.Add(text.Substring(0, cut).Trim());
                text = text.Substring(cut).Trim();
            }
            if (text.Length > 0) parts.Add(text);
            return parts;
        }

        // Speaks with the voices built into Windows and returns (wav file, message for the user).
        public static async Task<KeyValuePair<string, string>> WindowsVoice(string text, string accent, bool slow)
        {
            string want = accent == "UK" ? "en-GB" : "en-US";
            var preferred = new[] { "Aria", "Jenny", "Guy", "Sonia", "Libby", "Ryan", "Mark", "George", "Hazel", "Susan", "Zira", "David" };
            Windows.Media.SpeechSynthesis.VoiceInformation voice = null, fallback = null;
            int best = int.MaxValue;
            foreach (var v in Windows.Media.SpeechSynthesis.SpeechSynthesizer.AllVoices)
            {
                if (!v.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase)) continue;
                int rank = Array.FindIndex(preferred, n => v.DisplayName.Contains(n));
                if (rank < 0) rank = preferred.Length;
                if (string.Equals(v.Language, want, StringComparison.OrdinalIgnoreCase))
                {
                    if (rank < best) { best = rank; voice = v; }
                }
                else if (fallback == null || v.Language.Equals("en-US", StringComparison.OrdinalIgnoreCase)) fallback = v;
            }
            string note = "Offline \u2014 Windows voice";
            if (voice == null)
            {
                if (fallback == null) return new KeyValuePair<string, string>(null, null);
                voice = fallback;
                if (accent == "UK")
                    note = "Offline \u2014 no British voice installed, using " + voice.DisplayName.Replace("Microsoft ", "") +
                           ". Add one: Settings \u203A Time & language \u203A Speech \u203A Add voices \u203A English (United Kingdom).";
            }
            if (note.Length < 40) note += " (" + voice.DisplayName.Replace("Microsoft ", "") + ")";

            using (var synth = new Windows.Media.SpeechSynthesis.SpeechSynthesizer())
            {
                synth.Voice = voice;
                synth.Options.SpeakingRate = slow ? 0.6 : 1.0;
                using (var stream = await Ocr.AsTask(synth.SynthesizeTextToStreamAsync(text)))
                {
                    uint size = (uint)stream.Size;
                    var bytes = new byte[size];
                    using (var reader = new Windows.Storage.Streams.DataReader(stream.GetInputStreamAt(0)))
                    {
                        await Ocr.AsTask<uint>(reader.LoadAsync(size));
                        reader.ReadBytes(bytes);
                    }
                    Directory.CreateDirectory(AudioDir);
                    var path = Path.Combine(AudioDir, "offline-" + Guid.NewGuid().ToString("N") + ".wav");
                    File.WriteAllBytes(path, bytes);
                    return new KeyValuePair<string, string>(path, note);
                }
            }
        }

        static void SpeakOffline(string text, string accent, bool slow, Action<string> status)
        {
            try
            {
                var synth = new System.Speech.Synthesis.SpeechSynthesizer();
                synth.Rate = slow ? -4 : 0;
                try
                {
                    synth.SelectVoiceByHints(System.Speech.Synthesis.VoiceGender.NotSet, System.Speech.Synthesis.VoiceAge.NotSet, 0,
                        new CultureInfo(accent == "UK" ? "en-GB" : "en-US"));
                }
                catch { }
                synth.SpeakCompleted += delegate { synth.Dispose(); };
                synth.SpeakAsync(text);
                status("Offline — using the Windows voice");
            }
            catch { status("Could not play pronunciation (no internet and no Windows voice)."); }
        }
    }

    class PracticeResult
    {
        public string Heard = "";
        public int Score;                       // 0-100
        public List<KeyValuePair<string, bool>> Words = new List<KeyValuePair<string, bool>>(); // target word, said well?
        public string Error;
    }

    // Listens to the microphone and checks how close you were to the target text.
    // It uses the Windows English speech recognizer, so treat the score as a helpful guide, not an exam grade.
    static class Coach
    {
        public static string Normalize(string s)
        {
            s = Regex.Replace(s.ToLowerInvariant().Replace('’', '\''), @"[^a-z0-9' ]", " ");
            return Regex.Replace(s, @"\s+", " ").Trim();
        }

        // wavFile is only used by the self-test; normally the default microphone is used
        public static Task<PracticeResult> ListenAsync(string target, string wavFile = null)
        {
            return Task.Factory.StartNew(() => Listen(target, wavFile));
        }

        static PracticeResult Listen(string targetText, string wavFile)
        {
            var r = new PracticeResult();
            var target = Normalize(targetText);
            var targetWords = target.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (targetWords.Length == 0) { r.Error = "Nothing to practise."; return r; }
            if (targetWords.Length > 30) { r.Error = "Too long to practise at once — try one sentence."; return r; }

            try
            {
                using (var engine = new SpeechRecognitionEngine(new CultureInfo("en-US")))
                {
                    try { if (wavFile != null) engine.SetInputToWaveFile(wavFile); else engine.SetInputToDefaultAudioDevice(); }
                    catch
                    {
                        r.Error = "No microphone found. Plug one in, or allow desktop apps to use the microphone in Windows Settings › Privacy.";
                        return r;
                    }
                    var exact = new Grammar(new GrammarBuilder(target)) { Name = "target", Weight = 1f };
                    var free = new DictationGrammar { Name = "free", Weight = 0.6f };
                    engine.LoadGrammar(exact);
                    engine.LoadGrammar(free);
                    engine.InitialSilenceTimeout = TimeSpan.FromSeconds(6);
                    engine.BabbleTimeout = TimeSpan.FromSeconds(8);
                    engine.EndSilenceTimeout = TimeSpan.FromSeconds(0.8);

                    var res = engine.Recognize(TimeSpan.FromSeconds(12));
                    if (res == null) { r.Error = "I didn't hear anything. Speak a little louder, or check your microphone."; return r; }
                    r.Heard = res.Text;

                    if (res.Grammar != null && res.Grammar.Name == "target")
                    {
                        // matched the expected words: grade each word by how sure the recognizer was
                        double sum = 0;
                        for (int i = 0; i < res.Words.Count && i < targetWords.Length; i++)
                        {
                            float c = res.Words[i].Confidence;
                            sum += c;
                            r.Words.Add(new KeyValuePair<string, bool>(targetWords[i], c >= 0.45f));
                        }
                        double avg = res.Words.Count > 0 ? sum / res.Words.Count : res.Confidence;
                        r.Score = (int)Math.Round(Math.Min(1.0, Math.Max(0, (avg - 0.2) / 0.7)) * 100);
                    }
                    else
                    {
                        // heard something else: show which target words were missed
                        var heard = new HashSet<string>(Normalize(res.Text).Split(' '));
                        int ok = 0;
                        foreach (var w in targetWords)
                        {
                            bool good = heard.Contains(w);
                            if (good) ok++;
                            r.Words.Add(new KeyValuePair<string, bool>(w, good));
                        }
                        r.Score = (int)Math.Round(55.0 * ok / targetWords.Length);
                    }
                }
            }
            catch (Exception ex)
            {
                r.Error = "Speech recognition is not available: " + ex.Message;
            }
            return r;
        }
    }
}
