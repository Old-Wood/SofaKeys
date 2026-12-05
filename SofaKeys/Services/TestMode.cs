using System;
using System.IO;
using System.Linq;
using SofaKeys.Settings;

namespace SofaKeys.Services
{
    /// <summary>
    /// Hidden test menu (Advanced settings: click the version text 5 times within 3 seconds).
    /// Lets Jake try the first-run and free (non-Pro) experience on his own PC without touching his real settings or Pro.
    ///
    /// First run: restarts the app in a sandbox profile (%LOCALAPPDATA%\SofaKeys\Fresh, wiped at every start),
    /// so it behaves exactly like a new install. A normal restart goes back to the real settings.
    ///
    /// Back to basic: for this session only, Pro reads as not owned everywhere and settings aren't saved.
    /// Exiting (or restarting) brings Pro and the saved theme back.
    ///
    /// Works in Release builds too, so it can be used on the Store build. Entering and leaving are logged locally.
    /// </summary>
    internal static class TestMode
    {
        public const string FreshArg = "--fresh";

        /// <summary>This run is the sandboxed "fresh install" profile.</summary>
        public static bool Fresh { get; private set; }

        /// <summary>Pro is being hidden for this session (never saved).</summary>
        public static bool SimulateFree => ProService.SimulateFree;

        /// <summary>Either test mode changed (show or hide the banners).</summary>
        public static event Action? Changed;

        /// <summary>Test menu "Rating prompt": App shows the launch rating prompt after a short wait.</summary>
        public static event Action? RatingPromptRequested;

        public static void RequestRatingPrompt()
        {
            Log.Info("Test mode: rating prompt requested (shows in 7 seconds).");
            RatingPromptRequested?.Invoke();
        }

        /// <summary>The app should restart: true = into the fresh profile, false = back to normal.</summary>
        public static event Action<bool>? RelaunchRequested;

        /// <summary>Set by App so "Back to basic" can stop settings being saved while it's on.</summary>
        internal static SettingsStore? Store { get; set; }

        private static string RealFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SofaKeys");
        public static string FreshFolder => Path.Combine(RealFolder, "Fresh");

        // One-shot flag for the next start. Used because the packaged app can't be relaunched with an argument.
        private static string FlagPath => Path.Combine(RealFolder, "fresh-next-start.flag");

        /// <summary>Call first thing at startup, before settings load.</summary>
        public static void DetectAtStartup(string[] args)
        {
            bool flag = false;
            try
            {
                if (File.Exists(FlagPath))
                {
                    File.Delete(FlagPath); // one-shot: the start after this one is normal again
                    flag = true;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Test mode flag", ex);
            }

            Fresh = flag || args.Any(a => string.Equals(a, FreshArg, StringComparison.OrdinalIgnoreCase));
            if (!Fresh) return;

            // Every fresh run is a true first run.
            try
            {
                if (Directory.Exists(FreshFolder)) Directory.Delete(FreshFolder, recursive: true);
            }
            catch (Exception ex)
            {
                Log.Error("Test mode: clearing the fresh profile", ex);
            }
            Log.Info("Test mode: fresh install started (sandbox profile, real settings untouched).");
        }

        public static void StartFresh()
        {
            try
            {
                Directory.CreateDirectory(RealFolder);
                File.WriteAllText(FlagPath, "fresh");
            }
            catch (Exception ex)
            {
                Log.Error("Test mode: writing the fresh flag", ex);
            }
            Log.Info("Test mode: entering fresh install (restarting).");
            RelaunchRequested?.Invoke(true);
        }

        public static void ExitFresh()
        {
            try { File.Delete(FlagPath); } catch { }
            Log.Info("Test mode: leaving fresh install (restarting with real settings).");
            RelaunchRequested?.Invoke(false);
        }

        public static void SetSimulateFree(bool on)
        {
            if (on == ProService.SimulateFree) return;
            if (on && Store != null) Store.SavingSuspended = true; // before anything changes, so nothing is written
            Log.Info(on ? "Test mode: simulating the free version (Pro hidden, settings not saved)." : "Test mode: leaving the simulated free version.");
            ProService.SetSimulateFree(on); // App puts the theme back, then lets settings save again
            Changed?.Invoke();
        }
    }
}
