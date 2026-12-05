using System;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using SofaKeys.Services;
using SofaKeys.Settings;
using SofaKeys.Ui;

namespace SofaKeys.Views
{
    /// <summary>Settings and Advanced settings. Every control binds straight to AppSettings, so changes apply live.</summary>
    public partial class SettingsWindow : Window
    {
        private readonly AppSettings _settings;

        /// <summary>Pro theme being tried out without owning Pro. Undone when the window closes.</summary>
        private ThemeChoice? _previewing;
        /// <summary>
        /// Family shown in the top card: the one in use. Previews never move it (so tiles don't jump while trying themes);
        /// picking a theme for real moves its family to the top.
        /// </summary>
        private Family _topFamily;
        private bool _syncing;

        internal event Action? HotkeySetupRequested;
        /// <summary>Reset to defaults. True = keep the current hotkeys.</summary>
        internal event Action<bool>? ResetRequested;

        internal SettingsWindow(AppSettings settings)
        {
            InitializeComponent();
            _settings = settings;
            DataContext = settings;

            BackIcon.Data = Icons.Get("back");
            CloseIcon.Data = Icons.Get("close");
            StarIcon.Data = Icons.Get("star");
            BannerCloseIcon.Data = Icons.Get("close");
            HotkeysIcon.Data = Icons.Get("bolt");
            ProChevron.Data = Icons.Get("down");
            AccentSetsChevron.Data = Icons.Get("down");
            CreditsChevron.Data = Icons.Get("down");
            BubbleRowIcon.Data = Icons.Get("bubble");
            VersionText.Text = "Sofa Keyboard version " + AppVersion();
            UpdateRateBanner();
            _topFamily = FamilyOf(_settings.Theme);
            UpdatePro();
            SyncTransparency();

            WindowFit.FitToWorkArea(this);
            UpdateBacktickLabel();
            UpdateAccentSets();
            settings.PropertyChanged += OnSettingChanged;
            ProService.Changed += OnProChanged;
            TestMode.Changed += OnTestModeChanged;
            UpdateTestBanners();
            Closed += (_, _) =>
            {
                settings.PropertyChanged -= OnSettingChanged;
                ProService.Changed -= OnProChanged;
                TestMode.Changed -= OnTestModeChanged;
                EndPreview();
            };
        }

        private void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(AppSettings.Layout):
                    UpdateBacktickLabel();
                    break;
                case nameof(AppSettings.AccentSets):
                    UpdateAccentSets();
                    break;
                case nameof(AppSettings.AccentsEnabled):
                    if (!_settings.AccentsEnabled) SetAccentSetsOpen(false);
                    break;
                case nameof(AppSettings.ResetToDefaults):
                    UpdateBacktickLabel();
                    SyncTransparency();
                    break;
                case nameof(AppSettings.HasRated):
                case nameof(AppSettings.BannerDismissCount):
                    UpdateRateBanner();
                    break;
                case nameof(AppSettings.Theme):
                    // Picking a theme for real ends any preview (App applies the new theme).
                    // Its family moves to the top card now if the themes list is closed, or when it's closed.
                    _previewing = null;
                    if (ProPanel.Visibility != Visibility.Visible) _topFamily = FamilyOf(_settings.Theme);
                    UpdatePro();
                    break;
                case nameof(AppSettings.FadeWhenIdle):
                    if (_settings.FadeWhenIdle)
                    {
                        // Remember the slider, and give it a visible level if it was at (or near) zero.
                        _settings.TransparencyBeforeFade = _settings.Transparency;
                        if (_settings.Transparency < 0.05) _settings.Transparency = 0.2;
                    }
                    else if (_settings.TransparencyBeforeFade is double before)
                    {
                        // Switching it off puts the slider back where it was.
                        _settings.TransparencyBeforeFade = null;
                        _settings.Transparency = before;
                    }
                    break;
            }
        }

        // ============================================================ Transparency

        /// <summary>Switch shows on when the keyboard is see-through at all; its settings open underneath.</summary>
        private void SyncTransparency()
        {
            _syncing = true;
            bool on = _settings.Transparency > 0.001 || _settings.FadeWhenIdle;
            TransparencySwitch.IsChecked = on;
            TransparencyPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            _syncing = false;
        }

        private void TransparencySwitch_Changed(object sender, RoutedEventArgs e)
        {
            if (_syncing) return;
            bool on = TransparencySwitch.IsChecked == true;
            TransparencyPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on)
            {
                if (_settings.Transparency < 0.05) _settings.Transparency = 0.15; // a level you can actually see
            }
            else
            {
                _settings.FadeWhenIdle = false;
                _settings.TransparencyBeforeFade = null;
                _settings.Transparency = 0;
            }
        }

        // ============================================================ Accent sets (drops down in place)

        /// <summary>Sets shown before "Show all" (plus any ticked further down).</summary>
        private const int AccentSetsShown = 6;
        private bool _showAllSets;
        private readonly System.Collections.Generic.List<(CheckBox Box, string Id)> _setBoxes = new();

        private System.Collections.Generic.List<string> TickedSets =>
            _settings.AccentSets is { Count: > 0 } sets ? sets : new System.Collections.Generic.List<string> { "common" };

        /// <summary>"Accent sets: French, Spanish +2" (the names in the lighter colour).</summary>
        private void UpdateAccentSets() => AccentSetsNames.Text = Input.Accents.Summary(TickedSets);

        private void AccentSets_Click(object sender, RoutedEventArgs e) => SetAccentSetsOpen(AccentSetsPanel.Visibility != Visibility.Visible);

        private void SetAccentSetsOpen(bool open)
        {
            if (open) BuildAccentSetsList();
            AccentSetsPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            AccentSetsChevron.Data = Icons.Get(open ? "up" : "down");
            // Shade the row with the list while open, like the themes list.
            AccentSetsButton.SetResourceReference(BackgroundProperty, open ? "AccentSoft" : "CardBg");
            if (open) Dispatcher.InvokeAsync(() => AccentSetsPanel.BringIntoView(), DispatcherPriority.Loaded);
        }

        private void AccentSetsShowAll_Click(object sender, RoutedEventArgs e)
        {
            _showAllSets = true;
            BuildAccentSetsList();
        }

        /// <summary>One row per set: name and grey sample letters on the left, tick box on the right. Fixed order.</summary>
        private void BuildAccentSetsList()
        {
            AccentSetsList.Children.Clear();
            _setBoxes.Clear();
            var ticked = TickedSets;
            int hidden = 0;
            for (int i = 0; i < Input.Accents.Sets.Count; i++)
            {
                var set = Input.Accents.Sets[i];
                bool on = ticked.Contains(set.Id);
                if (!_showAllSets && i >= AccentSetsShown && !on) { hidden++; continue; }

                var label = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 };
                var name = new System.Windows.Documents.Run(set.Name);
                name.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Fg");
                var sample = new System.Windows.Documents.Run("   " + set.Sample);
                sample.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "FgMuted");
                label.Inlines.Add(name);
                label.Inlines.Add(sample);

                var box = new CheckBox { Style = (Style)FindResource("CTickRow"), Content = label, IsChecked = on };
                ToolTipService.SetShowOnDisabled(box, true);
                System.Windows.Automation.AutomationProperties.SetName(box, set.Name + " accents");
                box.Checked += (_, _) => SaveAccentSets();
                box.Unchecked += (_, _) => SaveAccentSets();
                AccentSetsList.Children.Add(box);
                _setBoxes.Add((box, set.Id));
            }
            AccentSetsShowAll.Visibility = hidden > 0 ? Visibility.Visible : Visibility.Collapsed;
            KeepOneSetTicked();
        }

        private void SaveAccentSets()
        {
            // Sets not shown are unticked (ticked ones always show), so the shown boxes are the whole answer.
            var ids = new System.Collections.Generic.List<string>();
            foreach (var set in Input.Accents.Sets)
                if (_setBoxes.Exists(b => b.Id == set.Id && b.Box.IsChecked == true)) ids.Add(set.Id);
            if (ids.Count == 0) return; // can't happen: the last box is disabled
            _settings.AccentSets = ids; // a new list, so the keyboard picks it up
            KeepOneSetTicked();
        }

        /// <summary>The last ticked set can't be unticked.</summary>
        private void KeepOneSetTicked()
        {
            int count = _setBoxes.FindAll(b => b.Box.IsChecked == true).Count;
            foreach (var (box, _) in _setBoxes)
            {
                bool locked = count == 1 && box.IsChecked == true;
                box.IsEnabled = !locked;
                box.ToolTip = locked ? "Keep at least one set. Use the switch to turn accents off." : null;
            }
        }

        private void UpdateBacktickLabel() =>
            BacktickLabel.Text = _settings.Layout == KeyboardLayoutKind.UK ? "` ¬" : "` ~";

        private void ShowPage(bool advanced)
        {
            MainPage.Visibility = advanced ? Visibility.Collapsed : Visibility.Visible;
            AdvancedPage.Visibility = advanced ? Visibility.Visible : Visibility.Collapsed;
            BackButton.Visibility = advanced ? Visibility.Visible : Visibility.Collapsed;
            Heading.Text = advanced ? "Advanced settings" : "Settings";
            Title = advanced ? "Sofa Keyboard advanced settings" : "Sofa Keyboard settings";

            // Each page opens at the top, not wherever the last page was scrolled to.
            Scroller.ScrollToTop();
            Dispatcher.InvokeAsync(() => Scroller.ScrollToTop(), DispatcherPriority.Loaded);
        }

        private static string AppVersion()
        {
            try
            {
                if (Native.NativeMethods.HasPackageIdentity())
                {
                    var v = Windows.ApplicationModel.Package.Current.Id.Version;
                    return $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
                }
            }
            catch { }
            return Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "";
        }

        // ============================================================ Rating

        private void UpdateRateBanner() =>
            RateBanner.Visibility = RatingService.BannerVisible(_settings) ? Visibility.Visible : Visibility.Collapsed;

        private async void RateBanner_Click(object sender, RoutedEventArgs e)
        {
            await RatingService.RequestRatingAsync(this, _settings); // sets HasRated, which hides the banner
        }

        private async void RateLink_Click(object sender, RoutedEventArgs e)
        {
            await RatingService.RequestRatingAsync(this, _settings);
        }

        private void BannerClose_Click(object sender, RoutedEventArgs e)
        {
            // First X: hide until next launch. Second X (on a later launch): hide for good.
            _settings.BannerDismissCount = Math.Min(2, _settings.BannerDismissCount + 1);
            RatingService.BannerHiddenThisSession = true;
            UpdateRateBanner();
        }

        // ============================================================ Theme picker

        private enum Family { Standard, Metallic, Retro, HiFi }

        // Tile labels: Standard uses Light and Dark; the Pro themes use their own names.
        // In Family order (indexed by it). Hi-Fi has a dark theme only for now, so no light tile and no Match Windows.
        private static readonly (Family Id, string Name, ThemeChoice? Light, string LightName, ThemeChoice Dark, string DarkName, ThemeChoice? Auto)[] Families =
        {
            (Family.Standard, "Standard", ThemeChoice.Light, "Light", ThemeChoice.Dark, "Dark", ThemeChoice.System),
            (Family.Metallic, "Metallic", ThemeChoice.Aluminium, "Aluminium", ThemeChoice.Graphite, "Graphite", ThemeChoice.ProAuto),
            (Family.Retro, "Retro", ThemeChoice.RetroLight, "Oatmeal", ThemeChoice.RetroDark, "Mocha", ThemeChoice.RetroAuto),
            (Family.HiFi, "Vintage", null, "", ThemeChoice.HiFiDark, "Vintage hi-fi", null)
        };

        private static Family FamilyOf(ThemeChoice t) => t switch
        {
            ThemeChoice.Aluminium or ThemeChoice.Graphite or ThemeChoice.ProAuto => Family.Metallic,
            ThemeChoice.RetroLight or ThemeChoice.RetroDark or ThemeChoice.RetroAuto => Family.Retro,
            ThemeChoice.HiFiDark => Family.HiFi,
            _ => Family.Standard
        };

        private void MoreThemes_Click(object sender, RoutedEventArgs e) => SetMoreOpen(ProPanel.Visibility != Visibility.Visible);

        /// <summary>
        /// Opens or closes the themes list. It stays open while you pick themes, and nothing moves while it's open.
        /// Closing it moves the family in use to the top card.
        /// </summary>
        private void SetMoreOpen(bool open)
        {
            ProPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            // Shade the header with the list while it's open, so the themes read as one block.
            if (open) MoreButton.SetResourceReference(BackgroundProperty, "AccentSoft");
            else MoreButton.SetResourceReference(BackgroundProperty, "CardBg");
            if (!open)
            {
                var family = FamilyOf(_settings.Theme);
                if (family != _topFamily) { _topFamily = family; UpdatePro(); }
            }
            ProChevron.Data = Icons.Get(open ? "up" : "down");
            if (open) Dispatcher.InvokeAsync(() => ProPanel.BringIntoView(), DispatcherPriority.Loaded);
            if (_moreCardIcon != null) _moreCardIcon.Data = Icons.Get(open ? "up" : "down");
        }

        private System.Windows.Shapes.Path? _moreCardIcon;

        /// <summary>Fills the empty second slot when the family in use has one theme (Vintage): opens the other themes.</summary>
        private Button MoreCard()
        {
            bool open = ProPanel.Visibility == Visibility.Visible;
            _moreCardIcon = new System.Windows.Shapes.Path { Data = Icons.Get(open ? "up" : "down"), Width = 14, Height = 14, Style = (Style)FindResource("IconPath"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _moreCardIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "FgMuted");
            var box = new Border { Height = 34, CornerRadius = new CornerRadius(6), Child = _moreCardIcon };
            box.SetResourceReference(Border.BackgroundProperty, "CardBg");

            var text = new TextBlock { Text = "More themes", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 6, 2, 0) };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Fg");

            var content = new StackPanel();
            content.Children.Add(box);
            content.Children.Add(text);

            var b = new Button { Style = (Style)FindResource("ThemeTile"), Margin = new Thickness(4, 0, 0, 0), Content = content };
            System.Windows.Automation.AutomationProperties.SetName(b, "More themes");
            b.Click += (_, _) => SetMoreOpen(ProPanel.Visibility != Visibility.Visible);
            return b;
        }

        private bool _syncingAuto;

        /// <summary>Match Windows on: the current family's Auto theme. Off: keep whichever side is showing now.</summary>
        private void AutoThemeSwitch_Changed(object sender, RoutedEventArgs e)
        {
            if (_syncingAuto) return;
            var current = _previewing ?? _settings.Theme;
            var family = Families[(int)FamilyOf(current)];
            if (family.Auto is not ThemeChoice auto) return; // this family has no light version yet
            PickTheme(AutoThemeSwitch.IsChecked == true ? auto : ThemeManager.Resolve(current));
        }

        private void PickTheme(ThemeChoice choice)
        {
            if (!ThemeManager.IsPro(choice) || ProService.IsPro)
            {
                // Free, or owned: use it for real.
                if (_settings.Theme == choice) EndPreview();
                else { _previewing = null; _settings.Theme = choice; }
                UpdatePro();
                return;
            }
            // Not owned: try it on the keyboard until settings closes. The picker layout stays where it is.
            _previewing = choice;
            ThemeManager.Apply(choice);
            UpdatePro();
        }

        private async void Upgrade_Click(object sender, RoutedEventArgs e)
        {
            UpgradeButton.IsEnabled = false;
            var keep = _previewing;
            bool bought = await ProService.PurchaseAsync(this);
            UpgradeButton.IsEnabled = true;
            if (bought && keep is ThemeChoice chosen) _settings.Theme = chosen; // keep the theme they were previewing
        }

        private void OnProChanged() => Dispatcher.InvokeAsync(UpdatePro);

        /// <summary>
        /// Rebuilds the picker. The top card shows the family in use (its light and dark tiles);
        /// every other family sits in the dropdown underneath. Previewing never moves families around.
        /// </summary>
        private void UpdatePro()
        {
            bool pro = ProService.IsPro;
            var top = _topFamily;
            ThemeChoice shown = _previewing ?? _settings.Theme;
            ThemeChoice showing = ThemeManager.Resolve(shown); // with Match Windows on, outline the side showing now

            _syncingAuto = true;
            AutoThemeSwitch.IsChecked = shown is ThemeChoice.System or ThemeChoice.ProAuto or ThemeChoice.RetroAuto;
            AutoThemeSwitch.IsEnabled = Families[(int)FamilyOf(shown)].Auto != null;
            AutoThemeSwitch.Opacity = AutoThemeSwitch.IsEnabled ? 1 : 0.4;
            _syncingAuto = false;

            TopTiles.Children.Clear();
            MoreFamilies.Children.Clear();
            var others = new System.Collections.Generic.List<string>();
            foreach (var f in Families)
            {
                bool locked = f.Id != Family.Standard && !pro;
                // Two tiles per family. "Match Windows" (the Auto themes) is one switch below, not a third tile.
                var tiles = new UniformGrid { Columns = 2 };
                if (f.Light is ThemeChoice light) tiles.Children.Add(Tile(light, f.LightName, locked, showing, new Thickness(0, 0, 4, 0)));
                tiles.Children.Add(Tile(f.Dark, f.DarkName, locked, showing, new Thickness(4, 0, 0, 0)));

                if (f.Id == top)
                {
                    foreach (UIElement t in new System.Collections.Generic.List<UIElement>(tiles.Children.Cast<UIElement>()))
                    {
                        tiles.Children.Remove(t);
                        TopTiles.Children.Add(t);
                    }
                    if (TopTiles.Children.Count == 1)
                    {
                        // One-theme family: its tile on the left, a "More themes" card on the right.
                        if (TopTiles.Children[0] is FrameworkElement only) only.Margin = new Thickness(0, 0, 4, 0);
                        TopTiles.Children.Add(MoreCard());
                    }
                    else _moreCardIcon = null;
                    continue;
                }

                others.Add(f.Name);
                var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, MoreFamilies.Children.Count == 0 ? 6 : 14, 0, 6) };
                var name = new TextBlock { Text = f.Name, FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                name.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
                header.Children.Add(name);
                if (f.Id != Family.Standard)
                {
                    var tagText = new TextBlock { Text = "PRO", FontSize = 9.5, FontWeight = FontWeights.Bold };
                    tagText.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                    var tag = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = tagText };
                    tag.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
                    header.Children.Add(tag);
                }
                MoreFamilies.Children.Add(header);
                MoreFamilies.Children.Add(tiles);
            }

            MoreLabel.Text = top == Family.Standard ? "Pro themes" : "More themes";
            MoreSummary.Text = string.Join(", ", others);
            ThanksNote.Visibility = pro ? Visibility.Visible : Visibility.Collapsed;
            PreviewNote.Visibility = _previewing != null && !pro ? Visibility.Visible : Visibility.Collapsed;
            UpgradeButton.Visibility = pro ? Visibility.Collapsed : Visibility.Visible;
            UpgradeButton.Content = ProService.Price.Length > 0 ? $"Upgrade to Pro · {ProService.Price}" : "Upgrade to Pro";
            ProNote.Visibility = pro ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>One preview tile. Auto tiles are split: light half and dark half.</summary>
        private Button Tile(ThemeChoice theme, string label, bool locked, ThemeChoice shown, Thickness margin,
                            ThemeChoice? autoLight = null, ThemeChoice? autoDark = null)
        {
            UIElement preview;
            if (autoLight is ThemeChoice l && autoDark is ThemeChoice d)
            {
                var split = new Grid { Height = 34 };
                split.ColumnDefinitions.Add(new ColumnDefinition());
                split.ColumnDefinitions.Add(new ColumnDefinition());
                var left = MiniKeyboard(l, compact: true, new CornerRadius(6, 0, 0, 6));
                var right = MiniKeyboard(d, compact: true, new CornerRadius(0, 6, 6, 0));
                Grid.SetColumn(right, 1);
                split.Children.Add(left);
                split.Children.Add(right);
                preview = split;
            }
            else
            {
                preview = MiniKeyboard(theme, compact: false, new CornerRadius(6));
            }

            var caption = new DockPanel { Margin = new Thickness(2, 6, 2, 0) };
            if (locked)
            {
                var lockIcon = new System.Windows.Shapes.Path { Data = Icons.Get("lock"), Width = 10, Height = 10, Style = (Style)FindResource("IconPath"), VerticalAlignment = VerticalAlignment.Center };
                lockIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "FgMuted");
                DockPanel.SetDock(lockIcon, Dock.Right);
                caption.Children.Add(lockIcon);
            }
            var text = new TextBlock { Text = label, FontSize = 12.5, FontWeight = FontWeights.SemiBold };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            caption.Children.Add(text);

            var content = new StackPanel();
            content.Children.Add(preview);
            content.Children.Add(caption);

            var b = new Button { Style = (Style)FindResource("ThemeTile"), Margin = margin, Content = content };
            b.SetResourceReference(BorderBrushProperty, theme == shown ? "Accent" : "LineBg");
            System.Windows.Automation.AutomationProperties.SetName(b, $"{label} theme" + (locked ? ", Pro" : ""));
            if (theme is ThemeChoice.System or ThemeChoice.ProAuto or ThemeChoice.RetroAuto)
                b.ToolTip = "Follows Windows light and dark mode";
            b.Click += (_, _) => PickTheme(theme);
            return b;
        }

        /// <summary>A tiny keyboard: frame in the theme's case colour, letter keys, and one wider key.</summary>
        private static Border MiniKeyboard(ThemeChoice theme, bool compact, CornerRadius corners)
        {
            var (frame, key, wide) = ThemeManager.Swatch(theme);
            var grid = new Grid { Height = 18, VerticalAlignment = VerticalAlignment.Center };
            int keys = compact ? 1 : 2;
            for (int i = 0; i < keys; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(compact ? 1.3 : 1.6, GridUnitType.Star) });
            for (int i = 0; i <= keys; i++)
            {
                var swatch = new Border { CornerRadius = new CornerRadius(3), Background = i < keys ? key : wide, Margin = new Thickness(0, 0, i < keys ? 3 : 0, 0) };
                Grid.SetColumn(swatch, i);
                grid.Children.Add(swatch);
            }
            return new Border { Height = 34, CornerRadius = corners, Background = frame, Padding = new Thickness(compact ? 4 : 6, 0, compact ? 4 : 6, 0), Child = grid };
        }

        /// <summary>Put the real theme back after a preview.</summary>
        private void EndPreview()
        {
            if (_previewing == null) return;
            _previewing = null;
            ThemeManager.Apply(_settings.Theme);
            _settings.TextScale = _settings.TextScaleByTheme.TryGetValue(ThemeManager.Active.ToString(), out double v) ? v : 1.0;
        }

        // ============================================================ Hidden test menu

        // Clicking the version text 5 times within 3 seconds opens it. No hint anywhere.
        private readonly System.Collections.Generic.List<DateTime> _versionClicks = new();

        private void VersionText_Click(object sender, MouseButtonEventArgs e)
        {
            var now = DateTime.UtcNow;
            _versionClicks.RemoveAll(t => (now - t).TotalSeconds > 3);
            _versionClicks.Add(now);
            if (_versionClicks.Count < 5) return;
            _versionClicks.Clear();
            ShowTestMenu();
        }

        private void ShowTestMenu()
        {
            bool fresh = TestMode.Fresh, free = TestMode.SimulateFree;
            // "Exit test mode" replaces the button of a mode that's on. If both are on, say which is which.
            string freshLabel = fresh ? (free ? "Exit fresh install" : "Exit test mode") : "First run";
            string freeLabel = free ? (fresh ? "Exit free version" : "Exit test mode") : "Back to basic (non Pro)";
            var answer = ChoiceDialog.Ask(this, "Test mode",
                "Try Sofa Keyboard as a new install, or without Pro. Your real settings and Pro purchase aren't changed. Rating prompt shows the launch rating prompt after 7 seconds.",
                (freshLabel, "fresh", false), (freeLabel, "free", false), ("Rating prompt", "rating", false), ("Cancel", "cancel", false));
            switch (answer)
            {
                case "fresh":
                    if (fresh) TestMode.ExitFresh(); else TestMode.StartFresh();
                    break;
                case "free":
                    TestMode.SetSimulateFree(!free);
                    break;
                case "rating":
                    TestMode.RequestRatingPrompt();
                    break;
            }
        }

        private void OnTestModeChanged() => Dispatcher.InvokeAsync(UpdateTestBanners);

        private void UpdateTestBanners()
        {
            TestFreshBanner.Visibility = TestMode.Fresh ? Visibility.Visible : Visibility.Collapsed;
            TestFreeBanner.Visibility = TestMode.SimulateFree ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ExitFresh_Click(object sender, RoutedEventArgs e) => TestMode.ExitFresh();
        private void ExitFree_Click(object sender, RoutedEventArgs e) => TestMode.SetSimulateFree(false);

        // ============================================================ Navigation

        private void Advanced_Click(object sender, RoutedEventArgs e) => ShowPage(advanced: true);

        /// <summary>Credits links open in the default browser (the app itself never goes online).</summary>
        private void CreditLink_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log.Error("Credits link", ex);
            }
            e.Handled = true;
        }

        // ============================================================ Feedback

        private void SendFeedback_Click(object sender, RoutedEventArgs e) => FeedbackDialog.Open(this, _settings);

        /// <summary>From the crash prompt: Advanced, with the feedback box open on Problem and details ticked.</summary>
        internal void OpenFeedback(FeedbackKind kind, bool details)
        {
            ShowPage(advanced: true);
            Dispatcher.InvokeAsync(() => FeedbackDialog.Open(this, _settings, kind, details), DispatcherPriority.Loaded);
        }

        private void Credits_Click(object sender, RoutedEventArgs e)
        {
            bool open = CreditsPanel.Visibility != Visibility.Visible;
            CreditsPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            CreditsChevron.Data = Icons.Get(open ? "up" : "down");
            if (open) Dispatcher.InvokeAsync(() => CreditsPanel.BringIntoView(), DispatcherPriority.Loaded);
        }
        private void Back_Click(object sender, RoutedEventArgs e) => ShowPage(advanced: false);
        private void Close_Click(object sender, RoutedEventArgs e) => Close();
        private void HotkeySetup_Click(object sender, RoutedEventArgs e) => HotkeySetupRequested?.Invoke();

        private void Reset_Click(object sender, RoutedEventArgs e)
        {
            var answer = ChoiceDialog.Ask(this, "Reset to defaults?",
                "Puts every setting back to how it was when you installed Sofa Keyboard.",
                ("Reset all", "all", true), ("Keep hotkeys", "keep", false), ("Cancel", "cancel", false));
            if (answer is not ("all" or "keep")) return;
            ResetRequested?.Invoke(answer == "keep");
            Close();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (AdvancedPage.Visibility == Visibility.Visible) ShowPage(advanced: false);
            else Close();
        }

        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            // No maximise (double-clicking the title area or Win+Up would otherwise do it).
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
        }
    }
}
