using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using SofaKeys.Settings;
using SofaKeys.Ui;

namespace SofaKeys.Views
{
    /// <summary>
    /// Pop-out window for the four hotkeys (name, icon, keys) and the three saved setups.
    /// Recording listens to key presses in this window, so it works with a physical keyboard
    /// or with Sofa Keys itself (its keystrokes arrive here like any other app).
    /// </summary>
    public partial class HotkeySetupWindow : Window
    {
        private readonly AppSettings _settings;
        private int _openPicker = -1;
        private int _recording = -1;
        private int _setup = -1;   // card whose Setup panel is open
        private readonly List<int> _recorded = new();
        private readonly HashSet<int> _held = new();
        private List<HotkeyDef>? _shownList;

        internal HotkeySetupWindow(AppSettings settings)
        {
            InitializeComponent();
            _settings = settings;
            DataContext = settings; // for the "Show under each icon" choice
            CloseIcon.Data = Icons.Get("close");
            WindowFit.FitToWorkArea(this);
            PreviewKeyDown += OnPreviewKeyDown;
            PreviewKeyUp += OnPreviewKeyUp;
            Deactivated += (_, _) => _held.Clear();
            settings.PropertyChanged += OnSettingChanged;
            Closed += (_, _) => settings.PropertyChanged -= OnSettingChanged;
            BuildCards();
        }

        private void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(AppSettings.Hotkeys):
                case nameof(AppSettings.ResetToDefaults):
                    // A whole new set (loaded or reset elsewhere): redraw the cards. Small edits only refresh the tiles,
                    // so a card isn't rebuilt under the mouse in the middle of a click.
                    if (!ReferenceEquals(_shownList, _settings.Hotkeys) && _recording < 0) BuildCards();
                    else BuildPresets();
                    break;
                case nameof(AppSettings.Custom1):
                case nameof(AppSettings.Custom2):
                    BuildPresets();
                    break;
            }
        }

        // ============================================================ Cards

        private void BuildCards()
        {
            _shownList = _settings.Hotkeys;
            Cards.Children.Clear();
            for (int i = 0; i < _settings.Hotkeys.Count && i < 4; i++) Cards.Children.Add(BuildCard(i));
            BuildPresets();
        }

        private Border BuildCard(int index)
        {
            var h = _settings.Hotkeys[index];
            bool active = index == _openPicker || index == _recording || index == _setup;

            var card = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(13), Margin = new Thickness(0, 0, 0, 10), BorderThickness = new Thickness(2) };
            card.SetResourceReference(Border.BackgroundProperty, "CardBg");
            if (active) card.SetResourceReference(Border.BorderBrushProperty, "Accent");
            else card.BorderBrush = Brushes.Transparent;

            var body = new StackPanel();
            card.Child = body;

            var row = new DockPanel { LastChildFill = true };
            body.Children.Add(row);

            var tile = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            tile.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
            tile.Child = IconPath(h.Icon, 22);
            DockPanel.SetDock(tile, Dock.Left);
            row.Children.Add(tile);

            bool open = index == _setup;
            var setup = Plain(open ? "Close" : "Set up");
            if (!open)
            {
                setup.SetResourceReference(BackgroundProperty, "Accent");
                setup.SetResourceReference(ForegroundProperty, "OnAccent");
            }
            setup.Click += (_, _) =>
            {
                if (_recording >= 0) StopRecording(save: false);
                _setup = open ? -1 : index;
                _openPicker = -1;
                BuildCards();
            };
            AutomationProperties.SetName(setup, $"Set up hotkey {index + 1}");
            DockPanel.SetDock(setup, Dock.Right);
            row.Children.Add(setup);

            var change = Plain(index == _openPicker ? "Close icons" : "Change icon");
            change.Click += (_, _) =>
            {
                if (_recording >= 0) StopRecording(save: false);
                _openPicker = _openPicker == index ? -1 : index;
                _setup = -1;
                BuildCards();
            };
            AutomationProperties.SetName(change, $"Change icon for hotkey {index + 1}");
            DockPanel.SetDock(change, Dock.Right);
            row.Children.Add(change);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var slot = new TextBlock { Text = $"HOTKEY {index + 1}", FontSize = 11, FontWeight = FontWeights.Bold };
            slot.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
            info.Children.Add(slot);

            var line = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            var name = new TextBox { Text = h.Name, FontSize = 14.5, FontWeight = FontWeights.SemiBold, MinWidth = 140, MaxLength = 24, Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0) };
            name.SetResourceReference(TextBox.ForegroundProperty, "Fg");
            name.SetResourceReference(TextBox.BackgroundProperty, "InsetBg");
            name.SetResourceReference(TextBox.CaretBrushProperty, "Fg");
            AutomationProperties.SetName(name, $"Name for hotkey {index + 1}");
            name.LostFocus += (_, _) =>
            {
                string v = name.Text.Trim();
                if (v.Length > 0 && v != h.Name) { h.Name = v; _settings.NotifyHotkeysChanged(); }
            };
            name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Keyboard.ClearFocus(); } };
            line.Children.Add(name);
            foreach (var chip in Chips(index == _recording ? _recorded : h.Keys)) line.Children.Add(chip);
            if (index != _recording && h.IsSplit)
            {
                var slash = new TextBlock { Text = "/", FontSize = 13, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                slash.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
                line.Children.Add(slash);
                foreach (var chip in Chips(h.Keys2)) line.Children.Add(chip);
            }
            info.Children.Add(line);
            row.Children.Add(info);

            if (index == _openPicker) body.Children.Add(BuildIconPicker(h));
            if (index == _setup && index != _recording) body.Children.Add(BuildSetupPanel(h));
            if (index == _recording) body.Children.Add(BuildRecordingPanel());
            return card;
        }

        private UIElement BuildIconPicker(HotkeyDef h)
        {
            var panel = new StackPanel();
            var label = new TextBlock { Text = "Choose an icon", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
            panel.Children.Add(label);
            var grid = new WrapPanel();
            foreach (var (key, iconName) in Icons.All)
            {
                bool sel = key == h.Icon;
                var b = new Button { Width = 44, Height = 44, Margin = new Thickness(0, 0, 6, 6), Style = (Style)FindResource("PlainButton"), Padding = new Thickness(0), BorderThickness = new Thickness(2) };
                b.SetResourceReference(BackgroundProperty, sel ? "AccentSoft" : "InsetBg");
                if (sel) b.SetResourceReference(BorderBrushProperty, "Accent"); else b.BorderBrush = Brushes.Transparent;
                b.Content = IconPath(key, 20);
                b.ToolTip = iconName;
                AutomationProperties.SetName(b, iconName + (sel ? ", selected" : ""));
                b.Click += (_, _) =>
                {
                    h.Icon = key;
                    _settings.NotifyHotkeysChanged();
                    BuildCards();
                };
                grid.Children.Add(b);
            }
            panel.Children.Add(grid);
            return panel;
        }

        private UIElement BuildRecordingPanel()
        {
            var panel = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 12, 0, 0) };
            panel.SetResourceReference(Border.BackgroundProperty, "InsetBg");
            var dock = new DockPanel();
            panel.Child = dock;

            var done = Plain("Done");
            done.SetResourceReference(BackgroundProperty, "Accent");
            done.SetResourceReference(ForegroundProperty, "OnAccent");
            done.Click += (_, _) => StopRecording(save: true);
            DockPanel.SetDock(done, Dock.Right);
            dock.Children.Add(done);

            var clear = Plain("Clear");
            clear.SetResourceReference(BackgroundProperty, "CardBg");
            clear.Click += (_, _) => { _recorded.Clear(); BuildCards(); };
            DockPanel.SetDock(clear, Dock.Right);
            dock.Children.Add(clear);

            var dot = new Ellipse { Width = 9, Height = 9, Fill = new SolidColorBrush(Color.FromRgb(0xD9, 0x2D, 0x20)), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(dot, Dock.Left);
            dock.Children.Add(dot);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var t1 = new TextBlock { Text = "Recording keys", FontSize = 13.5, FontWeight = FontWeights.Bold };
            t1.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            var t2 = new TextBlock { Text = "Press keys on a real keyboard or on Sofa Keyboard, up to three.", FontSize = 12, TextWrapping = TextWrapping.Wrap };
            t2.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
            text.Children.Add(t1);
            text.Children.Add(t2);
            dock.Children.Add(text);
            return panel;
        }

        /// <summary>Setup panel: pick a ready-made function, or record your own keys.</summary>
        private UIElement BuildSetupPanel(HotkeyDef h)
        {
            var panel = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Margin = new Thickness(0, 12, 0, 0) };
            panel.SetResourceReference(Border.BackgroundProperty, "InsetBg");
            var grid = new UniformGrid { Columns = 2 };
            panel.Child = grid;

            var pick = BuildFunctionMenu(h);
            grid.Children.Add(pick);

            var record = Plain("");
            record.Margin = new Thickness(5, 0, 0, 0);
            record.HorizontalAlignment = HorizontalAlignment.Stretch;
            record.SetResourceReference(BackgroundProperty, "CardBg");
            var recLabel = new StackPanel { Orientation = Orientation.Horizontal };
            recLabel.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = new SolidColorBrush(Color.FromRgb(0xD9, 0x2D, 0x20)), Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            recLabel.Children.Add(new TextBlock { Text = "Record keys", VerticalAlignment = VerticalAlignment.Center });
            record.Content = recLabel;
            AutomationProperties.SetName(record, "Record keys");
            int index = _settings.Hotkeys.IndexOf(h);
            record.Click += (_, _) => StartRecording(index);
            grid.Children.Add(record);
            return panel;
        }

        /// <summary>
        /// "Pick a function" drop-down, drawn in the app's own colours, grouped by type. Always opens at the top of the list.
        /// </summary>
        private UIElement BuildFunctionMenu(HotkeyDef h)
        {
            var host = new Grid { Margin = new Thickness(0, 0, 5, 0) };

            var button = Plain("");
            button.Margin = new Thickness(0);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.SetResourceReference(BackgroundProperty, "CardBg");
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            label.Children.Add(new TextBlock { Text = "Pick a function", VerticalAlignment = VerticalAlignment.Center });
            var chevron = new Path { Data = Geometry.Parse("M6 9 l6 6 l6 -6"), Width = 11, Height = 11, Stretch = Stretch.Uniform, StrokeThickness = 2.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            chevron.SetResourceReference(Shape.StrokeProperty, "FgMuted");
            label.Children.Add(chevron);
            button.Content = label;
            AutomationProperties.SetName(button, "Pick a function");
            host.Children.Add(button);

            var list = new StackPanel();
            var scroller = new ScrollViewer { MaxHeight = 340, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Focusable = false };
            var menu = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(4), BorderThickness = new Thickness(1), MinWidth = 280, Margin = new Thickness(0, 4, 10, 12), Child = scroller };
            menu.SetResourceReference(Border.BackgroundProperty, "CardBg");
            menu.SetResourceReference(Border.BorderBrushProperty, "SwitchOff");
            menu.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 4, Opacity = 0.3 };

            var popup = new Popup
            {
                PlacementTarget = button,
                Placement = PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true,
                PopupAnimation = PopupAnimation.Fade,
                Child = menu
            };
            popup.Opened += (_, _) => scroller.ScrollToTop();
            host.Children.Add(popup);

            var current = HotkeyFunctions.Match(h);
            string? group = null;
            foreach (var f in HotkeyFunctions.All)
            {
                if (f.Group != group)
                {
                    group = f.Group;
                    var header = new TextBlock { Text = group.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.Bold, Margin = new Thickness(12, list.Children.Count == 0 ? 6 : 12, 0, 4) };
                    header.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
                    list.Children.Add(header);
                }
                var row = new DockPanel { LastChildFill = true };
                if (f.Hint != null)
                {
                    var hint = new TextBlock { Text = f.Hint, FontSize = 12, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                    hint.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
                    DockPanel.SetDock(hint, Dock.Right);
                    row.Children.Add(hint);
                }
                row.Children.Add(new TextBlock { Text = f.Name, VerticalAlignment = VerticalAlignment.Center });
                var item = new Button { Content = row, Style = (Style)FindResource("MenuItemButton"), HorizontalContentAlignment = HorizontalAlignment.Stretch };
                if (ReferenceEquals(f, current)) item.FontWeight = FontWeights.SemiBold;
                AutomationProperties.SetName(item, f.Name + (f.Hint != null ? ", " + f.Hint : ""));
                var fn = f;
                item.Click += (_, _) =>
                {
                    popup.IsOpen = false;
                    HotkeyFunctions.Apply(h, fn);
                    _setup = -1;
                    _settings.NotifyHotkeysChanged();
                    BuildCards();
                };
                list.Children.Add(item);
            }

            button.Click += (_, _) => popup.IsOpen = !popup.IsOpen;
            return host;
        }

        private Path IconPath(string key, double size)
        {
            var p = new Path { Data = Icons.Get(key), Width = size, Height = size, Stretch = Stretch.Uniform, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            p.SetResourceReference(Shape.StrokeProperty, "Fg");
            return p;
        }

        private Button Plain(string text) => new Button { Content = text, Style = (Style)FindResource("PlainButton") };

        private IEnumerable<UIElement> Chips(IReadOnlyList<int> keys)
        {
            if (keys.Count == 0)
            {
                var none = new TextBlock { Text = _recording >= 0 ? "Press keys..." : "Not set", FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
                none.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
                yield return none;
                yield break;
            }
            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0)
                {
                    var plus = new TextBlock { Text = "+", FontSize = 13, Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
                    plus.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
                    yield return plus;
                }
                var chip = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), VerticalAlignment = VerticalAlignment.Center };
                chip.SetResourceReference(Border.BackgroundProperty, "InsetBg");
                var t = new TextBlock { Text = VkNames.Name(keys[i]), FontSize = 12.5, FontWeight = FontWeights.Bold };
                t.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
                chip.Child = t;
                yield return chip;
            }
        }

        // ============================================================ Saved setups

        private void BuildPresets()
        {
            Presets.Children.Clear();
            var current = _settings.Hotkeys;
            Presets.Children.Add(PresetTile("Default", "Built-in hotkeys", AppSettings.SameHotkeys(current, AppSettings.DefaultHotkeys()), UseDefault, 0));
            Presets.Children.Add(PresetTile("Custom 1", Summary(_settings.Custom1), AppSettings.SameHotkeys(current, _settings.Custom1), () => UseCustom(1), 1));
            Presets.Children.Add(PresetTile("Custom 2", Summary(_settings.Custom2), AppSettings.SameHotkeys(current, _settings.Custom2), () => UseCustom(2), 2));
        }

        private static string Summary(List<HotkeyDef>? slot) =>
            slot == null ? "Empty. Click to save these" : string.Join(", ", slot.Select(h => h.Name));

        private Button PresetTile(string title, string status, bool inUse, Action onClick, int column)
        {
            var b = new Button { Style = (Style)FindResource("TileButton"), Margin = new Thickness(column == 0 ? 0 : 5, 0, column == 2 ? 0 : 5, 0) };
            if (inUse) b.SetResourceReference(BorderBrushProperty, "Accent");

            var stack = new StackPanel();
            var top = new DockPanel();
            if (inUse)
            {
                var badge = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 1, 7, 2), VerticalAlignment = VerticalAlignment.Center };
                badge.SetResourceReference(Border.BackgroundProperty, "Accent");
                var bt = new TextBlock { Text = "In use", FontSize = 11, FontWeight = FontWeights.Bold };
                bt.SetResourceReference(TextBlock.ForegroundProperty, "OnAccent");
                badge.Child = bt;
                DockPanel.SetDock(badge, Dock.Right);
                top.Children.Add(badge);
            }
            var t = new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeights.SemiBold };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            top.Children.Add(t);
            stack.Children.Add(top);

            // Summaries wrap (up to three lines) instead of being cut off.
            var s = new TextBlock { Text = status, FontSize = 12, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 50 };
            s.ToolTip = status;
            s.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
            stack.Children.Add(s);

            b.Content = stack;
            b.ToolTip = status;
            AutomationProperties.SetName(b, $"{title}. {status}" + (inUse ? ". In use" : ""));
            b.Click += (_, _) => onClick();
            return b;
        }

        private bool CurrentIsSaved =>
            AppSettings.SameHotkeys(_settings.Hotkeys, AppSettings.DefaultHotkeys()) ||
            AppSettings.SameHotkeys(_settings.Hotkeys, _settings.Custom1) ||
            AppSettings.SameHotkeys(_settings.Hotkeys, _settings.Custom2);

        private void UseDefault()
        {
            CommitPendingEdits();
            if (AppSettings.SameHotkeys(_settings.Hotkeys, AppSettings.DefaultHotkeys())) return;
            if (!CurrentIsSaved)
            {
                var answer = ChoiceDialog.Ask(this, "Use the default hotkeys?",
                    "Your current hotkeys aren't saved in Custom 1 or Custom 2, so they'll be lost. Save them to a custom slot first if you want to keep them.",
                    ("Cancel", "cancel", false), ("Use default", "default", true));
                if (answer != "default") return;
            }
            Load(AppSettings.DefaultHotkeys());
        }

        private void UseCustom(int slot)
        {
            CommitPendingEdits();
            var saved = slot == 1 ? _settings.Custom1 : _settings.Custom2;
            string name = $"Custom {slot}";

            if (saved == null)
            {
                Save(slot);
                return;
            }
            if (AppSettings.SameHotkeys(_settings.Hotkeys, saved)) return;

            var answer = ChoiceDialog.Ask(this, $"{name} is already saved",
                $"Load the hotkeys saved in {name}, or overwrite {name} with the hotkeys shown here?",
                ("Cancel", "cancel", false), ("Overwrite", "overwrite", false), ("Load", "load", true));
            if (answer == "load") Load(saved);
            else if (answer == "overwrite") Save(slot);
        }

        private void Save(int slot)
        {
            var copy = AppSettings.CloneHotkeys(_settings.Hotkeys);
            if (slot == 1) _settings.Custom1 = copy; else _settings.Custom2 = copy;
        }

        private void Load(IEnumerable<HotkeyDef> setup)
        {
            _recording = -1;
            _recorded.Clear();
            _openPicker = -1;
            _settings.Hotkeys = AppSettings.CloneHotkeys(setup); // triggers the keyboard and this window to redraw
        }

        /// <summary>Make sure a half-typed hotkey name is kept before saving or switching setups.</summary>
        private void CommitPendingEdits()
        {
            if (Keyboard.FocusedElement is TextBox) Keyboard.ClearFocus();
            if (_recording >= 0) StopRecording(save: true);
        }

        // ============================================================ Recording

        private void StartRecording(int index)
        {
            _recording = index;
            _openPicker = -1;
            _recorded.Clear();
            _held.Clear();
            BuildCards();
            Focus();
            Keyboard.Focus(this);
        }

        private void StopRecording(bool save)
        {
            if (_recording < 0) return;
            if (save && _recorded.Count > 0)
            {
                var h = _settings.Hotkeys[_recording];
                h.Keys = Ordered(_recorded);
                h.Keys2 = new List<int>();
                _recording = -1;
                _settings.NotifyHotkeysChanged();
            }
            _recording = -1;
            _setup = -1;
            _recorded.Clear();
            _held.Clear();
            BuildCards();
        }

        /// <summary>Modifiers first (Ctrl, Shift, Alt, Win), then the main key, as people say them.</summary>
        private static List<int> Ordered(IEnumerable<int> keys)
        {
            int Rank(int vk) => vk switch { 0x11 => 0, 0x10 => 1, 0x12 => 2, 0x5B => 3, _ => 4 };
            return keys.Distinct().OrderBy(Rank).ToList();
        }

        private void AddRecorded(int vk)
        {
            vk = VkNames.Normalise(vk);
            // "Switch app (hold Alt+Tab)" is a whole action on its own, never combined with other keys.
            if (vk == HotkeyDef.SwitchAppHold)
            {
                _recorded.Clear();
                _recorded.Add(vk);
                return;
            }
            _recorded.Remove(HotkeyDef.SwitchAppHold);
            if (_recorded.Contains(vk) || _recorded.Count >= 3) return;
            _recorded.Add(vk);
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Esc closes the window, unless we're recording (then Esc can be part of a hotkey).
            if (_recording < 0)
            {
                if (e.Key == Key.Escape && Keyboard.FocusedElement is not TextBox) { e.Handled = true; Close(); }
                return;
            }
            e.Handled = true;
            if (e.IsRepeat) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.ImeProcessed || key == Key.None) return;
            int vk = VkNames.Normalise(KeyInterop.VirtualKeyFromKey(key));
            if (vk == 0) return;
            _held.Add(vk);
            AddRecorded(vk);
            BuildCards();
        }

        private void OnPreviewKeyUp(object sender, KeyEventArgs e)
        {
            if (_recording < 0) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            _held.Remove(VkNames.Normalise(KeyInterop.VirtualKeyFromKey(key)));

            // Finished when everything is let go and a non-modifier key was included.
            if (_held.Count == 0 && _recorded.Any(k => !VkNames.IsModifier(k)))
                StopRecording(save: true);
        }
    }
}
