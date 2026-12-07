using System;
using System.Collections.Generic;
using System.Globalization;

namespace ForestFocus.Core
{
    /// <summary>
    /// Walks a repeat rule. It works on wall-clock time ("every Monday 09:00" stays 09:00 across a clock change) and
    /// in whole periods (a day, a week, a month, a year), so a rule that began long ago can start at the window.
    /// </summary>
    internal static class IcalRecurrence
    {
        /// <summary>
        /// Adds the starts that fall into [from, to] to <paramref name="output"/>, oldest first. The first occurrence
        /// is always <paramref name="start"/> itself. False = the work allowance ran out (the caller gives the event up).
        /// </summary>
        public static bool Walk(IcalRule r, DateTime start, DateTime from, DateTime to, DateTime until, ref long budget, int max, List<DateTime> output)
        {
            if (start >= from && start <= to) output.Add(start);
            if (r.Count == 1) return true;
            if (to > until) to = until;
            int counted = 1;
            TimeSpan time = start.TimeOfDay;
            DateTime first = start.Date;
            var set = new List<DateTime>(8);
            try
            {
                long k = 0;
                // COUNT has to be counted from the first occurrence; everything else can begin at the window
                if (r.Count == 0 && from > start) k = Math.Max(0, Periods(r, first, from.Date) / r.Interval - 1);
                for (; ; k++)
                {
                    if (--budget <= 0) return false;
                    long p;
                    if (!PeriodStart(r, first, k, out p) || p > Day(to)) return true;
                    Fill(r, start, p, set);
                    if (r.BySetPos.Count > 0) Positions(r, set);
                    budget -= set.Count;
                    foreach (DateTime day in set)
                    {
                        DateTime occ = day + time;
                        if (occ <= start) continue;
                        if (occ > to) return true;
                        counted++;
                        if (occ >= from)
                        {
                            output.Add(occ);
                            if (output.Count >= max) return true;
                        }
                        if (r.Count > 0 && counted >= r.Count) return true;
                    }
                }
            }
            catch (ArgumentOutOfRangeException) { return true; } // ran past the last year a date can hold
        }

        // Periods are counted in day numbers (0 = 1 January of the year 1, a Monday), so the week that holds the very
        // first date can begin before it.
        private static readonly long LastDay = Day(DateTime.MaxValue);

        private static long Day(DateTime d) { return d.Ticks / TimeSpan.TicksPerDay; }

        private static DateTime Date(long day) { return new DateTime(day * TimeSpan.TicksPerDay); }

        private static long WeekOf(long day, DayOfWeek weekStart)
        {
            return day - (((int)((day + 1) % 7) - (int)weekStart + 7) % 7);
        }

        /// <summary>How many periods lie between the rule's first period and the one that holds <paramref name="day"/>.</summary>
        private static long Periods(IcalRule r, DateTime first, DateTime day)
        {
            switch (r.Freq)
            {
                case IcalRule.Daily: return (long)(day - first).TotalDays;
                case IcalRule.Weekly: return (Day(day) - WeekOf(Day(first), r.WeekStart)) / 7;
                case IcalRule.Monthly: return (day.Year - first.Year) * 12L + day.Month - first.Month;
                default: return day.Year - first.Year;
            }
        }

        /// <summary>The first day of the rule's k-th period that is used (k = 0 holds the first occurrence).</summary>
        private static bool PeriodStart(IcalRule r, DateTime first, long k, out long p)
        {
            long step = k * r.Interval;
            if (r.Freq == IcalRule.Daily || r.Freq == IcalRule.Weekly)
            {
                p = r.Freq == IcalRule.Daily ? Day(first) + step : WeekOf(Day(first), r.WeekStart) + step * 7;
                return p <= LastDay;
            }
            p = 0;
            if (r.Freq == IcalRule.Monthly)
            {
                long months = first.Year * 12L + first.Month - 1 + step;
                if (months / 12 > 9999) return false;
                p = Day(new DateTime((int)(months / 12), (int)(months % 12) + 1, 1));
                return true;
            }
            long year = first.Year + step;
            if (year > 9999) return false;
            p = Day(new DateTime((int)year, 1, 1));
            return true;
        }

        private static bool MonthOk(IcalRule r, DateTime d) { return r.ByMonth.Count == 0 || r.ByMonth.Contains(d.Month); }

        private static bool MonthDayOk(IcalRule r, DateTime d)
        {
            if (r.ByMonthDay.Count == 0) return true;
            return r.ByMonthDay.Contains(d.Day) || r.ByMonthDay.Contains(d.Day - DateTime.DaysInMonth(d.Year, d.Month) - 1);
        }

        /// <summary>The days of one period that the rule picks, oldest first, each once.</summary>
        private static void Fill(IcalRule r, DateTime start, long period, List<DateTime> set)
        {
            set.Clear();
            if (r.Freq == IcalRule.Weekly)
            {
                for (long n = Math.Max(period, 0); n < period + 7 && n <= LastDay; n++)
                {
                    DateTime d = Date(n);
                    bool day = r.ByDay.Count > 0 ? r.ByDay.Contains(d.DayOfWeek) : d.DayOfWeek == start.DayOfWeek;
                    if (day && MonthOk(r, d) && MonthDayOk(r, d)) set.Add(d);
                }
                return;
            }
            DateTime p = Date(period);
            switch (r.Freq)
            {
                case IcalRule.Daily:
                    if (MonthOk(r, p) && MonthDayOk(r, p) && (r.ByDay.Count == 0 || r.ByDay.Contains(p.DayOfWeek))) set.Add(p);
                    break;
                case IcalRule.Monthly:
                    if (MonthOk(r, p)) MonthSet(r, start, p.Year, p.Month, set);
                    break;
                default:
                    if (r.ByMonth.Count > 0) foreach (int m in r.ByMonth) MonthSet(r, start, p.Year, m, set);
                    else if (r.ByMonthDay.Count > 0) for (int m = 1; m <= 12; m++) MonthSet(r, start, p.Year, m, set);
                    else if (r.ByDay.Count > 0) YearSet(r, p.Year, set);
                    else MonthSet(r, start, p.Year, start.Month, set);
                    break;
            }
        }

        private static void MonthSet(IcalRule r, DateTime start, int year, int month, List<DateTime> set)
        {
            int dim = DateTime.DaysInMonth(year, month);
            uint mask = 0; // bit d = day d of the month
            if (r.ByMonthDay.Count > 0)
            {
                foreach (int md in r.ByMonthDay)
                {
                    int d = md > 0 ? md : dim + md + 1;
                    if (d >= 1 && d <= dim) mask |= 1u << d; // a day the month does not have is skipped, not moved
                }
                if (r.ByDay.Count > 0) mask &= Weekdays(r, year, month, dim);
            }
            else if (r.ByDay.Count > 0) mask = Weekdays(r, year, month, dim);
            else if (start.Day <= dim) mask = 1u << start.Day;
            for (int d = 1; d <= dim; d++) if ((mask & (1u << d)) != 0) set.Add(new DateTime(year, month, d));
        }

        private static uint Weekdays(IcalRule r, int year, int month, int dim)
        {
            uint mask = 0;
            int first = (int)new DateTime(year, month, 1).DayOfWeek;
            for (int i = 0; i < r.ByDay.Count; i++)
            {
                int ord = r.ByDayOrd[i];
                int d1 = 1 + ((int)r.ByDay[i] - first + 7) % 7; // the first such weekday of the month
                if (ord == 0) { for (int d = d1; d <= dim; d += 7) mask |= 1u << d; }
                else
                {
                    int d = ord > 0 ? d1 + 7 * (ord - 1) : d1 + 7 * ((dim - d1) / 7) + 7 * (ord + 1);
                    if (d >= 1 && d <= dim) mask |= 1u << d;
                }
            }
            return mask;
        }

        /// <summary>A yearly rule with weekdays and no month: "every 20th Monday of the year", "every Monday".</summary>
        private static void YearSet(IcalRule r, int year, List<DateTime> set)
        {
            var jan1 = new DateTime(year, 1, 1);
            int days = DateTime.IsLeapYear(year) ? 366 : 365, first = (int)jan1.DayOfWeek;
            var pick = new bool[days + 1];
            for (int i = 0; i < r.ByDay.Count; i++)
            {
                int ord = r.ByDayOrd[i];
                int d1 = 1 + ((int)r.ByDay[i] - first + 7) % 7;
                if (ord == 0) { for (int d = d1; d <= days; d += 7) pick[d] = true; }
                else
                {
                    int d = ord > 0 ? d1 + 7 * (ord - 1) : d1 + 7 * ((days - d1) / 7) + 7 * (ord + 1);
                    if (d >= 1 && d <= days) pick[d] = true;
                }
            }
            for (int d = 1; d <= days; d++) if (pick[d]) set.Add(jan1.AddDays(d - 1));
        }

        /// <summary>BYSETPOS: keeps only the n-th (or n-th from the end) of the period's days.</summary>
        private static void Positions(IcalRule r, List<DateTime> set)
        {
            int n = set.Count;
            var keep = new List<DateTime>(r.BySetPos.Count);
            foreach (int pos in r.BySetPos)
            {
                int at = pos > 0 ? pos - 1 : n + pos;
                if (at >= 0 && at < n && !keep.Contains(set[at])) keep.Add(set[at]);
            }
            keep.Sort();
            set.Clear();
            set.AddRange(keep);
        }
    }

    /// <summary>Turns a read calendar file into the events of a stretch of time.</summary>
    public static class CalendarExpander
    {
        public const int MaxPerEvent = 4000, MaxTotal = 60000;
        private const long Work = 3000000;          // loop steps one call may spend on repeat rules, all events together
        private const double MaxDays = 3660;

        /// <summary>The occurrences that were changed or removed for one event (EXDATE, or a VEVENT of its own).</summary>
        private sealed class Marks
        {
            private readonly HashSet<long> _instants = new HashSet<long>(), _days = new HashSet<long>(), _anyDay = new HashSet<long>();

            public void Add(IcalTime t, DateTime utc)
            {
                _anyDay.Add(t.Wall.Date.Ticks);
                if (t.DateOnly) _days.Add(t.Wall.Date.Ticks);
                else _instants.Add(utc.Ticks);
            }

            public bool Timed(DateTime utc, DateTime wall) { return _instants.Contains(utc.Ticks) || _days.Contains(wall.Date.Ticks); }
            public bool WholeDay(DateTime day) { return _anyDay.Contains(day.Ticks); }
        }

        private sealed class Job
        {
            public IcalFile File;
            public string Calendar;
            public DateTime From, To;               // UTC
            public TimeZoneInfo Local;
            public long Budget = Work;
            public bool Cut;
            public readonly List<CalendarEvent> Out = new List<CalendarEvent>();
            public readonly Dictionary<string, Marks> Changed = new Dictionary<string, Marks>(StringComparer.Ordinal);
        }

        public static List<CalendarEvent> Expand(IcalFile file, string calendar, DateTime fromUtc, DateTime toUtc, TimeZoneInfo local)
        {
            bool cut;
            return Expand(file, calendar, fromUtc, toUtc, local, out cut);
        }

        /// <summary>
        /// The events of <paramref name="file"/> that overlap [fromUtc, toUtc), oldest first. An event that began
        /// before the window and is still running counts. <paramref name="cutShort"/>: a limit was reached, so the
        /// list may miss something. Never throws.
        /// </summary>
        public static List<CalendarEvent> Expand(IcalFile file, string calendar, DateTime fromUtc, DateTime toUtc, TimeZoneInfo local, out bool cutShort)
        {
            var job = new Job { File = file, Calendar = calendar ?? "", Local = local ?? TimeZoneInfo.Local };
            cutShort = false;
            if (file == null) return job.Out;
            try
            {
                job.From = Clamp(fromUtc);
                job.To = Clamp(toUtc);
                if (job.To > job.From)
                {
                    foreach (IcalEvent e in file.Events)
                    {
                        if (e.RecurrenceId == null) continue;
                        Marks m;
                        if (!job.Changed.TryGetValue(e.Uid, out m)) job.Changed[e.Uid] = m = new Marks();
                        m.Add(e.RecurrenceId, Utc(job, e.RecurrenceId));
                    }
                    foreach (IcalEvent e in file.Events)
                    {
                        if (e.Cancelled) continue;
                        if (job.Out.Count >= MaxTotal) { job.Cut = true; break; }
                        try { One(job, e); } catch (Exception) { }
                    }
                    Sort(job);
                }
            }
            catch (Exception) { }
            cutShort = job.Cut || file.CutShort;
            return job.Out;
        }

        private static DateTime Clamp(DateTime utc)
        {
            var lo = new DateTime(1, 2, 1, 0, 0, 0, DateTimeKind.Utc);
            var hi = new DateTime(9999, 11, 30, 0, 0, 0, DateTimeKind.Utc);
            DateTime u = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
            return u < lo ? lo : (u > hi ? hi : u);
        }

        private static TimeZoneInfo Zone(Job job, IcalTime t)
        {
            if (t.Utc) return TimeZoneInfo.Utc;
            TimeZoneInfo tz = t.Tzid != null ? job.File.Zone(t.Tzid) : null;
            return tz ?? job.File.FloatingZone ?? job.Local;
        }

        private static DateTime Utc(Job job, IcalTime t) { return IcalZones.ToUtc(t.Wall, Zone(job, t)); }

        private static string Stamp(DateTime utc) { return utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture); }
        private static string DayStamp(DateTime day) { return day.ToString("yyyyMMdd", CultureInfo.InvariantCulture); }

        private static void One(Job job, IcalEvent e)
        {
            bool single = e.RecurrenceId != null;   // one changed occurrence of a series: it stands for itself
            bool repeats = !single && (e.Rule != null || e.RDates.Count > 0);
            Marks gone = null, changed = null;
            if (e.ExDates.Count > 0)
            {
                gone = new Marks();
                foreach (IcalTime x in e.ExDates) gone.Add(x, Utc(job, x));
            }
            if (!single) job.Changed.TryGetValue(e.Uid, out changed);
            string key = job.Calendar + "|" + e.Uid;
            if (single) key += "|" + (e.RecurrenceId.DateOnly ? DayStamp(e.RecurrenceId.Wall) : Stamp(Utc(job, e.RecurrenceId)));
            var starts = new List<DateTime>();

            if (e.Start.DateOnly)
            {
                DateTime first = e.Start.Wall.Date;
                double days = 1;
                if (e.End != null) days = Math.Max(1, (e.End.Wall.Date - first).TotalDays);    // DTEND is the day after the last
                else if (e.HasDuration) days = Math.Max(1, Math.Ceiling(e.Duration.TotalDays));
                days = Math.Min(days, MaxDays);
                DateTime from = IcalZones.FromUtc(job.From, job.Local), to = IcalZones.FromUtc(job.To, job.Local);
                Starts(job, e, first, null, from.AddDays(-days), to, starts);
                foreach (DateTime day in starts)
                {
                    DateTime end = day.AddDays(days);
                    if (day >= to || end <= from) continue;
                    if ((gone != null && gone.WholeDay(day)) || (changed != null && changed.WholeDay(day))) continue;
                    if (!Add(job, e, true, day, end, repeats ? key + "|" + DayStamp(day) : key)) return;
                }
                return;
            }

            TimeZoneInfo zone = Zone(job, e.Start);
            TimeSpan length = TimeSpan.Zero, wallLength = TimeSpan.Zero;
            if (e.End != null)
            {
                DateTime s0 = Utc(job, e.Start), e0 = Utc(job, e.End);
                if (e0 > s0) length = e0 - s0;
                // the same zone on both ends: the event keeps its wall-clock length ("9 to 10") across a clock change
                if (e.End.Utc == e.Start.Utc && e.End.Tzid == e.Start.Tzid && e.End.Wall > e.Start.Wall) wallLength = e.End.Wall - e.Start.Wall;
            }
            else if (e.HasDuration) length = e.Duration;
            if (length.TotalDays > MaxDays) length = TimeSpan.FromDays(MaxDays);
            if (wallLength.TotalDays > MaxDays) wallLength = TimeSpan.FromDays(MaxDays);
            TimeSpan reach = (length > wallLength ? length : wallLength) + TimeSpan.FromDays(1);
            Starts(job, e, e.Start.Wall, zone, IcalZones.FromUtc(job.From, zone) - reach, IcalZones.FromUtc(job.To, zone).AddDays(1), starts);
            foreach (DateTime wall in starts)
            {
                DateTime s = IcalZones.ToUtc(wall, zone);
                DateTime end = wallLength > TimeSpan.Zero ? IcalZones.ToUtc(wall + wallLength, zone) : s + length;
                if (end < s) end = s;
                if (s >= job.To || (end <= job.From && !(end == s && s >= job.From))) continue;
                if ((gone != null && gone.Timed(s, wall)) || (changed != null && changed.Timed(s, wall))) continue;
                if (!Add(job, e, false, s, end, repeats ? key + "|" + Stamp(s) : key)) return;
            }
        }

        /// <summary>The wall-clock starts of one event that can touch the window. zone = null: whole days.</summary>
        private static void Starts(Job job, IcalEvent e, DateTime start, TimeZoneInfo zone, DateTime from, DateTime to, List<DateTime> starts)
        {
            bool series = e.RecurrenceId == null && e.Rule != null && !e.Rule.Unsupported;
            if (!series) starts.Add(start);
            else
            {
                DateTime until = DateTime.MaxValue;
                IcalTime u = e.Rule.Until;
                if (u != null)
                {
                    if (zone == null) until = u.Wall.Date;
                    else if (u.DateOnly) until = u.Wall.Date.AddDays(1).AddTicks(-1);
                    else until = u.Utc ? IcalZones.FromUtc(u.Wall, zone) : u.Wall;
                }
                if (!IcalRecurrence.Walk(e.Rule, start, from, to, until, ref job.Budget, MaxPerEvent, starts))
                {
                    // too much work for one rule: the event is shown as its first occurrence only
                    job.Cut = true;
                    starts.Clear();
                    starts.Add(start);
                }
                if (starts.Count >= MaxPerEvent) job.Cut = true;
            }
            if (e.RecurrenceId != null || e.RDates.Count == 0) return;
            var have = new HashSet<long>();
            foreach (DateTime s in starts) have.Add(s.Ticks);
            foreach (IcalTime r in e.RDates)
            {
                DateTime w;
                if (zone == null) w = r.Wall.Date;
                else if (r.DateOnly) w = r.Wall.Date + start.TimeOfDay;
                else w = IcalZones.FromUtc(Utc(job, r), zone);
                if (have.Add(w.Ticks) && starts.Count < MaxPerEvent) starts.Add(w);
            }
        }

        private static bool Add(Job job, IcalEvent e, bool allDay, DateTime start, DateTime end, string key)
        {
            if (job.Out.Count >= MaxTotal) { job.Cut = true; return false; }
            job.Out.Add(new CalendarEvent
            {
                AllDay = allDay,
                StartUtc = DateTime.SpecifyKind(start, allDay ? DateTimeKind.Unspecified : DateTimeKind.Utc),
                EndUtc = DateTime.SpecifyKind(end, allDay ? DateTimeKind.Unspecified : DateTimeKind.Utc),
                Title = e.Summary, Where = e.Location, Calendar = job.Calendar, Key = key,
                Link = EventLink.Pick(e.Url, e.LocationLink, e.DescriptionLink),
            });
            return true;
        }

        private static void Sort(Job job)
        {
            int n = job.Out.Count;
            var keys = new long[n];
            var order = new int[n];
            for (int i = 0; i < n; i++)
            {
                DateTime s, e;
                CalendarSpan.Utc(job.Out[i], job.Local, out s, out e);
                keys[i] = s.Ticks;
                order[i] = i;
            }
            List<CalendarEvent> list = job.Out;
            Array.Sort(order, (a, b) =>
            {
                int c = keys[a].CompareTo(keys[b]);
                if (c == 0) c = string.CompareOrdinal(list[a].Title, list[b].Title);
                return c != 0 ? c : string.CompareOrdinal(list[a].Key, list[b].Key);
            });
            var sorted = new CalendarEvent[n];
            for (int i = 0; i < n; i++) sorted[i] = list[order[i]];
            list.Clear();
            list.AddRange(sorted);
        }
    }

    /// <summary>When an event is, as moments (UTC) or as wall-clock time. All-day events hold local days.</summary>
    public static class CalendarSpan
    {
        public static void Utc(CalendarEvent e, TimeZoneInfo local, out DateTime start, out DateTime end)
        {
            if (e.AllDay) { start = IcalZones.ToUtc(e.StartUtc, local); end = IcalZones.ToUtc(e.EndUtc, local); }
            else { start = e.StartUtc; end = e.EndUtc; }
        }

        public static void Local(CalendarEvent e, TimeZoneInfo local, out DateTime start, out DateTime end)
        {
            if (e.AllDay) { start = e.StartUtc; end = e.EndUtc; }
            else { start = IcalZones.FromUtc(e.StartUtc, local); end = IcalZones.FromUtc(e.EndUtc, local); }
        }
    }
}
