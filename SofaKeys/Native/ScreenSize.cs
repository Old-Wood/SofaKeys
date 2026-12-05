using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SofaKeys.Native
{
    /// <summary>
    /// Physical width of the main screen, read from the monitor's own EDID (what the screen reports about itself).
    /// Used to pick a sensible first size: a 13" laptop needs a bigger share of the screen than a TV.
    /// Read-only and local; returns null whenever the screen doesn't say (some TVs, adapters and remote sessions).
    /// </summary>
    internal static class ScreenSize
    {
        private static double? _cached;
        private static bool _done;

        /// <summary>Main screen width in centimetres, or null if unknown.</summary>
        public static double? PrimaryWidthCm()
        {
            if (_done) return _cached;
            _done = true;
            try
            {
                string? device = System.Windows.Forms.Screen.PrimaryScreen?.DeviceName; // e.g. \\.\DISPLAY1
                if (device == null) return null;

                var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
                if (!EnumDisplayDevices(device, 0, ref dd, 0)) return null;

                // DeviceID looks like MONITOR\HPN3577\{4d36e96e-e325-11ce-bfc1-08002be10318}\0001
                var parts = dd.DeviceID.Split('\\');
                if (parts.Length < 4) return null;
                string model = parts[1], driver = parts[2] + "\\" + parts[3];

                using var models = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\DISPLAY\" + model);
                if (models == null) return null;
                foreach (string instance in models.GetSubKeyNames())
                {
                    using var key = models.OpenSubKey(instance);
                    if (!string.Equals(key?.GetValue("Driver") as string, driver, StringComparison.OrdinalIgnoreCase)) continue;
                    using var parms = key!.OpenSubKey("Device Parameters");
                    if (parms?.GetValue("EDID") is byte[] edid && edid.Length >= 69)
                    {
                        _cached = WidthCmFromEdid(edid);
                        Services.Log.Info($"Main screen width: {(_cached is double cm ? cm.ToString("0.0") + " cm" : "unknown")}");
                        return _cached;
                    }
                }
            }
            catch (Exception ex)
            {
                Services.Log.Error("Screen size", ex);
            }
            return null;
        }

        private static double? WidthCmFromEdid(byte[] edid)
        {
            // First detailed timing block (byte 54): image width in mm, 12 bits.
            int mm = edid[66] | ((edid[68] & 0xF0) << 4);
            if (mm < 100 || mm > 3000) mm = edid[21] * 10; // fall back to the rough size in whole cm
            return mm is >= 100 and <= 3000 ? mm / 10.0 : null;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);
    }
}
