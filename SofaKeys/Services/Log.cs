using System;
using System.Diagnostics;
using System.IO;

namespace SofaKeys.Services
{
    /// <summary>
    /// Tiny local error log at %LOCALAPPDATA%\SofaKeys\log.txt (inside the package folder under MSIX).
    /// Only app errors are written here. Never anything the user types.
    /// </summary>
    internal static class Log
    {
        private const long MaxBytes = 256 * 1024;
        private static readonly object Gate = new();

        public static void Error(string context, Exception ex) => Write($"ERROR {context}: {ex.GetType().Name}: {ex.Message}");

        /// <summary>Full details (type, message, stack trace) for crashes. Still local only.</summary>
        public static void Crash(string context, Exception ex) => Write($"CRASH {context}: {ex}");

        public static void Info(string message) => Write("INFO " + message);

        private static void Write(string line)
        {
            Debug.WriteLine("[SofaKeys] " + line);
            try
            {
                lock (Gate)
                {
                    string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SofaKeys");
                    Directory.CreateDirectory(folder);
                    string path = Path.Combine(folder, "log.txt");
                    if (File.Exists(path) && new FileInfo(path).Length > MaxBytes) File.Delete(path);
                    File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
                }
            }
            catch
            {
                // Logging must never break the app.
            }
        }
    }
}
