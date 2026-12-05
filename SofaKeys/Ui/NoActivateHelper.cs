using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using SofaKeys.Native;

namespace SofaKeys.Ui
{
    /// <summary>
    /// Makes a WPF window behave like an on-screen keyboard:
    /// clicking it never steals focus from the app you're typing in,
    /// it stays out of Alt+Tab, and (optionally) empty areas drag it and the edges resize it.
    /// </summary>
    internal sealed class NoActivateHelper
    {
        private const int WM_NCLBUTTONDBLCLK = 0x00A3;
        private readonly Window _window;
        private readonly bool _dragAndResize;
        private readonly double _resizeBorder;

        public IntPtr Handle { get; private set; }

        /// <summary>Raised when the user finishes moving or resizing the window.</summary>
        public event Action? MoveOrResizeEnded;

        /// <summary>Raised when the window is clicked anywhere (keys, bar or edges), just after the click.</summary>
        public event Action? Pressed;

        public NoActivateHelper(Window window, bool dragAndResize, double resizeBorder = 12)
        {
            _window = window;
            _dragAndResize = dragAndResize;
            _resizeBorder = resizeBorder;
            window.SourceInitialized += OnSourceInitialized;
        }

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            Handle = new WindowInteropHelper(_window).Handle;
            NativeMethods.AddExStyle(Handle, NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW);
            NativeMethods.RemoveExStyle(Handle, NativeMethods.WS_EX_APPWINDOW);
            HwndSource.FromHwnd(Handle)?.AddHook(WndProc);
        }

        /// <summary>Raise above other windows without taking focus.</summary>
        public void BringToFrontNoActivate(bool keepTopmost) => Raise(Handle, keepTopmost);

        /// <summary>
        /// Raise any window above the others without activating it. Without keepTopmost it lands at the top of the
        /// normal windows, so the next app you click can still come in front of it.
        /// </summary>
        public static void Raise(IntPtr hwnd, bool keepTopmost)
        {
            if (hwnd == IntPtr.Zero) return;
            const uint flags = NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW;
            NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0, flags);
            if (!keepTopmost) NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_NOTOPMOST, 0, 0, 0, 0, flags);
        }

        /// <summary>Put this window directly under another one (no activation), so the pair shows together.</summary>
        public void PlaceUnder(IntPtr above)
        {
            if (Handle == IntPtr.Zero || above == IntPtr.Zero) return;
            const uint flags = NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE;
            NativeMethods.SetWindowPos(Handle, above, 0, 0, 0, 0, flags);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            switch (msg)
            {
                case NativeMethods.WM_MOUSEACTIVATE:
                    handled = true;
                    if (Pressed != null) _window.Dispatcher.InvokeAsync(() => Pressed?.Invoke());
                    return new IntPtr(NativeMethods.MA_NOACTIVATE);

                case WM_NCLBUTTONDBLCLK:
                    // Stop double-clicking the background from maximising the keyboard.
                    if (_dragAndResize) { handled = true; return IntPtr.Zero; }
                    break;

                case NativeMethods.WM_NCHITTEST:
                    if (!_dragAndResize) break;
                    handled = true;
                    return new IntPtr(HitTest(lParam));

                case NativeMethods.WM_EXITSIZEMOVE:
                    MoveOrResizeEnded?.Invoke();
                    break;
            }
            return IntPtr.Zero;
        }

        private int HitTest(IntPtr lParam)
        {
            long lp = lParam.ToInt64();
            int sx = unchecked((short)(lp & 0xFFFF));
            int sy = unchecked((short)((lp >> 16) & 0xFFFF));
            Point p;
            try { p = _window.PointFromScreen(new Point(sx, sy)); }
            catch { return NativeMethods.HTCLIENT; }

            double w = _window.ActualWidth, h = _window.ActualHeight, b = _resizeBorder;
            bool left = p.X < b, right = p.X > w - b, top = p.Y < b, bottom = p.Y > h - b;
            if (top && left) return NativeMethods.HTTOPLEFT;
            if (top && right) return NativeMethods.HTTOPRIGHT;
            if (bottom && left) return NativeMethods.HTBOTTOMLEFT;
            if (bottom && right) return NativeMethods.HTBOTTOMRIGHT;
            if (left) return NativeMethods.HTLEFT;
            if (right) return NativeMethods.HTRIGHT;
            if (top) return NativeMethods.HTTOP;
            if (bottom) return NativeMethods.HTBOTTOM;

            // Over a key or button: let WPF handle the click. Anywhere else: drag the window.
            var hit = _window.InputHitTest(p) as DependencyObject;
            while (hit != null)
            {
                if (hit is ButtonBase || hit is System.Windows.Controls.Primitives.TextBoxBase) return NativeMethods.HTCLIENT;
                hit = hit is Visual || hit is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(hit) : LogicalTreeHelper.GetParent(hit);
            }
            return NativeMethods.HTCAPTION;
        }
    }
}
