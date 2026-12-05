using System.Collections.Generic;
using SofaKeys.Input;
using SofaKeys.Settings;

namespace SofaKeys.Layouts
{
    internal sealed class KeyboardRows
    {
        /// <summary>Number row, top letter row, home row: full width.</summary>
        public List<List<KeyDef>> Top { get; } = new();
        /// <summary>Bottom letter row and space row: share width with the arrow cluster.</summary>
        public List<List<KeyDef>> Bottom { get; } = new();
    }

    internal sealed class PadKey
    {
        public KeyDef Key { get; init; } = new();
        public int Row { get; init; }
        public int Col { get; init; }
        public int RowSpan { get; init; } = 1;
        public int ColSpan { get; init; } = 1;
    }

    internal static class LayoutBuilder
    {
        private static KeyDef C(char c, char shift) => new KeyDef
        {
            Label = char.IsLetter(c) ? char.ToUpperInvariant(c).ToString() : c.ToString(),
            Sub = char.IsLetter(c) ? "" : shift.ToString(),
            Char = c,
            ShiftChar = shift,
            Role = KeyRole.Char
        };

        private static KeyDef F(string label, ushort vk, double width, string? name = null, bool repeats = true) => new KeyDef
        {
            Label = label, Vk = vk, Width = width, Role = KeyRole.Function, Repeats = repeats, AccessibleName = name ?? ""
        };

        private static KeyDef M(string label, ushort vk, double width, string? name = null) => new KeyDef
        {
            Label = label, Vk = vk, Width = width, Role = KeyRole.Modifier, Repeats = false, AccessibleName = name ?? ""
        };

        private static IEnumerable<KeyDef> Letters(string s)
        {
            foreach (char c in s) yield return C(c, char.ToUpperInvariant(c));
        }

        public static KeyboardRows Build(AppSettings s)
        {
            bool uk = s.Layout == KeyboardLayoutKind.UK;
            var rows = new KeyboardRows();

            // Row 1: numbers
            var r1 = new List<KeyDef>();
            if (s.ShowBacktick) r1.Add(uk ? C('`', '¬') : C('`', '~'));
            string shifted = uk ? "!\"£$%^&*()" : "!@#$%^&*()";
            string digits = "1234567890";
            for (int i = 0; i < 10; i++) r1.Add(C(digits[i], shifted[i]));
            r1.Add(C('-', '_'));
            r1.Add(C('=', '+'));
            r1.Add(F("Back", KeySender.VK_BACK, 2.5, "Backspace"));
            rows.Top.Add(r1);

            // Row 2: QWERTY
            var r2 = new List<KeyDef> { F("Tab", KeySender.VK_TAB, 1.5) };
            r2.AddRange(Letters("qwertyuiop"));
            r2.Add(C('[', '{'));
            r2.Add(C(']', '}'));
            if (uk) r2.Add(C('#', '~'));
            else if (s.ShowBackslash) r2.Add(C('\\', '|'));
            if (s.ShowDelete) r2.Add(F("Del", KeySender.VK_DELETE, 1.25, "Delete"));
            rows.Top.Add(r2);

            // Row 3: home row
            var r3 = new List<KeyDef> { new KeyDef { Label = "Caps", Role = KeyRole.Caps, Vk = KeySender.VK_CAPITAL, Width = 1.75, Repeats = false, AccessibleName = "Caps Lock" } };
            r3.AddRange(Letters("asdfghjkl"));
            r3.Add(C(';', ':'));
            r3.Add(uk ? C('\'', '@') : C('\'', '"'));
            r3.Add(F("Enter", KeySender.VK_RETURN, 1.75));
            rows.Top.Add(r3);

            // Row 4: bottom letters
            var r4 = new List<KeyDef> { M("Shift", KeySender.VK_SHIFT, 1.5) };
            if (uk && s.ShowBackslash) r4.Add(C('\\', '|'));
            r4.AddRange(Letters("zxcvbnm"));
            r4.Add(C(',', '<'));
            r4.Add(C('.', '>'));
            r4.Add(C('/', '?'));
            r4.Add(M("Shift", KeySender.VK_SHIFT, 1.5));
            rows.Bottom.Add(r4);

            // Row 5: space row
            var r5 = new List<KeyDef>();
            if (s.ShowCtrl) r5.Add(M("Ctrl", KeySender.VK_CONTROL, 1.25));
            if (s.ShowWin) r5.Add(M("Win", KeySender.VK_LWIN, 1.25, "Windows key"));
            if (s.ShowAlt) r5.Add(M("Alt", KeySender.VK_MENU, 1.25));
            if (s.ShowAccentKey) r5.Add(new KeyDef { Label = "àé", Role = KeyRole.Accent, Width = 1.25, Repeats = false, AccessibleName = "Accent" });
            r5.Add(new KeyDef { Label = "@", Role = KeyRole.Snippet, Snippet = "@", Width = 1 });
            r5.Add(F("", KeySender.VK_SPACE, 9.5, "Space"));
            r5.Add(new KeyDef { Label = ".com", Role = KeyRole.Snippet, Snippet = ".com", Width = 1.5, Repeats = false });
            rows.Bottom.Add(r5);

            return rows;
        }

        public static KeyDef Arrow(string label, ushort vk, string name) => F(label, vk, 1, name);

        public static List<PadKey> Numpad()
        {
            KeyDef T(string ch, string? name = null) => new KeyDef { Label = ch, Role = KeyRole.Snippet, Snippet = ch, AccessibleName = name ?? "" };
            return new List<PadKey>
            {
                new PadKey { Key = T("/", "Divide"), Row = 0, Col = 0 },
                new PadKey { Key = T("*", "Multiply"), Row = 0, Col = 1 },
                new PadKey { Key = T("-", "Minus"), Row = 0, Col = 2 },
                new PadKey { Key = F("Back", KeySender.VK_BACK, 1, "Backspace"), Row = 0, Col = 3 },
                new PadKey { Key = T("7"), Row = 1, Col = 0 },
                new PadKey { Key = T("8"), Row = 1, Col = 1 },
                new PadKey { Key = T("9"), Row = 1, Col = 2 },
                new PadKey { Key = T("+", "Plus"), Row = 1, Col = 3, RowSpan = 2 },
                new PadKey { Key = T("4"), Row = 2, Col = 0 },
                new PadKey { Key = T("5"), Row = 2, Col = 1 },
                new PadKey { Key = T("6"), Row = 2, Col = 2 },
                new PadKey { Key = T("1"), Row = 3, Col = 0 },
                new PadKey { Key = T("2"), Row = 3, Col = 1 },
                new PadKey { Key = T("3"), Row = 3, Col = 2 },
                new PadKey { Key = F("Enter", KeySender.VK_RETURN, 1), Row = 3, Col = 3, RowSpan = 2 },
                new PadKey { Key = T("0"), Row = 4, Col = 0, ColSpan = 2 },
                new PadKey { Key = T(".", "Decimal point"), Row = 4, Col = 2 }
            };
        }
    }
}
