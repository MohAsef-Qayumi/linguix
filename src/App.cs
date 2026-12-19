// Linguix - a tiny always-ready translator & English learning helper for Windows.
// Core: startup, settings, Win32 helpers, shared UI helpers and the glass window.
// Built with the C# compiler that ships with Windows (.NET Framework 4.x) - no SDK, no runtime install.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using D = System.Drawing;

[assembly: System.Reflection.AssemblyTitle("Linguix")]
[assembly: System.Reflection.AssemblyProduct("Linguix")]
[assembly: System.Reflection.AssemblyVersion("3.0.0.0")]

namespace Linguix
{
    static class Program
    {
        public static readonly string AppDir = AppDomain.CurrentDomain.BaseDirectory;

        [STAThread]
        static void Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

            if (args.Length >= 2 && args[0] == "--selftest")
            {
                var testApp = new Application();
                testApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                testApp.Dispatcher.BeginInvoke(new Action(() => SelfTest.Run(args[1])));
                testApp.Run();
                return;
            }

            bool isFirst;
            var mutex = new System.Threading.Mutex(true, "Linguix_SingleInstance", out isFirst);
            if (!isFirst) return; // already running in the tray

            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var popup = new PopupWindow(Settings.Load());
            popup.Initialize();
            app.Run();
            GC.KeepAlive(mutex);
        }
    }

    // ------------------------------------------------------------------ settings
    class Settings
    {
        public string Lang = "fa-AF";
        public string Hotkey = "F10";
        public string OcrHotkey = "Ctrl+F10";
        public string Accent = "US";        // US or UK pronunciation
        public bool GrabSelection = true;   // translate the selected text when the hotkey is pressed
        public bool AutoSave = true;        // save looked-up words to the vocabulary notebook
        public bool ToEnglish;              // false: English -> lang,  true: lang -> English
        public bool AutoDetect = true;      // detect the language: English -> lang, anything else -> English

        static string FilePath { get { return Path.Combine(Program.AppDir, "settings.ini"); } }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (var raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        var line = raw.Trim();
                        int eq = line.IndexOf('=');
                        if (line.StartsWith("#") || eq < 0) continue;
                        var key = line.Substring(0, eq).Trim().ToLowerInvariant();
                        var val = line.Substring(eq + 1).Trim();
                        if (key == "lang" && val.Length > 0) s.Lang = val;
                        else if (key == "hotkey" && val.Length > 0) s.Hotkey = val;
                        else if (key == "ocr_hotkey" && val.Length > 0) s.OcrHotkey = val;
                        else if (key == "accent") s.Accent = val.ToUpperInvariant() == "UK" ? "UK" : "US";
                        else if (key == "grab_selection") s.GrabSelection = val.ToLowerInvariant() != "false";
                        else if (key == "auto_save_words") s.AutoSave = val.ToLowerInvariant() != "false";
                        else if (key == "direction")
                        {
                            s.AutoDetect = val.ToLowerInvariant() == "auto";
                            s.ToEnglish = val.ToLowerInvariant() == "to_english";
                        }
                    }
                }
                s.Save(); // writes any new options with their defaults
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                File.WriteAllText(FilePath,
                    "# Linguix settings (restart the app after editing by hand)\r\n" +
                    "# lang            = target language code, e.g. fa, ps, ur, ar, tr, es\r\n" +
                    "# hotkey          = open translator / translate selected text, e.g. F10, Ctrl+Alt+T\r\n" +
                    "# ocr_hotkey      = capture text from the screen (subtitles, images), e.g. Ctrl+F10\r\n" +
                    "# accent          = US or UK (pronunciation voice)\r\n" +
                    "# grab_selection  = true/false (translate the text you selected when pressing the hotkey)\r\n" +
                    "# auto_save_words = true/false (add looked-up words to your vocabulary notebook)\r\n" +
                    "# direction       = auto, from_english or to_english\r\n" +
                    "lang=" + Lang + "\r\nhotkey=" + Hotkey + "\r\nocr_hotkey=" + OcrHotkey + "\r\naccent=" + Accent +
                    "\r\ngrab_selection=" + (GrabSelection ? "true" : "false") +
                    "\r\nauto_save_words=" + (AutoSave ? "true" : "false") +
                    "\r\ndirection=" + (AutoDetect ? "auto" : ToEnglish ? "to_english" : "from_english") + "\r\n", Encoding.UTF8);
            }
            catch { }
        }
    }

    // ------------------------------------------------------------------ Win32
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("kernel32.dll")] public static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
        [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 1, MOD_CTRL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;

        public static bool AnyModifierDown()
        {
            foreach (int vk in new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C })
                if ((GetAsyncKeyState(vk) & 0x8000) != 0) return true;
            return false;
        }

        public static void SendCtrlC()
        {
            const uint UP = 2;
            keybd_event(0x11, 0, 0, UIntPtr.Zero);
            keybd_event(0x43, 0, 0, UIntPtr.Zero);
            keybd_event(0x43, 0, UP, UIntPtr.Zero);
            keybd_event(0x11, 0, UP, UIntPtr.Zero);
        }

        // Ctrl+C in a terminal stops the running program, so never send it there.
        public static bool IsTerminal(IntPtr hWnd)
        {
            var cls = new StringBuilder(256);
            GetClassName(hWnd, cls, cls.Capacity);
            var c = cls.ToString();
            if (c == "ConsoleWindowClass" || c == "CASCADIA_HOSTING_WINDOW_CLASS" || c == "mintty" || c == "PuTTY") return true;
            try
            {
                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                var name = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant();
                return name == "windowsterminal" || name == "cmd" || name == "powershell" || name == "pwsh" ||
                       name == "wezterm-gui" || name == "alacritty" || name == "conhost" || name == "openconsole";
            }
            catch { return false; }
        }

        public static void TrimMemory()
        {
            try
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                SetProcessWorkingSetSize(GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
            }
            catch { }
        }

        // "Ctrl+Alt+T" -> modifiers + virtual key. Returns false if the text can't be understood.
        public static bool ParseHotkey(string text, out uint mods, out uint vk)
        {
            mods = MOD_NOREPEAT; vk = 0;
            foreach (var partRaw in text.Split('+'))
            {
                var part = partRaw.Trim();
                switch (part.ToLowerInvariant())
                {
                    case "ctrl": case "control": mods |= MOD_CTRL; break;
                    case "alt": mods |= MOD_ALT; break;
                    case "shift": mods |= MOD_SHIFT; break;
                    case "win": case "windows": mods |= MOD_WIN; break;
                    default:
                        try
                        {
                            if (part.Length == 1 && char.IsDigit(part[0])) part = "D" + part;
                            var key = (Key)Enum.Parse(typeof(Key), part, true);
                            vk = (uint)KeyInterop.VirtualKeyFromKey(key);
                        }
                        catch { return false; }
                        break;
                }
            }
            return vk != 0;
        }

        public static BitmapSource ToBitmapSource(D.Bitmap bmp)
        {
            IntPtr h = bmp.GetHbitmap();
            try
            {
                var src = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally { DeleteObject(h); }
        }
    }

    // ------------------------------------------------------------------ shared look
    static class Ui
    {
        public static SolidColorBrush Rgba(byte a, byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            br.Freeze();
            return br;
        }

        public static readonly SolidColorBrush White = Rgba(255, 247, 248, 252);
        public static readonly SolidColorBrush Dim = Rgba(200, 232, 236, 246);
        public static readonly SolidColorBrush Faint = Rgba(140, 226, 230, 242);
        public static readonly SolidColorBrush Accent = Rgba(255, 140, 190, 255);
        public static readonly SolidColorBrush Good = Rgba(255, 120, 230, 160);
        public static readonly SolidColorBrush Bad = Rgba(255, 255, 140, 140);
        public static readonly SolidColorBrush Selection = Rgba(255, 90, 140, 255);
        public static readonly FontFamily IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        public static readonly HashSet<string> RtlLangs = new HashSet<string> { "fa", "fa-AF", "ps", "ur", "ar", "he", "iw", "sd", "ug", "yi" };

        // the Linguix logo, embedded in the exe
        static BitmapSource logo;
        public static BitmapSource Logo
        {
            get
            {
                if (logo == null)
                {
                    using (var s = typeof(Ui).Assembly.GetManifestResourceStream("Linguix.logo.png"))
                    {
                        var bi = new BitmapImage();
                        bi.BeginInit();
                        bi.CacheOption = BitmapCacheOption.OnLoad;
                        bi.StreamSource = s;
                        bi.DecodePixelWidth = 64;
                        bi.EndInit();
                        bi.Freeze();
                        logo = bi;
                    }
                }
                return logo;
            }
        }

        // tray icon at the exact size Windows wants (sharp on any display scaling)
        public static D.Icon TrayIcon()
        {
            int size = System.Windows.Forms.SystemInformation.SmallIconSize.Width;
            using (var s = typeof(Ui).Assembly.GetManifestResourceStream("Linguix.logo.png"))
            using (var src = new D.Bitmap(s))
            using (var bmp = new D.Bitmap(size, size))
            {
                using (var g = D.Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = D.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = D.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(src, 0, 0, size, size);
                }
                IntPtr h = bmp.GetHicon();
                var icon = (D.Icon)D.Icon.FromHandle(h).Clone();
                Native.DestroyIcon(h);
                return icon;
            }
        }

        // Right-to-left only when the text starts with Arabic-script letters (Persian, Pashto...)
        public static FlowDirection DirectionOf(string text)
        {
            foreach (char c in text)
            {
                if (!char.IsLetter(c)) continue;
                return (c >= 0x0590 && c <= 0x08FF) || (c >= 0xFB1D && c <= 0xFEFC) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            }
            return FlowDirection.LeftToRight;
        }

        // a rounded translucent button: [icon  label]
        public static Border Pill(string glyph, string label, string tip, Action onClick, out TextBlock labelBlock)
        {
            var idle = Rgba(38, 255, 255, 255);
            var hover = Rgba(80, 255, 255, 255);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (glyph != null)
                row.Children.Add(new TextBlock
                {
                    Text = glyph, FontFamily = IconFont, FontSize = 12, Foreground = White,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, label.Length > 0 ? 6 : 0, 0)
                });
            labelBlock = new TextBlock { Text = label, FontSize = 12.5, Foreground = White, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(labelBlock);
            var b = new Border
            {
                Child = row, Background = idle, CornerRadius = new CornerRadius(13),
                BorderBrush = Rgba(45, 255, 255, 255), BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 4, 11, 5), Margin = new Thickness(6, 0, 0, 0),
                Cursor = Cursors.Hand, ToolTip = tip
            };
            b.MouseEnter += delegate { b.Background = hover; };
            b.MouseLeave += delegate { b.Background = idle; };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; onClick(); };
            return b;
        }

        // signature footer: a line that fades out at both ends, then one small centred line of text
        public static StackPanel Footer()
        {
            var line = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            line.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
            line.GradientStops.Add(new GradientStop(Color.FromArgb(150, 180, 150, 255), 0.5)); // violet, like the logo
            line.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
            line.Freeze();
            var v = typeof(Ui).Assembly.GetName().Version;
            var text = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Center, FontSize = 10.5, Foreground = Faint,
                Margin = new Thickness(0, 7, 0, 0), TextAlignment = TextAlignment.Center
            };
            text.Inlines.Add(new System.Windows.Documents.Run("Linguix " + v.Major + "." + v.Minor) { FontWeight = FontWeights.SemiBold });
            text.Inlines.Add(new System.Windows.Documents.Run("   \u00B7   Designed & developed by Mohammad Asef   \u00B7   \u00A9 " + DateTime.Now.Year));
            var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            panel.Children.Add(new Border { Height = 1, Background = line, Margin = new Thickness(30, 0, 30, 0) });
            panel.Children.Add(text);
            return panel;
        }

        public static Border Pill(string glyph, string label, string tip, Action onClick)
        {
            TextBlock unused;
            return Pill(glyph, label, tip, onClick, out unused);
        }
    }

    // ------------------------------------------------------------------ glass
    // A borderless window drawn as frosted glass: what is behind the window is captured,
    // blurred, slightly saturated and refreshed a few times per second, so it looks the
    // same with or without Windows transparency effects / energy saver.
    class GlassWindow : Window
    {
        protected const double Shadow = 26;  // room around the card for the drop shadow
        protected readonly Border Card;
        readonly Border glass;
        readonly ImageBrush glassBrush = new ImageBrush { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
        readonly DispatcherTimer refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        double captureHeight;

        public GlassWindow(double width)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Width = width + Shadow * 2;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var radius = new CornerRadius(18);
            var shadow = new Border
            {
                CornerRadius = radius, Background = Ui.Rgba(255, 10, 12, 18),
                Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 8, Direction = 270, Opacity = 0.5, Color = Colors.Black }
            };
            glass = new Border { CornerRadius = radius, Background = glassBrush };

            var tint = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.3, 1) };
            tint.GradientStops.Add(new GradientStop(Color.FromArgb(70, 40, 46, 64), 0));
            tint.GradientStops.Add(new GradientStop(Color.FromArgb(120, 14, 16, 26), 1));
            var shine = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            shine.GradientStops.Add(new GradientStop(Color.FromArgb(34, 255, 255, 255), 0));
            shine.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.35));
            var rim = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            rim.GradientStops.Add(new GradientStop(Color.FromArgb(120, 255, 255, 255), 0));
            rim.GradientStops.Add(new GradientStop(Color.FromArgb(25, 255, 255, 255), 0.5));
            rim.GradientStops.Add(new GradientStop(Color.FromArgb(60, 255, 255, 255), 1));

            var tintLayer = new Border { CornerRadius = radius, Background = tint };
            var shineLayer = new Border { CornerRadius = radius, Background = shine, BorderBrush = rim, BorderThickness = new Thickness(1) };
            Card = new Border { CornerRadius = radius, Background = Brushes.Transparent };

            var stackGrid = new Grid { Margin = new Thickness(Shadow) };
            stackGrid.Children.Add(shadow);
            stackGrid.Children.Add(glass);
            stackGrid.Children.Add(tintLayer);
            stackGrid.Children.Add(shineLayer);
            stackGrid.Children.Add(Card);
            Content = stackGrid;

            // keep this window out of screen captures, so the live backdrop never contains the window itself
            SourceInitialized += delegate
            {
                if (!SelfTest.Running) Native.SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0x11);
            };
            refresh.Tick += delegate { if (!SelfTest.Running) CaptureBackdrop(); };
            IsVisibleChanged += delegate
            {
                if (IsVisible) refresh.Start();
                else { refresh.Stop(); glassBrush.ImageSource = null; }
            };
            // follow the window while it is dragged or grows
            LocationChanged += delegate { if (IsVisible && !SelfTest.Running) CaptureBackdrop(); };
            SizeChanged += delegate { if (IsVisible && !SelfTest.Running) CaptureBackdrop(); };

            // drag the window by any empty part of the card (not buttons or text boxes)
            Card.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2) { if (ResetPosition != null) ResetPosition(); return; }
                for (var d = e.OriginalSource as DependencyObject; d != null && d != Card; d = VisualTreeHelper.GetParent(d))
                {
                    var fe = d as FrameworkElement;
                    if (d is TextBoxBase || (fe != null && fe.Cursor == Cursors.Hand)) return;
                }
                try { DragMove(); Moved = true; } catch { }
            };
        }

        /// <summary>True once the user has dragged the window somewhere else.</summary>
        public bool Moved;
        /// <summary>Double-click on an empty area: back to the default place.</summary>
        protected Action ResetPosition;

        // Places the window (outer top-left in DIPs) and paints the glass before it becomes visible.
        protected void PrepareGlass(double left, double top, double maxCardHeight)
        {
            Left = left;
            Top = top;
            captureHeight = maxCardHeight;
            CaptureBackdrop();
        }

        Matrix ToDevice()
        {
            var src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null) return src.CompositionTarget.TransformToDevice;
            var h = new WindowInteropHelper(this).EnsureHandle();
            return HwndSource.FromHwnd(h).CompositionTarget.TransformToDevice;
        }

        void CaptureBackdrop()
        {
            try
            {
                var m = ToDevice();
                double cardW = Width - Shadow * 2;
                if (IsVisible) captureHeight = Math.Max(140, Card.ActualHeight + 80); // just what's needed (+ room to grow)
                int px = (int)Math.Round((Left + Shadow) * m.M11), py = (int)Math.Round((Top + Shadow) * m.M22);
                int pw = Math.Max(1, (int)Math.Round(cardW * m.M11)), ph = Math.Max(1, (int)Math.Round(captureHeight * m.M22));
                glassBrush.ImageSource = Frost(px, py, pw, ph);
                glassBrush.Viewport = new Rect(0, 0, cardW, captureHeight);
                glassBrush.ViewportUnits = BrushMappingMode.Absolute;
                glassBrush.Stretch = Stretch.Fill;
            }
            catch { }
        }

        // screen pixels -> blurred, more colourful bitmap. Layered windows (this one) are not
        // included by a plain screen copy, so this can run while the window is visible.
        static BitmapSource Frost(int x, int y, int w, int h)
        {
            using (var shot = new D.Bitmap(w, h))
            {
                using (var g = D.Graphics.FromImage(shot))
                    g.CopyFromScreen(x, y, 0, 0, new D.Size(w, h));

                // blur = shrink a lot, then let smooth upscaling spread it back out
                int sw = Math.Max(2, w / 14), sh = Math.Max(2, h / 14);
                using (var small = new D.Bitmap(sw, sh))
                {
                    using (var g = D.Graphics.FromImage(small))
                    {
                        g.InterpolationMode = D.Drawing2D.InterpolationMode.HighQualityBilinear;
                        var attrs = new D.Imaging.ImageAttributes();
                        attrs.SetColorMatrix(Saturate(1.45f, 1.06f));
                        attrs.SetWrapMode(D.Drawing2D.WrapMode.TileFlipXY);
                        g.DrawImage(shot, new D.Rectangle(0, 0, sw, sh), 0, 0, w, h, D.GraphicsUnit.Pixel, attrs);
                    }
                    int mw = Math.Max(2, w / 3), mh = Math.Max(2, h / 3);
                    using (var mid = new D.Bitmap(mw, mh))
                    {
                        using (var g = D.Graphics.FromImage(mid))
                        {
                            g.InterpolationMode = D.Drawing2D.InterpolationMode.HighQualityBicubic;
                            var attrs = new D.Imaging.ImageAttributes();
                            attrs.SetWrapMode(D.Drawing2D.WrapMode.TileFlipXY);
                            g.DrawImage(small, new D.Rectangle(0, 0, mw, mh), 0, 0, sw, sh, D.GraphicsUnit.Pixel, attrs);
                        }
                        return Native.ToBitmapSource(mid);
                    }
                }
            }
        }

        static D.Imaging.ColorMatrix Saturate(float s, float bright)
        {
            const float lr = 0.3086f, lg = 0.6094f, lb = 0.0820f;
            float a = (1 - s) * lr, b = (1 - s) * lg, c = (1 - s) * lb;
            return new D.Imaging.ColorMatrix(new[]
            {
                new[] { (a + s) * bright, a * bright, a * bright, 0, 0 },
                new[] { b * bright, (b + s) * bright, b * bright, 0, 0 },
                new[] { c * bright, c * bright, (c + s) * bright, 0, 0 },
                new float[] { 0, 0, 0, 1, 0 },
                new float[] { 0, 0, 0, 0, 1 }
            });
        }

        // centre horizontally on the monitor under the mouse, at the given fraction of its height
        protected Point PlaceOnMouseMonitor(double fromTop)
        {
            var area = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
            var m = ToDevice();
            m.Invert();
            var tl = m.Transform(new Point(area.Left, area.Top));
            var br = m.Transform(new Point(area.Right, area.Bottom));
            return new Point(tl.X + (br.X - tl.X - Width) / 2, tl.Y + (br.Y - tl.Y) * fromTop - Shadow);
        }

        protected double ScreenBottom()
        {
            var area = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
            var m = ToDevice();
            return area.Bottom / m.M22;
        }
    }
}
