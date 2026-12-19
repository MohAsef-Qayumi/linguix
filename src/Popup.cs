// The translator popup, the hotkeys and the tray icon.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;
using D = System.Drawing;

namespace Linguix
{
    class PopupWindow : GlassWindow
    {
        static readonly string[,] Languages = {
            {"fa-AF", "Dari (Afghanistan)"}, {"fa", "Persian (Iran)"}, {"ps", "Pashto"}, {"ur", "Urdu"}, {"ar", "Arabic"},
            {"tr", "Turkish"}, {"hi", "Hindi"}, {"uz", "Uzbek"}, {"tg", "Tajik"}, {"ru", "Russian"},
            {"de", "German"}, {"fr", "French"}, {"es", "Spanish"}, {"it", "Italian"}, {"pt", "Portuguese"},
            {"zh-CN", "Chinese"}, {"ja", "Japanese"}, {"ko", "Korean"}, {"id", "Indonesian"}, {"bn", "Bengali"}
        };
        const int HotkeyTranslate = 1, HotkeyCapture = 2;

        readonly Settings settings;
        TextBox input, output;
        TextBlock placeholder, langButton, status, extras, definitions, phonetic, accentLabel, saveLabel, reviewLabel, examples, practice;
        TranslationResult lastResult;
        WordInfo lastWordInfo;
        readonly DispatcherTimer debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        int requestId;
        IntPtr hwnd;
        WF.NotifyIcon tray;
        WF.ToolStripMenuItem trayLangMenu, trayStartup, trayReview;
        ReviewWindow review;
        bool practising;

        public PopupWindow(Settings s) : base(600)
        {
            settings = s;
            OfflineDict.Accent = s.Accent;
            Title = "Linguix";
            BuildUi();
            debounce.Tick += delegate { debounce.Stop(); StartTranslation(); };
            Deactivated += delegate { if (!practising) HidePopup(); };
            PreviewKeyDown += OnKey;
            Vocab.Changed += UpdateReviewLabel;
            ResetPosition = delegate
            {
                Moved = false;
                var p = PlaceOnMouseMonitor(0.2);
                Left = p.X; Top = p.Y;
            };
        }

        // a position the user dragged to, pulled back if that monitor is gone or the window would be off-screen
        Point KeepOnScreen(Point p)
        {
            var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                              SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            double x = Math.Max(vs.Left - Shadow, Math.Min(p.X, vs.Right - Width + Shadow));
            double y = Math.Max(vs.Top - Shadow, Math.Min(p.Y, vs.Bottom - 160));
            return new Point(x, y);
        }

        // ------------------------------------------------------------ layout
        void BuildUi()
        {
            var stack = new StackPanel { Margin = new Thickness(22, 16, 22, 14) };

            // header: name, vocabulary chip, language picker
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var name = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            name.Children.Add(new Image { Source = Ui.Logo, Width = 18, Height = 18, Margin = new Thickness(0, 0, 7, 0) });
            name.Children.Add(new TextBlock { Text = "Linguix", Foreground = Ui.Dim, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            langButton = new TextBlock { Foreground = Ui.Dim, FontSize = 12, Cursor = Cursors.Hand, ToolTip = "Change target language", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            langButton.MouseLeftButtonUp += delegate { ShowLangMenu(); };
            var reviewChip = Ui.Pill("", "words", "Review your saved words (Ctrl+R)", OpenReview, out reviewLabel);
            var swap = Ui.Pill("", "", "Swap direction: English → language  /  language → English (Ctrl+D)", SwapDirection);
            swap.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(langButton, Dock.Right);
            DockPanel.SetDock(swap, Dock.Right);
            DockPanel.SetDock(reviewChip, Dock.Right);
            header.Children.Add(langButton);
            header.Children.Add(swap);
            header.Children.Add(reviewChip);
            header.Children.Add(name);
            stack.Children.Add(header);

            // input box with placeholder
            var inputGrid = new Grid();
            input = new TextBox
            {
                FontSize = 22, Foreground = Ui.White, CaretBrush = Ui.White, Background = Brushes.Transparent,
                BorderThickness = new Thickness(0), TextWrapping = TextWrapping.Wrap, AcceptsReturn = false,
                MaxHeight = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, SelectionBrush = Ui.Selection
            };
            placeholder = new TextBlock
            {
                Text = "Type a word or sentence…", FontSize = 22, Foreground = Ui.Faint,
                IsHitTestVisible = false, Margin = new Thickness(3, 0, 0, 0)
            };
            var flowProp = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(FlowDirectionProperty, typeof(TextBox));
            flowProp.AddValueChanged(input, delegate { FixInputDirection(); });
            input.TextChanged += delegate
            {
                FixInputDirection();
                placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                debounce.Stop();
                if (input.Text.Trim().Length == 0) ClearResult(); else debounce.Start();
            };
            inputGrid.Children.Add(input);
            inputGrid.Children.Add(placeholder);
            stack.Children.Add(inputGrid);

            // pronunciation row: IPA on the left, buttons on the right
            var speakRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var pills = new StackPanel { Orientation = Orientation.Horizontal };
            pills.Children.Add(Ui.Pill("", "Listen", "Pronounce (Ctrl+Enter)", delegate { Speak(false); }));
            pills.Children.Add(Ui.Pill("", "Slow", "Pronounce slowly (Ctrl+Shift+Enter)", delegate { Speak(true); }));
            pills.Children.Add(Ui.Pill(null, settings.Accent, "Switch between American and British accent", ToggleAccent, out accentLabel));
            pills.Children.Add(Ui.Pill("", "Practise", "Say it into your microphone and get feedback (Ctrl+M)", Practise));
            pills.Children.Add(Ui.Pill("", "Save", "Save to your vocabulary notebook (Ctrl+S)", SaveCurrent, out saveLabel));
            DockPanel.SetDock(pills, Dock.Right);
            speakRow.Children.Add(pills);
            phonetic = new TextBlock
            {
                FontSize = 15, Foreground = Ui.Dim, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(3, 0, 8, 0),
                FontFamily = new FontFamily("Segoe UI, Lucida Sans Unicode")
            };
            speakRow.Children.Add(phonetic);
            stack.Children.Add(speakRow);

            practice = new TextBlock { FontSize = 15, Foreground = Ui.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 10, 0, 0), Visibility = Visibility.Collapsed };
            stack.Children.Add(practice);

            stack.Children.Add(new Border { Height = 1, Background = Ui.Rgba(50, 255, 255, 255), Margin = new Thickness(0, 12, 0, 10) });

            output = new TextBox
            {
                FontSize = 21, Foreground = Ui.White, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 240,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed, SelectionBrush = Ui.Selection
            };
            stack.Children.Add(output);

            extras = new TextBlock { FontSize = 14, Foreground = Ui.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 8, 0, 0), Visibility = Visibility.Collapsed };
            stack.Children.Add(extras);
            definitions = new TextBlock { FontSize = 13.5, Foreground = Ui.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 8, 0, 0), Visibility = Visibility.Collapsed };
            stack.Children.Add(definitions);
            examples = new TextBlock { FontSize = 13.5, Foreground = Ui.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 10, 0, 0), Visibility = Visibility.Collapsed };
            stack.Children.Add(examples);

            status = new TextBlock { FontSize = 11.5, Foreground = Ui.Faint, Margin = new Thickness(3, 12, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            stack.Children.Add(status);
            stack.Children.Add(Ui.Footer());

            Card.Child = stack;
            UpdateLangLabel();
            UpdateReviewLabel();
            SetHint();
        }

        // the input is right-to-left only while it holds Persian/Pashto/Arabic text
        void FixInputDirection()
        {
            var want = Ui.DirectionOf(input.Text);
            if (input.FlowDirection != want) input.FlowDirection = want;
            placeholder.FlowDirection = settings.ToEnglish && Ui.RtlLangs.Contains(settings.Lang) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }

        void SetHint()
        {
            status.Text = "Enter translate   ·   Ctrl+Enter listen   ·   Ctrl+M practise   ·   Ctrl+S save   ·   " +
                          settings.OcrHotkey + " capture screen   ·   Esc close";
        }

        void SetStatus(string text) { if (text == null) SetHint(); else status.Text = text; }

        void UpdateReviewLabel()
        {
            int due = Vocab.DueCount, total = Vocab.All.Count;
            reviewLabel.Text = due > 0 ? due + " to review" : total + " words";
            if (trayReview != null) trayReview.Text = "Review words" + (due > 0 ? "  (" + due + " due)" : "");
        }

        // ------------------------------------------------------------ lifecycle
        public void Initialize()
        {
            hwnd = new WindowInteropHelper(this).EnsureHandle();
            HwndSource.FromHwnd(hwnd).AddHook(WndProc);
            CreateTray();
            MigrateStartupEntry();
            try { if (Directory.Exists(Speaker.AudioDir)) Directory.Delete(Speaker.AudioDir, true); } catch { }

            bool ok1 = Register(HotkeyTranslate, settings.Hotkey), ok2 = Register(HotkeyCapture, settings.OcrHotkey);
            if (ok1 && ok2)
                tray.ShowBalloonTip(2500, "Linguix is running", "Press " + settings.Hotkey + " to translate, " + settings.OcrHotkey + " to capture text from the screen.", WF.ToolTipIcon.None);
            else
            {
                tray.ShowBalloonTip(5000, "Linguix",
                    "The shortcut " + (ok1 ? settings.OcrHotkey : settings.Hotkey) + " is used by another app (e.g. Babylon). " +
                    "Close that app and it will start working automatically.", WF.ToolTipIcon.Warning);
                // keep trying, so the key works as soon as the other app releases it
                var retry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                retry.Tick += delegate
                {
                    if (!ok1) ok1 = Register(HotkeyTranslate, settings.Hotkey);
                    if (!ok2) ok2 = Register(HotkeyCapture, settings.OcrHotkey);
                    if (!ok1 || !ok2) return;
                    retry.Stop();
                    tray.ShowBalloonTip(2500, "Linguix", settings.Hotkey + " is now active.", WF.ToolTipIcon.None);
                };
                retry.Start();
            }

            // warm up the network stack (proxy detection, TLS) so the first real lookup is instant
            Task.Factory.StartNew(() => Translator.Translate("hello", settings.Lang)).ContinueWith(t => Native.TrimMemory());
        }

        bool Register(int id, string text)
        {
            uint mods, vk;
            return Native.ParseHotkey(text, out mods, out vk) && Native.RegisterHotKey(hwnd, id, mods, vk);
        }

        IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_HOTKEY)
            {
                if (wParam.ToInt32() == HotkeyCapture) Dispatcher.BeginInvoke(new Action(StartCapture));
                else Dispatcher.BeginInvoke(new Action(OnHotkey));
                handled = true;
            }
            return IntPtr.Zero;
        }

        bool grabbing;

        async void OnHotkey()
        {
            if (IsVisible) { HidePopup(); return; }
            if (grabbing) return;
            string selected = null;
            if (settings.GrabSelection)
            {
                grabbing = true;
                try { selected = await GrabSelectionAsync(); }
                catch { selected = null; }
                finally { grabbing = false; }
            }
            ShowPopup();
            if (!string.IsNullOrWhiteSpace(selected)) SetInputAndTranslate(selected);
        }

        void SetInputAndTranslate(string text)
        {
            // join lines from PDFs/subtitles into one clean sentence
            var clean = Regex.Replace(text, @"\s+", " ").Trim();
            if (clean.Length > 1500) clean = clean.Substring(0, 1500);
            input.Text = clean;
            input.CaretIndex = clean.Length;
            debounce.Stop();
            StartTranslation();
        }

        public void ShowPopup()
        {
            var p = Moved ? KeepOnScreen(new Point(Left, Top)) : PlaceOnMouseMonitor(0.2);
            PrepareGlass(p.X, p.Y, Math.Max(200, ScreenBottom() - p.Y - Shadow * 2));
            UpdateReviewLabel();
            Show();
            Activate();
            Native.SetForegroundWindow(hwnd);
            input.Focus();
            Keyboard.Focus(input);
            input.SelectAll(); // typing replaces the previous word
        }

        void HidePopup()
        {
            if (!IsVisible) return;
            AutoSaveWord();
            Hide();
            // start fresh next time: empty box, no old translation
            debounce.Stop();
            input.Text = "";      // also clears the results (TextChanged -> ClearResult)
            ClearResult();
            Native.TrimMemory();
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (e.Key == Key.Escape) HidePopup();
            else if (e.Key == Key.Enter && ctrl) Speak(shift);
            else if (e.Key == Key.M && ctrl) Practise();
            else if (e.Key == Key.S && ctrl) SaveCurrent();
            else if (e.Key == Key.R && ctrl) OpenReview();
            else if (e.Key == Key.D && ctrl) SwapDirection();
            else if (e.Key == Key.Enter && input.IsKeyboardFocused) { debounce.Stop(); StartTranslation(); }
            else return;
            e.Handled = true;
        }

        // ------------------------------------------------------------ grab selected text
        async Task<string> GrabSelectionAsync()
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == hwnd || Native.IsTerminal(fg)) return null;

            // wait until the hotkey's modifier keys are released, otherwise the app would see e.g. Ctrl+Alt+C
            for (int i = 0; i < 40 && Native.AnyModifierDown(); i++) await Task.Delay(20);
            if (Native.AnyModifierDown()) return null;

            var saved = SaveClipboard();
            uint before = Native.GetClipboardSequenceNumber();
            Native.SendCtrlC();
            bool changed = false;
            for (int i = 0; i < 20 && !changed; i++)
            {
                await Task.Delay(20);
                changed = Native.GetClipboardSequenceNumber() != before;
            }
            if (!changed) return null; // nothing was selected

            string text = null;
            for (int i = 0; i < 5 && text == null; i++)
            {
                try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
                catch { text = null; }
                if (text == null) await Task.Delay(30);
            }
            RestoreClipboard(saved);
            return text;
        }

        static DataObject SaveClipboard()
        {
            try
            {
                var current = Clipboard.GetDataObject();
                if (current == null) return null;
                var copy = new DataObject();
                foreach (var f in current.GetFormats(false))
                {
                    try { var v = current.GetData(f, false); if (v != null) copy.SetData(f, v, false); }
                    catch { }
                }
                return copy;
            }
            catch { return null; }
        }

        static void RestoreClipboard(DataObject saved)
        {
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    if (saved == null || saved.GetFormats().Length == 0) Clipboard.Clear();
                    else Clipboard.SetDataObject(saved, true);
                    return;
                }
                catch { System.Threading.Thread.Sleep(30); }
            }
        }

        // ------------------------------------------------------------ capture text from the screen
        void StartCapture()
        {
            if (IsVisible) HidePopup();
            var overlay = new SnipOverlay(async bmp =>
            {
                ShowPopup();
                input.Text = "";
                SetStatus("Reading text from the screen…");
                try
                {
                    var text = await Ocr.ReadAsync(bmp);
                    if (text.Length == 0) SetStatus("No text found there — try drawing a slightly bigger box.");
                    else SetInputAndTranslate(text);
                }
                catch (Exception ex) { SetStatus("Could not read the text: " + ex.Message); }
                finally { bmp.Dispose(); }
            });
            overlay.Show();
            overlay.Activate();
            Native.SetForegroundWindow(new WindowInteropHelper(overlay).Handle);
        }

        // ------------------------------------------------------------ translation
        void ClearResult()
        {
            requestId++;
            lastResult = null;
            UpdateLangLabel();
            lastWordInfo = null;
            phonetic.Text = "";
            practice.Visibility = output.Visibility = extras.Visibility = definitions.Visibility = examples.Visibility = Visibility.Collapsed;
            saveLabel.Text = "Save";
            SetHint();
        }

        void StartTranslation()
        {
            var text = input.Text.Trim();
            if (text.Length == 0) return;
            int id = ++requestId;
            string lang = settings.Lang;
            SetStatus("Translating…");
            practice.Visibility = Visibility.Collapsed;
            bool toEnglish = settings.ToEnglish, auto = settings.AutoDetect;
            Task.Factory.StartNew(() => Translator.Translate(text, lang, toEnglish, auto)).ContinueWith(t =>
            {
                if (id != requestId) return; // a newer request superseded this one
                ShowResult(t.Result);
                if (t.Result.Error == null && t.Result.Target != "en" && Translator.IsSingleEnglishWord(text))
                {
                    Task.Factory.StartNew(() => Translator.LookupWord(text)).ContinueWith(w =>
                    {
                        if (id == requestId) ShowWordInfo(text, w.Result);
                    }, TaskScheduler.FromCurrentSynchronizationContext());
                }
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void ShowResult(TranslationResult r)
        {
            SetHint();
            if (r.Offline) SetStatus("\u25CF Offline \u2014 from the built-in dictionary." + (r.Note != null ? "  " + r.Note : ""));
            lastResult = r;
            UpdateLangLabel();
            lastWordInfo = null;
            examples.Visibility = Visibility.Collapsed;
            phonetic.Text = r.Phonetic.Length > 0 && r.Phonetic.Length < 400 ? "/" + r.Phonetic + "/" : "";
            phonetic.ToolTip = phonetic.Text.Length > 0 ? phonetic.Text : null;
            saveLabel.Text = Vocab.Find(r.Query) != null ? "Saved" : "Save";
            if (r.Error != null)
            {
                output.Text = r.Error;
                output.FlowDirection = FlowDirection.LeftToRight;
                output.Visibility = Visibility.Visible;
                extras.Visibility = definitions.Visibility = Visibility.Collapsed;
                return;
            }
            var dir = Ui.RtlLangs.Contains(r.Target) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            output.FlowDirection = dir;
            output.Text = r.Text;
            output.Visibility = Visibility.Visible;

            extras.FlowDirection = dir;
            extras.Text = string.Join("\n", r.DictLines);
            extras.Visibility = r.DictLines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            definitions.Text = string.Join("\n", r.Definitions);
            definitions.Visibility = r.Definitions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // examples with the word highlighted, plus synonyms
        void ShowWordInfo(string word, WordInfo info)
        {
            lastWordInfo = info;
            if (info.Ipa.Length > 0) { phonetic.Text = "/" + info.Ipa + "/"; phonetic.ToolTip = "IPA: " + phonetic.Text; }
            examples.Inlines.Clear();
            if (info.Examples.Count > 0)
            {
                examples.Inlines.Add(new Run("EXAMPLES") { FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.Faint });
                var stem = word.Length > 4 && word.EndsWith("e") ? word.Substring(0, word.Length - 1) : word;
                foreach (var ex in info.Examples)
                {
                    examples.Inlines.Add(new LineBreak());
                    examples.Inlines.Add(new Run("•  ") { Foreground = Ui.Faint });
                    int last = 0;
                    foreach (Match m in Regex.Matches(ex, @"\b" + Regex.Escape(stem) + @"\w*", RegexOptions.IgnoreCase))
                    {
                        examples.Inlines.Add(new Run(ex.Substring(last, m.Index - last)) { FontStyle = FontStyles.Italic });
                        examples.Inlines.Add(new Run(m.Value) { FontStyle = FontStyles.Italic, FontWeight = FontWeights.SemiBold, Foreground = Ui.Accent });
                        last = m.Index + m.Length;
                    }
                    examples.Inlines.Add(new Run(ex.Substring(last)) { FontStyle = FontStyles.Italic });
                }
            }
            if (info.Synonyms.Count > 0)
            {
                if (info.Examples.Count > 0) { examples.Inlines.Add(new LineBreak()); examples.Inlines.Add(new LineBreak()); }
                examples.Inlines.Add(new Run("SIMILAR  ") { FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.Faint });
                examples.Inlines.Add(new Run(string.Join(",  ", info.Synonyms)));
            }
            examples.Visibility = examples.Inlines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ------------------------------------------------------------ vocabulary
        bool CurrentIsValid()
        {
            return lastResult != null && lastResult.Error == null && lastResult.Text.Length > 0 && lastResult.Query == input.Text.Trim();
        }

        VocabEntry SaveResult()
        {
            var r = lastResult;
            bool reverse = r.Target == "en";
            string english = reverse ? r.Text : r.Query;
            string meaning = reverse ? r.Query : r.Text;
            if (!reverse && r.Terms.Count > 0)
            {
                var all = new List<string> { r.Text };
                foreach (var t in r.Terms) if (!all.Contains(t)) all.Add(t);
                meaning = string.Join("، ", all.Take(4));
            }
            var info = lastWordInfo;
            return Vocab.AddOrUpdate(english, meaning,
                info != null && info.Ipa.Length > 0 ? info.Ipa : (english.Length < 40 ? r.Phonetic : ""),
                r.FirstDefinition, info != null && info.Examples.Count > 0 ? info.Examples[0] : "",
                reverse ? r.Source : r.Target);
        }

        void SaveCurrent()
        {
            if (!CurrentIsValid()) { SetStatus("Translate something first, then save it."); return; }
            SaveResult();
            saveLabel.Text = "Saved";
            SetStatus("Saved to your notebook ★  Review it later with Ctrl+R or from the tray icon.");
        }

        // single dictionary words are saved automatically when the popup closes
        void AutoSaveWord()
        {
            if (!settings.AutoSave || !CurrentIsValid()) return;
            if (lastResult.Target != "en" && Translator.IsSingleEnglishWord(lastResult.Query) && lastResult.IsDictionaryWord)
                SaveResult();
        }

        void OpenReview()
        {
            if (review != null && review.IsVisible) { review.Activate(); return; }
            HidePopup();
            review = new ReviewWindow(settings);
            review.Closed += delegate { review = null; UpdateReviewLabel(); Native.TrimMemory(); };
            review.Start();
        }

        // ------------------------------------------------------------ pronunciation
        void ToggleAccent()
        {
            settings.Accent = settings.Accent == "US" ? "UK" : "US";
            OfflineDict.Accent = settings.Accent;
            settings.Save();
            accentLabel.Text = settings.Accent;
        }

        // The English side: your input, or the translation when you typed Persian/Pashto.
        string EnglishText()
        {
            var text = input.Text.Trim();
            if (lastResult != null && lastResult.Target == "en" && lastResult.Error == null) text = lastResult.Text;
            return text;
        }

        void Speak(bool slow)
        {
            Speaker.Speak(EnglishText(), settings.Accent, slow, SetStatus);
            input.Focus();
        }

        async void Practise()
        {
            var target = EnglishText();
            if (target.Length == 0 || practising) return;
            practising = true;
            practice.Inlines.Clear();
            practice.Inlines.Add(new Run("  ") { FontFamily = Ui.IconFont, Foreground = Ui.Accent });
            practice.Inlines.Add(new Run("Listening… say: ") { Foreground = Ui.Dim });
            practice.Inlines.Add(new Run("“" + target + "”") { FontWeight = FontWeights.SemiBold });
            practice.Visibility = Visibility.Visible;
            SetStatus("Speak now — the microphone is on for up to 10 seconds.");
            PracticeResult r;
            try { r = await Coach.ListenAsync(target); }
            finally { practising = false; }
            SetHint();
            practice.Inlines.Clear();
            if (r.Error != null)
            {
                practice.Inlines.Add(new Run(r.Error) { Foreground = Ui.Bad });
                return;
            }
            var color = r.Score >= 80 ? Ui.Good : r.Score >= 55 ? Ui.Accent : Ui.Bad;
            string verdict = r.Score >= 80 ? "Excellent!" : r.Score >= 55 ? "Good — the red words need more practice." : "Not quite — listen again and retry.";
            practice.Inlines.Add(new Run(r.Score + "%  ") { FontSize = 20, FontWeight = FontWeights.Bold, Foreground = color });
            practice.Inlines.Add(new Run(verdict) { Foreground = Ui.Dim });
            practice.Inlines.Add(new LineBreak());
            foreach (var w in r.Words)
                practice.Inlines.Add(new Run(w.Key + " ") { Foreground = w.Value ? Ui.Good : Ui.Bad, FontWeight = FontWeights.SemiBold });
            if (r.Heard.Length > 0 && Coach.Normalize(r.Heard) != Coach.Normalize(target))
            {
                practice.Inlines.Add(new LineBreak());
                practice.Inlines.Add(new Run("I heard: “" + r.Heard + "”") { Foreground = Ui.Faint, FontSize = 13 });
            }
            if (!IsActive) Activate();
            input.Focus();
        }

        // ------------------------------------------------------------ language choice
        static string LangName(string code)
        {
            for (int i = 0; i < Languages.GetLength(0); i++)
                if (Languages[i, 0] == code) return Languages[i, 1];
            return code;
        }

        void UpdateLangLabel()
        {
            var lang = LangName(settings.Lang);
            if (settings.AutoDetect)
            {
                // after a lookup, show what was detected
                var r = lastResult;
                string detected = r != null && r.Error == null && r.Query == input.Text.Trim()
                    ? (r.Target == "en" ? LangOrCode(r.Source) + " → English" : "English → " + lang.Split(' ')[0]) : "";
                langButton.Text = (detected.Length > 0 ? "Auto · " + detected : "Auto-detect  ·  English ⇄ " + lang.Split(' ')[0]) + "  ▾";
                placeholder.Text = "Type a word or sentence in any language…";
            }
            else
            {
                langButton.Text = (settings.ToEnglish ? lang + " → English" : "English → " + lang) + "  ▾";
                placeholder.Text = settings.ToEnglish ? "Type in " + lang.Split(' ')[0] + "…" : "Type a word or sentence…";
            }
            FixInputDirection();
        }

        // our list's name, else the system's name for the detected code (e.g. "es" -> "Spanish")
        static string LangOrCode(string code)
        {
            var mine = LangName(code);
            return mine != code ? mine.Split(' ')[0] : Translator.LanguageName(code);
        }

        void SetAuto()
        {
            settings.AutoDetect = true;
            settings.Save();
            UpdateLangLabel();
            if (input.Text.Trim().Length > 0) StartTranslation();
            input.Focus();
        }

        void SetDirection(bool toEnglish)
        {
            settings.AutoDetect = false;
            settings.ToEnglish = toEnglish;
            settings.Save();
            UpdateLangLabel();
            if (input.Text.Trim().Length > 0) StartTranslation();
            input.Focus();
        }

        void SwapDirection()
        {
            // swapping with a translation on screen: the translation becomes the new input
            if (settings.AutoDetect)
            {
                // auto-detect already goes both ways: just put the translation in the box
                if (lastResult != null && lastResult.Error == null && lastResult.Text.Length > 0 && lastResult.Query == input.Text.Trim())
                {
                    input.Text = lastResult.Text;
                    input.CaretIndex = input.Text.Length;
                }
                input.Focus();
                return;
            }
            if (lastResult != null && lastResult.Error == null && lastResult.Text.Length > 0 && lastResult.Query == input.Text.Trim())
            {
                settings.ToEnglish = !settings.ToEnglish;
                settings.Save();
                UpdateLangLabel();
                input.Text = lastResult.Text;
                input.CaretIndex = input.Text.Length;
                input.Focus();
                return;
            }
            SetDirection(!settings.ToEnglish);
        }

        void SetLanguage(string code)
        {
            OfflineDict.Accent = settings.Accent;
            settings.Lang = code;
            settings.Save();
            UpdateLangLabel();
            foreach (WF.ToolStripMenuItem item in trayLangMenu.DropDownItems)
                item.Checked = (string)item.Tag == code;
            if (input.Text.Trim().Length > 0) StartTranslation();
        }

        void ShowLangMenu()
        {
            var menu = new ContextMenu { PlacementTarget = langButton, Placement = PlacementMode.Bottom };
            var lang = LangName(settings.Lang);
            var autoItem = new MenuItem { Header = "Auto-detect language", IsCheckable = true, IsChecked = settings.AutoDetect };
            autoItem.Click += delegate { SetAuto(); };
            menu.Items.Add(autoItem);
            var fromEn = new MenuItem { Header = "English  →  " + lang, IsCheckable = true, IsChecked = !settings.AutoDetect && !settings.ToEnglish };
            fromEn.Click += delegate { SetDirection(false); };
            var toEn = new MenuItem { Header = lang + "  →  English", IsCheckable = true, IsChecked = !settings.AutoDetect && settings.ToEnglish };
            toEn.Click += delegate { SetDirection(true); };
            menu.Items.Add(fromEn);
            menu.Items.Add(toEn);
            menu.Items.Add(new Separator());
            for (int i = 0; i < Languages.GetLength(0); i++)
            {
                string code = Languages[i, 0];
                var item = new MenuItem { Header = Languages[i, 1], IsCheckable = true, IsChecked = code == settings.Lang };
                item.Click += delegate { SetLanguage(code); input.Focus(); };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        // ------------------------------------------------------------ tray icon
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        void CreateTray()
        {
            var menu = new WF.ContextMenuStrip();
            menu.Items.Add("Open translator   (" + settings.Hotkey + ")", null, delegate { ShowPopup(); });
            menu.Items.Add("Capture text from screen   (" + settings.OcrHotkey + ")", null, delegate { StartCapture(); });
            trayReview = new WF.ToolStripMenuItem("Review words");
            trayReview.Click += delegate { OpenReview(); };
            menu.Items.Add(trayReview);
            menu.Items.Add("Open word list", null, delegate
            {
                Vocab.Save();
                try { System.Diagnostics.Process.Start("notepad.exe", "\"" + Vocab.FilePath + "\""); } catch { }
            });
            menu.Items.Add(new WF.ToolStripSeparator());

            trayLangMenu = new WF.ToolStripMenuItem("Translate to");
            for (int i = 0; i < Languages.GetLength(0); i++)
            {
                string code = Languages[i, 0];
                var item = new WF.ToolStripMenuItem(Languages[i, 1]) { Tag = code, Checked = code == settings.Lang };
                item.Click += delegate { SetLanguage(code); };
                trayLangMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(trayLangMenu);

            trayStartup = new WF.ToolStripMenuItem("Start with Windows") { Checked = IsStartupEnabled() };
            trayStartup.Click += delegate { SetStartup(!trayStartup.Checked); trayStartup.Checked = IsStartupEnabled(); };
            menu.Items.Add(trayStartup);
            menu.Items.Add("Reset window position", null, delegate { ResetPosition(); });
            menu.Items.Add("Edit settings (shortcuts)…", null, delegate
            {
                settings.Save();
                try { System.Diagnostics.Process.Start("notepad.exe", "\"" + Path.Combine(Program.AppDir, "settings.ini") + "\""); } catch { }
            });
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate
            {
                Native.UnregisterHotKey(hwnd, HotkeyTranslate);
                Native.UnregisterHotKey(hwnd, HotkeyCapture);
                tray.Visible = false;
                tray.Dispose();
                Application.Current.Shutdown();
            });
            menu.Opening += delegate { UpdateReviewLabel(); };

            tray = new WF.NotifyIcon
            {
                Icon = Ui.TrayIcon(),
                Text = "Linguix (" + settings.Hotkey + ")",
                ContextMenuStrip = menu,
                Visible = true
            };
            tray.MouseClick += (s, e) => { if (e.Button == WF.MouseButtons.Left) ShowPopup(); };
            UpdateReviewLabel();
        }

        // the app used to be called GlassTranslate: move its "Start with Windows" entry to Linguix
        static void MigrateStartupEntry()
        {
            try
            {
                bool had;
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    had = k != null && k.GetValue("GlassTranslate") != null;
                    if (had) k.DeleteValue("GlassTranslate", false);
                }
                if (had) SetStartup(true);
            }
            catch { }
        }

        static bool IsStartupEnabled()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue("Linguix") != null;
        }

        static void SetStartup(bool enable)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enable) k.SetValue("Linguix", "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\"");
                else k.DeleteValue("Linguix", false);
            }
        }

        // ------------------------------------------------------------ used by the self-test
        public string DemoDirectionCheck()
        {
            var sb = new System.Text.StringBuilder();
            input.Text = "hello";
            input.FlowDirection = FlowDirection.RightToLeft; // what Ctrl+Right Shift does
            sb.Append("English after forced RTL: " + input.FlowDirection);
            input.Text = "سلام";
            sb.Append(" | Persian: " + input.FlowDirection);
            input.Text = "reluctant";
            sb.Append(" | English again: " + input.FlowDirection);
            return sb.ToString();
        }

        public void DemoShow(string text, Action whenReady)
        {
            ShowActivated = false;
            var p = PlaceOnMouseMonitor(0.2);
            PrepareGlass(p.X, p.Y, 700);
            Show();
            input.Text = text;
            debounce.Stop();
            StartTranslation();
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            t.Tick += delegate { t.Stop(); whenReady(); };
            t.Start();
        }
    }
}
