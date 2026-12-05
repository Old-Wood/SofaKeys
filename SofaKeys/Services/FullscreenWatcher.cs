using System;
using SofaKeys.Native;

namespace SofaKeys.Services
{
    /// <summary>
    /// Tells the app when a fullscreen window (browser video, F11, a game, a media player) covers the bubble's monitor,
    /// so the bubble can get out of the way. Only runs while the bubble would be showing.
    /// Event-driven: listens for foreground changes everywhere, and for window moves in the foreground app only.
    /// </summary>
    internal sealed class FullscreenWatcher : IDisposable
    {
        private static readonly string[] ShellClasses = { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd" };

        private readonly Func<IntPtr> _bubbleHandle;
        private readonly uint _ownPid = (uint)Environment.ProcessId;
        private WinEventHook? _foregroundHook, _locationHook;
        private uint _locationPid;
        private bool _active;

        /// <summary>A fullscreen window currently covers the bubble's monitor.</summary>
        public bool IsFullscreen { get; private set; }
        public event Action? Changed;

        public FullscreenWatcher(Func<IntPtr> bubbleHandle)
        {
            _bubbleHandle = bubbleHandle;
        }

        /// <summary>Turn watching on while the bubble would be visible, off otherwise. Re-checks straight away.</summary>
        public void SetActive(bool on)
        {
            if (on && !_active)
            {
                _active = true;
                _foregroundHook = new WinEventHook(NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND, OnForeground);
                FollowForegroundApp();
            }
            else if (!on && _active)
            {
                _active = false;
                _foregroundHook?.Dispose(); _foregroundHook = null;
                _locationHook?.Dispose(); _locationHook = null;
                _locationPid = 0;
            }
            IsFullscreen = on && Compute(); // no Changed event here: the caller is about to act on it anyway
        }

        private void OnForeground(uint ev, IntPtr hwnd, int obj, int child, uint thread)
        {
            FollowForegroundApp();
            Check();
        }

        private void OnLocation(uint ev, IntPtr hwnd, int obj, int child, uint thread)
        {
            if (obj != NativeMethods.OBJID_WINDOW || child != 0) return;
            if (hwnd != NativeMethods.GetForegroundWindow()) return;
            Check();
        }

        /// <summary>Listen for window moves and resizes in the foreground app only (keeps the event count tiny).</summary>
        private void FollowForegroundApp()
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            NativeMethods.GetWindowThreadProcessId(fg, out uint pid);
            if (pid == _locationPid && _locationHook != null) return;
            _locationHook?.Dispose(); _locationHook = null;
            _locationPid = pid;
            if (pid != 0 && pid != _ownPid)
                _locationHook = new WinEventHook(NativeMethods.EVENT_OBJECT_LOCATIONCHANGE, NativeMethods.EVENT_OBJECT_LOCATIONCHANGE, OnLocation, pid);
        }

        private void Check()
        {
            if (!_active) return;
            bool now = Compute();
            if (now == IsFullscreen) return;
            IsFullscreen = now;
            Changed?.Invoke();
        }

        private bool Compute()
        {
            try
            {
                IntPtr fg = NativeMethods.GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                NativeMethods.GetWindowThreadProcessId(fg, out uint pid);
                if (pid == _ownPid) return false;
                if (Array.IndexOf(ShellClasses, NativeMethods.ClassNameOf(fg)) >= 0) return false;
                if (!NativeMethods.GetWindowRect(fg, out var r)) return false;

                IntPtr monitor = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
                var mi = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
                if (!NativeMethods.GetMonitorInfo(monitor, ref mi)) return false;
                var m = mi.rcMonitor;
                bool covers = r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
                if (!covers) return false;

                IntPtr bubble = _bubbleHandle();
                return bubble == IntPtr.Zero || NativeMethods.MonitorFromWindow(bubble, NativeMethods.MONITOR_DEFAULTTONEAREST) == monitor;
            }
            catch
            {
                return false;
            }
        }

        public void Dispose() => SetActive(false);
    }
}
