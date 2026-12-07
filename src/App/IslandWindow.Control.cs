using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Tools > PC: a row of quick switches under the tiles (Wi-Fi, Bluetooth, Windows' dark mode, and a sign while a
    /// VPN is connected) and a row of power buttons at the very bottom (Lock, Sleep, Restart, Shut down; the last
    /// three only act on a second press within three seconds). The work itself is ControlService's.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        /// <summary>One round button with its word under it (or the VPN sign, which is not a button).</summary>
        private sealed class RoundSlot
        {
            public Button Button;           // null for the sign
            public FrameworkElement Root;   // what sits in the row's cell
            public Border Circle;
            public TextBlock Glyph, Label;
            public string Look;             // the brushes it wears now
            public bool Hover;
        }

        private const double CtlPowerNoteSeconds = 3.5;
        private static readonly PowerKind[] CtlPowerKinds = { PowerKind.Lock, PowerKind.Sleep, PowerKind.Restart, PowerKind.ShutDown };
        private static ControlTemplate _ctlTemplate;

        private Grid _ctlSwitchGrid;
        private TextBlock _ctlSwitchNote, _ctlPowerNote;
        private RoundSlot _ctlWifi, _ctlBt, _ctlDark, _ctlVpn;
        private RoundSlot[] _ctlPower;
        private readonly PowerConfirm _ctlConfirm = new PowerConfirm(CtlDoubleClickMs());
        private readonly Stopwatch _ctlClock = Stopwatch.StartNew();
        private DispatcherTimer _ctlTimer;
        private string _ctlPowerText;
        private DateTime _ctlPowerUntilUtc = DateTime.MinValue;
        private bool _ctlActive, _ctlCloseHooked;

        // ------------------------------------------------------------ building

        /// <summary>The row of quick switches, directly under the tiles.</summary>
        private FrameworkElement BuildControlSwitches()
        {
            var sp = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            _ctlSwitchGrid = CtlGrid();
            _ctlWifi = CtlSlot("\uE701", ControlWords.Label(SwitchKind.Wifi), () => CtlToggle(SwitchKind.Wifi));
            _ctlBt = CtlSlot("\uE702", ControlWords.Label(SwitchKind.Bluetooth), () => CtlToggle(SwitchKind.Bluetooth));
            _ctlDark = CtlSlot("\uE793", ControlWords.Label(SwitchKind.Dark), () => CtlToggle(SwitchKind.Dark));
            _ctlVpn = CtlSign("\uE705");
            foreach (RoundSlot s in new[] { _ctlWifi, _ctlBt, _ctlDark, _ctlVpn }) _ctlSwitchGrid.Children.Add(s.Root);
            _ctlSwitchNote = CtlNoteLine();
            sp.Children.Add(_ctlSwitchGrid);
            sp.Children.Add(_ctlSwitchNote);
            PaintControl();
            return sp;
        }

        /// <summary>The power buttons, at the very bottom of the view.</summary>
        private FrameworkElement BuildControlPower()
        {
            var sp = new StackPanel();
            TextBlock cap = Caption(ControlWords.PowerCaption);
            cap.Margin = new Thickness(15, 16, 15, 10);
            sp.Children.Add(cap);
            var grid = CtlGrid();
            string[] glyphs = { "\uE72E", "\uE708", "\uE777", "\uE7E8" }; // lock, moon, restart, power
            _ctlPower = new RoundSlot[CtlPowerKinds.Length];
            for (int i = 0; i < CtlPowerKinds.Length; i++)
            {
                PowerKind k = CtlPowerKinds[i];
                RoundSlot s = CtlSlot(glyphs[i], ControlWords.Label(k), () => CtlPower(k));
                Grid.SetColumn(s.Root, i);
                grid.Children.Add(s.Root);
                _ctlPower[i] = s;
            }
            sp.Children.Add(grid);
            // its room is kept while it is empty: the line is never below the end of the view (where the power row is
            // read), and the buttons never move under the pointer when it comes or goes
            _ctlPowerNote = CtlNoteLine();
            _ctlPowerNote.Text = " ";
            _ctlPowerNote.Visibility = Visibility.Hidden;
            sp.Children.Add(_ctlPowerNote);
            PaintControl();
            return sp;
        }

        /// <summary>Windows' double-click time: a double-click is never a second press (test runs: the usual 500 ms).</summary>
        private static long CtlDoubleClickMs()
        {
            if (TestArgs.Active) return PowerConfirm.MinGapMs;
            try { return System.Windows.Forms.SystemInformation.DoubleClickTime; }
            catch (Exception) { return PowerConfirm.MinGapMs; }
        }

        private static Grid CtlGrid()
        {
            var g = new Grid();
            for (int i = 0; i < 4; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            return g;
        }

        private static TextBlock CtlNoteLine()
        {
            TextBlock t = Note("", 11.5, "Gold");
            t.TextAlignment = TextAlignment.Center;
            t.Margin = new Thickness(8, 8, 8, 0);
            t.Visibility = Visibility.Collapsed;
            return t;
        }

        /// <summary>A plain hit area: the whole circle and its word take the click, and both sink a little while pressed.</summary>
        private static ControlTemplate CtlTemplate()
        {
            if (_ctlTemplate != null) return _ctlTemplate;
            var back = new FrameworkElementFactory(typeof(Border), "B");
            back.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            back.SetValue(RenderTransformOriginProperty, new Point(0.5, 0.5));
            back.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            var t = new ControlTemplate(typeof(Button)) { VisualTree = back };
            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(RenderTransformProperty, new ScaleTransform(0.94, 0.94), "B"));
            t.Triggers.Add(pressed);
            t.Seal();
            _ctlTemplate = t;
            return t;
        }

        private static RoundSlot CtlFace(string glyph, string label)
        {
            var s = new RoundSlot();
            s.Circle = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center };
            s.Glyph = Glyph(glyph, 15, "Cream");
            s.Glyph.HorizontalAlignment = HorizontalAlignment.Center;
            s.Circle.Child = s.Glyph;
            s.Label = Text(label, 11, "Muted", FontWeights.Normal, null);
            s.Label.HorizontalAlignment = HorizontalAlignment.Center;
            s.Label.TextTrimming = TextTrimming.CharacterEllipsis;
            s.Label.MaxWidth = 76;
            s.Label.Margin = new Thickness(0, 5, 0, 0);
            return s;
        }

        private RoundSlot CtlSlot(string glyph, string label, Action press)
        {
            RoundSlot s = CtlFace(glyph, label);
            var face = new StackPanel();
            face.Children.Add(s.Circle);
            face.Children.Add(s.Label);
            s.Button = new Button { Content = face, Template = CtlTemplate(), Focusable = false, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Center };
            AutomationProperties.SetName(s.Button, label);
            s.Button.Click += (o, e) =>
            {
                // a key held down never presses these (the island never takes the keyboard for them anyway)
                if (InputManager.Current.MostRecentInputDevice is KeyboardDevice) return;
                press();
            };
            s.Button.MouseEnter += (o, e) => { s.Hover = true; PaintControl(); };
            s.Button.MouseLeave += (o, e) => { s.Hover = false; PaintControl(); };
            s.Root = s.Button;
            return s;
        }

        /// <summary>The VPN sign: it looks like the switches but is not one (nothing to press).</summary>
        private static RoundSlot CtlSign(string glyph)
        {
            RoundSlot s = CtlFace(glyph, "");
            var face = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Background = Brushes.Transparent };
            face.Children.Add(s.Circle);
            face.Children.Add(s.Label);
            AutomationProperties.SetName(face, "VPN connected");
            s.Root = face;
            return s;
        }

        // ------------------------------------------------------------ painting

        /// <summary>
        /// on = the accent's fill, off = the quiet round button of the app, blocked = off with a dimmed icon (airplane
        /// mode), gold = waiting for the second press, sign = an accent ring (the VPN: something to know, nothing to press).
        /// </summary>
        private static void CtlPaint(RoundSlot s, string look, string label, string tip)
        {
            string back, line, fore, text;
            if (look == "on") { back = s.Hover ? "Mint" : "Sage"; line = back; fore = "OnAccent"; text = "Cream"; }
            else if (look == "gold") { back = "Gold"; line = "Gold"; fore = "OnAccent"; text = "Gold"; }
            else if (look == "sign") { back = "Surface"; line = "Sage"; fore = "Sage"; text = "Cream"; }
            else { back = s.Hover ? "SurfaceHover" : "Surface"; line = "Hairline"; fore = look == "blocked" ? "Muted" : "Cream"; text = "Muted"; }
            string key = back + "/" + line + "/" + fore + "/" + text;
            if (s.Look != key)
            {
                s.Look = key;
                s.Circle.SetResourceReference(Border.BackgroundProperty, back);
                s.Circle.SetResourceReference(Border.BorderBrushProperty, line);
                s.Glyph.SetResourceReference(TextBlock.ForegroundProperty, fore);
                s.Label.SetResourceReference(TextBlock.ForegroundProperty, text);
                s.Label.FontWeight = look == "gold" ? FontWeights.SemiBold : FontWeights.Normal;
            }
            SetText(s.Label, label);
            FrameworkElement tipOn = s.Button ?? s.Root;
            if (!Equals(tipOn.ToolTip, tip)) tipOn.ToolTip = tip;
        }

        /// <summary>Shows the slot in the next free cell of the row, or takes it out. Returns the next free cell.</summary>
        private static int CtlPlace(RoundSlot s, bool shown, int column, bool hold = false)
        {
            Visibility v = hold ? Visibility.Hidden : (shown ? Visibility.Visible : Visibility.Collapsed);
            if (s.Root.Visibility != v) s.Root.Visibility = v;
            if (!shown && !hold) return column;
            if (Grid.GetColumn(s.Root) != column) Grid.SetColumn(s.Root, column);
            return column + 1;
        }

        private void CtlNote(TextBlock t, string text)
        {
            bool show = !string.IsNullOrEmpty(text);
            if (show) SetText(t, text);
            Visibility v = show ? Visibility.Visible : (ReferenceEquals(t, _ctlPowerNote) ? Visibility.Hidden : Visibility.Collapsed);
            if (t.Visibility == v) return;
            t.Visibility = v;
            t.BeginAnimation(OpacityProperty, null);
            if (show && !Reduced) t.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        }

        private void PaintControl()
        {
            ControlService svc = _c.PcControl;
            if (_ctlSwitchGrid == null || svc == null) return;
            ControlState st = svc.State;
            long now = _ctlClock.ElapsedMilliseconds;
            foreach (SwitchKind k in new[] { SwitchKind.Wifi, SwitchKind.Bluetooth, SwitchKind.Dark })
            {
                RoundSlot s = k == SwitchKind.Wifi ? _ctlWifi : (k == SwitchKind.Bluetooth ? _ctlBt : _ctlDark);
                bool blocked = k == SwitchKind.Wifi ? st.WifiBlocked : (k == SwitchKind.Bluetooth && st.BluetoothBlocked);
                bool armed = st.On(k) && _ctlConfirm.IsArmed(k, now); // Bluetooth waiting for its second press to go off
                if (armed) CtlPaint(s, "gold", ControlWords.PressAgain, ControlWords.ArmedTip(k));
                else CtlPaint(s, st.On(k) ? "on" : (blocked ? "blocked" : "off"), ControlWords.Label(k), ControlWords.Tip(k, st));
            }
            if (st.Vpn != null) CtlPaint(_ctlVpn, "sign", st.Vpn, st.VpnTip);
            // the first look after start: the row keeps its height but stays empty until Windows has listed the radios,
            // so nothing moves when they arrive (a PC without Wi-Fi would otherwise see Dark mode jump one place left)
            bool hold = !svc.RadiosKnown;
            int col = CtlPlace(_ctlWifi, st.HasWifi, 0, hold);
            col = CtlPlace(_ctlBt, st.HasBluetooth, col, hold);
            col = CtlPlace(_ctlDark, true, col, hold);
            CtlPlace(_ctlVpn, st.Vpn != null, col);
            CtlNote(_ctlSwitchNote, svc.Note);
            if (_ctlPower != null)
            {
                for (int i = 0; i < _ctlPower.Length; i++)
                {
                    PowerKind k = CtlPowerKinds[i];
                    bool armed = _ctlConfirm.IsArmed(k, now);
                    CtlPaint(_ctlPower[i], armed ? "gold" : "off", armed ? ControlWords.PressAgain : ControlWords.Label(k), armed ? ControlWords.ArmedTip(k) : ControlWords.Tip(k));
                }
                CtlNote(_ctlPowerNote, DateTime.UtcNow < _ctlPowerUntilUtc ? _ctlPowerText : null);
            }
            CtlSchedule();
        }

        /// <summary>One wake-up when the next thing on screen runs out (a "Press again", a line of words); nothing otherwise.</summary>
        private void CtlSchedule()
        {
            ControlService svc = _c.PcControl;
            double ms = double.MaxValue;
            DateTime nowUtc = DateTime.UtcNow;
            if (svc != null && svc.Note != null) ms = Math.Min(ms, (svc.NoteUntilUtc - nowUtc).TotalMilliseconds);
            if (_ctlPowerText != null && nowUtc < _ctlPowerUntilUtc) ms = Math.Min(ms, (_ctlPowerUntilUtc - nowUtc).TotalMilliseconds);
            long left = _ctlConfirm.MsLeft(_ctlClock.ElapsedMilliseconds);
            if (left > 0) ms = Math.Min(ms, left);
            if (!_ctlActive || ms == double.MaxValue)
            {
                if (_ctlTimer != null) _ctlTimer.Stop();
                return;
            }
            if (_ctlTimer == null)
            {
                _ctlTimer = new DispatcherTimer(DispatcherPriority.Normal);
                _ctlTimer.Tick += (s, e) => { _ctlTimer.Stop(); PaintControl(); };
            }
            _ctlTimer.Stop();
            _ctlTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(20, ms + 20));
            _ctlTimer.Start();
        }

        // ------------------------------------------------------------ presses

        private void CtlToggle(SwitchKind k)
        {
            ControlService svc = _c.PcControl;
            if (svc == null) return;
            // Bluetooth off waits for a second press (it drops headphones and a voice chat); any other switch acts at
            // once, and every switch press lets a waiting power button go
            if (_ctlConfirm.Press(k, !svc.State.On(k), _ctlClock.ElapsedMilliseconds) == PressResult.Act) svc.Toggle(k);
            PaintControl();
        }

        private async void CtlPower(PowerKind k)
        {
            ControlService svc = _c.PcControl;
            if (svc == null) return;
            string why = svc.GameBlock(k);
            if (why != null)
            {
                _ctlConfirm.Reset();
                CtlPowerNote(why);
                return;
            }
            PressResult r = _ctlConfirm.Press(k, _ctlClock.ElapsedMilliseconds);
            _ctlPowerText = null;
            PaintControl();
            if (r != PressResult.Act) return;
            why = await svc.Power(k);
            if (why != null) CtlPowerNote(why);
        }

        private void CtlPowerNote(string text)
        {
            _ctlPowerText = text;
            _ctlPowerUntilUtc = DateTime.UtcNow.AddSeconds(CtlPowerNoteSeconds);
            PaintControl();
        }

        // ------------------------------------------------------------ the view comes and goes

        /// <summary>The PC view came on screen / left it: the switches are read and followed only in between.</summary>
        private void ControlActive(bool on)
        {
            ControlService svc = _c.PcControl;
            if (svc == null) return;
            if (on && !_ctlCloseHooked)
            {
                _ctlCloseHooked = true;
                Closed += (s, e) => _c.PcControl.Viewing(this, false);
            }
            _ctlActive = on;
            if (!on)
            {
                _ctlConfirm.Reset(); // a waiting power button never outlives the view
                _ctlPowerText = null;
            }
            svc.Viewing(this, on);
            PaintControl();
        }

        /// <summary>The service has something new.</summary>
        public void ControlChanged()
        {
            if (_toolShown == "PC") PaintControl();
        }
    }
}
