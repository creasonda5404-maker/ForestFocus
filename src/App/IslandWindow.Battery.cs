using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Wireless batteries, shown under the tiles of the Tools tab's PC view: one quiet row of two "halves" per two
    /// devices, built like the halves of the network card and lined up with its text. Nothing here can be clicked.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        /// <summary>One device: its kind icon, then level, battery icon and a state word, and its name below.</summary>
        private sealed class BatteryHalf
        {
            public StackPanel Root;
            public TextBlock Kind, Value, Icon, State, Name;
        }

        private Grid _batGrid;
        private readonly List<BatteryHalf> _batHalves = new List<BatteryHalf>();

        /// <summary>The section that sits under the network card. It takes no room while there is nothing to show.</summary>
        private FrameworkElement BuildBatterySection()
        {
            // inset 15 like the network card's own text; the bottom margin of -8 lets one row end inside the view
            _batGrid = new Grid { Margin = new Thickness(15, 12, 15, -8), Visibility = Visibility.Collapsed };
            _batGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _batGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _batHalves.Clear();
            RefreshBattery();
            return _batGrid;
        }

        private BatteryHalf NewBatteryHalf(int index)
        {
            var h = new BatteryHalf();
            // the (invisible) background makes the whole half answer to the mouse, so its tooltip shows anywhere on it
            h.Root = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Height = 34 };
            h.Root.Margin = new Thickness(index % 2 == 0 ? 0 : 5, index < 2 ? 0 : 8, index % 2 == 0 ? 5 : 0, 0);
            h.Kind = Glyph("", 13, "Sage");
            h.Kind.Margin = new Thickness(0, 0, 10, 0);
            // a fixed width: a horizontal panel would give the name endless room and its ellipsis would never show
            var texts = new StackPanel { Width = 123 };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            h.Value = Num(14.5, "Cream", FontWeights.SemiBold);
            h.Icon = Glyph("", 12, "Muted");
            h.Icon.Margin = new Thickness(6, 1, 0, 0);
            h.State = Text("", 11, "Muted", FontWeights.Normal, null);
            h.State.VerticalAlignment = VerticalAlignment.Bottom;
            h.State.Margin = new Thickness(5, 0, 0, 1); // sits on the value's baseline
            line.Children.Add(h.Value);
            line.Children.Add(h.Icon);
            line.Children.Add(h.State);
            h.Name = Text("", 11, "Muted", FontWeights.Normal, null);
            h.Name.TextTrimming = TextTrimming.CharacterEllipsis;
            texts.Children.Add(line);
            texts.Children.Add(h.Name);
            h.Root.Children.Add(h.Kind);
            h.Root.Children.Add(texts);
            while (_batGrid.RowDefinitions.Count <= index / 2) _batGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(h.Root, index / 2);
            Grid.SetColumn(h.Root, index % 2);
            _batGrid.Children.Add(h.Root);
            return h;
        }

        private static void SetText(TextBlock t, string s) { if (t.Text != s) t.Text = s; }

        private static void SetBrush(TextBlock t, string key)
        {
            if (!Equals(t.Tag, key)) { t.Tag = key; t.SetResourceReference(TextBlock.ForegroundProperty, key); }
        }

        private static void ShowBattery(BatteryHalf h, BatteryDevice d, int lowPercent, DateTime nowUtc)
        {
            bool asleep = !d.Connected && !d.Reading, low = BatteryText.IsLow(d, lowPercent), charging = d.Connected && d.Charging && !d.Reading;
            string state = BatteryText.State(d, lowPercent), kind = BatteryText.KindWord(d);
            SetText(h.Kind, BatteryText.KindGlyph(d));
            SetText(h.Value, BatteryText.Value(d));
            SetBrush(h.Value, asleep ? "Muted" : "Cream"); // asleep or off: still readable, but clearly not "now"
            SetText(h.Icon, BatteryText.Glyph(d));
            SetBrush(h.Icon, low ? "Gold" : charging ? "Sage" : "Muted");
            double dim = d.Reading ? 0.6 : 1;
            if (Math.Abs(h.Icon.Opacity - dim) > 0.001) h.Icon.Opacity = dim;
            SetText(h.State, state);
            SetBrush(h.State, state == "low" ? "Gold" : "Muted");
            FontWeight weight = state == "low" ? FontWeights.SemiBold : FontWeights.Normal;
            if (h.State.FontWeight != weight) h.State.FontWeight = weight;
            Visibility stateShown = state.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (h.State.Visibility != stateShown) h.State.Visibility = stateShown;
            SetText(h.Name, string.IsNullOrEmpty(d.Name) ? (kind.Length == 0 ? "Wireless device" : kind) : d.Name);
            string tip = BatteryText.Tip(d, lowPercent, nowUtc);
            if (!Equals(h.Root.ToolTip, tip)) h.Root.ToolTip = tip;
        }

        /// <summary>About once a second while the PC view is on screen, and at once when it opens. Changes only what differs.</summary>
        private void RefreshBattery()
        {
            if (_batGrid == null) return;
            AppSettings st = _c.Settings;
            List<BatteryDevice> list = st.BatteryWatch ? BatteryText.Ordered(_c.Battery.Devices(), st.BatteryLowPercent) : new List<BatteryDevice>();
            while (_batHalves.Count > list.Count)
            {
                _batGrid.Children.Remove(_batHalves[_batHalves.Count - 1].Root);
                _batHalves.RemoveAt(_batHalves.Count - 1);
            }
            while (_batHalves.Count < list.Count) _batHalves.Add(NewBatteryHalf(_batHalves.Count));
            while (_batGrid.RowDefinitions.Count > (list.Count + 1) / 2) _batGrid.RowDefinitions.RemoveAt(_batGrid.RowDefinitions.Count - 1);
            DateTime now = TestArgs.UtcNow;
            for (int i = 0; i < list.Count; i++) ShowBattery(_batHalves[i], list[i], st.BatteryLowPercent, now);
            Visibility want = list.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (_batGrid.Visibility == want) return;
            _batGrid.Visibility = want;
            // the first device shows up while you are looking: it fades in once
            if (want == Visibility.Visible && !Reduced && _toolShown == "PC")
                _batGrid.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { FillBehavior = FillBehavior.Stop });
        }

        /// <summary>The PC view came on screen / left it.</summary>
        private void BatteryActive(bool on)
        {
            _c.Battery.Viewing(this, on);
            // test runs: --battery-end shows the end of a list that is long enough to scroll
            if (!on || TestArgs.Get("battery-end") == null) return;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
            {
                DependencyObject p = _batGrid;
                while (p != null && !(p is ScrollViewer)) p = VisualTreeHelper.GetParent(p);
                var sv = p as ScrollViewer;
                if (sv != null) sv.ScrollToEnd();
            }));
        }

        /// <summary>The battery service has a new reading: the section follows, and the PC chip gets its dot while a device is low.</summary>
        public void BatteryChanged()
        {
            RefreshBattery();
            AppSettings st = _c.Settings;
            string why = st.BatteryWatch ? BatteryText.Attention(_c.Battery.Devices(), st.BatteryLowPercent) : null;
            ToolAttention("PC", why != null, why);
        }

        /// <summary>The two rows of the Settings tab.</summary>
        private void AddBatterySettings(StackPanel sp)
        {
            AppSettings st = _c.Settings;
            Section(sp, "WIRELESS DEVICES");
            Grid notice = Row("Low battery message", "Shows on the island when a device drops to " + st.BatteryLowPercent + "%", Switch(st.BatteryLowNotice, v => st.BatteryLowNotice = v));
            Action dim = () => { notice.IsEnabled = st.BatteryWatch; notice.Opacity = st.BatteryWatch ? 1 : 0.45; };
            sp.Children.Add(Row("Show battery levels", "Under the tiles in Tools > PC", Switch(st.BatteryWatch, v =>
            {
                st.BatteryWatch = v;
                dim();
                _c.Battery.SettingsChanged();
                foreach (IslandWindow w in _mgr.Windows) w.BatteryChanged();
            })));
            sp.Children.Add(notice);
            dim();
            _c.Battery.SettingsChanged(); // "Restore defaults" builds these rows again: the service follows the switch at once
        }
    }
}
