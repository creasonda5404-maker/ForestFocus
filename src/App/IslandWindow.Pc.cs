using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Brightness, disks and top programs: three quiet lists under the tiles of Tools > PC, lined up with the text
    /// of the network card above them. A section takes no room while it has nothing to show. Also the part's row in
    /// Settings and the level of the "Set brightness" rule.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private sealed class PcLevelRow
        {
            public string Id, Title;
            public Grid Root;
            public TextBlock Sub;
            public Slider Slider;
            public DateTime TouchedUtc;     // when you last moved it: the monitor's answer never fights your hand
        }

        private sealed class PcDiskRow
        {
            public Grid Root;
            public TextBlock Letter, Line;
            public Border Fill;
        }

        private sealed class PcProgramRow
        {
            public Grid Root;
            public TextBlock Name, Size;
        }

        private const double PcBarWidth = 132;  // sliders and disk bars share one column

        private StackPanel _pcMore, _pcLevels, _pcDiskList, _pcProgramList;
        private TextBlock _pcLevelCap, _pcLevelNote, _pcDiskCap, _pcProgramCap;
        private readonly List<PcLevelRow> _pcLevelRows = new List<PcLevelRow>();
        private readonly List<PcDiskRow> _pcDiskRows = new List<PcDiskRow>();
        private readonly List<PcProgramRow> _pcProgramRows = new List<PcProgramRow>();
        private bool _pcSetting, _pcCloseHooked;

        private static TextBlock PcCaption(string title)
        {
            TextBlock t = Caption(title);
            t.Margin = new Thickness(0, 16, 0, 3);
            t.Visibility = Visibility.Collapsed;
            return t;
        }

        /// <summary>What sits under the network card and the wireless devices. Empty (and without height) until there is something to list.</summary>
        private FrameworkElement BuildPcMore()
        {
            _pcMore = new StackPanel { Margin = new Thickness(15, 0, 15, 0), Visibility = Visibility.Collapsed };
            _pcLevelCap = PcCaption("BRIGHTNESS");
            _pcLevelNote = Text("Paused while a game is open", 12.5, "Muted", FontWeights.Normal, null);
            _pcLevelNote.Margin = new Thickness(0, 3, 0, 3);
            _pcLevelNote.Visibility = Visibility.Collapsed;
            _pcLevels = new StackPanel();
            _pcDiskCap = PcCaption("DISKS");
            _pcDiskList = new StackPanel();
            _pcProgramCap = PcCaption("MOST MEMORY");
            _pcProgramList = new StackPanel();
            foreach (UIElement el in new UIElement[] { _pcLevelCap, _pcLevelNote, _pcLevels, _pcDiskCap, _pcDiskList, _pcProgramCap, _pcProgramList })
                _pcMore.Children.Add(el);
            _pcLevelRows.Clear();
            _pcDiskRows.Clear();
            _pcProgramRows.Clear();
            return _pcMore;
        }

        private static void PcShow(UIElement el, bool on)
        {
            Visibility v = on ? Visibility.Visible : Visibility.Collapsed;
            if (el.Visibility != v) el.Visibility = v;
        }

        /// <summary>The service has something new, or a second has passed. Changes only what differs.</summary>
        private void RefreshPcMore()
        {
            if (_pcMore == null) return;
            PcService pc = _c.Pc;
            bool paused = pc.ShowPaused;
            IList<BrightnessBoard.Row> monitors = paused || !pc.On ? new List<BrightnessBoard.Row>() : pc.Monitors;
            PaintLevels(monitors);
            PcShow(_pcLevelCap, paused || monitors.Count > 0);
            PcShow(_pcLevelNote, paused);
            PaintDisks(pc.Disks);
            PcShow(_pcDiskCap, pc.Disks.Count > 0);
            PaintPrograms(pc.Programs);
            PcShow(_pcProgramCap, pc.Programs.Count > 0);
            PcShow(_pcMore, paused || monitors.Count > 0 || pc.Disks.Count > 0 || pc.Programs.Count > 0);
            // the wireless devices above end 8 px inside their own bottom edge: give that back while they are shown
            double top = _batGrid != null && _batGrid.Visibility == Visibility.Visible ? 8 : 0;
            if (Math.Abs(_pcMore.Margin.Top - top) > 0.01) _pcMore.Margin = new Thickness(15, top, 15, 0);
            if (TestArgs.Get("pc-end") != null) PcScrollToEnd();
        }

        // ------------------------------------------------------------ brightness

        private PcLevelRow NewPcLevelRow(BrightnessBoard.Row m)
        {
            var r = new PcLevelRow { Id = m.Id, Title = m.Name };
            r.Root = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            r.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            r.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock title = Text(m.Name, 13, "Cream", FontWeights.Normal, null);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            if (m.Name.Length > 18) title.ToolTip = m.Name;
            r.Sub = Text("", 11, "Muted", FontWeights.Normal, null);
            texts.Children.Add(title);
            texts.Children.Add(r.Sub);
            r.Root.Children.Add(texts);

            r.Slider = new Slider { Minimum = 0, Maximum = 100, Width = PcBarWidth, SmallChange = 1, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Value = m.Percent };
            r.Slider.SetResourceReference(StyleProperty, "SoftSlider");
            AutomationProperties.SetName(r.Slider, "Brightness of " + m.Name);
            r.Slider.ValueChanged += (s, e) =>
            {
                if (_pcSetting) return;
                r.TouchedUtc = DateTime.UtcNow;
                int percent = (int)Math.Round(e.NewValue);
                SetText(r.Sub, percent.ToString(CultureInfo.InvariantCulture) + "%");
                _c.Pc.Slide(r.Id, percent);
            };
            Grid.SetColumn(r.Slider, 1);
            r.Root.Children.Add(r.Slider);
            return r;
        }

        private void PaintLevels(IList<BrightnessBoard.Row> monitors)
        {
            // the rows are built again only when a monitor comes or goes, and never under a slider you are holding
            bool same = monitors.Count == _pcLevelRows.Count;
            for (int i = 0; same && i < monitors.Count; i++) same = monitors[i].Id == _pcLevelRows[i].Id && monitors[i].Name == _pcLevelRows[i].Title;
            if (!same && !_pcLevels.IsMouseCaptureWithin)
            {
                _pcLevels.Children.Clear();
                _pcLevelRows.Clear();
                foreach (BrightnessBoard.Row m in monitors)
                {
                    PcLevelRow r = NewPcLevelRow(m);
                    _pcLevelRows.Add(r);
                    _pcLevels.Children.Add(r.Root);
                }
            }
            DateTime now = DateTime.UtcNow;
            foreach (PcLevelRow r in _pcLevelRows)
            {
                BrightnessBoard.Row m = null;
                foreach (BrightnessBoard.Row x in monitors) if (x.Id == r.Id) { m = x; break; }
                if (m == null) continue;
                bool yours = r.Slider.IsMouseCaptureWithin || (now - r.TouchedUtc).TotalMilliseconds < 1500;
                if (!yours && Math.Abs(r.Slider.Value - m.Percent) > 0.4)
                {
                    _pcSetting = true;
                    try { r.Slider.Value = m.Percent; } finally { _pcSetting = false; }
                }
                SetText(r.Sub, ((int)Math.Round(r.Slider.Value)).ToString(CultureInfo.InvariantCulture) + "%");
            }
        }

        // ------------------------------------------------------------ disks

        private static PcDiskRow NewPcDiskRow()
        {
            var r = new PcDiskRow();
            // the (invisible) background makes the whole row answer to the mouse, so its tooltip shows anywhere on it
            r.Root = new Grid { Margin = new Thickness(0, 5, 0, 5), Background = Brushes.Transparent };
            r.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            r.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            r.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            r.Letter = Text("", 13, "Cream", FontWeights.Normal, null);
            r.Letter.VerticalAlignment = VerticalAlignment.Center;
            r.Root.Children.Add(r.Letter);
            r.Line = Text("", 11.5, "Muted", FontWeights.Normal, null);
            r.Line.TextTrimming = TextTrimming.CharacterEllipsis;
            r.Line.VerticalAlignment = VerticalAlignment.Center;
            r.Line.Margin = new Thickness(0, 1, 0, 0);
            Grid.SetColumn(r.Line, 1);
            r.Root.Children.Add(r.Line);
            var bar = new Grid { Width = PcBarWidth, Height = 5, Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var track = new Border { CornerRadius = new CornerRadius(2.5) };
            track.SetResourceReference(Border.BackgroundProperty, "Track");
            r.Fill = new Border { CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            bar.Children.Add(track);
            bar.Children.Add(r.Fill);
            Grid.SetColumn(bar, 2);
            r.Root.Children.Add(bar);
            return r;
        }

        private void PaintDisks(IList<DiskInfo> disks)
        {
            while (_pcDiskRows.Count > disks.Count)
            {
                _pcDiskList.Children.Remove(_pcDiskRows[_pcDiskRows.Count - 1].Root);
                _pcDiskRows.RemoveAt(_pcDiskRows.Count - 1);
            }
            while (_pcDiskRows.Count < disks.Count)
            {
                PcDiskRow r = NewPcDiskRow();
                _pcDiskRows.Add(r);
                _pcDiskList.Children.Add(r.Root);
            }
            for (int i = 0; i < disks.Count; i++)
            {
                DiskInfo d = disks[i];
                PcDiskRow r = _pcDiskRows[i];
                bool low = DiskText.IsLow(d);
                SetText(r.Letter, DiskText.Letter(d.Name));
                SetText(r.Line, DiskText.Line(d));
                SetBrush(r.Line, low ? "Gold" : "Muted");
                string fill = low ? "Gold" : "RingBrush";
                if (!Equals(r.Fill.Tag, fill)) { r.Fill.Tag = fill; r.Fill.SetResourceReference(Border.BackgroundProperty, fill); }
                double width = Math.Round(PcBarWidth * DiskText.Used(d));
                if (Math.Abs(r.Fill.Width - width) > 0.01) r.Fill.Width = width;
                string tip = DiskText.Tip(d);
                if (!Equals(r.Root.ToolTip, tip)) r.Root.ToolTip = tip;
            }
        }

        // ------------------------------------------------------------ the programs that use the most memory

        private static PcProgramRow NewPcProgramRow()
        {
            var r = new PcProgramRow();
            r.Root = new Grid { Margin = new Thickness(0, 4, 0, 4), Background = Brushes.Transparent };
            r.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            r.Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            r.Name = Text("", 13, "Cream", FontWeights.Normal, null);
            r.Name.TextTrimming = TextTrimming.CharacterEllipsis;
            r.Root.Children.Add(r.Name);
            r.Size = Num(12.5, "Muted", FontWeights.Normal);
            r.Size.Margin = new Thickness(12, 0, 0, 0);
            r.Size.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(r.Size, 1);
            r.Root.Children.Add(r.Size);
            return r;
        }

        private void PaintPrograms(IList<ProgramUse> programs)
        {
            while (_pcProgramRows.Count > programs.Count)
            {
                _pcProgramList.Children.Remove(_pcProgramRows[_pcProgramRows.Count - 1].Root);
                _pcProgramRows.RemoveAt(_pcProgramRows.Count - 1);
            }
            while (_pcProgramRows.Count < programs.Count)
            {
                PcProgramRow r = NewPcProgramRow();
                _pcProgramRows.Add(r);
                _pcProgramList.Children.Add(r.Root);
            }
            for (int i = 0; i < programs.Count; i++)
            {
                ProgramUse p = programs[i];
                PcProgramRow r = _pcProgramRows[i];
                SetText(r.Name, p.Name);
                SetText(r.Size, SizeText.Of(p.Bytes));
                string tip = TopPrograms.Tip(p);
                if (!Equals(r.Root.ToolTip, tip)) r.Root.ToolTip = tip;
            }
        }

        // ------------------------------------------------------------ the view comes and goes

        /// <summary>
        /// The PC view came on screen / left it: readings are only made in between. An island that closes while it
        /// shows the view (its screen was unplugged) leaves it too, so the next opening counts as a new one.
        /// </summary>
        private void PcMoreActive(bool on)
        {
            if (on && !_pcCloseHooked)
            {
                _pcCloseHooked = true;
                Closed += (s, e) => _c.Pc.Viewing(this, false);
            }
            _c.Pc.Viewing(this, on);
        }

        /// <summary>The service has a new reading.</summary>
        public void PcChanged()
        {
            if (_toolShown == "PC") RefreshPcMore();
        }

        /// <summary>Test runs (--pc-end): the view is shown scrolled to its end.</summary>
        private void PcScrollToEnd()
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                DependencyObject p = _pcMore;
                while (p != null && !(p is ScrollViewer)) p = VisualTreeHelper.GetParent(p);
                var sv = p as ScrollViewer;
                if (sv != null) sv.ScrollToEnd();
            }));
        }

        // ------------------------------------------------------------ Settings, and the rule's level

        /// <summary>The part's row in Settings: a way to leave the monitors alone for good.</summary>
        private void AddPcSettings(StackPanel sp)
        {
            AppSettings st = _c.Settings;
            Section(sp, "PC");
            sp.Children.Add(Row("Brightness sliders", "In Tools > PC. Turn off if a monitor flickers", Switch(st.PcBrightness, v => st.PcBrightness = v)));
            sp.Children.Add(Row("Desktop when tabbed out", "Games like Forza Horizon leave a black screen when you tab out. This clears it until you go back", Switch(st.GameDesktop, v => st.GameDesktop = v)));
        }

        /// <summary>The level of the rule action "Set brightness", built like the volume's.</summary>
        private void AddRuleBrightness()
        {
            int percent;
            if (!RuleCheck.TryPercent(_ruDraft.DoArg, out percent)) percent = 40;
            var level = new Slider { Minimum = 0, Maximum = 100, Width = 132, SmallChange = 5, LargeChange = 10, TickFrequency = 5, IsSnapToTickEnabled = true, Value = percent };
            level.SetResourceReference(StyleProperty, "SoftSlider");
            AutomationProperties.SetName(level, "Brightness level");
            level.ValueChanged += (s, e) =>
            {
                if (_ruDraft == null || _ruDraft.Do != "BrightnessSet") return;
                _ruDraft.DoArg = ((int)Math.Round(level.Value / 5.0) * 5).ToString(CultureInfo.InvariantCulture);
                PaintRuleEditor();
            };
            _ruExtras.Children.Add(Row("Level", null, level));
            // one line: a third row of chips leaves room for no more
            if (_c.Settings.PcBrightness) AddRuleNote("All monitors. Skipped while a game is open.", "Muted");
            else AddRuleNote("Brightness sliders are switched off in Settings.", "Gold");
        }
    }
}
