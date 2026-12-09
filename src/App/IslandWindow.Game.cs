using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// The Game tab: Fortnite's resolution in one tap. A card says what Fortnite will start with and whether it is
    /// open; below, Default (the screen's own size) and the stretched sizes the screen can show. A pick is written at
    /// once while Fortnite is closed, or waits until it closes (GameResService). The whole PC always follows a pick:
    /// Windows runs at the same size (no flicker on a desktop switch), Laptop res switches to only the HDMI dummy at
    /// 2560 x 1600 (for RustDesk from the laptop), and any other pick switches back to only the real monitor.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private sealed class GameRow
        {
            public ResChoice Choice;
            public Button Button;
            public Border Box;
            public Ellipse Ring, Dot;
            public TextBlock Name, Tag;
        }

        private TextBlock _gmSize, _gmSub, _gmState, _gmNote, _gmPcDesc;
        private Ellipse _gmStateDot;
        private StackPanel _gmRowsHost;
        private readonly List<GameRow> _gmRows = new List<GameRow>();
        private bool _gmShown, _gmHooked;

        private Grid BuildGameTab()
        {
            var p = new Grid();
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, PanningMode = PanningMode.VerticalOnly, Margin = new Thickness(0, 0, -8, 0) };
            var sp = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };

            // the card: what Fortnite will start with, and whether it is open right now
            var card = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 11, 14, 12), BorderThickness = new Thickness(1) };
            card.SetResourceReference(Border.BackgroundProperty, "Surface");
            card.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            var cg = new Grid();
            cg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel();
            TextBlock head = Text("FORTNITE", 10.5, "Gold", FontWeights.SemiBold, null);
            left.Children.Add(head);
            _gmSize = Num(22, "Cream", FontWeights.SemiBold);
            _gmSize.Margin = new Thickness(0, 3, 0, 0);
            left.Children.Add(_gmSize);
            _gmSub = Text("", 12, "Muted", FontWeights.Normal, null);
            _gmSub.TextTrimming = TextTrimming.CharacterEllipsis;
            left.Children.Add(_gmSub);
            cg.Children.Add(left);

            var state = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 3, 10, 4), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 0, 0, 0) };
            state.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            var stRow = new StackPanel { Orientation = Orientation.Horizontal };
            _gmStateDot = new Ellipse { Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 6, 0) };
            _gmStateDot.SetResourceReference(Shape.FillProperty, "Sage");
            _gmState = Text("", 11.5, "Muted", FontWeights.Normal, null);
            stRow.Children.Add(_gmStateDot);
            stRow.Children.Add(_gmState);
            state.Child = stRow;
            Grid.SetColumn(state, 1);
            cg.Children.Add(state);
            card.Child = cg;
            sp.Children.Add(card);

            TextBlock sect = Text("RESOLUTION", 10.5, "Gold", FontWeights.SemiBold, null);
            sect.Margin = new Thickness(2, 12, 0, 4);
            sp.Children.Add(sect);
            _gmRowsHost = new StackPanel();
            sp.Children.Add(_gmRowsHost);

            // the whole PC: a hairline, then a row like the ones above (an icon where they have their radio); it always
            // follows the pick, so there is nothing to switch
            var line = new Border { Height = 1, Margin = new Thickness(12, 3, 12, 2) };
            line.SetResourceReference(Border.BackgroundProperty, "Hairline");
            sp.Children.Add(line);
            var pc = new Grid { Margin = new Thickness(12, 0, 2, 0) };
            pc.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pc.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pc.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock icon = Glyph("", 15, "Muted");
            icon.Width = 16;
            icon.TextAlignment = TextAlignment.Center;
            icon.Margin = new Thickness(0, 0, 12, 0);
            pc.Children.Add(icon);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(Text("Whole PC follows your pick", 13, "Cream", FontWeights.Normal, null));
            _gmPcDesc = Text("", 11.5, "Muted", FontWeights.Normal, null);
            _gmPcDesc.TextTrimming = TextTrimming.CharacterEllipsis;
            Typography.SetNumeralAlignment(_gmPcDesc, FontNumeralAlignment.Tabular);
            words.Children.Add(_gmPcDesc);
            Grid.SetColumn(words, 1);
            pc.Children.Add(words);
            pc.ToolTip = "Windows runs at the size you pick, so switching desktops or tabbing out never flickers. Laptop res uses only the HDMI dummy; every other pick uses only your monitor. Black bars? Set NVIDIA scaling to Full-screen.";
            sp.Children.Add(pc);

            _gmNote = Text("", 11.5, "Muted", FontWeights.Normal, null);
            _gmNote.TextWrapping = TextWrapping.Wrap;
            _gmNote.Margin = new Thickness(2, 5, 2, 0);
            _gmNote.Visibility = Visibility.Collapsed;
            sp.Children.Add(_gmNote);

            sv.Content = sp;

            // two views, like Tools: Crosshair (first, quickest to reach) and Resolution
            p.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            p.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            p.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            UIElement play = BuildPlayRow();
            Grid.SetRow(play, 1);
            p.Children.Add(play);
            var chips = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            var chSv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, PanningMode = PanningMode.VerticalOnly, Margin = new Thickness(0, 0, -8, 0) };
            _chHost = new Border { Margin = new Thickness(0, 0, 8, 0) };
            _chHost.Child = BuildCrosshair();
            chSv.Content = _chHost;
            Grid.SetRow(sv, 2);
            Grid.SetRow(chSv, 2);
            p.Children.Add(chips);
            p.Children.Add(sv);
            p.Children.Add(chSv);
            string group = "gv" + Guid.NewGuid().ToString("N");
            Action<string> show = v =>
            {
                chSv.Visibility = v == "Crosshair" ? Visibility.Visible : Visibility.Collapsed;
                sv.Visibility = v == "Crosshair" ? Visibility.Collapsed : Visibility.Visible;
            };
            foreach (string[] view in new[] { new[] { "Crosshair", "\uE710", "Crosshair: style, colour, on and off" }, new[] { "Resolution", "\uE7F4", "Resolution: Fortnite's size" } })
            {
                string id = view[0];
                var content = new StackPanel { Orientation = Orientation.Horizontal, Height = 16 };
                var vIcon = new TextBlock { Text = view[1], FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
                vIcon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
                content.Children.Add(vIcon);
                content.Children.Add(new TextBlock { Text = id, Padding = new Thickness(6, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center });
                var rb = new RadioButton { Content = content, GroupName = group, ToolTip = view[2], IsChecked = _c.Settings.GameView == id };
                rb.SetResourceReference(StyleProperty, "Chip");
                AutomationProperties.SetName(rb, id);
                if (id == "Crosshair") _gmCrossChip = rb;
                rb.Checked += (s, e) => { _c.Settings.GameView = id; _c.SaveSettings(); show(id); if (id == "Resolution") RefreshGame(); };
                chips.Children.Add(rb);
            }
            show(_c.Settings.GameView == "Resolution" ? "Resolution" : "Crosshair");
            return p;
        }

        /// <summary>Two launch buttons, Fortnite (Epic) and MW4 (Steam), side by side under the view chips.</summary>
        private UIElement BuildPlayRow()
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            string[][] games = { new[] { "fortnite", "Fortnite", "Epic" }, new[] { "mw4", "MW4", "Steam" } };
            for (int i = 0; i < games.Length; i++)
            {
                string id = games[i][0];
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                TextBlock icon = Glyph("", 12, "Sage");
                icon.VerticalAlignment = VerticalAlignment.Center;
                icon.Margin = new Thickness(0, 1, 8, 0);
                row.Children.Add(icon);
                TextBlock name = Text(games[i][1], 13, "Cream", FontWeights.SemiBold, null);
                name.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(name);
                TextBlock via = Text(games[i][2], 11.5, "Muted", FontWeights.Normal, null);
                via.VerticalAlignment = VerticalAlignment.Center;
                via.Margin = new Thickness(7, 1, 0, 0);
                row.Children.Add(via);
                var box = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(12, 7, 10, 8), Child = row };
                box.SetResourceReference(Border.BackgroundProperty, "Surface");
                box.SetResourceReference(Border.BorderBrushProperty, "Hairline");
                Button b = Btn("RowButton", box, "Play " + games[i][1] + " (opens " + games[i][2] + ")", (s, e) => { if (_c.GameRes != null) _c.GameRes.Launch(id); });
                b.Padding = new Thickness(0);
                AutomationProperties.SetName(b, "Play " + games[i][1]);
                Grid.SetColumn(b, i * 2);
                g.Children.Add(b);
            }
            return g;
        }

        /// <summary>The Game tab came on screen / left it.</summary>
        private void GameTabActive(bool on)
        {
            if (on == _gmShown) return;
            _gmShown = on;
            if (!on || _c.GameRes == null) return;
            if (!_gmHooked)
            {
                _gmHooked = true;
                _c.GameRes.Changed += () => Dispatcher.BeginInvoke(new Action(() => { if (Showing(TabGame)) RefreshGame(); }));
            }
            BuildGameRows();
            RefreshGame();
        }

        /// <summary>One row per choice (the screen may have changed since the last time).</summary>
        private void BuildGameRows()
        {
            GameResService svc = _c.GameRes;
            List<ResChoice> choices = svc.Choices();
            int sw = svc.NativeW, sh = svc.NativeH;
            _gmRows.Clear();
            _gmRowsHost.Children.Clear();
            foreach (ResChoice c in choices)
            {
                var r = new GameRow { Choice = c };
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var radio = new Grid { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                r.Ring = new Ellipse { StrokeThickness = 1.5 };
                r.Ring.SetResourceReference(Shape.StrokeProperty, "Muted");
                r.Dot = new Ellipse { Width = 8, Height = 8, Opacity = 0 };
                r.Dot.SetResourceReference(Shape.FillProperty, "Sage");
                radio.Children.Add(r.Ring);
                radio.Children.Add(r.Dot);
                g.Children.Add(radio);

                var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                r.Name = Text(c.Name, 13, "Cream", FontWeights.Normal, null);
                int wider = c.WiderPercent(sw, sh);
                bool bigger = sw > 0 && sh > 0 && (c.Width > sw || c.Height > sh);
                string extra = bigger ? "bigger than this monitor" : wider == 0 ? "sharpest, widest view" : c.Name == GameRes.LaptopName ? wider + "% wider  ·  fits the laptop" : wider + "% wider";
                TextBlock sub = Text(c.Size + "  ·  " + extra, 11.5, "Muted", FontWeights.Normal, null);
                Typography.SetNumeralAlignment(sub, FontNumeralAlignment.Tabular);
                words.Children.Add(r.Name);
                words.Children.Add(sub);
                Grid.SetColumn(words, 1);
                g.Children.Add(words);

                r.Tag = Text("", 11, "Sage", FontWeights.SemiBold, null);
                r.Tag.VerticalAlignment = VerticalAlignment.Center;
                r.Tag.Margin = new Thickness(8, 0, 2, 0);
                Grid.SetColumn(r.Tag, 2);
                g.Children.Add(r.Tag);

                r.Box = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(12, 6, 10, 7), Child = g, BorderBrush = Brushes.Transparent, Background = Brushes.Transparent };
                ResChoice pick = c;
                r.Button = Btn("RowButton", r.Box, "Fortnite at " + c.Size + (bigger ? " (" + c.Name + ", " + extra + ")" : wider == 0 ? " (Default)" : " (" + wider + "% wider)"), (s, e) => GamePick(pick));
                r.Button.Padding = new Thickness(0);
                r.Button.Margin = new Thickness(0, 0, 0, 1);
                _gmRows.Add(r);
                _gmRowsHost.Children.Add(r.Button);
            }
        }

        private void GamePick(ResChoice c)
        {
            GameResService svc = _c.GameRes;
            if (svc == null) return;
            int w, h, m;
            bool known = svc.ReadCurrent(out w, out h, out m);
            // the size it already has, while a different one waits: the tap takes the waiting one back
            if (svc.Pending != null && known && c.Same(w, h) && m == GameRes.Fullscreen) svc.CancelPending();
            else svc.Choose(c);   // writes Fortnite's size and switches the whole PC (both wait while Fortnite runs)
            RefreshGame();
        }

        private void RefreshGame()
        {
            GameResService svc = _c.GameRes;
            if (_gmSize == null || svc == null) return;
            bool running = svc.GameRunning, found = svc.Found;
            int w = 0, h = 0, m = GameRes.WindowedFullscreen;
            bool known = found && svc.ReadCurrent(out w, out h, out m);
            ResChoice pending = svc.Pending;
            int nw = svc.NativeW, nh = svc.NativeH;

            _gmState.Text = running ? "Open" : "Closed";
            _gmStateDot.SetResourceReference(Shape.FillProperty, running ? "Gold" : "Sage");
            if (!found)
            {
                _gmSize.Text = "Not found";
                _gmSub.Text = "Start Fortnite once, then come back";
            }
            else if (!known)
            {
                _gmSize.Text = "Unknown size";
                _gmSub.Text = "Pick one below";
            }
            else
            {
                _gmSize.Text = w + " × " + h;
                int wider = new ResChoice("", w, h).WiderPercent(nw, nh);
                string mode = m == GameRes.Fullscreen ? "Fullscreen" : (m == GameRes.Windowed ? "Windowed" : "Windowed fullscreen");
                _gmSub.Text = mode + (wider > 0 ? "  ·  " + wider + "% wider" : (nw == w && nh == h ? "  ·  Default" : ""));
            }

            foreach (GameRow r in _gmRows)
            {
                bool now = known && r.Choice.Same(w, h) && m == GameRes.Fullscreen;
                bool waits = pending != null && r.Choice.Same(pending.Width, pending.Height);
                bool on = pending != null ? waits : now;
                r.Button.IsEnabled = found;
                SetGameDot(r.Dot, on);
                r.Ring.SetResourceReference(Shape.StrokeProperty, on ? "Sage" : "Muted");
                r.Name.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
                if (on) { r.Box.SetResourceReference(Border.BackgroundProperty, "Surface"); r.Box.SetResourceReference(Border.BorderBrushProperty, "Hairline"); }
                else { r.Box.Background = Brushes.Transparent; r.Box.BorderBrush = Brushes.Transparent; }
                r.Tag.Text = waits ? "NEXT LAUNCH" : (now ? "NOW" : "");
                r.Tag.SetResourceReference(TextBlock.ForegroundProperty, waits ? "Gold" : "Sage");
            }

            // the whole PC: what Windows runs at right now
            int dw = 0, dh = 0;
            if (!svc.ReadDesktop(out dw, out dh)) { dw = nw; dh = nh; }
            if (svc.PcBusy) _gmPcDesc.Text = "Changing the screen…";
            else if (svc.LaptopMode) _gmPcDesc.Text = "HDMI dummy is on  ·  pick any size to go back to your monitor";
            else _gmPcDesc.Text = "Windows at " + dw + " × " + dh + (dw == nw && dh == nh ? "" : "  ·  no flicker");

            string note = null;
            if (svc.Problem != null) note = svc.Problem;
            else if (pending != null) note = "Goes in when Fortnite closes  ·  tap NOW to cancel";
            else if (running) note = "Fortnite is open: a pick goes in when it closes";
            _gmNote.Text = note ?? "";
            _gmNote.Visibility = note == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private void SetGameDot(Ellipse dot, bool on)
        {
            double to = on ? 1 : 0;
            if (Math.Abs(dot.Opacity - to) < 0.01 && !dot.HasAnimatedProperties) return;
            if (Reduced) { dot.BeginAnimation(OpacityProperty, null); dot.Opacity = to; return; }
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(on ? 200 : 150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            a.Completed += (s, e) => { dot.BeginAnimation(OpacityProperty, null); dot.Opacity = to; };
            dot.BeginAnimation(OpacityProperty, a);
        }
    }
}
