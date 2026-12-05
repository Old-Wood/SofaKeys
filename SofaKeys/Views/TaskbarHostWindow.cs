using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SofaKeys.Ui;

namespace SofaKeys.Views
{
    /// <summary>
    /// Gives Sofa Keyboard a permanent taskbar button (to open from, and to right-click > Pin).
    /// The keyboard itself can't own the button because it must never take focus, so this
    /// invisible window sits minimised in the taskbar instead. Clicking the button "restores" it;
    /// we catch that, minimise it straight back and toggle the keyboard.
    ///
    /// Hover preview: instead of a blank live thumbnail, Windows is given a picture of a keyboard
    /// drawn in the current theme. It's drawn offscreen, cached, and only redrawn when the theme changes.
    /// </summary>
    internal sealed class TaskbarHostWindow : Window
    {
        private const int WM_DWMSENDICONICTHUMBNAIL = 0x0323;
        private const int DWMWA_FORCE_ICONIC_REPRESENTATION = 7;
        private const int DWMWA_HAS_ICONIC_BITMAP = 10;
        private const int DWMWA_DISALLOW_PEEK = 11;

        private const int PreviewWidth = 480, PreviewHeight = 180;

        private bool _ready;
        private IntPtr _hwnd;
        private BitmapSource? _cached;
        private int _cachedVersion = -1;

        /// <summary>The taskbar button was clicked.</summary>
        public event Action? Clicked;

        public TaskbarHostWindow()
        {
            Title = "Sofa Keyboard";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Opacity = 0;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = true;
            ShowActivated = false;
            Width = 1;
            Height = 1;
            Left = -32000;
            Top = -32000;
            WindowStartupLocation = WindowStartupLocation.Manual;

            try
            {
                Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/SofaKeys.ico"));
            }
            catch
            {
                // Falls back to the exe icon.
            }

            ThemeManager.Changed += () =>
            {
                _cached = null;
                if (_hwnd != IntPtr.Zero) DwmInvalidateIconicBitmaps(_hwnd);
            };
        }

        /// <summary>Show the taskbar button.</summary>
        public void ShowInTaskbarMinimised()
        {
            WindowState = WindowState.Minimized;
            Show();
            _ready = true;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hwnd = new WindowInteropHelper(this).Handle;
            try
            {
                SetDwmFlag(DWMWA_FORCE_ICONIC_REPRESENTATION, true);
                SetDwmFlag(DWMWA_HAS_ICONIC_BITMAP, true);
                SetDwmFlag(DWMWA_DISALLOW_PEEK, true); // hovering the thumbnail shouldn't blank the screen
                HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
            }
            catch (Exception ex)
            {
                Services.Log.Error("Taskbar preview setup", ex);
            }
        }

        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            if (!_ready || WindowState == WindowState.Minimized) return;

            // Back to the taskbar straight away. Minimising hands focus back to the app the user was in.
            WindowState = WindowState.Minimized;
            Dispatcher.InvokeAsync(() => Clicked?.Invoke());
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_DWMSENDICONICTHUMBNAIL) return IntPtr.Zero;
            long lp = lParam.ToInt64();
            int maxWidth = (int)((lp >> 16) & 0xFFFF);
            int maxHeight = (int)(lp & 0xFFFF);
            try
            {
                SendThumbnail(maxWidth, maxHeight);
            }
            catch (Exception ex)
            {
                Services.Log.Error("Taskbar preview", ex);
            }
            handled = true;
            return IntPtr.Zero;
        }

        private void SendThumbnail(int maxWidth, int maxHeight)
        {
            if (maxWidth <= 0 || maxHeight <= 0) return;
            if (_cached == null || _cachedVersion != ThemeManager.Version)
            {
                _cached = RenderPreview();
                _cachedVersion = ThemeManager.Version;
            }

            // Fit inside the size Windows asked for, keeping the shape.
            double scale = Math.Min((double)maxWidth / PreviewWidth, (double)maxHeight / PreviewHeight);
            int w = Math.Max(1, (int)(PreviewWidth * scale));
            int h = Math.Max(1, (int)(PreviewHeight * scale));
            BitmapSource src = _cached;
            if (w != PreviewWidth || h != PreviewHeight)
            {
                var scaled = new TransformedBitmap(_cached, new ScaleTransform((double)w / PreviewWidth, (double)h / PreviewHeight));
                src = new FormatConvertedBitmap(scaled, PixelFormats.Pbgra32, null, 0);
                w = src.PixelWidth;
                h = src.PixelHeight;
            }

            // 32 bpp top-down DIB with premultiplied alpha (Pbgra32 is already premultiplied BGRA).
            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = w,
                    biHeight = -h,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0
                }
            };
            IntPtr hbmp = CreateDIBSection(IntPtr.Zero, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
            if (hbmp == IntPtr.Zero) return;
            try
            {
                src.CopyPixels(Int32Rect.Empty, bits, w * h * 4, w * 4);
                DwmSetIconicThumbnail(_hwnd, hbmp, 0);
            }
            finally
            {
                DeleteObject(hbmp);
            }
        }

        /// <summary>Draws a small keyboard in the current theme's colours (no window capture).</summary>
        private static BitmapSource RenderPreview()
        {
            var r = Application.Current.Resources;
            Brush B(string key) => r[key] as Brush ?? Brushes.Gray;
            double corner = r["KeyCorner"] is CornerRadius cr ? Math.Min(cr.TopLeft, 8) * 0.6 : 6;
            bool caps = ThemeManager.KeyCaps;
            var font = r["KeyFont"] as FontFamily ?? new FontFamily("Segoe UI");
            var face = new Typeface(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                // Case
                var frame = new Rect(0, 0, PreviewWidth, PreviewHeight);
                dc.DrawRoundedRectangle(B("KeyboardBg"), null, frame, 14, 14);
                dc.DrawRoundedRectangle(B("KeyboardTexture"), null, frame, 14, 14);

                // Five rows of keys, with a hotkey column on the right
                string[] rows = { "1234567890", "qwertyuiop", "asdfghjkl", "zxcvbnm,.", "" };
                const double pad = 12, gap = 4;
                double hotW = 46;
                double keysW = PreviewWidth - pad * 2 - hotW - gap;
                double rowH = (PreviewHeight - pad * 2 - gap * 4) / 5;
                double unit = (keysW - gap * 12) / 13;
                var shadow = B("KeyShadow");

                void Key(double x, double y, double w, Brush bg, string label, Brush fg)
                {
                    var rect = new Rect(x, y, w, rowH - 2);
                    dc.DrawRoundedRectangle(shadow, null, new Rect(x, y + 2, w, rowH - 2), corner, corner);
                    dc.DrawRoundedRectangle(bg, null, rect, corner, corner);
                    if (label.Length == 0) return;
                    var text = new FormattedText(caps ? label.ToUpperInvariant() : label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                        face, rowH * 0.42, fg, 1.0);
                    dc.DrawText(text, new Point(x + (w - text.Width) / 2, y + (rowH - 2 - text.Height) / 2));
                }

                for (int row = 0; row < 5; row++)
                {
                    double y = pad + row * (rowH + gap);
                    double x = pad;
                    if (row == 4)
                    {
                        Key(x, y, unit * 2 + gap, B("ModBg"), "", B("Fg"));
                        x += unit * 2 + gap * 2;
                        Key(x, y, unit * 8 + gap * 7, B("SpaceBg"), "", B("Fg"));
                        x += unit * 8 + gap * 8;
                        for (int i = 0; i < 3; i++) { Key(x, y, unit, B("ModBg"), "", B("Fg")); x += unit + gap; }
                        continue;
                    }
                    double lead = row == 0 ? 0 : row == 1 ? 0.5 : row == 2 ? 0.8 : 1.3;
                    if (lead > 0) { Key(x, y, unit * lead + gap * (lead > 1 ? 1 : 0), B("ModBg"), "", B("Fg")); x += unit * lead + gap * (lead > 1 ? 2 : 1); }
                    foreach (char c in rows[row]) { Key(x, y, unit, B("KeyBg"), c.ToString(), B("Fg")); x += unit + gap; }
                    double rest = pad + keysW - x;
                    if (rest > 4) Key(x, y, rest, row == 2 ? B("EnterBg") : B("ModBg"), "", B("Fg"));
                }

                // Hotkeys
                double hx = PreviewWidth - pad - hotW;
                double hotH = (PreviewHeight - pad * 2 - gap * 3) / 4;
                for (int i = 0; i < 4; i++)
                {
                    double y = pad + i * (hotH + gap);
                    dc.DrawRoundedRectangle(shadow, null, new Rect(hx, y + 2, hotW, hotH - 2), corner, corner);
                    dc.DrawRoundedRectangle(B("HotkeyBg"), null, new Rect(hx, y, hotW, hotH - 2), corner, corner);
                    dc.DrawEllipse(null, new Pen(B("HotkeyIcon"), 2), new Point(hx + hotW / 2, y + (hotH - 2) / 2), hotH * 0.18, hotH * 0.18);
                }
            }

            var rtb = new RenderTargetBitmap(PreviewWidth, PreviewHeight, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            rtb.Freeze();
            return rtb;
        }

        private void SetDwmFlag(int attribute, bool value)
        {
            int v = value ? 1 : 0;
            DwmSetWindowAttribute(_hwnd, attribute, ref v, sizeof(int));
        }

        // ---- Interop ----

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize;
            public int biWidth;
            public int biHeight;
            public short biPlanes;
            public short biBitCount;
            public int biCompression;
            public int biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public int biClrUsed;
            public int biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public int bmiColors;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetIconicThumbnail(IntPtr hwnd, IntPtr hbmp, int flags);

        [DllImport("dwmapi.dll")]
        private static extern int DwmInvalidateIconicBitmaps(IntPtr hwnd);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr bits, IntPtr hSection, uint offset);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr hObject);
    }
}
