// Vocabulary notebook (vocab.tsv next to the app) and a spaced-repetition flashcard review.
// Words you get right come back after longer and longer gaps (1, 3, 7, 14, 30... days);
// words you forget come back in 10 minutes.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Linguix
{
    class VocabEntry
    {
        public string Word = "", Translation = "", Ipa = "", Definition = "", Example = "", Lang = "";
        public int Box, Lookups = 1;
        public DateTime Due = DateTime.Now, Added = DateTime.Now;
    }

    static class Vocab
    {
        static readonly int[] IntervalDays = { 0, 1, 3, 7, 14, 30, 60, 120, 240 };
        static List<VocabEntry> entries;
        public static string FilePath = Path.Combine(Program.AppDir, "vocab.tsv");
        public static event Action Changed;

        public static List<VocabEntry> All { get { Load(); return entries; } }

        static void Load()
        {
            if (entries != null) return;
            entries = new List<VocabEntry>();
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8).Skip(1))
                {
                    var c = line.Split('\t');
                    if (c.Length < 10 || c[0].Length == 0) continue;
                    var e = new VocabEntry { Word = c[0], Translation = c[1], Ipa = c[2], Definition = c[3], Example = c[4], Lang = c[5] };
                    int.TryParse(c[6], out e.Box);
                    DateTime.TryParse(c[7], CultureInfo.InvariantCulture, DateTimeStyles.None, out e.Due);
                    DateTime.TryParse(c[8], CultureInfo.InvariantCulture, DateTimeStyles.None, out e.Added);
                    int.TryParse(c[9], out e.Lookups);
                    entries.Add(e);
                }
            }
            catch { }
        }

        static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim(); }

        public static void Save()
        {
            Load();
            try
            {
                var sb = new StringBuilder("word\ttranslation\tipa\tdefinition\texample\tlang\tbox\tdue\tadded\tlookups\r\n");
                foreach (var e in entries)
                    sb.Append(Clean(e.Word)).Append('\t').Append(Clean(e.Translation)).Append('\t').Append(Clean(e.Ipa)).Append('\t')
                      .Append(Clean(e.Definition)).Append('\t').Append(Clean(e.Example)).Append('\t').Append(e.Lang).Append('\t')
                      .Append(e.Box).Append('\t').Append(e.Due.ToString("s", CultureInfo.InvariantCulture)).Append('\t')
                      .Append(e.Added.ToString("s", CultureInfo.InvariantCulture)).Append('\t').Append(e.Lookups).Append("\r\n");
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
            if (Changed != null) Changed();
        }

        public static VocabEntry Find(string word)
        {
            Load();
            return entries.FirstOrDefault(e => string.Equals(e.Word, word.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        // Adds a word/phrase, or refreshes it if it's already there (looking it up again makes it due sooner).
        public static VocabEntry AddOrUpdate(string word, string translation, string ipa, string definition, string example, string lang)
        {
            Load();
            var e = Find(word);
            if (e == null)
            {
                e = new VocabEntry { Word = word.Trim(), Lang = lang, Due = DateTime.Now };
                entries.Add(e);
            }
            else
            {
                e.Lookups++;
                if (e.Box > 1) { e.Box = 1; e.Due = DateTime.Now; } // you forgot it - review it again soon
            }
            if (!string.IsNullOrEmpty(translation)) e.Translation = translation;
            if (!string.IsNullOrEmpty(ipa)) e.Ipa = ipa;
            if (!string.IsNullOrEmpty(definition)) e.Definition = definition;
            if (!string.IsNullOrEmpty(example)) e.Example = example;
            if (!string.IsNullOrEmpty(lang)) e.Lang = lang;
            Save();
            return e;
        }

        public static void Remove(VocabEntry e) { Load(); entries.Remove(e); Save(); }

        public static List<VocabEntry> Due()
        {
            Load();
            var now = DateTime.Now;
            return entries.Where(e => e.Due <= now).OrderBy(e => e.Box).ThenBy(e => e.Due).ToList();
        }

        public static int DueCount { get { Load(); var now = DateTime.Now; return entries.Count(e => e.Due <= now); } }

        // grade: 0 = forgot, 1 = remembered, 2 = easy
        public static void Grade(VocabEntry e, int grade)
        {
            if (grade == 0) { e.Box = 0; e.Due = DateTime.Now.AddMinutes(10); }
            else
            {
                e.Box = Math.Min(IntervalDays.Length - 1, e.Box + (grade == 2 ? 2 : 1));
                e.Due = DateTime.Now.AddDays(IntervalDays[e.Box]);
            }
            Save();
        }

        public static string NextInterval(VocabEntry e, int grade)
        {
            if (grade == 0) return "10 min";
            int box = Math.Min(IntervalDays.Length - 1, e.Box + (grade == 2 ? 2 : 1));
            int d = IntervalDays[box];
            return d == 1 ? "1 day" : d < 30 ? d + " days" : (d / 30) + (d < 60 ? " month" : " months");
        }

        public static string NextDueText()
        {
            Load();
            if (entries.Count == 0) return "";
            var next = entries.Min(e => e.Due);
            var span = next - DateTime.Now;
            if (span.TotalMinutes < 1) return "now";
            if (span.TotalHours < 1) return "in " + (int)Math.Ceiling(span.TotalMinutes) + " min";
            if (span.TotalDays < 1) return "in " + (int)Math.Ceiling(span.TotalHours) + " h";
            return "in " + (int)Math.Ceiling(span.TotalDays) + " days";
        }
    }

    // ------------------------------------------------------------------ flashcards
    class ReviewWindow : GlassWindow
    {
        readonly Settings settings;
        List<VocabEntry> queue = new List<VocabEntry>();
        VocabEntry current;
        bool revealed;
        int doneCount;

        TextBlock counter, word, ipa, translation, definition, example, doneTitle, doneText, status;
        StackPanel answer, front, done, gradeRow, revealRow;
        TextBlock againLabel, goodLabel, easyLabel;

        public ReviewWindow(Settings s) : base(540)
        {
            settings = s;
            Title = "Linguix – Review";
            Icon = Ui.Logo;
            ShowInTaskbar = true;
            Build();
            PreviewKeyDown += OnKey;
        }

        void Build()
        {
            var root = new StackPanel { Margin = new Thickness(24, 16, 24, 18) };

            // header (the whole card can be dragged; Esc closes)
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            header.Children.Add(new Image { Source = Ui.Logo, Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0) });
            counter = new TextBlock { Foreground = Ui.Faint, FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            header.Children.Add(counter);
            root.Children.Add(header);

            // front of the card
            front = new StackPanel();
            word = new TextBlock { FontSize = 36, FontWeight = FontWeights.SemiBold, Foreground = Ui.White, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };
            ipa = new TextBlock { FontSize = 16, Foreground = Ui.Dim, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), FontFamily = new FontFamily("Segoe UI, Lucida Sans Unicode") };
            var speak = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
            speak.Children.Add(Ui.Pill("", "Listen", "Pronounce (L)", delegate { Say(false); }));
            speak.Children.Add(Ui.Pill("", "Slow", "Pronounce slowly", delegate { Say(true); }));
            front.Children.Add(word);
            front.Children.Add(ipa);
            front.Children.Add(speak);
            root.Children.Add(front);

            // back of the card
            answer = new StackPanel { Margin = new Thickness(0, 16, 0, 0), Visibility = Visibility.Collapsed };
            answer.Children.Add(new Border { Height = 1, Background = Ui.Rgba(50, 255, 255, 255), Margin = new Thickness(0, 0, 0, 14) });
            translation = new TextBlock { FontSize = 24, Foreground = Ui.White, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };
            definition = new TextBlock { FontSize = 14, Foreground = Ui.Dim, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            example = new TextBlock { FontSize = 14, Foreground = Ui.Faint, FontStyle = FontStyles.Italic, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            answer.Children.Add(translation);
            answer.Children.Add(definition);
            answer.Children.Add(example);
            root.Children.Add(answer);

            // buttons
            revealRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0) };
            revealRow.Children.Add(Ui.Pill("", "Show answer   (Space)", "Show the meaning", Reveal));
            root.Children.Add(revealRow);

            gradeRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0), Visibility = Visibility.Collapsed };
            gradeRow.Children.Add(Ui.Pill("", "Forgot", "I didn't remember it (1)", delegate { GradeCurrent(0); }, out againLabel));
            gradeRow.Children.Add(Ui.Pill("", "Got it", "I remembered it (2)", delegate { GradeCurrent(1); }, out goodLabel));
            gradeRow.Children.Add(Ui.Pill("", "Easy", "Too easy (3)", delegate { GradeCurrent(2); }, out easyLabel));
            root.Children.Add(gradeRow);

            // finished state
            done = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 6) };
            doneTitle = new TextBlock { FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = Ui.White, HorizontalAlignment = HorizontalAlignment.Center };
            doneText = new TextBlock { FontSize = 14, Foreground = Ui.Dim, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            var doneButtons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) };
            doneButtons.Children.Add(Ui.Pill("", "Practise all words anyway", "Go through every saved word", PractiseAll));
            doneButtons.Children.Add(Ui.Pill("", "Open word list", "Open vocab.tsv", OpenList));
            done.Children.Add(doneTitle);
            done.Children.Add(doneText);
            done.Children.Add(doneButtons);
            root.Children.Add(done);

            status = new TextBlock { FontSize = 11.5, Foreground = Ui.Faint, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0),
                                     Text = "Space · show     1 / 2 / 3 · grade     L · listen     Del · remove word     Esc · close" };
            root.Children.Add(status);
            root.Children.Add(Ui.Footer());
            Card.Child = root;
        }

        public void Start()
        {
            queue = Vocab.Due();
            doneCount = 0;
            var p = PlaceOnMouseMonitor(0.18);
            PrepareGlass(p.X, p.Y, 560);
            Show();
            Activate();
            Next();
        }

        void PractiseAll()
        {
            queue = Vocab.All.OrderBy(e => Guid.NewGuid()).ToList();
            Next();
        }

        static void OpenList()
        {
            Vocab.Save();
            try { System.Diagnostics.Process.Start("notepad.exe", "\"" + Vocab.FilePath + "\""); } catch { }
        }

        void Next()
        {
            revealed = false;
            answer.Visibility = gradeRow.Visibility = Visibility.Collapsed;
            if (queue.Count == 0) { ShowDone(); return; }
            current = queue[0];
            queue.RemoveAt(0);
            front.Visibility = revealRow.Visibility = status.Visibility = Visibility.Visible;
            done.Visibility = Visibility.Collapsed;
            counter.Text = "REVIEW  ·  " + (queue.Count + 1) + " left  ·  " + doneCount + " done";
            word.Text = current.Word;
            ipa.Text = current.Ipa.Length > 0 ? "/" + current.Ipa + "/" : "";
            ipa.Visibility = current.Ipa.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void Reveal()
        {
            if (current == null || revealed) return;
            revealed = true;
            translation.Text = current.Translation;
            translation.FlowDirection = Ui.RtlLangs.Contains(current.Lang) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            definition.Text = current.Definition;
            definition.Visibility = current.Definition.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            example.Text = current.Example.Length > 0 ? "“" + current.Example + "”" : "";
            example.Visibility = current.Example.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            againLabel.Text = "Forgot · " + Vocab.NextInterval(current, 0);
            goodLabel.Text = "Got it · " + Vocab.NextInterval(current, 1);
            easyLabel.Text = "Easy · " + Vocab.NextInterval(current, 2);
            answer.Visibility = gradeRow.Visibility = Visibility.Visible;
            revealRow.Visibility = Visibility.Collapsed;
        }

        public void DemoReveal() { Reveal(); }

        void GradeCurrent(int grade)
        {
            if (current == null || !revealed) return;
            Vocab.Grade(current, grade);
            if (grade == 0) queue.Add(current); // see it again at the end of this session
            else doneCount++;
            Next();
        }

        void ShowDone()
        {
            current = null;
            front.Visibility = revealRow.Visibility = gradeRow.Visibility = answer.Visibility = Visibility.Collapsed;
            done.Visibility = Visibility.Visible;
            int total = Vocab.All.Count;
            counter.Text = "REVIEW";
            if (total == 0)
            {
                doneTitle.Text = "Your notebook is empty";
                doneText.Text = "Words you look up with " + settings.Hotkey + " are saved here automatically.\nCome back later to review them.";
            }
            else
            {
                doneTitle.Text = doneCount > 0 ? "Well done!  ✔" : "All caught up  ✔";
                doneText.Text = (doneCount > 0 ? "You reviewed " + doneCount + " word" + (doneCount == 1 ? "" : "s") + ". " : "") +
                                total + " word" + (total == 1 ? "" : "s") + " in your notebook.\nNext review " + Vocab.NextDueText() + ".";
            }
        }

        void Say(bool slow)
        {
            if (current != null) Speaker.Speak(current.Word, settings.Accent, slow, delegate { });
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Escape: Close(); break;
                case Key.Space: case Key.Enter: if (!revealed) Reveal(); else GradeCurrent(1); break;
                case Key.D1: case Key.NumPad1: GradeCurrent(0); break;
                case Key.D2: case Key.NumPad2: GradeCurrent(1); break;
                case Key.D3: case Key.NumPad3: GradeCurrent(2); break;
                case Key.L: Say((Keyboard.Modifiers & ModifierKeys.Shift) != 0); break;
                case Key.Delete:
                    if (current != null) { Vocab.Remove(current); Next(); }
                    break;
                default: return;
            }
            e.Handled = true;
        }
    }
}
