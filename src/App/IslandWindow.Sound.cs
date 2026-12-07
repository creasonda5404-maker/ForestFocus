using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Player volume, output device, microphone: the slider on the Music tab, the rows "Sound goes to" and
    /// "Microphone" of Tools > Mixer, the dot on the small island, and the part's row in Settings. Nothing here
    /// changes the PC's sound by itself: only a click or a drag does, and always through AudioMixer (whose gate
    /// keeps a test run from reaching Windows).
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private const string GlyphMic = "", GlyphMicOff = "", GlyphDown = "", GlyphUp = "", GlyphCheck = "";
        private const double MixBarWidth = 120; // the sliders' width: the microphone's level bar sits in their column

        /// <summary>The speaker icon for a level: crossed out when muted, more waves the louder it is.</summary>
        private static string VolumeGlyph(int percent, bool muted)
        {
            return muted ? "" : (percent == 0 ? "" : (percent < 34 ? "" : (percent < 67 ? "" : "")));
        }

        // =====================================================================================
        // Tools > Mixer: a program's own icon in front of its name
        // =====================================================================================

        private const string GlyphProgram = "";
        private static readonly Dictionary<string, ImageSource> ProgramIcons = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase); // file -> icon (null = none)

        /// <summary>
        /// 16 px in front of a program's name: a plain glyph at once, and the program's own icon as soon as it has
        /// been read from its file (once per file, off this thread).
        /// </summary>
        private Grid ProgramIcon(string file)
        {
            var box = new Grid { Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            TextBlock glyph = Glyph(GlyphProgram, 13, "Muted");
            glyph.HorizontalAlignment = HorizontalAlignment.Center;
            box.Children.Add(glyph);
            if (file.Length == 0) return box;
            ImageSource known;
            if (ProgramIcons.TryGetValue(file, out known))
            {
                if (known != null) ShowProgramIcon(box, known);
                return box;
            }
            System.Threading.ThreadPool.QueueUserWorkItem(o =>
            {
                ImageSource icon = ReadProgramIcon(file);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (ProgramIcons.Count > 200) ProgramIcons.Clear();
                    ProgramIcons[file] = icon;
                    if (icon != null) ShowProgramIcon(box, icon);
                }));
            });
            return box;
        }

        private static void ShowProgramIcon(Grid box, ImageSource icon)
        {
            var picture = new Image { Source = icon, Width = 16, Height = 16 };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            box.Children.Clear();
            box.Children.Add(picture);
        }

        /// <summary>The icon in a program's file on disk (never out of the running program). Null when it cannot be read.</summary>
        private static ImageSource ReadProgramIcon(string file)
        {
            try
            {
                if (!System.IO.File.Exists(file)) return null;
                using (System.Drawing.Icon icon = System.Drawing.Icon.ExtractAssociatedIcon(file))
                {
                    if (icon == null) return null;
                    BitmapSource picture = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    picture.Freeze();
                    return picture;
                }
            }
            catch (Exception) { return null; }
        }

        // =====================================================================================
        // Settings
        // =====================================================================================

        /// <summary>
        /// The part's section in Settings. Its title is MICROPHONE because the page already has a section SOUND
        /// (the app's own chimes), and two sections with one title would be one too many.
        /// </summary>
        private void AddSoundSettings(StackPanel sp)
        {
            AppSettings st = _c.Settings;
            Section(sp, "MICROPHONE");
            sp.Children.Add(Row("Show when the microphone is in use", "A gold dot on the small island, a ring while it is muted",
                Switch(st.MicDot, v => { st.MicDot = v; _c.Sounds.ApplySettings(); })));
            _c.Sounds.ApplySettings(); // "Restore defaults" builds this row again: the dot follows the switch at once
        }

        // =====================================================================================
        // The dot on the small island (optional, off by default)
        // =====================================================================================

        private Grid _micDot;
        private Ellipse _micDotLive, _micDotMuted;

        /// <summary>
        /// A program started or stopped using the microphone, or it was muted. With the setting off this never adds
        /// anything, so the small island is exactly what it was. Gold and filled = live; a ring = muted (a shape,
        /// not a colour alone).
        /// </summary>
        public void MicDotChanged()
        {
            SoundWatch watch = _c.Sounds;
            bool on = watch != null && watch.MicInUse;
            if (_micDot == null)
            {
                if (!on || _pillView == null) return;
                double h = PillHeight;
                _micDot = new Grid { Width = h * 0.27, Height = h * 0.27, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, h * 0.2, 0), IsHitTestVisible = false };
                _micDotLive = new Ellipse { Width = h * 0.2, Height = h * 0.2 };
                _micDotLive.SetResourceReference(Shape.FillProperty, "Gold");
                _micDotMuted = new Ellipse { StrokeThickness = Math.Max(1, h * 0.055) };
                _micDotMuted.SetResourceReference(Shape.StrokeProperty, "Gold");
                _micDot.Children.Add(_micDotLive);
                _micDot.Children.Add(_micDotMuted);
                _pillView.Children.Add(_micDot);
            }
            _micDot.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on) return;
            _micDotLive.Visibility = watch.MicMuted ? Visibility.Collapsed : Visibility.Visible;
            _micDotMuted.Visibility = watch.MicMuted ? Visibility.Visible : Visibility.Collapsed;
            System.Windows.Automation.AutomationProperties.SetName(_micDot, watch.MicWords);
        }

        // =====================================================================================
        // Music tab: the volume of the program that is playing
        // =====================================================================================

        private StackPanel _pvBox;
        private Slider _pvSlider;
        private TextBlock _pvGlyph;
        private DispatcherTimer _pvFlush;
        private string _pvKey, _pvName = "", _pvSource = "\n";
        private bool _pvMuted, _pvSetting, _pvUnmute;
        private double _pvPending = -1;
        private DateTime _pvReadUtc = DateTime.MinValue, _pvTouchedUtc = DateTime.MinValue;

        /// <summary>A speaker icon and a short slider, to the right of the player's name. Hidden until a player with a sound session plays.</summary>
        private StackPanel BuildPlayerVolume()
        {
            _pvBox = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            _pvGlyph = Glyph(VolumeGlyph(100, false), 12, "Muted");
            _pvGlyph.Width = 16;
            _pvSlider = new Slider { Minimum = 0, Maximum = 100, Width = 86, SmallChange = 2, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0) };
            _pvSlider.SetResourceReference(StyleProperty, "SoftSlider");
            System.Windows.Automation.AutomationProperties.SetName(_pvSlider, PlayerSound.SliderName);
            _pvSlider.ValueChanged += (s, e) => { if (!_pvSetting) PlayerVolumeMoved(e.OldValue, e.NewValue); };
            _pvBox.Children.Add(_pvGlyph);
            _pvBox.Children.Add(_pvSlider);
            return _pvBox;
        }

        /// <summary>
        /// Finds the playing program among the programs that have a sound output open and shows its level. Asked when
        /// the Music tab opens, when another player takes over, and every two seconds while the tab is open (the
        /// volume can be changed elsewhere, and a browser only gets its sound session when it starts to play).
        /// </summary>
        private void RefreshPlayerVolume(bool now)
        {
            if (_pvBox == null) return;
            MediaTrack t = _c.Media.Current;
            bool has = t != null && t.Alive && (t.HasInfo || t.Playing);
            string source = has ? t.Id : "";
            DateTime utc = DateTime.UtcNow;
            if (!now && source == _pvSource && (utc - _pvReadUtc).TotalSeconds < 2) return;
            _pvSource = source;
            _pvReadUtc = utc;
            AppSound app = null;
            if (has && !t.IsSpotifyLight)
            {
                try { app = PlayerSound.Match(t.Id, false, AudioMixer.Apps()); }
                catch (Exception) { }
            }
            if (app == null)
            {
                // nothing plays, the player has no sound session, or it is Spotify's light player (which has its own volume)
                FlushPlayerVolume();
                _pvKey = null;
                if (_pvBox.Visibility != Visibility.Collapsed) { _pvBox.Visibility = Visibility.Collapsed; _mSourceText.MaxWidth = double.PositiveInfinity; }
                return;
            }
            if (_pvKey != app.Key) { FlushPlayerVolume(); _pvTouchedUtc = DateTime.MinValue; }
            _pvKey = app.Key;
            _pvName = t.App;
            if (_pvBox.Visibility != Visibility.Visible)
            {
                _pvBox.Visibility = Visibility.Visible;
                _mSourceText.TextTrimming = TextTrimming.CharacterEllipsis; // a long player name gives way to the slider
                _mSourceText.MaxWidth = 76;
            }
            bool yours = _pvSlider.IsMouseCaptureWithin || _pvPending >= 0 || (utc - _pvTouchedUtc).TotalMilliseconds < 700;
            if (yours) return; // the PC's answer never fights your hand
            double v = PlayerSound.ToSlider(app.Level);
            if (Math.Abs(_pvSlider.Value - v) > 0.4)
            {
                _pvSetting = true;
                try { _pvSlider.Value = v; } finally { _pvSetting = false; }
            }
            PaintPlayerVolume(app.Level, app.Muted);
        }

        private void PaintPlayerVolume(double level, bool muted)
        {
            _pvMuted = muted;
            string glyph = VolumeGlyph(MixerName.Percent(level), muted);
            if (_pvGlyph.Text != glyph) _pvGlyph.Text = glyph;
            string tip = PlayerSound.Tip(_pvName, level, muted);
            if (!Equals(_pvSlider.ToolTip, tip)) { _pvSlider.ToolTip = tip; _pvGlyph.ToolTip = tip; }
            double look = muted ? 0.42 : 1;
            if (Math.Abs(_pvSlider.Opacity - look) > 0.01) _pvSlider.Opacity = look;
        }

        /// <summary>You moved the slider. The change is handed on a moment later, so a drag is a handful of calls, not hundreds.</summary>
        private void PlayerVolumeMoved(double was, double now)
        {
            if (_pvKey == null) return;
            _pvTouchedUtc = DateTime.UtcNow;
            if (PlayerSound.Unmutes(_pvMuted, was, now)) _pvUnmute = true;
            _pvPending = PlayerSound.ToLevel(now);
            PaintPlayerVolume(_pvPending, _pvMuted && !_pvUnmute);
            if (_pvFlush == null)
            {
                _pvFlush = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
                _pvFlush.Tick += (s, e) => FlushPlayerVolume();
            }
            if (!_pvFlush.IsEnabled) _pvFlush.Start();
        }

        private void FlushPlayerVolume()
        {
            if (_pvFlush != null) _pvFlush.Stop();
            if (_pvPending < 0 || _pvKey == null) { _pvPending = -1; _pvUnmute = false; return; }
            double level = _pvPending;
            bool unmute = _pvUnmute;
            _pvPending = -1;
            _pvUnmute = false;
            AudioMixer.Set(_pvKey, level, unmute ? (bool?)false : null);
        }

        // =====================================================================================
        // Tools > Mixer: where the sound goes
        // =====================================================================================

        private readonly DevicePicker _outPicker = new DevicePicker();
        private Grid _outHost;
        private Button _outRow;
        private TextBlock _outValue, _outChevron;
        private StackPanel _outList;
        private bool _outAsked, _mxShown;
        private string _outListSig = "\n";

        /// <summary>
        /// The row under "SOUND GOES TO": the output's name as Windows gives it, and a chevron. A click unfolds the
        /// list of outputs right under it.
        /// </summary>
        private Grid BuildOutputRow()
        {
            var content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            _outValue = Text("", 13, "Cream", FontWeights.Normal, null);
            _outValue.TextTrimming = TextTrimming.CharacterEllipsis;
            _outValue.VerticalAlignment = VerticalAlignment.Center;
            _outValue.Margin = new Thickness(0, 0, 6, 0);
            _outChevron = Glyph(GlyphDown, 9, "Muted");
            _outChevron.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(_outChevron, 1);
            content.Children.Add(_outValue);
            content.Children.Add(_outChevron);
            _outRow = Btn("RowButton", content, null, (s, e) => OutputRowClicked());
            _outRow.Padding = new Thickness(10, 6, 5, 6);
            System.Windows.Automation.AutomationProperties.SetName(_outRow, "Sound goes to");
            // the tooltip (the device's whole name) lives on the host, so it also shows when there is nothing to click.
            // The row's hover reaches a little past the columns, so its text stands exactly under the caption.
            _outHost = new Grid { Margin = new Thickness(-10, 0, -5, 0), Background = System.Windows.Media.Brushes.Transparent };
            _outHost.Children.Add(_outRow);
            return _outHost;
        }

        /// <summary>The list of outputs, unfolded under its row at the top of the scrolling part of the view.</summary>
        private StackPanel BuildOutputList()
        {
            _outList = new StackPanel { Margin = new Thickness(-10, 0, -5, 0), ClipToBounds = true, Visibility = Visibility.Collapsed };
            return _outList;
        }

        /// <summary>The Mixer view came on screen or left it (another view, another tab, the dashboard folded away).</summary>
        private void MixerShown(bool on)
        {
            if (on == _mxShown) return;
            _mxShown = on;
            _c.Sounds.View(on);
            if (on)
            {
                if (!_outAsked) { _outAsked = true; _outPicker.ReadOnly = !AudioMixer.CanSetOutput(); }
                ReadOutputs();
                MicLevelActive(true);
            }
            else
            {
                MicLevelActive(false);
                _outPicker.Close();
                ShowOutputList(false);
            }
        }

        /// <summary>Windows says a sound device came, went or became the default one (all islands are told).</summary>
        public void SoundDevicesChanged()
        {
            if (!_mxShown) return;
            if (_micMeter != null) _micMeter.Reset();
            ReadOutputs();
            _mxSig = "\n";
            RefreshMixer();
        }

        private void ReadOutputs()
        {
            List<SoundDevice> now = null;
            try { now = AudioMixer.Outputs(); }
            catch (Exception) { }
            _outPicker.SetDevices(now);
            PaintOutputRow();
            ShowOutputList(_outPicker.Mode == PickerMode.Open);
        }

        private void PaintOutputRow()
        {
            if (_outRow == null) return;
            DateTime utc = DateTime.UtcNow;
            string value = _outPicker.Value(utc);
            if (_outValue.Text != value) _outValue.Text = value;
            string brush = _outPicker.ShowsRefusal(utc) ? "Gold" : (_outPicker.Mode == PickerMode.NoOutput ? "Muted" : "Cream");
            if (!Equals(_outValue.Tag, brush)) { _outValue.Tag = brush; _outValue.SetResourceReference(TextBlock.ForegroundProperty, brush); }
            bool can = _outPicker.CanOpen;
            if (_outRow.IsHitTestVisible != can) _outRow.IsHitTestVisible = can;
            Visibility chevron = can ? Visibility.Visible : Visibility.Hidden;
            if (_outChevron.Visibility != chevron) _outChevron.Visibility = chevron;
            string glyph = _outPicker.Mode == PickerMode.Open ? GlyphUp : GlyphDown;
            if (_outChevron.Text != glyph) _outChevron.Text = glyph;
            string tip = _outPicker.Tip(utc);
            if (!Equals(_outHost.ToolTip, tip)) _outHost.ToolTip = tip;
        }

        private void OutputRowClicked()
        {
            _outPicker.Toggle();
            if (_outPicker.Mode == PickerMode.Open) ReadOutputs(); // fresh from Windows each time the list unfolds
            else { PaintOutputRow(); ShowOutputList(false); }
            RefreshMixer();
        }

        /// <summary>A click on a device: all sound goes there now. This is the only place a device is ever chosen.</summary>
        private void OutputChosen(string id)
        {
            SoundDevice want = _outPicker.Choose(id);
            if (want != null)
            {
                bool ok = AudioMixer.SetOutput(want);
                _outPicker.Result(want.Id, ok, DateTime.UtcNow);
                if (ok) _c.Volume.Reopen();
            }
            ReadOutputs(); // what Windows says now is what the row shows, whatever the answer was
            _mxSig = "\n";
            RefreshMixer();
        }

        private void ShowOutputList(bool open)
        {
            if (_outList == null) return;
            if (!open)
            {
                _outListSig = "\n";
                _outList.BeginAnimation(MaxHeightProperty, null);
                _outList.BeginAnimation(OpacityProperty, null);
                if (_outList.Visibility != Visibility.Collapsed) { _outList.Visibility = Visibility.Collapsed; _outList.Children.Clear(); }
                return;
            }
            var sig = new System.Text.StringBuilder();
            foreach (SoundDevice d in _outPicker.Devices) sig.Append(d.Id).Append('\t').Append(d.Name).Append('\t').Append(d.IsDefault ? '*' : ' ').Append('\n');
            bool wasOpen = _outList.Visibility == Visibility.Visible;
            if (wasOpen && sig.ToString() == _outListSig) return;
            _outListSig = sig.ToString();
            _outList.Children.Clear();
            foreach (SoundDevice device in _outPicker.Devices)
            {
                SoundDevice d = device;
                var line = new Grid();
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                TextBlock name = Text(d.Name, 13, d.IsDefault ? "Cream" : "Muted", FontWeights.Normal, null);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                name.Margin = new Thickness(0, 0, 6, 0);
                line.Children.Add(name);
                if (d.IsDefault)
                {
                    TextBlock check = Glyph(GlyphCheck, 11, "Sage");
                    check.HorizontalAlignment = HorizontalAlignment.Center;
                    Grid.SetColumn(check, 1);
                    line.Children.Add(check);
                }
                Button b = Btn("RowButton", line, d.IsDefault ? d.Name + " · sound goes here now" : "Send all sound to " + d.Name, (s, e) => OutputChosen(d.Id));
                System.Windows.Automation.AutomationProperties.SetName(b, d.Name);
                b.Padding = new Thickness(10, 6, 5, 6);
                _outList.Children.Add(b);
            }
            _outList.Visibility = Visibility.Visible;
            if (_mxScroll != null) _mxScroll.ScrollToTop();
            if (wasOpen || Reduced) return;
            _outList.Measure(new Size(_outList.ActualWidth > 0 ? _outList.ActualWidth : 312, double.PositiveInfinity));
            double h = _outList.DesiredSize.Height;
            _outList.BeginAnimation(MaxHeightProperty, new DoubleAnimation(0, h, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
            _outList.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { FillBehavior = FillBehavior.Stop });
        }

        // =====================================================================================
        // Tools > Mixer: the microphone
        // =====================================================================================

        private Grid _micRoot;
        private TextBlock _micTitle, _micSub;
        private Border _micFill;
        private Button _micMute;
        private MicState _micState = new MicState();
        private MicMeter _micMeter;
        private DispatcherTimer _micTimer;
        private double _micShown;
        private DateTime _micTickUtc = DateTime.MinValue, _micTouchedUtc = DateTime.MinValue;

        /// <summary>The default microphone: its name, who uses it, its level, a mute button. Same columns as the volume rows.</summary>
        private Grid BuildMicRow()
        {
            _micRoot = new Grid { Margin = new Thickness(0, 9, 0, 0) };
            _micRoot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _micRoot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _micRoot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // a microphone's name is long ("Microphone (Realtek(R) Audio)"): it has the whole line up to the button, and
            // the level sits under it, beside the words that say who is using it
            _micTitle = Text(MicText.Title, 13, "Cream", FontWeights.Normal, null);
            _micTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            _micTitle.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumnSpan(_micTitle, 2);
            _micSub = Text("", 11, "Muted", FontWeights.Normal, null);
            _micSub.TextTrimming = TextTrimming.CharacterEllipsis;
            _micSub.VerticalAlignment = VerticalAlignment.Bottom;
            _micRoot.MinHeight = 32;
            _micRoot.Children.Add(_micTitle);
            _micRoot.Children.Add(_micSub);

            // the level: the sliders' track without a handle, because it is shown, not set
            var bar = new Grid { Width = MixBarWidth, Height = 15, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 0, 0), ToolTip = "How loud the microphone is right now" };
            var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center };
            track.SetResourceReference(Border.BackgroundProperty, "Track");
            _micFill = new Border { Height = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            _micFill.SetResourceReference(Border.BackgroundProperty, "Sage");
            bar.Children.Add(track);
            bar.Children.Add(_micFill);
            System.Windows.Automation.AutomationProperties.SetName(bar, "Microphone level");
            Grid.SetColumn(bar, 1);
            _micRoot.Children.Add(bar);

            _micMute = Btn("Icon", GlyphMic, MicText.MuteTip(false), (s, e) => MicMuteClicked());
            _micMute.Width = _micMute.Height = 30;
            _micMute.FontSize = 12;
            _micMute.Margin = new Thickness(6, 0, 0, 0);
            _micMute.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_micMute, 2);
            _micRoot.Children.Add(_micMute);
            return _micRoot;
        }

        /// <summary>About once a second while the Mixer is open: the name, the mute and who is using the microphone.</summary>
        private void RefreshMic()
        {
            if (_micRoot == null) return;
            MicState m;
            try { m = AudioMixer.Mic(); }
            catch (Exception) { m = new MicState(); }
            if ((DateTime.UtcNow - _micTouchedUtc).TotalMilliseconds < 700) m.Muted = _micState.Muted; // your click is not undone by an answer that was already on its way
            _micState = m;
            PaintMic();
        }

        private void PaintMic()
        {
            MicState m = _micState;
            string title = m.Present && !string.IsNullOrEmpty(m.Name) ? m.Name : MicText.Title;
            if (_micTitle.Text != title) { _micTitle.Text = title; _micTitle.ToolTip = title.Length > 36 ? title : null; }
            string sub = MicText.Status(m.Present, m.Muted, m.Users);
            if (_micSub.Text != sub) _micSub.Text = sub;
            string all = MicText.StatusAll(m.Present, m.Muted, m.Users);
            if (!Equals(_micSub.ToolTip, all)) _micSub.ToolTip = all;
            double dim = m.Present ? 1 : 0.4;
            if (_micRoot.Opacity != dim) _micRoot.Opacity = dim;
            if (_micMute.IsEnabled != m.Present) _micMute.IsEnabled = m.Present;
            string glyph = m.Present && m.Muted ? GlyphMicOff : GlyphMic;
            if (!Equals(_micMute.Content, glyph)) _micMute.Content = glyph;
            string tip = MicText.MuteTip(m.Present && m.Muted);
            if (!Equals(_micMute.ToolTip, tip))
            {
                _micMute.ToolTip = tip;
                System.Windows.Automation.AutomationProperties.SetName(_micMute, tip);
            }
        }

        /// <summary>A click on the microphone button: the only place the microphone is ever muted or un-muted.</summary>
        private void MicMuteClicked()
        {
            if (!_micState.Present) return;
            bool? now = _c.Sounds.MuteMic(_micState, null);
            if (now.HasValue)
            {
                _micTouchedUtc = DateTime.UtcNow;
                _micState.Muted = now.Value;
                PaintMic();
            }
            else RefreshMic(); // it was unplugged in the meantime
        }

        /// <summary>The level bar only lives while the Mixer view is on screen.</summary>
        private void MicLevelActive(bool on)
        {
            if (on)
            {
                if (_micMeter == null) _micMeter = new MicMeter();
                if (_micTimer == null)
                {
                    _micTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(60) };
                    _micTimer.Tick += (s, e) => MicLevelTick();
                }
                _micTickUtc = DateTime.UtcNow;
                _micTimer.Start();
                return;
            }
            if (_micTimer != null) _micTimer.Stop();
            if (_micMeter != null) { _micMeter.Dispose(); _micMeter = null; }
            _micShown = 0;
            if (_micFill != null) _micFill.Width = 0;
        }

        private void MicLevelTick()
        {
            if (_micMeter == null || _micFill == null) return;
            DateTime utc = DateTime.UtcNow;
            double dt = (utc - _micTickUtc).TotalSeconds;
            _micTickUtc = utc;
            double peak = _micState.Present && !_micState.Muted ? _micMeter.Peak() : 0;
            _micShown = MicLevel.Next(_micShown, peak, dt);
            double w = Math.Round(_micShown * MixBarWidth * 2) / 2;
            if (Math.Abs(_micFill.Width - w) > 0.01) _micFill.Width = w;
        }
    }
}
