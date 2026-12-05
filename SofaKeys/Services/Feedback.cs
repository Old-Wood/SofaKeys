using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using SofaKeys.Settings;

namespace SofaKeys.Services
{
    internal enum FeedbackKind { Problem, Feature, Feedback }

    /// <summary>
    /// Feedback by email. The app never sends anything: it opens the user's mail app with the message filled in
    /// (or copies it), and the user decides whether to send. Optional app and device details never include anything
    /// typed, words, window titles, app names, file paths, the user name or the PC name.
    /// </summary>
    internal static class Feedback
    {
        public const string Address = "jstudiosupport@gmail.com";
        /// <summary>The mailto body is kept under this; details lines drop from the bottom to fit. Copy always has everything.</summary>
        public const int MailtoBodyLimit = 1500;

        public static string Title(FeedbackKind kind) => kind switch
        {
            FeedbackKind.Problem => "Report a problem",
            FeedbackKind.Feature => "Request a feature",
            _ => "Give feedback"
        };

        public static string Subject(FeedbackKind kind) => kind switch
        {
            FeedbackKind.Problem => $"Sofa Keyboard: problem report ({Version()})",
            FeedbackKind.Feature => $"Sofa Keyboard: feature request ({Version()})",
            _ => $"Sofa Keyboard: feedback ({Version()})"
        };

        private static string Prompts(FeedbackKind kind)
        {
            string[] prompts = kind switch
            {
                FeedbackKind.Problem => new[] { "What happened?", "What did you expect to happen?", "Which app were you typing into?" },
                FeedbackKind.Feature => new[] { "What would you like Sofa Keyboard to do?", "What would it help you with?" },
                _ => Array.Empty<string>()
            };
            var sb = new StringBuilder();
            foreach (var p in prompts) sb.Append(p).Append("\r\n\r\n\r\n");
            if (prompts.Length == 0) sb.Append("\r\n\r\n");
            return sb.ToString();
        }

        /// <summary>The body: prompts, then the details block if wanted. Lines dropped from the bottom of the block if <paramref name="limit"/> is given.</summary>
        public static string Body(FeedbackKind kind, IReadOnlyList<string>? details, int? limit = null)
        {
            string prompts = Prompts(kind);
            if (details == null || details.Count == 0) return prompts;
            var lines = new List<string>(details);
            string Make() => prompts + "--- Sofa Keyboard details (you can delete this) ---\r\n" + string.Join("\r\n", lines) + "\r\n---\r\n";
            string body = Make();
            if (limit is int max)
            {
                // Drop from the bottom, but always keep Version, Windows and Last crash.
                for (int i = lines.Count - 1; body.Length > max && i >= 0; i--)
                {
                    if (lines[i].StartsWith("Version:") || lines[i].StartsWith("Windows:") || lines[i].StartsWith("Last crash:")) continue;
                    lines.RemoveAt(i);
                    body = Make();
                }
            }
            return body;
        }

        public static string MailtoLink(FeedbackKind kind, IReadOnlyList<string>? details) =>
            $"mailto:{Address}?subject={Uri.EscapeDataString(Subject(kind))}&body={Uri.EscapeDataString(Body(kind, details, MailtoBodyLimit))}";

        public static string CopyText(FeedbackKind kind, IReadOnlyList<string>? details) =>
            $"To: {Address}\r\nSubject: {Subject(kind)}\r\n\r\n{Body(kind, details)}";

        /// <summary>Opens the user's mail app. False if Windows has nothing for mailto links.</summary>
        public static bool OpenEmail(FeedbackKind kind, IReadOnlyList<string>? details)
        {
            try
            {
                Process.Start(new ProcessStartInfo(MailtoLink(kind, details)) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Feedback email", ex);
                return false;
            }
        }

        // ============================================================ Details

        /// <summary>The details block, one line each. Only settings states and names, never anything typed.</summary>
        public static List<string> Details(AppSettings s)
        {
            var lines = new List<string>();
            string kind = Native.NativeMethods.HasPackageIdentity() ? "Store" : UpdateService.IsVelopackInstall ? "GitHub" : "dev";
            string test = TestMode.Fresh || TestMode.SimulateFree ? " (test mode)" : "";
            lines.Add($"Version: {Version()} ({kind}){test}");
            lines.Add("Windows: " + WindowsLine());
            lines.Add("Screens: " + ScreensLine());

            var extras = new List<string>();
            if (s.ShowCtrl) extras.Add("Ctrl");
            if (s.ShowAlt) extras.Add("Alt");
            if (s.ShowWin) extras.Add("Win");
            if (s.ShowDelete) extras.Add("Delete");
            if (s.ShowBackslash) extras.Add("\\");
            if (s.ShowBacktick) extras.Add("`");
            if (s.ShowAccentKey) extras.Add("Accent Key");
            lines.Add($"Layout: {s.Layout}, number pad {(s.ShowNumpad ? "on" : "off")}, extra keys: {(extras.Count > 0 ? string.Join(", ", extras) : "none")}");

            string pro = ProService.Owned ? (ProService.SimulateFree ? " (Pro, simulating free)" : " (Pro)") : "";
            string size = s.TextScale < 0.95 ? "small" : s.TextScale > 1.05 ? "large" : "medium";
            lines.Add($"Theme: {ThemeName(s.Theme)}{pro}, text size {size}");

            var on = new List<string>();
            var off = new List<string>();
            void State(string name, bool value) => (value ? on : off).Add(name);
            State("Keep on top", s.KeepOnTop);
            State("Auto-open", s.AutoOpen);
            State("Bubble", s.ShowBubble);
            State("Start with Windows", s.StartWithWindows);
            State("Suggest next words", s.Autocorrect);
            State("Fix spelling", s.FixSpelling);
            if (s.AccentsEnabled) on.Add($"Accents ({Input.Accents.Summary(s.AccentSets ?? new List<string> { "common" })})");
            else off.Add("Accents");
            State("Transparency", s.Transparency > 0.001 || s.FadeWhenIdle);
            State("Click sound", s.ClickSound);
            State("Key repeat", s.RepeatKeys);
            lines.Add("On: " + (on.Count > 0 ? string.Join(", ", on) : "none"));
            lines.Add("Off: " + (off.Count > 0 ? string.Join(", ", off) : "none"));

            int set = s.Hotkeys.Count(h => h.Keys.Count > 0);
            lines.Add(s.HotkeysEnabled ? $"Hotkeys set: {set} of {s.Hotkeys.Count}" : "Hotkeys: off");

            var crash = LastCrash();
            lines.Add("Last crash: " + (crash == null ? "None" : $"{crash.Value.When:d MMM HH:mm}, {crash.Value.Type}{(crash.Value.Method.Length > 0 ? " in " + crash.Value.Method : "")}"));
            int? ms = WordPackLoadMs();
            lines.Add("Word pack: " + (ms is int t ? $"loaded in {t} ms" : "not loaded"));
            return lines;
        }

        public static string Version()
        {
            try
            {
                if (Native.NativeMethods.HasPackageIdentity())
                {
                    var v = global::Windows.ApplicationModel.Package.Current.Id.Version;
                    return $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
                }
            }
            catch { }
            return System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "";
        }

        private static string ThemeName(ThemeChoice t) => t switch
        {
            ThemeChoice.Light => "Light",
            ThemeChoice.Dark => "Dark",
            ThemeChoice.System => "Match Windows",
            ThemeChoice.Aluminium => "Aluminium",
            ThemeChoice.Graphite => "Graphite",
            ThemeChoice.ProAuto => "Metallic (match Windows)",
            ThemeChoice.RetroLight => "Oatmeal",
            ThemeChoice.RetroDark => "Mocha",
            ThemeChoice.RetroAuto => "Retro (match Windows)",
            ThemeChoice.HiFiDark => "Vintage hi-fi",
            _ => t.ToString()
        };

        /// <summary>"11 Pro 24H2, build 26100.2314, English (United Kingdom)".</summary>
        private static string WindowsLine()
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                string product = key?.GetValue("ProductName") as string ?? "Windows";
                string display = key?.GetValue("DisplayVersion") as string ?? "";
                string build = key?.GetValue("CurrentBuild") as string ?? Environment.OSVersion.Version.Build.ToString();
                int ubr = key?.GetValue("UBR") is int u ? u : 0;
                // The registry still says Windows 10 on Windows 11.
                if (int.TryParse(build, out int b) && b >= 22000) product = product.Replace("Windows 10", "Windows 11");
                string version = product.StartsWith("Windows ") ? product.Substring("Windows ".Length) : product;
                return $"{version} {display}".Trim() + $", build {build}.{ubr}, {CultureInfo.CurrentUICulture.EnglishName}";
            }
            catch
            {
                return Environment.OSVersion.VersionString;
            }
        }

        /// <summary>"2 (3840x2160 at 150%, 1920x1080 at 100%)".</summary>
        private static string ScreensLine()
        {
            try
            {
                var screens = System.Windows.Forms.Screen.AllScreens;
                var parts = screens.Select(sc =>
                {
                    var b = sc.Bounds;
                    var centre = new POINT { X = b.Left + b.Width / 2, Y = b.Top + b.Height / 2 };
                    IntPtr mon = MonitorFromPoint(centre, 2);
                    int scale = GetDpiForMonitor(mon, 0, out uint dpiX, out _) == 0 ? (int)Math.Round(dpiX / 96.0 * 100) : 100;
                    return $"{b.Width}x{b.Height} at {scale}%";
                });
                return $"{screens.Length} ({string.Join(", ", parts)})";
            }
            catch
            {
                return "unknown";
            }
        }

        // ============================================================ Crash log

        internal readonly record struct CrashInfo(DateTime When, string Stamp, string Type, string Method);

        private static string RealLogFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SofaKeys");

        private static string[] ReadLog()
        {
            try
            {
                string path = Path.Combine(RealLogFolder, "log.txt");
                return File.Exists(path) ? File.ReadAllLines(path) : Array.Empty<string>();
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        /// <summary>
        /// The newest crash in the local log: time, exception type and the first method in Sofa Keyboard's own code.
        /// No message text, paths or stack trace (they can hold the user name).
        /// </summary>
        public static CrashInfo? LastCrash()
        {
            var lines = ReadLog();
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                string line = lines[i];
                int at = line.IndexOf(" CRASH ", StringComparison.Ordinal);
                if (at != 19 || line.Length < 19) continue; // "yyyy-MM-dd HH:mm:ss CRASH context: exception"
                string stamp = line.Substring(0, 19);
                if (!DateTime.TryParseExact(stamp, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)) continue;

                // Exception type: the first "Something.SomethingException" after the context.
                var typeMatch = Regex.Match(line, @"([A-Za-z_][\w]*\.)*([A-Za-z_]\w*(Exception|Error))\b");
                string type = typeMatch.Success ? typeMatch.Groups[2].Value : "Unknown error";

                // First "at SofaKeys.X.Y.Method(" line below it.
                string method = "";
                for (int j = i + 1; j < lines.Length && j < i + 60; j++)
                {
                    if (Regex.IsMatch(lines[j], @"^\d{4}-\d{2}-\d{2} ")) break; // next log entry
                    var m = Regex.Match(lines[j], @"^\s*at SofaKeys\.([\w\.`<>]+)\(");
                    if (!m.Success) continue;
                    var parts = m.Groups[1].Value.Split('.');
                    method = parts.Length >= 2 ? parts[^2] + "." + parts[^1] : parts[^1];
                    break;
                }
                return new CrashInfo(when, stamp, type, method);
            }
            return null;
        }

        /// <summary>The word pack's load time from the log, or null if it hasn't loaded.</summary>
        private static int? WordPackLoadMs()
        {
            if (!Input.WordList.Ready) return null;
            var lines = ReadLog();
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                var m = Regex.Match(lines[i], @"Word pack loaded:.* in (\d+) ms");
                if (m.Success && int.TryParse(m.Groups[1].Value, out int ms)) return ms;
            }
            return null;
        }

        /// <summary>
        /// Opens the folder holding the log in File Explorer. Explorer can't see the app's redirected folder, so a packaged
        /// app opens its real one under Packages (unless the plain folder from Visual Studio runs exists, which the app uses directly).
        /// </summary>
        public static void OpenLogFolder()
        {
            try
            {
                string folder = RealLogFolder;
                if (Native.NativeMethods.HasPackageIdentity())
                {
                    // Inside the package the plain path always "exists" (it's redirected), so check the package's own copy.
                    string family = global::Windows.ApplicationModel.Package.Current.Id.FamilyName;
                    string packaged = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "Packages", family, "LocalCache", "Local", "SofaKeys");
                    if (Directory.Exists(packaged)) folder = packaged;
                }
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log.Error("Open log folder", ex);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
    }
}
