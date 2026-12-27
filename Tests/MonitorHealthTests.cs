using System;
using System.Collections.Generic;

namespace Displicare.Tests
{
    /// <summary>Monitors that keep disconnecting or ignore brightness commands, and the tray's warning.</summary>
    public static class MonitorHealthTests
    {
        private static readonly DateTime Start = new DateTime(2026, 12, 27, 3, 0, 0, DateTimeKind.Utc);
        private static readonly string[] Both = { "GBT3214", "SAM76C6" }, OnlyMain = { "GBT3214" };

        [Test]
        public static void ALoopingMonitorIsNoticedAtItsThirdDrop()
        {
            // Regression (2.5.4): a Samsung LS24D60xU came for 12 s and went for 5 s, for hours, and was asked for its
            // brightness every time
            var drops = new DropDetector();
            drops.Note(OnlyMain, Start, false);
            var t = Start.AddMinutes(10);
            for (int round = 1; round <= 3; round++)
            {
                Assert.Equal(0, drops.Note(Both, t, false).Count, "connecting is no trouble");
                t = t.AddSeconds(12);
                var looping = drops.Note(OnlyMain, t, false);
                Assert.Equal(round == 3 ? 1 : 0, looping.Count, "drop " + round);
                if (round == 3) Assert.Equal("SAM76C6", looping[0], "the one that drops, not the main screen");
                t = t.AddSeconds(5);
            }
        }

        [Test]
        public static void OrdinaryUnpluggingIsNoLoop()
        {
            var drops = new DropDetector();
            var t = Start;
            for (int i = 0; i < 6; i++)
            {
                drops.Note(Both, t, false);
                t = t.AddMinutes(2);
                Assert.Equal(0, drops.Note(OnlyMain, t, false).Count, "it stayed for two minutes");
                t = t.AddSeconds(5);
            }
            for (int i = 0; i < 6; i++)
            {
                drops.Note(Both, t, false);
                t = t.AddSeconds(10);
                Assert.Equal(0, drops.Note(OnlyMain, t, true).Count, "a setup switch or standby took it away");
                t = t.AddSeconds(5);
            }
            for (int i = 0; i < 6; i++)
            {
                drops.Note(Both, t, false);
                t = t.AddSeconds(10);
                Assert.Equal(0, drops.Note(OnlyMain, t, false).Count, "short stays, but far apart");
                t = t.AddMinutes(4);
            }
        }

        [Test]
        public static void ForgettingStartsTheCountAgain()
        {
            var drops = new DropDetector();
            var t = Start;
            for (int i = 1; i <= 5; i++)
            {
                drops.Note(Both, t, false);
                t = t.AddSeconds(12);
                Assert.Equal(i == 5 ? 1 : 0, drops.Note(OnlyMain, t, false).Count, "drop " + i);
                if (i == 2) drops.Forget("sam76c6");
                t = t.AddSeconds(5);
            }
        }

        [Test]
        public static void AnAcceptedBrightnessIsCheckedAgainstWhatTheMonitorReports()
        {
            // Regression (2.5.4): the Samsung (range 0-50) accepted 25 and went on reporting 3
            Assert.True(!MonitorEngine.FollowsWrite(3, 25, 0, 50), "stuck at 6% when given 50%");
            Assert.True(!MonitorEngine.FollowsWrite(3, 18, 0, 50), "stuck at 6% when given 35%");
            Assert.True(MonitorEngine.FollowsWrite(18, 18, 0, 50), "did as told");
            Assert.True(MonitorEngine.FollowsWrite(17, 18, 0, 50), "a step off is rounding");
            Assert.True(MonitorEngine.FollowsWrite(96, 100, 0, 100), "a few percent off is no fault");
            Assert.True(!MonitorEngine.FollowsWrite(35, 60, 0, 100), "far off is");
            Assert.True(MonitorEngine.FollowsWrite(1, 2, 0, 5), "at least one step, however few there are");
        }

        [Test]
        public static void SoftwareDimsOnlyWhatTheBacklightLeaves()
        {
            Assert.Equal(97, MonitorEngine.SoftwareShare(35, 36), "35% on a backlight left at 36%: almost nothing to dim");
            Assert.Equal(50, MonitorEngine.SoftwareShare(20, 40), "half of what is left");
            Assert.Equal(100, MonitorEngine.SoftwareShare(80, 36), "it can't be made brighter");
            Assert.Equal(35, MonitorEngine.SoftwareShare(35, 100), "a full backlight: all of it");
            Assert.Equal(100, MonitorEngine.SoftwareShare(35, 0), "a backlight at 0 leaves nothing to dim");
            Assert.Equal(0, MonitorEngine.SoftwareShare(0, 0), "0 stays 0");

            var d = new DisplayInfo { UserBrightness = 35, BacklightLeftAt = 36 };
            Assert.Equal(35, d.SoftwareBrightness, "commands allowed: the plain value");
            d.DdcOff = true;
            Assert.Equal(97, d.SoftwareBrightness, "commands off: its share");
        }

        [Test]
        public static void MonitorsWithoutCommandsAreRemembered()
        {
            var s = ConfigManager.Parse("{\"DisplayProfiles\":[{\"MonitorKey\":\"GBT3214\"}," +
                "{\"MonitorKey\":\"SAM76C6\",\"BrightnessCommandsOff\":true,\"BacklightLeftAt\":36}," +
                "{\"MonitorKey\":\"GWD0133\",\"BrightnessCommandsOff\":true,\"BacklightLeftAt\":900}]}");
            var off = MainWindow.DdcOffMonitors(s);
            Assert.Equal(2, off.Count, "older settings keep sending");
            Assert.Equal("SAM76C6", off[0].Key, "which one");
            Assert.Equal(36, off[0].BacklightLeftAt, "with the backlight it was left at");
            Assert.True(off[1].BacklightLeftAt >= 1 && off[1].BacklightLeftAt <= 100, "a bad value is put right");
            Assert.Equal(0, MainWindow.DdcOffMonitors(null).Count, "no settings");
        }

        [Test]
        public static void CommandsStayOffInEveryInputMode()
        {
            // The Samsung reports another model code for each input mode (MST, SST, HDMI...)
            var quiet = new QuietMonitor { Key = "SAM76C6", Name = "LS24D60xU" };
            Assert.True(quiet.Is("sam76c6", null), "the same code");
            Assert.True(quiet.Is("SAM76CA", "LS24D60xU"), "another mode of the same monitor");
            Assert.True(!quiet.Is("SAM1234", "Odyssey G7"), "another Samsung");
            Assert.True(!quiet.Is("GSM76C6", "LS24D60xU"), "another maker");
            Assert.True(!quiet.Is("SAM76C6#2", "LS24D60xU"), "the second of two identical ones is its own monitor");
            Assert.True(!quiet.Is(null, "LS24D60xU"), "no code");
            var generic = new QuietMonitor { Key = "SAM0001", Name = "Generic PnP Monitor" };
            Assert.True(!generic.Is("SAM0002", "Generic PnP Monitor"), "a generic name says nothing");
        }

        [Test]
        public static void AMonitorThatJustConnectedIsNotDimmedTwice()
        {
            // Found in review: 35% in software on a backlight at 36% until the first answer came
            var d = new DisplayInfo { UserBrightness = 35, SupportsDdcCi = false, UseHardwareBrightness = true, AwaitingDdc = true };
            Assert.Equal(100, d.SoftwareBrightness, "not asked yet: not dimmed");
            d.AwaitingDdc = false;
            Assert.Equal(35, d.SoftwareBrightness, "no DDC/CI: dimmed in software");
            d.AwaitingDdc = true;
            d.UseHardwareBrightness = false;
            Assert.Equal(35, d.SoftwareBrightness, "set to software: its backlight is at full");
        }

        [Test]
        public static void ADisconnectWarningEndsWhenItIsOver()
        {
            var t = new MonitorTrouble { Kind = MonitorTroubleKind.KeepsDisconnecting, LastDropUtc = Start };
            Assert.True(!MainWindow.TroubleSettled(t, Start.AddMinutes(5)), "just now");
            Assert.True(MainWindow.TroubleSettled(t, Start.AddMinutes(31)), "half an hour without a drop, or unplugged for good");
            Assert.True(MainWindow.TroubleSettled(t, Start.AddHours(-1)), "the clock moved back");
            t.Kind = MonitorTroubleKind.IgnoresBrightness;
            Assert.True(!MainWindow.TroubleSettled(t, Start.AddDays(1)), "a stuck backlight doesn't end by waiting");
        }

        [Test]
        public static void NotificationsFitInWindowsLimit()
        {
            foreach (MonitorTroubleKind kind in Enum.GetValues(typeof(MonitorTroubleKind)))
                foreach (bool still in new[] { false, true })
                {
                    var t = new MonitorTrouble { Kind = kind, StillDropping = still, StuckAt = 100, Name = "LS24D60xU" };
                    Assert.True(t.Notice.Length <= 255, kind + ": " + t.Notice.Length + " characters");
                    Assert.True(t.Summary.Length <= 63, "title: " + t.Summary.Length);
                }
        }

        [Test]
        public static void GammaRecordsBelongToTheMonitor()
        {
            Assert.Equal("gamma-GBT3214.dat", MonitorEngine.RampStateFileName("GBT3214", @"\\.\DISPLAY113"), "not to a number that changes");
            Assert.Equal("gamma-GBT3214-2.dat", MonitorEngine.RampStateFileName("GBT3214#2", @"\\.\DISPLAY2"), "one each for two of a model");
            Assert.Equal("gamma-DISPLAY1.dat", MonitorEngine.RampStateFileName(null, @"\\.\DISPLAY1"), "a monitor without a model code");
        }

        [Test]
        public static void ACutOffSettingsFileIsNotTakenForAWholeOne()
        {
            Assert.True(ConfigManager.IsWhole("{\"a\":[1,{\"b\":\"}\"}]}"), "a bracket in a text doesn't count");
            Assert.True(ConfigManager.IsWhole("{\"a\":\"x\\\"{\"}"), "nor one after an escaped quote");
            Assert.True(!ConfigManager.IsWhole("{\"a\":[{\"b\":1}"), "cut off after an inner part");
            Assert.True(!ConfigManager.IsWhole("{\"a\":\"x"), "cut off in a text");
            Assert.True(!ConfigManager.IsWhole("nothing"), "no settings at all");
        }

        [Test]
        public static void SettingsThatCannotBeReadAreKept()
        {
            // Regression (2.5.4): a locked or damaged settings.json meant defaults, and the next save replaced it
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "displicare-test-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                string path = System.IO.Path.Combine(dir, "settings.json");
                System.IO.File.WriteAllText(path, "{\"Brightness\":35");
                Assert.True(ConfigManager.Parse(ConfigManager.ReadPatiently(path)) == null, "damaged");
                string copy = ConfigManager.KeepUnreadable(path, new DateTime(2026, 12, 27, 4, 5, 6));
                Assert.Equal("settings.unreadable-20261227-040506.json", System.IO.Path.GetFileName(copy), "next to it, dated");
                Assert.Equal("{\"Brightness\":35", System.IO.File.ReadAllText(copy), "as it was");

                var held = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.None);
                var release = new System.Threading.Timer(_ => held.Dispose(), null, 150, System.Threading.Timeout.Infinite);
                Assert.Equal("{\"Brightness\":35", ConfigManager.ReadPatiently(path), "waits for a file that is locked for a moment");
                release.Dispose();
            }
            finally { System.IO.Directory.Delete(dir, true); }
        }

        [Test]
        public static void TheWarningKeepsDisplicaresPicture()
        {
            // Found while drawing the mark: Graphics.DrawIcon turned the PNG images in app.ico into colored noise
            string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\Assets\app.ico");
            using (var app = new System.Drawing.Icon(path))
            using (var plain = new System.Drawing.Icon(app, 32, 32))
            using (var expected = System.Drawing.Bitmap.FromHicon(plain.Handle))
            using (var icon = TrayManager.WithWarningMark(app, new System.Drawing.Size(32, 32)))
            using (var bitmap = System.Drawing.Bitmap.FromHicon(icon.Handle))
            {
                int different = 0;
                for (int x = 0; x < 32; x++)
                    for (int y = 0; y < 9; y++) // above the badge
                    {
                        var a = expected.GetPixel(x, y);
                        var b = bitmap.GetPixel(x, y);
                        if (Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 60 && a.A > 128) different++;
                    }
                Assert.True(different < 15, "the icon above the badge is unchanged: " + different + " pixels differ");
            }
        }

        [Test]
        public static void TheTrayIconGetsAWarningMark()
        {
            foreach (int size in new[] { 16, 20, 24, 32 })
            {
                using (var icon = TrayManager.WithWarningMark(System.Drawing.SystemIcons.Application, new System.Drawing.Size(size, size)))
                using (var bitmap = icon.ToBitmap())
                {
                    Assert.Equal(size, bitmap.Width, "the tray's own size");
                    int amber = 0;
                    for (int x = size / 2; x < size; x++)
                        for (int y = size / 2; y < size; y++)
                        {
                            var c = bitmap.GetPixel(x, y);
                            if (c.R > 200 && c.G > 140 && c.B < 90) amber++;
                        }
                    Assert.True(amber > size * size / 16, "an amber badge in the lower right corner at " + size + " px: " + amber);
                }
            }
        }
    }
}
