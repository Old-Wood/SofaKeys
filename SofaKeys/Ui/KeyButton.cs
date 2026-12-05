using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SofaKeys.Ui
{
    internal enum KeyLook { Char, Mod, Accent, Hotkey, Space, Enter }

    /// <summary>
    /// One on-screen key. A RepeatButton that never takes focus, so the app you're typing into keeps it.
    /// Raises <see cref="KeyPressed"/> on press, and again while held if repeating is allowed.
    /// </summary>
    internal sealed class KeyButton : RepeatButton
    {
        private readonly TextBlock _main = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
        private readonly TextBlock _sub = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, FontWeight = FontWeights.Medium, Opacity = 0.85 }; // corner symbols: bright enough to read from the sofa
        private readonly System.Windows.Shapes.Path _icon = new() { Stretch = Stretch.Uniform, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center };
        private readonly StackPanel _iconStack = new() { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch, Visibility = Visibility.Collapsed };
        // Small dot in the top-right corner: this key has accents or extra symbols on a long press.
        private readonly System.Windows.Shapes.Ellipse _dot = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        private Point _downAt;
        private bool _deferred;
        private bool _hasCaption;
        private bool _fresh;
        private bool _holdFired;
        private DispatcherTimer? _holdTimer;
        private KeyLook _look = KeyLook.Char;
        private string _rawMain = "", _rawSub = "", _rawCaption = "";

        /// <summary>
        /// Optional long-press action. Return true if it ran; the key then stops repeating until released.
        /// </summary>
        public Func<bool>? HoldAction { get; set; }

        /// <summary>How long the key must be held before <see cref="HoldAction"/> runs.</summary>
        public int HoldDelayMs { get; set; } = 1000;

        /// <summary>Argument is true for auto-repeat while held.</summary>
        public event Action<bool>? KeyPressed;

        /// <summary>After <see cref="HoldAction"/> ran: the mouse moved while still held (for highlighting a pop-up choice).</summary>
        public event Action? HeldDrag;
        /// <summary>After <see cref="HoldAction"/> ran: the mouse button was let go.</summary>
        public event Action? HeldRelease;

        /// <summary>
        /// Long-press keys (accents): type on release rather than on press, so a hold can open the pop-up instead.
        /// Moving more than <see cref="HoldMoveLimit"/> key widths before the hold time cancels the hold (it isn't a hold).
        /// </summary>
        public bool DeferToRelease
        {
            get => _deferred;
            set { _deferred = value; ClickMode = value ? ClickMode.Release : ClickMode.Press; }
        }

        /// <summary>Movement, in key widths, that stops a press counting as a hold. Shared with gestures when they're built.</summary>
        public const double HoldMoveLimit = 0.3;

        /// <summary>Scale of the main label relative to key height.</summary>
        public double LabelRatio { get; set; } = 0.36;

        public KeyButton()
        {
            Focusable = false;
            IsTabStop = false;
            ClickMode = ClickMode.Press;
            Style = (Style)Application.Current.Resources["KeyButtonStyle"];

            var grid = new Grid();
            grid.Children.Add(_sub);
            grid.Children.Add(_main);
            _iconStack.Children.Add(_icon);
            grid.Children.Add(_iconStack);
            grid.Children.Add(_dot);
            Content = grid;
            _dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "FgMuted");
            _icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Fg");
            _main.SetResourceReference(TextBlock.FontFamilyProperty, "KeyFont");
            _sub.SetResourceReference(TextBlock.FontFamilyProperty, "KeyFont");
            SetLook(KeyLook.Char);
        }

        public void SetText(string main, string sub = "")
        {
            _rawMain = main;
            _rawSub = sub;
            _main.Text = Caps(main);
            _sub.Text = Caps(sub);
        }

        /// <summary>Retro themes show legends in capitals. Display only: the key still types the right case.</summary>
        private static string Caps(string s) => ThemeManager.KeyCaps ? s.ToUpperInvariant() : s;

        /// <summary>Re-apply the stored text after a theme change (capitals on or off).</summary>
        public void RefreshCaps()
        {
            _main.Text = Caps(_rawMain);
            _sub.Text = Caps(_rawSub);
            if (_iconStack.Children.Count > 1) ((TextBlock)_iconStack.Children[1]).Text = Caps(_rawCaption);
        }

        public void SetIcon(Geometry icon, string caption)
        {
            _icon.Data = icon;
            _main.Visibility = Visibility.Collapsed;
            _sub.Visibility = Visibility.Collapsed;
            _iconStack.Visibility = Visibility.Visible;
            if (_iconStack.Children.Count == 1)
            {
                // Captions can wrap onto a second line (long names like "App switcher"), then trim with "…".
                var tb = new TextBlock
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    FontWeight = FontWeights.SemiBold,
                    Opacity = 0.85
                };
                tb.SetResourceReference(TextBlock.FontFamilyProperty, "KeyFont");
                _iconStack.Children.Add(tb);
            }
            var label = (TextBlock)_iconStack.Children[1];
            _hasCaption = !string.IsNullOrEmpty(caption);
            _rawCaption = caption;
            label.Text = Caps(caption);
            label.Visibility = _hasCaption ? Visibility.Visible : Visibility.Collapsed;
        }

        public void SetLook(KeyLook look)
        {
            _look = look;
            var (bg, fg, icon) = look switch
            {
                KeyLook.Mod => ("ModBg", "Fg", "Fg"),
                KeyLook.Accent => ("Accent", "OnAccent", "OnAccent"),
                KeyLook.Hotkey => ("HotkeyBg", "HotkeyFg", "HotkeyIcon"),
                KeyLook.Space => ("SpaceBg", "Fg", "Fg"),
                KeyLook.Enter => ("EnterBg", "EnterFg", "EnterFg"),
                _ => ("KeyBg", "Fg", "Fg")
            };
            SetResourceReference(BackgroundProperty, bg);
            SetResourceReference(ForegroundProperty, fg);
            _icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, icon);
        }

        public KeyLook Look => _look;

        public void SetRepeat(bool allowed)
        {
            Delay = allowed ? 450 : 100000000;
            Interval = allowed ? 45 : 100000000;
        }

        public void SetAccessibleName(string name) => AutomationProperties.SetName(this, name);

        /// <summary>Show or hide the long-press dot.</summary>
        public void ShowDot(bool on) => _dot.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

        /// <summary>Resize labels to fit the current key height.</summary>
        public void ApplyScale(double keyHeight, double textScale)
        {
            double main = Math.Max(9, keyHeight * LabelRatio * textScale);
            _main.FontSize = main;
            _sub.FontSize = Math.Max(9, keyHeight * 0.22 * textScale);
            _sub.Margin = new Thickness(keyHeight * 0.14, keyHeight * 0.1, 0, 0);
            _dot.Width = _dot.Height = Math.Max(3, keyHeight * 0.12);
            _dot.Margin = new Thickness(0, keyHeight * 0.1, keyHeight * 0.1, 0);
            // Icon-only hotkeys get a bigger icon to fill the space the caption would use.
            double iconSize = Math.Max(12, keyHeight * (_hasCaption ? 0.38 : 0.5) * textScale);
            _icon.Width = iconSize;
            _icon.Height = iconSize;
            if (_iconStack.Children.Count > 1)
            {
                var caption = (TextBlock)_iconStack.Children[1];
                caption.FontSize = Math.Max(9, keyHeight * 0.19 * textScale);
                caption.LineHeight = caption.FontSize * 1.15;
                caption.MaxHeight = caption.LineHeight * 2 + 1; // two lines at most
                caption.Margin = new Thickness(keyHeight * 0.08, keyHeight * 0.08, keyHeight * 0.08, 0);
            }
        }

        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            _fresh = true;
            _downAt = e.GetPosition(this);
            base.OnPreviewMouseLeftButtonDown(e);
        }

        protected override void OnPreviewMouseMove(MouseEventArgs e)
        {
            base.OnPreviewMouseMove(e);
            if (!IsPressed || HoldAction == null) return;
            if (_holdFired) { HeldDrag?.Invoke(); return; }
            // Moved too far before the hold time: not a hold.
            var p = e.GetPosition(this);
            if (_holdTimer?.IsEnabled == true && (p - _downAt).Length > HoldMoveLimit * Math.Max(1, ActualWidth)) _holdTimer.Stop();
        }

        protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            bool held = _holdFired && HoldAction != null;
            base.OnPreviewMouseLeftButtonUp(e);
            if (held) HeldRelease?.Invoke();
        }

        protected override void OnPreviewTouchDown(TouchEventArgs e)
        {
            _fresh = true;
            base.OnPreviewTouchDown(e);
        }

        protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsPressedChanged(e);
            if (IsPressed)
            {
                _holdFired = false;
                if (HoldAction == null) return;
                if (_holdTimer == null)
                {
                    _holdTimer = new DispatcherTimer();
                    _holdTimer.Tick += (_, _) =>
                    {
                        _holdTimer!.Stop();
                        if (IsPressed && HoldAction != null && HoldAction()) _holdFired = true;
                    };
                }
                _holdTimer.Interval = TimeSpan.FromMilliseconds(HoldDelayMs);
                _holdTimer.Start();
            }
            else
            {
                _holdTimer?.Stop();
            }
        }

        protected override void OnClick()
        {
            bool repeat = IsPressed && !_fresh;
            _fresh = false;
            base.OnClick();
            if (_holdFired) return; // long-press already handled; don't keep repeating
            KeyPressed?.Invoke(repeat);
        }
    }
}
