using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Displicare
{
    /// <summary>Monitors that misbehave: ones that ignore brightness commands or keep disconnecting, and the "!" on the tray icon.</summary>
    public partial class MainWindow
    {
        private readonly DropDetector _drops = new DropDetector();
        private readonly Dictionary<string, MonitorTrouble> _troubles = new Dictionary<string, MonitorTrouble>(StringComparer.OrdinalIgnoreCase);

        private string _writeBacklightAfterRefresh;

        private void InitializeMonitorHealth()
        {
            _engine.BacklightIgnored += (d, stuckAt) => Dispatcher.BeginInvoke((Action)(() => OnBacklightIgnored(d, stuckAt)));
            _engine.BacklightFollowed += d => Dispatcher.BeginInvoke((Action)(() => OnBacklightFollowed(d)));
            _tray.OnWarningClicked += () => Dispatcher.BeginInvoke((Action)(() =>
            {
                TabMonitors.IsChecked = true;
                _tray.ShowFlyout();
            }));
            _tray.OnWarningHidden += () => Dispatcher.BeginInvoke((Action)(() =>
            {
                foreach (var trouble in _troubles.Values) trouble.Hidden = true;
                ShowTroubles();
            }));
            _drops.Note(DisplayKeys(_engine.Displays), DateTime.UtcNow, false);
        }

        /// <summary>The monitors whose saved settings say to send them nothing over DDC/CI, with the backlight each was left at.</summary>
        internal static List<QuietMonitor> DdcOffMonitors(AppSettings settings)
        {
            var off = new List<QuietMonitor>();
            if (settings == null || settings.DisplayProfiles == null) return off;
            foreach (var p in settings.DisplayProfiles)
            {
                if (p.BrightnessCommandsOff && !string.IsNullOrEmpty(p.MonitorKey))
                    off.Add(new QuietMonitor { Key = p.MonitorKey, Name = p.FriendlyName, BacklightLeftAt = p.BacklightLeftAt });
            }
            return off;
        }

        private MonitorTrouble TroubleOf(string key)
        {
            MonitorTrouble trouble;
            return key != null && _troubles.TryGetValue(key, out trouble) ? trouble : null;
        }

        /// <summary>After every display change, before anything is sent to the screens: who came, who went, who keeps going.</summary>
        private void NoteConnectedMonitors(IList<DisplayInfo> before)
        {
            var now = DisplayKeys(_engine.Displays);
            // Standby and Displicare's own setup switches take screens away too
            bool expected = _displayState == DisplayStateOff || (_rooms != null && _rooms.SwitchedRecently);
            foreach (var d in before)
            {
                if (now.Contains(DisplayKey(d))) continue;
                App.Log("Screen disconnected: " + d.FriendlyName + (expected ? " (expected)" : ""));
                var trouble = TroubleOf(DisplayKey(d));
                if (trouble != null) trouble.LastDropUtc = DateTime.UtcNow;
            }
            foreach (string key in _drops.Note(now, DateTime.UtcNow, expected))
            {
                string name = key;
                foreach (var d in before) if (DisplayKey(d) == key) name = d.FriendlyName;
                OnKeepsDisconnecting(key, name);
            }
        }

        private void OnKeepsDisconnecting(string key, string name)
        {
            _drops.Forget(key); // three more before saying anything again
            var known = TroubleOf(key);
            bool alreadyOff = DdcOffMonitors(_settings).Exists(q => q.Is(key, name));
            if (known != null && known.Kind == MonitorTroubleKind.KeepsDisconnecting)
            {
                if (known.StillDropping) return;
                known.StillDropping = true;
                known.Hidden = false; // that is news
                App.Log(name + " still disconnects without brightness commands: not caused by them");
                ShowTroubles();
                return;
            }

            int leftAt = known != null ? known.StuckAt : _engine.LastKnownBacklight(key);
            var trouble = new MonitorTrouble { Key = key, Name = name, Kind = MonitorTroubleKind.KeepsDisconnecting, StillDropping = alreadyOff, LastDropUtc = DateTime.UtcNow };
            App.Log(name + " keeps disconnecting soon after connecting"
                + (alreadyOff ? "; it gets no brightness commands already" : ": no more brightness commands to it (backlight left at " + leftAt + "%)"));
            if (!alreadyOff) SaveDdcOff(key, name, true, leftAt);
            AddTrouble(trouble);
        }

        private void OnBacklightIgnored(DisplayInfo d, int stuckAt)
        {
            if (_hardwareTestRunning || d.DdcOff || !d.UseHardwareBrightness) return;
            string key = DisplayKey(d);
            var known = TroubleOf(key);
            if (known != null && (known.Kind != MonitorTroubleKind.IgnoresBrightness || known.StuckAt == stuckAt)) return;
            if (known != null)
            {
                known.StuckAt = stuckAt;
                ShowTroubles();
                return;
            }
            App.Log(d.FriendlyName + " ignores brightness changes: given " + d.CurrentBrightness + "%, still reports " + stuckAt + "%");
            AddTrouble(new MonitorTrouble { Key = key, Name = d.FriendlyName, Kind = MonitorTroubleKind.IgnoresBrightness, StuckAt = stuckAt });
        }

        private void OnBacklightFollowed(DisplayInfo d)
        {
            var known = TroubleOf(DisplayKey(d));
            if (known == null || known.Kind != MonitorTroubleKind.IgnoresBrightness) return;
            App.Log(d.FriendlyName + " follows brightness changes again");
            _troubles.Remove(known.Key);
            ShowTroubles();
        }

        private void AddTrouble(MonitorTrouble trouble)
        {
            _troubles[trouble.Key] = trouble;
            ShowTroubles();
            _tray.ShowBalloon(trouble.Summary, trouble.Notice, true);
        }

        /// <summary>
        /// Whether a disconnect warning is over: no drop for a while, because the monitor stays connected or was unplugged
        /// for good. Its commands stay off; the card says so.
        /// </summary>
        internal static bool TroubleSettled(MonitorTrouble trouble, DateTime nowUtc)
        {
            return trouble.Kind == MonitorTroubleKind.KeepsDisconnecting
                && (nowUtc < trouble.LastDropUtc || nowUtc - trouble.LastDropUtc >= DropDetector.Settled);
        }

        /// <summary>From the 20 s tick.</summary>
        private void DropSettledTroubles()
        {
            bool changed = false;
            foreach (var trouble in new List<MonitorTrouble>(_troubles.Values))
            {
                if (!TroubleSettled(trouble, DateTime.UtcNow)) continue;
                App.Log(trouble.Name + ": no more disconnects, warning over");
                _troubles.Remove(trouble.Key);
                changed = true;
            }
            if (changed) ShowTroubles();
        }

        /// <summary>From the 20 s tick: a stuck monitor that moved (changed in its own menu) gets Displicare's brightness again.</summary>
        private void RecheckStuckMonitors()
        {
            if (_hardwareTestRunning || _displayState == DisplayStateOff) return;
            foreach (var d in _engine.Displays)
            {
                var trouble = TroubleOf(DisplayKey(d));
                if (trouble != null && trouble.Kind == MonitorTroubleKind.IgnoresBrightness) _engine.RecheckStuckBacklight(d, trouble.StuckAt);
            }
        }

        /// <summary>Puts the troubles on the tray and the cards, dropping those that no longer apply.</summary>
        private void ShowTroubles()
        {
            var displays = _engine.Displays;
            foreach (var trouble in new List<MonitorTrouble>(_troubles.Values))
            {
                // A monitor that is away, or dimmed in software now, has no backlight to ignore
                if (trouble.Kind == MonitorTroubleKind.IgnoresBrightness
                    && !displays.Exists(d => DisplayKey(d) == trouble.Key && d.UseHardwareBrightness && !d.DdcOff)) _troubles.Remove(trouble.Key);
            }
            var lines = new List<string>();
            foreach (var trouble in _troubles.Values) if (!trouble.Hidden) lines.Add(trouble.Summary);
            _tray.ShowWarnings(lines);
            BuildMonitorRows();
            BuildDisplayHardwareCards();
        }

        private void SaveDdcOff(string key, string name, bool off, int leftAt)
        {
            leftAt = Math.Max(1, Math.Min(100, leftAt));
            var profile = _settings.DisplayProfiles.Find(p => string.Equals(p.MonitorKey, key, StringComparison.OrdinalIgnoreCase));
            if (profile == null)
            {
                profile = new DisplayProfile { MonitorKey = key, FriendlyName = name };
                _settings.DisplayProfiles.Add(profile);
            }
            var monitor = new QuietMonitor { Key = key, Name = name, BacklightLeftAt = leftAt };
            // The same monitor may have a profile per input mode: a leftover "off" in one would keep all of them off
            foreach (var p in _settings.DisplayProfiles) if (p != profile && monitor.Is(p.MonitorKey, p.FriendlyName)) p.BrightnessCommandsOff = false;
            profile.FriendlyName = name;
            profile.BrightnessCommandsOff = off;
            profile.BacklightLeftAt = off ? leftAt : 100;
            _engine.SetDdcOff(monitor, off);
            ScheduleSave();
        }

        /// <summary>The card's "Don't send brightness commands": puts the backlight at full first, so software has the whole range.</summary>
        private async void StopBrightnessCommands(DisplayInfo d)
        {
            var trouble = TroubleOf(DisplayKey(d));
            int leftAt = 100;
            if (d.SupportsDdcCi)
            {
                bool full = await Task.Run(() => _engine.SetBacklight(d, 100));
                if (_isExited) return;
                if (trouble != null && trouble.Kind == MonitorTroubleKind.IgnoresBrightness) leftAt = trouble.StuckAt;
                else if (!full) leftAt = (int)d.CurrentBrightness;
            }
            SaveDdcOff(DisplayKey(d), d.FriendlyName, true, leftAt);
            foreach (var now in _engine.Displays) if (now.DdcOff) _engine.ApplyColorAndGamma(now);
            ShowTroubles();
            PopulateDisplays();
        }

        private void AllowBrightnessCommands(DisplayInfo d)
        {
            string key = DisplayKey(d);
            SaveDdcOff(key, d.FriendlyName, false, 100);
            _drops.Forget(key);
            _troubles.Remove(key);
            ShowTroubles();
            _writeBacklightAfterRefresh = key;
            HandleDisplayTopologyChange(); // asks it for its brightness; an answer brings hardware dimming back
        }

        /// <summary>Commands were just allowed again: the backlight still is where it was left. One that answers late is written then.</summary>
        private void WriteAllowedBacklight()
        {
            string key = _writeBacklightAfterRefresh;
            // Another read follows when this one was already running: it has the answer
            if (key == null || _displayRefreshAgain) return;
            _writeBacklightAfterRefresh = null;
            foreach (var d in _engine.Displays)
            {
                if (DisplayKey(d) == key && d.UseHardwareBrightness) _engine.QueueHardwareBrightness(d, d.UserBrightness);
            }
        }

        /// <summary>The user put the monitor's own brightness at full in its menu: software gets the whole range.</summary>
        private void BacklightIsFull(DisplayInfo d)
        {
            SaveDdcOff(DisplayKey(d), d.FriendlyName, true, 100);
            foreach (var now in _engine.Displays) if (now.DdcOff) _engine.ApplyColorAndGamma(now);
            BuildDisplayHardwareCards();
        }

        /// <summary>The warning, the command switch and their buttons on a monitor's card.</summary>
        private void AddHealthToCard(StackPanel card, DisplayInfo d)
        {
            var trouble = TroubleOf(DisplayKey(d));
            if (trouble != null && !trouble.Hidden)
            {
                card.Children.Add(CreateNote("⚠ " + trouble.Summary, trouble.Advice, System.Windows.Media.Color.FromRgb(251, 191, 36)));
                if (trouble.Kind == MonitorTroubleKind.IgnoresBrightness)
                    card.Children.Add(CardButton("Try again", () => _engine.QueueHardwareBrightness(d, d.UserBrightness)));
                card.Children.Add(CardButton("Hide this warning", () => { trouble.Hidden = true; ShowTroubles(); }));
            }

            var off = new CheckBox
            {
                Content = "Don't send brightness commands (DDC/CI)",
                ToolTip = "For a monitor that disconnects, flickers or freezes when its brightness is changed from the PC. It is dimmed in software.",
                IsChecked = d.DdcOff,
                Margin = new Thickness(0, 8, 0, 0),
                Style = (Style)FindResource("ModernCheckBox")
            };
            off.Checked += (s, ev) => StopBrightnessCommands(d);
            off.Unchecked += (s, ev) => AllowBrightnessCommands(d);
            card.Children.Add(off);

            if (d.DdcOff && d.BacklightLeftAt < 100)
            {
                card.Children.Add(new TextBlock
                {
                    Text = "Its own brightness was left at about " + d.BacklightLeftAt + "%, so it can't get brighter than that from here. "
                        + "Set it to 100% in the monitor's menu for the full range, then click:",
                    FontSize = 10.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 6, 0, 0),
                    Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(179, 163, 174))
                });
                card.Children.Add(CardButton("It's at 100% now", () => BacklightIsFull(d)));
            }
        }

        private Button CardButton(string text, Action click)
        {
            var button = new Button
            {
                Content = text,
                Style = (Style)FindResource("PillButton"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 6, 0, 0)
            };
            button.Click += (s, ev) => click();
            return button;
        }
    }
}
