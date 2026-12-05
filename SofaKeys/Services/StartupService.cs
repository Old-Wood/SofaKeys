using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.ApplicationModel;

namespace SofaKeys.Services
{
    /// <summary>
    /// "Start with Windows". In the Store (MSIX) build this uses the package's StartupTask,
    /// which shows up in Task Manager > Startup apps. When run unpackaged (debugging) it uses the HKCU Run key.
    /// </summary>
    internal static class StartupService
    {
        private const string TaskId = "SofaKeysStartup";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValue = "SofaKeys";

        public static bool IsPackaged
        {
            get
            {
                // Win32 check rather than Package.Current, which can fault in an unpackaged process.
                return Native.NativeMethods.HasPackageIdentity();
            }
        }

        /// <summary>Returns true if the requested state was applied. False means Windows or the user blocked it.</summary>
        public static async Task<bool> SetEnabledAsync(bool enable)
        {
            try
            {
                if (IsPackaged)
                {
                    var task = await StartupTask.GetAsync(TaskId);
                    if (!enable)
                    {
                        task.Disable();
                        return true;
                    }
                    var state = task.State == StartupTaskState.Enabled ? task.State : await task.RequestEnableAsync();
                    return state == StartupTaskState.Enabled || state == StartupTaskState.EnabledByPolicy;
                }

                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (enable)
                {
                    string exe = Process.GetCurrentProcess().MainModule?.FileName ?? "";
                    if (exe.Length == 0) return false;
                    key.SetValue(RunValue, $"\"{exe}\" --startup");
                }
                else key.DeleteValue(RunValue, false);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Startup toggle failed: " + ex.Message);
                return false;
            }
        }
    }
}
