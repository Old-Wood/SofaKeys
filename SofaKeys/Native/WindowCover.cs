using System;
using System.Runtime.InteropServices;

namespace SofaKeys.Native
{
    /// <summary>Tells whether another app's window is sitting over one of ours.</summary>
    internal static class WindowCover
    {
        private const uint GW_HWNDPREV = 3;
        private const int DWMWA_CLOAKED = 14;
        private const long WS_EX_TRANSPARENT = 0x00000020, WS_EX_NOACTIVATE = 0x08000000;
        private const int MinOverlap = 40; // pixels each way; a sliver of overlap doesn't count

        /// <summary>
        /// True if a normal app window above this one in the stacking order overlaps it.
        /// Always-on-top, tool, click-through and hidden (cloaked) windows are ignored, so overlays never count.
        /// </summary>
        public static bool IsCovered(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out var me)) return false;
            uint ownPid = (uint)Environment.ProcessId;
            int guard = 0;
            for (IntPtr h = GetWindow(hwnd, GW_HWNDPREV); h != IntPtr.Zero && guard++ < 1000; h = GetWindow(h, GW_HWNDPREV))
            {
                if (!IsWindowVisible(h) || IsIconic(h)) continue;
                NativeMethods.GetWindowThreadProcessId(h, out uint pid);
                if (pid == ownPid) continue;
                long ex = NativeMethods.GetWindowLongPtr(h, NativeMethods.GWL_EXSTYLE).ToInt64();
                if ((ex & (NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE)) != 0) continue;
                if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
                if (!NativeMethods.GetWindowRect(h, out var r)) continue;
                int w = Math.Min(me.Right, r.Right) - Math.Max(me.Left, r.Left);
                int ht = Math.Min(me.Bottom, r.Bottom) - Math.Max(me.Top, r.Top);
                if (w >= MinOverlap && ht >= MinOverlap) return true;
            }
            return false;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    }
}
