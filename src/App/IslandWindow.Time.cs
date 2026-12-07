using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// The free timer and the stopwatch (a page inside the Focus tab, behind one small button in its corner), the
    /// timer's ring on the small island, the buttons of a card that asks for an answer, and the part's rows in
    /// Settings. The reminders' own page is in IslandWindow.Reminders.cs.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private const string TmPlay = "", TmPause = "", TmReset = "", TmFlag = "";
        private const string TmIdleLine = "Scroll over the ring to change the length";

        // ================================================================================ Settings

        private void AddTimeSettings(StackPanel sp)
        {
            AppSettings st = _c.Settings;
            Section(sp, "TIMER & REMINDERS");
            sp.Children.Add(Row("Sound when time is up", "A soft chime for the timer and for reminders", Switch(st.TimerSound, v => st.TimerSound = v)));
            sp.Children.Add(Row("Repeat the sound until I answer", "Timer only: a few more times, then it stops", Switch(st.TimerSoundRepeat, v => st.TimerSoundRepeat = v)));
            sp.Children.Add(Row("Show the timer on the small island", "A thin ring around the leaf that empties", Switch(st.TimerOnPill, v => st.TimerOnPill = v)));
        }

        // ================================================================================ cards with buttons, cards that stay

        private IslandNote _notePending;    // the note ShowMessage is about to draw
        private IslandNote _noteCard;       // the note on this island's card, while it has buttons or stays
        private StackPanel _noteButtons;
        private Button _noteFirst, _noteSecond;

        /// <summary>The card's two answer buttons, in the look of the eye break's Pause and Skip. Hidden unless a note brings them.</summary>
        private void AddNoteButtons(StackPanel card)
        {
            _noteButtons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0), Visibility = Visibility.Collapsed };
            _noteFirst = Btn("Soft", "", null, (s, e) => NoteAnswered(1));
            _noteSecond = Btn("Soft", "", null, (s, e) => NoteAnswered(2));
            foreach (Button b in new[] { _noteFirst, _noteSecond })
            {
                b.MinWidth = 84;
                b.SetResourceReference(BackgroundProperty, "IslandSurface");
                b.SetResourceReference(ForegroundProperty, "IslandText");
                _noteButtons.Children.Add(b);
            }
            card.Children.Add(_noteButtons);
        }

        /// <summary>Every card passes here just before it is measured: only a note with buttons shows them, anything else takes them away.</summary>
        private void NoteCardParts()
        {
            IslandNote n = _notePending;
            _noteCard = n != null && n.Alone ? n : null;
            bool buttons = _noteCard != null && _noteCard.HasActions;
            _noteButtons.Visibility = buttons ? Visibility.Visible : Visibility.Collapsed;
            if (!buttons) return;
            bool first = !string.IsNullOrEmpty(n.Action1), second = !string.IsNullOrEmpty(n.Action2);
            _noteFirst.Content = n.Action1 ?? "";
            _noteSecond.Content = n.Action2 ?? "";
            _noteFirst.ToolTip = string.IsNullOrEmpty(n.Tip) ? null : n.Tip;
            _noteFirst.Visibility = first ? Visibility.Visible : Visibility.Collapsed;
            _noteSecond.Visibility = second ? Visibility.Visible : Visibility.Collapsed;
            _noteFirst.Margin = new Thickness(0, 0, first && second ? 8 : 0, 0);
            AutomationProperties.SetName(_noteFirst, n.Action1 ?? "");
            AutomationProperties.SetName(_noteSecond, n.Action2 ?? "");
        }

        /// <summary>
        /// A note as a card. A plain note is drawn exactly as before; one with buttons gets them under its text, and
        /// one that stays does not close by itself.
        /// </summary>
        public void ShowNote(IslandNote n)
        {
            _notePending = n;
            try { ShowNote(n.Glyph, n.Attention, n.Title, n.Line ?? "", n.Seconds, n.Level); }
            finally { _notePending = null; }
            if (n.Sticky) _state.ShowMessage(_state.Card, DateTime.MaxValue);
        }

        /// <summary>True while this island's card is that note.</summary>
        public bool ShowsNote(IslandNote n)
        {
            return n != null && _noteCard == n && _state.Mode == IslandMode.Card && !_state.CardIsBreak;
        }

        /// <summary>The note was answered (here or on another island) or is over: its card closes.</summary>
        public void EndNote(IslandNote n)
        {
            if (n == null || _noteCard != n) return;
            bool up = ShowsNote(n);
            _noteCard = null;
            if (up && _state.EndCard()) ApplyMode(true);
        }

        private void NoteAnswered(int which)
        {
            IslandNote n = _noteCard;
            if (n != null && ShowsNote(n)) _c.AnswerNote(n, which);
        }

        /// <summary>
        /// A click on the card itself. A card that stays and has buttons is answered by a button only; any other
        /// card of this kind closes, and its note hears "closed without a button".
        /// </summary>
        private bool NoteCardClicked()
        {
            IslandNote n = _noteCard;
            if (n == null || !ShowsNote(n)) return false;
            if (!(n.Sticky && n.HasActions)) _c.AnswerNote(n, 0);
            return true;
        }

        // ================================================================================ the small island

        /// <summary>
        /// The ring around the leaf: a free timer that runs (or is paused) has it, and it empties; otherwise the
        /// ring stays what the "Progress hint" setting made it.
        /// </summary>
        private double TimeRing(double hint)
        {
            FreeTimer t = _c.Time.Timer;
            if (!_c.Settings.TimerOnPill || !t.IsActive) return hint;
            return Math.Round(t.Fraction(_c.Time.Now) * 60) / 60;
        }

        // ================================================================================ the corner button and the page

        private StackPanel _tmFocus;
        private Grid _tmPage, _tmTimerView, _tmWatchView;
        private Button _tmCorner, _tmMain, _tmResetBtn, _tmPlus, _tmLess, _tmMore;
        private TextBlock _tmCornerIcon, _tmCornerTime, _tmCaption, _tmClock, _tmLine, _tmMainIcon, _tmMainText, _tmLength;
        private RadioButton _tmChipTimer, _tmChipWatch;
        private Ring _tmRing;
        private TextBox _tmLabel;
        private readonly List<Button> _tmPresets = new List<Button>();
        private bool _tmWatch;              // the page shows the stopwatch
        private int _tmWheel;
        private string _tmCornerLook = "";

        private Button _swMain, _swLap, _swResetBtn;
        private TextBlock _swClock, _swLine, _swMainIcon, _swMainText;
        private StackPanel _swLaps;
        private FrameworkElement _swHead;
        private ScrollViewer _swScroll;
        private string _swSig = "\n";
        private DispatcherTimer _swTimer;

        private bool TimePageOpen { get { return _tmPage != null && _tmPage.Visibility == Visibility.Visible; } }

        /// <summary>One small round button in the top right corner of the Focus page, and behind it the timer and stopwatch page.</summary>
        private void AddTimeCorner(Grid panel, StackPanel focus)
        {
            _tmFocus = focus;
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            _tmCornerIcon = new TextBlock { Text = TimeService.ClockGlyph, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            _tmCornerIcon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            _tmCornerTime = new TextBlock { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 1), Visibility = Visibility.Collapsed };
            _tmCornerTime.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            Typography.SetNumeralAlignment(_tmCornerTime, FontNumeralAlignment.Tabular);
            content.Children.Add(_tmCornerIcon);
            content.Children.Add(_tmCornerTime);
            _tmCorner = Btn("Icon", content, "Timer and stopwatch", (s, e) => ShowTimePage(true, true));
            _tmCorner.Width = _tmCorner.Height = 28;
            _tmCorner.HorizontalAlignment = HorizontalAlignment.Right;
            _tmCorner.VerticalAlignment = VerticalAlignment.Top;
            panel.Children.Add(_tmCorner);

            _tmPage = new Grid { Visibility = Visibility.Collapsed };
            _tmPage.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
            _tmPage.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // the head: Timer | Stopwatch, and the way back in the corner the button was in
            var head = new Grid();
            var chips = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            string group = "tm" + Guid.NewGuid().ToString("N");
            _tmChipTimer = RuleChip("Timer", "Timer", group, true, () => ShowTimeView(false));
            _tmChipWatch = RuleChip("Stopwatch", "Stopwatch", group, false, () => ShowTimeView(true));
            foreach (RadioButton chip in new[] { _tmChipTimer, _tmChipWatch }) { chip.Margin = new Thickness(0, 0, 6, 0); chips.Children.Add(chip); }
            head.Children.Add(chips);
            Button back = Btn("Icon", RuBack, "Back to Focus", (s, e) => ShowTimePage(false, true));
            back.Width = back.Height = 28;
            back.FontSize = 11;
            back.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(back);
            _tmPage.Children.Add(head);

            _tmTimerView = BuildTimerView();
            _tmWatchView = BuildWatchView();
            _tmWatchView.Visibility = Visibility.Collapsed;
            foreach (Grid view in new[] { _tmTimerView, _tmWatchView }) { Grid.SetRow(view, 1); _tmPage.Children.Add(view); }
            panel.Children.Add(_tmPage);
            PaintTimeCorner();
        }

        private static Button TmPrimary(out TextBlock icon, out TextBlock text, RoutedEventHandler click)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            icon = Glyph(TmPlay, 12, "OnAccent");
            icon.Margin = new Thickness(0, 1, 8, 0);
            text = new TextBlock { Text = "Start" };
            content.Children.Add(icon);
            content.Children.Add(text);
            Button b = Btn("Primary", content, null, click);
            b.MinWidth = 132;
            b.Margin = new Thickness(10, 0, 10, 0);
            return b;
        }

        /// <summary>Less, a value, more: the stepper of Settings, but it changes only what it is given.</summary>
        private static StackPanel TmStepper(out TextBlock value, out Button less, out Button more, double width, string lessTip, string moreTip, Action<int> step)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            value = Num(12.5, "Cream", FontWeights.SemiBold);
            value.Width = width;
            value.TextAlignment = TextAlignment.Center;
            value.VerticalAlignment = VerticalAlignment.Center;
            less = Btn("Icon", RuLess, lessTip, (s, e) => step(-1));
            more = Btn("Icon", RuAdd, moreTip, (s, e) => step(1));
            less.Width = less.Height = more.Width = more.Height = 30;
            less.FontSize = more.FontSize = 11;
            sp.Children.Add(less);
            sp.Children.Add(value);
            sp.Children.Add(more);
            return sp;
        }

        private Grid BuildTimerView()
        {
            TimeService ts = _c.Time;
            var g = new Grid();
            var sp = new StackPanel();

            var ringGrid = new Grid { Width = 150, Height = 150, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), Background = Brushes.Transparent };
            _tmRing = new Ring { Thickness = 7 };
            _tmRing.SetResourceReference(Ring.FillProperty, "RingBrush");
            _tmRing.SetResourceReference(Ring.TrackProperty, "Track");
            ringGrid.Children.Add(_tmRing);
            var center = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _tmCaption = Text("TIMER", 10, "Muted", FontWeights.SemiBold, null);
            _tmCaption.HorizontalAlignment = HorizontalAlignment.Center;
            _tmCaption.MaxWidth = 104;
            _tmCaption.TextTrimming = TextTrimming.CharacterEllipsis;
            _tmClock = Num(30, "Cream", FontWeights.Light);
            _tmClock.HorizontalAlignment = HorizontalAlignment.Center;
            center.Children.Add(_tmCaption);
            center.Children.Add(_tmClock);
            ringGrid.Children.Add(center);
            // the wheel over the ring: one minute per notch, only while nothing runs
            ringGrid.PreviewMouseWheel += (s, e) =>
            {
                e.Handled = true;
                if (ts.Timer.IsActive) return;
                _tmWheel += e.Delta;
                if (Math.Abs(_tmWheel) < 120) return;
                int by = _tmWheel / 120;
                _tmWheel -= by * 120;
                ts.SetMinutes(ts.Timer.Minutes + by);
            };
            ringGrid.ToolTip = "Scroll to change the length by one minute";
            sp.Children.Add(ringGrid);

            _tmLine = Text("", 12.5, "Sage", FontWeights.Normal, null);
            _tmLine.HorizontalAlignment = HorizontalAlignment.Center;
            _tmLine.Margin = new Thickness(0, 8, 0, 0);
            Typography.SetNumeralAlignment(_tmLine, FontNumeralAlignment.Tabular);
            sp.Children.Add(_tmLine);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
            _tmResetBtn = Btn("Icon", TmReset, "Reset the timer", (s, e) => ts.ResetTimer());
            _tmMain = TmPrimary(out _tmMainIcon, out _tmMainText, (s, e) =>
            {
                if (ts.Timer.IsActive) ts.PauseOrResume(); else ts.StartTimer();
            });
            _tmPlus = Btn("Icon", "+1", "One more minute", (s, e) => ts.AddMinute());
            _tmPlus.FontSize = 12.5;
            _tmPlus.SetResourceReference(FontFamilyProperty, "UiFont");
            row.Children.Add(_tmResetBtn);
            row.Children.Add(_tmMain);
            row.Children.Add(_tmPlus);
            sp.Children.Add(row);

            // one tap: choose a length and start
            var presets = new UIElement[FreeTimer.Presets.Length];
            _tmPresets.Clear();
            for (int i = 0; i < presets.Length; i++)
            {
                int minutes = FreeTimer.Presets[i];
                Button b = Btn("Soft", TimeWords.Length(minutes), "Start a " + TimeWords.Length(minutes) + " timer", (s, e) => ts.StartTimer(minutes));
                b.Padding = new Thickness(0, 6, 0, 6);
                b.FontSize = 12;
                _tmPresets.Add(b);
                presets[i] = b;
            }
            Grid quick = Columns(presets);
            quick.Margin = new Thickness(0, 14, 0, 0);
            sp.Children.Add(quick);

            // an own length, and what the timer is for
            var own = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            own.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            own.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            own.Children.Add(Field(out _tmLabel, "Label (optional)", "Timer label"));
            _tmLabel.MaxLength = FreeTimer.MaxLabel;
            _tmLabel.Text = ts.Timer.Label;
            _tmLabel.TextChanged += (s, e) => { if (_tmLabel.Text != ts.Timer.Label) { ts.SetLabel(_tmLabel.Text); PaintTimer(); } };
            _tmLabel.KeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (!ts.Timer.IsActive) ts.StartTimer();
            };
            StackPanel stepper = TmStepper(out _tmLength, out _tmLess, out _tmMore, 76, "Shorter", "Longer", by => ts.SetMinutes(FreeTimer.Step(ts.Timer.Minutes, by)));
            stepper.Margin = new Thickness(8, 0, 0, 0);
            stepper.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(stepper, 1);
            own.Children.Add(stepper);
            sp.Children.Add(own);

            g.Children.Add(sp);
            return g;
        }

        private Grid BuildWatchView()
        {
            TimeService ts = _c.Time;
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var top = new StackPanel();
            _swClock = Num(40, "Cream", FontWeights.Light);
            _swClock.HorizontalAlignment = HorizontalAlignment.Center;
            _swClock.Margin = new Thickness(0, 14, 0, 0);
            top.Children.Add(_swClock);
            _swLine = Text("", 12.5, "Sage", FontWeights.Normal, null);
            _swLine.HorizontalAlignment = HorizontalAlignment.Center;
            Typography.SetNumeralAlignment(_swLine, FontNumeralAlignment.Tabular);
            top.Children.Add(_swLine);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
            _swResetBtn = Btn("Icon", TmReset, "Reset the stopwatch", (s, e) => ts.WatchReset());
            _swMain = TmPrimary(out _swMainIcon, out _swMainText, (s, e) => ts.WatchStartOrPause());
            _swLap = Btn("Icon", TmFlag, "Lap", (s, e) => ts.WatchLap());
            ToolTipService.SetShowOnDisabled(_swLap, true);
            row.Children.Add(_swResetBtn);
            row.Children.Add(_swMain);
            row.Children.Add(_swLap);
            top.Children.Add(row);

            _swHead = WatchRow(Caption("LAPS"), WatchWord("LAP TIME"), WatchWord("TOTAL"));
            _swHead.Margin = new Thickness(0, 16, 0, 4);
            top.Children.Add(_swHead);
            g.Children.Add(top);

            _swLaps = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            _swScroll = ScrollerSmart(_swLaps);
            Grid.SetRow(_swScroll, 1);
            g.Children.Add(_swScroll);
            return g;
        }

        private static TextBlock WatchWord(string s)
        {
            return Text(s, 10, "Muted", FontWeights.SemiBold, null);
        }

        private static Grid WatchRow(TextBlock name, TextBlock lap, TextBlock total)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            lap.HorizontalAlignment = total.HorizontalAlignment = HorizontalAlignment.Right;
            name.VerticalAlignment = lap.VerticalAlignment = total.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(lap, 1);
            Grid.SetColumn(total, 2);
            g.Children.Add(name);
            g.Children.Add(lap);
            g.Children.Add(total);
            return g;
        }

        /// <summary>The page in place of the Focus page, or back. The same motion as the other pages inside a tab.</summary>
        private void ShowTimePage(bool on, bool animate)
        {
            if (_tmPage == null) return;
            _tmFocus.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            _tmCorner.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            _tmPage.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            _tmWheel = 0;
            FrameworkElement show = on ? (FrameworkElement)_tmPage : _tmFocus;
            show.BeginAnimation(OpacityProperty, null);
            show.RenderTransform = null;
            if (on) { PaintTimer(); PaintWatch(); }
            else PaintTimeCorner();
            if (!animate || Reduced || !Showing(TabFocus)) return;
            show.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
            var slide = new TranslateTransform(on ? 14 : -14, 0);
            show.RenderTransform = slide;
            slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        private void ShowTimeView(bool watch)
        {
            _tmWatch = watch;
            _tmTimerView.Visibility = watch ? Visibility.Collapsed : Visibility.Visible;
            _tmWatchView.Visibility = watch ? Visibility.Visible : Visibility.Collapsed;
            Grid show = watch ? _tmWatchView : _tmTimerView;
            show.BeginAnimation(OpacityProperty, null);
            PaintTimer();
            PaintWatch();
            if (!Reduced && Showing(TabFocus)) show.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        }

        /// <summary>Every tick while the Focus tab is on screen: the corner button, and the page when it is open.</summary>
        private void RefreshTime()
        {
            if (_tmPage == null) return;
            if (!TimePageOpen) { PaintTimeCorner(); return; }
            if (_tmWatch) PaintWatch(); else PaintTimer();
        }

        /// <summary>The service has news: a timer started or ended, a lap, a reminder changed (here or on another island).</summary>
        public void TimeChanged()
        {
            if (_tmPage != null && _state.Mode == IslandMode.Dash && _tab == TabFocus) RefreshTime();
            RemindersChanged();
        }

        private static void TmSet(TextBlock t, string text)
        {
            if (t.Text != text) t.Text = text;
        }

        private static void TmBrush(TextBlock t, string brush)
        {
            if (Equals(t.Tag, brush)) return;
            t.Tag = brush;
            t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        }

        private static void TmEnable(UIElement e, bool on)
        {
            if (e.IsEnabled != on) e.IsEnabled = on;
        }

        /// <summary>The corner button: a clock; with the time that is left beside it while a timer runs; gold when the time is up.</summary>
        private void PaintTimeCorner()
        {
            FreeTimer t = _c.Time.Timer;
            bool active = t.IsActive, done = t.State == FreeTimerState.Done;
            string look = active ? (t.State == FreeTimerState.Paused ? "paused" : "running") : (done ? "done" : "");
            if (look != _tmCornerLook)
            {
                _tmCornerLook = look;
                _tmCornerTime.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                _tmCorner.Width = active ? double.NaN : 28;
                _tmCorner.Padding = new Thickness(0);
                ((FrameworkElement)_tmCorner.Content).Margin = active ? new Thickness(9, 0, 10, 0) : new Thickness(0);
                if (done) _tmCornerIcon.SetResourceReference(TextBlock.ForegroundProperty, "Gold");
                else _tmCornerIcon.ClearValue(TextBlock.ForegroundProperty);
                _tmCornerTime.Opacity = t.State == FreeTimerState.Paused ? 0.6 : 1;
                string tip = "Timer and stopwatch" + (done ? " · time is up" : (t.State == FreeTimerState.Paused ? " · paused" : ""));
                _tmCorner.ToolTip = tip;
            }
            if (active) TmSet(_tmCornerTime, Fmt.Countdown(t.Left(_c.Time.Now)));
        }

        private void PaintTimer()
        {
            if (_tmPage == null) return;
            TimeService ts = _c.Time;
            FreeTimer t = ts.Timer;
            DateTime now = ts.Now;
            CultureInfo cu = CultureInfo.CurrentCulture;
            FreeTimerState state = t.State;
            bool active = t.IsActive;

            double left = t.Fraction(now);
            if (Math.Abs(_tmRing.Progress - left) > 0.0005) _tmRing.Progress = left;
            string clock = Fmt.Countdown(t.Left(now));
            TmSet(_tmClock, clock);
            double size = clock.Length >= 8 ? 24 : 30;     // ten hours and more: smaller, so the digits stay inside the ring
            if (_tmClock.FontSize != size) _tmClock.FontSize = size;
            string label = t.Label.Length > 0 ? t.Label.ToUpper(cu) : "TIMER";
            TmSet(_tmCaption, state == FreeTimerState.Paused ? "PAUSED" : (state == FreeTimerState.Done ? "TIME IS UP" : label));
            TmBrush(_tmCaption, state == FreeTimerState.Done ? "Gold" : "Muted");

            DateTime endLocal = state == FreeTimerState.Idle ? DateTime.MinValue : TimeZoneInfo.ConvertTimeFromUtc(t.EndUtc, ts.Reminders.Zone);
            string line;
            switch (state)
            {
                case FreeTimerState.Running: line = TimeWords.Until(endLocal, t.Total, cu); break;
                case FreeTimerState.Paused: line = TimeWords.PausedLine(t.Total); break;
                case FreeTimerState.Done: line = TimeWords.EndedLine(endLocal, t.Total, cu); break;
                default: line = TmIdleLine; break;
            }
            TmSet(_tmLine, line);
            TmBrush(_tmLine, state == FreeTimerState.Running ? "Sage" : "Muted");

            string main = state == FreeTimerState.Running ? "Pause" : (state == FreeTimerState.Paused ? "Resume" : (state == FreeTimerState.Done ? TimeWords.Again : "Start"));
            if (_tmMainText.Text != main)
            {
                _tmMainText.Text = main;
                _tmMainIcon.Text = state == FreeTimerState.Running ? TmPause : TmPlay;
                AutomationProperties.SetName(_tmMain, main);
                _tmMain.ToolTip = state == FreeTimerState.Done ? "The same length once more" : null;
            }
            TmEnable(_tmResetBtn, state != FreeTimerState.Idle);
            _tmResetBtn.ToolTip = state == FreeTimerState.Done ? TimeWords.Done : "Reset the timer";
            TmEnable(_tmPlus, active && t.Total.TotalMinutes + 1 <= FreeTimer.MaxMinutes);
            foreach (Button b in _tmPresets) TmEnable(b, !active);
            TmEnable(_tmLess, !active && t.Minutes > FreeTimer.MinMinutes);
            TmEnable(_tmMore, !active && t.Minutes < FreeTimer.MaxMinutes);
            TmSet(_tmLength, TimeWords.Length(t.Minutes));
            // an automation (or another island) gave the timer its label: the field follows, unless you are typing in it
            if (_tmLabel.Text != t.Label && !_tmLabel.IsKeyboardFocused && FreeTimer.CleanLabel(_tmLabel.Text) != t.Label) _tmLabel.Text = t.Label;
        }

        private void PaintWatch()
        {
            if (_tmPage == null) return;
            TimeService ts = _c.Time;
            LapWatch w = ts.Watch;
            DateTime now = ts.Now;
            TimeSpan elapsed = w.Elapsed(now);
            IList<Lap> laps = w.Laps;
            TmSet(_swClock, TimeWords.Watch(elapsed));
            if (laps.Count > 0)
            {
                TmSet(_swLine, "lap " + (laps.Count + 1).ToString(CultureInfo.InvariantCulture) + " · " + TimeWords.Watch(elapsed - laps[0].Total));
                TmBrush(_swLine, w.Running ? "Sage" : "Muted");
            }
            else
            {
                TmSet(_swLine, w.Running ? "running" : (w.Started ? "paused" : "ready"));
                TmBrush(_swLine, w.Running ? "Sage" : "Muted");
            }
            string main = w.Running ? "Pause" : (w.Started ? "Resume" : "Start");
            if (_swMainText.Text != main)
            {
                _swMainText.Text = main;
                _swMainIcon.Text = w.Running ? TmPause : TmPlay;
                AutomationProperties.SetName(_swMain, main);
            }
            TmEnable(_swResetBtn, w.Started);
            TmEnable(_swLap, w.Running && !w.Full);
            _swLap.ToolTip = w.Full ? "99 laps is the most" : "Lap";

            string sig = laps.Count.ToString(CultureInfo.InvariantCulture) + "|" + (laps.Count > 0 ? laps[0].Total.Ticks : 0);
            if (sig != _swSig)
            {
                _swSig = sig;
                _swLaps.Children.Clear();
                _swHead.Visibility = laps.Count > 0 ? Visibility.Visible : Visibility.Hidden;
                if (laps.Count == 0)
                {
                    TextBlock none = Note("Lap marks a time and keeps counting. Laps show up here, the newest on top.", 12, "Muted");
                    none.TextAlignment = TextAlignment.Center;
                    none.Margin = new Thickness(20, 0, 12, 0);
                    _swLaps.Children.Add(none);
                }
                foreach (Lap lap in laps)
                {
                    TextBlock name = Text("Lap " + lap.Number.ToString(CultureInfo.InvariantCulture), 12.5, "Muted", FontWeights.Normal, null);
                    TextBlock time = Num(12.5, "Cream", FontWeights.Normal);
                    time.Text = TimeWords.Lap(lap.Time);
                    TextBlock total = Num(12.5, "Muted", FontWeights.Normal);
                    total.Text = TimeWords.Lap(lap.Total);
                    Grid row = WatchRow(name, time, total);
                    row.Height = 26;
                    _swLaps.Children.Add(row);
                }
                _swScroll.ScrollToVerticalOffset(0);
            }

            // tenths need more than the app's quarter-second tick: a timer of the page's own, only while it is on screen and running
            bool fast = w.Running && _tmWatch && TimePageOpen && Showing(TabFocus);
            if (fast && _swTimer == null)
            {
                _swTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                _swTimer.Tick += (s, e) =>
                {
                    if (_c.Time.Watch.Running && _tmWatch && TimePageOpen && Showing(TabFocus)) PaintWatch();
                    else _swTimer.Stop();
                };
            }
            if (fast && !_swTimer.IsEnabled) _swTimer.Start();
        }

        // ================================================================================ the automations editor: "Start a timer"

        /// <summary>The editor's subjects with "Timer": a row of its own under the actions, the last chip of the triggers.</summary>
        private static string[][] RuleTimerSubject(string[][] rows, bool forDo)
        {
            var list = new List<string[]>(rows);
            // the chip joins the last row while it has room (as a trigger it is the last chip of the second row; as
            // an action it shares the third row with "Brightness"), otherwise it starts a row of its own
            if (forDo && list[list.Count - 1].Length >= 3) list.Add(new[] { "Timer" });
            else
            {
                var last = new List<string>(list[list.Count - 1]);
                if (forDo) last.Insert(0, "Timer"); else last.Add("Timer");
                list[list.Count - 1] = last.ToArray();
            }
            return list.ToArray();
        }

        /// <summary>What "Start a timer" still needs: its length, and a label if you like.</summary>
        private void AddRuleTimer()
        {
            int minutes;
            string label;
            if (!TimeWords.TryRule(_ruDraft.DoArg, out minutes, out label)) { minutes = 25; label = ""; }
            TextBlock value = null;
            TextBox box = null;
            Button less, more;
            Action<int> step = by =>
            {
                if (_ruDraft == null) return;
                int m;
                string l;
                if (!TimeWords.TryRule(_ruDraft.DoArg, out m, out l)) m = 25;
                m = FreeTimer.Step(m, by);
                _ruDraft.DoArg = TimeWords.JoinRule(m, box.Text);
                value.Text = TimeWords.Length(m);
                PaintRuleEditor();
            };
            StackPanel stepper = TmStepper(out value, out less, out more, 76, "Shorter", "Longer", step);
            value.Text = TimeWords.Length(minutes);
            _ruExtras.Children.Add(Row("Length", null, stepper));
            Border field = Field(out box, "Label (optional)", "Timer label");
            box.MaxLength = FreeTimer.MaxLabel;
            box.Text = label;
            box.TextChanged += (s, e) =>
            {
                if (_ruDraft == null || _ruDraft.Do != "TimerStart") return;
                int m;
                string l;
                if (!TimeWords.TryRule(_ruDraft.DoArg, out m, out l)) m = 25;
                _ruDraft.DoArg = TimeWords.JoinRule(m, box.Text);
                PaintRuleEditor();
            };
            field.Margin = new Thickness(0, 2, 0, 0);
            _ruExtras.Children.Add(field);
            AddRuleNote("The timer on the Focus tab. Nothing happens while one is already running.", "Muted");
        }
    }
}
