using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Displicare
{
    /// <summary>The display picker, the monitor rows and the hardware cards on the Displays tab.</summary>
    public partial class MainWindow
    {
        private void PopulateDisplays()
        {
            bool wasUpdating = _isUpdatingUi;
            _isUpdatingUi = true;
            try
            {
                CmbDisplaySelect.Items.Clear();
                CmbDisplaySelect.Items.Add("✦ All Displays (Synchronized)");

                var keys = new List<string>();
                int primaryIndex = 0;
                for (int i = 0; i < _engine.Displays.Count; i++)
                {
                    var d = _engine.Displays[i];
                    string primaryTag = d.IsPrimary ? " [Primary]" : "";
                    string capTag = d.SupportsDdcCi ? " • DDC/CI" : "";
                    string itemText = string.Format("{0}: {1}{2} ({3}x{4}){5}",
                        i + 1, d.FriendlyName, primaryTag, d.ResolutionWidth, d.ResolutionHeight, capTag);
                    CmbDisplaySelect.Items.Add(itemText);

                    keys.Add(DisplayKey(d));
                    if (d.IsPrimary) primaryIndex = i;
                }

                int entry = PickDisplayEntry(keys, primaryIndex, _selectedDisplayKey, _settings == null || _settings.SyncAllMonitors);
                CmbDisplaySelect.SelectedIndex = entry;
                _selectedDisplayKey = entry > 0 ? keys[entry - 1] : null;
            }
            finally
            {
                _isUpdatingUi = wasUpdating;
            }

            BuildMonitorRows();
            BuildDisplayHardwareCards();

            // Update header badge to reflect actual capabilities
            bool anyDdc = false;
            foreach (var d in _engine.Displays)
            {
                if (d.SupportsDdcCi) { anyDdc = true; break; }
            }
            int displayCount = _engine.Displays.Count;
            TxtHardwareBadge.Text = (anyDdc ? "DDC/CI" : "GAMMA") + " • " + displayCount + " DISPLAY" + (displayCount != 1 ? "S" : "");
        }

        private string _monitorRowsSignature;

        private void BuildMonitorRows()
        {
            // Fast in-place badge update when monitor topology is unchanged (eliminates GC churn during slider drags)
            // Note: _engine.Displays returns a fresh copy per access, so snapshot it once
            var displays = _engine.Displays;
            // Same screens in the same mode: comparing only the count kept the old names after a switch to other screens
            var signature = new System.Text.StringBuilder();
            foreach (var s in displays) signature.Append(s.FriendlyName).Append(s.IsPrimary ? "*" : "").Append(s.SupportsDdcCi && s.UseHardwareBrightness ? "H" : "S").Append('|');
            string rowsSignature = signature.ToString();
            if (rowsSignature == _monitorRowsSignature && _monitorBadgeTexts.Count == displays.Count && StackMonitorRows.Children.Count == displays.Count)
            {
                for (int i = 0; i < displays.Count; i++)
                {
                    _monitorBadgeTexts[i].Text = displays[i].UserBrightness + "%";
                }
                return;
            }

            _monitorRowsSignature = rowsSignature;
            StackMonitorRows.Children.Clear();
            _monitorBadgeTexts.Clear();

            for (int i = 0; i < displays.Count; i++)
            {
                var d = displays[i];

                var border = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(36, 26, 38)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(58, 42, 59)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 9, 12, 9),
                    Margin = new Thickness(0, 0, 0, 7),
                    Cursor = System.Windows.Input.Cursors.Hand
                };

                int capturedIndex = i + 1;
                border.MouseLeftButtonUp += (s, ev) =>
                {
                    if (CmbDisplaySelect.Items.Count > capturedIndex)
                    {
                        CmbDisplaySelect.SelectedIndex = capturedIndex;
                    }
                };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var leftStack = new StackPanel();
                var nameText = new TextBlock
                {
                    Text = (i + 1) + ". " + d.FriendlyName + (d.IsPrimary ? " ★" : ""),
                    FontSize = 12.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(255, 255, 255))
                };
                string softwareLabel = "🎨 Software GPU-LUT Dimmer (0-100%)";
                var modeText = new TextBlock
                {
                    Text = d.SupportsDdcCi && d.UseHardwareBrightness ? "⚡ Hardware DDC/CI (0-100%)" : softwareLabel,
                    FontSize = 10.5,
                    Foreground = d.SupportsDdcCi && d.UseHardwareBrightness ? new SolidColorBrush(Color.FromRgb(255, 138, 107)) : new SolidColorBrush(Color.FromRgb(232, 121, 166)),
                    Margin = new Thickness(0, 2, 0, 0)
                };
                leftStack.Children.Add(nameText);
                leftStack.Children.Add(modeText);

                var badgeBorder = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(46, 33, 48)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(74, 54, 80)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(9, 3, 9, 3),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var badgeText = new TextBlock
                {
                    Text = d.UserBrightness + "%",
                    FontSize = 12.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36))
                };
                _monitorBadgeTexts.Add(badgeText);
                badgeBorder.Child = badgeText;

                Grid.SetColumn(leftStack, 0);
                Grid.SetColumn(badgeBorder, 1);
                grid.Children.Add(leftStack);
                grid.Children.Add(badgeBorder);

                border.Child = grid;
                StackMonitorRows.Children.Add(border);
            }
        }

        /// <summary>
        /// Switches this screen between its backlight and software dimming, whichever screen is selected above (the sliders
        /// only reach the selected one with sync off). The ramp is rewritten too, or the software-dimmed one would stack on
        /// the backlight.
        /// </summary>
        private void SetHardwareBrightness(DisplayInfo d, bool hardware)
        {
            d.UseHardwareBrightness = hardware;
            if (hardware) _engine.QueueHardwareBrightness(d, d.UserBrightness);
            else _engine.ResetBacklightForSoftwareMode(d);
            _engine.ApplyColorAndGamma(d);
            SyncDisplayProfilesToSettings();
            ScheduleSave();
            ShowTroubles(); // rebuilds the rows and cards; a stuck backlight no longer matters in software
        }

        private void BuildDisplayHardwareCards()
        {
            StackDisplayCards.Children.Clear();
            for (int i = 0; i < _engine.Displays.Count; i++)
            {
                var d = _engine.Displays[i];

                var card = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(30, 21, 32)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(58, 42, 59)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(14, 12, 14, 12),
                    Margin = new Thickness(0, 0, 0, 10)
                };

                var sp = new StackPanel();

                var titleGrid = new Grid();
                var titleText = new TextBlock
                {
                    Text = (i + 1) + ": " + d.FriendlyName,
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(251, 246, 247))
                };
                titleGrid.Children.Add(titleText);

                if (d.IsPrimary)
                {
                    var primaryPill = new Border
                    {
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Background = new SolidColorBrush(Color.FromRgb(232, 86, 74)),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(6, 1, 6, 1)
                    };
                    primaryPill.Child = new TextBlock { Text = "PRIMARY", FontSize = 9, FontWeight = FontWeights.Bold, Foreground = Brushes.White };
                    titleGrid.Children.Add(primaryPill);
                }
                sp.Children.Add(titleGrid);

                var infoText = new TextBlock
                {
                    Text = string.Format("Resolution: {0} x {1} • GPU: {2}\nDevice: {3}",
                        d.ResolutionWidth, d.ResolutionHeight, d.DeviceString, d.DeviceName),
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromRgb(179, 163, 174)),
                    Margin = new Thickness(0, 6, 0, 8),
                    LineHeight = 16
                };
                sp.Children.Add(infoText);

                if (d.SupportsDdcCi)
                {
                    var hwChk = new CheckBox
                    {
                        Content = "Use Hardware DDC/CI for this display",
                        IsChecked = d.UseHardwareBrightness,
                        Style = (Style)FindResource("ModernCheckBox")
                    };
                    hwChk.Checked += (s, ev) => SetHardwareBrightness(d, true);
                    hwChk.Unchecked += (s, ev) => SetHardwareBrightness(d, false);
                    sp.Children.Add(hwChk);

                    if (!d.UseHardwareBrightness)
                    {
                        var softNote = new TextBlock
                        {
                            Text = d.IsHdr || MonitorEngine.RampFullRange
                                ? "🎨 Software dimming active via the GPU gamma ramp (down to 8% light)."
                                : "🎨 Software dimming active via the GPU gamma ramp (down to 22% light in SDR; Deeper software dimming in General Settings goes to 8%).",
                            FontSize = 10,
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 4, 0, 0),
                            Foreground = new SolidColorBrush(Color.FromRgb(255, 138, 107))
                        };
                        sp.Children.Add(softNote);
                    }
                }
                else if (d.DdcOff)
                {
                    sp.Children.Add(new TextBlock
                    {
                        Text = "🎨 Dimmed in software. Displicare sends this monitor no brightness commands.",
                        FontSize = 10.5,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = new SolidColorBrush(Color.FromRgb(179, 163, 174))
                    });
                }
                else
                {
                    var note = new TextBlock
                    {
                        Text = "🎨 Using Software GPU-LUT Brightness & Gamma Calibration (DDC/CI not responding).",
                        FontSize = 10.5,
                        Foreground = new SolidColorBrush(Color.FromRgb(179, 163, 174))
                    };
                    sp.Children.Add(note);

                    var tip = new TextBlock
                    {
                        Text = "💡 Tip: Enable DDC/CI in your monitor's physical OSD buttons (or connect directly via DisplayPort/HDMI) for 100% hardware backlight control with seamless shell & taskbar preview dimming.",
                        FontSize = 10,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 4, 0, 0),
                        Foreground = new SolidColorBrush(Color.FromRgb(133, 117, 128))
                    };
                    sp.Children.Add(tip);
                }

                AddHealthToCard(sp, d);

                if (d.IsHdr)
                {
                    sp.Children.Add(CreateHdrNote());
                }

                card.Child = sp;
                StackDisplayCards.Children.Add(card);
            }
        }

        private static Border CreateHdrNote()
        {
            return CreateNote("🌗 HDR is on",
                "Color temperature, RGB, contrast, gamma and software brightness use the GPU gamma ramp, as in SDR, " +
                "so games keep VRR (G-SYNC, FreeSync). Windows doesn't define the ramp for HDR, so colors and software " +
                "dimming may look a little different there. Hardware DDC/CI brightness works normally.",
                Color.FromRgb(255, 195, 122));
        }

        private static Border CreateNote(string title, string text, Color accent)
        {
            var note = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(28, accent.R, accent.G, accent.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, accent.R, accent.G, accent.B)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 8, 0, 0)
            };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(accent)
            });
            sp.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 15,
                Margin = new Thickness(0, 3, 0, 0),
                Foreground = new SolidColorBrush(Color.FromRgb(221, 208, 214))
            });
            note.Child = sp;
            return note;
        }

        private static Border CreateSpecBadge(string text, Color accentColor)
        {
            var b = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(35, accentColor.R, accentColor.G, accentColor.B)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, accentColor.R, accentColor.G, accentColor.B)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(0, 0, 6, 4)
            };
            b.Child = new TextBlock
            {
                Text = text,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(accentColor)
            };
            return b;
        }
    }
}
