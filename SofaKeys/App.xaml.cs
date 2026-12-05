using System;
using System.ComponentModel;
using System.Threading;
using System.Windows;
using Microsoft.Win32;
using SofaKeys.Input;
using SofaKeys.Services;
using SofaKeys.Settings;
using SofaKeys.Ui;
using SofaKeys.Views;

namespace SofaKeys
{
    public partial class App : Application
    {
        private const string MutexName = "J_Studio.SofaKeys.SingleInstance";
        private const string ShowEventName = "J_Studio.SofaKeys.Show";

        private Mutex? _mutex;
        private EventWaitHandle? _showEvent;
        private SettingsStore _store = null!;
        private KeyboardController _controller = null!;
        private KeyboardWindow _keyboard = null!;
        private BubbleWindow _bubble = null!;
        private NoticeWindow? _notice;
        private SettingsWindow? _settingsWindow;
        private HotkeySetupWindow? _hotkeyWindow;
        private TrayIcon? _tray;
        private TaskbarHostWindow? _taskbar;
        private bool _exiting;

        // Store rating prompt on launch 3 and 5: waits until the app has settled and the user is idle.
        private const int PromptMinDelayMs = 8000;   // never right as the window opens
        private const uint PromptIdleMs = 5000;       // no typing or mouse use for this long
        private System.Windows.Threading.DispatcherTimer? _ratingTimer;
        private DateTime _startedAt;
        private FocusWatcher? _focus;
        private FullscreenWatcher? _fullscreen;
        private IntPtr _lastNotifiedHwnd;
        private bool _applyingStartup;

        private AppSettings S => _store.Settings;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Crash logging: write anything unhandled to the local log only. Nothing is sent anywhere.
            AppDomain.CurrentDomain.UnhandledException += (_, ev) =>
                Log.Crash("Unhandled" + (ev.IsTerminating ? " (closing)" : ""), ev.ExceptionObject as Exception ?? new Exception(ev.ExceptionObject?.ToString()));
            DispatcherUnhandledException += (_, ev) => Log.Crash("UI thread", ev.Exception);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, ev) =>
            {
                Log.Crash("Background task", ev.Exception);
                ev.SetObserved();
            };

            // One copy only. A second launch just shows the keyboard of the first.
            _mutex = new Mutex(true, MutexName, out bool first);
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            if (!first)
            {
                _showEvent.Set();
                Shutdown();
                return;
            }
            new Thread(() =>
            {
                while (_showEvent.WaitOne())
                    Dispatcher.InvokeAsync(ShowKeyboard);
            }) { IsBackground = true, Name = "SingleInstanceListener" }.Start();

            // Test mode "First run" runs in a sandbox profile that's wiped at every start.
            TestMode.DetectAtStartup(e.Args);
            _store = new SettingsStore(TestMode.Fresh ? TestMode.FreshFolder : null);
            TestMode.Store = _store;
            TestMode.RelaunchRequested += Relaunch;
            S.LaunchCount = Math.Min(S.LaunchCount + 1, 1000); // once per app start (second instances exit above)
            // Accent sets: picked once from the installed keyboard languages, saved, never detected again.
            if (S.AccentSets == null)
            {
                S.AccentSets = Accents.DetectSets();
                _store.ScheduleSave();
            }
            _startedAt = DateTime.UtcNow;
            ProService.Init(S);
            ProService.Changed += () => Dispatcher.InvokeAsync(OnProChanged);
            ThemeManager.Apply(S.Theme);
            // Updating from a version without per-theme sizes: keep the size they had for the theme they're on.
            if (S.TextScaleByTheme.Count == 0 && Math.Abs(S.TextScale - 1.0) > 0.001)
                S.TextScaleByTheme[ThemeManager.Active.ToString()] = S.TextScale;
            UseThemeTextScale();
            SystemEvents.UserPreferenceChanged += (_, _) =>
            {
                if (S.Theme is ThemeChoice.System or ThemeChoice.ProAuto or ThemeChoice.RetroAuto) Dispatcher.InvokeAsync(() => { ThemeManager.Apply(S.Theme); UseThemeTextScale(); });
            };
            WordList.Preload();

            _controller = new KeyboardController(S, new ClickSound());
            _controller.BlockedByAdmin += OnBlockedByAdmin;

            _keyboard = new KeyboardWindow(S, _controller, _store.ScheduleSave);
            _keyboard.HideRequested += HideKeyboard;
            _keyboard.Helper.Pressed += OnKeyboardPressed;
            _keyboard.SettingsRequested += OpenSettings;
            // Settings and Hotkey setup follow the keyboard when it grows or shrinks (extra keys, number pad, Large).
            _keyboard.SizeChanged += (_, _) => QueueFollowKeyboard();

            _bubble = new BubbleWindow(S, _store.ScheduleSave);
            _fullscreen = new FullscreenWatcher(() => new System.Windows.Interop.WindowInteropHelper(_bubble).EnsureHandle());
            _fullscreen.Changed += UpdateBubble;
            _bubble.Clicked += ShowKeyboard;

            _tray = new TrayIcon();
            _tray.ToggleKeyboard += ToggleKeyboard;
            _tray.OpenSettings += OpenSettings;
            _tray.ExitApp += ExitApp;
#if DEBUG
            _tray.DebugResetRating += () =>
            {
                RatingService.ResetForTesting(S);
                _store.SaveNow();
                MessageBox.Show("Rating flags reset. Launch count is 0, so the prompt shows on the 3rd and 5th launch from now.",
                    "Sofa Keyboard (debug)", MessageBoxButton.OK, MessageBoxImage.Information);
            };
            _tray.DebugShowRatingPrompt += ShowRatingPrompt;
            _tray.DebugTogglePro += ProService.ToggleForTesting;
            _tray.DebugShowTips += AskStartWithWindows;
#endif

            // Taskbar button: click to show or hide, right-click to pin. Closing it from the taskbar quits.
            _taskbar = new TaskbarHostWindow();
            _taskbar.Clicked += ToggleKeyboard;
            _taskbar.Closed += (_, _) => { if (!_exiting) ExitApp(); };
            _taskbar.ShowInTaskbarMinimised();

            _focus = new FocusWatcher(Dispatcher);
            _focus.TextFieldFocused += OnTextFieldFocused;
            _focus.FocusMoved += () => _controller.ResetWord();
            if (S.AutoOpen) _focus.Start();

            S.PropertyChanged += OnSettingChanged;

            if (S.StartAsBubble) HideKeyboard();
            else ShowKeyboard();

            if (RatingService.ShouldPromptOnLaunch(S)) StartRatingTimer();
            TestMode.RatingPromptRequested += () => Dispatcher.InvokeAsync(() =>
            {
                var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
                wait.Tick += (_, _) => { wait.Stop(); ShowRatingPrompt(); };
                wait.Start();
            });
            QueueCrashPrompt();
            _ = ProService.RefreshAsync();
            _ = UpdateService.CheckInBackgroundAsync(); // GitHub build only

            // First run only: ask about starting with Windows. Anyone updating from an earlier version has already seen it.
            if (!S.TipsShown)
            {
                S.TipsShown = true;
                _store.ScheduleSave();
                if (S.LaunchCount <= 1 && !S.StartAsBubble)
                {
                    var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                    t.Tick += (_, _) => { t.Stop(); AskStartWithWindows(); };
                    t.Start();
                }
            }
        }

        /// <summary>Text size is kept per theme: switch theme and its own size comes back (the middle if never changed).</summary>
        private void UseThemeTextScale()
        {
            S.TextScale = S.TextScaleByTheme.TryGetValue(ThemeManager.Active.ToString(), out double v) ? v : 1.0;
        }

        // ============================================================ Pro and first run

        /// <summary>Saved Pro theme while test mode simulates the free version. Put back when it ends.</summary>
        private ThemeChoice? _themeBeforeSimulate;

        private void OnProChanged()
        {
            if (ProService.SimulateFree)
            {
                // Test mode: show the user's last free theme for now. Settings aren't saved, so the real choice is kept.
                if (_themeBeforeSimulate == null && ThemeManager.IsPro(S.Theme))
                {
                    _themeBeforeSimulate = S.Theme;
                    S.Theme = S.LastFreeTheme;
                }
                return;
            }
            if (_themeBeforeSimulate is ThemeChoice saved)
            {
                // Leaving the simulated free version: the saved Pro theme comes back, then saving resumes.
                _themeBeforeSimulate = null;
                if (ProService.IsPro) S.Theme = saved;
            }
            _store.SavingSuspended = false;

            _store.ScheduleSave();
            // Pro no longer owned (refunded, or a different account): fall back to the last free theme.
            if (!ProService.IsPro && ThemeManager.IsPro(S.Theme)) S.Theme = S.LastFreeTheme;
        }

        /// <summary>
        /// Test mode: restart into the fresh-install sandbox, or back to normal.
        /// The packaged app is restarted through its Start menu entry (it can't take an argument, so a flag file says "fresh");
        /// an unpackaged run (Visual Studio) restarts the exe with --fresh.
        /// </summary>
        private void Relaunch(bool fresh)
        {
            try
            {
                _keyboard.SavePlacement();
                _store.SaveNow();
                // Let go of single-instance first, or the new copy would just wake this one and quit.
                _mutex?.ReleaseMutex();
                _mutex?.Dispose();
                _mutex = null;

                if (Native.NativeMethods.HasPackageIdentity())
                {
                    string aumid = global::Windows.ApplicationModel.Package.Current.Id.FamilyName + "!SofaKeys";
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + aumid) { UseShellExecute = true });
                }
                else
                {
                    string exe = Environment.ProcessPath ?? "";
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, fresh ? TestMode.FreshArg : "") { UseShellExecute = false });
                }
            }
            catch (Exception ex)
            {
                Log.Error("Test mode relaunch", ex);
                ChoiceDialog.Ask(null, "Couldn't restart", "Close Sofa Keyboard from the tray and open it again." +
                    (fresh ? " It will start as a fresh install." : ""), ("OK", "ok", true));
                return;
            }
            ExitApp();
        }

        /// <summary>First run: one question about starting with Windows, unless it's already on.</summary>
        private void AskStartWithWindows()
        {
            if (!S.StartWithWindows)
            {
                var start = ChoiceDialog.Ask(null, "Start Sofa Keyboard with Windows?",
                    "It opens in the background when your PC starts, so it's ready when you need it.",
                    ("Yes", "yes", true), ("Not now", "no", false));
                // Turning the setting on asks Windows; if Windows or the user has blocked it,
                // the StartWithWindows handler explains where to turn it on (Settings > Apps > Startup).
                if (start == "yes") S.StartWithWindows = true;
            }
            // Closing the question hands focus back to whatever was open before, which would cover the keyboard.
            RaiseKeyboardSoon();
        }

        // ============================================================ Crash prompt

        /// <summary>Crashes older than this aren't brought up (for example from before updating to this version).</summary>
        private static readonly TimeSpan CrashPromptMaxAge = TimeSpan.FromDays(3);

        /// <summary>
        /// Once per crash: "Sofa Keyboard closed unexpectedly last time." Not on the very first launch or in the test
        /// menu's First run mode. Either button marks the crash as seen.
        /// </summary>
        private void QueueCrashPrompt()
        {
            if (TestMode.Fresh || S.LaunchCount <= 1) return;
            var crash = Feedback.LastCrash();
            if (crash is not Feedback.CrashInfo c) return;
            if (string.CompareOrdinal(c.Stamp, S.LastSeenCrash ?? "") <= 0) return;
            if (DateTime.Now - c.When > CrashPromptMaxAge) { S.LastSeenCrash = c.Stamp; _store.ScheduleSave(); return; }

            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            t.Tick += (_, _) =>
            {
                t.Stop();
                if (_promptOpen) return;
                _promptOpen = true;
                var answer = ChoiceDialog.Ask(null, "Sofa Keyboard closed unexpectedly last time.",
                    "A short report helps get it fixed. It opens your email app, and you choose whether to send it.",
                    ("Report problem", "report", true), ("Not now", "later", false));
                _promptOpen = false;
                S.LastSeenCrash = c.Stamp; // never ask again for this crash
                _store.ScheduleSave();
                if (answer == "report")
                {
                    OpenSettings();
                    _settingsWindow?.OpenFeedback(FeedbackKind.Problem, details: true);
                }
                else RaiseKeyboardSoon();
            };
            t.Start();
        }

        // ============================================================ Rating prompt

        private void StartRatingTimer()
        {
            _ratingTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.ApplicationIdle)
            {
                Interval = TimeSpan.FromSeconds(2)
            };
            _ratingTimer.Tick += (_, _) => TryShowRatingPrompt();
            _ratingTimer.Start();
        }

        /// <summary>Shows the prompt only once the app has been open a while and nobody is typing or moving the mouse.</summary>
        private void TryShowRatingPrompt()
        {
            if (_exiting || !RatingService.ShouldPromptOnLaunch(S)) { _ratingTimer?.Stop(); return; }
            if ((DateTime.UtcNow - _startedAt).TotalMilliseconds < PromptMinDelayMs) return;
            if (Native.NativeMethods.IdleMilliseconds() < PromptIdleMs) return;
            if (_settingsWindow != null || _hotkeyWindow != null || _promptOpen) return; // don't stack on top of an open settings window or prompt

            _ratingTimer?.Stop();
            ShowRatingPrompt();
        }

        private bool _promptOpen;

        /// <summary>
        /// Launch 3 and 5 (and the test menu). Rate and Send feedback sit side by side for everyone: no "are you happy?"
        /// question first, because sending unhappy users to feedback and happy ones to the Store is review gating.
        /// </summary>
        private async void ShowRatingPrompt()
        {
            if (_promptOpen) return;
            _promptOpen = true;
            var answer = ChoiceDialog.AskWithLink(null, "Enjoying Sofa Keyboard?",
                "A quick rating on the Microsoft Store really helps.",
                ("Don't ask again", "never"),
                ("Rate Sofa Keyboard", "rate", true), ("Send feedback", "feedback", false), ("Not now", "later", false));
            _promptOpen = false;

            switch (answer)
            {
                case "rate":
                    await RatingService.RequestRatingAsync(_keyboard, S); // parented to the main (keyboard) window
                    break;
                case "feedback":
                    // Counts as "Not now", so launch 5 still asks.
                    FeedbackDialog.Open(null, S, FeedbackKind.Feedback);
                    RaiseKeyboardSoon();
                    break;
                case "never":
                    S.NeverPromptRating = true;
                    break;
                default:
                    // "Not now" or closed: launch 5 will ask again.
                    break;
            }
        }

        // ============================================================ Show / hide

        private void ShowKeyboard()
        {
            if (!_keyboard.IsVisible) _keyboard.Show();
            _keyboard.Helper.BringToFrontNoActivate(S.KeepOnTop);
            UpdateBubble();
        }

        /// <summary>
        /// The bubble shows when the keyboard is hidden and the bubble is switched on,
        /// except while a fullscreen window (video, game, F11) covers the bubble's screen.
        /// </summary>
        private void UpdateBubble()
        {
            bool wanted = S.ShowBubble && !_keyboard.IsVisible && !_exiting;
            _fullscreen?.SetActive(wanted);
            if (wanted && _fullscreen?.IsFullscreen != true) _bubble.ShowNoActivate();
            else if (_bubble.IsVisible) _bubble.Hide();
        }

        private void HideKeyboard()
        {
            _keyboard.SavePlacement();
            _controller.ClearModifiers();
            _controller.ResetWord();
            _keyboard.Hide();
            _notice?.Hide();
            UpdateBubble();
            _autoOpenQuietUntil = DateTime.UtcNow.AddMilliseconds(AutoOpenQuietMs);
            _focus?.Rearm(); // clicking back into the same text field opens it again
        }

        /// <summary>
        /// Taskbar button and tray icon. If the keyboard is open but another app is covering it,
        /// the first click brings it to the front instead of hiding it out of sight.
        /// </summary>
        private void ToggleKeyboard()
        {
            bool covered = _keyboard.IsVisible && !S.KeepOnTop && Native.WindowCover.IsCovered(_keyboard.Helper.Handle);
#if DEBUG
            Log.Info($"Toggle: visible={_keyboard.IsVisible} covered={covered}");
#endif
            if (_keyboard.IsVisible && !covered)
            {
                HideKeyboard();
                return;
            }
            ShowKeyboard();
            RaiseKeyboardSoon(); // the app you were in gets focus back a moment later; stay above it
        }

        // Hiding by hand (hide button, taskbar, tray) hands focus back to the app's text field a moment later.
        // Auto-open ignores that for a short while, or the keyboard would pop straight back up.
        private const int AutoOpenQuietMs = 1200;
        private DateTime _autoOpenQuietUntil = DateTime.MinValue;

        private void OnTextFieldFocused()
        {
            if (!S.AutoOpen) return;
            if (_keyboard.IsVisible) _keyboard.Helper.BringToFrontNoActivate(S.KeepOnTop);
            else if (DateTime.UtcNow < _autoOpenQuietUntil) _focus?.Rearm(); // still opens if you click back into the field
            else ShowKeyboard();
        }

        private void OnBlockedByAdmin()
        {
            ElevationChecker.ForegroundIsBlocked(out IntPtr hwnd);
            if (hwnd == _lastNotifiedHwnd) return; // tell once per window
            _lastNotifiedHwnd = hwnd;
            _notice ??= new NoticeWindow();
            Rect? anchor = _keyboard.IsVisible ? new Rect(_keyboard.Left, _keyboard.Top, _keyboard.ActualWidth, _keyboard.ActualHeight) : null;
            _notice.ShowAbove(anchor);
        }

        // ============================================================ Windows

        private void OpenSettings()
        {
            if (_settingsWindow == null)
            {
                _settingsWindow = new SettingsWindow(S);
                _settingsWindow.HotkeySetupRequested += OpenHotkeySetup;
                _settingsWindow.ResetRequested += ResetAll;
                _settingsWindow.Closed += (_, _) => { _settingsWindow = null; RaiseKeyboardSoon(); };
                _settingsWindow.Activated += OnToolWindowActivated;
                _settingsWindow.Topmost = S.KeepOnTop;
                PlaceBesideKeyboard(_settingsWindow, SettingsHeight);
                _settingsWindow.Show();
            }
            _settingsWindow.Activate();
        }

        // ---- Keeping the keyboard and its Settings windows together ----

        private static IntPtr HandleOf(Window? w) =>
            w?.IsVisible == true ? new System.Windows.Interop.WindowInteropHelper(w).Handle : IntPtr.Zero;

        /// <summary>
        /// Clicking the keyboard brings it to the front (without taking focus), even with Keep on top off.
        /// Any open Settings or Hotkey setup comes up with it, above the keyboard.
        /// </summary>
        private void OnKeyboardPressed()
        {
            if (!_keyboard.IsVisible) return;
            if (!S.KeepOnTop) _keyboard.Helper.BringToFrontNoActivate(false);
            NoActivateHelper.Raise(HandleOf(_settingsWindow), S.KeepOnTop);
            NoActivateHelper.Raise(HandleOf(_hotkeyWindow), S.KeepOnTop);
        }

        /// <summary>Switching to Settings or Hotkey setup (Alt+Tab, taskbar, click) brings the keyboard up just under it.</summary>
        private void OnToolWindowActivated(object? sender, EventArgs e)
        {
            if (S.KeepOnTop || !_keyboard.IsVisible || sender is not Window w) return;
            _keyboard.Helper.PlaceUnder(HandleOf(w));
        }

        /// <summary>
        /// Closing Settings, or clicking the taskbar button, makes Windows hand focus back to the app you were in
        /// a moment later, which puts that app back over the keyboard. Raise the keyboard again once that has happened.
        /// </summary>
        private void RaiseKeyboardSoon()
        {
            if (_exiting) return;
            void Raise()
            {
                if (!_keyboard.IsVisible) return;
                _keyboard.Helper.BringToFrontNoActivate(S.KeepOnTop);
                NoActivateHelper.Raise(HandleOf(_settingsWindow), S.KeepOnTop);
                NoActivateHelper.Raise(HandleOf(_hotkeyWindow), S.KeepOnTop);
            }
            Dispatcher.InvokeAsync(Raise, System.Windows.Threading.DispatcherPriority.Background);
            foreach (int ms in new[] { 150, 400 })
            {
                var later = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                later.Tick += (_, _) => { later.Stop(); Raise(); };
                later.Start();
            }
        }

        private const double SettingsHeight = 700, HotkeySetupHeight = 820;
        private bool _followQueued;

        /// <summary>After the keyboard changes size, move any open Settings or Hotkey setup so it doesn't cover it.</summary>
        private void QueueFollowKeyboard()
        {
            if (_followQueued) return;
            _followQueued = true;
            Dispatcher.InvokeAsync(() =>
            {
                _followQueued = false;
                if (_settingsWindow?.IsVisible == true) PlaceBesideKeyboard(_settingsWindow, SettingsHeight);
                if (_hotkeyWindow?.IsVisible == true) PlaceBesideKeyboard(_hotkeyWindow, HotkeySetupHeight);
            }, System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>
        /// Puts a window next to the keyboard, on the keyboard's screen, at full height (never squashed):
        /// right if there's room, else left, else above. If none of those fit (a Large keyboard),
        /// it goes at the screen edge on the roomier side, overlapping the end of the keyboard rather than shrinking.
        /// </summary>
        private void PlaceBesideKeyboard(Window w, double desiredHeight)
        {
            if (!_keyboard.IsVisible) return;
            Rect work = KeyboardScreenWorkArea();
            var kb = new Rect(_keyboard.Left, _keyboard.Top, _keyboard.ActualWidth, _keyboard.ActualHeight);

            const double gap = 12;
            double width = Math.Min(w.Width, work.Width - 2 * gap);
            double height = Math.Min(desiredHeight, work.Height - 2 * gap);
            double left, top;

            double roomRight = work.Right - kb.Right, roomLeft = kb.Left - work.Left;
            if (roomRight >= width + gap * 2 || roomLeft >= width + gap * 2)
            {
                left = roomRight >= width + gap * 2 ? kb.Right + gap : kb.Left - gap - width;
                top = Math.Clamp(kb.Bottom - height, work.Top + gap, work.Bottom - height - gap); // bottom level with the keyboard
            }
            else if (kb.Top - work.Top >= height + gap * 2)
            {
                top = kb.Top - gap - height;
                left = Math.Clamp(kb.Right - width, work.Left + gap, work.Right - width - gap);
            }
            else
            {
                // No room anywhere: screen edge on the roomier side, full height.
                left = roomRight >= roomLeft ? work.Right - gap - width : work.Left + gap;
                top = work.Top + gap;
            }

            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Width = width;
            w.Height = height;
            w.Left = left;
            w.Top = top;
        }

        /// <summary>Work area of the monitor the keyboard is on, in the same units as the keyboard's Left and Top.</summary>
        private Rect KeyboardScreenWorkArea()
        {
            try
            {
                var hwnd = new System.Windows.Interop.WindowInteropHelper(_keyboard).Handle;
                var source = PresentationSource.FromVisual(_keyboard);
                if (hwnd != IntPtr.Zero && source?.CompositionTarget != null)
                {
                    var wa = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
                    var toDip = source.CompositionTarget.TransformFromDevice;
                    return new Rect(toDip.Transform(new Point(wa.Left, wa.Top)), toDip.Transform(new Point(wa.Right, wa.Bottom)));
                }
            }
            catch { }
            return SystemParameters.WorkArea;
        }

        private void OpenHotkeySetup()
        {
            if (_hotkeyWindow == null)
            {
                _hotkeyWindow = new HotkeySetupWindow(S);
                _hotkeyWindow.Closed += (_, _) => { _hotkeyWindow = null; RaiseKeyboardSoon(); };
                _hotkeyWindow.Activated += OnToolWindowActivated;
                _hotkeyWindow.Topmost = S.KeepOnTop;
                PlaceBesideKeyboard(_hotkeyWindow, HotkeySetupHeight);
                _hotkeyWindow.Show();
            }
            _hotkeyWindow.Activate();
        }

        private void ResetAll(bool keepHotkeys)
        {
            bool wasStartup = S.StartWithWindows;
            S.ResetToDefaults(keepHotkeys);
            if (wasStartup && !TestMode.Fresh) _ = StartupService.SetEnabledAsync(false);
            _bubble.ResetPosition();
            _store.SaveNow();
        }

        // ============================================================ Settings that live here

        private async void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(AppSettings.Theme):
                case nameof(AppSettings.ResetToDefaults):
                    if (!ThemeManager.IsPro(S.Theme)) S.LastFreeTheme = S.Theme;
                    ThemeManager.Apply(S.Theme);
                    UseThemeTextScale();
                    if (S.AutoOpen) _focus?.Start(); else _focus?.Stop();
                    break;

                case nameof(AppSettings.AutoOpen):
                    if (S.AutoOpen) _focus?.Start(); else _focus?.Stop();
                    break;

                case nameof(AppSettings.KeepOnTop):
                    // Settings windows must never end up behind an always-on-top keyboard.
                    // This runs after the keyboard has applied its own Topmost, so these land above it.
                    if (_hotkeyWindow != null) _hotkeyWindow.Topmost = S.KeepOnTop;
                    if (_settingsWindow != null) _settingsWindow.Topmost = S.KeepOnTop;
                    break;

                case nameof(AppSettings.ShowBubble):
                    UpdateBubble();
                    break;

                case nameof(AppSettings.TextScale):
                    // Remember the text size for the theme that's showing.
                    S.TextScaleByTheme[ThemeManager.Active.ToString()] = S.TextScale;
                    break;

                case nameof(AppSettings.StartWithWindows):
                    if (_applyingStartup) break;
                    if (TestMode.Fresh)
                    {
                        // Test mode: never touch the real startup task.
                        Log.Info($"Test mode (fresh install): would have turned Start with Windows {(S.StartWithWindows ? "on" : "off")}. Real startup task left alone.");
                        break;
                    }
                    bool wanted = S.StartWithWindows;
                    bool ok = await StartupService.SetEnabledAsync(wanted);
                    RaiseKeyboardSoon(); // Windows' own startup prompt can leave another window on top
                    if (!ok && wanted)
                    {
                        _applyingStartup = true;
                        S.StartWithWindows = false;
                        _applyingStartup = false;
                        const string msg = "Windows didn't allow Sofa Keyboard to start automatically. You can turn it on in Settings > Apps > Startup.";
                        if (_settingsWindow != null)
                            MessageBox.Show(_settingsWindow, msg, "Sofa Keyboard", MessageBoxButton.OK, MessageBoxImage.Information);
                        else
                            MessageBox.Show(msg, "Sofa Keyboard", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    break;
            }
        }

        private void ExitApp()
        {
            if (_exiting) return;
            _exiting = true;
            _keyboard.SavePlacement();
            _store.SaveNow();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                _controller?.EndSwitch(); // never leave Alt held down
                _focus?.Dispose();
                _fullscreen?.Dispose();
                _tray?.Dispose();
                _store?.SaveNow();
                _mutex?.ReleaseMutex();
            }
            catch { }
            base.OnExit(e);
        }
    }
}
