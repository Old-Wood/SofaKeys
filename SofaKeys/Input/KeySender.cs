using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SofaKeys.Native;

namespace SofaKeys.Input
{
    /// <summary>
    /// Sends keystrokes to whichever window has keyboard focus, using SendInput.
    /// Text goes as Unicode packets (works whatever layout Windows is set to).
    /// Shortcuts, arrows and editing keys go as virtual keys so apps treat them like a real keyboard.
    /// </summary>
    internal static class KeySender
    {
        public const ushort VK_BACK = 0x08, VK_TAB = 0x09, VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11,
            VK_MENU = 0x12, VK_CAPITAL = 0x14, VK_ESCAPE = 0x1B, VK_SPACE = 0x20, VK_PRIOR = 0x21, VK_NEXT = 0x22,
            VK_END = 0x23, VK_HOME = 0x24, VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28,
            VK_INSERT = 0x2D, VK_DELETE = 0x2E, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_APPS = 0x5D, VK_DIVIDE = 0x6F,
            VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1, VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3, VK_LMENU = 0xA4, VK_RMENU = 0xA5,
            VK_VOLUME_MUTE = 0xAD, VK_VOLUME_DOWN = 0xAE, VK_VOLUME_UP = 0xAF, VK_MEDIA_NEXT_TRACK = 0xB0,
            VK_MEDIA_PREV_TRACK = 0xB1, VK_MEDIA_STOP = 0xB2, VK_MEDIA_PLAY_PAUSE = 0xB3, VK_OEM_PERIOD = 0xBE,
            VK_SNAPSHOT = 0x2C, VK_NUMLOCK = 0x90;

        private static readonly HashSet<ushort> Extended = new HashSet<ushort>
        {
            VK_PRIOR, VK_NEXT, VK_END, VK_HOME, VK_LEFT, VK_UP, VK_RIGHT, VK_DOWN, VK_INSERT, VK_DELETE,
            VK_LWIN, VK_RWIN, VK_APPS, VK_DIVIDE, VK_RCONTROL, VK_RMENU, VK_SNAPSHOT, VK_NUMLOCK,
            VK_VOLUME_MUTE, VK_VOLUME_DOWN, VK_VOLUME_UP, VK_MEDIA_NEXT_TRACK, VK_MEDIA_PREV_TRACK,
            VK_MEDIA_STOP, VK_MEDIA_PLAY_PAUSE
        };

        public static bool IsModifier(ushort vk) =>
            vk == VK_SHIFT || vk == VK_CONTROL || vk == VK_MENU || vk == VK_LWIN || vk == VK_RWIN ||
            vk == VK_LSHIFT || vk == VK_RSHIFT || vk == VK_LCONTROL || vk == VK_RCONTROL || vk == VK_LMENU || vk == VK_RMENU;

        private static NativeMethods.INPUT Key(ushort vk, bool up)
        {
            uint flags = up ? NativeMethods.KEYEVENTF_KEYUP : 0;
            if (Extended.Contains(vk)) flags |= NativeMethods.KEYEVENTF_EXTENDEDKEY;
            return new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_KEYBOARD,
                U = new NativeMethods.InputUnion
                {
                    ki = new NativeMethods.KEYBDINPUT
                    {
                        wVk = vk,
                        wScan = (ushort)NativeMethods.MapVirtualKey(vk, 0),
                        dwFlags = flags
                    }
                }
            };
        }

        private static NativeMethods.INPUT Unicode(char c, bool up) => new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            U = new NativeMethods.InputUnion
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = 0,
                    wScan = c,
                    dwFlags = NativeMethods.KEYEVENTF_UNICODE | (up ? NativeMethods.KEYEVENTF_KEYUP : 0)
                }
            }
        };

        private static void Send(List<NativeMethods.INPUT> inputs)
        {
            if (inputs.Count == 0) return;
            NativeMethods.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<NativeMethods.INPUT>());
        }

        /// <summary>Press and release a key while holding the given modifiers.</summary>
        public static void Press(ushort vk, IReadOnlyList<ushort>? modifiers = null)
        {
            var list = new List<NativeMethods.INPUT>();
            if (modifiers != null) foreach (var m in modifiers) list.Add(Key(m, false));
            list.Add(Key(vk, false));
            list.Add(Key(vk, true));
            if (modifiers != null) for (int i = modifiers.Count - 1; i >= 0; i--) list.Add(Key(modifiers[i], true));
            Send(list);
        }

        /// <summary>Hold a key down (pair with <see cref="Up"/>).</summary>
        public static void Down(ushort vk) => Send(new List<NativeMethods.INPUT> { Key(vk, false) });

        /// <summary>Let go of a key held with <see cref="Down"/>.</summary>
        public static void Up(ushort vk) => Send(new List<NativeMethods.INPUT> { Key(vk, true) });

        /// <summary>Press several keys together (in order) then release them in reverse. Used by hotkeys.</summary>
        public static void Chord(IReadOnlyList<ushort> keys)
        {
            if (keys.Count == 0) return;
            var list = new List<NativeMethods.INPUT>();
            foreach (var k in keys) list.Add(Key(k, false));
            for (int i = keys.Count - 1; i >= 0; i--) list.Add(Key(keys[i], true));
            Send(list);
        }

        /// <summary>Type text as Unicode characters.</summary>
        public static void Text(string text)
        {
            var list = new List<NativeMethods.INPUT>();
            foreach (char c in text)
            {
                list.Add(Unicode(c, false));
                list.Add(Unicode(c, true));
            }
            Send(list);
        }

        /// <summary>
        /// Types a short snippet (".com", "@") as real key presses on the focused app's layout, in one SendInput call.
        /// Some apps drop or repeat characters when several Unicode packets arrive back to back, so real keys are safer.
        /// Falls back to Unicode for any character the layout can't type with plain keys (or only with AltGr).
        /// </summary>
        public static void Snippet(string text) => Retype(0, text);

        /// <summary>
        /// Backspace a number of characters, then type text, all in one SendInput call so nothing can land in between.
        /// Text goes as real key presses on the focused app's layout (Unicode only for characters it can't type).
        /// Used for suggestions, spelling fixes and Undo: Notepad drops Unicode characters that arrive straight after Backspaces.
        /// </summary>
        public static void Retype(int backspaces, string text)
        {
            var list = new List<NativeMethods.INPUT>();
            for (int i = 0; i < backspaces; i++)
            {
                list.Add(Key(VK_BACK, false));
                list.Add(Key(VK_BACK, true));
            }
            AddTyped(list, text);
            Send(list);
        }

        private static void AddTyped(List<NativeMethods.INPUT> list, string text)
        {
            IntPtr hwnd = NativeMethods.GetForegroundWindow();
            uint thread = NativeMethods.GetWindowThreadProcessId(hwnd, out _);
            IntPtr hkl = NativeMethods.GetKeyboardLayout(thread);
            bool caps = CapsLockOn;

            foreach (char c in text)
            {
                short scan = NativeMethods.VkKeyScanEx(c, hkl);
                int shiftState = scan == -1 ? -1 : (scan >> 8) & 0xFF;
                if (scan == -1 || (shiftState & ~0x01) != 0)
                {
                    // Not a plain or Shift key on this layout: type it as Unicode instead.
                    list.Add(Unicode(c, false));
                    list.Add(Unicode(c, true));
                    continue;
                }
                ushort vk = (ushort)(scan & 0xFF);
                bool shift = (shiftState & 0x01) != 0;
                if (caps && char.IsLetter(c)) shift = !shift; // Caps Lock would flip the case otherwise
                if (shift) list.Add(Key(VK_SHIFT, false));
                list.Add(Key(vk, false));
                list.Add(Key(vk, true));
                if (shift) list.Add(Key(VK_SHIFT, true));
            }
        }

        /// <summary>
        /// Type a character while modifiers such as Ctrl are held (e.g. Ctrl+C).
        /// Maps the character to a virtual key on the focused app's layout; falls back to Unicode.
        /// </summary>
        public static void CharWithModifiers(char c, IReadOnlyList<ushort> modifiers)
        {
            IntPtr hwnd = NativeMethods.GetForegroundWindow();
            uint thread = NativeMethods.GetWindowThreadProcessId(hwnd, out _);
            IntPtr hkl = NativeMethods.GetKeyboardLayout(thread);
            short scan = NativeMethods.VkKeyScanEx(char.ToLowerInvariant(c), hkl);
            if (scan == -1)
            {
                Text(c.ToString());
                return;
            }
            Press((ushort)(scan & 0xFF), modifiers);
        }

        public static bool CapsLockOn => (NativeMethods.GetKeyState(VK_CAPITAL) & 1) != 0;
    }
}
