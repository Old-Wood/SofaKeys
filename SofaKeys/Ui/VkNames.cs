using System.Collections.Generic;
using System.Linq;

namespace SofaKeys.Ui
{
    /// <summary>Friendly names for virtual key codes, used on hotkeys and in hotkey setup.</summary>
    internal static class VkNames
    {
        private static readonly Dictionary<int, string> Names = new()
        {
            [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [0x10] = "Shift", [0x11] = "Ctrl", [0x12] = "Alt",
            [0x13] = "Pause", [0x14] = "Caps", [0x1B] = "Esc", [0x20] = "Space", [0x21] = "Page Up", [0x22] = "Page Down",
            [0x23] = "End", [0x24] = "Home", [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down",
            [0x2C] = "Print Screen", [0x2D] = "Insert", [0x2E] = "Delete", [0x5B] = "Win", [0x5C] = "Win", [0x5D] = "Menu",
            [0x6A] = "Num *", [0x6B] = "Num +", [0x6D] = "Num -", [0x6E] = "Num .", [0x6F] = "Num /",
            [0xA6] = "Browser Back", [0xA7] = "Browser Forward", [0xA8] = "Refresh", [0xAC] = "Browser Home",
            [0xAD] = "Mute", [0xAE] = "Volume Down", [0xAF] = "Volume Up", [0xB0] = "Next Track", [0xB1] = "Previous Track",
            [0xB2] = "Stop", [0xB3] = "Play or pause",
            [0xBA] = ";", [0xBB] = "=", [0xBC] = ",", [0xBD] = "-", [0xBE] = ".", [0xBF] = "/", [0xC0] = "`",
            [0xDB] = "[", [0xDC] = "\\", [0xDD] = "]", [0xDE] = "'", [0xDF] = "`"
        };

        /// <summary>Extra keys offered in hotkey setup for people without a physical keyboard.</summary>
        public static readonly IReadOnlyList<(int Vk, string Name)> Special = new List<(int, string)>
        {
            (Settings.HotkeyDef.SwitchAppHold, "App switcher (hold)"),
            (0xB3, "Play or pause"), (0xB0, "Next Track"), (0xB1, "Previous Track"), (0xB2, "Stop"),
            (0xAF, "Volume Up"), (0xAE, "Volume Down"), (0xAD, "Mute"),
            (0xA6, "Browser Back"), (0xA7, "Browser Forward"), (0xA8, "Refresh"),
            (0x1B, "Esc"), (0x2C, "Print Screen"), (0x24, "Home"), (0x23, "End"), (0x21, "Page Up"), (0x22, "Page Down"),
            (0x70, "F1"), (0x71, "F2"), (0x72, "F3"), (0x73, "F4"), (0x74, "F5"), (0x75, "F6"),
            (0x76, "F7"), (0x77, "F8"), (0x78, "F9"), (0x79, "F10"), (0x7A, "F11"), (0x7B, "F12"),
            (0x11, "Ctrl"), (0x12, "Alt"), (0x10, "Shift"), (0x5B, "Win")
        };

        public static string Name(int vk)
        {
            if (vk == Settings.HotkeyDef.SwitchAppHold) return "App switcher (hold)";
            if (Names.TryGetValue(vk, out var n)) return n;
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
            if (vk >= 0x60 && vk <= 0x69) return "Num " + (vk - 0x60);
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
            return "Key " + vk;
        }

        public static string Combo(IEnumerable<int> keys)
        {
            var list = keys.ToList();
            return list.Count == 0 ? "Not set" : string.Join("+", list.Select(Name));
        }

        public static bool IsModifier(int vk) => vk == 0x10 || vk == 0x11 || vk == 0x12 || vk == 0x5B || vk == 0x5C;

        /// <summary>Folds left/right variants into one code so Ctrl is always Ctrl.</summary>
        public static int Normalise(int vk) => vk switch
        {
            0xA0 or 0xA1 => 0x10,
            0xA2 or 0xA3 => 0x11,
            0xA4 or 0xA5 => 0x12,
            0x5C => 0x5B,
            _ => vk
        };
    }
}
