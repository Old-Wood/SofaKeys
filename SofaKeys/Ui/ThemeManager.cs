using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Microsoft.Win32;
using SofaKeys.Settings;

namespace SofaKeys.Ui
{
    /// <summary>
    /// Colours for every theme. Pushes brushes into Application.Resources
    /// so every window (using DynamicResource) switches theme live.
    /// Standard (Light, Dark, Match Windows) is free. Metallic (Aluminium, Graphite, Auto) and Retro (Light, Dark, Auto) are Pro.
    /// </summary>
    internal static class ThemeManager
    {
        public static bool IsDark { get; private set; }
        /// <summary>The theme actually showing, with the Auto ones resolved: Light, Dark, Aluminium, Graphite, RetroLight or RetroDark.</summary>
        public static ThemeChoice Active { get; private set; } = ThemeChoice.Light;
        /// <summary>Thin line drawn around the keyboard.</summary>
        public static Brush OutlineBrush { get; private set; } = Brushes.Transparent;
        /// <summary>Key legends show in capitals (Retro). Display only; typing is unchanged.</summary>
        public static bool KeyCaps { get; private set; }
        /// <summary>Bumps on every theme change (used to cache the taskbar preview).</summary>
        public static int Version { get; private set; }
        public static event Action? Changed;

        private static readonly FontFamily PlexMono =
            new(new Uri("pack://application:,,,/"), "./Assets/Fonts/#IBM Plex Mono, ./Assets/Fonts/#IBM Plex Mono SmBld, Consolas");

        public static bool IsPro(ThemeChoice choice) =>
            choice is ThemeChoice.Aluminium or ThemeChoice.Graphite or ThemeChoice.ProAuto
                   or ThemeChoice.RetroLight or ThemeChoice.RetroDark or ThemeChoice.RetroAuto or ThemeChoice.HiFiDark;

        /// <summary>Auto themes follow Windows light and dark mode.</summary>
        public static ThemeChoice Resolve(ThemeChoice choice) => choice switch
        {
            ThemeChoice.ProAuto => WindowsUsesDarkApps() ? ThemeChoice.Graphite : ThemeChoice.Aluminium,
            ThemeChoice.RetroAuto => WindowsUsesDarkApps() ? ThemeChoice.RetroDark : ThemeChoice.RetroLight,
            ThemeChoice.System => WindowsUsesDarkApps() ? ThemeChoice.Dark : ThemeChoice.Light,
            _ => choice
        };

        public static void Apply(ThemeChoice choice)
        {
            choice = Resolve(choice);
            bool dark = choice is ThemeChoice.Dark or ThemeChoice.Graphite or ThemeChoice.RetroDark or ThemeChoice.HiFiDark;
            IsDark = dark;
            Active = choice;
            var r = Application.Current.Resources;

            // Shared light or dark base (settings windows, cards, switches)
            Set(r, "WindowBg", dark ? "#1A1D23" : "#E9ECF1");
            Set(r, "KeyBg", dark ? "#2B2F38" : "#FFFFFF");
            Set(r, "ModBg", dark ? "#22252D" : "#DADFE7");
            Set(r, "KeyPressedBg", dark ? "#33415E" : "#BFD1F7");
            Set(r, "Fg", dark ? "#F1F2F4" : "#14161B");
            Set(r, "FgMuted", dark ? "#A3A9B4" : "#4A5160");
            Set(r, "Accent", dark ? "#3D7BFF" : "#2463EB");
            Set(r, "AccentSoft", dark ? "#24324F" : "#D6E2FB");
            Set(r, "OnAccent", "#FFFFFF");
            Set(r, "CardBg", dark ? "#23262E" : "#FFFFFF");
            Set(r, "InsetBg", dark ? "#15171C" : "#DADFE7");
            Set(r, "LineBg", dark ? "#1A1D23" : "#DADFE7");
            Set(r, "SwitchOff", dark ? "#454A55" : "#B8C0CC");
            Set(r, "RowHover", dark ? "#2C3039" : "#F1F3F7");
            Set(r, "Danger", dark ? "#FF8A80" : "#B42318");
            Set(r, "KeyShadow", dark ? "#73000000" : "#24141B1B");
            Set(r, "KeyboardBg", dark ? "#1A1D23" : "#E9ECF1");
            r["KeyboardTexture"] = Brushes.Transparent;
            r["KeyCorner"] = new CornerRadius(12);
            r["KeyShadowOpacity"] = dark ? 0.45 : 0.14;
            r["KeyFont"] = Application.Current.Resources["UiFont"];
            r["SectionHeaderFont"] = Application.Current.Resources["UiFont"];
            KeyCaps = false;
            SetDepth(r, tall: false);
            OutlineBrush = Frozen(new SolidColorBrush(dark ? Color.FromArgb(0x60, 0, 0, 0) : Color.FromArgb(0x30, 0, 0, 0)));

            // Theme-specific keys start unset; anything a theme doesn't set falls back to today's look below.
            foreach (var k in new[] { "HotkeyBg", "HotkeyFg", "HotkeyIcon", "SpaceBg", "EnterBg", "EnterFg", "BarFg" }) r.Remove(k);

            switch (choice)
            {
                case ThemeChoice.Aluminium: ApplyAluminium(r); break;
                case ThemeChoice.Graphite: ApplyGraphite(r); break;
                case ThemeChoice.RetroLight: ApplyRetroLight(r); break;
                case ThemeChoice.RetroDark: ApplyRetroDark(r); break;
                case ThemeChoice.HiFiDark: ApplyHiFiDark(r); break;
            }

            Default(r, "HotkeyBg", "AccentSoft");
            Default(r, "HotkeyFg", "Fg");
            Default(r, "HotkeyIcon", "Fg");
            Default(r, "SpaceBg", "KeyBg");
            Default(r, "EnterBg", "ModBg");
            Default(r, "EnterFg", "Fg");
            Default(r, "BarFg", "FgMuted");

            Version++;
            Changed?.Invoke();
        }

        /// <summary>
        /// Colours for a theme's preview tile (frame, letter key, and the wider swatch that shows its character:
        /// hotkey colour for Standard, function keys for Metallic, Enter for Retro). Pass a resolved theme, not an Auto one.
        /// </summary>
        public static (Brush Frame, Brush Key, Brush Wide) Swatch(ThemeChoice t) => t switch
        {
            ThemeChoice.Dark => (Solid("#1A1D23"), Solid("#2B2F38"), Solid("#24324F")),
            ThemeChoice.Aluminium => (Vertical(("#F4F6F9", 0), ("#7A8290", 1)), Vertical(("#FFFFFF", 0), ("#F1F2F4", 1)), Vertical(("#B3BBC7", 0), ("#949DAB", 1))),
            ThemeChoice.Graphite => (Vertical(("#505257", 0), ("#2C2E32", 1)), Vertical(("#242528", 0), ("#1B1C1F", 1)), Vertical(("#2B2C30", 0), ("#222327", 1))),
            ThemeChoice.RetroLight => (Vertical(("#E9E2D0", 0), ("#C4B99D", 1)), Vertical(("#FCF8EE", 0), ("#EFE6CF", 1)), Vertical(("#D98E5C", 0), ("#BE7244", 1))),
            ThemeChoice.RetroDark => (Vertical(("#D6CDB9", 0), ("#B3A88F", 1)), Vertical(("#4D423A", 0), ("#2F2722", 1)), Vertical(("#BF5A4E", 0), ("#9E463C", 1))),
            ThemeChoice.HiFiDark => (Vertical(("#2A2724", 0), ("#121110", 1)), Vertical(("#4D423A", 0), ("#2F2722", 1)), Vertical(("#C9A66B", 0), ("#A8864E", 1))),
            _ => (Solid("#E9ECF1"), Solid("#FFFFFF"), Solid("#D6E2FB"))
        };

        private static Brush Solid(string hex) => Frozen(new SolidColorBrush(ParseColor(hex)));

        private static void Default(ResourceDictionary r, string key, string from)
        {
            if (!r.Contains(key)) r[key] = r[from];
        }

        /// <summary>
        /// Key depth. Flat: today's 2 px shadow. Tall: a darker 5 px key side under each key plus a soft shadow below.
        /// </summary>
        private static void SetDepth(ResourceDictionary r, bool tall)
        {
            r["KeySideOpacity"] = tall ? 1.0 : 0.0;
            r["KeyShadowMargin"] = new Thickness(0, tall ? 5 : 2, 0, 0);
            r["KeyFaceMargin"] = new Thickness(0, 0, 0, tall ? 5 : 2);
            r["KeyPressedMargin"] = tall ? new Thickness(0, 4, 0, 1) : new Thickness(0, 2, 0, 0);
            if (tall)
            {
                var fx = new DropShadowEffect { Color = Colors.Black, BlurRadius = 8, ShadowDepth = 3, Direction = 270, Opacity = 0.18 };
                fx.Freeze();
                r["KeyDropEffect"] = fx;
            }
            else
            {
                r["KeyDropEffect"] = null;
            }
        }

        /// <summary>Anodised silver frame darkening towards the bottom, white letter keys, blue-grey function keys.</summary>
        private static void ApplyAluminium(ResourceDictionary r)
        {
            r["KeyboardBg"] = Vertical(("#F4F6F9", 0), ("#7A8290", 1));
            r["KeyboardTexture"] = Brushing(Color.FromArgb(0x4D, 255, 255, 255), Color.FromArgb(0x09, 0, 0, 0), Color.FromArgb(0x1A, 255, 255, 255));
            r["KeyBg"] = Vertical(("#FFFFFF", 0), ("#F1F2F4", 1));
            var mod = Vertical(("#B3BBC7", 0), ("#949DAB", 1));
            r["ModBg"] = mod;
            r["SpaceBg"] = mod;
            r["HotkeyBg"] = mod;
            Set(r, "HotkeyIcon", "#2B3442");
            Set(r, "HotkeyFg", "#1E2024");
            Set(r, "Fg", "#1E2024");
            Set(r, "FgMuted", "#3A3E45");
            Set(r, "KeyShadow", "#59000000");
            r["KeyCorner"] = new CornerRadius(8);
            OutlineBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x73, 0x3C, 0x40, 0x48)));

            // Settings and other windows in brushed silver to match
            r["WindowBg"] = Vertical(("#EEF0F3", 0), ("#D9DCE1", 1));
            Set(r, "CardBg", "#FBFBFC");
            Set(r, "InsetBg", "#D3D7DD");
            Set(r, "LineBg", "#CDD1D7");
            Set(r, "RowHover", "#EEF0F3");
            Set(r, "SwitchOff", "#A9AEB6");
            Set(r, "Accent", "#3A66C4");
            Set(r, "AccentSoft", "#DCE3F2");
        }

        /// <summary>Space grey frame, matte black keys.</summary>
        private static void ApplyGraphite(ResourceDictionary r)
        {
            r["KeyboardBg"] = Vertical(("#505257", 0), ("#2C2E32", 1));
            r["KeyboardTexture"] = Brushing(Color.FromArgb(0x06, 255, 255, 255), Color.FromArgb(0x0D, 0, 0, 0), Color.FromArgb(0x00, 0, 0, 0));
            r["KeyBg"] = Vertical(("#242528", 0), ("#1B1C1F", 1));
            r["ModBg"] = Vertical(("#2B2C30", 0), ("#222327", 1));
            Set(r, "Fg", "#ECEDEF");
            Set(r, "FgMuted", "#A4A7AD");
            Set(r, "KeyShadow", "#B3000000");
            r["KeyCorner"] = new CornerRadius(8);
            OutlineBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255)));

            // Settings and other windows in deep space grey to match
            r["WindowBg"] = Vertical(("#1D1E21", 0), ("#151618", 1));
            Set(r, "CardBg", "#232427");
            Set(r, "InsetBg", "#121315");
            Set(r, "LineBg", "#1A1B1E");
            Set(r, "RowHover", "#2B2C30");
            Set(r, "SwitchOff", "#46484E");
            Set(r, "Accent", "#5E8FE8");
            Set(r, "AccentSoft", "#243048");
        }

        /// <summary>Cream case, ivory keys, tan function keys and an orange Enter. Tall keys and a monospaced font.</summary>
        private static void ApplyRetroLight(ResourceDictionary r)
        {
            r["KeyboardBg"] = Vertical(("#E9E2D0", 0), ("#C4B99D", 1));
            r["KeyboardTexture"] = Brushing(Color.FromArgb(0x4D, 255, 255, 255), Color.FromArgb(0x09, 0, 0, 0), Color.FromArgb(0x1A, 255, 255, 255));
            r["KeyBg"] = Vertical(("#FCF8EE", 0), ("#EFE6CF", 1));
            var mod = Vertical(("#D2C49E", 0), ("#B8A87D", 1));
            r["ModBg"] = mod;
            r["HotkeyBg"] = mod;
            r["EnterBg"] = Vertical(("#D98E5C", 0), ("#BE7244", 1));
            Set(r, "EnterFg", "#FFFFFF");
            Set(r, "Fg", "#3B3528");
            Set(r, "BarFg", "#3B3528");
            Set(r, "HotkeyIcon", "#A85F33");
            Set(r, "HotkeyFg", "#3B3528");
            Set(r, "KeyPressedBg", "#E6D7B5");
            Set(r, "KeyShadow", "#47000000");
            RetroShared(r);
            OutlineBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x66, 0x6E, 0x64, 0x52)));

            r["WindowBg"] = Vertical(("#F1EBDD", 0), ("#E3DAC4", 1));
            Set(r, "CardBg", "#FBF7EC");
            Set(r, "LineBg", "#DCD2BA");
            Set(r, "InsetBg", "#DCD2BA");
            Set(r, "FgMuted", "#6E6452");
            Set(r, "Accent", "#BE7244");
            Set(r, "AccentSoft", "#F3E3D3");
            Set(r, "SwitchOff", "#C9BEA2");
            Set(r, "RowHover", "#F4EEE0");
        }

        /// <summary>Beige case with dark brown keys, light legends and a red Enter. Tall keys and a monospaced font.</summary>
        private static void ApplyRetroDark(ResourceDictionary r)
        {
            r["KeyboardBg"] = Vertical(("#D6CDB9", 0), ("#B3A88F", 1));
            r["KeyboardTexture"] = Brushing(Color.FromArgb(0x4D, 255, 255, 255), Color.FromArgb(0x09, 0, 0, 0), Color.FromArgb(0x1A, 255, 255, 255));
            r["KeyBg"] = Vertical(("#4D423A", 0), ("#2F2722", 1));
            var mod = Vertical(("#6E6055", 0), ("#54483F", 1));
            r["ModBg"] = mod;
            r["HotkeyBg"] = mod;
            r["EnterBg"] = Vertical(("#BF5A4E", 0), ("#9E463C", 1));
            Set(r, "EnterFg", "#FFFFFF");
            Set(r, "Fg", "#EDE3D0");
            Set(r, "BarFg", "#3B342C"); // dark text on the beige case
            Set(r, "HotkeyIcon", "#E08A7E");
            Set(r, "HotkeyFg", "#EDE3D0");
            Set(r, "KeyPressedBg", "#6A5A4E");
            Set(r, "KeyShadow", "#47000000");
            RetroShared(r);
            OutlineBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x73, 0x5E, 0x50, 0x47)));

            r["WindowBg"] = Vertical(("#2D2521", 0), ("#1F1916", 1));
            Set(r, "CardBg", "#3A302A");
            Set(r, "LineBg", "#2A221E");
            Set(r, "InsetBg", "#261F1B");
            Set(r, "FgMuted", "#B5A88F");
            Set(r, "Accent", "#BF5A4E");
            Set(r, "AccentSoft", "#4A332D");
            Set(r, "SwitchOff", "#5E5047");
            Set(r, "RowHover", "#43382F");
        }

        /// <summary>Vintage hi-fi: black case, brown keys, gold lettering and a gold Enter. Tall keys and a monospaced font.</summary>
        private static void ApplyHiFiDark(ResourceDictionary r)
        {
            r["KeyboardBg"] = Vertical(("#2A2724", 0), ("#121110", 1));
            r["KeyboardTexture"] = Brushing(Color.FromArgb(0x06, 255, 255, 255), Color.FromArgb(0x0D, 0, 0, 0), Color.FromArgb(0x00, 0, 0, 0));
            r["KeyBg"] = Vertical(("#4D423A", 0), ("#2F2722", 1));
            var mod = Vertical(("#6E6055", 0), ("#54483F", 1));
            r["ModBg"] = mod;
            r["HotkeyBg"] = mod;
            r["EnterBg"] = Vertical(("#C9A66B", 0), ("#A8864E", 1));
            Set(r, "EnterFg", "#1E1A16");
            Set(r, "Fg", "#E2C48A");          // gold lettering
            Set(r, "BarFg", "#E2C48A");
            Set(r, "HotkeyIcon", "#E2C48A");
            Set(r, "HotkeyFg", "#E2C48A");
            Set(r, "KeyPressedBg", "#5A4D40");
            Set(r, "KeyShadow", "#47000000");
            RetroShared(r);
            OutlineBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255)));

            r["WindowBg"] = Vertical(("#262320", 0), ("#171513", 1));
            Set(r, "CardBg", "#2E2A26");
            Set(r, "LineBg", "#201D1A");
            Set(r, "InsetBg", "#1A1816");
            Set(r, "FgMuted", "#B8A98C");
            Set(r, "Accent", "#C9A66B");
            Set(r, "OnAccent", "#1E1A16");
            Set(r, "AccentSoft", "#3D3428");
            Set(r, "SwitchOff", "#5A5048");
            Set(r, "RowHover", "#36312C");
        }

        private static void RetroShared(ResourceDictionary r)
        {
            r["KeyFont"] = PlexMono;
            r["SectionHeaderFont"] = PlexMono;
            KeyCaps = true;
            SetDepth(r, tall: true);
            r["KeyCorner"] = new CornerRadius(8);
        }

        private static void Set(ResourceDictionary r, string key, string hex) =>
            r[key] = Frozen(new SolidColorBrush(ParseColor(hex)));

        private static Brush Vertical(params (string Hex, double Offset)[] stops)
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            foreach (var (hex, offset) in stops) b.GradientStops.Add(new GradientStop(ParseColor(hex), offset));
            return Frozen(b);
        }

        /// <summary>Fine vertical lines repeating every 4 pixels, like brushed metal.</summary>
        private static Brush Brushing(Color light, Color dark, Color soft)
        {
            var b = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = new Point(0, 0),
                EndPoint = new Point(4, 0),
                SpreadMethod = GradientSpreadMethod.Repeat
            };
            b.GradientStops.Add(new GradientStop(light, 0));
            b.GradientStops.Add(new GradientStop(light, 0.25));
            b.GradientStops.Add(new GradientStop(dark, 0.25));
            b.GradientStops.Add(new GradientStop(dark, 0.5));
            b.GradientStops.Add(new GradientStop(soft, 0.5));
            b.GradientStops.Add(new GradientStop(soft, 1));
            return Frozen(b);
        }

        private static Color ParseColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        private static Brush Frozen(Brush b)
        {
            b.Freeze();
            return b;
        }

        private static bool WindowsUsesDarkApps()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
            }
            catch
            {
                return false;
            }
        }
    }
}
