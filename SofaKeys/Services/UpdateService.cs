using System;
using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace SofaKeys.Services
{
    /// <summary>
    /// Updates for the GitHub (Velopack) build. Checks GitHub Releases shortly after start and downloads
    /// a newer version quietly; Velopack applies it the next time the app starts.
    /// Does nothing in the Store build (the Store updates it) or when run from Visual Studio.
    /// Only the version list and the update package are downloaded. Nothing about the user is sent.
    /// </summary>
    internal static class UpdateService
    {
        /// <summary>The public GitHub repository the releases are published to.</summary>
        public const string RepoUrl = "https://github.com/Old-Wood/SofaKeys";

        /// <summary>Installed through the GitHub installer (Setup.exe), so Velopack can update it.</summary>
        public static bool IsVelopackInstall
        {
            get
            {
                try { return new UpdateManager(new GithubSource(RepoUrl, null, false)).IsInstalled; }
                catch { return false; }
            }
        }

        /// <summary>Waits a little so start-up stays quick, then checks once. Safe to call any time; never throws.</summary>
        public static async Task CheckInBackgroundAsync()
        {
            try
            {
                if (Native.NativeMethods.HasPackageIdentity()) return;
                var mgr = new UpdateManager(new GithubSource(RepoUrl, null, false));
                if (!mgr.IsInstalled) return;

                await Task.Delay(TimeSpan.FromSeconds(20)).ConfigureAwait(false);

                var update = await mgr.CheckForUpdatesAsync().ConfigureAwait(false);
                if (update == null) return;

                Log.Info($"Update found: {update.TargetFullRelease.Version}. Downloading.");
                await mgr.DownloadUpdatesAsync(update).ConfigureAwait(false);
                Log.Info("Update downloaded. It will be applied at next start.");
            }
            catch (Exception ex)
            {
                // Offline, GitHub unreachable or rate limited: try again next start.
                Log.Error("UpdateService.CheckInBackgroundAsync", ex);
            }
        }
    }
}
