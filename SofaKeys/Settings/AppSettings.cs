using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace SofaKeys.Settings
{
    public enum KeyboardLayoutKind { UK, US }
    /// <summary>
    /// Standard: Light, Dark, System (Auto). Metallic (Pro): Aluminium, Graphite, ProAuto. Retro (Pro): RetroLight, RetroDark, RetroAuto.
    /// The Auto ones follow Windows light and dark mode. Names are saved in settings.json, so never rename them.
    /// </summary>
    public enum ThemeChoice { Light, Dark, System, Aluminium, Graphite, ProAuto, RetroLight, RetroDark, RetroAuto, HiFiDark }
    /// <summary>Custom = resized by hand (no preset highlighted).</summary>
    public enum QuickSize { Small, Medium, Large, Custom }
    public enum HotkeyLabelMode { Keys, Name, IconOnly }

    public sealed class HotkeyDef : INotifyPropertyChanged
    {
        /// <summary>
        /// Special action, not a real key: "App switcher". Holds Alt down between clicks so each
        /// click moves one window further in Alt+Tab, then lets go after a short pause to switch.
        /// </summary>
        public const int SwitchAppHold = 0x10000;

        private string _name = "";
        private string _icon = "star";
        private List<int> _keys = new();
        private List<int> _keys2 = new();

        public string Name { get => _name; set { _name = value; OnChanged(); } }
        public string Icon { get => _icon; set { _icon = value; OnChanged(); } }
        /// <summary>Virtual key codes pressed together, modifiers first. Up to three.</summary>
        public List<int> Keys { get => _keys; set { _keys = value ?? new List<int>(); OnChanged(); } }
        /// <summary>
        /// Split key: when set, the key is drawn as two halves. Top half sends <see cref="Keys"/>, bottom half sends these
        /// (for example Volume up on top, Volume down below). Empty = a normal single key.
        /// </summary>
        public List<int> Keys2 { get => _keys2; set { _keys2 = value ?? new List<int>(); OnChanged(); } }
        [JsonIgnore] public bool IsSplit => _keys2.Count > 0;

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnChanged([CallerMemberName] string? p = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));

        public HotkeyDef Clone() => new HotkeyDef { Name = Name, Icon = Icon, Keys = new List<int>(Keys), Keys2 = new List<int>(Keys2) };
    }

    /// <summary>
    /// Every user setting, with the shipping defaults. Saved as JSON on this PC only.
    /// </summary>
    public sealed class AppSettings : INotifyPropertyChanged
    {
        // Behaviour
        private bool _keepOnTop = false;
        private bool _autoOpen = false;
        private bool _showBubble = false;
        // Keyboard
        private bool _showNumpad = false;
        private bool _autocorrect = false;
        private bool _fixSpelling = false;
        private bool _accentsEnabled = true;
        private List<string>? _accentSets;
        private bool _showAccentKey;
        private bool _showEmojiButton = true;
        private bool _showBubbleButton = false;
        private bool _showVoiceButton = false;
        private bool _hideAfterEnter = false;
        // Size
        private QuickSize _quickSize = QuickSize.Medium;
        private bool _rememberSize = true;
        // Appearance
        private ThemeChoice _theme = ThemeChoice.System;
        private double _textScale = 1.0;
        private double _transparency = 0.0;
        private bool _fadeWhenIdle = false;
        // Hotkeys
        private bool _hotkeysEnabled = false;
        private HotkeyLabelMode _hotkeyLabel = HotkeyLabelMode.Keys;
        private List<HotkeyDef> _hotkeys = DefaultHotkeys();
        // Advanced
        private KeyboardLayoutKind _layout = DetectWindowsLayout();
        private bool _showCtrl, _showAlt, _showWin, _showDelete, _showBackslash, _showBacktick;
        private bool _clickSound = true;
        private double _volume = 0.3;
        private bool _startWithWindows = false;
        private bool _startAsBubble = false;
        private bool _smartArrows = true;
        private bool _repeatKeys = true;
        private bool _holdBackspaceClears = true;

        public bool KeepOnTop { get => _keepOnTop; set => Set(ref _keepOnTop, value); }
        public bool AutoOpen { get => _autoOpen; set => Set(ref _autoOpen, value); }
        public bool ShowBubble { get => _showBubble; set => Set(ref _showBubble, value); }
        public bool ShowNumpad { get => _showNumpad; set => Set(ref _showNumpad, value); }
        /// <summary>"Suggest next words" in Settings: the whole suggestion bar (named Autocorrect in saved settings from earlier versions).</summary>
        public bool Autocorrect { get => _autocorrect; set => Set(ref _autocorrect, value); }
        /// <summary>"Fix spelling when I press Space": swap clear misspellings on Space or . , ? ! (Undo puts the word back).</summary>
        public bool FixSpelling { get => _fixSpelling; set => Set(ref _fixSpelling, value); }
        /// <summary>Hold a letter (or some symbol keys) for accents and extra symbols. On by default, including after the update.</summary>
        public bool AccentsEnabled { get => _accentsEnabled; set => Set(ref _accentsEnabled, value); }
        /// <summary>Ticked accent set ids. Null = never saved: filled once from the installed keyboard languages, then never re-detected.</summary>
        public List<string>? AccentSets { get => _accentSets; set => Set(ref _accentSets, value); }
        /// <summary>Optional "Accent" extra key: the next key clicked opens its accents straight away.</summary>
        public bool ShowAccentKey { get => _showAccentKey; set => Set(ref _showAccentKey, value); }
        /// <summary>Emoji button on the keyboard bar.</summary>
        public bool ShowEmojiButton { get => _showEmojiButton; set => Set(ref _showEmojiButton, value); }
        /// <summary>Bubble on/off button on the keyboard bar.</summary>
        public bool ShowBubbleButton { get => _showBubbleButton; set => Set(ref _showBubbleButton, value); }
        /// <summary>Voice typing (Win+H) button on the keyboard bar.</summary>
        public bool ShowVoiceButton { get => _showVoiceButton; set => Set(ref _showVoiceButton, value); }
        /// <summary>Hide the keyboard after Enter is pressed (Advanced > Typing).</summary>
        public bool HideAfterEnter { get => _hideAfterEnter; set => Set(ref _hideAfterEnter, value); }
        public QuickSize QuickSize { get => _quickSize; set => Set(ref _quickSize, value); }
        public bool RememberSize { get => _rememberSize; set => Set(ref _rememberSize, value); }
        public ThemeChoice Theme { get => _theme; set => Set(ref _theme, value); }
        /// <summary>The last free (non-Pro) theme picked. Used when Pro isn't available (refund, or test mode's free version).</summary>
        public ThemeChoice LastFreeTheme { get; set; } = ThemeChoice.System;
        /// <summary>0.7 to 1.3. 1.0 = 100%.</summary>
        public double TextScale { get => _textScale; set => Set(ref _textScale, Clamp(value, 0.7, 1.3)); }
        /// <summary>Text size remembered for each theme (by the theme showing, Auto resolved). Missing = the middle (1.0).</summary>
        public Dictionary<string, double> TextScaleByTheme { get; set; } = new();
        /// <summary>0 to 0.3. 0 = solid. Anything past about 30% is too see-through to type on.</summary>
        public double Transparency { get => _transparency; set => Set(ref _transparency, Clamp(value, 0, 0.3)); }
        /// <summary>Only go see-through while the mouse isn't over the keyboard.</summary>
        public bool FadeWhenIdle { get => _fadeWhenIdle; set => Set(ref _fadeWhenIdle, value); }
        /// <summary>Transparency just before "Transparent when not in use" was switched on, so switching it off puts it back.</summary>
        public double? TransparencyBeforeFade { get; set; }
        public bool HotkeysEnabled { get => _hotkeysEnabled; set => Set(ref _hotkeysEnabled, value); }
        /// <summary>What shows under each hotkey's icon on the keyboard.</summary>
        public HotkeyLabelMode HotkeyLabel { get => _hotkeyLabel; set => Set(ref _hotkeyLabel, value); }
        public List<HotkeyDef> Hotkeys { get => _hotkeys; set => Set(ref _hotkeys, value ?? DefaultHotkeys()); }

        // Saved hotkey setups. "Default" is always DefaultHotkeys(); these two are the user's. Null = empty slot.
        private List<HotkeyDef>? _custom1, _custom2;
        public List<HotkeyDef>? Custom1 { get => _custom1; set => Set(ref _custom1, value); }
        public List<HotkeyDef>? Custom2 { get => _custom2; set => Set(ref _custom2, value); }

        public static List<HotkeyDef> CloneHotkeys(IEnumerable<HotkeyDef> source)
        {
            var list = new List<HotkeyDef>();
            foreach (var h in source) list.Add(h.Clone());
            return list;
        }

        /// <summary>Same names, icons and keys, in the same order.</summary>
        public static bool SameHotkeys(IReadOnlyList<HotkeyDef>? a, IReadOnlyList<HotkeyDef>? b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].Name != b[i].Name || a[i].Icon != b[i].Icon) return false;
                if (!a[i].Keys.SequenceEqual(b[i].Keys) || !a[i].Keys2.SequenceEqual(b[i].Keys2)) return false;
            }
            return true;
        }
        public KeyboardLayoutKind Layout { get => _layout; set => Set(ref _layout, value); }
        public bool ShowCtrl { get => _showCtrl; set => Set(ref _showCtrl, value); }
        public bool ShowAlt { get => _showAlt; set => Set(ref _showAlt, value); }
        public bool ShowWin { get => _showWin; set => Set(ref _showWin, value); }
        public bool ShowDelete { get => _showDelete; set => Set(ref _showDelete, value); }
        public bool ShowBackslash { get => _showBackslash; set => Set(ref _showBackslash, value); }
        public bool ShowBacktick { get => _showBacktick; set => Set(ref _showBacktick, value); }
        public bool ClickSound { get => _clickSound; set => Set(ref _clickSound, value); }
        /// <summary>0 to 1.</summary>
        public double Volume { get => _volume; set => Set(ref _volume, Clamp(value, 0, 1)); }
        public bool StartWithWindows { get => _startWithWindows; set => Set(ref _startWithWindows, value); }
        public bool StartAsBubble { get => _startAsBubble; set => Set(ref _startAsBubble, value); }
        public bool SmartArrows { get => _smartArrows; set => Set(ref _smartArrows, value); }
        public bool RepeatKeys { get => _repeatKeys; set => Set(ref _repeatKeys, value); }
        /// <summary>Holding Backspace for about a second clears everything before the cursor on that line.</summary>
        public bool HoldBackspaceClears { get => _holdBackspaceClears; set => Set(ref _holdBackspaceClears, value); }

        // Remembered window placement (not shown in settings)
        public double? WindowLeft { get; set; }
        public double? WindowTop { get; set; }
        public double? WindowWidth { get; set; }
        public double? WindowHeight { get; set; }
        public string? ScreenSignature { get; set; }
        public double? BubbleLeft { get; set; }
        public double? BubbleTop { get; set; }
        /// <summary>Bumped when the default sizes change, so old remembered sizes are dropped once.</summary>
        public int PlacementVersion { get; set; }

        // ---- Store rating prompts. Not touched by Reset to defaults. ----
        private int _launchCount, _bannerDismissCount;
        private bool _hasRated, _neverPromptRating;
        /// <summary>Incremented once per app start.</summary>
        public int LaunchCount { get => _launchCount; set => Set(ref _launchCount, value); }
        /// <summary>User has opened the Store rating dialog from the app.</summary>
        public bool HasRated { get => _hasRated; set => Set(ref _hasRated, value); }
        /// <summary>User chose "Don't ask again" on the launch prompt.</summary>
        public bool NeverPromptRating { get => _neverPromptRating; set => Set(ref _neverPromptRating, value); }
        /// <summary>Times the settings banner's X was clicked. 2 or more hides it for good.</summary>
        public int BannerDismissCount { get => _bannerDismissCount; set => Set(ref _bannerDismissCount, value); }
        public const int CurrentPlacementVersion = 2;

        // ---- Pro and first run. Not touched by Reset to defaults. ----
        /// <summary>Last known Pro ownership, so Pro themes work offline. Re-checked with the Store at every start.</summary>
        public bool ProUnlocked { get; set; }
        /// <summary>First-run tips have been shown (or skipped).</summary>
        public bool TipsShown { get; set; }
        /// <summary>Time stamp of the newest crash the "closed unexpectedly" prompt has already shown. Not touched by Reset.</summary>
        public string? LastSeenCrash { get; set; }

        public static List<HotkeyDef> DefaultHotkeys() => new()
        {
            new HotkeyDef { Name = "Copy", Icon = "copy", Keys = new List<int> { 0x11, 0x43 } },
            new HotkeyDef { Name = "Paste", Icon = "paste", Keys = new List<int> { 0x11, 0x56 } },
            new HotkeyDef { Name = "App switcher", Icon = "switch", Keys = new List<int> { HotkeyDef.SwitchAppHold } },
            new HotkeyDef { Name = "Play or pause", Icon = "play", Keys = new List<int> { 0xB3 } }
        };

        /// <summary>
        /// First-run layout: UK if Windows' current input language is English (UK) or English (Ireland), otherwise US.
        /// Only used for brand-new settings and Reset to defaults; saved settings always win.
        /// </summary>
        public static KeyboardLayoutKind DetectWindowsLayout()
        {
            try
            {
                int langId = (int)(Native.NativeMethods.GetKeyboardLayout(0).ToInt64() & 0xFFFF);
                return langId == 0x0809 || langId == 0x1809 ? KeyboardLayoutKind.UK : KeyboardLayoutKind.US;
            }
            catch
            {
                return KeyboardLayoutKind.UK;
            }
        }

        /// <summary>Puts every setting, and the remembered window placement, back to defaults. Optionally keeps the hotkeys as they are.</summary>
        public void ResetToDefaults(bool keepHotkeys = false)
        {
            var d = new AppSettings();
            KeepOnTop = d.KeepOnTop; AutoOpen = d.AutoOpen; ShowBubble = d.ShowBubble;
            ShowNumpad = d.ShowNumpad; Autocorrect = d.Autocorrect; FixSpelling = d.FixSpelling; AccentsEnabled = d.AccentsEnabled; ShowAccentKey = d.ShowAccentKey; ShowEmojiButton = d.ShowEmojiButton;
            ShowBubbleButton = d.ShowBubbleButton; ShowVoiceButton = d.ShowVoiceButton; HideAfterEnter = d.HideAfterEnter;
            QuickSize = d.QuickSize; RememberSize = d.RememberSize;
            Theme = d.Theme; TextScaleByTheme = new(); TextScale = d.TextScale; Transparency = d.Transparency; FadeWhenIdle = d.FadeWhenIdle; TransparencyBeforeFade = null;
            if (!keepHotkeys) { HotkeysEnabled = d.HotkeysEnabled; HotkeyLabel = d.HotkeyLabel; Hotkeys = DefaultHotkeys(); }
            Layout = d.Layout; ShowCtrl = ShowAlt = ShowWin = ShowDelete = ShowBackslash = ShowBacktick = false;
            ClickSound = d.ClickSound; Volume = d.Volume;
            StartWithWindows = d.StartWithWindows; StartAsBubble = d.StartAsBubble;
            SmartArrows = d.SmartArrows; RepeatKeys = d.RepeatKeys; HoldBackspaceClears = d.HoldBackspaceClears;
            WindowLeft = WindowTop = WindowWidth = WindowHeight = null; ScreenSignature = null;
            BubbleLeft = BubbleTop = null;
            OnChanged(nameof(ResetToDefaults));
        }

        /// <summary>Raise after editing a hotkey in place so the keyboard redraws.</summary>
        public void NotifyHotkeysChanged() => OnChanged(nameof(Hotkeys));

        public event PropertyChangedEventHandler? PropertyChanged;

        private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            OnChanged(name);
        }

        private void OnChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}
