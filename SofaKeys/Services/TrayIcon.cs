using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using SofaKeys.Settings;
using SofaKeys.Ui;
using Forms = System.Windows.Forms;

namespace SofaKeys.Services
{
    /// <summary>Notification-area icon: click to show or hide the keyboard, right-click for the menu.</summary>
    internal sealed class TrayIcon : IDisposable
    {
        private readonly Forms.NotifyIcon _icon;
        private readonly Forms.ContextMenuStrip _menu;

        public event Action? ToggleKeyboard;
        public event Action? OpenSettings;
        public event Action? ExitApp;
#if DEBUG
        public event Action? DebugResetRating;
        public event Action? DebugShowRatingPrompt;
        public event Action? DebugTogglePro;
        public event Action? DebugShowTips;
#endif

        public TrayIcon()
        {
            _icon = new Forms.NotifyIcon
            {
                Text = "Sofa Keyboard",
                Icon = LoadIcon(),
                Visible = true
            };

            _menu = new Forms.ContextMenuStrip
            {
                ShowImageMargin = false,
                ShowCheckMargin = false,
                Padding = new Forms.Padding(4, 6, 4, 6),
                Font = new Font("Segoe UI", 10f, System.Drawing.FontStyle.Regular, GraphicsUnit.Point),
                DropShadowEnabled = true
            };
            Add("Show or hide keyboard", () => ToggleKeyboard?.Invoke(), bold: true);
            Add("Settings", () => OpenSettings?.Invoke());
            _menu.Items.Add(new Forms.ToolStripSeparator());
#if DEBUG
            // Debug builds only (never in the Store build).
            Add("Debug: reset rating prompts", () => DebugResetRating?.Invoke());
            Add("Debug: show rating prompt now", () => DebugShowRatingPrompt?.Invoke());
            Add("Debug: toggle Pro", () => DebugTogglePro?.Invoke());
            Add("Debug: show first-run question", () => DebugShowTips?.Invoke());
            _menu.Items.Add(new Forms.ToolStripSeparator());
#endif
            Add("Exit Sofa Keyboard", () => ExitApp?.Invoke());

            // Colours follow the app theme each time the menu opens; Windows 11 gets rounded corners.
            _menu.Opening += (_, _) =>
            {
                _menu.Renderer = new SleekRenderer(ThemeManager.Active);
                RoundCorners(_menu.Handle);
            };
            _menu.Renderer = new SleekRenderer(ThemeChoice.Light);
            _icon.ContextMenuStrip = _menu;

            _icon.MouseClick += (_, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left) ToggleKeyboard?.Invoke();
            };
        }

        private void Add(string text, Action onClick, bool bold = false)
        {
            var item = new Forms.ToolStripMenuItem(text)
            {
                Padding = new Forms.Padding(10, 7, 22, 7),
                Margin = new Forms.Padding(0, 1, 0, 1)
            };
            if (bold) item.Font = new Font(_menu.Font, System.Drawing.FontStyle.Bold);
            item.Click += (_, _) => onClick();
            _menu.Items.Add(item);
        }

        // ---- Windows 11 rounded menu corners (ignored on Windows 10) ----
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private static void RoundCorners(IntPtr hwnd)
        {
            try
            {
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            }
            catch { }
        }

        /// <summary>Flat menu in the app's colours: rounded hover highlight, thin separators, no gradients or image margin.</summary>
        private sealed class SleekRenderer : Forms.ToolStripRenderer
        {
            private readonly Color _bg, _border, _hover, _line, _fg;

            public SleekRenderer(ThemeChoice look)
            {
                (_bg, _border, _hover, _line, _fg) = look switch
                {
                    ThemeChoice.Dark => (Hex(0x23262E), Hex(0x454A55), Hex(0x2F343E), Hex(0x3A3F49), Hex(0xF1F2F4)),
                    ThemeChoice.Aluminium => (Hex(0xF3F4F6), Hex(0xB9BEC6), Hex(0xE2E5EA), Hex(0xD3D7DD), Hex(0x1E2024)),
                    ThemeChoice.Graphite => (Hex(0x1F2023), Hex(0x3A3C41), Hex(0x2B2C30), Hex(0x2E3034), Hex(0xECEDEF)),
                    ThemeChoice.RetroLight => (Hex(0xFBF7EC), Hex(0xC9BEA2), Hex(0xF1E8D6), Hex(0xDCD2BA), Hex(0x3B3528)),
                    ThemeChoice.RetroDark => (Hex(0x3A302A), Hex(0x5E5047), Hex(0x43382F), Hex(0x4A3E36), Hex(0xEDE3D0)),
                    ThemeChoice.HiFiDark => (Hex(0x2E2A26), Hex(0x5A5048), Hex(0x36312C), Hex(0x3D3630), Hex(0xE2C48A)),
                    _ => (Hex(0xFFFFFF), Hex(0xD5DAE2), Hex(0xEEF1F6), Hex(0xE3E7ED), Hex(0x14161B))
                };
            }

            private static Color Hex(int rgb) => Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

            protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e)
            {
                using var b = new SolidBrush(_bg);
                e.Graphics.FillRectangle(b, e.AffectedBounds);
            }

            protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
            {
                using var p = new Pen(_border);
                var r = e.AffectedBounds;
                e.Graphics.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
            }

            protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected || !e.Item.Enabled) return;
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new Rectangle(2, 0, e.Item.Width - 4, e.Item.Height - 1);
                using var path = Rounded(r, 6);
                using var b = new SolidBrush(_hover);
                g.FillPath(b, path);
            }

            protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = _fg;
                base.OnRenderItemText(e);
            }

            protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
            {
                int y = e.Item.Height / 2;
                using var p = new Pen(_line);
                e.Graphics.DrawLine(p, 10, y, e.Item.Width - 10, y);
            }

            private static GraphicsPath Rounded(Rectangle r, int radius)
            {
                int d = radius * 2;
                var path = new GraphicsPath();
                path.AddArc(r.X, r.Y, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                return path;
            }
        }

        private static Icon LoadIcon()
        {
            try
            {
                var info = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/SofaKeys.ico"));
                if (info != null) return new Icon(info.Stream);
            }
            catch { }
            return SystemIcons.Application;
        }

        public void Dispose()
        {
            _icon.Visible = false;
            _icon.Dispose();
            _menu.Dispose();
        }
    }
}
