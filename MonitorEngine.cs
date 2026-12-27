using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Displicare
{
    public class DisplayInfo
    {
        public DisplayInfo()
        {
            UserBrightness = 100;
            BacklightLeftAt = 100;
            ColorTemperature = 6500;
            RedGain = 1.0;
            GreenGain = 1.0;
            BlueGain = 1.0;
            Contrast = 1.0;
            Gamma = 1.0;
            UseHardwareBrightness = true;
        }

        public string DeviceName { get; set; }        // e.g. \\.\DISPLAY1
        public string FriendlyName { get; set; }      // e.g. AORUS FO32U2
        public string DeviceString { get; set; }      // e.g. NVIDIA GeForce RTX 5080
        /// <summary>
        /// The monitor model, e.g. GBT3214: which screen this is. DeviceName is only the output slot, which another screen
        /// takes over when rooms switch (the Beyond TV gets \\.\DISPLAY1 when the AORUS on it goes off).
        /// </summary>
        public string MonitorKey { get; set; }
        public bool IsPrimary { get; set; }
        public int ResolutionWidth { get; set; }
        public int ResolutionHeight { get; set; }
        public int BoundsX { get; set; }
        public int BoundsY { get; set; }
        public int BoundsWidth { get; set; }
        public int BoundsHeight { get; set; }
        public IntPtr HMonitor { get; set; }
        public bool SupportsDdcCi { get; set; }
        public uint MinBrightness { get; set; }
        public uint MaxBrightness { get; set; }
        public uint CurrentBrightness { get; set; }

        public int UserBrightness { get; set; }
        public int ColorTemperature { get; set; } // Kelvin
        public double RedGain { get; set; }
        public double GreenGain { get; set; }
        public double BlueGain { get; set; }
        public double Contrast { get; set; }
        public double Gamma { get; set; }
        public bool UseHardwareBrightness { get; set; }

        public ushort[] OriginalRamp { get; set; }

        // Last ramp written by ApplyColorAndGamma; the watchdog compares against it instead of recomputing & rewriting
        public ushort[] LastAppliedRamp { get; set; }

        // Windows HDR state, for the cards and the hardware test report. Everything still goes through the gamma ramp.
        public bool IsHdr { get; set; }

        public bool UsesSoftwareBrightness { get { return !SupportsDdcCi || !UseHardwareBrightness; } }

        // It has answered DDC/CI before but missed the last read: still treated as DDC/CI while RetryDdc asks again
        public bool DdcUnconfirmed { get; set; }

        // It connected just now: asked for its brightness only after a few seconds, not in the middle of its handshake
        public bool JustArrived { get; set; }
        public DateTime ArrivedUtc { get; set; }

        /// <summary>
        /// Connected just now and not asked yet, so it isn't known whether its backlight can dim it. Until then it isn't
        /// dimmed in software: that would come on top of a backlight that is probably low already.
        /// </summary>
        public bool AwaitingDdc { get; set; }

        // Neither saved settings nor a reading yet, so UserBrightness is only the default: take the monitor's own later
        public bool BrightnessUnknown { get; set; }

        /// <summary>Nothing is sent to this monitor over DDC/CI, not even a question (MonitorEngine.SetDdcOff).</summary>
        public bool DdcOff { get; set; }

        /// <summary>The backlight a monitor with <see cref="DdcOff"/> was left at, 0-100%.</summary>
        public int BacklightLeftAt { get; set; }

        /// <summary>
        /// The brightness for the software dimmer. A monitor whose commands were stopped keeps the backlight it had, so only
        /// the rest is dimmed: 35% on a backlight left at 36% is almost nothing, not 35% of 36%.
        /// </summary>
        public int SoftwareBrightness
        {
            get
            {
                if (DdcOff) return MonitorEngine.SoftwareShare(UserBrightness, BacklightLeftAt);
                return AwaitingDdc && UseHardwareBrightness ? 100 : UserBrightness;
            }
        }
    }

    public class ColorPreset
    {
        public string Name { get; set; }
        public string Icon { get; set; }
        public string Description { get; set; }
        public int ColorTemp { get; set; }
        public double RedGain { get; set; }
        public double GreenGain { get; set; }
        public double BlueGain { get; set; }
        public double Contrast { get; set; }
        public double Gamma { get; set; }
    }

    public class MonitorEngine : IDisposable
    {
        #region Win32 API Definitions

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumDelegate lpfnEnum, IntPtr dwData);
        private delegate bool MonitorEnumDelegate(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int left, top, right, bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szPhysicalMonitorDescription;
        }

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

        [DllImport("dxva2.dll", SetLastError = true)]
        private static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        [DllImport("gdi32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr CreateDC(string lpszDriver, string lpszDevice, string lpszOutput, IntPtr lpInitData);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool GetDeviceGammaRamp(IntPtr hdc, [Out] ushort[] lpRamp);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool SetDeviceGammaRamp(IntPtr hdc, [In] ushort[] lpRamp);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

        #endregion

        private readonly List<DisplayInfo> _displays;
        private readonly object _displaysLock = new object();

        public List<DisplayInfo> Displays
        {
            get
            {
                lock (_displaysLock)
                {
                    return new List<DisplayInfo>(_displays);
                }
            }
        }

        // Reusable Gamma Ramp buffer to eliminate memory allocations and GC churn
        private readonly object _gammaRampLock = new object();
        private readonly ushort[] _gammaBuffer = new ushort[768];
        private readonly ushort[] _readBackBuffer = new ushort[768];

        // Drivers with 10/12-bit LUTs return slightly quantized values on read-back
        private const int RampCompareTolerance = 256;

        // Hardware I2C auxiliary bus synchronization lock (prevents bus collisions across threads)
        private static readonly object _i2cBusLock = new object();

        // DDC/CI I2C Throttle Queue
        private readonly object _ddcSyncLock = new object();
        private readonly Dictionary<string, int> _pendingBrightness = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private bool _ddcWorkerActive = false;
        private volatile bool _disposed = false;
        private volatile int _refreshGeneration;

        // Monitors that get no DDC/CI at all, with the backlight each was left at
        private readonly List<QuietMonitor> _ddcOff = new List<QuietMonitor>();

        /// <param name="ddcOff">Monitors to send nothing to, with the backlight each was left at.</param>
        internal MonitorEngine(IEnumerable<QuietMonitor> ddcOff)
        {
            _verifyTimer = new Timer(VerifyBacklights, null, Timeout.Infinite, Timeout.Infinite);
            _rampSaveTimer = new Timer(SavePendingRampStates, null, Timeout.Infinite, Timeout.Infinite);
            if (ddcOff != null) _ddcOff.AddRange(ddcOff);
            _displays = new List<DisplayInfo>();
            RefreshDisplays();
            RemoveOldRampStates();
        }

        private static bool TryFindExistingByFriendly(Dictionary<string, DisplayInfo> map, string friendly, out DisplayInfo match)
        {
            match = null;
            if (string.IsNullOrEmpty(friendly) || map == null) return false;
            foreach (var kvp in map)
            {
                if (string.Equals(kvp.Value.FriendlyName, friendly, StringComparison.OrdinalIgnoreCase))
                {
                    match = kvp.Value;
                    return true;
                }
            }
            return false;
        }

        public void RefreshDisplays()
        {
            var newDisplays = new List<DisplayInfo>();

            // Snapshot existing displays to preserve user calibration & original ramps across re-enumerations
            var oldMap = new Dictionary<string, DisplayInfo>(StringComparer.OrdinalIgnoreCase);
            lock (_displaysLock)
            {
                foreach (var old in _displays)
                {
                    // By monitor first: an output slot can change hands when rooms switch screens
                    string key = !string.IsNullOrEmpty(old.MonitorKey) ? old.MonitorKey : old.DeviceName;
                    if (!string.IsNullOrEmpty(key))
                    {
                        oldMap[key] = old;
                    }
                }
            }

            // The screens' own names from their EDID ("Beyond TV" rather than "Generic PnP Monitor"), by output
            var edidNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var a in Rooms.DisplayTopology.GetActiveDisplays())
                    if (a.GdiName != null && a.Identity != null && !string.IsNullOrWhiteSpace(a.Identity.FriendlyName))
                        edidNames[a.GdiName] = a.Identity.FriendlyName.Trim();
            }
            catch (Exception ex) { App.Log("Couldn't read the screens' names: " + ex.Message); }

            // Step 1: Collect all active monitor handles and their GDI device names
            var hMonMap = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);
            var hMonRects = new Dictionary<string, RECT>(StringComparer.OrdinalIgnoreCase);

            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr data) =>
            {
                MONITORINFOEX mi = new MONITORINFOEX();
                mi.cbSize = Marshal.SizeOf(mi);
                if (GetMonitorInfo(hMon, ref mi))
                {
                    string dev = mi.szDevice;
                    hMonMap[dev] = hMon;
                    hMonRects[dev] = mi.rcMonitor;
                }
                return true;
            }, IntPtr.Zero);

            var usedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var claimed = new HashSet<DisplayInfo>();

            // Step 2: Enumerate Display Devices to get friendly names
            DISPLAY_DEVICE d = new DISPLAY_DEVICE();
            d.cb = Marshal.SizeOf(d);
            uint devNum = 0;

            while (EnumDisplayDevices(null, devNum, ref d, 0))
            {
                // Attached to the desktop, and not a virtual display (a stream's screen: the device shows it with its own brightness)
                if ((d.StateFlags & 1) != 0 && !IsVirtualAdapter(d.DeviceID))
                {
                    string devName = d.DeviceName;
                    string friendlyName = "Display " + (devNum + 1);

                    // An output lists every monitor that was ever on it; the one showing the picture is the active one.
                    // Taking the first named the Beyond TV "AORUS FO32U2" after a room switch moved it onto the AORUS's output.
                    string monitorKey = null;
                    DISPLAY_DEVICE first = new DISPLAY_DEVICE(), active = new DISPLAY_DEVICE();
                    bool haveFirst = false, haveActive = false;
                    for (uint m = 0; m < 16; m++)
                    {
                        DISPLAY_DEVICE mon = new DISPLAY_DEVICE();
                        mon.cb = Marshal.SizeOf(mon);
                        if (!EnumDisplayDevices(devName, m, ref mon, 0)) break;
                        if (!haveFirst) { first = mon; haveFirst = true; }
                        if ((mon.StateFlags & 1) != 0) { active = mon; haveActive = true; break; } // DISPLAY_DEVICE_ACTIVE
                    }
                    if (haveActive || haveFirst)
                    {
                        var mon = haveActive ? active : first;
                        if (!string.IsNullOrWhiteSpace(mon.DeviceString)) friendlyName = mon.DeviceString.Trim();
                        monitorKey = MonitorKeyFromId(mon.DeviceID);
                    }
                    string edidName;
                    if (edidNames.TryGetValue(devName, out edidName)) friendlyName = edidName;

                    // Two monitors of the same model would be one screen: the second gets a key of its own
                    monitorKey = UniqueMonitorKey(monitorKey, usedKeys);
                    if (monitorKey != null) usedKeys.Add(monitorKey);

                    bool isPrimary = (d.StateFlags & 4) != 0;

                    DisplayInfo existing = null;
                    bool hasExisting = (monitorKey != null && oldMap.TryGetValue(monitorKey, out existing)) ||
                                       (monitorKey == null && oldMap.TryGetValue(devName, out existing)) ||
                                       (!string.IsNullOrEmpty(friendlyName) && TryFindExistingByFriendly(oldMap, friendlyName, out existing));
                    // One screen's settings and ramps go to one screen only: found by name, a second monitor of the same
                    // model would otherwise share the first one's, down to the same ramp arrays
                    if (hasExisting && existing != null && !claimed.Add(existing))
                    {
                        hasExisting = false;
                        existing = null;
                    }

                    var disp = new DisplayInfo();
                    disp.DeviceName = devName;
                    disp.MonitorKey = monitorKey;
                    disp.FriendlyName = friendlyName;
                    disp.DeviceString = d.DeviceString;
                    disp.IsPrimary = isPrimary;

                    string ddcKey = DdcKey(disp);
                    ApplyDdcOff(disp);
                    DisplayInfo sameScreen;
                    disp.ArrivedUtc = oldMap.Count == 0 ? DateTime.MinValue // the first read, at startup
                        : oldMap.TryGetValue(ddcKey, out sameScreen) ? sameScreen.ArrivedUtc : DateTime.UtcNow;
                    // Also when one more display change comes in meanwhile, as they do while a screen connects
                    TimeSpan connectedFor = DateTime.UtcNow - disp.ArrivedUtc;
                    disp.JustArrived = connectedFor >= TimeSpan.Zero && connectedFor < TimeSpan.FromSeconds(ArrivalSettleSeconds);

                    if (hasExisting && existing != null)
                    {
                        disp.UserBrightness = existing.UserBrightness;
                        disp.ColorTemperature = existing.ColorTemperature;
                        disp.RedGain = existing.RedGain;
                        disp.GreenGain = existing.GreenGain;
                        disp.BlueGain = existing.BlueGain;
                        disp.Contrast = existing.Contrast;
                        disp.Gamma = existing.Gamma;
                        disp.UseHardwareBrightness = existing.UseHardwareBrightness;
                        disp.OriginalRamp = existing.OriginalRamp;
                        disp.LastAppliedRamp = existing.LastAppliedRamp;
                    }
                    else
                    {
                        disp.UserBrightness = 100;
                        disp.ColorTemperature = 6500;
                        disp.RedGain = 1.0;
                        disp.GreenGain = 1.0;
                        disp.BlueGain = 1.0;
                        disp.Contrast = 1.0;
                        disp.Gamma = 1.0;
                        disp.UseHardwareBrightness = true;
                    }

                    RECT rect;
                    if (hMonRects.TryGetValue(devName, out rect))
                    {
                        disp.ResolutionWidth = Math.Abs(rect.right - rect.left);
                        disp.ResolutionHeight = Math.Abs(rect.bottom - rect.top);
                        disp.BoundsX = rect.left;
                        disp.BoundsY = rect.top;
                        disp.BoundsWidth = disp.ResolutionWidth;
                        disp.BoundsHeight = disp.ResolutionHeight;
                    }

                    IntPtr hMon;
                    if (hMonMap.TryGetValue(devName, out hMon))
                    {
                        disp.HMonitor = hMon;
                        if (!disp.DdcOff && disp.JustArrived)
                        {
                            var known = KnownDdc(disp);
                            ApplyDdcMiss(disp, known);
                            // Back again without saved settings: at the backlight it had, not our default of 100
                            if (!hasExisting && known != null) disp.UserBrightness = (int)known.CurrentBrightness;
                            disp.BrightnessUnknown = hasExisting ? existing.BrightnessUnknown : known == null;
                            // One that never answers (no DDC/CI) is dimmed right away
                            lock (_knownDdc) disp.AwaitingDdc = known == null && !_silentDdc.Contains(ddcKey);
                            App.Log("DDC/CI " + disp.FriendlyName + ": just connected, asking in " + ArrivalSettleSeconds + " s");
                        }

                        // Query Physical Monitor capabilities on-demand, then destroy immediately
                        uint count = 0;
                        if (!disp.DdcOff && !disp.JustArrived && GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out count) && count > 0)
                        {
                            var physArray = new PHYSICAL_MONITOR[count];
                            if (GetPhysicalMonitorsFromHMONITOR(hMon, count, physArray))
                            {
                                try
                                {
                                    bool foundBrightness = false;
                                    for (uint p = 0; p < count; p++)
                                    {
                                        if (!string.IsNullOrWhiteSpace(physArray[p].szPhysicalMonitorDescription) &&
                                            !physArray[p].szPhysicalMonitorDescription.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase))
                                        {
                                            disp.FriendlyName = physArray[p].szPhysicalMonitorDescription;
                                        }

                                        uint minB = 0, curB = 100, maxB = 100;
                                        bool read;
                                        lock (_i2cBusLock) read = GetMonitorBrightness(physArray[p].hPhysicalMonitor, out minB, out curB, out maxB);
                                        if (read)
                                        {
                                            SetDdcRange(disp, minB, curB, maxB);
                                            RememberDdc(disp);
                                            if (!hasExisting)
                                            {
                                                disp.UserBrightness = (int)disp.CurrentBrightness;
                                                disp.UseHardwareBrightness = true;
                                            }
                                            foundBrightness = true;
                                            break;
                                        }
                                    }

                                    // A miss is often temporary (a monitor waking up, busy right after sign-in or during an HDMI
                                    // handshake), so it leaves the user's hardware/software choice alone; RetryDdc keeps
                                    // asking. A monitor that has answered before stays on its backlight meanwhile.
                                    if (!foundBrightness)
                                    {
                                        var known = KnownDdc(disp);
                                        ApplyDdcMiss(disp, known);
                                        if (!hasExisting && known != null) disp.UserBrightness = (int)known.CurrentBrightness;
                                        disp.BrightnessUnknown = hasExisting ? existing.BrightnessUnknown : known == null;
                                    }
                                    App.Log("DDC/CI " + disp.FriendlyName + ": " + (foundBrightness
                                        ? "backlight " + disp.CurrentBrightness + "% (range " + disp.MinBrightness + "-" + disp.MaxBrightness + ")"
                                        : "no answer, will retry"));
                                }
                                finally
                                {
                                    DestroyPhysicalMonitors(count, physArray);
                                }
                            }
                        }
                    }

                    // Save snapshot of original baseline Gamma Ramp only if not already captured
                    if (disp.OriginalRamp == null)
                    {
                        CaptureOriginalGammaRamp(disp);
                    }

                    // HDR state can change at runtime (Win+Alt+B), which also triggers this refresh
                    disp.IsHdr = HdrHelper.IsHdrEnabled(devName);

                    newDisplays.Add(disp);
                }
                devNum++;
            }

            int generation;
            lock (_displaysLock)
            {
                // Once more: the user may have turned commands off or on while the monitors were being read
                foreach (var nd in newDisplays) ApplyDdcOff(nd);
                _displays.Clear();
                _displays.AddRange(newDisplays);
                generation = ++_refreshGeneration;
            }

            // Also displays set to software: a monitor busy switching modes (HDR on/off) misses a read, and without
            // asking again its card would lose the DDC/CI option as if the monitor couldn't do it
            var waiting = newDisplays.FindAll(x => !x.DdcOff && (!x.SupportsDdcCi || x.DdcUnconfirmed) && x.HMonitor != IntPtr.Zero);
            if (waiting.Count > 0) ThreadPool.QueueUserWorkItem(_ => RetryDdc(waiting, generation));
        }

        /// <summary>
        /// Reads each display's HDR state again. Windows reports a display change while HDR is still being switched,
        /// so the refresh can read the old state. True if any display changed; its ramp must then be rebuilt.
        /// </summary>
        public bool RecheckHdr()
        {
            bool changed = false;
            foreach (var d in Displays)
            {
                bool hdr = HdrHelper.IsHdrEnabled(d.DeviceName);
                if (hdr == d.IsHdr) continue;
                d.IsHdr = hdr;
                changed = true;
                App.Log("HDR " + (hdr ? "on" : "off") + ": " + d.FriendlyName);
            }
            return changed;
        }

        /// <summary>The monitor model from its device id: MONITOR\TCL9653\{4d36e96e-...}\0013 gives TCL9653.</summary>
        internal static string MonitorKeyFromId(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId)) return null;
            string[] parts = deviceId.Split('\\');
            return parts.Length >= 2 && parts[0].Equals("MONITOR", StringComparison.OrdinalIgnoreCase) && parts[1].Length > 0
                ? parts[1].ToUpperInvariant() : null;
        }

        /// <summary>
        /// The key for a monitor when others are already on: its model, or for a second monitor of the same model
        /// "GBT3214#2" (then #3...), in the order of the outputs. Up to 2.5.3 two identical monitors shared one key, so
        /// with screen sync off they couldn't keep settings of their own. While only one of them is on, it is the plain
        /// model again.
        /// </summary>
        internal static string UniqueMonitorKey(string model, ICollection<string> taken)
        {
            if (string.IsNullOrEmpty(model) || taken == null || !taken.Contains(model)) return model;
            for (int n = 2; ; n++)
            {
                string key = model + "#" + n;
                if (!taken.Contains(key)) return key;
            }
        }

        /// <summary>
        /// Virtual display drivers (SudoVDA for Steam Link and Apollo, Parsec, Virtual Display Driver) are software devices
        /// with a ROOT\ device ID, e.g. root\sudomaker\sudovda; graphics cards are PCI\VEN_...
        /// </summary>
        internal static bool IsVirtualAdapter(string deviceId)
        {
            return deviceId != null && deviceId.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Seconds after a refresh to ask again a display that didn't answer.</summary>
        private static readonly int[] DdcRetrySeconds = { 1, 3, 10, 30 };

        /// <summary>A monitor that just connected is left alone this long (one of the steps above).</summary>
        private const int ArrivalSettleSeconds = 3;

        /// <summary>
        /// What the software dimmer has to do on a backlight stuck at a level: 20% on one left at 40% is half. At most 100:
        /// software can't make it brighter.
        /// </summary>
        internal static int SoftwareShare(int userBrightness, int backlight)
        {
            if (backlight >= 100) return userBrightness;
            return Math.Max(0, Math.Min(100, (int)Math.Round(userBrightness * 100.0 / Math.Max(1, backlight))));
        }

        /// <summary>
        /// Stops every DDC/CI command to a monitor, questions included, or allows them again (from the next refresh).
        /// </summary>
        internal void SetDdcOff(QuietMonitor monitor, bool off)
        {
            lock (_ddcOff)
            {
                _ddcOff.RemoveAll(q => q.Is(monitor.Key, monitor.Name));
                if (off) _ddcOff.Add(monitor);
            }
            foreach (var d in Displays) ApplyDdcOff(d);
        }

        /// <summary>Marks a display as one that gets no commands, or not, as the list says now.</summary>
        private void ApplyDdcOff(DisplayInfo d)
        {
            QuietMonitor quiet;
            lock (_ddcOff) quiet = _ddcOff.Find(q => q.Is(DdcKey(d), d.FriendlyName));
            d.DdcOff = quiet != null;
            d.BacklightLeftAt = quiet != null ? quiet.BacklightLeftAt : 100;
            if (quiet == null) return;
            d.SupportsDdcCi = false;
            d.DdcUnconfirmed = false;
            d.AwaitingDdc = false;
        }

        /// <summary>The backlight a monitor last had as far as Displicare knows, connected or not; 100 when it never answered.</summary>
        public int LastKnownBacklight(string key)
        {
            DisplayInfo known;
            lock (_knownDdc) return _knownDdc.TryGetValue(key, out known) ? (int)known.CurrentBrightness : 100;
        }

        // ---- Does the monitor do what it was told? ----

        private readonly Timer _verifyTimer;
        private readonly HashSet<string> _unverified = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private const int VerifyAfterMs = 1500, VerifyAgainMs = 1000;

        /// <summary>Off while the hardware test drives the backlight itself.</summary>
        public bool VerifyWrites = true;

        /// <summary>
        /// Raised (on a worker thread) when a monitor accepted a brightness twice and still reports another (the second
        /// value, 0-100%).
        /// </summary>
        public event Action<DisplayInfo, int> BacklightIgnored;

        /// <summary>Raised (on a worker thread) when a monitor reports the brightness it was given.</summary>
        public event Action<DisplayInfo> BacklightFollowed;

        /// <summary>
        /// Whether a reading is the brightness that was written, give or take 5% of the monitor's range (at least one step).
        /// </summary>
        internal static bool FollowsWrite(uint read, uint written, uint min, uint max)
        {
            long off = Math.Abs((long)read - written);
            return off <= Math.Max(1L, ((long)max - min) / 20);
        }

        /// <summary>
        /// Reads back what was written, once the writes have settled. SetMonitorBrightness only says that the monitor took the
        /// command: a Samsung LS24D60xU accepted 50% and stayed at 6% until its brightness was changed in its own menu.
        /// </summary>
        private void VerifyBacklights(object state)
        {
            try
            {
                List<string> names;
                lock (_ddcSyncLock)
                {
                    if (_disposed) return;
                    if (_ddcWorkerActive || _pendingBrightness.Count > 0)
                    {
                        _verifyTimer.Change(VerifyAfterMs, Timeout.Infinite);
                        return;
                    }
                    names = new List<string>(_unverified);
                    _unverified.Clear();
                }
                foreach (var d in Displays)
                {
                    if (!names.Contains(d.DeviceName)) continue;
                    if (_disposed || !VerifyWrites) return;
                    VerifyBacklight(d);
                }
            }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { App.Log("Backlight check error: " + ex.Message); }
        }

        private void VerifyBacklight(DisplayInfo d)
        {
            if (!d.SupportsDdcCi || !d.UseHardwareBrightness || d.DdcOff || d.DdcUnconfirmed) return;
            uint wanted = d.CurrentBrightness;
            uint min, cur, max;
            if (!TryReadDdc(d.HMonitor, out min, out cur, out max)) return; // a miss says nothing
            if (!FollowsWrite(cur, PercentToRaw((int)wanted, min, max), min, max))
            {
                // Once more: it may have been busy, or just changed with its own buttons
                if (!SetBacklight(d, (int)wanted)) return;
                Thread.Sleep(VerifyAgainMs);
                // A newer brightness was written meanwhile; that one gets its own check
                if (_disposed || !VerifyWrites || d.DdcOff || d.CurrentBrightness != wanted) return;
                if (!TryReadDdc(d.HMonitor, out min, out cur, out max)) return;
                if (!FollowsWrite(cur, PercentToRaw((int)wanted, min, max), min, max))
                {
                    var ignored = BacklightIgnored;
                    if (ignored != null) ignored(d, RawToPercent(cur, min, max));
                    return;
                }
            }
            var followed = BacklightFollowed;
            if (followed != null) followed(d);
        }

        /// <summary>
        /// For a monitor stuck at a brightness: when it now reports another (changed in its own menu), it gets Displicare's
        /// again, and the check after that write says whether it follows. Runs in the background.
        /// </summary>
        public void RecheckStuckBacklight(DisplayInfo d, int stuckAt)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                uint now;
                if (_disposed || !VerifyWrites || d.DdcOff) return;
                if (ReadBacklight(d, out now) && (int)now != stuckAt) QueueHardwareBrightness(d, d.UserBrightness);
            });
        }

        /// <summary>
        /// Raised (on a worker thread) when a display that didn't answer over DDC/CI does now; it can switch from the
        /// software dimmer back to its own backlight.
        /// </summary>
        public event Action<DisplayInfo> DdcRecovered;

        /// <summary>Raised (on a worker thread) when a monitor that used to answer DDC/CI kept missing every retry.</summary>
        public event Action<DisplayInfo> DdcLost;

        // Monitors that have answered DDC/CI, with their range. An HDMI handshake resets the displays again and again and the
        // monitors miss reads meanwhile; up to 2.5.2 each miss meant software dimming on top of the backlight, which stayed
        // if the next reset's read succeeded, until a forced Solar Sync.
        private readonly Dictionary<string, DisplayInfo> _knownDdc = new Dictionary<string, DisplayInfo>(StringComparer.OrdinalIgnoreCase);

        // Monitors that missed every question in this run (no DDC/CI, or off in their menu)
        private readonly HashSet<string> _silentDdc = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static string DdcKey(DisplayInfo disp)
        {
            return disp.MonitorKey ?? disp.DeviceName;
        }

        private void RememberDdc(DisplayInfo disp)
        {
            lock (_knownDdc)
            {
                _knownDdc[DdcKey(disp)] = disp;
                _silentDdc.Remove(DdcKey(disp));
            }
        }

        private DisplayInfo KnownDdc(DisplayInfo disp)
        {
            DisplayInfo known;
            lock (_knownDdc) return _knownDdc.TryGetValue(DdcKey(disp), out known) ? known : null;
        }

        /// <summary>
        /// A missed read: a monitor known to answer keeps its range and backlight value, unconfirmed, and stays on hardware
        /// dimming; any other counts as having no DDC/CI for now.
        /// </summary>
        internal static void ApplyDdcMiss(DisplayInfo disp, DisplayInfo known)
        {
            if (known == null)
            {
                disp.SupportsDdcCi = false;
                return;
            }
            disp.SupportsDdcCi = true;
            disp.DdcUnconfirmed = true;
            disp.MinBrightness = known.MinBrightness;
            disp.MaxBrightness = known.MaxBrightness;
            disp.CurrentBrightness = known.CurrentBrightness;
        }

        private void RetryDdc(List<DisplayInfo> waiting, int generation)
        {
            int elapsed = 0;
            foreach (int at in DdcRetrySeconds)
            {
                Thread.Sleep((at - elapsed) * 1000);
                elapsed = at;
                // A newer refresh replaced these display objects and does its own retrying
                if (_disposed || generation != _refreshGeneration) return;
                waiting.RemoveAll(x => x.DdcOff);

                for (int i = waiting.Count - 1; i >= 0; i--)
                {
                    var disp = waiting[i];
                    if (disp.JustArrived && at < ArrivalSettleSeconds) continue;
                    uint min, cur, max;
                    if (!TryReadDdc(disp.HMonitor, out min, out cur, out max))
                    {
                        if (disp.AwaitingDdc)
                        {
                            // No answer to the first question: dimmed in software meanwhile, as any other miss
                            disp.AwaitingDdc = false;
                            var missed = DdcLost;
                            if (missed != null) missed(disp);
                        }
                        continue;
                    }
                    SetDdcRange(disp, min, cur, max);
                    RememberDdc(disp);
                    waiting.RemoveAt(i);
                    App.Log("DDC/CI " + disp.FriendlyName + ": answered after " + at + " s, backlight " + disp.CurrentBrightness + "%");
                    var handler = DdcRecovered;
                    if (handler != null) handler(disp);
                }
                if (waiting.Count == 0) return;
            }
            foreach (var disp in waiting)
            {
                App.Log("DDC/CI " + disp.FriendlyName + ": still no answer" + (disp.UseHardwareBrightness ? ", using software brightness" : ""));
                lock (_knownDdc) _silentDdc.Add(DdcKey(disp));
                if (!disp.DdcUnconfirmed) continue;
                // It really stopped answering (DDC/CI turned off in its menu): now software has to dim it
                disp.DdcUnconfirmed = false;
                disp.SupportsDdcCi = false;
                lock (_knownDdc) _knownDdc.Remove(DdcKey(disp));
                var lost = DdcLost;
                if (lost != null) lost(disp);
            }
        }

        private bool TryReadDdc(IntPtr hMonitor, out uint min, out uint cur, out uint max)
        {
            min = 0; cur = 0; max = 100;
            lock (_i2cBusLock)
            {
                try
                {
                    uint count;
                    if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out count) || count == 0) return false;
                    var phys = new PHYSICAL_MONITOR[count];
                    if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, phys)) return false;
                    try
                    {
                        for (uint p = 0; p < count; p++)
                            if (GetMonitorBrightness(phys[p].hPhysicalMonitor, out min, out cur, out max)) return true;
                    }
                    finally
                    {
                        DestroyPhysicalMonitors(count, phys);
                    }
                }
                catch { }
            }
            return false;
        }

        private static void SetDdcRange(DisplayInfo disp, uint min, uint cur, uint max)
        {
            disp.SupportsDdcCi = true;
            disp.DdcUnconfirmed = false;
            disp.AwaitingDdc = false;
            disp.MinBrightness = min;
            disp.MaxBrightness = max;
            disp.CurrentBrightness = (uint)RawToPercent(cur, min, max);
        }

        /// <summary>
        /// The monitor's own backlight value for a 0-100% setting. Most monitors report 0-100, but DDC/CI lets them
        /// use any range (0-50, 0-255, 10-100...); writing a percentage straight to those dims by the wrong amount.
        /// </summary>
        internal static uint PercentToRaw(int percent, uint min, uint max)
        {
            percent = Math.Max(0, Math.Min(100, percent));
            if (max <= min) return (uint)percent;
            return min + (uint)Math.Round((max - min) * percent / 100.0);
        }

        /// <summary>The 0-100% setting for a backlight value the monitor reports in its own range.</summary>
        internal static int RawToPercent(uint raw, uint min, uint max)
        {
            if (max <= min) return (int)Math.Min(100u, raw);
            if (raw <= min) return 0;
            if (raw >= max) return 100;
            return (int)Math.Round((raw - min) * 100.0 / (max - min));
        }

        internal static bool IsNeutralBaseline(ushort[] ramp)
        {
            if (ramp == null || ramp.Length != 768) return false;
            if (ramp[0] > 2000 || ramp[256] > 2000 || ramp[512] > 2000) return false;
            if (ramp[255] < 50000 || ramp[256 + 255] < 45000 || ramp[512 + 255] < 45000) return false;
            // A real baseline (identity or an ICC calibration curve) keeps at least one channel at full white.
            // A ramp whose brightest channel tops out lower is a dimmed leftover (e.g. from our own software
            // brightness on a previous run); capturing it would cap 100% below real brightness and compound every dim.
            if (Math.Max(ramp[255], Math.Max(ramp[256 + 255], ramp[512 + 255])) < 64000) return false;
            // Ratio between Blue and Red peak must be at least 0.80 (neutral sRGB reference)
            if ((double)ramp[512 + 255] / ramp[255] < 0.80) return false;
            return true;
        }

        private void CaptureOriginalGammaRamp(DisplayInfo disp)
        {
            IntPtr hdc = IntPtr.Zero;
            try
            {
                hdc = CreateDC(null, disp.DeviceName, null, IntPtr.Zero);
                if (hdc != IntPtr.Zero)
                {
                    ushort[] ramp = new ushort[768];
                    if (GetDeviceGammaRamp(hdc, ramp))
                    {
                        ushort[] savedBaseline, savedApplied;
                        if (LoadRampState(disp, out savedBaseline, out savedApplied))
                        {
                            ramp = ResolveCapturedBaseline(ramp, savedBaseline, savedApplied);
                        }

                        if (IsNeutralBaseline(ramp))
                        {
                            disp.OriginalRamp = (ushort[])ramp.Clone();
                            return;
                        }
                    }
                }
            }
            catch { }
            finally
            {
                if (hdc != IntPtr.Zero)
                {
                    DeleteDC(hdc);
                }
            }

            // Fallback to pure clean linear reference ramp (prevents capturing pre-tinted red ramps)
            disp.OriginalRamp = LinearRamp();
        }

        public void ApplyBrightness(DisplayInfo disp, int brightness)
        {
            disp.UserBrightness = Math.Max(0, Math.Min(100, brightness));

            if (disp.SupportsDdcCi && disp.UseHardwareBrightness)
            {
                ApplyHardwareBrightness(disp, brightness);
            }
        }

        /// <summary>
        /// Asynchronously queues a hardware brightness command with 35ms bus pacing
        /// so rapid slider dragging never blocks the UI thread or freezes the monitor's I2C scaler.
        /// </summary>
        public void QueueHardwareBrightness(DisplayInfo disp, int brightness)
        {
            if (!disp.SupportsDdcCi || disp.HMonitor == IntPtr.Zero || _disposed) return;
            disp.UserBrightness = Math.Max(0, Math.Min(100, brightness));

            lock (_ddcSyncLock)
            {
                _pendingBrightness[disp.DeviceName] = disp.UserBrightness;
                if (!_ddcWorkerActive)
                {
                    _ddcWorkerActive = true;
                    ThreadPool.QueueUserWorkItem(ProcessDdcQueue);
                }
            }
        }

        private void ProcessDdcQueue(object state)
        {
            while (!_disposed)
            {
                KeyValuePair<string, int>[] work;
                lock (_ddcSyncLock)
                {
                    if (_pendingBrightness.Count == 0)
                    {
                        _ddcWorkerActive = false;
                        return;
                    }
                    work = new KeyValuePair<string, int>[_pendingBrightness.Count];
                    int idx = 0;
                    foreach (var kvp in _pendingBrightness)
                    {
                        work[idx++] = kvp;
                    }
                    _pendingBrightness.Clear();
                }

                foreach (var item in work)
                {
                    if (_disposed) return;
                    DisplayInfo targetDisp = null;
                    lock (_displaysLock)
                    {
                        foreach (var d in _displays)
                        {
                            if (d.DeviceName.Equals(item.Key, StringComparison.OrdinalIgnoreCase))
                            {
                                targetDisp = d;
                                break;
                            }
                        }
                    }

                    if (targetDisp != null && targetDisp.SupportsDdcCi && targetDisp.HMonitor != IntPtr.Zero)
                    {
                        if (ApplyHardwareBrightness(targetDisp, item.Value))
                        {
                            lock (_ddcSyncLock)
                            {
                                if (_disposed) return;
                                _unverified.Add(targetDisp.DeviceName);
                                _verifyTimer.Change(VerifyAfterMs, Timeout.Infinite);
                            }
                        }
                    }
                }

                // Respect I2C auxiliary bus clock and avoid monitor scaler overload
                Thread.Sleep(35);
            }
        }

        public bool ApplyHardwareBrightness(DisplayInfo disp, int brightness)
        {
            if (!disp.SupportsDdcCi || disp.HMonitor == IntPtr.Zero) return false;
            disp.UserBrightness = Math.Max(0, Math.Min(100, brightness));
            return SetBacklight(disp, disp.UserBrightness);
        }

        /// <summary>
        /// When a DDC/CI display is switched to software brightness, put its backlight at full so the software
        /// dimmer is the only thing dimming. Otherwise a low backlight left over from hardware mode stacks with
        /// software dimming (e.g. 15% backlight × 19% light). Runs off the UI thread; leaves UserBrightness alone.
        /// </summary>
        public void ResetBacklightForSoftwareMode(DisplayInfo disp)
        {
            if (!disp.SupportsDdcCi || disp.HMonitor == IntPtr.Zero || _disposed) return;
            ThreadPool.QueueUserWorkItem(_ => SetBacklight(disp, 100));
        }

        internal bool SetBacklight(DisplayInfo disp, int value)
        {
            if (disp.DdcOff) return false;
            lock (_i2cBusLock)
            {
                try
                {
                    uint count = 0;
                    if (GetNumberOfPhysicalMonitorsFromHMONITOR(disp.HMonitor, out count) && count > 0)
                    {
                        var phys = new PHYSICAL_MONITOR[count];
                        if (GetPhysicalMonitorsFromHMONITOR(disp.HMonitor, count, phys))
                        {
                            try
                            {
                                int percent = Math.Max(0, Math.Min(100, value));
                                uint raw = PercentToRaw(percent, disp.MinBrightness, disp.MaxBrightness);
                                for (uint p = 0; p < count; p++)
                                {
                                    if (SetMonitorBrightness(phys[p].hPhysicalMonitor, raw))
                                    {
                                        disp.CurrentBrightness = (uint)percent;
                                        return true;
                                    }
                                }
                            }
                            finally
                            {
                                DestroyPhysicalMonitors(count, phys);
                            }
                        }
                    }
                }
                catch { }
            }
            return false;
        }

        public void ResetGammaRamp(DisplayInfo disp)
        {
            if (disp == null) return;

            // If software brightness is active and below 100%, reapply software brightness instead of blowing out to 100% white
            if (disp.UsesSoftwareBrightness && disp.SoftwareBrightness != 100)
            {
                ApplyColorAndGamma(disp);
                return;
            }

            // Also re-initialize a corrupted baseline to clean linear so it cannot stay that way
            WriteBaseline(disp, true);
        }

        /// <summary>
        /// Writes the captured baseline ramp (or linear, if it's unusable) and forgets the applied one. With
        /// <paramref name="repairBaseline"/>, an unusable baseline is replaced by linear for good.
        /// </summary>
        private void WriteBaseline(DisplayInfo disp, bool repairBaseline)
        {
            IntPtr hdc = IntPtr.Zero;
            try
            {
                hdc = CreateDC(null, disp.DeviceName, null, IntPtr.Zero);
                if (hdc == IntPtr.Zero) return;

                lock (_gammaRampLock)
                {
                    bool usable = disp.OriginalRamp != null && IsNeutralBaseline(disp.OriginalRamp);
                    ushort[] ramp = usable ? disp.OriginalRamp : LinearRamp();
                    if (!usable && repairBaseline) disp.OriginalRamp = ramp;
                    Array.Copy(ramp, _gammaBuffer, 768);
                    SetDeviceGammaRamp(hdc, _gammaBuffer);
                    disp.LastAppliedRamp = null;
                    ClearRampState(disp);
                }
            }
            catch { }
            finally
            {
                if (hdc != IntPtr.Zero)
                {
                    DeleteDC(hdc);
                }
            }
        }

        public void ApplyGammaRamp(DisplayInfo disp)
        {
            ApplyColorAndGamma(disp);
        }

        private const double DisplayGamma = 2.2;

        // Software brightness at 0% still lets this fraction of light through, in SDR and HDR alike. 0.08 was tuned by
        // eye on an AORUS FO32U2 so Solar Sync's night level matches its hardware DDC/CI level.
        private const double SoftwareMinLuminance = 0.08;

        // SDR can't go that low: drivers reject a ramp more than 32760 from identity, so white keeps at least half its
        // signal, which on the 2.2 curve is 0.5^2.2 = 22% light. (In HDR, 8% light through the PQ curve is only about
        // 30% less signal, well inside the limit.)
        private const double SdrMinLuminance = 0.22;

        /// <summary>
        /// Whether Windows' gamma limit is lifted (<see cref="GammaRange"/>): then ramps may go anywhere, SDR dims to 8% like
        /// HDR and warm color temperatures aren't clipped. Set at startup from the registry; dropped again if Windows
        /// rejects a ramp anyway, as it does until the next sign-in after the value was set.
        /// </summary>
        internal static volatile bool RampFullRange;

        /// <summary>Software brightness → fraction of light: 0% = 8%, 100% = unchanged. Treated like a DDC/CI backlight,
        /// which is roughly linear in light output.</summary>
        internal static double SoftwareLuminance(int brightness)
        {
            double bFrac = Math.Max(0, Math.Min(100, brightness)) / 100.0;
            return SoftwareMinLuminance + (1.0 - SoftwareMinLuminance) * bFrac;
        }

        /// <summary>
        /// Signal scale for software brightness in SDR: the panel's response is signal^2.2, so the signal is scaled by
        /// L^(1/2.2), with L no lower than the driver allows. Up to 2.5.0 the floor was 30% light, much brighter than
        /// the hardware slider at the same number.
        /// </summary>
        internal static double SoftwareBrightnessScale(int brightness)
        {
            double floor = RampFullRange ? 0.0 : SdrMinLuminance;
            return Math.Pow(Math.Max(floor, SoftwareLuminance(brightness)), 1.0 / DisplayGamma);
        }

        // SMPTE ST 2084 (PQ) constants
        private const double PqM1 = 2610.0 / 16384.0;
        private const double PqM2 = 2523.0 / 4096.0 * 128.0;
        private const double PqC1 = 3424.0 / 4096.0;
        private const double PqC2 = 2413.0 / 4096.0 * 32.0;
        private const double PqC3 = 2392.0 / 4096.0 * 32.0;

        /// <summary>PQ signal (0-1) → light as a fraction of 10,000 nits.</summary>
        internal static double PqToLight(double signal)
        {
            double p = Math.Pow(Math.Max(0.0, Math.Min(1.0, signal)), 1.0 / PqM2);
            return Math.Pow(Math.Max(p - PqC1, 0.0) / (PqC2 - PqC3 * p), 1.0 / PqM1);
        }

        /// <summary>Light as a fraction of 10,000 nits → PQ signal (0-1).</summary>
        internal static double LightToPq(double light)
        {
            if (light <= 0.0) return 0.0; // the formula gives 7e-7 here; black stays exactly black
            double y = Math.Pow(Math.Max(0.0, Math.Min(1.0, light)), PqM1);
            return Math.Pow((PqC1 + PqC2 * y) / (1.0 + PqC3 * y), PqM2);
        }

        /// <summary>The PQ signal that gives <paramref name="factor"/> times the light of <paramref name="signal"/>.</summary>
        internal static double ScalePqLight(double signal, double factor)
        {
            if (factor >= 1.0) return Math.Max(0.0, Math.Min(1.0, signal));
            return LightToPq(PqToLight(signal) * factor);
        }

        /// <summary>
        /// Computes the ramp for a display's settings on top of the given baseline (null = linear identity).
        /// </summary>
        internal static void BuildRamp(DisplayInfo disp, ushort[] baseline, ushort[] output)
        {
            // HDR uses the same ramp. Microsoft leaves the ramp undefined there, but the alternative, the Windows color
            // filter, makes the compositor redraw every frame, which turns off VRR in games
            double tR = 1.0, tG = 1.0, tB = 1.0;
            if (disp.ColorTemperature != 6500)
            {
                KelvinToRgb(disp.ColorTemperature, out tR, out tG, out tB);
            }

            double finalRedGain   = Math.Max(0.0, Math.Min(1.0, tR * disp.RedGain));
            double finalGreenGain = Math.Max(0.0, Math.Min(1.0, tG * disp.GreenGain));
            double finalBlueGain  = Math.Max(0.0, Math.Min(1.0, tB * disp.BlueGain));

            // Software brightness via the GPU lookup table when DDC/CI is unsupported or turned off for this display
            double softwareBrightnessScale = 1.0;
            if (disp.UsesSoftwareBrightness)
            {
                softwareBrightnessScale = SoftwareBrightnessScale(disp.SoftwareBrightness);
            }

            // In HDR the signal is PQ, where scaling the signal flattens contrast and washes colors out. There the
            // same settings become light multipliers (gains in linear light, as on SDR's 2.2 curve, times the
            // brightness fraction) applied through the PQ curve, which dims like a backlight
            bool pq = disp.IsHdr;
            double lightR = 1.0, lightG = 1.0, lightB = 1.0;
            if (pq)
            {
                double light = disp.UsesSoftwareBrightness ? SoftwareLuminance(disp.SoftwareBrightness) : 1.0;
                lightR = Math.Pow(finalRedGain, DisplayGamma) * light;
                lightG = Math.Pow(finalGreenGain, DisplayGamma) * light;
                lightB = Math.Pow(finalBlueGain, DisplayGamma) * light;
            }

            double contrast = Math.Max(0.5, Math.Min(1.8, disp.Contrast));
            double gamma    = Math.Max(0.5, Math.Min(2.5, disp.Gamma));
            double invGamma = 1.0 / gamma;
            bool useBaseline = baseline != null && IsNeutralBaseline(baseline);

            ushort prevR = 0, prevG = 0, prevB = 0;

            for (int i = 0; i < 256; i++)
            {
                double r0, g0, b0;
                if (useBaseline)
                {
                    r0 = baseline[i] / 65535.0;
                    g0 = baseline[256 + i] / 65535.0;
                    b0 = baseline[512 + i] / 65535.0;
                }
                else
                {
                    double x = i / 255.0;
                    r0 = x;
                    g0 = x;
                    b0 = x;
                }

                // 1. Gamma transfer curve (preserves factory calibrated white point & relative balance)
                double rg = (gamma == 1.0) ? r0 : Math.Pow(r0, invGamma);
                double gg = (gamma == 1.0) ? g0 : Math.Pow(g0, invGamma);
                double bg = (gamma == 1.0) ? b0 : Math.Pow(b0, invGamma);

                // 2. Contrast adjustment centered on 0.5 midpoint
                double rc = (contrast == 1.0) ? rg : ((rg - 0.5) * contrast + 0.5);
                double gc = (contrast == 1.0) ? gg : ((gg - 0.5) * contrast + 0.5);
                double bc = (contrast == 1.0) ? bg : ((bg - 0.5) * contrast + 0.5);

                // 3. Planckian color temperature, RGB channel gains & Software Brightness Scale
                double rFinal, gFinal, bFinal;
                if (pq)
                {
                    rFinal = ScalePqLight(rc, lightR);
                    gFinal = ScalePqLight(gc, lightG);
                    bFinal = ScalePqLight(bc, lightB);
                }
                else
                {
                    rFinal = Math.Max(0.0, Math.Min(1.0, rc * finalRedGain * softwareBrightnessScale));
                    gFinal = Math.Max(0.0, Math.Min(1.0, gc * finalGreenGain * softwareBrightnessScale));
                    bFinal = Math.Max(0.0, Math.Min(1.0, bc * finalBlueGain * softwareBrightnessScale));
                }

                // 4. Windows GDI driver deviation clamp (|val - identity| <= 32760); larger deviations are rejected unless
                // the limit is lifted (RampFullRange)
                int identity = (i * 65535) / 255;
                int limit = RampFullRange ? 65535 : 32760;
                int minAllowed = Math.Max(0, identity - limit);
                int maxAllowed = Math.Min(65535, identity + limit);

                int rInt = Math.Max(minAllowed, Math.Min(maxAllowed, (int)Math.Round(rFinal * 65535.0)));
                int gInt = Math.Max(minAllowed, Math.Min(maxAllowed, (int)Math.Round(gFinal * 65535.0)));
                int bInt = Math.Max(minAllowed, Math.Min(maxAllowed, (int)Math.Round(bFinal * 65535.0)));

                ushort rVal = (ushort)rInt;
                ushort gVal = (ushort)gInt;
                ushort bVal = (ushort)bInt;

                // 5. Monotonic non-decreasing sequence required by hardware display drivers
                if (rVal < prevR) rVal = prevR;
                if (gVal < prevG) gVal = prevG;
                if (bVal < prevB) bVal = prevB;
                prevR = rVal;
                prevG = gVal;
                prevB = bVal;

                output[i]       = rVal;
                output[256 + i] = gVal;
                output[512 + i] = bVal;
            }
        }

        private static bool RampsMatch(ushort[] a, ushort[] b)
        {
            if (a == null || b == null || a.Length != 768 || b.Length != 768) return false;
            for (int i = 0; i < 768; i++)
            {
                if (Math.Abs(a[i] - b[i]) > RampCompareTolerance) return false;
            }
            return true;
        }

        private static ushort[] LinearRamp()
        {
            var linear = new ushort[768];
            for (int i = 0; i < 256; i++)
            {
                ushort val = (ushort)((i * 65535) / 255);
                linear[i] = val;
                linear[256 + i] = val;
                linear[512 + i] = val;
            }
            return linear;
        }

        /// <summary>
        /// If the ramp read at startup is the one we last wrote (the app quit without restoring it, e.g. a crash),
        /// returns the baseline we had under it (or linear if that's unusable); otherwise the captured ramp.
        /// Unlike <see cref="DiscardOwnLeftoverBaseline"/> this doesn't depend on the saved settings, which may
        /// have changed since the leftover was written (slider moved just before the crash, hand edits).
        /// </summary>
        internal static ushort[] ResolveCapturedBaseline(ushort[] captured, ushort[] savedBaseline, ushort[] savedApplied)
        {
            if (!RampsMatch(captured, savedApplied)) return captured;
            return IsNeutralBaseline(savedBaseline) ? (ushort[])savedBaseline.Clone() : LinearRamp();
        }

        /// <summary>Ramp state file contents: baseline then applied ramp, 768 little-endian ushorts each.</summary>
        internal static byte[] EncodeRampState(ushort[] baseline, ushort[] applied)
        {
            var data = new byte[768 * 2 * 2];
            Buffer.BlockCopy(baseline, 0, data, 0, 768 * 2);
            Buffer.BlockCopy(applied, 0, data, 768 * 2, 768 * 2);
            return data;
        }

        internal static bool TryDecodeRampState(byte[] data, out ushort[] baseline, out ushort[] applied)
        {
            baseline = null;
            applied = null;
            if (data == null || data.Length != 768 * 2 * 2) return false;
            baseline = new ushort[768];
            applied = new ushort[768];
            Buffer.BlockCopy(data, 0, baseline, 0, 768 * 2);
            Buffer.BlockCopy(data, 768 * 2, applied, 0, 768 * 2);
            return true;
        }

        // One file per monitor next to settings.json (so portable copies keep their own), e.g. gamma-GBT3214.dat. Up to
        // 2.5.4 they were named after the output (gamma-DISPLAY1.dat), a number that changes, so old ones piled up
        internal static string RampStateFileName(string monitorKey, string deviceName)
        {
            var name = new StringBuilder();
            foreach (char c in monitorKey ?? deviceName ?? "")
            {
                if (char.IsLetterOrDigit(c)) name.Append(c);
                else if (c == '#') name.Append('-'); // GBT3214#2
            }
            return "gamma-" + name + ".dat";
        }

        private static string RampStatePath(DisplayInfo disp)
        {
            return Path.Combine(ConfigManager.GetSettingsFolder(), RampStateFileName(disp.MonitorKey, disp.DeviceName));
        }

        /// <summary>After the first read, which still uses them: the files 2.5.4 and earlier left, by output number.</summary>
        private void RemoveOldRampStates()
        {
            try
            {
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var d in Displays) used.Add(RampStatePath(d));
                foreach (var file in Directory.GetFiles(ConfigManager.GetSettingsFolder(), "gamma-DISPLAY*.dat"))
                    if (!used.Contains(file)) File.Delete(file);
            }
            catch (Exception ex) { App.Log("Couldn't remove old gamma files: " + ex.Message); }
        }

        private static bool LoadRampState(DisplayInfo disp, out ushort[] baseline, out ushort[] applied)
        {
            baseline = null;
            applied = null;
            try
            {
                string path = RampStatePath(disp);
                if (!File.Exists(path)) path = Path.Combine(ConfigManager.GetSettingsFolder(), RampStateFileName(null, disp.DeviceName));
                return File.Exists(path) && TryDecodeRampState(File.ReadAllBytes(path), out baseline, out applied);
            }
            catch { return false; }
        }

        /// <summary>
        /// Records the ramp we just wrote, so a crash that leaves it behind can be undone. The first change is on disk at
        /// once; while a slider is being dragged only the last one is written, when it settles. Up to 2.5.4 every step
        /// wrote the file on the UI thread. A ramp equal to the baseline needs no record.
        /// </summary>
        private void SaveRampState(DisplayInfo disp, ushort[] baseline, ushort[] applied)
        {
            if (baseline == null || RampsMatch(baseline, applied))
            {
                ClearRampState(disp);
                return;
            }
            string path = RampStatePath(disp);
            byte[] data = EncodeRampState(baseline, applied);
            lock (_rampStates)
            {
                if (_rampStatesBusy)
                {
                    _rampStates[path] = data;
                }
                else
                {
                    WriteRampState(path, data);
                    _rampStatesBusy = true;
                }
                if (!_disposed) _rampSaveTimer.Change(RampSaveDelayMs, Timeout.Infinite);
                else FlushRampStates();
            }
        }

        // Ramp records waiting for a drag to settle, by file; also the lock for the files themselves
        private readonly Dictionary<string, byte[]> _rampStates = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        private bool _rampStatesBusy;
        private readonly Timer _rampSaveTimer;
        private const int RampSaveDelayMs = 400;

        private void SavePendingRampStates(object state)
        {
            lock (_rampStates) FlushRampStates();
        }

        private void FlushRampStates()
        {
            foreach (var pending in _rampStates) WriteRampState(pending.Key, pending.Value);
            _rampStates.Clear();
            _rampStatesBusy = false;
        }

        private static void WriteRampState(string path, byte[] data)
        {
            try { File.WriteAllBytes(path, data); }
            catch { }
        }

        private void ClearRampState(DisplayInfo disp)
        {
            string path = RampStatePath(disp);
            lock (_rampStates)
            {
                _rampStates.Remove(path);
                try { if (File.Exists(path)) File.Delete(path); }
                catch { }
            }
        }

        /// <summary>
        /// If the baseline captured at startup is exactly the ramp this app would produce for the display's
        /// saved settings, it's our own leftover from the last run (app quit without restoring), not the
        /// monitor's real baseline. Using it would stack every adjustment on top of the old one.
        /// </summary>
        public void DiscardOwnLeftoverBaseline(DisplayInfo disp)
        {
            if (disp == null || disp.OriginalRamp == null || !HasCustomGammaOrColor(disp)) return;

            lock (_gammaRampLock)
            {
                BuildRamp(disp, null, _readBackBuffer);
                for (int i = 0; i < 768; i++)
                {
                    if (Math.Abs(_readBackBuffer[i] - disp.OriginalRamp[i]) > RampCompareTolerance) return;
                }
            }
            // Linear identity, not null: a null baseline would be re-captured from the (custom) ramp on the next refresh
            disp.OriginalRamp = LinearRamp();
        }

        public void ApplyColorAndGamma(DisplayInfo disp)
        {
            if (disp == null) return;

            IntPtr hdc = IntPtr.Zero;
            try
            {
                hdc = CreateDC(null, disp.DeviceName, null, IntPtr.Zero);
                if (hdc == IntPtr.Zero) return;

                lock (_gammaRampLock)
                {
                    BuildRamp(disp, disp.OriginalRamp, _gammaBuffer);
                    if (!SetDeviceGammaRamp(hdc, _gammaBuffer) && RampFullRange)
                    {
                        // The limit is lifted in the registry but not yet in effect (Windows reads it at sign-in):
                        // stay within it until the next start
                        RampFullRange = false;
                        BuildRamp(disp, disp.OriginalRamp, _gammaBuffer);
                        if (SetDeviceGammaRamp(hdc, _gammaBuffer))
                            App.Log("Gamma range: Windows still applies its limit; sign out or restart for deeper dimming");
                        else
                            RampFullRange = true; // not the limit: this display refused the ramp anyway
                    }

                    // Slider drags reapply the same ramp often; only touch the disk when it changed
                    if (!RampsMatch(_gammaBuffer, disp.LastAppliedRamp))
                    {
                        SaveRampState(disp, disp.OriginalRamp, _gammaBuffer);
                    }

                    if (disp.LastAppliedRamp == null) disp.LastAppliedRamp = new ushort[768];
                    Array.Copy(_gammaBuffer, disp.LastAppliedRamp, 768);
                }
            }
            catch { }
            finally
            {
                if (hdc != IntPtr.Zero)
                {
                    DeleteDC(hdc);
                }
            }
        }

        /// <summary>
        /// Re-writes the last applied ramp only if the driver's current ramp no longer matches it.
        /// Reading the LUT is cheap; writing it can cause a visible frame hitch on some GPUs/VRR setups.
        /// </summary>
        private void ReassertIfReset(DisplayInfo disp)
        {
            if (disp.LastAppliedRamp == null)
            {
                ApplyColorAndGamma(disp);
                return;
            }

            IntPtr hdc = IntPtr.Zero;
            try
            {
                hdc = CreateDC(null, disp.DeviceName, null, IntPtr.Zero);
                if (hdc == IntPtr.Zero) return;

                lock (_gammaRampLock)
                {
                    bool matches = GetDeviceGammaRamp(hdc, _readBackBuffer);
                    if (matches)
                    {
                        ushort[] expected = disp.LastAppliedRamp;
                        for (int i = 0; i < 768; i++)
                        {
                            if (Math.Abs(_readBackBuffer[i] - expected[i]) > RampCompareTolerance)
                            {
                                matches = false;
                                break;
                            }
                        }
                    }

                    if (!matches)
                    {
                        SetDeviceGammaRamp(hdc, disp.LastAppliedRamp);
                    }
                }
            }
            catch { }
            finally
            {
                if (hdc != IntPtr.Zero)
                {
                    DeleteDC(hdc);
                }
            }
        }

        /// <summary>
        /// Writes the captured baseline (or linear) ramp back regardless of brightness mode. Used on exit.
        /// </summary>
        public void RestoreOriginalGamma(DisplayInfo disp)
        {
            if (disp == null) return;
            WriteBaseline(disp, false);
        }

        public bool HasCustomGammaOrColor(DisplayInfo disp)
        {
            if (disp == null) return false;
            bool hasSoftwareBrightness = disp.UsesSoftwareBrightness && disp.SoftwareBrightness != 100;
            return hasSoftwareBrightness ||
                   disp.ColorTemperature != 6500 ||
                   Math.Abs(disp.RedGain - 1.0) > 0.001 ||
                   Math.Abs(disp.GreenGain - 1.0) > 0.001 ||
                   Math.Abs(disp.BlueGain - 1.0) > 0.001 ||
                   Math.Abs(disp.Contrast - 1.0) > 0.001 ||
                   Math.Abs(disp.Gamma - 1.0) > 0.001;
        }

        public void ReapplyGammaRamps()
        {
            foreach (var d in Displays)
            {
                if (HasCustomGammaOrColor(d))
                {
                    ReassertIfReset(d);
                }
            }
        }

        public static void KelvinToRgb(int kelvin, out double r, out double g, out double b)
        {
            // Tanner Helland Planckian approximation algorithm
            double temp = kelvin / 100.0;
            double red, green, blue;

            // Calculate Red
            if (temp <= 66)
            {
                red = 255;
            }
            else
            {
                red = temp - 60;
                red = 329.698727446 * Math.Pow(red, -0.1332047592);
                if (red < 0) red = 0;
                if (red > 255) red = 255;
            }

            // Calculate Green
            if (temp <= 66)
            {
                green = temp;
                green = 99.4708025861 * Math.Log(green) - 161.1195681661;
                if (green < 0) green = 0;
                if (green > 255) green = 255;
            }
            else
            {
                green = temp - 60;
                green = 288.1221695283 * Math.Pow(green, -0.0755148492);
                if (green < 0) green = 0;
                if (green > 255) green = 255;
            }

            // Calculate Blue
            if (temp >= 66)
            {
                blue = 255;
            }
            else if (temp <= 19)
            {
                blue = 0;
            }
            else
            {
                blue = temp - 10;
                blue = 138.5177312231 * Math.Log(blue) - 305.0447927307;
                if (blue < 0) blue = 0;
                if (blue > 255) blue = 255;
            }

            r = red / 255.0;
            g = green / 255.0;
            b = blue / 255.0;
        }

        public static List<ColorPreset> GetPresets()
        {
            var list = new List<ColorPreset>();

            var p1 = new ColorPreset();
            p1.Name = "Balanced";
            p1.Icon = "☀️";
            p1.Description = "Standard 6500K neutral reference curve with accurate color response";
            p1.ColorTemp = 6500;
            p1.RedGain = 1.0;
            p1.GreenGain = 1.0;
            p1.BlueGain = 1.0;
            p1.Contrast = 1.0;
            p1.Gamma = 1.0;
            list.Add(p1);

            var p2 = new ColorPreset();
            p2.Name = "Night Light";
            p2.Icon = "🌙";
            p2.Description = "Warm 3400K soothing amber glow with pure inky blacks & crisp uncompressed contrast";
            p2.ColorTemp = 3400;
            p2.RedGain = 1.0;
            p2.GreenGain = 1.0;
            p2.BlueGain = 1.0;
            p2.Contrast = 1.0;
            p2.Gamma = 1.0;
            list.Add(p2);

            var p3 = new ColorPreset();
            p3.Name = "Paper Read";
            p3.Icon = "📖";
            p3.Description = "Soft 4600K warm sepia with gentle contrast optimized for e-reading & documents";
            p3.ColorTemp = 4600;
            p3.RedGain = 1.0;
            p3.GreenGain = 0.94;
            p3.BlueGain = 0.82;
            p3.Contrast = 1.05;
            p3.Gamma = 1.0;
            list.Add(p3);

            var p4 = new ColorPreset();
            p4.Name = "OLED Vivid";
            p4.Icon = "✨";
            p4.Description = "Deep inky blacks & punchy vibrant highlights tailored for OLED panels";
            p4.ColorTemp = 6500;
            p4.RedGain = 1.02;
            p4.GreenGain = 0.98;
            p4.BlueGain = 1.02;
            p4.Contrast = 1.14;
            p4.Gamma = 1.16;
            list.Add(p4);

            var p5 = new ColorPreset();
            p5.Name = "Gaming FPS";
            p5.Icon = "🎯";
            p5.Description = "Shadow-boosted gamma (1.24) to illuminate enemies in dark scenes + crisp dynamic range";
            p5.ColorTemp = 6800;
            p5.RedGain = 0.98;
            p5.GreenGain = 1.0;
            p5.BlueGain = 1.02;
            p5.Contrast = 1.0;
            p5.Gamma = 1.24;
            list.Add(p5);

            var p6 = new ColorPreset();
            p6.Name = "Cool Daylight";
            p6.Icon = "❄️";
            p6.Description = "Crisp 8500K cool energizing daylight white balance for high focus";
            p6.ColorTemp = 8500;
            p6.RedGain = 0.92;
            p6.GreenGain = 0.96;
            p6.BlueGain = 1.0;
            p6.Contrast = 1.0;
            p6.Gamma = 1.0;
            list.Add(p6);

            return list;
        }

        public static List<string> GetInstalledColorProfiles()
        {
            var list = new List<string>();
            try
            {
                string colorDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "spool", "drivers", "color");
                if (Directory.Exists(colorDir))
                {
                    foreach (var file in Directory.GetFiles(colorDir, "*.ic*"))
                    {
                        list.Add(Path.GetFileName(file));
                    }
                }
            }
            catch { }
            return list;
        }

        #region Read-back for the hardware test

        /// <summary>The ramp the driver currently holds for this display, or null if it can't be read.</summary>
        public ushort[] ReadGammaRamp(DisplayInfo disp)
        {
            IntPtr hdc = IntPtr.Zero;
            try
            {
                hdc = CreateDC(null, disp.DeviceName, null, IntPtr.Zero);
                if (hdc == IntPtr.Zero) return null;
                var ramp = new ushort[768];
                return GetDeviceGammaRamp(hdc, ramp) ? ramp : null;
            }
            catch { return null; }
            finally
            {
                if (hdc != IntPtr.Zero) DeleteDC(hdc);
            }
        }

        /// <summary>Reads the DDC/CI backlight as 0-100% straight from the monitor (blocking I2C call).</summary>
        public bool ReadBacklight(DisplayInfo disp, out uint value)
        {
            value = 0;
            if (!disp.SupportsDdcCi || disp.HMonitor == IntPtr.Zero) return false;
            uint min, cur, max;
            if (!TryReadDdc(disp.HMonitor, out min, out cur, out max)) return false;
            value = (uint)RawToPercent(cur, min, max);
            return true;
        }

        #endregion

        public void Dispose()
        {
            _disposed = true;
            lock (_ddcSyncLock)
            {
                _pendingBrightness.Clear();
                _verifyTimer.Dispose();
            }
            lock (_rampStates)
            {
                FlushRampStates(); // when the colors stay on after exit, their record has to be complete
                _rampSaveTimer.Dispose();
            }
        }
    }
}
