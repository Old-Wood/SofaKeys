using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using SofaKeys.Input;
using SofaKeys.Layouts;
using SofaKeys.Settings;
using SofaKeys.Ui;

namespace SofaKeys.Views
{
    /// <summary>
    /// The on-screen keyboard. Built in code so the layout can change live with settings
    /// (number pad, hotkeys, extra keys, UK/US). Never takes focus.
    /// </summary>
    public partial class KeyboardWindow : Window
    {
        // Proportions, in "row heights" (one key row = 1.0)
        private const double ToolbarRows = 0.68; // top bar buttons are big enough to hit from the sofa
        private const double SuggestRows = 0.72;
        private const double ChromeRows = 0.45;   // padding and gaps
        private const double NumpadUnits = 4.35;  // includes the gap before it
        private const double HotkeyUnits = 1.65;
        private const double SidePadUnits = 0.6;

        private readonly AppSettings _settings;
        private readonly KeyboardController _controller;
        private readonly NoActivateHelper _helper;
        private readonly Action _requestSave;

        private readonly List<(KeyButton Button, KeyDef Def)> _keys = new();
        private readonly List<KeyButton> _allButtons = new();
        private readonly List<Button> _toolbarButtons = new();
        private readonly Button[] _suggestions = new Button[3];
        private Button? _pinButton, _autoButton, _bubbleButton, _emojiButton, _voiceButton, _testFreshButton, _testFreeButton;
        private TextBlock? _title;
        private double _mainUnits = 14.5;
        private bool _lastCaps;
        private readonly DispatcherTimer _capsPoll;

        // "See-through when not in use": watch the cursor and fade after it has been away for a moment.
        private const int FadeDelayMs = 1200;
        private readonly DispatcherTimer _fadePoll = new() { Interval = TimeSpan.FromMilliseconds(200) };
        private DateTime _lastHover = DateTime.UtcNow;
        private bool _faded;

        // Window outline
        private double _corner = 20;
        private double _lastGap = 6;
        private (double, double, double, double, double, double) _shapeKey;

        internal event Action? HideRequested;
        internal event Action? SettingsRequested;

        internal KeyboardController Controller => _controller;
        internal NoActivateHelper Helper => _helper;

        internal KeyboardWindow(AppSettings settings, KeyboardController controller, Action requestSave)
        {
            InitializeComponent();
            _settings = settings;
            _controller = controller;
            _requestSave = requestSave;
            _helper = new NoActivateHelper(this, dragAndResize: true);
            _helper.MoveOrResizeEnded += () =>
            {
                // A drag on an edge makes it a custom size, so Quick size no longer highlights a preset.
                bool resized = Math.Abs(Width - (_settings.WindowWidth ?? Width)) > 1 || Math.Abs(Height - (_settings.WindowHeight ?? Height)) > 1;
                SavePlacement();
                if (resized && _settings.QuickSize != QuickSize.Custom) _settings.QuickSize = QuickSize.Custom;
            };

            BuildToolbar();
            BuildSuggestionBar();
            Rebuild();
            ApplyAppearance();

            _controller.StateChanged += RefreshLabels;
            _controller.SuggestionsChanged += ShowSuggestions;
            _settings.PropertyChanged += OnSettingChanged;
            ThemeManager.Changed += () =>
            {
                Outline.Stroke = ThemeManager.OutlineBrush;
                ApplySplitLook(_lastGap);
                foreach (var b in _allButtons) b.RefreshCaps(); // Retro shows legends in capitals
            };
            Outline.Stroke = ThemeManager.OutlineBrush;
            Services.ProService.Changed += () => Dispatcher.InvokeAsync(UpdateTitle);
            SizeChanged += (_, _) => Rescale();
            Root.LayoutUpdated += (_, _) => UpdateShape();

            // Caps Lock can change from a physical keyboard too; keep the labels honest.
            _capsPoll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _capsPoll.Tick += (_, _) =>
            {
                bool caps = KeySender.CapsLockOn;
                if (caps != _lastCaps) { _lastCaps = caps; RefreshLabels(); }
            };
            // Any click on the keyboard closes an open accents pop-up first; the key then works as normal.
            PreviewMouseLeftButtonDown += (_, _) => CloseAccents();
            IsVisibleChanged += (_, _) =>
            {
                if (!IsVisible) { CloseAccents(); _accentArmed = false; }
                if (IsVisible) _capsPoll.Start(); else _capsPoll.Stop();
                _lastHover = DateTime.UtcNow; // freshly shown: stay solid briefly, then fade if the mouse isn't on it
                UpdateFadePolling();
            };
            _fadePoll.Tick += (_, _) => CheckFade();

            RestorePlacement();
        }

        // ============================================================ Toolbar

        private void BuildToolbar()
        {
            // Everything sits in one raised tab on the right. Added right-to-left (DockPanel docks from the edge inwards).
            AddToolbarButton("hide", null, "Hide keyboard", () => HideRequested?.Invoke());
            AddToolbarButton("settings", null, "Settings", () => SettingsRequested?.Invoke());
            _bubbleButton = AddToolbarButton("bubble", null, "Show bubble when hidden", () => _settings.ShowBubble = !_settings.ShowBubble);
            _voiceButton = AddToolbarButton("mic", null, "Voice typing", () => _controller.PressKeys(new[] { 0x5B, 0x48 })); // Win+H
            _emojiButton = AddToolbarButton("emoji", null, "Emoji", () => _controller.OpenEmojiPanel());
            _autoButton = AddToolbarButton("autoopen", "Auto-open", "Auto-open", () => _settings.AutoOpen = !_settings.AutoOpen);
            _pinButton = AddToolbarButton("pin", "Keep on top", "Keep on top", () => _settings.KeepOnTop = !_settings.KeepOnTop);
            // Test mode banners (hidden test menu in Advanced settings). Click to leave that mode.
            _testFreshButton = AddToolbarButton("close", "Test mode: fresh install · Exit", "Exit test mode (fresh install)", Services.TestMode.ExitFresh);
            _testFreeButton = AddToolbarButton("close", "Simulating free version · Exit", "Exit test mode (simulated free version)", () => Services.TestMode.SetSimulateFree(false));
            foreach (var b in new[] { _testFreshButton, _testFreeButton })
            {
                b.SetResourceReference(BackgroundProperty, "Accent");
                b.SetResourceReference(ForegroundProperty, "OnAccent");
            }
            UpdateTestBanners();
            Services.TestMode.Changed += () => Dispatcher.InvokeAsync(UpdateTestBanners);

            _title = new TextBlock
            {
                Text = "Sofa Keyboard",
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _title.SetResourceReference(TextBlock.ForegroundProperty, "BarFg");
            DockPanel.SetDock(_title, Dock.Right);
            Toolbar.Children.Add(_title);
            UpdateToolbarToggles();
            UpdateTitle();
        }

        private void UpdateTestBanners()
        {
            if (_testFreshButton != null) _testFreshButton.Visibility = Services.TestMode.Fresh ? Visibility.Visible : Visibility.Collapsed;
            if (_testFreeButton != null) _testFreeButton.Visibility = Services.TestMode.SimulateFree ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateTitle()
        {
            if (_title != null) _title.Text = Services.ProService.IsPro ? "Sofa Keyboard Pro" : "Sofa Keyboard";
        }

        private Button AddToolbarButton(string icon, string? text, string accessibleName, Action onClick)
        {
            var path = new Path { Data = Icons.Get(icon), Stretch = Stretch.Uniform, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            var stack = new StackPanel { Orientation = Orientation.Horizontal };
            stack.Children.Add(path);
            if (text != null) stack.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });

            var b = new Button { Content = stack, Style = (Style)FindResource("ToolbarButton"), Tag = text != null };
            path.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding(nameof(Button.Foreground)) { Source = b });
            AutomationProperties.SetName(b, accessibleName);
            b.ToolTip = accessibleName;
            b.Click += (_, _) => onClick();
            DockPanel.SetDock(b, Dock.Right);
            Toolbar.Children.Add(b);
            _toolbarButtons.Add(b);
            return b;
        }

        private void UpdateToolbarToggles()
        {
            SetToggleLook(_pinButton, _settings.KeepOnTop, "Keep on top");
            SetToggleLook(_autoButton, _settings.AutoOpen, "Auto-open");
            SetToggleLook(_bubbleButton, _settings.ShowBubble, "Show bubble when hidden");
            if (_emojiButton != null) _emojiButton.Visibility = _settings.ShowEmojiButton ? Visibility.Visible : Visibility.Collapsed;
            if (_bubbleButton != null) _bubbleButton.Visibility = _settings.ShowBubbleButton ? Visibility.Visible : Visibility.Collapsed;
            if (_voiceButton != null) _voiceButton.Visibility = _settings.ShowVoiceButton ? Visibility.Visible : Visibility.Collapsed;
            FitSharedTopRow(); // icons shown or hidden: recheck the room beside the suggestions
        }

        private static void SetToggleLook(Button? b, bool on, string name)
        {
            if (b == null) return;
            b.SetResourceReference(BackgroundProperty, on ? "Accent" : "ModBg");
            b.SetResourceReference(ForegroundProperty, on ? "OnAccent" : "Fg");
            AutomationProperties.SetName(b, name + (on ? ", on" : ", off"));
        }

        // ============================================================ Suggestions

        // Suggestion bar: three boxes (box 1, the best choice, on the left and tinted) then a smaller Undo button.
        // Every slot is always there, so nothing moves as suggestions come and go.
        private readonly TextBlock[] _suggestionText = new TextBlock[3];
        private readonly Input.Suggestion?[] _shown = new Input.Suggestion?[3];
        private Button? _undoButton;
        private double _suggestionFont = 14;

        private void BuildSuggestionBar()
        {
            for (int i = 0; i < 3; i++)
            {
                SuggestionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var b = new Button { Style = (Style)FindResource("ToolbarButton"), IsEnabled = false, Content = text, HorizontalContentAlignment = HorizontalAlignment.Stretch };
                int index = i;
                b.Click += (_, _) =>
                {
                    if (_shown[index] is Input.Suggestion pick) _controller.AcceptSuggestion(pick);
                };
                b.SizeChanged += (_, _) => FitSuggestion(index);
                if (i == 0)
                {
                    // The main choice: hotkey colours from the current theme.
                    b.SetResourceReference(BackgroundProperty, "HotkeyBg");
                    b.SetResourceReference(ForegroundProperty, "HotkeyFg");
                }
                Grid.SetColumn(b, i);
                SuggestionBar.Children.Add(b);
                _suggestions[i] = b;
                _suggestionText[i] = text;
                AutomationProperties.SetName(b, "No suggestion");
            }

            SuggestionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = new Path { Data = Icons.Get("undo"), Stretch = Stretch.Uniform, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            _undoButton = new Button { Style = (Style)FindResource("ToolbarButton"), Content = icon, IsEnabled = false, Opacity = 0.35, ToolTip = "Undo" };
            icon.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding(nameof(Button.Foreground)) { Source = _undoButton });
            AutomationProperties.SetName(_undoButton, "Undo");
            _undoButton.Click += (_, _) => _controller.Undo();
            Grid.SetColumn(_undoButton, 3);
            SuggestionBar.Children.Add(_undoButton);
            _controller.UndoChanged += available =>
            {
                if (_undoButton == null) return;
                _undoButton.IsEnabled = available;
                _undoButton.Opacity = available ? 1 : 0.35;
            };

            SuggestionBar.Visibility = _settings.Autocorrect ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowSuggestions(IReadOnlyList<Input.Suggestion> list)
        {
            for (int i = 0; i < 3; i++)
            {
                var s = i < list.Count ? list[i] : null;
                _shown[i] = s;
                var tb = _suggestionText[i];
                tb.Inlines.Clear();
                if (s != null)
                {
                    // Box 1: the letters already typed in bold, the rest normal. Boxes 2 and 3: as before.
                    int bold = i == 0 ? Math.Clamp(s.BoldLength, 0, s.Text.Length) : 0;
                    var rest = i == 0 ? FontWeights.Normal : FontWeights.Medium;
                    if (bold > 0) tb.Inlines.Add(new System.Windows.Documents.Run(s.Text.Substring(0, bold)) { FontWeight = FontWeights.Bold });
                    if (bold < s.Text.Length) tb.Inlines.Add(new System.Windows.Documents.Run(s.Text.Substring(bold)) { FontWeight = rest });
                }
                _suggestions[i].IsEnabled = s != null;
                AutomationProperties.SetName(_suggestions[i], s != null ? "Suggestion: " + s.Text : "No suggestion");
                FitSuggestion(i);
            }
        }

        /// <summary>Long words and phrases shrink to no less than 80% of the normal size, then trim with "…".</summary>
        private void FitSuggestion(int i)
        {
            var b = _suggestions[i];
            var tb = _suggestionText[i];
            if (b == null || tb == null) return;
            tb.FontSize = _suggestionFont;
            double room = b.ActualWidth - b.Padding.Left - b.Padding.Right - 4;
            if (room <= 0 || tb.Inlines.Count == 0) return;
            tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double needed = tb.DesiredSize.Width;
            if (needed > room) tb.FontSize = _suggestionFont * Math.Max(0.8, room / needed);
        }

        // ============================================================ Keys

        private double TotalUnits(bool? numpad = null, bool? hotkeys = null) =>
            _mainUnits + ((numpad ?? _settings.ShowNumpad) ? NumpadUnits : 0) + ((hotkeys ?? _settings.HotkeysEnabled) ? HotkeyUnits : 0) + SidePadUnits;

        private double HeightRows(bool? suggest = null, bool? numpad = null)
        {
            bool s = suggest ?? _settings.Autocorrect;
            // Suggestions and number pad both on: the top bar shares the suggestion row, so there's no separate toolbar row.
            if (s && (numpad ?? _settings.ShowNumpad)) return 5 + ChromeRows + SuggestRows;
            return 5 + ToolbarRows + ChromeRows + (s ? SuggestRows : 0);
        }

        // ============================================================ Shared top row

        /// <summary>
        /// Word suggestions and the number pad both on: the suggestion bar spans just the main keys and the top bar moves
        /// down into the space beside it, over the number pad (and hotkeys), so the keyboard is a plain rectangle.
        /// Otherwise the top bar sits in its own tab above, as before.
        /// </summary>
        private bool SharedTopRow => _settings.Autocorrect && _settings.ShowNumpad;
        private readonly Grid _topRow = new();
        private double _topRest = 1; // star share of the space right of the main keys

        private void ApplyTopLayout()
        {
            bool shared = SharedTopRow;
            // Take both out of wherever they are now.
            if (Toolbar.Parent is Panel tp) tp.Children.Remove(Toolbar);
            if (SuggestionBar.Parent is Panel sp) sp.Children.Remove(SuggestionBar);
            if (_topRow.Parent is Panel rp) rp.Children.Remove(_topRow);
            _topRow.Children.Clear();
            _topRow.ColumnDefinitions.Clear();

            if (shared)
            {
                // Same proportions as the key area: main keys | everything to the right of them.
                double rest = 0;
                for (int i = 1; i < KeyArea.ColumnDefinitions.Count; i++) rest += KeyArea.ColumnDefinitions[i].Width.Value;
                _topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_mainUnits, GridUnitType.Star) });
                _topRest = Math.Max(rest, 1);
                _topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_topRest, GridUnitType.Star) });
                Grid.SetColumn(SuggestionBar, 0);
                Grid.SetColumn(Toolbar, 1);
                _topRow.Children.Add(SuggestionBar);
                _topRow.Children.Add(Toolbar);
                DockPanel.SetDock(_topRow, Dock.Top);
                Body.Children.Insert(0, _topRow);
            }
            else
            {
                Grid.SetColumn(SuggestionBar, 0);
                Grid.SetColumn(Toolbar, 0);
                DockPanel.SetDock(Toolbar, Dock.Top);
                DockPanel.SetDock(SuggestionBar, Dock.Top);
                Body.Children.Insert(0, Toolbar);
                Body.Children.Insert(1, SuggestionBar);
            }
            _shapeKey = default; // redraw the outline
        }

        /// <summary>Recreate every key from the current settings.</summary>
        internal void Rebuild()
        {
            KeyArea.Children.Clear();
            KeyArea.ColumnDefinitions.Clear();
            _keys.Clear();
            _allButtons.Clear();
            _accentKeys.Clear();
            CloseAccents();
            _splitHalves.Clear();

            var rows = LayoutBuilder.Build(_settings);
            _mainUnits = rows.Top.Max(r => r.Sum(k => k.Width));

            // Columns: main keys | (gap + numpad) | (gap + hotkeys)
            KeyArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_mainUnits, GridUnitType.Star) });
            int col = 1;
            if (_settings.ShowNumpad)
            {
                KeyArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.35, GridUnitType.Star) });
                KeyArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4, GridUnitType.Star) });
                var pad = BuildNumpad();
                Grid.SetColumn(pad, col + 1);
                KeyArea.Children.Add(pad);
                col += 2;
            }
            if (_settings.HotkeysEnabled)
            {
                KeyArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.35, GridUnitType.Star) });
                KeyArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
                var hk = BuildHotkeys();
                Grid.SetColumn(hk, col + 1);
                KeyArea.Children.Add(hk);
            }

            var main = new Grid();
            for (int i = 0; i < 5; i++) main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            for (int r = 0; r < rows.Top.Count; r++)
            {
                var g = RowGrid(rows.Top[r]);
                Grid.SetRow(g, r);
                main.Children.Add(g);
            }

            // Bottom two rows share space with the inverted-T arrows
            var bottom = new Grid();
            Grid.SetRow(bottom, 3);
            Grid.SetRowSpan(bottom, 2);
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(6, _mainUnits - 3), GridUnitType.Star) });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            bottom.RowDefinitions.Add(new RowDefinition());
            bottom.RowDefinitions.Add(new RowDefinition());
            for (int r = 0; r < rows.Bottom.Count; r++)
            {
                var g = RowGrid(rows.Bottom[r]);
                Grid.SetRow(g, r);
                bottom.Children.Add(g);
            }
            var arrows = BuildArrows();
            Grid.SetColumn(arrows, 1);
            Grid.SetRowSpan(arrows, 2);
            bottom.Children.Add(arrows);
            main.Children.Add(bottom);

            Grid.SetColumn(main, 0);
            KeyArea.Children.Add(main);

            ApplyTopLayout();
            RefreshLabels();
            Rescale();
        }

        private Grid RowGrid(List<KeyDef> defs)
        {
            var g = new Grid();
            for (int i = 0; i < defs.Count; i++)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(defs[i].Width, GridUnitType.Star) });
                var b = MakeKey(defs[i]);
                Grid.SetColumn(b, i);
                g.Children.Add(b);
            }
            return g;
        }

        private KeyButton MakeKey(KeyDef def)
        {
            var b = new KeyButton();
            b.SetAccessibleName(def.Name);
            b.SetRepeat(def.Repeats && _settings.RepeatKeys);

            if (def.Role == KeyRole.Accent)
            {
                // Optional Accent key: the next key clicked opens its accents straight away. Click again to cancel.
                b.SetText(def.Label);
                b.LabelRatio = 0.32;
                b.SetRepeat(false);
                b.SetLook(_accentArmed ? KeyLook.Accent : KeyLook.Mod);
                b.KeyPressed += _ => { _accentArmed = !_accentArmed; UpdateAccentKeys(); };
                _accentKeys.Add(b);
                _keys.Add((b, def));
                _allButtons.Add(b);
                return b;
            }

            // Accented letters: keys with something to offer type on release, and a 0.4 s hold opens the pop-up instead.
            if (_settings.AccentsEnabled && def.Role == KeyRole.Char && Accents.ChoicesFor(def, AccentSets).Count > 0)
            {
                b.DeferToRelease = true;
                b.SetRepeat(false); // these keys don't repeat while accents are on
                b.HoldDelayMs = AccentHoldMs;
                b.HoldAction = () => OpenAccents(b, def);
                b.HeldDrag += () => _accentPopup?.TrackCursor();
                b.HeldRelease += () =>
                {
                    // Dragged onto a choice: type it. Released anywhere else: the pop-up stays open to click.
                    if (_accentPopup?.ChoiceAtCursor() is string pick) PickAccent(pick);
                };
            }
            bool small = def.Role != KeyRole.Char && def.Label.Length > 1;
            b.LabelRatio = small ? 0.29 : 0.36; // word keys (Tab, Caps, Shift) a bit bigger for TV reading
            b.SetLook(LookFor(def));
            if (def.Role != KeyRole.Char) b.SetText(def.Label);
            b.KeyPressed += repeat =>
            {
                // After the Accent key: this key opens its pop-up at once (or types normally if it has nothing).
                if (!repeat && _accentArmed && def.Role == KeyRole.Char)
                {
                    _accentArmed = false;
                    UpdateAccentKeys();
                    if (OpenAccents(b, def)) return;
                }
                _controller.Press(def, repeat);
                // Advanced > Hide after Enter: done typing, get out of the way.
                if (!repeat && def.Role == KeyRole.Function && def.Vk == KeySender.VK_RETURN && _settings.HideAfterEnter)
                    Dispatcher.InvokeAsync(() => HideRequested?.Invoke());
            };
            if (def.Role == KeyRole.Function && def.Vk == KeySender.VK_BACK)
            {
                // Hold Backspace to delete all (Advanced setting). Read live, so no rebuild needed when toggled.
                b.HoldAction = () =>
                {
                    if (!_settings.HoldBackspaceClears) return false;
                    _controller.ClearLine();
                    return true;
                };
            }
            _keys.Add((b, def));
            _allButtons.Add(b);
            return b;
        }

        // ============================================================ Accents

        /// <summary>How long a key is held before its accents pop up.</summary>
        private const int AccentHoldMs = 400;
        private AccentPopup? _accentPopup;
        private bool _accentArmed;
        private readonly List<KeyButton> _accentKeys = new();

        private static readonly string[] DefaultAccentSets = { "common" };
        private IReadOnlyCollection<string> AccentSets =>
            _settings.AccentSets is { Count: > 0 } sets ? sets : (IReadOnlyCollection<string>)DefaultAccentSets;

        private void UpdateAccentKeys()
        {
            foreach (var k in _accentKeys) k.SetLook(_accentArmed ? KeyLook.Accent : KeyLook.Mod);
        }

        /// <summary>Opens the accents pop-up for a key. False if the key has nothing to offer.</summary>
        private bool OpenAccents(KeyButton key, KeyDef def)
        {
            bool capitals = _controller.ShiftActive || _controller.CapsOn;
            var choices = Accents.ChoicesFor(def, AccentSets, capitals);
            if (choices.Count == 0) return false;
            for (int i = 0; i < choices.Count; i++) choices[i] = Accents.Cased(choices[i], capitals);

            try
            {
                var source = PresentationSource.FromVisual(this);
                if (source?.CompositionTarget == null) return false;
                var toDip = source.CompositionTarget.TransformFromDevice;
                var topLeft = toDip.Transform(key.PointToScreen(new Point(0, 0)));
                var bottomRight = toDip.Transform(key.PointToScreen(new Point(key.ActualWidth, key.ActualHeight)));
                var keyRect = new Rect(topLeft, bottomRight);

                var devicePt = key.PointToScreen(new Point(key.ActualWidth / 2, key.ActualHeight / 2));
                var wa = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)devicePt.X, (int)devicePt.Y)).WorkingArea;
                var work = new Rect(toDip.Transform(new Point(wa.Left, wa.Top)), toDip.Transform(new Point(wa.Right, wa.Bottom)));

                if (_accentPopup == null)
                {
                    _accentPopup = new AccentPopup();
                    _accentPopup.Picked += PickAccent;
                }
                _accentPopup.ShowFor(this, choices, keyRect, key.ActualWidth, key.ActualHeight, _lastGap, _settings.TextScale, work);
                return true;
            }
            catch (Exception ex)
            {
                Services.Log.Error("Accent pop-up", ex);
                return false;
            }
        }

        private void PickAccent(string text)
        {
            CloseAccents();
            _controller.TypeAccent(text);
        }

        private void CloseAccents()
        {
            if (_accentPopup?.IsVisible == true) _accentPopup.Close2();
        }

        private static KeyLook LookFor(KeyDef def)
        {
            if (def.Role == KeyRole.Char) return KeyLook.Char;
            if (def.Role == KeyRole.Function && def.Vk == KeySender.VK_SPACE) return KeyLook.Space;
            if (def.Role == KeyRole.Function && def.Vk == KeySender.VK_RETURN) return KeyLook.Enter;
            return KeyLook.Mod;
        }

        private Grid BuildArrows()
        {
            var g = new Grid();
            for (int i = 0; i < 3; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition());
            void Add(string label, ushort vk, string name, int row, int col)
            {
                var b = new KeyButton { LabelRatio = 0.34 };
                b.SetText(label);
                b.SetLook(KeyLook.Mod);
                b.SetAccessibleName(name);
                b.SetRepeat(_settings.RepeatKeys);
                b.KeyPressed += repeat => _controller.PressArrow(vk, repeat);
                Grid.SetRow(b, row);
                Grid.SetColumn(b, col);
                g.Children.Add(b);
                _allButtons.Add(b);
            }
            Add("↑", KeySender.VK_UP, "Up", 0, 1);
            Add("←", KeySender.VK_LEFT, "Left", 1, 0);
            Add("↓", KeySender.VK_DOWN, "Down", 1, 1);
            Add("→", KeySender.VK_RIGHT, "Right", 1, 2);
            return g;
        }

        private Grid BuildNumpad()
        {
            var g = new Grid();
            for (int i = 0; i < 4; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < 5; i++) g.RowDefinitions.Add(new RowDefinition());
            foreach (var p in LayoutBuilder.Numpad())
            {
                var b = MakeKey(p.Key);
                b.SetText(p.Key.Label);
                bool op = p.Key.Role == KeyRole.Function || "/*-+".Contains(p.Key.Label);
                b.SetLook(p.Key.Role == KeyRole.Function && p.Key.Vk == KeySender.VK_RETURN ? KeyLook.Enter : op ? KeyLook.Mod : KeyLook.Char);
                b.LabelRatio = p.Key.Label.Length > 1 ? 0.29 : 0.34;
                Grid.SetRow(b, p.Row);
                Grid.SetColumn(b, p.Col);
                Grid.SetRowSpan(b, p.RowSpan);
                Grid.SetColumnSpan(b, p.ColSpan);
                g.Children.Add(b);
            }
            return g;
        }

        private Grid BuildHotkeys()
        {
            var g = new Grid();
            for (int i = 0; i < 4; i++) g.RowDefinitions.Add(new RowDefinition());
            for (int i = 0; i < 4 && i < _settings.Hotkeys.Count; i++)
            {
                var h = _settings.Hotkeys[i];
                if (h.IsSplit)
                {
                    var split = BuildSplitHotkey(h, i);
                    Grid.SetRow(split, i);
                    g.Children.Add(split);
                    continue;
                }
                var b = new KeyButton();
                b.SetLook(KeyLook.Hotkey);
                string caption = _settings.HotkeyLabel switch
                {
                    HotkeyLabelMode.Name => h.Name,
                    HotkeyLabelMode.IconOnly => "",
                    _ => VkNames.Combo(h.Keys)
                };
                b.SetIcon(Icons.Get(h.Icon), caption);
                b.SetAccessibleName($"Hotkey {i + 1}: {h.Name}, {VkNames.Combo(h.Keys)}");
                b.ToolTip = h.Name;
                b.SetRepeat(false);
                b.KeyPressed += repeat => { if (!repeat) _controller.PressHotkey(h); };
                Grid.SetRow(b, i);
                g.Children.Add(b);
                _allButtons.Add(b);
            }
            return g;
        }

        private enum Half { Top, Bottom, Left, Right }
        private readonly List<(KeyButton Button, Half Side)> _splitHalves = new();

        /// <summary>
        /// A split hotkey: one key cut in two, such as Volume up on top and Volume down below, or Zoom out | in side by side.
        /// The halves touch with only a hairline between them and share rounded outer corners, so it reads as one key.
        /// Both halves repeat while held (if key repeat is on), so holding Volume up keeps turning it up.
        /// </summary>
        private Grid BuildSplitHotkey(HotkeyDef h, int index)
        {
            var (first, second, sideBySide, caption) = HotkeyFunctions.SplitLook(h);
            var g = new Grid();
            if (sideBySide)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition());
            }
            else
            {
                g.RowDefinitions.Add(new RowDefinition());
                g.RowDefinitions.Add(new RowDefinition());
            }

            void Add(string label, string sub, List<int> keys, int slot, Half side)
            {
                var b = new KeyButton { LabelRatio = sideBySide ? (label.Length > 2 ? 0.2 : 0.42) : 0.26 };
                b.SetLook(KeyLook.Hotkey);
                b.SetText(label, sub);
                string name = $"{h.Name}, {(label == "+" ? "plus" : label == "\u2212" ? "minus" : label)}";
                b.SetAccessibleName($"Hotkey {index + 1}: {name}");
                b.ToolTip = name;
                b.SetRepeat(_settings.RepeatKeys);
                b.KeyPressed += repeat => _controller.PressKeys(keys);
                if (sideBySide) Grid.SetColumn(b, slot); else Grid.SetRow(b, slot);
                g.Children.Add(b);
                _allButtons.Add(b);
                _splitHalves.Add((b, side));
            }
            Add(first, caption, h.Keys, 0, sideBySide ? Half.Left : Half.Top);
            Add(second, "", h.Keys2, 1, sideBySide ? Half.Right : Half.Bottom);
            return g;
        }

        /// <summary>Hairline gap between split halves, and rounded corners on the outside only.</summary>
        private void ApplySplitLook(double gap)
        {
            double o = gap / 2, i = 0.5;
            double r = Application.Current.Resources["KeyCorner"] is CornerRadius cr ? cr.TopLeft : 12;
            foreach (var (b, side) in _splitHalves)
            {
                (b.Margin, b.Resources["KeyCorner"]) = side switch
                {
                    Half.Top => (new Thickness(o, o, o, i), new CornerRadius(r, r, 2, 2)),
                    Half.Bottom => (new Thickness(o, i, o, o), new CornerRadius(2, 2, r, r)),
                    Half.Left => (new Thickness(o, o, i, o), new CornerRadius(r, 2, 2, r)),
                    _ => (new Thickness(i, o, o, o), new CornerRadius(2, r, r, 2))
                };
            }
        }

        /// <summary>Update letter case, shifted symbols and modifier highlights.</summary>
        private void RefreshLabels()
        {
            bool upper = _controller.ShowUpper;
            bool shift = _controller.ShiftActive;
            foreach (var (b, d) in _keys)
            {
                switch (d.Role)
                {
                    case KeyRole.Char when char.IsLetter(d.Char):
                        b.SetText(upper ? char.ToUpperInvariant(d.Char).ToString() : char.ToLowerInvariant(d.Char).ToString());
                        break;
                    case KeyRole.Char:
                        if (shift) b.SetText(d.ShiftChar.ToString(), d.Char.ToString());
                        else b.SetText(d.Char.ToString(), d.ShiftChar.ToString());
                        break;
                    case KeyRole.Modifier:
                        var mode = _controller.Mode(d.Vk);
                        b.SetText(d.Label, mode == ModMode.Locked ? "Locked" : "");
                        b.SetLook(mode == ModMode.Off ? KeyLook.Mod : KeyLook.Accent);
                        AutomationProperties.SetName(b, d.Name + (mode == ModMode.Off ? "" : mode == ModMode.Locked ? ", locked on" : ", on"));
                        break;
                    case KeyRole.Caps:
                        bool caps = _controller.CapsOn;
                        b.SetText(d.Label);
                        b.SetLook(caps ? KeyLook.Accent : KeyLook.Mod);
                        AutomationProperties.SetName(b, "Caps Lock" + (caps ? ", on" : ", off"));
                        break;
                }
            }
        }

        // ============================================================ Sizing

        /// <summary>Scale fonts, gaps, padding and the toolbar to the current window size.</summary>
        private void Rescale()
        {
            if (ActualHeight <= 0) return;
            double row = Math.Max(20, ActualHeight / HeightRows());
            double gap = Math.Clamp(row * 0.11, 3, 12);
            double pad = Math.Clamp(row * 0.24, 8, 26);
            double keyH = row - gap;
            double scale = _settings.TextScale;

            // Less space above the toolbar: it sits in the tabs, so it only needs a slim top margin.
            Body.Margin = new Thickness(pad, pad * 0.5, pad, pad);
            _corner = Math.Clamp(row * 0.26, 10, 26);
            foreach (var b in _allButtons)
            {
                b.Margin = new Thickness(gap / 2);
                b.ApplyScale(keyH, scale);
            }
            _lastGap = gap;
            ApplySplitLook(gap);

            double sH = Math.Clamp(row * SuggestRows, 28, 80);
            bool shared = SharedTopRow;
            // In the shared row the top bar matches the suggestion boxes' height.
            double tbH = shared ? sH : Math.Clamp(row * ToolbarRows, 30, 72);
            Toolbar.Height = tbH;
            Toolbar.Margin = shared ? new Thickness(gap, 0, gap / 2, gap) : new Thickness(gap / 2, 0, gap / 2, gap);
            foreach (var b in _toolbarButtons)
            {
                b.Height = tbH - 4;
                b.MinWidth = tbH - 4;
                b.Margin = new Thickness(gap * 0.8, 0, 0, 0);
                b.Padding = new Thickness(tbH * 0.24, 0, tbH * 0.24, 0);
                b.FontSize = Math.Max(11, tbH * 0.32 * scale);
                if (b.Content is StackPanel sp)
                {
                    if (sp.Children[0] is Path p) { p.Width = p.Height = Math.Max(12, tbH * 0.32); }
                    if (sp.Children.Count > 1 && sp.Children[1] is TextBlock t)
                    {
                        t.Margin = new Thickness(tbH * 0.16, 0, 0, 0);
                        // Shared row: "Keep on top" and "Auto-open" go icon-only to fit beside the suggestions (tooltips stay).
                        // Test mode banners keep their text.
                        bool testBanner = b == _testFreshButton || b == _testFreeButton;
                        t.Visibility = shared && !testBanner ? Visibility.Collapsed : Visibility.Visible;
                    }
                }
            }
            if (_title != null)
            {
                _title.Visibility = shared ? Visibility.Collapsed : Visibility.Visible; // no room for the name in the shared row
                _title.FontSize = Math.Max(11, tbH * 0.32);
                _title.Margin = new Thickness(0, 0, gap * 0.4, 0);
            }

            SuggestionBar.Height = sH;
            SuggestionBar.Margin = new Thickness(0, 0, 0, gap);
            _suggestionFont = Math.Max(12, sH * 0.4 * scale);
            for (int i = 0; i < _suggestions.Length; i++)
            {
                _suggestions[i].Margin = new Thickness(gap / 2, 0, gap / 2, 0);
                _suggestions[i].Padding = new Thickness(sH * 0.2, 0, sH * 0.2, 0);
                FitSuggestion(i);
            }
            if (_undoButton != null)
            {
                _undoButton.Margin = new Thickness(gap / 2, 0, gap / 2, 0);
                _undoButton.Width = sH * 1.2;
                if (_undoButton.Content is Path p) p.Width = p.Height = Math.Max(12, sH * 0.42);
            }
            FitSharedTopRow();
        }

        /// <summary>
        /// Shared row: the suggestion boxes normally line up with the main keys. If the top bar's icons need more room than
        /// the space over the number pad and hotkeys (for example with the bubble and voice buttons on), the boxes shrink
        /// just enough for every icon to show.
        /// </summary>
        private void FitSharedTopRow()
        {
            if (!SharedTopRow || _topRow.ColumnDefinitions.Count != 2) return;
            double total = Body.ActualWidth;
            if (total <= 0) return;
            double h = double.IsNaN(Toolbar.Height) ? double.PositiveInfinity : Toolbar.Height;
            Toolbar.Measure(new Size(double.PositiveInfinity, h));
            double need = Toolbar.DesiredSize.Width + Toolbar.Margin.Left + Toolbar.Margin.Right;
            double share = total * _topRest / (_mainUnits + _topRest);
            _topRow.ColumnDefinitions[1].Width = need > share ? new GridLength(Math.Ceiling(need)) : new GridLength(_topRest, GridUnitType.Star);
        }

        /// <summary>
        /// Draws the window outline: a rounded rectangle whose top edge sits low on the left, then rises with one
        /// smooth curve into a raised tab on the right that holds the name and the buttons.
        /// Runs after layout and only redraws when something changed.
        /// </summary>
        private void UpdateShape()
        {
            double w = Root.ActualWidth, h = Root.ActualHeight;
            if (w <= 0 || h <= 0 || _title == null) return;
            try
            {
                double tabLeft = _title.TranslatePoint(new Point(0, 0), Root).X;
                FrameworkElement firstRow = SuggestionBar.Visibility == Visibility.Visible ? SuggestionBar : KeyArea;
                double keysTop = firstRow.TranslatePoint(new Point(0, 0), Root).Y;
                double side = Body.Margin.Left;

                double r = _corner;
                double y0 = Math.Round(keysTop - side * 0.85, 1);        // top edge on the left, just above the keys
                double xR = Math.Round(tabLeft - side * 1.1, 1);         // where the tab starts: room either side of the name

                var key = (w, h, r, 0.0, xR, y0);
                if (key == _shapeKey) return;
                _shapeKey = key;

                const double i = 0.5;                                      // keep the 1px outline inside the window
                double c = Math.Max(y0 * 1.8, r * 2);                      // width of the curve: long and gentle
                bool low = y0 > r && xR - c > r + 10;                      // enough room for the low part and the curve
                double top = low ? y0 : i;

                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(new Point(r, top), isFilled: true, isClosed: true);
                    if (low)
                    {
                        ctx.LineTo(new Point(xR - c, y0), true, false);
                        ctx.BezierTo(new Point(xR - c * 0.5, y0), new Point(xR - c * 0.5, i), new Point(xR, i), true, true);
                    }
                    ctx.LineTo(new Point(w - r, i), true, false);
                    ctx.ArcTo(new Point(w - i, r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
                    ctx.LineTo(new Point(w - i, h - r), true, false);
                    ctx.ArcTo(new Point(w - r, h - i), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
                    ctx.LineTo(new Point(r, h - i), true, false);
                    ctx.ArcTo(new Point(i, h - r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
                    ctx.LineTo(new Point(i, top + r), true, false);
                    ctx.ArcTo(new Point(r, top), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
                }
                g.Freeze();
                Outline.Data = g;
                Texture.Data = g;
            }
            catch (InvalidOperationException)
            {
                // Element not in the tree yet during a rebuild; the next layout pass will draw it.
            }
        }

        /// <summary>Size for a quick-size preset, docked bottom-centre of the main screen.</summary>
        internal void ApplyQuickSize()
        {
            Rect work = SystemParameters.WorkArea;
            // Medium aims for a keyboard about 19cm wide on the screen itself, so a 13" laptop gets about two thirds
            // of its screen. Big screens and TVs never go below 42% of the width. Unknown screen size: 42%.
            double medium = MediumFraction();
            double frac = _settings.QuickSize switch { QuickSize.Small => medium * 0.76, QuickSize.Large => Math.Min(0.95, medium * 1.33), _ => medium };
            double width = work.Width * frac;
            double unit = width / TotalUnits();
            double height = unit * 0.98 * HeightRows();
            double maxH = work.Height * 0.6;
            if (height > maxH)
            {
                width *= maxH / height;
                height = maxH;
            }
            width = Math.Max(MinWidth, width);
            height = Math.Max(MinHeight, height);
            Width = width;
            Height = height;
            Left = work.Left + (work.Width - width) / 2;
            Top = work.Bottom - height - 16;
            SavePlacement();
        }

        private const double MediumTargetCm = 19, MediumMinFraction = 0.42, MediumMaxFraction = 0.80;

        /// <summary>Share of the main screen's width for the Medium size, from the screen's physical width.</summary>
        private static double MediumFraction()
        {
            double? cm = Native.ScreenSize.PrimaryWidthCm();
            if (cm is not double width) return MediumMinFraction;
            return Math.Clamp(MediumTargetCm / width, MediumMinFraction, MediumMaxFraction);
        }

        /// <summary>Keep keys the same size when columns are added or removed (number pad, hotkeys).</summary>
        private void AdjustWidth(double oldUnits, double newUnits)
        {
            if (oldUnits <= 0 || Math.Abs(oldUnits - newUnits) < 0.01) return;
            Rect work = SystemParameters.WorkArea;
            double centre = Left + Width / 2;
            double newWidth = Math.Clamp(Width * newUnits / oldUnits, MinWidth, work.Width);
            Width = newWidth;
            Left = Math.Clamp(centre - newWidth / 2, work.Left, work.Right - newWidth);
            SavePlacement();
        }

        /// <summary>Grow or shrink for the suggestion strip, keeping the bottom edge where it is.</summary>
        private void AdjustHeight(double oldRows, double newRows)
        {
            double bottom = Top + Height;
            double newHeight = Math.Max(MinHeight, Height * newRows / oldRows);
            Height = newHeight;
            Top = bottom - newHeight;
            SavePlacement();
        }

        private static string ScreenSignature() =>
            string.Join(";", System.Windows.Forms.Screen.AllScreens.Select(s => $"{s.Bounds.Width}x{s.Bounds.Height}@{s.Bounds.X},{s.Bounds.Y}"));

        private void RestorePlacement()
        {
            var s = _settings;
            bool usable = s.WindowWidth is > 0 && s.WindowHeight is > 0 && s.WindowLeft.HasValue && s.WindowTop.HasValue
                          && s.ScreenSignature == ScreenSignature() && IsOnScreen(s.WindowLeft.Value, s.WindowTop.Value, s.WindowWidth.Value, s.WindowHeight.Value);
            if (usable)
            {
                Width = s.WindowWidth!.Value;
                Height = s.WindowHeight!.Value;
                Left = s.WindowLeft!.Value;
                Top = s.WindowTop!.Value;
            }
            else
            {
                ApplyQuickSize();
            }
        }

        private static bool IsOnScreen(double left, double top, double width, double height)
        {
            var r = new Rect(left, top, width, height);
            var virt = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            r.Intersect(virt);
            return !r.IsEmpty && r.Width > 100 && r.Height > 60;
        }

        internal void SavePlacement()
        {
            if (double.IsNaN(Left) || double.IsNaN(Width)) return;
            _settings.WindowLeft = Left;
            _settings.WindowTop = Top;
            _settings.WindowWidth = Width;
            _settings.WindowHeight = Height;
            _settings.ScreenSignature = ScreenSignature();
            _requestSave();
        }

        // ============================================================ Settings

        private void ApplyAppearance()
        {
            Topmost = _settings.KeepOnTop;
            UpdateToolbarToggles();
            _faded = _settings.FadeWhenIdle && !CursorOverWindow();
            ApplyOpacity(animate: false);
            UpdateFadePolling();
        }

        private void UpdateFadePolling()
        {
            if (IsVisible && _settings.FadeWhenIdle && _settings.Transparency > 0) _fadePoll.Start();
            else _fadePoll.Stop();
        }

        private void CheckFade()
        {
            bool over = CursorOverWindow();
            if (over) _lastHover = DateTime.UtcNow;
            bool shouldFade = !over && (DateTime.UtcNow - _lastHover).TotalMilliseconds > FadeDelayMs;
            if (shouldFade == _faded) return;
            _faded = shouldFade;
            ApplyOpacity(animate: true);
        }

        /// <summary>Solid while in use. See-through when not in use (fade on), or all the time (fade off).</summary>
        private void ApplyOpacity(bool animate)
        {
            double target = _settings.FadeWhenIdle
                ? (_faded ? 1.0 - _settings.Transparency : 1.0)
                : 1.0 - _settings.Transparency;
            var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(animate ? (_faded ? 300 : 120) : 0));
            BeginAnimation(OpacityProperty, anim);
        }

        /// <summary>Uses the real cursor position, because gaps between keys count as "outside" to WPF.</summary>
        private bool CursorOverWindow()
        {
            if (_helper.Handle == IntPtr.Zero) return false;
            if (!Native.NativeMethods.GetCursorPos(out var p) || !Native.NativeMethods.GetWindowRect(_helper.Handle, out var r)) return false;
            return p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
        }

        private void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(AppSettings.Layout):
                case nameof(AppSettings.ShowBacktick):
                case nameof(AppSettings.ShowDelete):
                case nameof(AppSettings.ShowBackslash):
                {
                    double before = TotalUnits();
                    Rebuild();
                    AdjustWidth(before, TotalUnits());
                    break;
                }
                case nameof(AppSettings.AccentsEnabled):
                case nameof(AppSettings.AccentSets):
                    Rebuild();
                    break;
                case nameof(AppSettings.ShowAccentKey):
                    _accentArmed = false;
                    Rebuild();
                    break;
                case nameof(AppSettings.ShowCtrl):
                case nameof(AppSettings.ShowAlt):
                case nameof(AppSettings.ShowWin):
                    _controller.ClearModifiers();
                    Rebuild();
                    break;
                case nameof(AppSettings.ShowNumpad):
                {
                    double before = TotalUnits(numpad: !_settings.ShowNumpad);
                    double rowsBefore = HeightRows(numpad: !_settings.ShowNumpad);
                    Rebuild();
                    AdjustWidth(before, TotalUnits());
                    AdjustHeight(rowsBefore, HeightRows()); // the top bar joins or leaves the suggestion row
                    break;
                }
                case nameof(AppSettings.HotkeysEnabled):
                {
                    double before = TotalUnits(hotkeys: !_settings.HotkeysEnabled);
                    Rebuild();
                    AdjustWidth(before, TotalUnits());
                    break;
                }
                case nameof(AppSettings.Hotkeys):
                case nameof(AppSettings.HotkeyLabel):
                    if (_settings.HotkeysEnabled) Rebuild();
                    break;
                case nameof(AppSettings.Autocorrect):
                    _controller.ResetWord();
                    SuggestionBar.Visibility = _settings.Autocorrect ? Visibility.Visible : Visibility.Collapsed;
                    ApplyTopLayout();
                    AdjustHeight(HeightRows(suggest: !_settings.Autocorrect), HeightRows());
                    Rescale();
                    break;
                case nameof(AppSettings.RepeatKeys):
                    Rebuild();
                    break;
                case nameof(AppSettings.TextScale):
                    Rescale();
                    break;
                case nameof(AppSettings.Transparency):
                case nameof(AppSettings.FadeWhenIdle):
                case nameof(AppSettings.KeepOnTop):
                case nameof(AppSettings.AutoOpen):
                case nameof(AppSettings.ShowBubble):
                case nameof(AppSettings.ShowEmojiButton):
                case nameof(AppSettings.ShowBubbleButton):
                case nameof(AppSettings.ShowVoiceButton):
                    ApplyAppearance();
                    break;
                case nameof(AppSettings.QuickSize):
                    if (_settings.QuickSize != QuickSize.Custom) ApplyQuickSize();
                    break;
                case nameof(AppSettings.ResetToDefaults):
                    _controller.ClearModifiers();
                    SuggestionBar.Visibility = _settings.Autocorrect ? Visibility.Visible : Visibility.Collapsed;
                    Rebuild();
                    ApplyAppearance();
                    ApplyQuickSize();
                    break;
            }
        }

        /// <summary>Called by the hotkey setup window after edits so captions refresh.</summary>
        internal void RefreshHotkeys()
        {
            if (_settings.HotkeysEnabled) Rebuild();
        }
    }
}
