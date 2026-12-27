using System;
using System.Collections.Generic;

namespace Displicare
{
    /// <summary>A monitor that gets no DDC/CI at all, and the backlight it was left at.</summary>
    internal sealed class QuietMonitor
    {
        public string Key;
        public string Name;
        /// <summary>1-100%.</summary>
        public int BacklightLeftAt = 100;

        /// <summary>
        /// Whether this is that monitor. Some report another model code per input mode (a Samsung LS24D60xU was SAM76C6,
        /// SAM76CA, SAM76BA, SAM76BB and SAM76C1), so the same maker with the same name counts too; the second of two
        /// identical ones ("GBT3214#2") doesn't.
        /// </summary>
        public bool Is(string key, string name)
        {
            if (string.IsNullOrEmpty(Key) || string.IsNullOrEmpty(key)) return false;
            if (string.Equals(Key, key, StringComparison.OrdinalIgnoreCase)) return true;
            if (Key.IndexOf('#') >= 0 || key.IndexOf('#') >= 0 || Key.Length < 4 || key.Length < 4) return false;
            return string.Equals(Key.Substring(0, 3), key.Substring(0, 3), StringComparison.OrdinalIgnoreCase)
                && !ConfigManager.IsGenericName(name) && string.Equals(Name, name, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>What is wrong with a monitor, for the tray's "!" and the note on its card.</summary>
    internal enum MonitorTroubleKind
    {
        /// <summary>It accepts brightness commands and keeps its old value.</summary>
        IgnoresBrightness,
        /// <summary>It went away soon after connecting, several times in a row.</summary>
        KeepsDisconnecting
    }

    internal sealed class MonitorTrouble
    {
        public string Key;
        public string Name;
        public MonitorTroubleKind Kind;
        /// <summary>The brightness it is stuck at (IgnoresBrightness).</summary>
        public int StuckAt;
        /// <summary>It went on disconnecting after Displicare stopped sending it commands, so those aren't the cause.</summary>
        public bool StillDropping;
        /// <summary>The user hid the warning; it is only shown again for something new.</summary>
        public bool Hidden;
        /// <summary>When it last went away (KeepsDisconnecting).</summary>
        public DateTime LastDropUtc;

        /// <summary>One line for the tray menu and tooltip.</summary>
        public string Summary
        {
            get
            {
                return Name + (Kind == MonitorTroubleKind.IgnoresBrightness ? " ignores brightness changes" : " keeps disconnecting");
            }
        }

        /// <summary>For the tray notification, which shows at most 255 characters; the card has the whole <see cref="Advice"/>.</summary>
        public string Notice
        {
            get
            {
                if (Kind == MonitorTroubleKind.IgnoresBrightness)
                    return "It stays at " + StuckAt + "%. Change the brightness once in the monitor's own menu to get it going again. More on the Displays tab.";
                if (StillDropping)
                    return "It still disconnects without Displicare's brightness commands: check its cable, input mode and power.";
                return "Displicare stopped sending it brightness commands and dims it in software. More on the Displays tab.";
            }
        }

        public string Advice
        {
            get
            {
                if (Kind == MonitorTroubleKind.IgnoresBrightness)
                    return "It accepts Displicare's brightness commands but stays at " + StuckAt + "%. Changing the brightness once in the "
                        + "monitor's own menu usually gets it going again; Displicare notices by itself. If not, unplug it from the "
                        + "wall for a minute, or untick hardware DDC/CI below to dim it in software. Some monitors lock their brightness "
                        + "in HDR; then just hide this warning.";
                if (StillDropping)
                    return "It still disconnects although Displicare has stopped sending it brightness commands, so look at the "
                        + "cable, the input mode (MST/SST) or its power.";
                return "It disconnected several times soon after connecting, so Displicare stopped sending it brightness commands and "
                    + "dims it in software. You can turn them on again below.";
            }
        }
    }

    /// <summary>
    /// Notices a monitor that connects and goes away again and again (measured on a Samsung LS24D60xU: on for 12 s, off for
    /// 5 s, for hours). Displicare asks every monitor that connects for its brightness, which can keep such a loop going.
    /// </summary>
    internal sealed class DropDetector
    {
        internal static readonly TimeSpan ShortStay = TimeSpan.FromSeconds(60);
        /// <summary>After this long without a drop a monitor counts as fine again (or as gone for good).</summary>
        internal static readonly TimeSpan Settled = TimeSpan.FromMinutes(30);
        internal static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
        internal const int ShortStaysForALoop = 3;

        private readonly Dictionary<string, DateTime> _since = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<DateTime>> _shortStays = new Dictionary<string, List<DateTime>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The monitors connected now. Returns those that just went away for the third time (or more) after a short stay.
        /// <paramref name="expected"/>: screens are going on and off for a known reason (a setup switch, standby), so
        /// nothing counts against them.
        /// </summary>
        public List<string> Note(ICollection<string> connected, DateTime nowUtc, bool expected)
        {
            var looping = new List<string>();
            var here = new HashSet<string>(connected, StringComparer.OrdinalIgnoreCase);

            foreach (var key in new List<string>(_since.Keys))
            {
                if (here.Contains(key)) continue;
                TimeSpan stay = nowUtc - _since[key];
                _since.Remove(key);
                // Below zero: the clock was moved back
                if (expected || stay < TimeSpan.Zero || stay > ShortStay) continue;

                List<DateTime> stays;
                if (!_shortStays.TryGetValue(key, out stays)) _shortStays[key] = stays = new List<DateTime>();
                stays.RemoveAll(t => nowUtc < t || nowUtc - t > Window);
                stays.Add(nowUtc);
                if (stays.Count >= ShortStaysForALoop) looping.Add(key);
            }
            foreach (var key in here)
            {
                if (!_since.ContainsKey(key)) _since[key] = nowUtc;
            }
            return looping;
        }

        /// <summary>Starts counting afresh, after the user turned its commands on again.</summary>
        public void Forget(string key)
        {
            _shortStays.Remove(key);
        }
    }
}
