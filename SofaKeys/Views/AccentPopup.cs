using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SofaKeys.Native;
using SofaKeys.Ui;

namespace SofaKeys.Views
{
    /// <summary>
    /// The accents pop-up: a row (or two) of keys above the held key, drawn in the theme's letter-key style.
    /// Never takes focus (same as the keyboard), so the caret stays in the app being typed into.
    /// Closes on a pick, a click outside it, or any other keyboard key.
    /// </summary>
    internal sealed class AccentPopup : Window
    {
        private const int PerRow = 8;
        private readonly NoActivateHelper _helper;
        private readonly Border _frame = new() { CornerRadius = new CornerRadius(12) };
        private readonly WrapPanel _panel = new();
        private readonly List<(KeyButton Button, string Text)> _choices = new();
        private readonly DispatcherTimer _outsidePoll = new() { Interval = TimeSpan.FromMilliseconds(50) };
        private Window? _keyboard;
        private bool _wasDown, _wasRightDown, _wasEscDown;
        private string? _hovered;

        /// <summary>A choice was picked (the text to type).</summary>
        public event Action<string>? Picked;

        public AccentPopup()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            Title = "Accents";
            _helper = new NoActivateHelper(this, dragAndResize: false);

            _frame.SetResourceReference(Border.BackgroundProperty, "KeyboardBg");
            _frame.BorderBrush = ThemeManager.OutlineBrush;
            _frame.BorderThickness = new Thickness(1);
            _frame.Child = _panel;
            Content = _frame;

            _outsidePoll.Tick += (_, _) => CheckClickOutside();
            IsVisibleChanged += (_, _) =>
            {
                if (IsVisible)
                {
                    _wasDown = true; // the button that opened it is still down
                    _wasRightDown = (GetAsyncKeyState(0x02) & 0x8000) != 0;
                    _wasEscDown = (GetAsyncKeyState(0x1B) & 0x8000) != 0;
                    _outsidePoll.Start();
                }
                else _outsidePoll.Stop();
            };
        }

        /// <summary>
        /// Show the choices centred above the key (below it if there's no room), kept inside the work area.
        /// All rects in the keyboard's units (DIPs).
        /// </summary>
        public void ShowFor(Window keyboard, IReadOnlyList<string> choices, Rect key, double keyWidth, double keyHeight,
                            double gap, double textScale, Rect workArea)
        {
            _keyboard = keyboard;
            _frame.BorderBrush = ThemeManager.OutlineBrush;
            _panel.Children.Clear();
            _choices.Clear();
            _hovered = null;
            _panel.MaxWidth = PerRow * (keyWidth + gap) + 1;
            _frame.Padding = new Thickness(gap);

            foreach (string text in choices)
            {
                var b = new KeyButton { Width = keyWidth, Height = keyHeight, Margin = new Thickness(gap / 2) };
                b.SetLook(KeyLook.Char);
                b.SetText(text);
                b.SetAccessibleName(text);
                b.SetRepeat(false);
                b.ApplyScale(keyHeight, textScale);
                string pick = text;
                b.KeyPressed += _ => Picked?.Invoke(pick);
                _panel.Children.Add(b);
                _choices.Add((b, text));
            }

            _frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = _frame.DesiredSize;
            double left = key.Left + key.Width / 2 - size.Width / 2;
            double top = key.Top - size.Height - gap;
            if (top < workArea.Top) top = key.Bottom + gap; // no room above: below the key
            left = Math.Clamp(left, workArea.Left, Math.Max(workArea.Left, workArea.Right - size.Width));
            top = Math.Clamp(top, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - size.Height));
            Left = left;
            Top = top;

            if (!IsVisible) Show();
            _helper.BringToFrontNoActivate(true);
        }

        public void Close2() => Hide(); // Hide rather than Close, so the window can be reused

        /// <summary>The choice under the mouse pointer, if any.</summary>
        public string? ChoiceAtCursor()
        {
            if (!IsVisible) return null;
            foreach (var (button, text) in _choices)
                if (Over(button)) return text;
            return null;
        }

        /// <summary>While dragging from the held key: highlight the choice under the pointer.</summary>
        public void TrackCursor()
        {
            string? over = ChoiceAtCursor();
            if (over == _hovered) return;
            _hovered = over;
            foreach (var (button, text) in _choices) button.SetLook(text == over ? KeyLook.Accent : KeyLook.Char);
        }

        private static bool Over(FrameworkElement e)
        {
            if (!e.IsVisible || !NativeMethods.GetCursorPos(out var pt)) return false;
            try
            {
                var p = e.PointFromScreen(new Point(pt.X, pt.Y));
                return p.X >= 0 && p.Y >= 0 && p.X <= e.ActualWidth && p.Y <= e.ActualHeight;
            }
            catch (InvalidOperationException)
            {
                return false; // not on screen yet
            }
        }

        /// <summary>
        /// Closes without typing on: a left click anywhere that isn't a choice (blank space in the pop-up, on the keyboard,
        /// or anywhere else), a right click anywhere, or Esc on a real keyboard. The pop-up never has focus, so these are
        /// watched rather than received. Clicking a keyboard key also closes it (the keyboard does that) and the key works.
        /// </summary>
        private void CheckClickOutside()
        {
            bool down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
            bool right = (GetAsyncKeyState(0x02) & 0x8000) != 0;
            bool esc = (GetAsyncKeyState(0x1B) & 0x8000) != 0;
            bool close = (down && !_wasDown && !OverChoice()) || (right && !_wasRightDown) || (esc && !_wasEscDown);
            _wasDown = down;
            _wasRightDown = right;
            _wasEscDown = esc;
            if (close) Hide();
        }

        private bool OverChoice()
        {
            foreach (var (button, _) in _choices)
                if (Over(button)) return true;
            return false;
        }

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);
    }
}
