using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ForestFocus.Core;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace ForestFocus.App
{
    /// <summary>
    /// The Tools tab's Calendar view: a month, the days that have something, the chosen day's events, and two more
    /// pages (your calendars, and the steps that connect one). Read-only. A calendar's address is taken from the
    /// clipboard by one button and is never drawn.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private const int CalMonthPage = 0, CalListPage = 1, CalStepsPage = 2;
        private const string CalGoogleSettings = "https://calendar.google.com/calendar/u/0/r/settings";

        private sealed class CalCell
        {
            public Button Button;
            public Border Circle;
            public TextBlock Number;
            public Ellipse Dot;
            public DateTime Day;
            public int Look = -1;       // 0 ordinary, 1 today, 2 chosen
        }

        private Grid[] _calPages;
        private int _calPage;
        private bool _calDirty = true, _calHooked;
        private long _calMinute;
        private DateTime _calLeftUtc = DateTime.MinValue;

        // the month page
        private readonly CalCell[] _calCells = new CalCell[CalendarMonth.Cells];
        private TextBlock _calTitle, _calDayLine, _calStatus;
        private Button _calTodayButton, _calCheck;
        private Ellipse _calLinkDot;
        private Grid _calDays;
        private Border _calAgenda;
        private DateTime _calShown, _calChosen, _calToday;  // the month on screen (its first day), the chosen day, today
        private string _calAgendaSig;
        private DateTime _calListDay;                       // the day whose list is drawn (it keeps its scroll position)
        private string _calOpenKey;                         // the event whose row is open
        private Action _calCloseOpen;
        private DateTime _calConnectedUtc = DateTime.MinValue, _calWheelUtc = DateTime.MinValue;
        private int _calWheel;
        private DispatcherTimer _calPatience;               // "Getting your events…" only shows when it takes a moment
        private bool _calPatient;

        // the calendars page
        private StackPanel _calList;
        private Button _calUpdate;
        private string _calArmed;                           // the calendar whose bin was clicked once
        private DateTime _calArmedUtc;

        // the connect steps
        private StackPanel _calSteps;
        private Button _calStepsBack;
        private FrameworkElement _calChips;
        private string _calProvider = "Google";
        private bool _calConnecting, _calOnClipboard;
        private CalendarAddResult _calProblem = CalendarAddResult.Ok;

        private bool CalOnScreen { get { return _calPages != null && Showing(TabCalendar); } }
        private bool _calTabShown;                          // the Calendar tab was last told it is on screen

        /// <summary>The Calendar tab (it was a view of the Tools tab until 2026-12-05; the owner wanted a tab of its own).</summary>
        private Grid BuildCalendarTab()
        {
            var p = new Grid();
            p.Children.Add(BuildCalendarView());
            return p;
        }

        /// <summary>The Calendar tab came on screen / left it (called whenever any tab or the mode changes).</summary>
        private void CalendarTabActive(bool on)
        {
            if (on == _calTabShown) return;
            _calTabShown = on;
            CalendarActive(on);
            if (on) RefreshCalendar();
        }

        private Grid BuildCalendarView()
        {
            var g = new Grid();
            _calToday = TestArgs.LocalNow.Date;
            _calChosen = _calToday;
            _calShown = new DateTime(_calToday.Year, _calToday.Month, 1);
            _calPages = new[] { BuildCalMonthPage(), BuildCalListPage(), BuildCalStepsPage(), BuildRemPage() };
            for (int i = 0; i < _calPages.Length; i++)
            {
                _calPages[i].Visibility = i == CalMonthPage ? Visibility.Visible : Visibility.Collapsed;
                g.Children.Add(_calPages[i]);
            }
            // the pointer came back from the browser: keep the steps open, and see whether an address was copied
            if (!_calHooked)
            {
                _calHooked = true;
                MouseEnter += (s, e) =>
                {
                    if (_calPage != CalStepsPage || !CalOnScreen) return;
                    HoldOpen(300);
                    if (!_calConnecting) CalLookAtClipboard();
                };
            }
            CalAttention();
            return g;
        }

        /// <summary>About once a second while the view is on screen, and at once when it opens.</summary>
        private void RefreshCalendar()
        {
            if (_calPages == null) return;
            DateTime utc = TestArgs.UtcNow, today = utc.ToLocalTime().Date;
            if (today != _calToday)
            {
                // midnight: "today" moves on, and with it the chosen day when that was today
                if (_calChosen == _calToday)
                {
                    _calChosen = today;
                    if (_calShown.Year == _calToday.Year && _calShown.Month == _calToday.Month) _calShown = new DateTime(today.Year, today.Month, 1);
                }
                _calToday = today;
                _calDirty = true;
            }
            if (_calConnectedUtc != DateTime.MinValue && (utc - _calConnectedUtc).TotalSeconds >= 5) { _calConnectedUtc = DateTime.MinValue; _calDirty = true; }
            if (_calArmed != null && (utc - _calArmedUtc).TotalSeconds > 5) { _calArmed = null; _calDirty = true; }
            long minute = utc.Ticks / TimeSpan.TicksPerMinute; // "in 10 min" and "updated 5 min ago" stay true
            if (minute != _calMinute) { _calMinute = minute; _calDirty = true; }
            if (_calDirty) CalRender();
        }

        /// <summary>The view came on screen / left it.</summary>
        private void CalendarActive(bool on)
        {
            _c.Calendar.Viewing(this, on);
            if (_calPages == null) return;
            DateTime utc = TestArgs.UtcNow;
            if (!on)
            {
                _calLeftUtc = utc;
                if (_calPage == CalStepsPage) HoldOpen(0);
                return;
            }
            // it always opens on this month with today chosen, and after a longer while on the month page
            _calToday = utc.ToLocalTime().Date;
            _calChosen = _calToday;
            _calShown = new DateTime(_calToday.Year, _calToday.Month, 1);
            _calOpenKey = null;
            if (_calPage != CalMonthPage && !_calConnecting && _calLeftUtc != DateTime.MinValue && (utc - _calLeftUtc).TotalMinutes > 10) CalShowPage(CalMonthPage, 0);
            if (_calPage == CalStepsPage)
            {
                HoldOpen(300);
                if (!_calConnecting) CalLookAtClipboard();
            }
            _calDirty = true;
        }

        /// <summary>The calendar service has news (events loaded, a calendar added or removed).</summary>
        public void CalendarChanged()
        {
            if (_calPages == null) return;
            CalAttention();
            _calDirty = true;
            _calAgendaSig = null;
            if (!CalOnScreen) return;
            if (_calPage == CalStepsPage) CalRenderSteps();
            else CalRender();
        }

        /// <summary>Rows for the Settings tab: the calendar has none, everything about it is in its own view.</summary>
        private void AddCalendarSettings(StackPanel sp) { }

        /// <summary>The gold dot on the Calendar tab: a calendar must be connected again. Nothing else lights it.</summary>
        private void CalAttention()
        {
            bool needs = false;
            foreach (CalendarInfo c in _c.Calendar.Calendars()) if (CalNeedsYou(c)) needs = true;
            TabAttention(TabCalendar, needs, "A calendar must be connected again");
        }

        private static bool CalNeedsYou(CalendarInfo c) { return c.Health == CalendarHealth.Gone || c.Health == CalendarHealth.Locked; }

        private void CalRender()
        {
            _calDirty = false;
            if (_calPage == CalMonthPage) CalRenderMonth();
            else if (_calPage == CalListPage) CalRenderList();
            else if (_calPage == CalRemPage) RemRender();
        }

        /// <summary>Changes the page. dir: 1 = forward (slides in from the right), -1 = back, 0 = no motion.</summary>
        private void CalShowPage(int page, int dir)
        {
            if (_calPage == CalStepsPage && page != CalStepsPage) HoldOpen(0);
            bool arrive = page == CalStepsPage && _calPage != CalStepsPage;
            _calPage = page;
            for (int i = 0; i < _calPages.Length; i++) _calPages[i].Visibility = i == page ? Visibility.Visible : Visibility.Collapsed;
            if (page == CalStepsPage)
            {
                if (arrive) { _calProblem = CalendarAddResult.Ok; _calOnClipboard = CalClipboardHasAddress(); }
                if (CalOnScreen) HoldOpen(300); // you are about to follow steps in the browser
                CalRenderSteps();
            }
            else
            {
                _calArmed = null;
                _calAgendaSig = null;
                CalRender();
            }
            Grid p = _calPages[page];
            p.BeginAnimation(OpacityProperty, null);
            p.RenderTransform = null;
            if (dir == 0 || Reduced) return;
            p.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
            var tt = new TranslateTransform(14 * dir, 0);
            p.RenderTransform = tt;
            tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        private static void CalSetName(FrameworkElement fe, string name, bool tooltip)
        {
            AutomationProperties.SetName(fe, name);
            if (tooltip) fe.ToolTip = name;
        }

        private static void CalEnable(UIElement e, bool on)
        {
            e.IsEnabled = on;
            e.Opacity = on ? 1 : 0.45;
        }

        // ---------------------------------------------------------------- the month page

        private Grid BuildCalMonthPage()
        {
            CultureInfo cu = CultureInfo.CurrentCulture;
            var g = new Grid();
            foreach (double h in new[] { 30.0, 18, 168, 8, 18 }) g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(h) });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // header: month | Today | previous, next | your calendars
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 5; i++) head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _calTitle = Text("", 14, "Cream", FontWeights.SemiBold, "DisplayFont");
            _calTitle.VerticalAlignment = VerticalAlignment.Center;
            _calTitle.HorizontalAlignment = HorizontalAlignment.Left;
            _calTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            _calTitle.Background = Brushes.Transparent;
            _calTodayButton = Small(Btn("Soft", "Today", "Back to today", (s, e) => CalGoTo(_calToday, _calToday)));
            _calTodayButton.Margin = new Thickness(0, 0, 4, 0);
            _calTodayButton.VerticalAlignment = VerticalAlignment.Center;
            Button prev = Btn("Bare", "", "Previous month", (s, e) => CalMove(-1));
            Button next = Btn("Bare", "", "Next month", (s, e) => CalMove(1));
            Button link = Btn("Bare", "", "Your calendars", (s, e) => CalShowPage(_c.Calendar.Count == 0 ? CalStepsPage : CalListPage, 1));
            _calLinkDot = new Ellipse { Width = 5, Height = 5, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 5, 0), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            _calLinkDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Gold");
            var linkBox = new Grid { Margin = new Thickness(4, 0, 0, 0) };
            linkBox.Children.Add(link);
            linkBox.Children.Add(_calLinkDot);
            UIElement[] parts = { _calTitle, _calTodayButton, prev, next, RemBell(), linkBox };
            for (int i = 0; i < parts.Length; i++) { Grid.SetColumn(parts[i], i); head.Children.Add(parts[i]); }
            g.Children.Add(head);

            // weekday names, starting on the day Windows is set to
            var names = new Grid();
            int first = (int)cu.DateTimeFormat.FirstDayOfWeek;
            for (int i = 0; i < 7; i++)
            {
                names.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                TextBlock t = Text(cu.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)((first + i) % 7)), 10.5, "Muted", FontWeights.Normal, null);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(t, i);
                names.Children.Add(t);
            }
            Grid.SetRow(names, 1);
            g.Children.Add(names);

            // six weeks, always: the list below never jumps
            _calDays = new Grid { Background = Brushes.Transparent };
            for (int i = 0; i < 7; i++) _calDays.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 6; i++) _calDays.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
            for (int i = 0; i < _calCells.Length; i++)
            {
                var c = new CalCell();
                c.Number = Num(12, "Cream", FontWeights.Normal);
                c.Number.HorizontalAlignment = HorizontalAlignment.Center;
                c.Number.VerticalAlignment = VerticalAlignment.Center;
                c.Circle = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Margin = new Thickness(0, 1, 0, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Child = c.Number };
                c.Dot = new Ellipse { Width = 4, Height = 4, Margin = new Thickness(0, 23, 0, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Hidden };
                c.Dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Sage");
                var box = new Grid { Height = 28 };
                box.Children.Add(c.Circle);
                box.Children.Add(c.Dot);
                CalCell cell = c;
                c.Button = Btn("RowButton", box, null, (s, e) => CalChoose(cell.Day));
                c.Button.Padding = new Thickness(0);
                c.Button.Height = 28;
                Grid.SetColumn(c.Button, i % 7);
                Grid.SetRow(c.Button, i / 7);
                _calDays.Children.Add(c.Button);
                _calCells[i] = c;
            }
            // the wheel turns months: one notch one month, and a free-spinning wheel does not run through the year
            _calDays.PreviewMouseWheel += (s, e) =>
            {
                e.Handled = true;
                _calWheel += e.Delta;
                if (Math.Abs(_calWheel) < 120) return;
                int dir = _calWheel > 0 ? -1 : 1;
                _calWheel = 0;
                DateTime now = TestArgs.UtcNow;
                if ((now - _calWheelUtc).TotalMilliseconds < 150) return;
                _calWheelUtc = now;
                CalMove(dir);
            };
            Grid.SetRow(_calDays, 2);
            g.Children.Add(_calDays);

            // the chosen day, and one word about the calendars
            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _calDayLine = Caption("");
            _calDayLine.VerticalAlignment = VerticalAlignment.Center;
            _calDayLine.TextTrimming = TextTrimming.CharacterEllipsis;
            _calStatus = Text("", 11, "Muted", FontWeights.Normal, null);
            _calStatus.VerticalAlignment = VerticalAlignment.Center;
            _calStatus.Margin = new Thickness(8, 0, 0, 0);
            _calStatus.Background = Brushes.Transparent; // so its tooltip works over the whole word
            _calCheck = Btn("RowButton", Text("Check your calendars", 11, "Gold", FontWeights.Normal, null), "A calendar must be connected again", (s, e) => CalShowPage(CalListPage, 1));
            AutomationProperties.SetName(_calCheck, "Check your calendars");
            _calCheck.Padding = new Thickness(6, 9, 6, 4);       // 28 high: it borrows the gap above, the line stays 18
            _calCheck.Margin = new Thickness(0, -8, -6, -2);
            _calCheck.Visibility = Visibility.Collapsed;
            Grid.SetColumn(_calStatus, 1);
            Grid.SetColumn(_calCheck, 1);
            line.Children.Add(_calDayLine);
            line.Children.Add(_calStatus);
            line.Children.Add(_calCheck);
            Grid.SetRow(line, 4);
            g.Children.Add(line);

            _calAgenda = new Border();
            Grid.SetRow(_calAgenda, 5);
            g.Children.Add(_calAgenda);
            return g;
        }

        private void CalMove(int months)
        {
            DateTime m = _calShown.AddMonths(months);
            if (m.Year < 1900 || m.Year > 2200) return;
            bool thisMonth = m.Year == _calToday.Year && m.Month == _calToday.Month;
            CalGoTo(m, thisMonth ? _calToday : m);
        }

        private void CalChoose(DateTime day)
        {
            if (day == _calChosen) return;
            if (day.Year != _calShown.Year || day.Month != _calShown.Month) { CalGoTo(day, day); return; }
            _calChosen = day;
            _calOpenKey = null;
            CalRenderMonth();
            if (!Reduced) _calAgenda.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        }

        /// <summary>Shows a month with a day chosen. The grid slides in from the side the month comes from.</summary>
        private void CalGoTo(DateTime month, DateTime chosen)
        {
            var m = new DateTime(month.Year, month.Month, 1);
            int dir = m > _calShown ? 1 : (m < _calShown ? -1 : 0);
            _calShown = m;
            _calChosen = chosen.Date;
            _calOpenKey = null;
            CalRenderMonth();
            if (dir == 0 || Reduced) return;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _calDays.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            var tt = new TranslateTransform(8 * dir, 0);
            _calDays.RenderTransform = tt;
            tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            _calAgenda.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        }

        private void CalRenderMonth()
        {
            CultureInfo cu = CultureInfo.CurrentCulture;
            List<CalendarInfo> cals = _c.Calendar.Calendars();
            _calTitle.Text = CalendarWords.MonthTitle(_calShown, cu);
            _calTitle.ToolTip = CalUpdatedTip(cals, cu);
            bool home = _calShown.Year == _calToday.Year && _calShown.Month == _calToday.Month && _calChosen == _calToday;
            _calTodayButton.Visibility = home ? Visibility.Hidden : Visibility.Visible;

            DateTime first = CalendarMonth.GridStart(_calShown, cu.DateTimeFormat.FirstDayOfWeek);
            DateTime fromUtc = first.ToUniversalTime(), toUtc = first.AddDays(CalendarMonth.Cells).ToUniversalTime();
            _c.Calendar.Want(fromUtc, toUtc);
            List<CalendarEvent> events = _c.Calendar.Between(fromUtc, toUtc);
            bool[] dots = CalendarMonth.Dots(events, first, TimeZoneInfo.Local);
            RemDots(dots, first);
            bool needs = false;
            foreach (CalendarInfo c in cals) if (CalNeedsYou(c)) needs = true;
            _calLinkDot.Visibility = needs ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < _calCells.Length; i++)
            {
                CalCell c = _calCells[i];
                DateTime d = first.AddDays(i);
                if (d != c.Day)
                {
                    c.Day = d;
                    c.Number.Text = d.Day.ToString(CultureInfo.InvariantCulture);
                    AutomationProperties.SetName(c.Button, CalendarWords.CellName(d, cu));
                }
                double opacity = d.Month == _calShown.Month ? 1 : 0.45;
                if (c.Button.Opacity != opacity) c.Button.Opacity = opacity;
                Visibility dot = dots[i] ? Visibility.Visible : Visibility.Hidden;
                if (c.Dot.Visibility != dot) c.Dot.Visibility = dot;
                int look = d == _calToday ? 1 : (d == _calChosen ? 2 : 0);
                if (look == c.Look) continue;
                c.Look = look;
                if (look == 0) { c.Circle.ClearValue(Border.BackgroundProperty); c.Circle.ClearValue(Border.BorderBrushProperty); }
                else
                {
                    c.Circle.SetResourceReference(Border.BackgroundProperty, look == 1 ? "Sage" : "SurfaceHover");
                    c.Circle.SetResourceReference(Border.BorderBrushProperty, look == 1 ? "Sage" : "Hairline");
                }
                c.Number.SetResourceReference(TextBlock.ForegroundProperty, look == 1 ? "OnAccent" : "Cream");
                c.Number.FontWeight = look == 1 ? FontWeights.SemiBold : FontWeights.Normal;
            }
            CalRenderDay(events, cals, cu);
        }

        private static string CalWhen(DateTime utc, CultureInfo cu)
        {
            DateTime local = utc.ToLocalTime();
            string time = CalendarWords.Time(local, cu);
            return local.Date == TestArgs.LocalNow.Date ? time : CalendarWords.ShortDate(local, cu) + " " + time;
        }

        /// <summary>The month title's tooltip: how fresh the events are. Nothing while no calendar was read.</summary>
        private static string CalUpdatedTip(List<CalendarInfo> cals, CultureInfo cu)
        {
            DateTime oldest = DateTime.MaxValue;
            bool stale = false;
            foreach (CalendarInfo c in cals)
            {
                if (c.Read && c.ReadUtc < oldest) oldest = c.ReadUtc;
                if (c.Health == CalendarHealth.Stale) stale = true;
            }
            if (oldest == DateTime.MaxValue) return null;
            return stale ? "Could not update. Last updated " + CalWhen(oldest, cu) + "." : "Updated " + CalendarWords.Ago(TestArgs.UtcNow - oldest);
        }

        /// <summary>The day line, the status word and the list under the month.</summary>
        private void CalRenderDay(List<CalendarEvent> events, List<CalendarInfo> cals, CultureInfo cu)
        {
            DateTime now = TestArgs.LocalNow;
            _calDayLine.Text = CalendarWords.DayLine(_calChosen, _calToday, cu);
            bool anyRead = false, busy = false, needs = false, stale = false, waiting = false;
            DateTime oldest = DateTime.MaxValue;
            foreach (CalendarInfo c in cals)
            {
                if (c.Read) anyRead = true;
                if (c.Busy) busy = true;
                if (CalNeedsYou(c)) needs = true;
                if (c.Health == CalendarHealth.Stale) { stale = true; if (c.Read && c.ReadUtc < oldest) oldest = c.ReadUtc; }
                if (!c.Read && (c.Busy || c.Health == CalendarHealth.Waiting)) waiting = true;
            }
            List<AgendaRow> rows = anyRead ? CalendarMonth.Agenda(events, _calChosen, now, TimeZoneInfo.Local, cu) : new List<AgendaRow>();
            List<ReminderOnDay> rem = ReminderPlan.OnDay(_c.Time.Reminders.Items, _calChosen, now);

            // the status word: the first that is true
            string word = "", brush = "Muted", tip = null;
            if (_calConnectedUtc != DateTime.MinValue) { word = "Connected"; brush = "Sage"; }
            else if (needs) word = null;
            else if (stale && anyRead) { word = "Could not update"; brush = "Gold"; tip = (oldest == DateTime.MaxValue ? "" : "Last updated " + CalWhen(oldest, cu) + ". ") + "Forest Focus tries again by itself."; }
            else if (busy && anyRead) word = "Updating…";
            else if (rows.Count > 3) word = rows.Count + " events";
            _calCheck.Visibility = word == null ? Visibility.Visible : Visibility.Collapsed;
            _calStatus.Visibility = word == null ? Visibility.Collapsed : Visibility.Visible;
            if (word != null)
            {
                _calStatus.Text = word;
                _calStatus.SetResourceReference(TextBlock.ForegroundProperty, brush);
                _calStatus.FontWeight = brush == "Sage" ? FontWeights.SemiBold : FontWeights.Normal;
                _calStatus.ToolTip = tip;
            }

            // the list: rebuilt only when what it shows changed
            string state;
            CalendarEvent coming = null;
            if (cals.Count == 0) state = "none";
            else if (anyRead)
            {
                state = "rows";
                if (rows.Count == 0)
                {
                    DateTime after = _calChosen.AddDays(1).ToUniversalTime(), utc = now.ToUniversalTime();
                    coming = _c.Calendar.NextFrom(after > utc ? after : utc);
                }
            }
            else if (waiting) state = _calPatient ? "loading" : "wait";
            else state = stale ? "failed" : (cals.Exists(c => c.Health == CalendarHealth.Gone) ? "gone" : "locked");
            if (state == "wait" || state == "loading") CalBePatient();
            else { _calPatient = false; if (_calPatience != null) _calPatience.Stop(); }

            var sig = new StringBuilder(state).Append('|').Append(_calChosen.Ticks).Append('|').Append(cals.Count).Append('|').Append(_calOpenKey);
            foreach (AgendaRow r in rows) sig.Append('|').Append(r.Event.Key).Append(r.Time).Append(r.Hint).Append(r.Over).Append(r.Event.Title).Append(r.Event.Where);
            if (coming != null) sig.Append("|next ").Append(coming.Key).Append(coming.Title);
            RemSig(sig, rem);
            if (sig.ToString() == _calAgendaSig) return;
            _calAgendaSig = sig.ToString();
            _calCloseOpen = null;
            var before = _calAgenda.Child as ScrollViewer;      // the same day drawn again stays where it was scrolled to
            double keep = before != null && _calListDay == _calChosen ? before.VerticalOffset : 0;
            _calListDay = _calChosen;

            if (state == "rows" && rows.Count > 0)
            {
                var list = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
                double timeWidth = CalendarWords.TwelveHour(cu) ? 70 : 50;
                foreach (AgendaRow r in rows) list.Children.Add(CalRow(r, timeWidth, cals.Count > 1, cu));
                RemInto(list, rows, rem, timeWidth, cu);
                ScrollViewer sv = ScrollerSmart(list);
                if (keep > 0) sv.ScrollToVerticalOffset(keep);
                _calAgenda.Child = sv;
                return;
            }
            var sp = new StackPanel();
            if (state == "none")
            {
                sp.Children.Add(Note("Connect a calendar to see your classes and deadlines here.", 12.5, "Muted"));
                Button b = Small(IconText("", "Connect a calendar", null, (s, e) => CalShowPage(CalStepsPage, 1)));
                b.Margin = new Thickness(0, 8, 0, 0);
                sp.Children.Add(b);
            }
            else if (state == "loading")
            {
                FrameworkElement bar = Busy();
                bar.Margin = new Thickness(0, 6, 0, 8);
                sp.Children.Add(bar);
                sp.Children.Add(Note("Getting your events…", 11.5, "Muted"));
            }
            else if (state == "rows")
            {
                string nothing = coming == null ? "Nothing on this day, and nothing coming up." : (_calChosen == _calToday ? "Nothing planned today." : "Nothing on this day.");
                sp.Children.Add(Note(nothing, 12.5, "Muted"));
                if (coming != null) sp.Children.Add(CalNextRow(coming, CalendarWords.TwelveHour(cu) ? 70 : 50, cu));
            }
            else if (state != "wait")
            {
                sp.Children.Add(Text("Could not get your events.", 12.5, "Gold", FontWeights.Normal, null));
                string why = state == "failed" ? "No internet, or the calendar did not answer. Forest Focus tries again by itself."
                    : (state == "gone" ? "The address stopped working. Remove the calendar and connect it again." : "This calendar must be connected again on this PC.");
                sp.Children.Add(Note(why, 11.5, "Muted"));
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
                if (state == "failed")
                {
                    Button again = Small(IconText("", "Try again", null, (s, e) => _c.Calendar.UpdateNow()));
                    again.Margin = new Thickness(0, 0, 6, 0);
                    buttons.Children.Add(again);
                }
                Button open = Small(IconText("", "Calendars", null, (s, e) => CalShowPage(CalListPage, 1)));
                open.Margin = new Thickness(0);
                buttons.Children.Add(open);
                sp.Children.Add(buttons);
            }
            _calAgenda.Child = RemAbove(sp, rem, state, keep, cu);
        }

        /// <summary>"Getting your events…" appears only when the first read takes longer than a moment.</summary>
        private void CalBePatient()
        {
            if (_calPatient) return;
            if (_calPatience == null)
            {
                _calPatience = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                _calPatience.Tick += (s, e) =>
                {
                    _calPatience.Stop();
                    _calPatient = true;
                    if (CalOnScreen && _calPage == CalMonthPage) CalRenderMonth();
                };
            }
            if (!_calPatience.IsEnabled) _calPatience.Start();
        }

        /// <summary>One event of the chosen day. A click opens it: the whole title, and when, where, which calendar.</summary>
        private Button CalRow(AgendaRow r, double timeWidth, bool severalCalendars, CultureInfo cu)
        {
            CalendarEvent ev = r.Event;
            bool named = !string.IsNullOrWhiteSpace(ev.Title);
            string title = named ? ev.Title : "No title", range = CalendarWords.Range(r, cu);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(timeWidth) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock time = Num(11.5, "Muted", FontWeights.Normal);
            time.Text = r.Time;
            time.Margin = new Thickness(0, 1, 0, 0);
            // what is over stays readable: muted, not faded
            TextBlock name = Text(title, 12.5, named && !r.Over ? "Cream" : "Muted", FontWeights.Normal, null);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            TextBlock more = Text(CalendarWords.Join(range, ev.Where, severalCalendars ? ev.Calendar : null), 11, "Muted", FontWeights.Normal, null);
            more.TextTrimming = TextTrimming.CharacterEllipsis;
            more.Margin = new Thickness(0, 2, 0, 0);
            more.Visibility = Visibility.Collapsed;
            var middle = new StackPanel();
            middle.Children.Add(name);
            middle.Children.Add(more);
            Grid.SetColumn(middle, 1);
            row.Children.Add(time);
            row.Children.Add(middle);
            if (r.Hint.Length > 0)
            {
                TextBlock hint = Text(r.Hint, 11.5, "Sage", FontWeights.SemiBold, null);
                hint.Margin = new Thickness(8, 1, 0, 0);
                Grid.SetColumn(hint, 2);
                row.Children.Add(hint);
            }
            CalAddLink(row, ev);
            string key = ev.Key + "|" + r.Time;
            Button b = null;
            Action<bool> open = on =>
            {
                name.TextWrapping = on ? TextWrapping.Wrap : TextWrapping.NoWrap;
                name.MaxHeight = on ? 51 : double.PositiveInfinity; // three lines at most
                more.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            };
            b = Btn("RowButton", row, null, (s, e) =>
            {
                bool on = _calOpenKey != key;
                if (on && _calCloseOpen != null) _calCloseOpen(); // one row is open at a time
                _calOpenKey = on ? key : null;
                _calCloseOpen = on ? (Action)(() => open(false)) : null;
                _calAgendaSig = null;
                CalOpenRow(b, open, on);
            });
            b.Padding = new Thickness(10, 6, 10, 6);
            b.Margin = new Thickness(-10, 0, 0, 0);
            b.ToolTip = CalendarWords.Join(CalendarWords.Cut(title, 60), range, CalendarWords.Cut(ev.Where, 40), ev.Calendar);
            AutomationProperties.SetName(b, "Event · " + title);
            if (key == _calOpenKey)
            {
                open(true);
                _calCloseOpen = () => open(false);
            }
            return b;
        }

        /// <summary>Opens or closes a row in 150 ms, then makes sure the opened row is in view.</summary>
        private void CalOpenRow(Button b, Action<bool> set, bool on)
        {
            double from = b.ActualHeight;
            b.BeginAnimation(HeightProperty, null);
            set(on);
            if (Reduced || from <= 0)
            {
                if (on) Dispatcher.BeginInvoke(new Action(() => b.BringIntoView()), DispatcherPriority.Loaded);
                return;
            }
            b.Measure(new Size(Math.Max(0, b.ActualWidth + b.Margin.Left + b.Margin.Right), double.PositiveInfinity));
            var a = new DoubleAnimation(from, b.DesiredSize.Height, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            a.Completed += (s, e) =>
            {
                b.BeginAnimation(HeightProperty, null);
                if (on) b.BringIntoView();
            };
            b.BeginAnimation(HeightProperty, a);
        }

        /// <summary>Under "Nothing on this day.": the next event there is. A click goes to its day.</summary>
        private Button CalNextRow(CalendarEvent ev, double timeWidth, CultureInfo cu)
        {
            DateTime start, end;
            CalendarSpan.Local(ev, TimeZoneInfo.Local, out start, out end);
            string title = string.IsNullOrWhiteSpace(ev.Title) ? "No title" : ev.Title;
            string date = start.Year == _calToday.Year ? CalendarWords.ShortDate(start, cu) : CalendarWords.ShortDate(start, cu) + " " + start.Year.ToString(CultureInfo.InvariantCulture);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(timeWidth) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock label = Text("Next", 11.5, "Muted", FontWeights.Normal, "DisplayFont");
            label.Margin = new Thickness(0, 1, 0, 0);
            TextBlock name = Text(title, 12.5, "Cream", FontWeights.Normal, null);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            TextBlock when = Text(date, 11.5, "Muted", FontWeights.Normal, null);
            when.Margin = new Thickness(8, 1, 0, 0);
            Grid.SetColumn(name, 1);
            Grid.SetColumn(when, 2);
            row.Children.Add(label);
            row.Children.Add(name);
            row.Children.Add(when);
            DateTime day = start.Date;
            Button b = Btn("RowButton", row, null, (s, e) => CalChoose(day));
            b.Padding = new Thickness(10, 6, 10, 6);
            b.Margin = new Thickness(-10, 2, -10, 0);
            b.ToolTip = CalendarWords.Join(CalendarWords.Cut(title, 60), date + (ev.AllDay ? "" : " " + CalendarWords.Time(start, cu)), CalendarWords.Cut(ev.Where, 40), ev.Calendar);
            AutomationProperties.SetName(b, "Next event · " + title);
            return b;
        }

        // ---------------------------------------------------------------- the calendars page

        private Grid CalPageHead(string title, out Button back, UIElement right)
        {
            var head = new Grid { Height = 30, Margin = new Thickness(0, 0, 0, 6) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            back = Btn("Bare", "", "Back to the month", (s, e) => CalBack());
            back.Margin = new Thickness(-7, 0, 0, 0); // the arrow itself starts where the text below starts
            TextBlock t = Text(title, 14, "Cream", FontWeights.SemiBold, "DisplayFont");
            t.VerticalAlignment = VerticalAlignment.Center;
            t.Margin = new Thickness(3, 0, 0, 0);
            Grid.SetColumn(t, 1);
            head.Children.Add(back);
            head.Children.Add(t);
            if (right != null) { Grid.SetColumn(right, 2); head.Children.Add(right); }
            return head;
        }

        /// <summary>Back: from the steps to your calendars (when there are any), from there to the month.</summary>
        private void CalBack()
        {
            if (_calConnecting) return;
            CalShowPage(_calPage == CalStepsPage && _c.Calendar.Count > 0 ? CalListPage : CalMonthPage, -1);
        }

        private Grid BuildCalListPage()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _calUpdate = Btn("Bare", "", "Update now", (s, e) => _c.Calendar.UpdateNow());
            Button back;
            g.Children.Add(CalPageHead("Calendars", out back, _calUpdate));
            _calList = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            ScrollViewer sv = ScrollerSmart(_calList);
            Grid.SetRow(sv, 1);
            g.Children.Add(sv);
            return g;
        }

        private void CalRenderList()
        {
            List<CalendarInfo> cals = _c.Calendar.Calendars();
            DateTime utc = TestArgs.UtcNow;
            bool busy = false;
            _calList.Children.Clear();
            TextBlock cap = Caption("YOUR CALENDARS");
            cap.Margin = new Thickness(0, 2, 0, 4);
            _calList.Children.Add(cap);
            foreach (CalendarInfo info in cals)
            {
                CalendarInfo c = info;
                if (c.Busy) busy = true;
                string line, brush = "Gold";
                if (_calArmed == c.Name) line = "Click again to remove";
                else if (c.Health == CalendarHealth.Locked) line = "Not readable on this PC. Remove it and connect again.";
                else if (c.Health == CalendarHealth.Gone) line = "Address stopped working. Remove it and connect again.";
                else if (c.Health == CalendarHealth.Stale) line = "Could not update · trying again soon";
                else
                {
                    brush = "Muted";
                    line = c.Read ? CalendarWords.Coming(c.Coming) + " · updated " + CalendarWords.Ago(utc - c.ReadUtc) : "Getting events…";
                }
                if (c.Hidden && brush == "Muted") line = "Hidden · not shown in the month";
                var row = new Grid { Margin = new Thickness(0, 6, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                TextBlock name = Text(c.Name, 13, "Cream", FontWeights.Normal, null);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                TextBlock state = Text(line, 11, brush, FontWeights.Normal, null);
                state.TextTrimming = TextTrimming.CharacterEllipsis;
                texts.Children.Add(name);
                texts.Children.Add(state);
                Button bin = Btn("Icon", "", "Remove " + c.Name, (s, e) => CalRemoveClicked(c.Name));
                bin.Width = bin.Height = 30;
                bin.FontSize = 11;
                bin.VerticalAlignment = VerticalAlignment.Center;
                bin.Margin = new Thickness(10, 0, 0, 0);
                Button eye = CalEyeButton(c);
                Grid.SetColumn(eye, 1);
                Grid.SetColumn(bin, 2);
                row.Children.Add(texts);
                row.Children.Add(eye);
                row.Children.Add(bin);
                _calList.Children.Add(row);
            }
            if (cals.Count >= CalendarAddress.MaxCalendars)
            {
                TextBlock full = Note("Eight calendars is the most.", 11.5, "Muted");
                full.Margin = new Thickness(0, 6, 0, 0);
                _calList.Children.Add(full);
            }
            else
            {
                Button add = Small(IconText("", "Connect another calendar", null, (s, e) => CalShowPage(CalStepsPage, 1)));
                add.Margin = new Thickness(0, 6, 0, 2);
                _calList.Children.Add(add);
            }
            CalEnable(_calUpdate, !busy && cals.Count > 0);
        }

        /// <summary>
        /// Removing takes two clicks: the first one asks ("Click again to remove", for 5 seconds), the second removes.
        /// A second click that comes right after the first (a double click) does not count.
        /// </summary>
        private void CalRemoveClicked(string name)
        {
            DateTime utc = TestArgs.UtcNow;
            double since = (utc - _calArmedUtc).TotalMilliseconds;
            if (_calArmed == name && since < 500) return;
            if (_calArmed != name || since > 5000)
            {
                _calArmed = name;
                _calArmedUtc = utc;
                CalRenderList();
                return;
            }
            _calArmed = null;
            _c.Calendar.Remove(name);
            _c.SaveSettings();
            if (_c.Calendar.Count == 0 && _calPage == CalListPage) CalShowPage(CalStepsPage, 1); // nothing left to list
        }

        // ---------------------------------------------------------------- the connect steps

        private Grid BuildCalStepsPage()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(CalPageHead("Connect a calendar", out _calStepsBack, null));
            var sp = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            string[] kinds = { "Google", "Outlook", "Canvas", "Other" };
            _calChips = (FrameworkElement)Chips(kinds, kinds, _calProvider, v =>
            {
                if (v == _calProvider) return;
                _calProvider = v;
                _calProblem = CalendarAddResult.Ok;
                CalRenderSteps();
            });
            sp.Children.Add(_calChips);
            _calSteps = new StackPanel();
            sp.Children.Add(_calSteps);
            sp.Children.Add(Note("Forest Focus only reads your calendar. The address is kept protected on this PC and cleared from the clipboard. Events are not saved.", 10.5, "Muted"));
            ScrollViewer sv = ScrollerSmart(sp);
            Grid.SetRow(sv, 1);
            g.Children.Add(sv);
            return g;
        }

        private void CalRenderSteps()
        {
            CalSetName(_calStepsBack, _c.Calendar.Count == 0 ? "Back to the month" : "Back to your calendars", true);
            // while the answer is on its way the page stays as it is: no result may arrive for a page that is gone
            CalEnable(_calStepsBack, !_calConnecting);
            CalEnable(_calChips, !_calConnecting);
            _calSteps.Children.Clear();

            string how;
            UIElement open = null;
            if (_calProvider == "Google")
            {
                how = "In Settings, click your calendar on the left. Scroll down to \"Secret address in iCal format\" and copy it.";
                Button google = Small(IconText("", "Open Google Calendar settings", "Opens calendar.google.com in your browser", (s, e) =>
                {
                    if (TestArgs.Active) _c.Calendar.Log("open: Google Calendar settings"); // a test run opens nothing
                    else OpenUrl(CalGoogleSettings);
                }));
                AutomationProperties.SetName(google, "Open Google Calendar settings");
                open = google;
            }
            else if (_calProvider == "Outlook")
                how = "In Outlook on the web, open Settings, then Calendar, then Shared calendars. Under \"Publish a calendar\" choose your calendar and \"Can view all details\", press Publish and copy the ICS link.";
            else if (_calProvider == "Canvas")
                how = "In Canvas, open Calendar and click \"Calendar Feed\" at the bottom right. Copy the address it shows.";
            else how = "Any calendar that offers an iCal or ICS address works. Copy that address.";
            _calSteps.Children.Add(SetupStep(1, "Copy the secret address", how, 1, open));

            var paste = new StackPanel();
            bool problem = _calProblem != CalendarAddResult.Ok;
            string line = problem ? CalendarWords.Problem(_calProblem) : (_calOnClipboard ? "A calendar address is on the clipboard." : "Forest Focus takes it from the clipboard.");
            paste.Children.Add(Note(line, 11.5, problem ? "Gold" : "Muted"));
            if (_calConnecting)
            {
                FrameworkElement bar = Busy();
                bar.Margin = new Thickness(0, 12, 0, 7); // 38 with the word below, as high as the button it stands in for
                paste.Children.Add(bar);
                paste.Children.Add(Note("Connecting…", 11.5, "Muted"));
            }
            else
            {
                Button b = Small(IconText("", "Paste and connect", "Use the address you copied", (s, e) => CalPasteAndConnect()));
                AutomationProperties.SetName(b, "Paste and connect");
                if (_calOnClipboard)
                {
                    // the address is there: this is the one main action now. Only the colour changes, not the size.
                    b.SetResourceReference(StyleProperty, "Primary");
                    b.Padding = new Thickness(12, 7, 13, 7);
                }
                b.Margin = new Thickness(0, 8, 0, 0);
                paste.Children.Add(b);
            }
            _calSteps.Children.Add(SetupStep(2, "Paste it here", null, 1, paste));
        }

        /// <summary>The text on the clipboard. A test run never touches the real one: it reads --clipboard=TEXT.</summary>
        private static string CalClipboardText(out bool busy)
        {
            busy = false;
            if (TestArgs.Active) return TestArgs.Get("clipboard") ?? "";
            try { return Clipboard.ContainsText() ? (Clipboard.GetText() ?? "") : ""; }
            catch (Exception) { busy = true; return ""; } // another program holds the clipboard for a moment
        }

        private static bool CalClipboardHasAddress()
        {
            bool busy;
            return CalendarAddress.LooksLikeOne(CalClipboardText(out busy));
        }

        private void CalLookAtClipboard()
        {
            bool has = CalClipboardHasAddress();
            if (has == _calOnClipboard) return;
            _calOnClipboard = has;
            if (_calPage == CalStepsPage) CalRenderSteps();
        }

        /// <summary>
        /// The one button that connects: takes the address from the clipboard (it is never drawn), hands it to the
        /// service, and afterwards takes it out of the list of copied texts and, when it worked, off the clipboard.
        /// </summary>
        private void CalPasteAndConnect()
        {
            if (_calConnecting) return;
            bool busy;
            string copied = CalClipboardText(out busy).Trim();
            string address = CalendarAddress.Clean(copied);
            _calOnClipboard = CalendarAddress.LooksLikeOne(copied);
            if (busy || copied.Length == 0 || address == null)
            {
                _calProblem = busy ? CalendarAddResult.ClipboardBusy : (copied.Length == 0 ? CalendarAddResult.NothingCopied : CalendarAddResult.NotAnAddress);
                CalRenderSteps();
                return;
            }
            string fallback = _calProvider == "Other" ? "Calendar" : _calProvider + " calendar";
            _calConnecting = true;
            _calProblem = CalendarAddResult.Ok;
            CalRenderSteps();
            _c.Calendar.Add(address, fallback, (result, name, events) =>
            {
                _calConnecting = false;
                // whatever came of it, the address does not stay in the list of copied texts
                _c.Clip.Forget(copied);
                _c.Clip.Forget(address);
                if (result != CalendarAddResult.Ok)
                {
                    _calProblem = result;
                    if (_calPage == CalStepsPage) CalRenderSteps();
                    return;
                }
                _c.SaveSettings();
                if (!TestArgs.Active)
                {
                    try { if (Clipboard.ContainsText() && (Clipboard.GetText() ?? "").Trim() == copied) Clipboard.Clear(); }
                    catch (Exception) { }
                }
                _calOnClipboard = false;
                _calConnectedUtc = TestArgs.UtcNow;
                _calToday = TestArgs.LocalNow.Date;
                _calChosen = _calToday;
                _calShown = new DateTime(_calToday.Year, _calToday.Month, 1);
                CalShowPage(CalMonthPage, -1);
            });
        }
    }
}
