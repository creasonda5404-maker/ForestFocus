using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.Serialization;

namespace ForestFocus.Core
{
    /// <summary>One reminder: a text, and either one date and time or a time on chosen weekdays.</summary>
    [DataContract]
    public sealed class Reminder
    {
        [DataMember] public string Id;
        [DataMember] public string Text;
        [DataMember] public bool On;
        [DataMember] public int Days;        // bit 0 = Sunday ... bit 6 = Saturday; 0 = one time
        [DataMember] public string At;       // one time: "2026-12-05T16:30" (the PC's own date and time); weekdays: "16:30"
        [DataMember] public long HandledUtc; // ticks: whatever was due up to this moment is over (answered, or older than the reminder)
        [DataMember] public long SnoozeUtc;  // ticks: "+10 min" was pressed and it comes again at this moment; 0 = not

        public Reminder Copy() { return new Reminder { Id = Id, Text = Text, On = On, Days = Days, At = At, HandledUtc = HandledUtc, SnoozeUtc = SnoozeUtc }; }

        /// <summary>True when the owner would see no difference (the bookkeeping fields do not count).</summary>
        public bool SameAs(Reminder o) { return o != null && Id == o.Id && Text == o.Text && On == o.On && Days == o.Days && At == o.At; }
    }

    /// <summary>A reminder on one day of the calendar.</summary>
    public sealed class ReminderOnDay
    {
        public Reminder Reminder;
        public DateTime At;     // local
        public bool Over;       // its time has passed
    }

    /// <summary>When a reminder is due. Pure: the zone and "now" are passed in.</summary>
    public static class ReminderPlan
    {
        public const int EveryDay = 127, Weekdays = 62, Weekend = 65;
        public const int MaxText = 80, SnoozeMinutes = 10;

        public static bool HasDay(int days, DayOfWeek day) { return (days & (1 << (int)day)) != 0; }

        public static string OnceText(DateTime local) { return local.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture); }

        public static string DailyText(int minuteOfDay) { return RuleCheck.Time(minuteOfDay / 60, minuteOfDay % 60); }

        public static bool TryOnce(string s, out DateTime local)
        {
            return DateTime.TryParseExact(s ?? "", "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out local);
        }

        public static bool TryDaily(string s, out int minuteOfDay)
        {
            int h, m;
            bool ok = RuleCheck.TryTime(s, out h, out m);
            minuteOfDay = h * 60 + m;
            return ok;
        }

        /// <summary>One line, no control characters, at most 80 letters.</summary>
        public static string CleanText(string text)
        {
            if (text == null) return "";
            var sb = new System.Text.StringBuilder();
            foreach (char c in text) sb.Append(char.IsControl(c) ? ' ' : c);
            string s = sb.ToString().Trim();
            if (s.Length > MaxText) s = s.Substring(0, char.IsHighSurrogate(s[MaxText - 1]) ? MaxText - 1 : MaxText).Trim();
            return s;
        }

        /// <summary>Has a text, and a time in the form its kind needs.</summary>
        public static bool Valid(Reminder r)
        {
            if (r == null || CleanText(r.Text).Length == 0 || r.Days < 0 || r.Days > EveryDay) return false;
            DateTime local;
            int minute;
            return r.Days == 0 ? TryOnce(r.At, out local) : TryDaily(r.At, out minute);
        }

        /// <summary>
        /// A date and time of the PC's clock as a moment. A time that does not exist (the clocks go forward) becomes
        /// the next minute that does; a time that exists twice (they go back) is the first of the two.
        /// </summary>
        public static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
        {
            zone = zone ?? TimeZoneInfo.Local;
            local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            for (int i = 0; i < 240 && zone.IsInvalidTime(local); i++) local = local.AddMinutes(1);
            if (zone.IsAmbiguousTime(local))
            {
                TimeSpan[] offsets = zone.GetAmbiguousTimeOffsets(local);
                TimeSpan max = offsets[0];
                foreach (TimeSpan o in offsets) if (o > max) max = o;
                return new DateTime((local - max).Ticks, DateTimeKind.Utc);
            }
            return TimeZoneInfo.ConvertTimeToUtc(local, zone);
        }

        private static DateTime Local(DateTime utc, TimeZoneInfo zone)
        {
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone ?? TimeZoneInfo.Local);
        }

        /// <summary>The first time it is due after a moment (MaxValue = never). Switched off or answered does not count here.</summary>
        public static DateTime Next(Reminder r, DateTime afterUtc, TimeZoneInfo zone)
        {
            if (!Valid(r)) return DateTime.MaxValue;
            if (r.Days == 0)
            {
                DateTime once;
                TryOnce(r.At, out once);
                DateTime at = ToUtc(once, zone);
                return at > afterUtc ? at : DateTime.MaxValue;
            }
            int minute;
            TryDaily(r.At, out minute);
            DateTime day = Local(afterUtc, zone).Date;
            for (int i = -1; i <= 8; i++)
            {
                DateTime d = day.AddDays(i);
                if (!HasDay(r.Days, d.DayOfWeek)) continue;
                DateTime at = ToUtc(d.AddMinutes(minute), zone);
                if (at > afterUtc) return at;
            }
            return DateTime.MaxValue;
        }

        /// <summary>The last time it was due at or before a moment (MinValue = never).</summary>
        public static DateTime Last(Reminder r, DateTime nowUtc, TimeZoneInfo zone)
        {
            if (!Valid(r)) return DateTime.MinValue;
            if (r.Days == 0)
            {
                DateTime once;
                TryOnce(r.At, out once);
                DateTime at = ToUtc(once, zone);
                return at <= nowUtc ? at : DateTime.MinValue;
            }
            int minute;
            TryDaily(r.At, out minute);
            DateTime day = Local(nowUtc, zone).Date;
            for (int i = 1; i >= -8; i--)
            {
                DateTime d = day.AddDays(i);
                if (!HasDay(r.Days, d.DayOfWeek)) continue;
                DateTime at = ToUtc(d.AddMinutes(minute), zone);
                if (at <= nowUtc) return at;
            }
            return DateTime.MinValue;
        }

        private static DateTime Moment(long ticks)
        {
            if (ticks <= 0 || ticks > DateTime.MaxValue.Ticks) return DateTime.MinValue;
            return new DateTime(ticks, DateTimeKind.Utc);
        }

        /// <summary>
        /// The moment it became due and still waits for an answer (MinValue = it is not due). After a longer gap this
        /// is the latest time only: a reminder that was missed five times shows once.
        /// </summary>
        public static DateTime DueAt(Reminder r, DateTime nowUtc, TimeZoneInfo zone)
        {
            if (r == null || !r.On || !Valid(r)) return DateTime.MinValue;
            DateTime snooze = Moment(r.SnoozeUtc);
            if (snooze != DateTime.MinValue && nowUtc >= snooze) return snooze;
            DateTime last = Last(r, nowUtc, zone);
            return last != DateTime.MinValue && last > Moment(r.HandledUtc) ? last : DateTime.MinValue;
        }

        /// <summary>The next moment it wants to be looked at: now when it is due, otherwise its next time (MaxValue = never).</summary>
        public static DateTime Comes(Reminder r, DateTime nowUtc, TimeZoneInfo zone)
        {
            if (r == null || !r.On || !Valid(r)) return DateTime.MaxValue;
            DateTime due = DueAt(r, nowUtc, zone);
            if (due != DateTime.MinValue) return due;
            DateTime next = Next(r, nowUtc, zone);
            DateTime snooze = Moment(r.SnoozeUtc);
            return snooze != DateTime.MinValue && snooze < next ? snooze : next;
        }

        /// <summary>A one-time reminder whose time has passed and that is not coming again.</summary>
        public static bool Past(Reminder r, DateTime nowUtc, TimeZoneInfo zone)
        {
            if (r == null || r.Days != 0 || !Valid(r)) return false;
            if (Last(r, nowUtc, zone) == DateTime.MinValue) return false;
            return !r.On || (Moment(r.HandledUtc) >= Last(r, nowUtc, zone) && Moment(r.SnoozeUtc) == DateTime.MinValue);
        }

        /// <summary>
        /// The reminders of one calendar day, by time: today's (also the ones already over) and coming ones. A day
        /// that is over shows none.
        /// </summary>
        public static List<ReminderOnDay> OnDay(IList<Reminder> items, DateTime day, DateTime nowLocal)
        {
            var list = new List<ReminderOnDay>();
            day = day.Date;
            if (items == null || day < nowLocal.Date) return list;
            foreach (Reminder r in items)
            {
                if (!Valid(r)) continue;
                DateTime at;
                if (r.Days == 0)
                {
                    TryOnce(r.At, out at);
                    if (at.Date != day) continue;
                    if (!r.On && at > nowLocal) continue;   // switched off before its time
                }
                else
                {
                    int minute;
                    TryDaily(r.At, out minute);
                    if (!r.On || !HasDay(r.Days, day.DayOfWeek)) continue;
                    at = day.AddMinutes(minute);
                }
                list.Add(new ReminderOnDay { Reminder = r, At = at, Over = at <= nowLocal });
            }
            list.Sort((a, b) =>
            {
                int c = a.At.CompareTo(b.At);
                return c != 0 ? c : string.CompareOrdinal(a.Reminder.Text, b.Reminder.Text);
            });
            return list;
        }

        /// <summary>
        /// Where a day's reminders go in its list of events, which has an order of its own: events of the whole day,
        /// then what is still to come, then what is over, each by time. The answer is the reminders in the order they
        /// are put in, each with the place it takes in the list as it is at that moment.
        /// </summary>
        public static List<KeyValuePair<int, ReminderOnDay>> Places(IList<AgendaRow> rows, IList<ReminderOnDay> rem)
        {
            var order = new List<ReminderOnDay>(rem ?? new List<ReminderOnDay>());
            order.Sort((a, b) => a.Over != b.Over ? (a.Over ? 1 : -1)
                : (a.At != b.At ? a.At.CompareTo(b.At) : string.CompareOrdinal(a.Reminder.Text, b.Reminder.Text)));
            var places = new List<KeyValuePair<int, ReminderOnDay>>();
            for (int i = 0; i < order.Count; i++)
            {
                ReminderOnDay d = order[i];
                int before = 0;
                if (rows != null) foreach (AgendaRow r in rows) if (r.WholeDay || (r.Over != d.Over ? !r.Over : r.Start <= d.At)) before++;
                places.Add(new KeyValuePair<int, ReminderOnDay>(before + i, d));
            }
            return places;
        }
    }

    /// <summary>
    /// The list of reminders and what happens to them: which are due, which were answered, which are too old to
    /// tell. It does nothing by itself: the service asks it on its tick and shows the cards.
    /// </summary>
    public sealed class ReminderBook
    {
        public const int Max = 50, KeepDays = 7;
        public const double LateHours = 24;

        private readonly TimeZoneInfo _zone;
        private readonly HashSet<string> _waiting = new HashSet<string>(); // shown (or about to be), not answered yet

        public readonly List<Reminder> Items;

        public ReminderBook(List<Reminder> items, TimeZoneInfo zone)
        {
            Items = items ?? new List<Reminder>();
            _zone = zone ?? TimeZoneInfo.Local;
        }

        public TimeZoneInfo Zone { get { return _zone; } }
        public bool Full { get { return Items.Count >= Max; } }
        /// <summary>True while a reminder was shown and not answered yet.</summary>
        public bool AnyWaiting { get { return _waiting.Count > 0; } }
        public bool IsWaiting(string id) { return id != null && _waiting.Contains(id); }

        public Reminder Find(string id)
        {
            foreach (Reminder r in Items) if (r.Id == id) return r;
            return null;
        }

        /// <summary>
        /// Makes a stored list safe to work with: no gaps, at most 50, every reminder with an id of its own, texts
        /// capped. A reminder that cannot be understood is dropped; one-time reminders that are over for more than
        /// a week are tidied away. True when something changed.
        /// </summary>
        public bool Clean(DateTime nowUtc)
        {
            int before = Items.Count;
            bool changed = false;
            Items.RemoveAll(r => r == null || !ReminderPlan.Valid(r));
            Items.RemoveAll(r => r.Days == 0 && ReminderPlan.Past(r, nowUtc, _zone) && !_waiting.Contains(r.Id ?? "")
                && (nowUtc - ReminderPlan.Last(r, nowUtc, _zone)).TotalDays > KeepDays);
            if (Items.Count > Max) Items.RemoveRange(Max, Items.Count - Max);
            var ids = new HashSet<string>();
            foreach (Reminder r in Items)
            {
                string id = (r.Id ?? "").Trim();
                if (id.Length > 40) id = id.Substring(0, 40);
                if (id.Length == 0 || !ids.Add(id))
                {
                    do { id = Guid.NewGuid().ToString("N").Substring(0, 12); } while (!ids.Add(id));
                }
                string text = ReminderPlan.CleanText(r.Text);
                if (id != r.Id || text != r.Text) changed = true;
                r.Id = id;
                r.Text = text;
                if (r.HandledUtc < 0 || r.HandledUtc > DateTime.MaxValue.Ticks) { r.HandledUtc = nowUtc.Ticks; changed = true; }
                if (r.SnoozeUtc < 0 || r.SnoozeUtc > DateTime.MaxValue.Ticks) { r.SnoozeUtc = 0; changed = true; }
            }
            return changed || Items.Count != before;
        }

        /// <summary>Adds a reminder. Nothing that was due before this moment counts for it. False when the list is full or it is not complete.</summary>
        public bool Add(Reminder r, DateTime nowUtc)
        {
            if (r == null || Full || !ReminderPlan.Valid(r)) return false;
            r.Id = "";
            r.HandledUtc = nowUtc.Ticks;
            r.SnoozeUtc = 0;
            Items.Add(r);
            Clean(nowUtc);
            return true;
        }

        /// <summary>Puts a changed reminder in the place of the one with the same id; it starts afresh from now.</summary>
        public bool Replace(Reminder r, DateTime nowUtc)
        {
            int at = r == null ? -1 : Items.FindIndex(x => x.Id == r.Id);
            if (at < 0 || !ReminderPlan.Valid(r)) return false;
            r.HandledUtc = nowUtc.Ticks;
            r.SnoozeUtc = 0;
            Items[at] = r;
            _waiting.Remove(r.Id);
            Clean(nowUtc);
            return true;
        }

        public bool Remove(string id)
        {
            _waiting.Remove(id ?? "");
            return Items.RemoveAll(r => r.Id == id) > 0;
        }

        /// <summary>
        /// Switches a reminder on or off. Switched on, it does not ring for what passed while it was off. A one-time
        /// reminder whose time is over cannot be switched on (it needs a new time first): false.
        /// </summary>
        public bool SetOn(string id, bool on, DateTime nowUtc)
        {
            Reminder r = Find(id);
            if (r == null || r.On == on) return false;
            if (on && r.Days == 0 && ReminderPlan.Next(r, nowUtc, _zone) == DateTime.MaxValue) return false;
            r.On = on;
            r.HandledUtc = nowUtc.Ticks;
            r.SnoozeUtc = 0;
            _waiting.Remove(r.Id);
            return true;
        }

        /// <summary>
        /// The reminders to show now. Each comes once and then waits for its answer (Done or Snooze). One that is
        /// due for a day or longer (the PC was off) is closed without a word. <paramref name="changed"/>: something
        /// was closed that way, the list should be saved.
        /// </summary>
        public List<Reminder> TakeDue(DateTime nowUtc, out bool changed)
        {
            changed = false;
            var due = new List<Reminder>();
            foreach (Reminder r in Items)
            {
                if (r.HandledUtc > nowUtc.Ticks) { r.HandledUtc = nowUtc.Ticks; changed = true; } // the clock was set back
                if (_waiting.Contains(r.Id)) continue;
                DateTime at = ReminderPlan.DueAt(r, nowUtc, _zone);
                if (at == DateTime.MinValue) continue;
                if ((nowUtc - at).TotalHours >= LateHours) { Close(r, nowUtc); changed = true; continue; }
                _waiting.Add(r.Id);
                due.Add(r);
            }
            return due;
        }

        private void Close(Reminder r, DateTime nowUtc)
        {
            r.HandledUtc = nowUtc.Ticks;
            r.SnoozeUtc = 0;
            if (r.Days == 0) r.On = false;
            _waiting.Remove(r.Id);
        }

        /// <summary>The answer "Done": a one-time reminder is over, a weekday one waits for its next day.</summary>
        public bool Done(string id, DateTime nowUtc)
        {
            Reminder r = Find(id);
            if (r == null) return false;
            Close(r, nowUtc);
            return true;
        }

        /// <summary>The answer "+10 min": it comes again ten minutes from now.</summary>
        public bool Snooze(string id, DateTime nowUtc)
        {
            Reminder r = Find(id);
            if (r == null) return false;
            r.HandledUtc = nowUtc.Ticks;
            r.SnoozeUtc = nowUtc.AddMinutes(ReminderPlan.SnoozeMinutes).Ticks;
            _waiting.Remove(r.Id);
            return true;
        }

        /// <summary>The card went away without an answer and will not come back by itself: the reminder may be shown again.</summary>
        public void Forget(string id) { _waiting.Remove(id ?? ""); }

        /// <summary>The next moment a reminder wants to be looked at (MaxValue = none). Reminders that wait for an answer do not count.</summary>
        public DateTime NextUtc(DateTime nowUtc)
        {
            DateTime next = DateTime.MaxValue;
            foreach (Reminder r in Items)
            {
                if (_waiting.Contains(r.Id)) continue;
                DateTime at = ReminderPlan.Comes(r, nowUtc, _zone);
                if (at < next) next = at;
            }
            return next;
        }
    }

    /// <summary>Every word the reminders say, in one place.</summary>
    public static class ReminderWords
    {
        public const string Snooze = "+10 min", Done = "Done";
        public const string Waiting = "Waiting for your answer";

        private static string Clock(DateTime local, CultureInfo culture)
        {
            culture = culture ?? CultureInfo.InvariantCulture;
            return local.ToString(culture.DateTimeFormat.ShortTimePattern, culture);
        }

        /// <summary>The chosen weekdays: "Every day", "Weekdays", "Weekends", or "Mon, Wed, Fri" in the week's own order.</summary>
        public static string Days(int days, CultureInfo culture)
        {
            culture = culture ?? CultureInfo.InvariantCulture;
            days &= ReminderPlan.EveryDay;
            if (days == ReminderPlan.EveryDay) return "Every day";
            if (days == ReminderPlan.Weekdays) return "Weekdays";
            if (days == ReminderPlan.Weekend) return "Weekends";
            var names = new List<string>();
            int first = (int)culture.DateTimeFormat.FirstDayOfWeek;
            for (int i = 0; i < 7; i++)
            {
                var d = (DayOfWeek)((first + i) % 7);
                if (ReminderPlan.HasDay(days, d)) names.Add(culture.DateTimeFormat.GetAbbreviatedDayName(d));
            }
            return string.Join(", ", names);
        }

        /// <summary>A day seen from today: "Today", "Tomorrow", "Sat Dec 12", with the year when it is another one.</summary>
        public static string Day(DateTime day, DateTime today, CultureInfo culture)
        {
            culture = culture ?? CultureInfo.InvariantCulture;
            long diff = (long)(day.Date - today.Date).TotalDays;
            if (diff == 0) return "Today";
            if (diff == 1) return "Tomorrow";
            if (diff == -1) return "Yesterday";
            string s = CalendarWords.ShortDate(day, culture);
            return day.Year == today.Year ? s : s + " " + day.Year.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>When a reminder comes, for its row and the form: "Today · 4:30 PM", "Weekdays · 9:00 AM". "" when it is not complete.</summary>
        public static string When(Reminder r, DateTime nowLocal, CultureInfo culture)
        {
            if (!ReminderPlan.Valid(r)) return "";
            if (r.Days == 0)
            {
                DateTime at;
                ReminderPlan.TryOnce(r.At, out at);
                return Day(at, nowLocal, culture) + " · " + Clock(at, culture);
            }
            int minute;
            ReminderPlan.TryDaily(r.At, out minute);
            return Days(r.Days, culture) + " · " + Clock(new DateTime(2000, 1, 1).AddMinutes(minute), culture);
        }

        /// <summary>
        /// The second line of a reminder's row. <paramref name="attention"/>: it says something the owner should
        /// see (it waits for an answer).
        /// </summary>
        public static string Status(Reminder r, bool waiting, DateTime nowUtc, TimeZoneInfo zone, CultureInfo culture, out bool attention)
        {
            attention = waiting;
            if (waiting) return Waiting;
            zone = zone ?? TimeZoneInfo.Local;
            DateTime nowLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone);
            string when = When(r, nowLocal, culture);
            if (r.On && r.SnoozeUtc > nowUtc.Ticks && r.SnoozeUtc <= DateTime.MaxValue.Ticks)
            {
                DateTime again = TimeZoneInfo.ConvertTimeFromUtc(new DateTime(r.SnoozeUtc, DateTimeKind.Utc), zone);
                return "Again at " + Clock(again, culture);
            }
            if (ReminderPlan.Past(r, nowUtc, zone)) return "Over · " + when;
            return when;
        }

        /// <summary>The card's second line: "Reminder · 4:30 PM"; shown late: "Was due at 4:30 PM", or "Was due yesterday at 4:30 PM".</summary>
        public static string CardLine(DateTime dueLocal, DateTime nowLocal, CultureInfo culture)
        {
            string time = Clock(dueLocal, culture);
            if ((nowLocal - dueLocal).TotalMinutes < 5) return "Reminder · " + time;
            if (dueLocal.Date == nowLocal.Date) return "Was due at " + time;
            return (dueLocal.Date == nowLocal.Date.AddDays(-1) ? "Was due yesterday at " : "Was due " + Day(dueLocal, nowLocal, culture) + " at ") + time;
        }

        /// <summary>The few words for the combined card.</summary>
        public static string CardShort(string text) { return RuleText.Cut(text, 26); }

        /// <summary>What the form says when the reminder is ready: "Comes today at 4:30 PM", "Comes on weekdays at 9:00 AM".</summary>
        public static string Sentence(Reminder r, DateTime nowLocal, CultureInfo culture)
        {
            if (!ReminderPlan.Valid(r)) return "";
            culture = culture ?? CultureInfo.InvariantCulture;
            if (r.Days == 0)
            {
                DateTime at;
                ReminderPlan.TryOnce(r.At, out at);
                long diff = (long)(at.Date - nowLocal.Date).TotalDays;
                string day = diff == 0 ? "today" : (diff == 1 ? "tomorrow" : "on " + Day(at, nowLocal, culture));
                return "Comes " + day + " at " + Clock(at, culture);
            }
            int minute;
            ReminderPlan.TryDaily(r.At, out minute);
            string days = (r.Days & ReminderPlan.EveryDay) == ReminderPlan.EveryDay ? "every day"
                : (r.Days == ReminderPlan.Weekdays ? "on weekdays" : (r.Days == ReminderPlan.Weekend ? "on weekends" : "every " + Days(r.Days, culture)));
            return "Comes " + days + " at " + Clock(new DateTime(2000, 1, 1).AddMinutes(minute), culture);
        }
    }
}
