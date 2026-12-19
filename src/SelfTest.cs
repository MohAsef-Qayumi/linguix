// Linguix.exe --selftest <folder>
// Renders the windows to PNG files and checks OCR / speech recognition without touching the keyboard or mouse.

using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using D = System.Drawing;

namespace Linguix
{
    static class SelfTest
    {
        public static bool Running;
        static string dir;
        static readonly StringBuilder log = new StringBuilder();

        static void Log(string s) { log.AppendLine(s); File.WriteAllText(Path.Combine(dir, "selftest.txt"), log.ToString(), Encoding.UTF8); }

        static void Render(FrameworkElement el, string name)
        {
            var src = PresentationSource.FromVisual(el);
            double sx = src != null ? src.CompositionTarget.TransformToDevice.M11 : 1, sy = src != null ? src.CompositionTarget.TransformToDevice.M22 : 1;
            var rtb = new RenderTargetBitmap((int)(el.ActualWidth * sx), (int)(el.ActualHeight * sy), 96 * sx, 96 * sy, PixelFormats.Pbgra32);
            rtb.Render(el);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var f = File.Create(Path.Combine(dir, name))) enc.Save(f);
            Log("rendered " + name);
        }

        static void After(double seconds, Action a)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            t.Tick += delegate { t.Stop(); try { a(); } catch (Exception ex) { Log("ERROR " + ex); Application.Current.Shutdown(); } };
            t.Start();
        }

        public static async void Run(string folder)
        {
            Running = true;
            dir = folder;
            Directory.CreateDirectory(dir);
            Vocab.FilePath = Path.Combine(dir, "vocab.tsv");
            if (File.Exists(Vocab.FilePath)) File.Delete(Vocab.FilePath);

            // 1. OCR on generated text
            try
            {
                using (var bmp = new D.Bitmap(520, 46))
                {
                    using (var g = D.Graphics.FromImage(bmp))
                    {
                        g.Clear(D.Color.FromArgb(20, 20, 20));
                        g.TextRenderingHint = D.Text.TextRenderingHint.AntiAliasGridFit;
                        using (var f = new D.Font("Arial", 20))
                            g.DrawString("I was reluctant to leave the house.", f, D.Brushes.White, 8, 8);
                    }
                    Log("OCR: " + await Ocr.ReadAsync(bmp));
                }
            }
            catch (Exception ex) { Log("OCR ERROR " + ex.Message); }

            // 2. pronunciation coach, fed with a synthetic voice instead of the microphone
            try
            {
                var wav = Path.Combine(dir, "say.wav");
                using (var synth = new System.Speech.Synthesis.SpeechSynthesizer())
                {
                    synth.SetOutputToWaveFile(wav);
                    synth.Speak("I was reluctant to leave the house");
                }
                var r = await Coach.ListenAsync("I was reluctant to leave the house.", wav);
                Log("Practice: score=" + r.Score + " heard='" + r.Heard + "' err=" + r.Error);
                var r2 = await Coach.ListenAsync("She looked at him with suspicion.", wav);
                Log("Practice (wrong sentence): score=" + r2.Score + " heard='" + r2.Heard + "' err=" + r2.Error);
            }
            catch (Exception ex) { Log("PRACTICE ERROR " + ex.Message); }

            // 2b. both directions
            Log("es->en casa: " + Translator.Translate("casa", "es", true).Text);
            Log("fa->en: " + Translator.Translate("خانه", "fa", true).Text);
            Log("English typed in fa->en mode: " + Translator.Translate("house", "fa", true).Text);
            Log("en->Dari school / big: " + Translator.Translate("school", "fa-AF").Text + " / " + Translator.Translate("big", "fa-AF").Text +
                "   Iran: " + Translator.Translate("school", "fa").Text);
            Log("en->tr house: " + Translator.Translate("house", "tr").Text);

            // 2c. auto-detect
            foreach (var q in new[] { "reluctant", "casa", "gracias", "merhaba", "Ich bin sehr müde", "I was tired", "خانه", "زه ستړی یم", "pain", "hola amigo como estas", "bonjour mon ami" })
            {
                var r = Translator.Translate(q, "fa", false, true);
                Log("auto '" + q + "' -> " + r.Source + "→" + r.Target + " (" + Translator.LanguageName(r.Source) + "): " + r.Text + (r.Error != null ? " ERR " + r.Error : ""));
            }

            // 2d. offline dictionary + offline voice
            Translator.ForceOffline = true;
            foreach (var q in new[] { "house", "books", "went", "reluctantly", "opportunity", "tired", "\u062e\u0627\u0646\u0647", "\u06a9\u062a\u0627\u0628", "I was tired of waiting" })
            {
                var r = Translator.Translate(q, "fa", false, true);
                Log("OFFLINE '" + q + "' -> " + (r.Error ?? (r.Text + " | " + string.Join(" / ", r.DictLines) + " | /" + r.Phonetic + "/ | " + r.Note)));
            }
            Log("OFFLINE ps 'house' -> " + Translator.Translate("house", "ps").Text);
            Log("OFFLINE es 'house' -> " + Translator.Translate("house", "es").Text + " | " + Translator.Translate("house", "es").Note);
            var wi = Translator.LookupWord("reluctant");
            Log("OFFLINE word info: ipa=" + wi.Ipa + " examples=" + string.Join(" / ", wi.Examples) + " synonyms=" + string.Join(",", wi.Synonyms));
            foreach (var acc in new[] { "US", "UK" })
            {
                try
                {
                    var v = await Speaker.WindowsVoice("I was reluctant to leave the house", acc, false);
                    Log("OFFLINE voice " + acc + ": " + (v.Key != null ? new FileInfo(v.Key).Length + " bytes wav, " : "none, ") + v.Value);
                }
                catch (Exception ex) { Log("OFFLINE voice " + acc + " ERROR " + ex.Message); }
            }
            Translator.ForceOffline = false;

            // 3. word info
            var info = Translator.LookupWord("reluctant");
            Log("WordInfo: ipa=" + info.Ipa + " examples=" + info.Examples.Count + " synonyms=" + string.Join(",", info.Synonyms));

            // 4. popup with glass
            var popup = new PopupWindow(new Settings { AutoSave = false });
            Log(popup.DemoDirectionCheck());
            popup.DemoShow("reluctant", delegate
            {
                Render(popup, "popup.png");
                popup.Hide();

                // 5. review window
                Vocab.AddOrUpdate("reluctant", "بی میل، مخالف", "ɹɪˈlʌktənt", "unwilling and hesitant; disinclined.",
                                  "She was reluctant to lend him the money", "fa");
                var review = new ReviewWindow(new Settings());
                review.ShowActivated = false;
                review.Start();
                After(1.5, delegate
                {
                    Render(review, "review-front.png");
                    review.DemoReveal();
                    After(1, delegate
                    {
                        Render(review, "review-back.png");
                        review.Close();
                        Log("DONE");
                        Application.Current.Shutdown();
                    });
                });
            });
        }
    }
}
