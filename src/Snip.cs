// Capture text from the screen: freeze the screen, drag a box around subtitles / text in an image,
// and Windows' built-in OCR reads it.

using System;
using File = System.IO.File;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using D = System.Drawing;

namespace Linguix
{
    static class Ocr
    {
        public static Task<T> AsTask<T>(Windows.Foundation.IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = (o, s) =>
            {
                if (s == Windows.Foundation.AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                else tcs.TrySetException(new Exception("OCR step " + s));
            };
            return tcs.Task;
        }

        // Reads English text from a bitmap. Small text (like subtitles) is enlarged first for better accuracy.
        public static async Task<string> ReadAsync(D.Bitmap bmp)
        {
            var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"))
                         ?? Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null) throw new Exception("Windows OCR for English is not installed.");

            int scale = bmp.Height < 60 ? 3 : bmp.Height < 160 ? 2 : 1;
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Linguix_ocr.png");
            using (var big = new D.Bitmap(bmp.Width * scale + 20, bmp.Height * scale + 20))
            {
                using (var g = D.Graphics.FromImage(big))
                {
                    g.Clear(D.Color.FromArgb(bmp.GetPixel(0, 0).ToArgb()));
                    g.InterpolationMode = D.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(bmp, 10, 10, bmp.Width * scale, bmp.Height * scale);
                }
                big.Save(path, D.Imaging.ImageFormat.Png);
            }
            try
            {
                var file = await AsTask(Windows.Storage.StorageFile.GetFileFromPathAsync(path));
                using (var stream = await AsTask(file.OpenAsync(Windows.Storage.FileAccessMode.Read)))
                {
                    var decoder = await AsTask(Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream));
                    var soft = await AsTask(decoder.GetSoftwareBitmapAsync());
                    var result = await AsTask(engine.RecognizeAsync(soft));
                    var sb = new System.Text.StringBuilder();
                    foreach (var line in result.Lines) sb.Append(line.Text).Append(' ');
                    return sb.ToString().Trim();
                }
            }
            finally { try { File.Delete(path); } catch { } }
        }
    }

    class SnipOverlay : Window
    {
        readonly D.Bitmap screen;
        readonly D.Rectangle virtualPx;
        readonly double scaleX, scaleY;
        readonly Canvas canvas = new Canvas();
        readonly System.Windows.Shapes.Path dim;
        readonly Rectangle box;
        readonly Border hint;
        Point start;
        bool dragging;
        readonly Action<D.Bitmap> onDone;

        public SnipOverlay(Action<D.Bitmap> done)
        {
            onDone = done;
            virtualPx = System.Windows.Forms.SystemInformation.VirtualScreen;
            screen = new D.Bitmap(virtualPx.Width, virtualPx.Height);
            using (var g = D.Graphics.FromImage(screen))
                g.CopyFromScreen(virtualPx.X, virtualPx.Y, 0, 0, virtualPx.Size);

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Cursor = Cursors.Cross;
            WindowStartupLocation = WindowStartupLocation.Manual;

            var helper = new WindowInteropHelper(this);
            helper.EnsureHandle();
            var m = HwndSource.FromHwnd(helper.Handle).CompositionTarget.TransformFromDevice;
            scaleX = 1 / m.M11; scaleY = 1 / m.M22;
            Left = virtualPx.X * m.M11; Top = virtualPx.Y * m.M22;
            Width = virtualPx.Width * m.M11; Height = virtualPx.Height * m.M22;

            var img = new Image { Source = Native.ToBitmapSource(screen), Width = Width, Height = Height, Stretch = Stretch.Fill };
            canvas.Children.Add(img);
            dim = new System.Windows.Shapes.Path { Fill = Ui.Rgba(120, 0, 0, 0), Data = new RectangleGeometry(new Rect(0, 0, Width, Height)) };
            canvas.Children.Add(dim);
            box = new Rectangle { Stroke = Ui.Accent, StrokeThickness = 2, RadiusX = 4, RadiusY = 4, Visibility = Visibility.Collapsed };
            canvas.Children.Add(box);

            // instructions, centred at the top of the screen under the mouse
            hint = new Border
            {
                Background = Ui.Rgba(200, 20, 22, 32), CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 8, 16, 9),
                BorderBrush = Ui.Rgba(60, 255, 255, 255), BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = "Drag a box around the text you want to translate     ·     Esc to cancel",
                    Foreground = Ui.White, FontSize = 14, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI")
                }
            };
            canvas.Children.Add(hint);
            var cursor = System.Windows.Forms.Cursor.Position;
            var area = System.Windows.Forms.Screen.FromPoint(cursor).Bounds;
            hint.Loaded += delegate
            {
                Canvas.SetLeft(hint, (area.X - virtualPx.X + area.Width / 2.0) * m.M11 - hint.ActualWidth / 2);
                Canvas.SetTop(hint, (area.Y - virtualPx.Y) * m.M22 + 24);
            };
            Content = canvas;

            MouseLeftButtonDown += (s, e) => { start = e.GetPosition(canvas); dragging = true; CaptureMouse(); hint.Visibility = Visibility.Collapsed; };
            MouseMove += (s, e) => { if (dragging) UpdateBox(e.GetPosition(canvas)); };
            MouseLeftButtonUp += (s, e) => { if (dragging) Finish(e.GetPosition(canvas)); };
            MouseRightButtonUp += delegate { Cancel(); };
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Cancel(); };
            Deactivated += delegate { if (IsVisible) Cancel(); };
        }

        Rect Selection(Point p)
        {
            return new Rect(Math.Min(start.X, p.X), Math.Min(start.Y, p.Y), Math.Abs(p.X - start.X), Math.Abs(p.Y - start.Y));
        }

        void UpdateBox(Point p)
        {
            var r = Selection(p);
            box.Visibility = Visibility.Visible;
            Canvas.SetLeft(box, r.X); Canvas.SetTop(box, r.Y);
            box.Width = r.Width; box.Height = r.Height;
            dim.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, Width, Height)), new RectangleGeometry(r));
        }

        void Finish(Point p)
        {
            dragging = false;
            ReleaseMouseCapture();
            var r = Selection(p);
            D.Bitmap crop = null;
            if (r.Width >= 6 && r.Height >= 6)
            {
                var px = new D.Rectangle((int)(r.X * scaleX), (int)(r.Y * scaleY), (int)Math.Ceiling(r.Width * scaleX), (int)Math.Ceiling(r.Height * scaleY));
                px.Intersect(new D.Rectangle(0, 0, screen.Width, screen.Height));
                if (px.Width > 2 && px.Height > 2) crop = screen.Clone(px, screen.PixelFormat);
            }
            CloseAndFree();
            if (crop != null) onDone(crop);
        }

        void Cancel() { CloseAndFree(); }

        void CloseAndFree()
        {
            if (!IsVisible) return;
            Hide();
            Close();
            screen.Dispose();
            Native.TrimMemory();
        }
    }
}
