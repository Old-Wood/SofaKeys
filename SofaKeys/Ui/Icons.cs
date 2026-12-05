using System.Collections.Generic;
using System.Windows.Media;

namespace SofaKeys.Ui
{
    /// <summary>Line icons (24x24 grid, drawn as strokes) used on hotkeys and in the icon picker.</summary>
    internal static class Icons
    {
        public static readonly IReadOnlyList<(string Key, string Name)> All = new List<(string, string)>
        {
            ("copy", "Copy"), ("paste", "Paste"), ("undo", "Undo"), ("redo", "Redo"),
            ("switch", "Switch app"), ("play", "Play or pause"), ("volume", "Volume"), ("mute", "Mute"),
            ("search", "Search"), ("screenshot", "Screenshot"), ("refresh", "Refresh"), ("star", "Favourite"),
            ("next", "Next track"), ("zoom", "Zoom"), ("mic", "Voice typing"), ("desktop", "Show desktop"), ("clipboard", "Clipboard")
        };

        private static readonly Dictionary<string, string> Paths = new()
        {
            ["copy"] = "M9 11 a2 2 0 0 1 2 -2 h7 a2 2 0 0 1 2 2 v7 a2 2 0 0 1 -2 2 h-7 a2 2 0 0 1 -2 -2 z M5 15 V5 a2 2 0 0 1 2 -2 h8",
            ["paste"] = "M8 4 H7 a2 2 0 0 0 -2 2 v13 a2 2 0 0 0 2 2 h10 a2 2 0 0 0 2 -2 V6 a2 2 0 0 0 -2 -2 h-1 M9 3 h6 v3 H9 z",
            ["undo"] = "M9 14 L4 9 l5 -5 M4 9 h10 a6 6 0 0 1 0 12 h-3",
            ["redo"] = "M15 14 l5 -5 l-5 -5 M20 9 H10 a6 6 0 0 0 0 12 h3",
            ["switch"] = "M4 7 h16 M16 3 l4 4 l-4 4 M20 17 H4 M8 13 l-4 4 l4 4",
            ["play"] = "M6 5 v14 l8 -7 z M17 5 v14",
            ["volume"] = "M4 9 h4 l5 -4 v14 l-5 -4 H4 z M17 9 a4 4 0 0 1 0 6",
            ["mute"] = "M4 9 h4 l5 -4 v14 l-5 -4 H4 z M17 9 l4 6 M21 9 l-4 6",
            ["search"] = "M18 11 a7 7 0 1 1 -14 0 a7 7 0 1 1 14 0 z M20 20 l-4 -4",
            ["screenshot"] = "M4 8 V4 h4 M16 4 h4 v4 M20 16 v4 h-4 M8 20 H4 v-4",
            ["refresh"] = "M20 11 a8 8 0 1 0 -2.3 5.7 M20 4 v7 h-7",
            ["star"] = "M12 3 L14.8 9 L21 9.5 L16.3 13.6 L17.8 20 L12 16.6 L6.2 20 L7.7 13.6 L3 9.5 L9.2 9 Z",
            ["next"] = "M5 5 v14 l8 -7 z M13 5 v14 l7 -7 z",
            ["zoom"] = "M18 11 a7 7 0 1 1 -14 0 a7 7 0 1 1 14 0 z M20 20 l-4 -4 M11 8 v6 M8 11 h6",
            ["mic"] = "M9 6 a3 3 0 0 1 6 0 v5 a3 3 0 0 1 -6 0 z M5 11 a7 7 0 0 0 14 0 M12 18 v3",
            ["desktop"] = "M4 5 h16 v11 H4 z M9 20 h6 M12 16 v4",

            // UI glyphs
            ["pin"] = "M9 4 h6 l-1 5 l3 3 v2 H7 v-2 l3 -3 z M12 14 v6",
            ["autoopen"] = "M5 6 h14 a2 2 0 0 1 2 2 v8 a2 2 0 0 1 -2 2 H5 a2 2 0 0 1 -2 -2 V8 a2 2 0 0 1 2 -2 z M9 9 h2 v6 H9 M10 9 v6",
            ["emoji"] = "M21 12 a9 9 0 1 1 -18 0 a9 9 0 1 1 18 0 z M8.5 14.5 c1 1.2 2.2 1.8 3.5 1.8 s2.5 -0.6 3.5 -1.8 M9 9.5 h0.01 M15 9.5 h0.01",
            ["settings"] = "M4 7 h10 M18 7 h2 M14 7 a2 2 0 1 0 4 0 a2 2 0 1 0 -4 0 M4 17 h4 M12 17 h8 M8 17 a2 2 0 1 0 4 0 a2 2 0 1 0 -4 0",
            ["hide"] = "M6 9 l6 6 l6 -6 M5 20 h14",
            ["bubble"] = "M20 12 a8 8 0 1 1 -16 0 a8 8 0 1 1 16 0 z M8.5 11 h1 M11.5 11 h1 M14.5 11 h1 M9.5 14.5 h5",
            ["down"] = "M6 9 l6 6 l6 -6",
            ["clipboard"] = "M9 3 h6 v3 H9 z M7 5 H5 v16 h14 V5 h-2 M8 11 h8 M8 15 h6",
            ["bolt"] = "M13 3 L5 13 h6 l-1 8 l8 -10 h-6 z",
            ["up"] = "M6 15 l6 -6 l6 6",
            ["undo"] = "M9 14 L4 9 l5 -5 M4 9 h10.5 a5.5 5.5 0 0 1 0 11 H11",
            ["keyboard"] = "M5 6 h14 a2.5 2.5 0 0 1 2.5 2.5 v7 a2.5 2.5 0 0 1 -2.5 2.5 H5 a2.5 2.5 0 0 1 -2.5 -2.5 v-7 A2.5 2.5 0 0 1 5 6 z M6 10 h0.01 M9 10 h0.01 M12 10 h0.01 M15 10 h0.01 M18 10 h0.01 M8 14 h8",
            ["close"] = "M6 6 l12 12 M18 6 L6 18",
            ["back"] = "M15 6 l-6 6 l6 6",
            ["chevron"] = "M9 6 l6 6 l-6 6",
            ["popout"] = "M14 4 h6 v6 M20 4 l-9 9 M18 14 v5 a1 1 0 0 1 -1 1 H5 a1 1 0 0 1 -1 -1 V7 a1 1 0 0 1 1 -1 h5",
            ["shield"] = "M12 3 l8 3 v6 c0 4.5 -3.4 8.2 -8 9 c-4.6 -0.8 -8 -4.5 -8 -9 V6 z M12 9 v4 M12 16 h0.01",
            ["lock"] = "M7 11 h10 a2 2 0 0 1 2 2 v6 a2 2 0 0 1 -2 2 H7 a2 2 0 0 1 -2 -2 v-6 a2 2 0 0 1 2 -2 z M8 11 V8 a4 4 0 0 1 8 0 v3"
        };

        private static readonly Dictionary<string, Geometry> Cache = new();

        public static Geometry Get(string key)
        {
            if (Cache.TryGetValue(key, out var g)) return g;
            try
            {
                g = Geometry.Parse(Paths.TryGetValue(key, out var p) ? p : Paths["star"]);
                g.Freeze();
            }
            catch
            {
                g = Geometry.Empty;
            }
            Cache[key] = g;
            return g;
        }

        public static string NameOf(string key)
        {
            foreach (var (k, n) in All) if (k == key) return n;
            return key;
        }
    }
}
