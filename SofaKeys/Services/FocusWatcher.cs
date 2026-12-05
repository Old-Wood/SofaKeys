using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Threading;
using SofaKeys.Input;
using SofaKeys.Native;

namespace SofaKeys.Services
{
    /// <summary>
    /// Watches keyboard focus across Windows to open the keyboard on text fields.
    /// Main signal: UI Automation, which says what KIND of control got focus (a text box or not).
    /// Fallback: the Windows text caret, for apps whose controls UI Automation can't describe (Explorer, rekordbox and similar).
    /// It never reads the contents of anything, only the control type and whether a caret exists.
    /// </summary>
    internal sealed class FocusWatcher : IDisposable
    {
        private enum Verdict { Pending, Text, NotText, Unknown }

        private const int ConfirmDelayMs = 150;
        private const int DebounceMs = 250;

        private readonly Dispatcher _dispatcher;
        private readonly int _ownPid = Environment.ProcessId;
        private readonly AutomationFocusChangedEventHandler _handler;
        private readonly AutomationEventHandler _selectionHandler;
        private readonly object _uiaLock = new();
        private readonly object _fieldLock = new();
        private bool _wantRunning;      // what the app asked for (UI thread writes, worker reads under lock)
        private bool _uiaRegistered;    // what UI Automation actually has (worker only, under lock)
        private AutomationElement? _watchedField; // text field we listen to for clicks (UIA worker thread)

        // Re-open after a manual hide: clicking back into the same field doesn't change focus, so watch for a click in it.
        private volatile bool _rearmed;
        private DateTime _lastRaised = DateTime.MinValue;

        // Current focus, as UI Automation sees it
        private int _focusSerial;                       // bumps on every focus change
        private volatile Verdict _verdict = Verdict.Pending;
        private bool _raisedForFocus;                   // UI thread only: opened once for this focus already

        // Caret fallback hooks (UI thread)
        private WinEventHook? _showHook, _focusHook, _foregroundHook, _caretMoveHook;
        private uint _caretMovePid;

        /// <summary>A text input got focus in another app.</summary>
        public event Action? TextFieldFocused;
        /// <summary>Focus moved somewhere (anything). Used to forget the current word.</summary>
        public event Action? FocusMoved;

        public FocusWatcher(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher;
            _handler = OnFocusChanged;
            _selectionHandler = OnSelectionChanged;
        }

        /// <summary>
        /// Registers or removes the UI Automation handler on a worker thread. UI Automation can take seconds
        /// (or hang) when another app is slow to answer; doing it on the UI thread froze Settings and Windows
        /// drew a "not responding" ghost window over it.
        /// </summary>
        private void SyncUiaAsync() => Task.Run(() =>
        {
            lock (_uiaLock)
            {
                try
                {
                    if (_wantRunning && !_uiaRegistered)
                    {
                        Automation.AddAutomationFocusChangedEventHandler(_handler);
                        _uiaRegistered = true;
                    }
                    else if (!_wantRunning && _uiaRegistered)
                    {
                        Automation.RemoveAutomationFocusChangedEventHandler(_handler);
                        _uiaRegistered = false;
                        lock (_fieldLock) WatchField(null);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("FocusWatcher UI Automation", ex);
                }
            }
        });

        /// <summary>Call on the UI thread.</summary>
        public void Start()
        {
            if (_wantRunning) return;
            _wantRunning = true;
            SyncUiaAsync();

            // Caret fallback: caret shown or focus moved (any app), caret moved (foreground app only).
            _showHook = new WinEventHook(NativeMethods.EVENT_OBJECT_SHOW, NativeMethods.EVENT_OBJECT_SHOW, OnObjectEvent);
            _focusHook = new WinEventHook(NativeMethods.EVENT_OBJECT_FOCUS, NativeMethods.EVENT_OBJECT_FOCUS, OnObjectEvent);
            _foregroundHook = new WinEventHook(NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND, (_, _, _, _, _) => FollowForegroundApp());
            FollowForegroundApp();
        }

        /// <summary>Call on the UI thread.</summary>
        public void Stop()
        {
            if (!_wantRunning) return;
            _wantRunning = false;
            _rearmed = false;
            SyncUiaAsync();
            _showHook?.Dispose(); _showHook = null;
            _focusHook?.Dispose(); _focusHook = null;
            _foregroundHook?.Dispose(); _foregroundHook = null;
            _caretMoveHook?.Dispose(); _caretMoveHook = null;
            _caretMovePid = 0;
        }

        // ============================================================ UI Automation (main signal)

        private void OnFocusChanged(object sender, AutomationFocusChangedEventArgs e)
        {
            // Runs on a UI Automation worker thread.
            int serial = Interlocked.Increment(ref _focusSerial);
            Verdict verdict;
            int[]? runtimeId = null;
            try
            {
                if (sender is not AutomationElement el) return;
                var cur = el.Current;
                if (cur.ProcessId == _ownPid) return;
                verdict = Classify(el, cur);
                runtimeId = el.GetRuntimeId();
#if DEBUG
                // Control type, class and framework only. Never values or text.
                Debug.WriteLine($"[Focus] {cur.ControlType.ProgrammaticName} class='{cur.ClassName}' framework='{cur.FrameworkId}' -> {verdict}");
#endif
            }
            catch
            {
                verdict = Verdict.Unknown; // element vanished or refused: let the caret decide
            }
            _verdict = verdict;
            _rearmed = false;
            var watch = verdict == Verdict.Text ? sender as AutomationElement : null;
            _ = Task.Run(() =>
            {
                lock (_fieldLock)
                {
                    if (serial != Volatile.Read(ref _focusSerial)) return; // focus already moved on
                    WatchField(watch);
                }
            });

            _dispatcher.InvokeAsync(() =>
            {
                if (serial != Volatile.Read(ref _focusSerial)) return;
                _raisedForFocus = false;
                FocusMoved?.Invoke();
                if (verdict == Verdict.Unknown) TryCaretFallback(); // the caret may already be showing
            });

            if (verdict != Verdict.Text) return;

            // Debounce: only open if focus is still on the same control a moment later
            // (skips fields that grab focus for an instant while a page loads or a menu closes).
            _ = Task.Run(async () =>
            {
                await Task.Delay(ConfirmDelayMs).ConfigureAwait(false);
                if (serial != Volatile.Read(ref _focusSerial)) return;
                bool same = false;
                try
                {
                    var now = AutomationElement.FocusedElement;
                    same = runtimeId != null && now != null && Automation.Compare(runtimeId, now.GetRuntimeId());
                }
                catch { }
                if (same) _ = _dispatcher.InvokeAsync(() => Raise(serial));
            });
        }

        private static Verdict Classify(AutomationElement el, AutomationElement.AutomationElementInformation cur)
        {
            var type = cur.ControlType;

            // Containers and owner-drawn controls UI Automation can't describe: the caret decides.
            if (type == ControlType.Pane || type == ControlType.Custom || type == ControlType.Window || type == ControlType.Group)
                return Verdict.Unknown;

            if (!cur.IsEnabled || !cur.IsKeyboardFocusable) return Verdict.NotText;

            if (type == ControlType.Edit)
                return IsReadOnly(el, defaultReadOnly: false) ? Verdict.NotText : Verdict.Text;

            if (type == ControlType.Document)
                return IsReadOnly(el, defaultReadOnly: true) ? Verdict.NotText : Verdict.Text;

            // A drop-down only counts if you can type in it (a search box with suggestions), not a plain website <select>.
            if (type == ControlType.ComboBox)
                return IsTypableComboBox(el) ? Verdict.Text : Verdict.NotText;

            return Verdict.NotText; // Button, List, ListItem, MenuItem, Tree, TabItem, CheckBox and so on
        }

        private static bool IsTypableComboBox(AutomationElement el)
        {
            try
            {
                if (el.TryGetCurrentPattern(TextPattern.Pattern, out _)) return true;
                var edit = el.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
                return edit != null && !IsReadOnly(edit, defaultReadOnly: false);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Uses the Value pattern's read-only flag where the control offers it.
        /// Web pages report as Documents without an editable Value, so they don't pop the keyboard.
        /// </summary>
        private static bool IsReadOnly(AutomationElement el, bool defaultReadOnly)
        {
            try
            {
                if (el.TryGetCurrentPattern(ValuePattern.Pattern, out object p) && p is ValuePattern vp)
                    return vp.Current.IsReadOnly;
            }
            catch { }
            return defaultReadOnly;
        }

        // ============================================================ Caret fallback

        private void OnObjectEvent(uint ev, IntPtr hwnd, int obj, int child, uint thread)
        {
            // Focus moved inside an app (a caret may already be there), or a caret was just shown.
            if (ev == NativeMethods.EVENT_OBJECT_FOCUS || (ev == NativeMethods.EVENT_OBJECT_SHOW && obj == NativeMethods.OBJID_CARET))
                TryCaretFallback();
        }

        private void OnCaretMove(uint ev, IntPtr hwnd, int obj, int child, uint thread)
        {
            if (obj != NativeMethods.OBJID_CARET) return;
            if (_rearmed && _verdict == Verdict.Text && LeftButtonDown()) ReopenAfterHide();
            else TryCaretFallback();
        }

        // ============================================================ Re-open after a manual hide

        /// <summary>
        /// The keyboard was hidden by hand. If the user then clicks back into the same text field
        /// (focus doesn't move, so there's no focus event), open it again. Only on a mouse click,
        /// never while typing on a real keyboard.
        /// </summary>
        public void Rearm()
        {
            if (!_wantRunning || _verdict != Verdict.Text) return;
            _rearmed = true;
        }

        private static bool LeftButtonDown() => (GetAsyncKeyState(0x01) & 0x8000) != 0;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        /// <summary>Thread pool, under _fieldLock. Listens for caret or selection changes in the focused text field only.</summary>
        private void WatchField(AutomationElement? field)
        {
            if (_watchedField != null)
            {
                try { Automation.RemoveAutomationEventHandler(TextPattern.TextSelectionChangedEvent, _watchedField, _selectionHandler); } catch { }
                _watchedField = null;
            }
            if (field == null || !_wantRunning) return;
            try
            {
                Automation.AddAutomationEventHandler(TextPattern.TextSelectionChangedEvent, field, TreeScope.Element, _selectionHandler);
                _watchedField = field;
            }
            catch
            {
                // Field doesn't support it; the caret hook still covers classic apps.
            }
        }

        private void OnSelectionChanged(object sender, AutomationEventArgs e)
        {
            if (!_rearmed || !LeftButtonDown()) return;
            _dispatcher.InvokeAsync(ReopenAfterHide);
        }

        private void ReopenAfterHide()
        {
            if (!_rearmed) return;
            _rearmed = false;
            _raisedForFocus = false;
            _lastRaised = DateTime.MinValue;
            Raise(Volatile.Read(ref _focusSerial));
        }

        /// <summary>Caret-move events are only taken from the foreground app, so mouse movement elsewhere costs nothing.</summary>
        private void FollowForegroundApp()
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            NativeMethods.GetWindowThreadProcessId(fg, out uint pid);
            if (pid == _caretMovePid && _caretMoveHook != null) return;
            _caretMoveHook?.Dispose(); _caretMoveHook = null;
            _caretMovePid = pid;
            if (pid != 0 && pid != (uint)_ownPid)
                _caretMoveHook = new WinEventHook(NativeMethods.EVENT_OBJECT_LOCATIONCHANGE, NativeMethods.EVENT_OBJECT_LOCATIONCHANGE, OnCaretMove, pid);
        }

        /// <summary>
        /// Opens the keyboard when another app shows a text caret, but ONLY if UI Automation couldn't tell what the focused control is.
        /// Never when it clearly said "not text". Only checks that a caret exists; never reads anything.
        /// </summary>
        private void TryCaretFallback()
        {
            if (!_wantRunning || _raisedForFocus || _verdict != Verdict.Unknown) return;

            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg == IntPtr.Zero) return;
            uint thread = NativeMethods.GetWindowThreadProcessId(fg, out uint pid);
            if (pid == (uint)_ownPid) return;

            var info = new NativeMethods.GUITHREADINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.GUITHREADINFO>() };
            if (!NativeMethods.GetGUIThreadInfo(thread, ref info) || info.hwndCaret == IntPtr.Zero) return;
            if (ElevationChecker.ForegroundIsBlocked(out _)) return; // can't type there anyway

#if DEBUG
            Debug.WriteLine("[Focus] caret fallback opened the keyboard");
#endif
            Raise(Volatile.Read(ref _focusSerial));
        }

        // ============================================================ Raise

        /// <summary>UI thread. Once per focus, and never twice within 250 ms.</summary>
        private void Raise(int serial)
        {
            if (serial != Volatile.Read(ref _focusSerial) || _raisedForFocus) return;
            if ((DateTime.UtcNow - _lastRaised).TotalMilliseconds < DebounceMs) return;
            _lastRaised = DateTime.UtcNow;
            _raisedForFocus = true;
            TextFieldFocused?.Invoke();
        }

        public void Dispose() => Stop();
    }
}
