using System;
using SofaKeys.Native;

namespace SofaKeys.Input
{
    /// <summary>
    /// Works out whether the window we're about to type into is running as administrator.
    /// Windows silently drops our keystrokes there (UIPI), so we tell the user instead of failing quietly.
    /// </summary>
    internal static class ElevationChecker
    {
        private static readonly Lazy<bool> SelfElevated = new Lazy<bool>(() => IsProcessElevated(NativeMethods.GetCurrentProcess(), ownsHandle: false) == true);

        private static IntPtr _lastHwnd = IntPtr.Zero;
        private static bool _lastResult;

        /// <summary>True if the foreground window belongs to an elevated process and we are not elevated.</summary>
        public static bool ForegroundIsBlocked(out IntPtr hwnd)
        {
            hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero || SelfElevated.Value) return false;
            if (hwnd == _lastHwnd) return _lastResult;

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            bool result = false;
            IntPtr process = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (process != IntPtr.Zero)
            {
                // If we can't read the token at all, it's almost always a higher-privilege process.
                result = IsProcessElevated(process, ownsHandle: true) ?? true;
            }

            _lastHwnd = hwnd;
            _lastResult = result;
            return result;
        }

        private static bool? IsProcessElevated(IntPtr process, bool ownsHandle)
        {
            try
            {
                if (!NativeMethods.OpenProcessToken(process, NativeMethods.TOKEN_QUERY, out IntPtr token)) return null;
                try
                {
                    if (!NativeMethods.GetTokenInformation(token, NativeMethods.TokenElevation, out int elevated, sizeof(int), out _)) return null;
                    return elevated != 0;
                }
                finally
                {
                    NativeMethods.CloseHandle(token);
                }
            }
            finally
            {
                if (ownsHandle) NativeMethods.CloseHandle(process);
            }
        }
    }
}
