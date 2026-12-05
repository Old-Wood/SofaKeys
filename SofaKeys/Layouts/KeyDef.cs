namespace SofaKeys.Layouts
{
    internal enum KeyRole
    {
        /// <summary>Types a character (letters, numbers, symbols).</summary>
        Char,
        /// <summary>Sends a virtual key (Backspace, Enter, Tab, Delete, arrows, Space).</summary>
        Function,
        /// <summary>Sticky modifier: Shift, Ctrl, Alt, Windows.</summary>
        Modifier,
        /// <summary>Toggles Caps Lock.</summary>
        Caps,
        /// <summary>Types a fixed snippet, ignoring Shift (@, .com).</summary>
        Snippet,
        /// <summary>Optional Accent key: the next key clicked opens its accents pop-up.</summary>
        Accent
    }

    internal sealed class KeyDef
    {
        public string Label { get; init; } = "";
        /// <summary>Small label in the corner: the character Shift gives.</summary>
        public string Sub { get; init; } = "";
        public char Char { get; init; }
        public char ShiftChar { get; init; }
        public ushort Vk { get; init; }
        public KeyRole Role { get; init; }
        public string Snippet { get; init; } = "";
        /// <summary>Relative width (1 = a letter key).</summary>
        public double Width { get; init; } = 1;
        /// <summary>Holds to repeat when "Repeat keys when held" is on.</summary>
        public bool Repeats { get; init; } = true;
        public string AccessibleName { get; init; } = "";

        public string Name => string.IsNullOrEmpty(AccessibleName) ? Label : AccessibleName;
        public bool IsLetter => Role == KeyRole.Char && char.IsLetter(Char);
    }
}
