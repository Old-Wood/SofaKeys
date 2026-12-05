using System;
using SofaKeys.Native;

namespace SofaKeys.Services
{
    /// <summary>
    /// One out-of-context WinEvent hook. Callbacks arrive on the thread that created it (the UI thread),
    /// through its normal message loop: no polling and no timers. The delegate is kept in a field so the
    /// garbage collector can't free it while Windows still holds a pointer to it.
    /// </summary>
    internal sealed class WinEventHook : IDisposable
    {
        public delegate void Callback(uint eventType, IntPtr hwnd, int idObject, int idChild, uint threadId);

        private readonly NativeMethods.WinEventDelegate _proc;
        private IntPtr _handle;

        /// <param name="processId">0 for every process, or one process ID to listen to just that app.</param>
        public WinEventHook(uint eventMin, uint eventMax, Callback callback, uint processId = 0)
        {
            _proc = (_, ev, hwnd, obj, child, thread, _) =>
            {
                try { callback(ev, hwnd, obj, child, thread); }
                catch (Exception ex) { Log.Error("WinEvent callback", ex); }
            };
            _handle = NativeMethods.SetWinEventHook(eventMin, eventMax, IntPtr.Zero, _proc, processId, 0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
        }

        public void Dispose()
        {
            if (_handle == IntPtr.Zero) return;
            NativeMethods.UnhookWinEvent(_handle);
            _handle = IntPtr.Zero;
        }
    }
}
