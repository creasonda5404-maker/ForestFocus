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
    /// once while Fortnite is closed, or waits until it closes (GameResService). "Stretch the whole PC" runs Windows
    /// itself at the same size, so Fullscreen never has to change the screen's mode (no flicker on a desktop switch);
    /// while it is on, the PC follows every pick, and Default puts both back to the screen's own size.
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
        private CheckBox _gmPcSwitch;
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

            // the whole PC: a hairline, then a row like the ones above (an icon where they have their radio, a switch
            // where they have their tag)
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
            words.Children.Add(Text("Stretch the whole PC", 13, "Cream", FontWeights.Normal, null));
            _gmPcDesc = Text("", 11.5, "Muted", FontWeights.Normal, null);
            _gmPcDesc.TextTrimming = TextTrimming.CharacterEllipsis;
            Typography.SetNumeralAlignment(_gmPcDesc, FontNumeralAlignment.Tabular);
            words.Children.Add(_gmPcDesc);
            Grid.SetColumn(words, 1);
            pc.Children.Add(words);
            _gmPcSwitch = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            _gmPcSwitch.SetResourceReference(StyleProperty, "Switch");
            AutomationProperties.SetName(_gmPcSwitch, "Stretch the whole PC");
            _gmPcSwitch.ToolTip = "Windows runs at the game's size, so switching desktops or tabbing out never flickers. Everything on the PC looks stretched. Black bars? Set NVIDIA scaling to Full-screen.";
            _gmPcSwitch.Click += (s, e) => GamePcSwitch(_gmPcSwitch.IsChecked == true);
            Grid.SetColumn(_gmPcSwitch, 2);
            pc.Children.Add(_gmPcSwitch);
            sp.Children.Add(pc);

            _gmNote = Text("", 11.5, "Muted", FontWeights.Normal, null);
            _gmNote.TextWrapping = TextWrapping.Wrap;
            _gmNote.Margin = new Thickness(2, 5, 2, 0);
            _gmNote.Visibility = Visibility.Collapsed;
            sp.Children.Add(_gmNote);

            sv.Content = sp;
            p.Children.Add(sv);
            return p;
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
                TextBlock sub = Text(c.Size + "  ·  " + (bigger ? "bigger than this screen" : wider == 0 ? "sharpest, widest view" : wider + "% wider"), 11.5, "Muted", FontWeights.Normal, null);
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
                r.Button = Btn("RowButton", r.Box, "Fortnite at " + c.Size + (bigger ? " (" + c.Name + ", bigger than this screen)" : wider == 0 ? " (Default)" : " (" + wider + "% wider)"), (s, e) => GamePick(pick));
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
            bool pcOn = svc.PcStretched;
            int w, h, m;
            bool known = svc.ReadCurrent(out w, out h, out m);
            // the size it already has, while a different one waits: the tap takes the waiting one back
            if (svc.Pending != null && known && c.Same(w, h) && m == GameRes.Fullscreen) svc.CancelPending();
            else svc.Choose(c);
            // the whole PC is stretched: it follows the pick (Default = back to the screen's own size)
            if (pcOn) GameSyncPc();
            RefreshGame();
        }

        private void GamePcSwitch(bool on)
        {
            GameResService svc = _c.GameRes;
            if (svc == null) return;
            if (on) GameSyncPc();
            else svc.SetPc(svc.NativeW, svc.NativeH);
            RefreshGame();
        }

        /// <summary>Run the PC at the size Fortnite will use.</summary>
        private void GameSyncPc()
        {
            GameResService svc = _c.GameRes;
            int w, h, m;
            bool known = svc.ReadCurrent(out w, out h, out m);
            ResChoice t = GameRes.PcTarget(svc.Pending, known, w, h, svc.NativeW, svc.NativeH);
            svc.SetPc(t.Width, t.Height);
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

            // the whole PC: on while Windows runs at a size other than the screen's own
            int dw = 0, dh = 0;
            bool pcOn = nw > 0 && svc.ReadDesktop(out dw, out dh) && (dw != nw || dh != nh);
            if (!pcOn) { dw = nw; dh = nh; }
            ResChoice target = GameRes.PcTarget(pending, known, w, h, nw, nh);
            bool stretchy = nw > 0 && !target.Same(nw, nh);
            _gmPcSwitch.IsChecked = pcOn;
            _gmPcSwitch.IsEnabled = !svc.PcBusy && nw > 0 && (pcOn || stretchy);
            string desk = dw + " × " + dh;
            if (svc.PcBusy) _gmPcDesc.Text = "Changing the screen…";
            else if (pcOn && stretchy && !target.Same(dw, dh)) _gmPcDesc.Text = "Windows at " + desk + "  ·  Fortnite " + target.Size;
            else if (pcOn) _gmPcDesc.Text = "Windows at " + desk + "  ·  no flicker";
            else if (stretchy) _gmPcDesc.Text = "Windows at " + target.Size + " too  ·  no flicker";
            else _gmPcDesc.Text = "Pick a stretched size first";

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
