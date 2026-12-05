using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using SofaKeys.Settings;
using Windows.Services.Store;

namespace SofaKeys.Services
{
    /// <summary>Opens the Microsoft Store "rate and review" dialog and keeps the prompt flags.</summary>
    internal static class RatingService
    {
        /// <summary>The settings banner's X was clicked once this session: keep it hidden until next launch.</summary>
        public static bool BannerHiddenThisSession { get; set; }

        /// <summary>Should the settings banner show right now? Not before the 3rd launch, same as the launch prompt.</summary>
        public static bool BannerVisible(AppSettings s) =>
            !s.HasRated && s.LaunchCount >= 3 && s.BannerDismissCount < 2 && !BannerHiddenThisSession;

        /// <summary>Should the launch prompt be considered at all this session?</summary>
        public static bool ShouldPromptOnLaunch(AppSettings s) =>
            !s.HasRated && !s.NeverPromptRating && (s.LaunchCount == 3 || s.LaunchCount == 5);

        /// <summary>
        /// Shows the Store rating dialog parented to <paramref name="owner"/>. Sets HasRated once the dialog has opened.
        /// Any failure (not installed from the Store, no network, older Windows) is logged and swallowed.
        /// </summary>
        public static async Task RequestRatingAsync(Window owner, AppSettings settings)
        {
            // Without package identity (e.g. running the SofaKeys project straight from Visual Studio)
            // the Store APIs can crash the whole process with an access violation that try/catch can't stop.
            if (!Native.NativeMethods.HasPackageIdentity())
            {
                Log.Info("Rate and review skipped: app is not running as a Store package.");
#if DEBUG
                MessageBox.Show(owner,
                    "The Store rating dialog only works in the packaged app. Run the SofaKeys.Package project (associated with the Store) to test it.",
                    "Sofa Keyboard (debug)", MessageBoxButton.OK, MessageBoxImage.Information);
#endif
                return;
            }

            try
            {
                var context = StoreContext.GetDefault();
                IntPtr hwnd = new WindowInteropHelper(owner).EnsureHandle();
                // WPF has no CoreWindow, so the Store dialog must be told which window owns it.
                WinRT.Interop.InitializeWithWindow.Initialize(context, hwnd);

                var timer = Stopwatch.StartNew();
                StoreRateAndReviewResult result = await context.RequestRateAndReviewAppAsync();
                long ms = timer.ElapsedMilliseconds;
                Log.Info($"Rate and review: {result.Status} after {ms} ms" +
                    (result.ExtendedError != null ? $" (0x{result.ExtendedError.HResult:X8} {result.ExtendedError.Message})" : ""));

                // Windows sometimes reports "cancelled" straight away without ever showing the dialog.
                // Nobody can read and close it in under 2 seconds, so treat that as a failure.
                bool reallyShown = result.Status == StoreRateAndReviewStatus.Succeeded ||
                                   (result.Status == StoreRateAndReviewStatus.CanceledByUser && ms >= 2000);
                if (reallyShown)
                {
                    settings.HasRated = true; // the dialog opened, so don't keep asking
                    return;
                }
            }
            catch (Exception ex)
            {
                Log.Error("RequestRateAndReviewAppAsync", ex);
            }

            // The in-app dialog failed (it does on some PCs): open the review page in the Store app instead.
            if (OpenStoreReviewPage()) settings.HasRated = true;
        }

        private static bool OpenStoreReviewPage()
        {
            try
            {
                string family = Windows.ApplicationModel.Package.Current.Id.FamilyName;
                Process.Start(new ProcessStartInfo("ms-windows-store://review/?PFN=" + Uri.EscapeDataString(family)) { UseShellExecute = true });
                Log.Info("Opened Store review page as fallback");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("OpenStoreReviewPage", ex);
                return false;
            }
        }

#if DEBUG
        /// <summary>Debug builds only: put every rating flag back to a fresh install.</summary>
        public static void ResetForTesting(AppSettings s)
        {
            s.LaunchCount = 0;
            s.HasRated = false;
            s.NeverPromptRating = false;
            s.BannerDismissCount = 0;
            BannerHiddenThisSession = false;
            Log.Info("Rating flags reset (debug)");
        }
#endif
    }
}
