using System;
using System.Collections.Generic;
using System.Globalization;

namespace ForestFocus.Core
{
    /// <summary>One line of the chosen day's list.</summary>
    public sealed class AgendaRow
    {
        public CalendarEvent Event;
        public string Time = "";        // "9:00 AM", "All day", "to 2:00 PM"
        public string Hint = "";        // "now", "in 25 min"; mostly empty
        public bool WholeDay;           // listed first, by title
        public bool Over;               // today only: it has ended
        public DateTime Start, End;     // wall-clock time on this PC
    }

    /// <summary>The month grid and the day list, worked out without a window.</summary>
    public static class CalendarMonth
    {
        public const int Cells = 42;    // always six weeks, so the grid never changes height

        /// <summary>The day in the grid's first cell for the month that holds <paramref name="month"/>.</summary>
        public static DateTime GridStart(DateTime month, DayOfWeek firstDayOfWeek)
        {
            var first = new DateTime(month.Year, month.Month, 1);
            int back = ((int)first.DayOfWeek - (int)firstDayOfWeek + 7) % 7;
            return first.Ticks >= TimeSpan.TicksPerDay * back ? first.AddDays(-back) : first;
        }

        /// <summary>
        /// Which of the 42 days get a dot: every day that has something in its list. A whole-day event of more than
        /// seven days (a holiday) only marks its first day.
        /// </summary>
        public static bool[] Dots(IList<CalendarEvent> events, DateTime gridStart, TimeZoneInfo local)
        {
            var dots = new bool[Cells];
            if (events == null) return dots;
            DateTime g = gridStart.Date;
            foreach (CalendarEvent e in events)
            {
                DateTime s, end;
                CalendarSpan.Local(e, local, out s, out end);
                DateTime last = end > s && end == end.Date ? end.Date.AddDays(-1) : end.Date; // an end at midnight belongs to the day before
                if (last < s.Date) last = s.Date;
                long a = (long)(s.Date - g).TotalDays, b = (long)(last - g).TotalDays;
                if (e.AllDay && b - a + 1 > 7) b = a;
                for (long i = Math.Max(a, 0); i <= b && i < Cells; i++) dots[i] = true;
            }
            return dots;
        }

        /// <summary>
        /// The list of one day: whole-day things first (by title), then what is running or still to come (by start),
        /// and for today what is already over, last. An event of several days is on each of them: with its start time
        /// on the first, "All day" in between and "to 2:00 PM" on the last.
        /// </summary>
        public static List<AgendaRow> Agenda(IList<CalendarEvent> events, DateTime day, DateTime now, TimeZoneInfo local, CultureInfo culture)
        {
            var whole = new List<AgendaRow>();
            var ahead = new List<AgendaRow>();
            var over = new List<AgendaRow>();
            if (events == null) return whole;
            DateTime d0 = day.Date, d1 = d0.AddDays(1);
            bool today = d0 == now.Date;
            foreach (CalendarEvent e in events)
            {
                DateTime s, end;
                CalendarSpan.Local(e, local, out s, out end);
                if (end < s) end = s;
                bool onDay = end == s ? s >= d0 && s < d1 : s < d1 && end > d0;
                if (!onDay) continue;
                var row = new AgendaRow { Event = e, Start = s, End = end };
                if (e.AllDay || (s < d0 && end >= d1))
                {
                    row.WholeDay = true;
                    row.Time = "All day";
                    whole.Add(row);
                    continue;
                }
                row.Time = s >= d0 ? CalendarWords.Time(s, culture) : "to " + CalendarWords.Time(end, culture);
                row.Over = today && (end == s ? s < now : end <= now);
                (row.Over ? over : ahead).Add(row);
            }
            whole.Sort((a, b) => Order(string.Compare(a.Event.Title, b.Event.Title, StringComparison.OrdinalIgnoreCase), a, b));
            ahead.Sort((a, b) => Order(a.Start.CompareTo(b.Start), a, b));
            over.Sort((a, b) => Order(a.Start.CompareTo(b.Start), a, b));
            if (today)
            {
                bool next = false;
                foreach (AgendaRow r in ahead)
                {
                    if (r.Start <= now) r.Hint = "now";
                    else if (!next) { next = true; r.Hint = CalendarWords.In(r.Start - now); }
                }
            }
            whole.AddRange(ahead);
            whole.AddRange(over);
            return whole;
        }

        private static int Order(int first, AgendaRow a, AgendaRow b)
        {
            if (first != 0) return first;
            int c = string.CompareOrdinal(a.Event.Title, b.Event.Title);
            return c != 0 ? c : string.CompareOrdinal(a.Event.Key, b.Event.Key);
        }
    }

    /// <summary>Every word the calendar says, in one place.</summary>
    public static class CalendarWords
    {
        /// <summary>True when this culture's short time has AM / PM.</summary>
        public static bool TwelveHour(CultureInfo culture)
        {
            return culture.DateTimeFormat.ShortTimePattern.IndexOf('t') >= 0;
        }

        /// <summary>A time of day the way Windows is set: "9:00 AM" or "09:00".</summary>
        public static string Time(DateTime t, CultureInfo culture)
        {
            return t.ToString(culture.DateTimeFormat.ShortTimePattern, culture);
        }

        /// <summary>"9:00 AM – 10:30 AM"; with the days when it does not end on the day it starts.</summary>
        public static string Range(AgendaRow row, CultureInfo culture)
        {
            if (row.Event.AllDay)
            {
                DateTime last = row.End.AddDays(-1);
                return last.Date <= row.Start.Date ? "All day" : ShortDate(row.Start, culture) + " – " + ShortDate(last, culture);
            }
            if (row.End <= row.Start) return Time(row.Start, culture);
            if (row.End.Date == row.Start.Date) return Time(row.Start, culture) + " – " + Time(row.End, culture);
            return ShortDate(row.Start, culture) + " " + Time(row.Start, culture) + " – " + ShortDate(row.End, culture) + " " + Time(row.End, culture);
        }

        public static string MonthTitle(DateTime month, CultureInfo culture)
        {
            return month.ToString(culture.DateTimeFormat.YearMonthPattern, culture);
        }

        /// <summary>A day's name for the off-screen steps and screen readers: "4 December 2026" (no comma).</summary>
        public static string CellName(DateTime day, CultureInfo culture)
        {
            return day.Day.ToString(CultureInfo.InvariantCulture) + " " + culture.DateTimeFormat.GetMonthName(day.Month) + " " + day.Year.ToString(CultureInfo.InvariantCulture);
        }

        private static string MonthDay(DateTime day, CultureInfo culture)
        {
            string pattern = culture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM");
            return day.ToString(pattern, culture);
        }

        /// <summary>"Mon Dec 14": the short weekday and the culture's month and day.</summary>
        public static string ShortDate(DateTime day, CultureInfo culture)
        {
            return culture.DateTimeFormat.GetAbbreviatedDayName(day.DayOfWeek) + " " + MonthDay(day, culture);
        }

        /// <summary>The caption over the day's list: "TODAY · FRI DEC 4", "MON DEC 14 · IN 10 DAYS", "MON MAR 15 2027".</summary>
        public static string DayLine(DateTime day, DateTime today, CultureInfo culture)
        {
            string date = ShortDate(day, culture);
            long diff = (long)(day.Date - today.Date).TotalDays;
            string s;
            if (diff == 0) s = "Today · " + date;
            else if (diff == 1) s = "Tomorrow · " + date;
            else if (diff == -1) s = "Yesterday · " + date;
            else if (diff > 1 && diff <= 60) s = date + " · in " + diff + " days";
            else if (diff < -1 && diff >= -60) s = date + " · " + (-diff) + " days ago";
            else s = day.Year == today.Year ? date : date + " " + day.Year.ToString(CultureInfo.InvariantCulture);
            return s.ToUpper(culture);
        }

        /// <summary>
        /// How long until something starts: "in 25 min" (minutes round up, never 0), "in 1 h 55 min" up to two
        /// hours, then whole hours rounded down.
        /// </summary>
        public static string In(TimeSpan until)
        {
            long min = Math.Max(1, (long)Math.Ceiling(until.TotalMinutes));
            if (min < 60) return "in " + min + " min";
            if (min < 120) return min == 60 ? "in 1 h" : "in 1 h " + (min - 60) + " min";
            return "in " + min / 60 + " h";
        }

        /// <summary>"just now", "5 min ago", "2 h ago", "yesterday".</summary>
        public static string Ago(TimeSpan ago)
        {
            double min = ago.TotalMinutes;
            if (min < 1) return "just now";
            if (min < 60) return (long)min + " min ago";
            if (min < 24 * 60) return (long)(min / 60) + " h ago";
            return min < 48 * 60 ? "yesterday" : (long)(min / 1440) + " days ago";
        }

        public static string Coming(int events)
        {
            if (events <= 0) return "No events coming up";
            return events == 1 ? "1 event coming up" : events + " events coming up";
        }

        /// <summary>The first letters of a text, with "…" when something was cut.</summary>
        public static string Cut(string text, int max)
        {
            if (text == null) return "";
            if (text.Length <= max) return text;
            int n = max > 0 && char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;
            return text.Substring(0, n).TrimEnd() + "…";
        }

        /// <summary>The parts that are not empty, joined with " · ".</summary>
        public static string Join(params string[] parts)
        {
            var list = new List<string>();
            foreach (string p in parts) if (!string.IsNullOrEmpty(p)) list.Add(p);
            return string.Join(" · ", list);
        }

        /// <summary>What step 2 of the connect steps says when connecting did not work.</summary>
        public static string Problem(CalendarAddResult result)
        {
            switch (result)
            {
                case CalendarAddResult.NothingCopied: return "Copy the address first.";
                case CalendarAddResult.NotAnAddress: return "That is not a calendar address. A calendar address starts with https:// and often ends in .ics.";
                case CalendarAddResult.NoAnswer: return "The address did not answer. Check the internet connection and try again.";
                case CalendarAddResult.Refused: return "The calendar refused this address. Copy the secret address again.";
                case CalendarAddResult.NotACalendar: return "That address is not a calendar. Copy the address in iCal format.";
                case CalendarAddResult.TooBig: return "That calendar is too big to read.";
                case CalendarAddResult.AlreadyConnected: return "This calendar is already connected.";
                case CalendarAddResult.Full: return "Eight calendars is the most. Remove one first.";
                case CalendarAddResult.ClipboardBusy: return "Could not read the clipboard. Try again.";
                default: return "";
            }
        }

        /// <summary>
        /// The name a new calendar gets: the file's own, or <paramref name="fallback"/> ("Google calendar") when that
        /// is empty or an e-mail address; " 2", " 3" when the name is taken.
        /// </summary>
        public static string PickName(string fromFile, string fallback, ICollection<string> taken)
        {
            string name = (fromFile ?? "").Trim();
            if (name.Length > 60) name = name.Substring(0, 60).Trim();
            if (name.Length == 0 || (name.IndexOf('@') > 0 && name.IndexOf(' ') < 0)) name = string.IsNullOrEmpty(fallback) ? "Calendar" : fallback;
            string pick = name;
            for (int n = 2; n < 100 && Taken(taken, pick); n++) pick = name + " " + n;
            return pick;
        }

        private static bool Taken(ICollection<string> taken, string name)
        {
            if (taken == null) return false;
            foreach (string t in taken) if (string.Equals(t, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
