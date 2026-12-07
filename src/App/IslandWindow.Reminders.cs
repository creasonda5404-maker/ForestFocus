using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Reminders in the Calendar view: the bell button in the month's header, the page behind it (the list, and the
    /// form that adds or changes one), and the reminders' rows in the list of a day.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private const int CalRemPage = 3;
        private const string RemDelete = "Delete", RemDeleteSure = "Really delete?";

        // the list
        private Grid _remList, _remForm;
        private StackPanel _remStack;
        private Button _remNew;
        private string _remSig = "\n";

        // the form
        private string _remId;              // the reminder being changed; null = a new one
        private bool _remOn = true, _remRepeat;
        private DateTime _remDay;           // one time: its day
        private int _remMinute, _remDays;   // the minute of the day; the chosen weekdays
        private TextBox _remText;
        private TextBlock _remDayText, _remHourText, _remMinuteText, _remSentence;
        private Button _remSave, _remDeleteBtn, _remDayLess;
        private FrameworkElement _remOnceRows, _remRepeatRows;
        private DispatcherTimer _remDisarm;

        /// <summary>The bell beside the link icon in the month's header.</summary>
        private Button RemBell()
        {
            Button bell = Btn("Bare", TimeService.BellGlyph, "Reminders", (s, e) => { RemShowForm(false, false); CalShowPage(CalRemPage, 1); });
            bell.Margin = new Thickness(4, 0, 0, 0);
            return bell;
        }

        private Grid BuildRemPage()
        {
            var g = new Grid();
            _remList = new Grid();
            _remList.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _remList.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _remNew = Small(IconText(RuAdd, "New", "New reminder", (s, e) => RemOpenForm(null)));
            _remNew.Margin = new Thickness(0);
            _remNew.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(_remNew, "New reminder");
            ToolTipService.SetShowOnDisabled(_remNew, true);
            _remList.Children.Add(RemHead("Reminders", "Back to the month", () => CalShowPage(CalMonthPage, -1), _remNew, null));
            _remStack = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            ScrollViewer sv = ScrollerSmart(_remStack);
            Grid.SetRow(sv, 1);
            _remList.Children.Add(sv);
            _remForm = new Grid { Visibility = Visibility.Collapsed };
            g.Children.Add(_remList);
            g.Children.Add(_remForm);
            return g;
        }

        /// <summary>A page's head in the Calendar view's own form: back, title, and up to two things on the right.</summary>
        private static Grid RemHead(string title, string backTip, Action back, UIElement right, UIElement right2)
        {
            var head = new Grid { Height = 30, Margin = new Thickness(0, 0, 0, 6) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Button b = Btn("Bare", RuBack, backTip, (s, e) => back());
            b.Margin = new Thickness(-7, 0, 0, 0);
            TextBlock t = Text(title, 14, "Cream", FontWeights.SemiBold, "DisplayFont");
            t.VerticalAlignment = VerticalAlignment.Center;
            t.Margin = new Thickness(3, 0, 0, 0);
            Grid.SetColumn(t, 1);
            head.Children.Add(b);
            head.Children.Add(t);
            if (right != null) { Grid.SetColumn(right, 2); head.Children.Add(right); }
            if (right2 != null) { Grid.SetColumn(right2, 3); head.Children.Add(right2); }
            return head;
        }

        /// <summary>The service has news (a reminder was added, answered, came due): the views that show reminders follow.</summary>
        private void RemindersChanged()
        {
            if (_calPages == null) return;
            _calDirty = true;
            if (CalOnScreen) CalRender();
        }

        // ================================================================================ the list

        private void RemRender()
        {
            if (_remStack == null) return;
            TimeService ts = _c.Time;
            ReminderBook book = ts.Reminders;
            CultureInfo cu = CultureInfo.CurrentCulture;
            DateTime now = ts.Now;
            var lines = new List<string>();
            var gold = new List<bool>();
            var sb = new StringBuilder();
            foreach (Reminder r in book.Items)
            {
                bool attention;
                string status = ReminderWords.Status(r, book.IsWaiting(r.Id), now, book.Zone, cu, out attention);
                lines.Add(status);
                gold.Add(attention);
                sb.Append(r.Id).Append('\t').Append(r.On ? '1' : '0').Append(r.Text).Append('\t').Append(status).Append(attention ? '!' : ' ').Append('\n');
            }
            bool room = !book.Full;
            _remNew.IsEnabled = room;
            _remNew.ToolTip = room ? "New reminder" : "50 reminders is the most. Delete one first.";
            if (sb.ToString() == _remSig) return;
            _remSig = sb.ToString();
            _remStack.Children.Clear();
            if (book.Items.Count == 0)
            {
                _remStack.Children.Add(Text("No reminders yet", 13, "Cream", FontWeights.Normal, null));
                TextBlock note = Note("A reminder shows a small card at its time, with a soft chime, and stays until you answer it. It waits while you are in a game.", 12.5, "Muted");
                note.Margin = new Thickness(0, 4, 0, 0);
                _remStack.Children.Add(note);
                return;
            }
            for (int i = 0; i < book.Items.Count; i++) _remStack.Children.Add(RemListRow(book.Items[i], lines[i], gold[i], now));
        }

        private Grid RemListRow(Reminder reminder, string status, bool attention, DateTime nowUtc)
        {
            Reminder r = reminder;
            TimeService ts = _c.Time;
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock second;
            Button edit = Btn("RowButton", RuleTexts(r.Text, r.On ? "Cream" : "Muted", status, out second), "Change this reminder", (s, e) => RemOpenForm(r.Id));
            if (attention) second.SetResourceReference(TextBlock.ForegroundProperty, "Gold");
            edit.Margin = new Thickness(-10, 0, 0, 0);
            if (r.Text.Length > 36) edit.ToolTip = r.Text;
            AutomationProperties.SetName(edit, "Reminder · " + r.Text);
            grid.Children.Add(edit);

            var on = new CheckBox { IsChecked = r.On, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            on.SetResourceReference(StyleProperty, "Switch");
            AutomationProperties.SetName(on, "On · " + r.Text);
            on.Click += (s, e) =>
            {
                bool want = on.IsChecked == true;
                if (!ts.SetReminderOn(r.Id, want)) on.IsChecked = r.On;
            };
            if (!r.On && r.Days == 0 && ReminderPlan.Next(r, nowUtc, ts.Reminders.Zone) == DateTime.MaxValue)
            {
                // its time is over: there is nothing to switch on until it has a new time
                on.IsEnabled = false;
                on.Opacity = 0.45;
                edit.ToolTip = "Its time is over. Click to give it a new time.";
            }
            Grid.SetColumn(on, 1);
            grid.Children.Add(on);
            return grid;
        }

        // ================================================================================ the form

        private void RemShowForm(bool form, bool animate)
        {
            if (_remList == null) return;
            Grid show = form ? _remForm : _remList, hide = form ? _remList : _remForm;
            hide.Visibility = Visibility.Collapsed;
            show.Visibility = Visibility.Visible;
            if (!form) { _remForm.Children.Clear(); _remSave = null; RemStopDisarm(); }
            show.BeginAnimation(OpacityProperty, null);
            show.RenderTransform = null;
            if (!animate || Reduced || !CalOnScreen) return;
            show.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
            var slide = new System.Windows.Media.TranslateTransform(form ? 14 : -14, 0);
            show.RenderTransform = slide;
            slide.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        /// <summary>Opens the form on a reminder of the list (by its id), or empty for a new one (null).</summary>
        private void RemOpenForm(string id)
        {
            TimeService ts = _c.Time;
            Reminder source = id == null ? null : ts.Reminders.Find(id);
            if (id != null && source == null) return;
            DateTime now = ts.LocalNow;
            _remId = id;
            _remOn = source == null || source.On;
            _remRepeat = source != null && source.Days != 0;
            _remDays = source != null && source.Days != 0 ? source.Days : ReminderPlan.Weekdays;
            // a new one: in an hour, on a round five minutes
            DateTime at = now.AddHours(1);
            at = new DateTime(at.Year, at.Month, at.Day, at.Hour, at.Minute / 5 * 5, 0);
            int minute;
            if (source != null && source.Days == 0) ReminderPlan.TryOnce(source.At, out at);
            else if (source != null && ReminderPlan.TryDaily(source.At, out minute)) at = now.Date.AddMinutes(minute);
            _remDay = at.Date < now.Date ? now.Date : at.Date;
            _remMinute = at.Hour * 60 + at.Minute;
            _remForm.Children.Clear();
            _remForm.Children.Add(BuildRemForm(source));
            PaintRemForm();
            RemShowForm(true, true);
        }

        private Grid BuildRemForm(Reminder source)
        {
            CultureInfo cu = CultureInfo.CurrentCulture;
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _remDeleteBtn = Small(Btn("Soft", RemDelete, "Delete this reminder", (s, e) => RemDeleteClicked()));
            _remDeleteBtn.Margin = new Thickness(0);
            _remDeleteBtn.VerticalAlignment = VerticalAlignment.Center;
            _remDeleteBtn.Visibility = source == null ? Visibility.Collapsed : Visibility.Visible;
            _remSave = Btn("Primary", "Save", "Save this reminder", (s, e) => RemSaveClicked());
            _remSave.Padding = new Thickness(14, 6, 14, 6);
            _remSave.FontSize = 12.5;
            _remSave.Margin = new Thickness(6, 0, 0, 0);
            _remSave.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(_remSave, "Save");
            ToolTipService.SetShowOnDisabled(_remSave, true);
            g.Children.Add(RemHead(source == null ? "New reminder" : "Change reminder", "Back without saving", () => RemShowForm(false, true), _remDeleteBtn, _remSave));

            var sp = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            sp.Children.Add(Field(out _remText, "What to remember", "Reminder text"));
            _remText.MaxLength = ReminderPlan.MaxText;
            _remText.Text = source == null ? "" : source.Text;
            _remText.TextChanged += (s, e) => PaintRemForm();
            _remText.KeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                RemSaveClicked();
            };

            // once, or on chosen weekdays
            var kind = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            string group = "rk" + Guid.NewGuid().ToString("N");
            kind.Children.Add(RuleChip("Once", "Once", group, !_remRepeat, () => { _remRepeat = false; PaintRemForm(); }));
            kind.Children.Add(RuleChip("Repeat", "Repeat", group, _remRepeat, () => { _remRepeat = true; PaintRemForm(); }));
            sp.Children.Add(kind);

            // one time: three quick choices, and the day
            var once = new StackPanel();
            var quick = new StackPanel { Orientation = Orientation.Horizontal };
            quick.Children.Add(RemQuick("In 10 min", () => RemSetTime(_c.Time.LocalNow.AddMinutes(10))));
            quick.Children.Add(RemQuick("In 1 hour", () => RemSetTime(_c.Time.LocalNow.AddHours(1))));
            quick.Children.Add(RemQuick("Tomorrow " + RuleText.Clock(9, 0, cu), () => RemSetTime(_c.Time.LocalNow.Date.AddDays(1).AddHours(9))));
            once.Children.Add(quick);
            Button dayMore;
            StackPanel day = TmStepper(out _remDayText, out _remDayLess, out dayMore, 104, "A day earlier", "A day later", by =>
            {
                DateTime today = _c.Time.LocalNow.Date, d = _remDay.AddDays(by);
                if (d < today || d > today.AddDays(366)) return;
                _remDay = d;
                PaintRemForm();
            });
            once.Children.Add(Row("Day", null, day));
            _remOnceRows = once;
            sp.Children.Add(once);

            // repeating: the weekdays, in the order the week has on this PC
            var days = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 0) };
            int first = (int)cu.DateTimeFormat.FirstDayOfWeek;
            for (int i = 0; i < 7; i++)
            {
                var d = (DayOfWeek)((first + i) % 7);
                int bit = 1 << (int)d;
                RadioButton chip = RuleChip(cu.DateTimeFormat.GetShortestDayName(d), cu.DateTimeFormat.GetDayName(d), "rd" + Guid.NewGuid().ToString("N"), (_remDays & bit) != 0, () => { _remDays |= bit; PaintRemForm(); });
                chip.MinWidth = 39;
                chip.Margin = new Thickness(0, 0, i == 6 ? 0 : 5, 6);
                chip.ToolTip = cu.DateTimeFormat.GetDayName(d);
                chip.Unchecked += (s, e) => { _remDays &= ~bit; PaintRemForm(); };
                // a chip of this style stays chosen when it is clicked again; here a second click takes the day out
                RadioButton c = chip;
                chip.PreviewMouseLeftButtonDown += (s, e) =>
                {
                    if (c.IsChecked != true) return;
                    c.IsChecked = false;
                    e.Handled = true;
                };
                days.Children.Add(chip);
            }
            _remRepeatRows = days;
            sp.Children.Add(days);

            // the time: hour and minute
            var time = new StackPanel { Orientation = Orientation.Horizontal };
            Button a, b;
            time.Children.Add(TmStepper(out _remHourText, out a, out b, 50, "An hour earlier", "An hour later", by =>
            {
                _remMinute = ((_remMinute / 60 + by + 24) % 24) * 60 + _remMinute % 60;
                PaintRemForm();
            }));
            StackPanel minutes = TmStepper(out _remMinuteText, out a, out b, 34, "5 minutes earlier", "5 minutes later", by =>
            {
                int m = _remMinute % 60;
                m = by > 0 ? (m / 5 + 1) * 5 : (m + 4) / 5 * 5 - 5;
                _remMinute = _remMinute / 60 * 60 + (m + 60) % 60;
                PaintRemForm();
            });
            minutes.Margin = new Thickness(8, 0, 0, 0);
            time.Children.Add(minutes);
            sp.Children.Add(Row("Time", null, time));

            _remSentence = Text("", 11.5, "Sage", FontWeights.Normal, null);
            _remSentence.TextTrimming = TextTrimming.CharacterEllipsis;
            _remSentence.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(_remSentence);

            ScrollViewer sv = ScrollerSmart(sp);
            Grid.SetRow(sv, 1);
            g.Children.Add(sv);
            return g;
        }

        private static Button RemQuick(string label, Action click)
        {
            Button b = Small(Btn("Soft", label, null, (s, e) => click()));
            b.Margin = new Thickness(0, 6, 6, 0);
            return b;
        }

        private void RemSetTime(DateTime local)
        {
            _remDay = local.Date;
            _remMinute = local.Hour * 60 + local.Minute;
            PaintRemForm();
        }

        /// <summary>The reminder as the form has it now.</summary>
        private Reminder RemDraft()
        {
            return new Reminder
            {
                Id = _remId ?? "", Text = ReminderPlan.CleanText(_remText.Text), On = _remOn || !_remRepeat, Days = _remRepeat ? _remDays : 0,
                At = _remRepeat ? ReminderPlan.DailyText(_remMinute) : ReminderPlan.OnceText(_remDay.AddMinutes(_remMinute)),
            };
        }

        private void PaintRemForm()
        {
            if (_remSave == null) return;
            CultureInfo cu = CultureInfo.CurrentCulture;
            DateTime now = _c.Time.LocalNow;
            _remOnceRows.Visibility = _remRepeat ? Visibility.Collapsed : Visibility.Visible;
            _remRepeatRows.Visibility = _remRepeat ? Visibility.Visible : Visibility.Collapsed;
            _remDayText.Text = ReminderWords.Day(_remDay, now, cu);
            TmEnable(_remDayLess, _remDay > now.Date);
            _remHourText.Text = RuleText.Hour(_remMinute / 60, cu);
            _remMinuteText.Text = ":" + (_remMinute % 60).ToString("00", CultureInfo.InvariantCulture);

            Reminder r = RemDraft();
            string problem = null;
            if (r.Text.Length == 0) problem = "Write what to remember.";
            else if (_remRepeat && _remDays == 0) problem = "Choose at least one day.";
            else if (!_remRepeat && _remDay.AddMinutes(_remMinute) <= now) problem = "That time is already over.";
            else if (_remId == null && _c.Time.Reminders.Full) problem = "50 reminders is the most. Delete one first.";
            _remSentence.Text = problem ?? ReminderWords.Sentence(r, now, cu);
            _remSentence.SetResourceReference(TextBlock.ForegroundProperty, problem == null ? "Sage" : (r.Text.Length == 0 ? "Muted" : "Gold")); // nothing written yet is a hint, not a fault
            _remSave.IsEnabled = problem == null;
            _remSave.ToolTip = problem ?? "Save this reminder";
        }

        private void RemSaveClicked()
        {
            if (_remSave == null || !_remSave.IsEnabled) return;
            TimeService ts = _c.Time;
            Reminder r = RemDraft();
            bool ok = _remId != null && ts.Reminders.Find(_remId) != null ? ts.ChangeReminder(r) : ts.AddReminder(r);
            if (!ok) { PaintRemForm(); return; }
            RemShowForm(false, true);
            _remSig = "\n";
            RemRender();
        }

        /// <summary>The first click asks, the second within five seconds deletes.</summary>
        private void RemDeleteClicked()
        {
            if (_remId == null) return;
            if (!Equals(_remDeleteBtn.Content, RemDeleteSure))
            {
                _remDeleteBtn.Content = RemDeleteSure;
                _remDeleteBtn.SetResourceReference(ForegroundProperty, "Gold");
                if (_remDisarm == null)
                {
                    _remDisarm = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                    _remDisarm.Tick += (s, e) => RemStopDisarm();
                }
                _remDisarm.Stop();
                _remDisarm.Start();
                return;
            }
            string id = _remId;
            RemShowForm(false, true);
            _c.Time.RemoveReminder(id);
        }

        private void RemStopDisarm()
        {
            if (_remDisarm != null) _remDisarm.Stop();
            if (_remDeleteBtn == null) return;
            _remDeleteBtn.Content = RemDelete;
            _remDeleteBtn.ClearValue(ForegroundProperty);
        }

        // ================================================================================ in the month and in the list of a day

        /// <summary>A day with a one-time reminder that is still to come gets the month's dot.</summary>
        private void RemDots(bool[] dots, DateTime first)
        {
            ReminderBook book = _c.Time.Reminders;
            if (book.Items.Count == 0) return;
            DateTime now = _c.Time.LocalNow;
            foreach (Reminder r in book.Items)
            {
                DateTime at;
                if (!r.On || r.Days != 0 || !ReminderPlan.TryOnce(r.At, out at) || at <= now) continue;
                int i = (int)(at.Date - first.Date).TotalDays;
                if (i >= 0 && i < dots.Length) dots[i] = true;
            }
        }

        /// <summary>What the day's list shows of its reminders: it is drawn again when any of this changes.</summary>
        private void RemSig(StringBuilder sig, List<ReminderOnDay> rem)
        {
            foreach (ReminderOnDay d in rem)
                sig.Append("|rem ").Append(d.Reminder.Id).Append(d.At.Ticks).Append(d.Over).Append(_c.Time.Reminders.IsWaiting(d.Reminder.Id)).Append(d.Reminder.Text);
        }

        /// <summary>One reminder in the list of a day: its time, its text and a bell. A click opens it.</summary>
        private Button RemRow(ReminderOnDay d, double timeWidth, CultureInfo cu)
        {
            Reminder r = d.Reminder;
            bool waiting = _c.Time.Reminders.IsWaiting(r.Id);
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(timeWidth) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock time = Num(11.5, "Muted", FontWeights.Normal);
            time.Text = CalendarWords.Time(d.At, cu);
            time.Margin = new Thickness(0, 1, 0, 0);
            TextBlock name = Text(r.Text, 12.5, d.Over && !waiting ? "Muted" : "Cream", FontWeights.Normal, null);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            TextBlock bell = Glyph(TimeService.BellGlyph, 11, waiting ? "Gold" : "Muted");
            bell.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(name, 1);
            Grid.SetColumn(bell, 2);
            row.Children.Add(time);
            row.Children.Add(name);
            row.Children.Add(bell);
            string id = r.Id;
            Button b = Btn("RowButton", row, null, (s, e) =>
            {
                RemShowForm(false, false);
                CalShowPage(CalRemPage, 1);
                RemOpenForm(id);
            });
            b.Padding = new Thickness(10, 6, 10, 6);
            b.Margin = new Thickness(-10, 0, 0, 0);
            b.ToolTip = CalendarWords.Join(CalendarWords.Cut(r.Text, 60), "Reminder", waiting ? ReminderWords.Waiting : CalendarWords.Time(d.At, cu));
            AutomationProperties.SetName(b, "Reminder · " + r.Text);
            return b;
        }

        /// <summary>
        /// The day has events: its reminders go between them in the list's own order (events of the whole day first,
        /// then what is still to come, then what is over, each by time).
        /// </summary>
        private void RemInto(StackPanel list, List<AgendaRow> rows, List<ReminderOnDay> rem, double timeWidth, CultureInfo cu)
        {
            foreach (KeyValuePair<int, ReminderOnDay> p in ReminderPlan.Places(rows, rem)) list.Children.Insert(p.Key, RemRow(p.Value, timeWidth, cu));
        }

        /// <summary>
        /// The day has no events to list: its reminders come first, then what the list said anyway (without "Nothing
        /// planned", which would not be true). No reminder: the list exactly as it was.
        /// </summary>
        private UIElement RemAbove(StackPanel below, List<ReminderOnDay> rem, string state, double keep, CultureInfo cu)
        {
            if (rem.Count == 0) return below;
            var list = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            double timeWidth = CalendarWords.TwelveHour(cu) ? 70 : 50;
            foreach (ReminderOnDay d in rem) list.Children.Add(RemRow(d, timeWidth, cu));
            if (state == "rows" && below.Children.Count > 0) below.Children.RemoveAt(0);
            if (below.Children.Count > 0)
            {
                below.Margin = new Thickness(0, state == "rows" ? 0 : 6, 0, 0);
                list.Children.Add(below);
            }
            ScrollViewer sv = ScrollerSmart(list);
            if (keep > 0) sv.ScrollToVerticalOffset(keep);
            return sv;
        }
    }
}
