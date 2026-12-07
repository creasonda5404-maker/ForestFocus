using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Tools > Mixer: how loud the PC and each program is. The microphone's row and the row "Sound goes to" are
    /// built in IslandWindow.Sound.cs.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private sealed class MixRow
        {
            public string Key, Name;
            public Grid Root;
            public TextBlock Sub;
            public Slider Slider;
            public Button Mute;
            public bool Muted, Active;
            public double Shown = -1;       // the level the slider was last set to from the PC's answer (0..100)
            public DateTime TouchedUtc;     // when you last moved or pressed it: the PC's answer never fights your hand
        }
        private MixRow _mxMaster;
        private readonly List<MixRow> _mxRows = new List<MixRow>();
        private readonly Dictionary<string, double> _mxPending = new Dictionary<string, double>(); // key -> level waiting to be set
        private readonly HashSet<string> _mxUnmute = new HashSet<string>();
        private StackPanel _mxStack;
        private ScrollViewer _mxScroll;
        private TextBlock _mxInfo, _mxCaption;
        private DispatcherTimer _mxFlush;
        private string _mxSig = "\n";
        private bool _mxSetting;

        private Grid BuildMixerView()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // the PC's own volume and, under it, the microphone, in a card of their own
            _mxMaster = NewMixRow(AudioMixer.MasterKey, "This PC", "everything", null);
            _mxMaster.Root.Margin = new Thickness(0);
            var devices = new StackPanel();
            devices.Children.Add(_mxMaster.Root);
            devices.Children.Add(BuildMicRow());
            var card = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 9, 9, 9), BorderThickness = new Thickness(1), Margin = new Thickness(0, 2, 0, 0), Child = devices };
            card.SetResourceReference(Border.BackgroundProperty, "Surface");
            card.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            g.Children.Add(card);

            // where the sound goes, then one line per program
            var body = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            Grid.SetRow(body, 1);
            // the lines sit in the same columns as the card above: names under "This PC", sliders under its slider
            var list = new StackPanel { Margin = new Thickness(15, 0, 18, 14) };
            list.Children.Add(Caption("SOUND GOES TO"));
            list.Children.Add(BuildOutputRow());
            list.Children.Add(BuildOutputList());
            _mxCaption = Caption("PROGRAMS");
            _mxCaption.Margin = new Thickness(0, 9, 0, 2);
            list.Children.Add(_mxCaption);
            _mxStack = new StackPanel();
            list.Children.Add(_mxStack);
            _mxScroll = Scroller(list);
            _mxScroll.ScrollChanged += (s, e) =>
            {
                // the scroll bar takes 6 px when it appears; the lines must not jump sideways because of it
                double right = _mxScroll.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 12 : 18;
                if (list.Margin.Right != right) list.Margin = new Thickness(15, 0, right, 14);
            };
            body.Children.Add(_mxScroll);
            _mxInfo = Note("", 12.5, "Muted");
            _mxInfo.TextAlignment = TextAlignment.Center;
            _mxInfo.VerticalAlignment = VerticalAlignment.Center;
            _mxInfo.Margin = new Thickness(18, 0, 18, 30);
            _mxInfo.Visibility = Visibility.Collapsed;
            body.Children.Add(_mxInfo);
            g.Children.Add(body);
            // the microphone's level, Windows' device notice and the list of outputs only live while this view is on screen
            g.IsVisibleChanged += (s, e) => MixerShown(g.IsVisible);
            Closed += (s, e) => MixerShown(false); // an island that goes away (a monitor was unplugged) leaves nothing running
            return g;
        }

        /// <summary>
        /// A name with its level underneath, a slider and a mute button: one program, or the PC itself. A program has
        /// its icon in front (<paramref name="file"/> is where it lives, "" = not known); null = no icon, the PC.
        /// </summary>
        private MixRow NewMixRow(string key, string name, string spoken, string file)
        {
            var r = new MixRow { Key = key, Name = name };
            r.Root = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            r.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            r.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            r.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock title = Text(name, 13, "Cream", FontWeights.Normal, null);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            if (name.Length > 18) title.ToolTip = name;
            r.Sub = Text("", 11, "Muted", FontWeights.Normal, null);
            texts.Children.Add(title);
            texts.Children.Add(r.Sub);
            if (file == null) r.Root.Children.Add(texts);
            else
            {
                var line = new DockPanel();
                Grid icon = ProgramIcon(file);
                DockPanel.SetDock(icon, Dock.Left);
                line.Children.Add(icon);
                line.Children.Add(texts);
                r.Root.Children.Add(line);
            }

            r.Slider = new Slider { Minimum = 0, Maximum = 100, Width = 120, SmallChange = 2, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            r.Slider.SetResourceReference(StyleProperty, "SoftSlider");
            System.Windows.Automation.AutomationProperties.SetName(r.Slider, "Volume of " + spoken);
            r.Slider.ValueChanged += (s, e) => { if (!_mxSetting) MixerMoved(r, e.OldValue, e.NewValue); };
            Grid.SetColumn(r.Slider, 1);
            r.Root.Children.Add(r.Slider);

            r.Mute = Btn("Icon", "", "Mute " + spoken, (s, e) => MixerMuteClicked(r));
            r.Mute.Width = r.Mute.Height = 30;
            r.Mute.FontSize = 12;
            r.Mute.Margin = new Thickness(6, 0, 0, 0);
            r.Mute.VerticalAlignment = VerticalAlignment.Center;
            r.Mute.Tag = spoken;
            Grid.SetColumn(r.Mute, 2);
            r.Root.Children.Add(r.Mute);
            return r;
        }

        /// <summary>Shows a level, mute and "playing" on a row. Never moves the slider: that is the caller's decision.</summary>
        private void PaintMixRow(MixRow r, double level, bool muted, bool active)
        {
            r.Muted = muted;
            r.Active = active;
            string sub = MixerName.Status(level, muted, active && r.Key != AudioMixer.MasterKey);
            if (r.Sub.Text != sub) r.Sub.Text = sub;
            int pct = MixerName.Percent(level);
            string glyph = VolumeGlyph(pct, muted);
            if (!Equals(r.Mute.Content, glyph)) r.Mute.Content = glyph;
            string tip = (muted ? "Unmute " : "Mute ") + (string)r.Mute.Tag;
            if (!Equals(r.Mute.ToolTip, tip))
            {
                r.Mute.ToolTip = tip;
                System.Windows.Automation.AutomationProperties.SetName(r.Mute, tip);
            }
            double look = muted ? 0.42 : 1;
            if (Math.Abs(r.Slider.Opacity - look) > 0.01) r.Slider.Opacity = look;
        }

        /// <summary>Puts the PC's answer on a row, unless your hand is on it right now.</summary>
        private void ShowMixRow(MixRow r, double level, bool muted, bool active)
        {
            bool yours = r.Slider.IsMouseCaptureWithin || _mxPending.ContainsKey(r.Key) || (DateTime.UtcNow - r.TouchedUtc).TotalMilliseconds < 700;
            if (yours) return;
            double v = Math.Round(Math.Max(0, Math.Min(1, level)) * 100);
            if (Math.Abs(r.Slider.Value - v) > 0.4)
            {
                _mxSetting = true;
                try { r.Slider.Value = v; } finally { _mxSetting = false; }
            }
            r.Shown = v;
            PaintMixRow(r, level, muted, active);
        }

        /// <summary>You moved a slider. The change is handed to Windows a moment later, so a drag is a handful of calls, not hundreds.</summary>
        private void MixerMoved(MixRow r, double was, double now)
        {
            r.TouchedUtc = DateTime.UtcNow;
            double level = Math.Max(0, Math.Min(1, now / 100.0));
            bool unmute = r.Muted && now > was; // turning a muted program up means you want to hear it
            if (unmute) _mxUnmute.Add(r.Key);
            _mxPending[r.Key] = level;
            PaintMixRow(r, level, r.Muted && !unmute, r.Active);
            if (_mxFlush == null)
            {
                _mxFlush = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
                _mxFlush.Tick += (s, e) => FlushMixer();
            }
            if (!_mxFlush.IsEnabled) _mxFlush.Start();
        }

        private void FlushMixer()
        {
            if (_mxFlush != null) _mxFlush.Stop();
            if (_mxPending.Count == 0) return;
            var todo = new List<KeyValuePair<string, double>>(_mxPending);
            _mxPending.Clear();
            foreach (KeyValuePair<string, double> kv in todo)
            {
                bool? mute = _mxUnmute.Remove(kv.Key) ? (bool?)false : null;
                if (kv.Key == AudioMixer.MasterKey) AudioMixer.SetMaster(_c.Volume, kv.Value, mute);
                else AudioMixer.Set(kv.Key, kv.Value, mute);
            }
        }

        private void MixerMuteClicked(MixRow r)
        {
            FlushMixer();
            r.TouchedUtc = DateTime.UtcNow;
            bool want = !r.Muted;
            bool ok = r.Key == AudioMixer.MasterKey ? AudioMixer.SetMaster(_c.Volume, null, want) : AudioMixer.Set(r.Key, null, want);
            if (ok) PaintMixRow(r, r.Slider.Value / 100.0, want, r.Active);
            else { r.TouchedUtc = DateTime.MinValue; _mxSig = "\n"; RefreshMixer(); } // it closed in the meantime
        }

        private void RefreshMixer()
        {
            if (_mxMaster == null) return;
            RefreshMic();
            PaintOutputRow();
            double level;
            bool muted;
            bool hasOutput = _c.Volume.Get(out level, out muted);
            List<AppSound> apps = hasOutput ? AudioMixer.Apps() : null;
            if (apps == null) hasOutput = false;

            double dim = hasOutput ? 1 : 0.4;
            if (_mxMaster.Root.Opacity != dim) _mxMaster.Root.Opacity = dim;
            if (_mxMaster.Slider.IsEnabled != hasOutput) { _mxMaster.Slider.IsEnabled = hasOutput; _mxMaster.Mute.IsEnabled = hasOutput; }
            if (hasOutput) ShowMixRow(_mxMaster, level, muted, false);
            else if (_mxMaster.Sub.Text != "No sound output") _mxMaster.Sub.Text = "No sound output";

            string info = !hasOutput ? "Plug in speakers or headphones and the programs that play sound show up here."
                : (apps.Count == 0 ? "Nothing has the speakers open right now. A program shows up here as soon as it plays a sound." : null);
            if (_mxInfo.Text != (info ?? "")) _mxInfo.Text = info ?? "";
            // while the list of outputs is unfolded it has the place of the note
            bool choosing = _outPicker.Mode == PickerMode.Open;
            _mxInfo.Visibility = info != null && !choosing ? Visibility.Visible : Visibility.Collapsed;
            _mxScroll.Visibility = hasOutput ? Visibility.Visible : Visibility.Collapsed;
            _mxCaption.Visibility = _mxStack.Visibility = info == null ? Visibility.Visible : Visibility.Collapsed;
            if (info != null) { if (!_mxStack.IsMouseCaptureWithin) { _mxStack.Children.Clear(); _mxRows.Clear(); _mxSig = "\n"; } return; }

            // the rows are rebuilt only when a program comes or goes, and never under a slider you are holding
            var sb = new System.Text.StringBuilder();
            foreach (AppSound a in apps) sb.Append(a.Key).Append('\t').Append(a.Name).Append('\n');
            string sig = sb.ToString();
            if (sig != _mxSig && !_mxStack.IsMouseCaptureWithin)
            {
                _mxSig = sig;
                var old = new Dictionary<string, MixRow>();
                foreach (MixRow r in _mxRows) old[r.Key] = r;
                _mxStack.Children.Clear();
                _mxRows.Clear();
                foreach (AppSound a in apps)
                {
                    MixRow r;
                    if (!old.TryGetValue(a.Key, out r) || r.Name != a.Name) r = NewMixRow(a.Key, a.Name, a.Name, a.Path ?? "");
                    _mxRows.Add(r);
                    _mxStack.Children.Add(r.Root);
                }
            }
            foreach (MixRow r in _mxRows)
            {
                AppSound a = null;
                foreach (AppSound x in apps) if (x.Key == r.Key) { a = x; break; }
                if (a != null) ShowMixRow(r, a.Level, a.Muted, a.Active);
            }
        }
    }
}
