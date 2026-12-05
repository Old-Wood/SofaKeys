using System.Collections.Generic;
using System.Linq;

namespace SofaKeys.Settings
{
    /// <summary>One ready-made thing a hotkey can do, picked from the "Pick a function" list.</summary>
    internal sealed record HotkeyFunction(
        string Group,
        string Name,
        int[] Keys,
        string? Icon = null,
        string? Hint = null,
        int[]? Keys2 = null,
        string? TopLabel = null,
        string? BottomLabel = null,
        bool SideBySide = false,
        string? Caption = null)
    {
        public bool IsSplit => Keys2 != null;
    }

    /// <summary>
    /// The "Pick a function" list in hotkey setup. Everything here is a standard Windows key or shortcut,
    /// sent the same way as a recorded hotkey, so it works in any app.
    /// </summary>
    internal static class HotkeyFunctions
    {
        private const int Ctrl = 0x11, Shift = 0x10, Alt = 0x12, Win = 0x5B;
        private const string Minus = "−";

        public static readonly IReadOnlyList<HotkeyFunction> All = new List<HotkeyFunction>
        {
            // Split keys: one slot, two halves
            new("Split keys (two in one)", "Volume up / down", new[] { 0xAF }, "volume", Keys2: new[] { 0xAE }, TopLabel: "Vol +", BottomLabel: "Vol " + Minus),
            new("Split keys (two in one)", "Zoom out / in", new[] { Ctrl, 0xBD }, "zoom", Keys2: new[] { Ctrl, 0xBB }, TopLabel: Minus, BottomLabel: "+", SideBySide: true, Caption: "Zoom"),
            new("Split keys (two in one)", "Previous / next track", new[] { 0xB1 }, "next", Keys2: new[] { 0xB0 }, TopLabel: "Prev", BottomLabel: "Next", SideBySide: true),
            new("Split keys (two in one)", "Page up / down", new[] { 0x21 }, null, Keys2: new[] { 0x22 }, TopLabel: "Pg Up", BottomLabel: "Pg Dn"),

            new("Media", "Play or pause", new[] { 0xB3 }, "play"),
            new("Media", "Mute", new[] { 0xAD }, "mute"),
            new("Media", "Volume up", new[] { 0xAF }, "volume"),
            new("Media", "Volume down", new[] { 0xAE }, "volume"),
            new("Media", "Next track", new[] { 0xB0 }, "next"),
            new("Media", "Previous track", new[] { 0xB1 }),
            new("Media", "Stop", new[] { 0xB2 }),

            new("Windows", "App switcher (hold)", new[] { HotkeyDef.SwitchAppHold }, "switch", "Alt+Tab, held"),
            new("Windows", "Switch app", new[] { Alt, 0x09 }, "switch", "Alt+Tab"),
            new("Windows", "Show desktop", new[] { Win, 0x44 }, "desktop", "Win+D"),
            new("Windows", "Close window", new[] { Alt, 0x73 }, null, "Alt+F4"),
            new("Windows", "Full screen", new[] { 0x7A }, null, "F11"),
            new("Windows", "Screenshot", new[] { Shift, Win, 0x53 }, "screenshot", "Win+Shift+S"),
            new("Windows", "Voice typing", new[] { Win, 0x48 }, "mic", "Win+H"),
            new("Windows", "Task view", new[] { Win, 0x09 }, null, "Win+Tab"),
            new("Windows", "Clipboard history", new[] { Win, 0x56 }, "clipboard", "Win+V"),

            new("Browser and editing", "Back", new[] { 0xA6 }),
            new("Browser and editing", "Forward", new[] { 0xA7 }),
            new("Browser and editing", "Refresh", new[] { 0xA8 }, "refresh"),
            new("Browser and editing", "New tab", new[] { Ctrl, 0x54 }, null, "Ctrl+T"),
            new("Browser and editing", "Close tab", new[] { Ctrl, 0x57 }, null, "Ctrl+W"),
            new("Browser and editing", "Find", new[] { Ctrl, 0x46 }, "search", "Ctrl+F"),
            new("Browser and editing", "Copy", new[] { Ctrl, 0x43 }, "copy", "Ctrl+C"),
            new("Browser and editing", "Paste", new[] { Ctrl, 0x56 }, "paste", "Ctrl+V"),
            new("Browser and editing", "Undo", new[] { Ctrl, 0x5A }, "undo", "Ctrl+Z"),
            new("Browser and editing", "Redo", new[] { Ctrl, 0x59 }, "redo", "Ctrl+Y"),

            new("Keys", "Esc", new[] { 0x1B }),
            new("Keys", "Print Screen", new[] { 0x2C }, "screenshot"),
            new("Keys", "Home", new[] { 0x24 }),
            new("Keys", "End", new[] { 0x23 }),
            new("Keys", "Page Up", new[] { 0x21 }),
            new("Keys", "Page Down", new[] { 0x22 }),
            new("Keys", "F1", new[] { 0x70 }), new("Keys", "F2", new[] { 0x71 }), new("Keys", "F3", new[] { 0x72 }),
            new("Keys", "F4", new[] { 0x73 }), new("Keys", "F5", new[] { 0x74 }), new("Keys", "F6", new[] { 0x75 }),
            new("Keys", "F7", new[] { 0x76 }), new("Keys", "F8", new[] { 0x77 }), new("Keys", "F9", new[] { 0x78 }),
            new("Keys", "F10", new[] { 0x79 }), new("Keys", "F11", new[] { 0x7A }), new("Keys", "F12", new[] { 0x7B })
        };

        /// <summary>Sets a hotkey to a function: its keys, a matching name, and an icon if there is one.</summary>
        public static void Apply(HotkeyDef h, HotkeyFunction f)
        {
            h.Keys = f.Keys.ToList();
            h.Keys2 = f.Keys2?.ToList() ?? new List<int>();
            h.Name = f.Name.Length > 24 ? f.Name.Substring(0, 24) : f.Name;
            if (f.Icon != null) h.Icon = f.Icon;
        }

        /// <summary>The function a hotkey currently matches, if any.</summary>
        public static HotkeyFunction? Match(HotkeyDef h) =>
            All.FirstOrDefault(f => f.Keys.SequenceEqual(h.Keys) && (f.Keys2 ?? System.Array.Empty<int>()).SequenceEqual(h.Keys2));

        /// <summary>
        /// How a split key is drawn: labels for the first half (top or left) and second half (bottom or right),
        /// whether the halves sit side by side, and an optional small caption on the first half.
        /// </summary>
        public static (string First, string Second, bool SideBySide, string Caption) SplitLook(HotkeyDef h)
        {
            var f = Match(h);
            if (f?.TopLabel != null && f.BottomLabel != null) return (f.TopLabel, f.BottomLabel, f.SideBySide, f.Caption ?? "");
            return (Ui.VkNames.Combo(h.Keys), Ui.VkNames.Combo(h.Keys2), false, "");
        }
    }
}
