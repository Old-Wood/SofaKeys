using System;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;

namespace SofaKeys.Settings
{
    /// <summary>
    /// Loads and saves settings as JSON in %LOCALAPPDATA%\SofaKeys.
    /// Under MSIX this path is redirected into the app's private package folder automatically.
    /// Only settings are stored. Nothing the user types is ever written anywhere.
    /// </summary>
    internal sealed class SettingsStore
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };

        private readonly string _path;
        private readonly DispatcherTimer _saveTimer;

        public AppSettings Settings { get; }

        /// <summary>Test mode "Back to basic": nothing is written to the settings file while this is on.</summary>
        public bool SavingSuspended { get; set; }

        /// <param name="folder">Where settings.json lives. Null = the normal folder; test mode's fresh install passes its sandbox folder.</param>
        public SettingsStore(string? folder = null)
        {
            folder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SofaKeys");
            Directory.CreateDirectory(folder);
            _path = Path.Combine(folder, "settings.json");
            Settings = Load();

            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
            Settings.PropertyChanged += OnSettingChanged;
            foreach (var h in Settings.Hotkeys) h.PropertyChanged += HotkeyChanged;
        }

        private void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(AppSettings.Hotkeys) || e.PropertyName == nameof(AppSettings.ResetToDefaults))
                foreach (var h in Settings.Hotkeys) { h.PropertyChanged -= HotkeyChanged; h.PropertyChanged += HotkeyChanged; }
            ScheduleSave();
        }

        private void HotkeyChanged(object? sender, PropertyChangedEventArgs e) => ScheduleSave();

        public void ScheduleSave()
        {
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private AppSettings Load()
        {
            try
            {
                if (File.Exists(_path))
                {
                    var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Options);
                    if (loaded != null)
                    {
                        while (loaded.Hotkeys.Count < 4) loaded.Hotkeys.Add(AppSettings.DefaultHotkeys()[loaded.Hotkeys.Count]);
                        if (loaded.Hotkeys.Count > 4) loaded.Hotkeys.RemoveRange(4, loaded.Hotkeys.Count - 4);
                        if (loaded.PlacementVersion < AppSettings.CurrentPlacementVersion)
                        {
                            // Default sizes changed: forget the old remembered size once and start at Medium.
                            loaded.WindowLeft = loaded.WindowTop = loaded.WindowWidth = loaded.WindowHeight = null;
                            loaded.ScreenSignature = null;
                            loaded.QuickSize = QuickSize.Medium;
                            loaded.PlacementVersion = AppSettings.CurrentPlacementVersion;
                        }
                        return loaded;
                    }
                }
            }
            catch
            {
                // Corrupt or unreadable file: fall back to defaults rather than crash.
            }
            return new AppSettings { PlacementVersion = AppSettings.CurrentPlacementVersion };
        }

        public void SaveNow()
        {
            if (SavingSuspended) return;
            try
            {
                string tmp = _path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(Settings, Options));
                File.Move(tmp, _path, overwrite: true);
            }
            catch
            {
                // Best effort. A failed save must never interrupt typing.
            }
        }
    }
}
