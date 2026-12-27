using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using Microsoft.Win32;

namespace Displicare
{
    [DataContract]
    public class CustomPreset
    {
        [DataMember]
        public string Id { get; set; }

        [DataMember]
        public string Name { get; set; }

        [DataMember]
        public int Brightness { get; set; }

        [DataMember]
        public int ColorTemperature { get; set; }

        [DataMember]
        public double RedGain { get; set; }

        [DataMember]
        public double GreenGain { get; set; }

        [DataMember]
        public double BlueGain { get; set; }

        [DataMember]
        public double Contrast { get; set; }

        [DataMember]
        public double Gamma { get; set; }

        public CustomPreset()
        {
            SetDefaults();
        }

        // DataContract deserialization skips constructors, so fields missing from the JSON (older settings
        // files, hand edits) would otherwise be 0/false: RGB gains of 0.1 after clamping, hardware mode off.
        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            SetDefaults();
        }

        private void SetDefaults()
        {
            Id = Guid.NewGuid().ToString("N");
            Name = "My Preset";
            Brightness = 100;
            ColorTemperature = 6500;
            RedGain = 1.0;
            GreenGain = 1.0;
            BlueGain = 1.0;
            Contrast = 1.0;
            Gamma = 1.0;
        }
    }

    [DataContract]
    public class DisplayProfile
    {
        [DataMember]
        public string DeviceName { get; set; }

        [DataMember]
        public string FriendlyName { get; set; }

        /// <summary>The monitor model (e.g. GBT3214); empty in settings from 2.4.2 and earlier.</summary>
        [DataMember]
        public string MonitorKey { get; set; }

        [DataMember]
        public int Brightness { get; set; }

        [DataMember]
        public int ColorTemperature { get; set; }

        [DataMember]
        public double RedGain { get; set; }

        [DataMember]
        public double GreenGain { get; set; }

        [DataMember]
        public double BlueGain { get; set; }

        [DataMember]
        public double Contrast { get; set; }

        [DataMember]
        public double Gamma { get; set; }

        [DataMember]
        public bool UseHardwareBrightness { get; set; }

        /// <summary>
        /// Nothing is sent to this monitor over DDC/CI: set by the user, or by Displicare for one that kept disconnecting.
        /// </summary>
        [DataMember]
        public bool BrightnessCommandsOff { get; set; }

        /// <summary>The backlight (1-100%) the monitor was left at when its commands were turned off.</summary>
        [DataMember]
        public int BacklightLeftAt { get; set; }

        public DisplayProfile()
        {
            SetDefaults();
        }

        // DataContract deserialization skips constructors, so fields missing from the JSON (older settings
        // files, hand edits) would otherwise be 0/false: RGB gains of 0.1 after clamping, hardware mode off.
        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            SetDefaults();
        }

        private void SetDefaults()
        {
            Brightness = 100;
            ColorTemperature = 6500;
            RedGain = 1.0;
            GreenGain = 1.0;
            BlueGain = 1.0;
            Contrast = 1.0;
            Gamma = 1.0;
            UseHardwareBrightness = true;
            BacklightLeftAt = 100;
        }
    }

    [DataContract]
    public class AppSettings
    {
        public AppSettings()
        {
            SetDefaults();
        }

        // DataContract deserialization skips constructors, so fields missing from the JSON (older settings
        // files, hand edits) would otherwise be 0/false: RGB gains of 0.1 after clamping, hardware mode off.
        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            SetDefaults();
        }

        private void SetDefaults()
        {
            Brightness = 100;
            ColorTemperature = 6500;
            SyncAllMonitors = true;
            ActivePreset = "Balanced";
            StartWithWindows = false;
            StartMinimized = true;
            PinWindow = false;
            RestoreOnExit = false;
            RedGain = 1.0;
            GreenGain = 1.0;
            BlueGain = 1.0;
            Contrast = 1.0;
            Gamma = 1.0;
            SolarSyncEnabled = false;
            SolarColorSyncEnabled = false; // Default: false (only dim brightness, color range is a choice)
            SolarDayBrightness = 100;
            SolarNightBrightness = 35;
            SolarDayKelvin = 6500;
            SolarNightKelvin = 3400;
            UserLatitude = 41.01;
            UserLongitude = 28.97;
            AutoLocation = true;
            DisplayProfiles = new List<DisplayProfile>();
            CustomPresets = new List<CustomPreset>();
            BrightnessHotkeys = false;
            RoomsEnabled = false;
            Rooms = new List<Room>();
            RoomHomeKey = "";
            RoomHomeHotkey = Displicare.Rooms.Hotkey.Default(0);
            RoomAskToKeep = RoomAskNew;
            RoomController = true;
            RoomStreamScreensOff = true;
            RoomStreamIgnore = new List<string>();
            RoomShowOverlay = true;
        }

        public const string RoomAskNew = "new", RoomAskAlways = "always", RoomAskNever = "never";

        /// <summary>
        /// Set once displays switched to software brightness by the 2.3.0-and-earlier DDC/CI startup bug were put back
        /// to hardware brightness (MainWindow.RestoreHardwarePreference).
        /// </summary>
        [DataMember]
        public bool HardwareBrightnessRestored { get; set; }

        /// <summary>Ctrl+Alt+Up / Down change brightness from anywhere. Off by default (other apps may use them).</summary>
        [DataMember]
        public bool BrightnessHotkeys { get; set; }

        /// <summary>
        /// What GdiIcmGammaRange was before Displicare lifted Windows' gamma limit ("absent" or the old number), so
        /// turning it off puts that back. Null when Displicare didn't set it.
        /// </summary>
        [DataMember]
        public string GammaRangeBackup { get; set; }

        /// <summary>Room switching (one display at a time for PCs wired to TVs in other rooms). Off by default.</summary>
        [DataMember]
        public bool RoomsEnabled { get; set; }

        /// <summary>
        /// Rooms as 2.4.x reads them. Since setups, written from <see cref="KnownScreens"/> and <see cref="Setups"/> on every
        /// save (so a downgrade still works) and read only to make setups from on the first start.
        /// </summary>
        [DataMember]
        public List<Room> Rooms { get; set; }

        /// <summary>The monitors room switching has seen. Null until rooms were turned into setups.</summary>
        [DataMember]
        public List<KnownScreen> KnownScreens { get; set; }

        /// <summary>The profiles to switch between: any screens together. Null until rooms were turned into setups.</summary>
        [DataMember]
        public List<Setup> Setups { get; set; }

        /// <summary>Where the home hotkey goes without asking: the way back from anywhere.</summary>
        [DataMember]
        public string SafeSetupId { get; set; }

        /// <summary>Room the home hotkey switches to without asking; empty = the first room. 2.4.x's; see SafeSetupId.</summary>
        [DataMember]
        public string RoomHomeKey { get; set; }

        [DataMember]
        public string RoomHomeHotkey { get; set; }

        /// <summary>
        /// Set once the Ctrl+Alt+digit hotkeys of 2.5.3 and earlier were moved to Ctrl+Alt+Shift+digit
        /// (<see cref="ConfigManager.MoveHotkeysOffAltGr"/>), so one chosen on purpose afterwards is kept.
        /// </summary>
        [DataMember]
        public bool HotkeysOffAltGr { get; set; }

        /// <summary>When to ask "Keep this display layout?": new (until a room's switch was kept once), always or never.</summary>
        [DataMember]
        public string RoomAskToKeep { get; set; }

        /// <summary>Holding View + Menu on an Xbox-style controller opens the room picker.</summary>
        [DataMember]
        public bool RoomController { get; set; }

        /// <summary>While a stream adds a virtual display (Steam Link, Apollo), the physical screens are switched off.</summary>
        [DataMember]
        public bool RoomStreamScreensOff { get; set; }

        /// <summary>
        /// Names (or parts of names) of virtual displays that aren't streams, next to the second-screen apps Displicare
        /// knows: the screens stay on while one of these is connected. Only in settings.json.
        /// </summary>
        [DataMember]
        public List<string> RoomStreamIgnore { get; set; }

        /// <summary>A short note on the new screen after each switch: room, mode, HDR and sound.</summary>
        [DataMember]
        public bool RoomShowOverlay { get; set; }

        [DataMember]
        public bool SolarSyncEnabled { get; set; }

        /// <summary>The sun phase a manual change paused Solar Sync in, so the pause survives a restart. Null when not paused.</summary>
        [DataMember]
        public string SolarPausedInPhase { get; set; }

        /// <summary>When Solar Sync was paused (UTC ticks).</summary>
        [DataMember]
        public long SolarPausedAtTicks { get; set; }

        [DataMember]
        public bool SolarColorSyncEnabled { get; set; }

        [DataMember]
        public int SolarDayBrightness { get; set; }

        [DataMember]
        public int SolarNightBrightness { get; set; }

        [DataMember]
        public int SolarDayKelvin { get; set; }

        [DataMember]
        public int SolarNightKelvin { get; set; }

        [DataMember]
        public double UserLatitude { get; set; }

        [DataMember]
        public double UserLongitude { get; set; }

        [DataMember]
        public bool AutoLocation { get; set; }

        [DataMember]
        public int Brightness { get; set; }

        [DataMember]
        public int ColorTemperature { get; set; }

        [DataMember]
        public bool SyncAllMonitors { get; set; }

        [DataMember]
        public string ActivePreset { get; set; }

        [DataMember]
        public bool StartWithWindows { get; set; }

        [DataMember]
        public bool StartMinimized { get; set; }

        [DataMember]
        public bool PinWindow { get; set; }

        [DataMember]
        public bool RestoreOnExit { get; set; }

        [DataMember]
        public double RedGain { get; set; }

        [DataMember]
        public double GreenGain { get; set; }

        [DataMember]
        public double BlueGain { get; set; }

        [DataMember]
        public double Contrast { get; set; }

        [DataMember]
        public double Gamma { get; set; }

        [DataMember]
        public List<DisplayProfile> DisplayProfiles { get; set; }

        [DataMember]
        public List<CustomPreset> CustomPresets { get; set; }
    }

    public static class ConfigManager
    {
        private const string RunRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppRegistryName = "Displicare";
        private const string LegacyAppRegistryName = "LuminaDisplay";

        internal const int MaxCustomPresets = 100;
        internal const int MaxPresetNameLength = 40;

        private static double Sanitize(double val, double min, double max, double def)
        {
            if (double.IsNaN(val) || double.IsInfinity(val)) return def;
            return Math.Max(min, Math.Min(max, val));
        }

        private static int SanitizeInt(int val, int min, int max, int def)
        {
            if (val < min || val > max) return def;
            return val;
        }

        public static bool IsPortableMode()
        {
            if (App.IsPortableMode) return true;
            try
            {
                string exeDir = AppDomain.CurrentDomain.BaseDirectory;
                if (File.Exists(Path.Combine(exeDir, "portable.dat"))) return true;
                if (File.Exists(Path.Combine(exeDir, "settings.json"))) return true;
            }
            catch { }
            return false;
        }

        public static string GetSettingsFolder()
        {
            return Path.GetDirectoryName(GetConfigPath());
        }

        private static string GetConfigPath()
        {
            if (IsPortableMode())
            {
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");
            }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string dir = Path.Combine(appData, "Displicare");
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string targetPath = Path.Combine(dir, "settings.json");

            // Migration from legacy LuminaDisplay configuration if present
            if (!File.Exists(targetPath))
            {
                try
                {
                    string legacyPath = Path.Combine(appData, "LuminaDisplay", "settings.json");
                    if (File.Exists(legacyPath))
                    {
                        File.Copy(legacyPath, targetPath, false);
                    }
                }
                catch { }
            }

            return targetPath;
        }

        /// <summary>
        /// Whether every { and [ is closed. The serializer reads a file that was cut off as far as it goes and leaves the
        /// rest at defaults, which would drop presets and setups without a word.
        /// </summary>
        internal static bool IsWhole(string json)
        {
            int depth = 0;
            bool inText = false, any = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inText)
                {
                    if (c == '\\') i++;
                    else if (c == '"') inText = false;
                }
                else if (c == '"') inText = true;
                else if (c == '{' || c == '[') { depth++; any = true; }
                else if (c == '}' || c == ']') depth--;
            }
            return any && depth == 0 && !inText;
        }

        /// <summary>
        /// Deserializes settings JSON and clamps every value into range. Returns null if the JSON is unusable.
        /// Kept free of file and registry access so it can be unit tested.
        /// </summary>
        internal static AppSettings Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json) || !IsWhole(json)) return null;

            AppSettings settings;
            try
            {
                using (MemoryStream ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                {
                    DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(AppSettings));
                    settings = ser.ReadObject(ms) as AppSettings;
                }
            }
            catch
            {
                return null;
            }
            if (settings == null) return null;

            settings.Brightness = SanitizeInt(settings.Brightness, 0, 100, 100);
            settings.ColorTemperature = SanitizeInt(settings.ColorTemperature, 2000, 10000, 6500);
            settings.RedGain = Sanitize(settings.RedGain, 0.1, 2.0, 1.0);
            settings.GreenGain = Sanitize(settings.GreenGain, 0.1, 2.0, 1.0);
            settings.BlueGain = Sanitize(settings.BlueGain, 0.1, 2.0, 1.0);
            settings.Contrast = Sanitize(settings.Contrast, 0.5, 1.8, 1.0);
            settings.Gamma = Sanitize(settings.Gamma, 0.5, 2.5, 1.0);

            // Ranges match the Solar Sync sliders so a saved value is never silently clamped by the UI
            settings.SolarDayBrightness = SanitizeInt(settings.SolarDayBrightness, 50, 100, 100);
            settings.SolarNightBrightness = SanitizeInt(settings.SolarNightBrightness, 10, 80, 35);
            settings.SolarDayKelvin = SanitizeInt(settings.SolarDayKelvin, 5000, 7500, 6500);
            settings.SolarNightKelvin = SanitizeInt(settings.SolarNightKelvin, 2500, 4500, 3400);

            settings.UserLatitude = Sanitize(settings.UserLatitude, -90.0, 90.0, 41.01);
            settings.UserLongitude = Sanitize(settings.UserLongitude, -180.0, 180.0, 28.97);

            if (Math.Abs(settings.UserLatitude) < 0.001 && Math.Abs(settings.UserLongitude) < 0.001)
            {
                settings.AutoLocation = true;
                double lat, lon;
                SolarEngine.GetDefaultCoordinates(out lat, out lon);
                settings.UserLatitude = lat;
                settings.UserLongitude = lon;
            }

            if (settings.DisplayProfiles == null)
            {
                settings.DisplayProfiles = new List<DisplayProfile>();
            }
            settings.DisplayProfiles.RemoveAll(p => p == null);
            foreach (var p in settings.DisplayProfiles)
            {
                p.Brightness = SanitizeInt(p.Brightness, 0, 100, 100);
                p.ColorTemperature = SanitizeInt(p.ColorTemperature, 2000, 10000, 6500);
                p.RedGain = Sanitize(p.RedGain, 0.1, 2.0, 1.0);
                p.GreenGain = Sanitize(p.GreenGain, 0.1, 2.0, 1.0);
                p.BlueGain = Sanitize(p.BlueGain, 0.1, 2.0, 1.0);
                p.Contrast = Sanitize(p.Contrast, 0.5, 1.8, 1.0);
                p.Gamma = Sanitize(p.Gamma, 0.5, 2.5, 1.0);
                p.BacklightLeftAt = SanitizeInt(p.BacklightLeftAt, 1, 100, 100);
            }

            if (settings.CustomPresets == null)
            {
                settings.CustomPresets = new List<CustomPreset>();
            }
            settings.CustomPresets.RemoveAll(cp => cp == null);
            if (settings.CustomPresets.Count > MaxCustomPresets)
            {
                // A tampered settings file shouldn't be able to flood the UI and tray menu
                settings.CustomPresets.RemoveRange(MaxCustomPresets, settings.CustomPresets.Count - MaxCustomPresets);
            }
            // Sanitize whatever is kept (previously skipped when the list had to be trimmed)
            foreach (var cp in settings.CustomPresets)
            {
                if (string.IsNullOrWhiteSpace(cp.Id)) cp.Id = Guid.NewGuid().ToString("N");
                if (string.IsNullOrWhiteSpace(cp.Name)) cp.Name = "Custom Preset";
                if (cp.Name.Length > MaxPresetNameLength) cp.Name = cp.Name.Substring(0, MaxPresetNameLength);
                cp.Brightness = SanitizeInt(cp.Brightness, 0, 100, 100);
                cp.ColorTemperature = SanitizeInt(cp.ColorTemperature, 2000, 10000, 6500);
                cp.RedGain = Sanitize(cp.RedGain, 0.1, 2.0, 1.0);
                cp.GreenGain = Sanitize(cp.GreenGain, 0.1, 2.0, 1.0);
                cp.BlueGain = Sanitize(cp.BlueGain, 0.1, 2.0, 1.0);
                cp.Contrast = Sanitize(cp.Contrast, 0.5, 1.8, 1.0);
                cp.Gamma = Sanitize(cp.Gamma, 0.5, 2.5, 1.0);
            }

            SanitizeRooms(settings);
            EnsureSetups(settings);
            MoveHotkeysOffAltGr(settings);
            return settings;
        }

        /// <summary>
        /// Once per settings file: the safe hotkey and every setup hotkey on Ctrl+Alt+digit (the defaults up to 2.5.3) get
        /// Shift. Ctrl+Alt is AltGr, so on Turkish, German and many other keyboards they took &gt; £ # $ } and the like away
        /// from typing. One whose shifted form is already in use stays.
        /// </summary>
        internal static void MoveHotkeysOffAltGr(AppSettings settings)
        {
            if (settings.HotkeysOffAltGr) return;
            settings.HotkeysOffAltGr = true;
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            used.Add(settings.RoomHomeHotkey ?? "");
            foreach (var s in settings.Setups) used.Add(s.Hotkey ?? "");
            settings.RoomHomeHotkey = Rooms.Hotkey.OffAltGr(settings.RoomHomeHotkey, used);
            foreach (var s in settings.Setups) s.Hotkey = Rooms.Hotkey.OffAltGr(s.Hotkey, used);
        }

        /// <summary>
        /// Makes setups from rooms the first time (each room a known screen plus a one-screen setup; the home room the safe
        /// setup), then keeps them valid.
        /// </summary>
        internal static void EnsureSetups(AppSettings settings)
        {
            if (settings.KnownScreens == null || settings.Setups == null)
            {
                List<KnownScreen> screens;
                List<Setup> setups;
                string safe;
                Rooms.SetupMigration.FromRooms(settings.Rooms, settings.RoomHomeKey, out screens, out setups, out safe);
                settings.KnownScreens = screens;
                settings.Setups = setups;
                settings.SafeSetupId = safe;
            }
            settings.SafeSetupId = Rooms.SetupMigration.Sanitize(settings.KnownScreens, settings.Setups, settings.SafeSetupId);
        }

        /// <summary>The room list and home room 2.4.x reads, from the setups.</summary>
        internal static void WriteRoomsForDowngrade(AppSettings settings)
        {
            if (settings.KnownScreens == null || settings.Setups == null) return;
            string home;
            settings.Rooms = Rooms.SetupMigration.ToRooms(settings.KnownScreens, settings.Setups, settings.SafeSetupId, out home);
            settings.RoomHomeKey = home;
        }

        /// <summary>
        /// The saved settings for a screen: by monitor model, then by its name (settings from 2.4.2 and earlier have no
        /// model). The output slot (\\.\DISPLAY1) only counts for old entries without a real name: rooms move screens
        /// between slots, and matching on it gave the Beyond TV the AORUS's brightness and color.
        /// </summary>
        internal static DisplayProfile FindProfile(IList<DisplayProfile> profiles, string monitorKey, string friendlyName, string deviceName)
        {
            if (profiles == null) return null;
            if (!string.IsNullOrEmpty(monitorKey))
                foreach (var p in profiles)
                    if (string.Equals(p.MonitorKey, monitorKey, StringComparison.OrdinalIgnoreCase)) return p;
            if (!IsGenericName(friendlyName))
                foreach (var p in profiles)
                    if (string.IsNullOrEmpty(p.MonitorKey) && string.Equals(p.FriendlyName, friendlyName, StringComparison.OrdinalIgnoreCase)) return p;
            if (!string.IsNullOrEmpty(deviceName))
                foreach (var p in profiles)
                    if (string.IsNullOrEmpty(p.MonitorKey) && IsGenericName(p.FriendlyName)
                        && string.Equals(p.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        /// <summary>Names that don't say which screen it is: "Generic PnP Monitor", "Display 3", none.</summary>
        internal static bool IsGenericName(string name)
        {
            return string.IsNullOrWhiteSpace(name) || name.StartsWith("Generic ", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Display ", StringComparison.OrdinalIgnoreCase);
        }

        internal const int MaxRooms = 32;
        internal const int MaxRoomNameLength = 40;
        /// <summary>Screens a room can turn on next to its own.</summary>
        internal const int MaxAlsoOn = 8;

        private static void SanitizeRooms(AppSettings settings)
        {
            if (settings.RoomAskToKeep != AppSettings.RoomAskNew && settings.RoomAskToKeep != AppSettings.RoomAskAlways
                && settings.RoomAskToKeep != AppSettings.RoomAskNever)
                settings.RoomAskToKeep = AppSettings.RoomAskNew;
            if (settings.RoomStreamIgnore == null) settings.RoomStreamIgnore = new List<string>();
            settings.RoomStreamIgnore.RemoveAll(n => string.IsNullOrWhiteSpace(n) || n.Length > 64);
            if (settings.RoomStreamIgnore.Count > 32) settings.RoomStreamIgnore.RemoveRange(32, settings.RoomStreamIgnore.Count - 32);
            if (settings.RoomHomeKey == null) settings.RoomHomeKey = "";
            if (settings.RoomHomeHotkey == null) settings.RoomHomeHotkey = Rooms.Hotkey.Default(0);
            else if (settings.RoomHomeHotkey.Length > 0) settings.RoomHomeHotkey = Rooms.Hotkey.Normalize(settings.RoomHomeHotkey) ?? "";

            if (settings.Rooms == null) settings.Rooms = new List<Room>();
            settings.Rooms.RemoveAll(r => r == null || string.IsNullOrWhiteSpace(r.Key));
            if (settings.Rooms.Count > MaxRooms) settings.Rooms.RemoveRange(MaxRooms, settings.Rooms.Count - MaxRooms);
            var padTaken = new HashSet<string>();
            foreach (var r in settings.Rooms)
            {
                // Unknown directions are given a new one; a direction two rooms share stays with the first.
                if (r.PadDirection != null && r.PadDirection != "" && Array.IndexOf(Room.PadDirections, r.PadDirection) < 0) r.PadDirection = null;
                if (!string.IsNullOrEmpty(r.PadDirection) && !padTaken.Add(r.PadDirection)) r.PadDirection = "";
                if (string.IsNullOrWhiteSpace(r.Name)) r.Name = string.IsNullOrWhiteSpace(r.DisplayName) ? r.Key : r.DisplayName;
                if (r.Name.Length > MaxRoomNameLength) r.Name = r.Name.Substring(0, MaxRoomNameLength);
                if (r.Width < 0 || r.Width > 16384 || r.Height < 0 || r.Height > 16384 || (r.Width == 0) != (r.Height == 0))
                {
                    r.Width = 0;
                    r.Height = 0;
                }
                r.RefreshHz = SanitizeInt(r.RefreshHz, 0, 1000, 0);
                if (r.Hdr != Room.HdrAuto && r.Hdr != Room.HdrOn && r.Hdr != Room.HdrOff) r.Hdr = Room.HdrAuto;
                if (r.Audio != Room.AudioAuto && r.Audio != Room.AudioKeep && r.Audio != Room.AudioDevice) r.Audio = Room.AudioAuto;
                if (r.Audio == Room.AudioDevice && string.IsNullOrEmpty(r.AudioId) && string.IsNullOrEmpty(r.AudioName)) r.Audio = Room.AudioAuto;
                r.Hotkey = string.IsNullOrEmpty(r.Hotkey) ? "" : (Rooms.Hotkey.Normalize(r.Hotkey) ?? "");
                if (r.Launcher != Room.LaunchNone && r.Launcher != Room.LaunchBigPicture && r.Launcher != Room.LaunchXbox)
                    r.Launcher = r.OpenBigPicture ? Room.LaunchBigPicture : Room.LaunchNone;
                r.OpenBigPicture = r.Launcher == Room.LaunchBigPicture; // so 2.4.0 still opens it after a downgrade
                if (r.KnownModes == null) r.KnownModes = new List<string>();
                r.KnownModes.RemoveAll(m => m == null);
                if (r.KnownModes.Count > 64) r.KnownModes.RemoveRange(64, r.KnownModes.Count - 64);
                if (r.AlsoOn != null)
                {
                    var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    seenKeys.Add(r.Key);
                    r.AlsoOn.RemoveAll(k => string.IsNullOrWhiteSpace(k) || !seenKeys.Add(k));
                    if (r.AlsoOn.Count > MaxAlsoOn) r.AlsoOn.RemoveRange(MaxAlsoOn, r.AlsoOn.Count - MaxAlsoOn);
                }
                if (!Rooms.RoomManager.UsableLayout(r.Layout)) r.Layout = null;
            }
        }

        /// <summary>
        /// The settings file is there but couldn't be used, so this run started with defaults: it is copied aside before
        /// the first save. Up to 2.5.4 that save simply replaced it, and every preset and setup was gone.
        /// </summary>
        private static bool _keepUnreadFile;
        private static string _lastSaveError;

        /// <summary>The file's text, waiting up to half a second for one that is locked (a backup or virus scan at sign-in).</summary>
        internal static string ReadPatiently(string path)
        {
            for (int attempt = 1; ; attempt++)
            {
                try { return File.ReadAllText(path, Encoding.UTF8); }
                catch (Exception ex)
                {
                    if (attempt >= 6 || !(ex is IOException || ex is UnauthorizedAccessException)) throw;
                    System.Threading.Thread.Sleep(100);
                }
            }
        }

        /// <summary>Copies a settings file that couldn't be used to settings.unreadable-(date).json next to it. Throws if it can't.</summary>
        internal static string KeepUnreadable(string path, DateTime now)
        {
            string copy = Path.Combine(Path.GetDirectoryName(path), "settings.unreadable-" + now.ToString("yyyyMMdd-HHmmss") + ".json");
            File.Copy(path, copy, true);
            return copy;
        }

        public static AppSettings Load()
        {
            try
            {
                string path = GetConfigPath();
                if (File.Exists(path))
                {
                    _keepUnreadFile = true;
                    AppSettings settings = Parse(ReadPatiently(path));
                    if (settings != null)
                    {
                        _keepUnreadFile = false;
                        settings.StartWithWindows = IsRunOnStartupEnabled();
                        return settings;
                    }
                    App.Log("Settings: " + path + " is damaged; starting with defaults");
                }
            }
            catch (Exception ex) { App.Log("Settings: couldn't be read, starting with defaults (" + ex.Message + ")"); }

            AppSettings def = new AppSettings();
            EnsureSetups(def);
            def.HotkeysOffAltGr = true; // new settings start on the Shift hotkeys: nothing to move later
            def.StartWithWindows = IsRunOnStartupEnabled();
            return def;
        }

        public static void Save(AppSettings settings)
        {
            try
            {
                string path = GetConfigPath();
                string tmpPath = path + ".tmp";
                if (_keepUnreadFile)
                {
                    // Not saved while this fails: the old settings are worth more than this run's
                    if (File.Exists(path)) App.Log("Settings: the unreadable file is kept as " + KeepUnreadable(path, DateTime.Now));
                    _keepUnreadFile = false;
                }
                WriteRoomsForDowngrade(settings);

                using (MemoryStream ms = new MemoryStream())
                {
                    DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(AppSettings));
                    ser.WriteObject(ms, settings);
                    string json = Encoding.UTF8.GetString(ms.ToArray());
                    File.WriteAllText(tmpPath, json, Encoding.UTF8);
                }

                // Atomic file replace/move to guard against power-off or crash corruption
                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tmpPath, path, null);
                    }
                    catch
                    {
                        File.Copy(tmpPath, path, true);
                        File.Delete(tmpPath);
                    }
                }
                else
                {
                    File.Move(tmpPath, path);
                }

                bool currentRun = IsRunOnStartupEnabled();
                if (currentRun != settings.StartWithWindows)
                {
                    SetRunOnStartup(settings.StartWithWindows, settings.StartMinimized);
                }
                _lastSaveError = null;
            }
            catch (Exception ex)
            {
                if (ex.Message != _lastSaveError) App.Log("Settings: couldn't be saved (" + ex.Message + ")"); // once, not on every change
                _lastSaveError = ex.Message;
            }
        }

        /// <summary>
        /// Whether Windows starts this copy. Another copy's entry doesn't count: up to 2.5.4 a portable copy took the
        /// installed one's for its own, and turning it off there stopped the installed one from starting.
        /// </summary>
        public static bool IsRunOnStartupEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue(AppRegistryName);
                        if (val != null) return RunEntryStarts(val as string, System.Reflection.Assembly.GetExecutingAssembly().Location);
                        // Check legacy name
                        object legacyVal = key.GetValue(LegacyAppRegistryName);
                        return legacyVal != null;
                    }
                }
            }
            catch { }
            return false;
        }

        /// <summary>Whether a Windows startup entry starts this exe, not another copy (installed or portable).</summary>
        internal static bool RunEntryStarts(string entry, string exePath)
        {
            return !string.IsNullOrEmpty(entry) && !string.IsNullOrEmpty(exePath)
                && entry.IndexOf(exePath, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// For the uninstaller: the app's own toggle writes the entry, so the installer doesn't know about it, and an entry
        /// for a deleted exe would stay in Windows' startup list.
        /// </summary>
        public static void RemoveRunEntryForThisExe()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, true))
                {
                    if (key != null && RunEntryStarts(key.GetValue(AppRegistryName) as string, System.Reflection.Assembly.GetExecutingAssembly().Location))
                    {
                        key.DeleteValue(AppRegistryName, false);
                    }
                }
            }
            catch { }
        }

        public static void SetRunOnStartup(bool enable, bool startMinimized)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, true))
                {
                    if (key != null)
                    {
                        // Clean up legacy key regardless
                        try { key.DeleteValue(LegacyAppRegistryName, false); } catch { }

                        if (enable)
                        {
                            string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                            string extraArg = IsPortableMode() ? " --portable" : "";
                            string minArg = startMinimized ? " --minimized" : "";
                            key.SetValue(AppRegistryName, "\"" + exePath + "\"" + minArg + extraArg);
                        }
                        else
                        {
                            // Only its own entry (see IsRunOnStartupEnabled)
                            if (RunEntryStarts(key.GetValue(AppRegistryName) as string, System.Reflection.Assembly.GetExecutingAssembly().Location))
                                key.DeleteValue(AppRegistryName, false);
                        }
                    }
                }
            }
            catch { }
        }
    }
}
