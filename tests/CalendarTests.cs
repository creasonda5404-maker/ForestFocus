using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        private static readonly TimeZoneInfo CalPacific = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
        private static readonly TimeZoneInfo CalEastern = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        private static readonly TimeZoneInfo CalBerlin = TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");
        private static readonly CultureInfo CalUs = CultureInfo.GetCultureInfo("en-US");
        private static readonly CultureInfo CalDe = CultureInfo.GetCultureInfo("de-DE");

        private static string CalFile(params string[] lines)
        {
            return "BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" + string.Join("\r\n", lines) + "\r\nEND:VCALENDAR\r\n";
        }

        private static string CalEvent(params string[] lines)
        {
            return "BEGIN:VEVENT\r\n" + string.Join("\r\n", lines) + "\r\nEND:VEVENT";
        }

        private static DateTime CalUtc(int y, int mo, int d, int h = 0, int mi = 0)
        {
            return new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Utc);
        }

        /// <summary>Reads the text and lists what falls into the years [fromYear, toYear).</summary>
        private static List<CalendarEvent> CalList(string text, int fromYear, int toYear, TimeZoneInfo local)
        {
            return CalendarExpander.Expand(IcalReader.Read(text, null), "T", CalUtc(fromYear, 1, 1), CalUtc(toYear, 1, 1), local);
        }

        /// <summary>The starts as "2026-03-02 17:00" in UTC (all-day: the day), joined with spaces and commas.</summary>
        private static string CalStarts(List<CalendarEvent> list)
        {
            return string.Join(", ", list.Select(e => e.StartUtc.ToString(e.AllDay ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
        }

        /// <summary>The starts as days in a zone, grouped by year: "1997: 9/2 9/9; 1998: 1/6".</summary>
        private static string CalDays(List<CalendarEvent> list, TimeZoneInfo zone)
        {
            var sb = new StringBuilder();
            int year = 0;
            foreach (CalendarEvent e in list)
            {
                DateTime s = e.AllDay ? e.StartUtc : TimeZoneInfo.ConvertTimeFromUtc(e.StartUtc, zone);
                if (s.Year != year) { sb.Append(year == 0 ? "" : "; ").Append(s.Year).Append(':'); year = s.Year; }
                sb.Append(' ').Append(s.Month).Append('/').Append(s.Day);
            }
            return sb.ToString();
        }

        /// <summary>One example of RFC 5545, section 3.8.5.3: the rule, and the days the RFC lists for it.</summary>
        private static void CalRfc(string what, string start, string rule, int fromYear, int toYear, string expected, string extra = null)
        {
            string text = CalFile(CalEvent("UID:rfc", "SUMMARY:x", "DTSTART;TZID=America/New_York:" + start, "RRULE:" + rule, extra ?? "X-NOTE:none"));
            List<CalendarEvent> list = CalList(text, fromYear, toYear, CalPacific);
            Eq(CalDays(list, CalEastern), expected, "RFC: " + what);
            Check(list.All(e => TimeZoneInfo.ConvertTimeFromUtc(e.StartUtc, CalEastern).TimeOfDay == new TimeSpan(9, 0, 0)), "RFC: " + what + ": every one at 9:00 in New York");
        }

        private static CalendarEvent CalTimed(string title, DateTime localStart, DateTime localEnd, TimeZoneInfo zone)
        {
            return new CalendarEvent { Title = title, Key = title, StartUtc = TimeZoneInfo.ConvertTimeToUtc(localStart, zone), EndUtc = TimeZoneInfo.ConvertTimeToUtc(localEnd, zone) };
        }

        private static CalendarEvent CalWhole(string title, DateTime firstDay, int days)
        {
            return new CalendarEvent { Title = title, Key = title, AllDay = true, StartUtc = firstDay, EndUtc = firstDay.AddDays(days) };
        }

        private static string CalRows(List<AgendaRow> rows)
        {
            return string.Join(" | ", rows.Select(r => r.Time + " " + r.Event.Title + (r.Hint.Length > 0 ? " (" + r.Hint + ")" : "") + (r.Over ? " [over]" : "")));
        }

        private static void CalendarTests()
        {
            Run("calendar: lines (folding, line ends, byte order mark, capitals, quotes, colons)", () =>
            {
                string text = "\uFEFFBEGIN:VCALENDAR\nX-WR-CALNAME:Sch\n ool\nbegin:vevent\r\nuid:a1\r\nSummary:Calc\r\n\tulus II: the\r\n  sequel\r\n"
                    + "dtstart;tzid=\"Pacific Standard Time\":20261204T090000\r\nDTEND;TZID=\"Pacific Standard Time\":20261204T103000\r\nLOCATION;ALTREP=\"http://x.example/a:b\":Room 2:04\r\nEND:VEVENT\nEND:VCALENDAR";
                IcalFile f = IcalReader.Read(text, null);
                Check(f.IsCalendar, "a calendar although the file starts with a byte order mark");
                Eq(f.Name, "School", "a folded name is joined without a gap");
                Eq(f.Events.Count, 1, "one event");
                Eq(f.Events[0].Summary, "Calculus II: the sequel", "a tab or a space continues the line; a colon in the value stays");
                Eq(f.Events[0].Location, "Room 2:04", "the first colon outside quotes splits");
                List<CalendarEvent> list = CalList(text, 2026, 2027, CalBerlin);
                Eq(CalStarts(list), "2026-12-04 17:00", "a quoted Windows zone name, in small letters");
                Eq(list[0].EndUtc, CalUtc(2026, 12, 4, 18, 30), "its end");
            });

            Run("calendar: text (escapes, control characters, length)", () =>
            {
                string text = CalFile(CalEvent("UID:1", "DTSTART:20260105T100000Z", @"SUMMARY:Bread\, milk\; eggs\nand \\ more\Nend", "LOCATION:A\u0007B\u0001  C"),
                    CalEvent("UID:2", "DTSTART:20260106T100000Z", "SUMMARY:" + new string('x', 500), "LOCATION:" + new string('y', 500)),
                    "X-WR-CALNAME:" + new string('n', 200));
                IcalFile f = IcalReader.Read(text, null);
                Eq(f.Events[0].Summary, @"Bread, milk; eggs and \ more end", "escapes are undone and a line break becomes a space");
                Eq(f.Events[0].Location, "AB C", "control characters go, runs of spaces become one");
                Eq(f.Events[1].Summary.Length, 200, "a title is at most 200 characters");
                Eq(f.Events[1].Location.Length, 200, "a place is at most 200 characters");
                Check(f.Name.Length <= 60, "a calendar's name is at most 60 characters");
            });

            Run("calendar: the three kinds of time", () =>
            {
                string text = CalFile(
                    CalEvent("UID:utc", "SUMMARY:utc", "DTSTART:20260601T120000Z", "DTEND:20260601T130000Z"),
                    CalEvent("UID:zone", "SUMMARY:zone", "DTSTART;TZID=America/Los_Angeles:20260602T090000", "DTEND;TZID=America/Los_Angeles:20260602T100000"),
                    CalEvent("UID:float", "SUMMARY:float", "DTSTART:20260603T090000", "DTEND:20260603T100000"));
                Eq(CalStarts(CalList(text, 2026, 2027, CalBerlin)), "2026-06-01 12:00, 2026-06-02 16:00, 2026-06-03 07:00", "UTC, a zone, and floating read as Berlin time");
                Eq(CalStarts(CalList(text, 2026, 2027, CalPacific)), "2026-06-01 12:00, 2026-06-02 16:00, 2026-06-03 16:00", "the floating one follows the PC's zone");
                string withZone = text.Replace("VERSION:2.0", "VERSION:2.0\r\nX-WR-TIMEZONE:America/New_York");
                Eq(CalStarts(CalList(withZone, 2026, 2027, CalBerlin)), "2026-06-01 12:00, 2026-06-02 16:00, 2026-06-03 13:00", "the file's own zone wins for floating times");
                List<CalendarEvent> list = CalList(text, 2026, 2027, CalBerlin);
                Check(list.All(e => e.StartUtc.Kind == DateTimeKind.Utc && !e.AllDay), "timed events are UTC moments");
            });

            Run("calendar: whole days", () =>
            {
                string text = CalFile(
                    CalEvent("UID:one", "SUMMARY:one", "DTSTART;VALUE=DATE:20260310", "DTEND;VALUE=DATE:20260311"),
                    CalEvent("UID:three", "SUMMARY:three", "DTSTART;VALUE=DATE:20260312", "DTEND;VALUE=DATE:20260315"),
                    CalEvent("UID:bare", "SUMMARY:bare", "DTSTART;VALUE=DATE:20260320"),
                    CalEvent("UID:dur", "SUMMARY:dur", "DTSTART;VALUE=DATE:20260322", "DURATION:P2D"));
                List<CalendarEvent> list = CalList(text, 2026, 2027, CalPacific);
                Eq(CalStarts(list), "2026-03-10, 2026-03-12, 2026-03-20, 2026-03-22", "four whole-day events");
                Check(list.All(e => e.AllDay && e.StartUtc.TimeOfDay == TimeSpan.Zero), "whole days are days at 00:00");
                Eq(list[0].EndUtc, new DateTime(2026, 3, 11), "DTEND of a whole day is the day after");
                Eq(list[1].EndUtc, new DateTime(2026, 3, 15), "three days end on the fourth");
                Eq(list[2].EndUtc, new DateTime(2026, 3, 21), "no end: one day");
                Eq(list[3].EndUtc, new DateTime(2026, 3, 24), "a length of two days");
                // the same day wherever the PC is: the day is not shifted by the zone
                Eq(CalStarts(CalList(text, 2026, 2027, CalBerlin)), "2026-03-10, 2026-03-12, 2026-03-20, 2026-03-22", "the same days in Berlin");
            });

            Run("calendar: DTEND, DURATION, or neither", () =>
            {
                string text = CalFile(
                    CalEvent("UID:a", "SUMMARY:a", "DTSTART:20260105T100000Z", "DTEND:20260105T113000Z"),
                    CalEvent("UID:b", "SUMMARY:b", "DTSTART:20260106T100000Z", "DURATION:PT1H30M"),
                    CalEvent("UID:c", "SUMMARY:c", "DTSTART:20260107T100000Z"),
                    CalEvent("UID:d", "SUMMARY:d", "DTSTART:20260108T100000Z", "DURATION:P1W"),
                    CalEvent("UID:e", "SUMMARY:e", "DTSTART:20260109T100000Z", "DTEND:20260109T090000Z"),
                    CalEvent("UID:f", "SUMMARY:f", "DTSTART:20260110T100000Z", "DURATION:-PT1H"));
                List<CalendarEvent> list = CalList(text, 2026, 2027, CalPacific);
                Eq(list.Count, 6, "six events");
                Eq(list[0].EndUtc, CalUtc(2026, 1, 5, 11, 30), "DTEND");
                Eq(list[1].EndUtc, CalUtc(2026, 1, 6, 11, 30), "DURATION");
                Eq(list[2].EndUtc, list[2].StartUtc, "neither: no length");
                Eq(list[3].EndUtc, CalUtc(2026, 1, 15, 10, 0), "a week");
                Eq(list[4].EndUtc, list[4].StartUtc, "an end before the start counts as no length");
                Eq(list[5].EndUtc, list[5].StartUtc, "a negative length counts as none");
            });

            Run("calendar: every FREQ with INTERVAL", () =>
            {
                Func<string, string, string> days = (start, rule) =>
                    CalDays(CalList(CalFile(CalEvent("UID:r", "SUMMARY:r", "DTSTART:" + start, "RRULE:" + rule)), 2026, 2031, CalPacific), TimeZoneInfo.Utc);
                Eq(days("20260105T100000Z", "FREQ=DAILY;INTERVAL=3;COUNT=5"), "2026: 1/5 1/8 1/11 1/14 1/17", "every third day");
                Eq(days("20260105T100000Z", "FREQ=WEEKLY;INTERVAL=2;COUNT=4"), "2026: 1/5 1/19 2/2 2/16", "every other week");
                Eq(days("20260115T100000Z", "FREQ=MONTHLY;INTERVAL=5;COUNT=4"), "2026: 1/15 6/15 11/15; 2027: 4/15", "every fifth month");
                Eq(days("20260310T100000Z", "FREQ=YEARLY;INTERVAL=2;COUNT=3"), "2026: 3/10; 2028: 3/10; 2030: 3/10", "every other year");
                Eq(days("20260105T100000Z", "FREQ=DAILY;COUNT=3"), "2026: 1/5 1/6 1/7", "no INTERVAL means 1");
            });

            Run("calendar: COUNT and UNTIL", () =>
            {
                string until = CalFile(CalEvent("UID:u", "SUMMARY:u", "DTSTART:20260105T100000Z", "RRULE:FREQ=DAILY;UNTIL=20260108T100000Z"));
                Eq(CalDays(CalList(until, 2026, 2027, CalPacific), TimeZoneInfo.Utc), "2026: 1/5 1/6 1/7 1/8", "the occurrence exactly at UNTIL counts");
                string before = CalFile(CalEvent("UID:u", "SUMMARY:u", "DTSTART:20260105T100000Z", "RRULE:FREQ=DAILY;UNTIL=20260108T095959Z"));
                Eq(CalDays(CalList(before, 2026, 2027, CalPacific), TimeZoneInfo.Utc), "2026: 1/5 1/6 1/7", "one second earlier it does not");
                string untilDate = CalFile(CalEvent("UID:u", "SUMMARY:u", "DTSTART;TZID=America/Los_Angeles:20260105T230000", "RRULE:FREQ=DAILY;UNTIL=20260107"));
                Eq(CalDays(CalList(untilDate, 2026, 2027, CalPacific), CalPacific), "2026: 1/5 1/6 1/7", "UNTIL as a date includes that day");
                string untilLocal = CalFile(CalEvent("UID:u", "SUMMARY:u", "DTSTART;TZID=America/Los_Angeles:20260105T090000", "RRULE:FREQ=DAILY;UNTIL=20260107T090000"));
                Eq(CalDays(CalList(untilLocal, 2026, 2027, CalBerlin), CalPacific), "2026: 1/5 1/6 1/7", "UNTIL as local time");
                string wholeDays = CalFile(CalEvent("UID:u", "SUMMARY:u", "DTSTART;VALUE=DATE:20260105", "RRULE:FREQ=WEEKLY;UNTIL=20260119"));
                Eq(CalStarts(CalList(wholeDays, 2026, 2027, CalPacific)), "2026-01-05, 2026-01-12, 2026-01-19", "whole days until a date");
                // COUNT is counted from the first occurrence, also when only a later stretch is asked for
                IcalFile counted = IcalReader.Read(CalFile(CalEvent("UID:c", "SUMMARY:c", "DTSTART:20200106T100000Z", "RRULE:FREQ=WEEKLY;COUNT=330")), null);
                List<CalendarEvent> late = CalendarExpander.Expand(counted, "T", CalUtc(2026, 4, 1), CalUtc(2026, 6, 1), CalPacific);
                Eq(CalDays(late, TimeZoneInfo.Utc), "2026: 4/6 4/13 4/20 4/27", "the 330th and last one is 27 April 2026");
                string one = CalFile(CalEvent("UID:o", "SUMMARY:o", "DTSTART:20260105T100000Z", "RRULE:FREQ=DAILY;COUNT=1"));
                Eq(CalList(one, 2026, 2027, CalPacific).Count, 1, "COUNT=1 is one event");
            });

            Run("calendar: BYDAY, BYMONTHDAY, BYSETPOS, 29 February", () =>
            {
                Func<string, string, string> days = (start, rule) =>
                    CalDays(CalList(CalFile(CalEvent("UID:r", "SUMMARY:r", "DTSTART:" + start, "RRULE:" + rule)), 2026, 2041, CalPacific), TimeZoneInfo.Utc);
                Eq(days("20260105T100000Z", "FREQ=WEEKLY;BYDAY=MO,WE,FR;COUNT=6"), "2026: 1/5 1/7 1/9 1/12 1/14 1/16", "a list of weekdays");
                Eq(days("20260105T100000Z", "FREQ=MONTHLY;BYDAY=1MO;COUNT=4"), "2026: 1/5 2/2 3/2 4/6", "the first Monday of the month");
                Eq(days("20260130T100000Z", "FREQ=MONTHLY;BYDAY=-1FR;COUNT=4"), "2026: 1/30 2/27 3/27 4/24", "the last Friday of the month");
                Eq(days("20260131T100000Z", "FREQ=MONTHLY;COUNT=5"), "2026: 1/31 3/31 5/31 7/31 8/31", "the 31st skips the short months, it does not move to the 30th");
                Eq(days("20260131T100000Z", "FREQ=MONTHLY;BYMONTHDAY=31;COUNT=4"), "2026: 1/31 3/31 5/31 7/31", "BYMONTHDAY=31");
                Eq(days("20260131T100000Z", "FREQ=MONTHLY;BYMONTHDAY=-1;COUNT=4"), "2026: 1/31 2/28 3/31 4/30", "BYMONTHDAY=-1 is the last day of each month");
                Eq(days("20260130T100000Z", "FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1;COUNT=4"), "2026: 1/30 2/27 3/31 4/30", "the last weekday of the month");
                Eq(days("20280229T100000Z", "FREQ=YEARLY;COUNT=3"), "2028: 2/29; 2032: 2/29; 2036: 2/29", "29 February only exists in leap years");
                Eq(days("20260105T100000Z", "FREQ=DAILY;BYDAY=SA,SU;COUNT=4"), "2026: 1/5 1/10 1/11 1/17", "daily, but only at weekends (the start itself always counts)");
            });

            Run("calendar: a weekly series across the clock changes", () =>
            {
                string spring = CalFile(CalEvent("UID:s", "SUMMARY:s", "DTSTART;TZID=America/Los_Angeles:20260302T090000", "DTEND;TZID=America/Los_Angeles:20260302T100000", "RRULE:FREQ=WEEKLY;COUNT=3"));
                List<CalendarEvent> a = CalList(spring, 2026, 2027, CalBerlin);
                Eq(CalStarts(a), "2026-03-02 17:00, 2026-03-09 16:00, 2026-03-16 16:00", "spring: 9:00 in Los Angeles stays 9:00, the UTC time moves an hour");
                Check(a.All(e => (e.EndUtc - e.StartUtc).TotalMinutes == 60), "and each is still one hour long");
                string autumn = CalFile(CalEvent("UID:f", "SUMMARY:f", "DTSTART;TZID=America/Los_Angeles:20261026T090000", "RRULE:FREQ=WEEKLY;COUNT=3"));
                Eq(CalStarts(CalList(autumn, 2026, 2027, CalBerlin)), "2026-10-26 16:00, 2026-11-02 17:00, 2026-11-09 17:00", "autumn: the other way");
                // a time that does not exist (02:30 on the night the clocks go forward) and one that exists twice
                string gap = CalFile(CalEvent("UID:g", "SUMMARY:g", "DTSTART;TZID=America/Los_Angeles:20260307T023000", "RRULE:FREQ=DAILY;COUNT=3"));
                Eq(CalStarts(CalList(gap, 2026, 2027, CalBerlin)), "2026-03-07 10:30, 2026-03-08 10:30, 2026-03-09 09:30", "02:30 that does not exist moves forward by the hour that was skipped");
                string twice = CalFile(CalEvent("UID:t", "SUMMARY:t", "DTSTART;TZID=America/Los_Angeles:20261101T013000"));
                Eq(CalStarts(CalList(twice, 2026, 2027, CalBerlin)), "2026-11-01 09:30", "01:30 that exists twice is read as standard time");
                Eq(IcalZones.ToUtc(new DateTime(2026, 3, 8, 2, 30, 0), CalPacific), CalUtc(2026, 3, 8, 10, 30), "ToUtc itself does not throw for a missing time");
            });

            Run("calendar: EXDATE, a moved occurrence, a cancelled one, RDATE", () =>
            {
                string series = CalEvent("UID:lec", "SUMMARY:Lecture", "DTSTART;TZID=America/Los_Angeles:20260302T090000", "DTEND;TZID=America/Los_Angeles:20260302T100000",
                    "RRULE:FREQ=WEEKLY;COUNT=6", "EXDATE;TZID=America/Los_Angeles:20260309T090000", "EXDATE:20260323T160000Z,20260330T160000Z");
                Eq(CalDays(CalList(CalFile(series), 2026, 2027, CalBerlin), CalPacific), "2026: 3/2 3/16 4/6", "EXDATE with a zone, and a comma list in UTC");
                string moved = CalEvent("UID:lec", "SUMMARY:Lecture (moved)", "RECURRENCE-ID;TZID=America/Los_Angeles:20260316T090000", "DTSTART;TZID=America/Los_Angeles:20260317T140000", "DTEND;TZID=America/Los_Angeles:20260317T150000");
                List<CalendarEvent> list = CalList(CalFile(series, moved), 2026, 2027, CalBerlin);
                Eq(CalStarts(list), "2026-03-02 17:00, 2026-03-17 21:00, 2026-04-06 16:00", "the changed occurrence takes the place of the original");
                Eq(list[1].Title, "Lecture (moved)", "with its own title");
                Eq(list[1].Key, "T|lec|20260316T160000Z", "and its key is still made from the ORIGINAL start");
                string original = CalList(CalFile(series.Replace("EXDATE:20260323T160000Z,20260330T160000Z", "X-N:1")), 2026, 2027, CalBerlin).First(e => e.StartUtc == CalUtc(2026, 3, 16, 16, 0)).Key;
                Eq(original, list[1].Key, "the same key the occurrence had before it was moved");
                string cancelled = CalEvent("UID:lec", "SUMMARY:Lecture", "RECURRENCE-ID;TZID=America/Los_Angeles:20260406T090000", "DTSTART;TZID=America/Los_Angeles:20260406T090000", "STATUS:CANCELLED");
                Eq(CalDays(CalList(CalFile(series, moved, cancelled), 2026, 2027, CalBerlin), CalPacific), "2026: 3/2 3/17", "a cancelled occurrence is gone");
                string wholeGone = CalFile(CalEvent("UID:w", "SUMMARY:w", "DTSTART;VALUE=DATE:20260302", "RRULE:FREQ=DAILY;COUNT=4", "EXDATE;VALUE=DATE:20260303,20260304"));
                Eq(CalStarts(CalList(wholeGone, 2026, 2027, CalPacific)), "2026-03-02, 2026-03-05", "EXDATE as dates");
                string extra = CalFile(CalEvent("UID:x", "SUMMARY:x", "DTSTART:20260302T100000Z", "RDATE:20260305T100000Z,20260307T100000Z", "RDATE;VALUE=PERIOD:20260309T100000Z/PT1H"));
                Eq(CalStarts(CalList(extra, 2026, 2027, CalPacific)), "2026-03-02 10:00, 2026-03-05 10:00, 2026-03-07 10:00", "RDATE adds occurrences; the PERIOD form is left out");
                string off = CalFile(CalEvent("UID:off", "SUMMARY:off", "DTSTART:20260302T100000Z", "STATUS:CANCELLED"), CalEvent("UID:on", "SUMMARY:on", "DTSTART:20260303T100000Z", "STATUS:CONFIRMED"));
                Eq(CalList(off, 2026, 2027, CalPacific).Count, 1, "a cancelled event is skipped");
            });

            Run("calendar: keys", () =>
            {
                string text = CalFile(CalEvent("UID:single", "SUMMARY:a", "DTSTART:20260302T100000Z"),
                    CalEvent("UID:rep", "SUMMARY:b", "DTSTART:20260303T100000Z", "RRULE:FREQ=DAILY;COUNT=3"),
                    CalEvent("UID:day", "SUMMARY:c", "DTSTART;VALUE=DATE:20260310", "RRULE:FREQ=DAILY;COUNT=2"),
                    CalEvent("SUMMARY:no id", "DTSTART:20260320T100000Z"));
                List<CalendarEvent> list = CalendarExpander.Expand(IcalReader.Read(text, null), "School", CalUtc(2026, 1, 1), CalUtc(2027, 1, 1), CalPacific);
                Eq(string.Join(" ", list.Select(e => e.Key).Take(6)), "School|single School|rep|20260303T100000Z School|rep|20260304T100000Z School|rep|20260305T100000Z School|day|20260310 School|day|20260311", "calendar, id and (for a series) the original start");
                Check(list.All(e => e.Key.Length > 0 && e.Calendar == "School"), "every event has a key and its calendar's name");
                Eq(list.Select(e => e.Key).Distinct().Count(), list.Count, "no two events share a key");
                List<CalendarEvent> again = CalendarExpander.Expand(IcalReader.Read(text.Replace("SUMMARY:b", "SUMMARY:renamed"), null), "School", CalUtc(2026, 3, 4), CalUtc(2026, 3, 5), CalBerlin);
                Eq(again[0].Key, "School|rep|20260304T100000Z", "the same key after another fetch, another title, another window and another PC zone");
            });

            Run("calendar: time zones (unknown, Windows name, IANA name, the file's own)", () =>
            {
                Eq(IcalZones.Find("Pacific Standard Time", null).Id, CalPacific.Id, "a Windows name as it is");
                Eq(IcalZones.Find("America/Los_Angeles", null).Id, CalPacific.Id, "an IANA name from the built-in table");
                Eq(IcalZones.Find("/mozilla.org/20050126_1/Europe/Berlin", null).Id, CalBerlin.Id, "an IANA name behind a program's own prefix");
                Eq(IcalZones.Find("Europe/Vaduz", id => id == "Europe/Vaduz" ? "W. Europe Standard Time" : null).Id, CalBerlin.Id, "a rare IANA name through Windows' own translation");
                Check(IcalZones.Find("Europe/Vaduz", id => { throw new InvalidOperationException(); }) == null, "a translation that fails means: not known");
                Check(IcalZones.Find("Mars/Olympus", null) == null && IcalZones.Find("", null) == null && IcalZones.Find(null, null) == null, "an unknown name is not known");
                Eq(IcalZones.Find("UTC", null), TimeZoneInfo.Utc, "UTC");
                string unknown = CalFile(CalEvent("UID:u", "SUMMARY:u", "DTSTART;TZID=Mars/Olympus:20260601T090000"));
                Eq(CalStarts(CalList(unknown, 2026, 2027, CalBerlin)), "2026-06-01 07:00", "an unknown zone falls back to the PC's zone");
                Eq(CalStarts(CalList(unknown.Replace("VERSION:2.0", "VERSION:2.0\r\nX-WR-TIMEZONE:America/New_York"), 2026, 2027, CalBerlin)), "2026-06-01 13:00", "or to the file's own zone when it names one");
                string windows = CalFile(CalEvent("UID:w", "SUMMARY:w", "DTSTART;TZID=Eastern Standard Time:20260601T090000"));
                Eq(CalStarts(CalList(windows, 2026, 2027, CalBerlin)), "2026-06-01 13:00", "a Windows zone name");
                string own = CalFile("BEGIN:VTIMEZONE", "TZID:Customized Time Zone", "BEGIN:STANDARD", "DTSTART:16011028T030000", "RRULE:FREQ=YEARLY;BYDAY=-1SU;BYMONTH=10", "TZOFFSETFROM:+0300", "TZOFFSETTO:+0200", "END:STANDARD",
                    "BEGIN:DAYLIGHT", "DTSTART:16010325T020000", "RRULE:FREQ=YEARLY;BYDAY=-1SU;BYMONTH=3", "TZOFFSETFROM:+0200", "TZOFFSETTO:+0300", "END:DAYLIGHT", "END:VTIMEZONE",
                    CalEvent("UID:j", "SUMMARY:winter", "DTSTART;TZID=Customized Time Zone:20260115T120000"), CalEvent("UID:k", "SUMMARY:summer", "DTSTART;TZID=Customized Time Zone:20260715T120000"));
                Eq(CalStarts(CalList(own, 2026, 2027, CalPacific)), "2026-01-15 10:00, 2026-07-15 09:00", "a zone the file describes itself, with its summer time");
                string fixedOffset = CalFile("BEGIN:VTIMEZONE", "TZID:Nowhere", "BEGIN:STANDARD", "DTSTART:19700101T000000", "TZOFFSETFROM:+0530", "TZOFFSETTO:+0530", "END:STANDARD", "END:VTIMEZONE",
                    CalEvent("UID:n", "SUMMARY:n", "DTSTART;TZID=Nowhere:20260715T120000"));
                Eq(CalStarts(CalList(fixedOffset, 2026, 2027, CalPacific)), "2026-07-15 06:30", "a described zone without summer time");
            });

            Run("calendar: midnight and the edges of the window", () =>
            {
                IcalFile f = IcalReader.Read(CalFile(
                    CalEvent("UID:night", "SUMMARY:night", "DTSTART:20260601T220000Z", "DTEND:20260602T020000Z"),
                    CalEvent("UID:point", "SUMMARY:point", "DTSTART:20260603T000000Z"),
                    CalEvent("UID:day", "SUMMARY:day", "DTSTART;VALUE=DATE:20260605", "DTEND;VALUE=DATE:20260607")), null);
                Func<DateTime, DateTime, string> names = (a, b) => string.Join(",", CalendarExpander.Expand(f, "T", a, b, TimeZoneInfo.Utc).Select(e => e.Title));
                Eq(names(CalUtc(2026, 6, 2), CalUtc(2026, 6, 3)), "night", "an event that began before the window and still runs is in it");
                Eq(names(CalUtc(2026, 6, 2, 2), CalUtc(2026, 6, 3)), "", "the window starts when it ends: no longer in it");
                Eq(names(CalUtc(2026, 6, 1), CalUtc(2026, 6, 1, 22)), "", "the window ends when it starts: not yet in it");
                Eq(names(CalUtc(2026, 6, 1), CalUtc(2026, 6, 1, 22, 1)), "night", "one minute later it is");
                Eq(names(CalUtc(2026, 6, 3), CalUtc(2026, 6, 4)), "point", "an event without length at the window's first moment");
                Eq(names(CalUtc(2026, 6, 2), CalUtc(2026, 6, 3)), "night", "but not at its last (the end is exclusive)");
                Eq(names(CalUtc(2026, 6, 6, 23), CalUtc(2026, 6, 8)), "day", "a whole day until its last hour");
                Eq(names(CalUtc(2026, 6, 7), CalUtc(2026, 6, 8)), "", "and not the day after");
                // a whole day is the PC's day: in Los Angeles 5 June starts at 07:00 UTC
                Eq(string.Join(",", CalendarExpander.Expand(f, "T", CalUtc(2026, 6, 5), CalUtc(2026, 6, 5, 7), CalPacific).Select(e => e.Title)), "", "before the local day begins");
                Eq(string.Join(",", CalendarExpander.Expand(f, "T", CalUtc(2026, 6, 5, 7), CalUtc(2026, 6, 5, 8), CalPacific).Select(e => e.Title)), "day", "once it has begun");
                Eq(names(CalUtc(2026, 6, 4), CalUtc(2026, 6, 3)), "", "a window that ends before it starts is empty");
                Eq(CalendarExpander.Expand(null, "T", CalUtc(2026, 6, 4), CalUtc(2026, 6, 5), null).Count, 0, "no file, no events");
            });

            Run("calendar: what is not supported becomes the first occurrence only", () =>
            {
                foreach (string rule in new[] { "FREQ=HOURLY;COUNT=5", "FREQ=MINUTELY;INTERVAL=15", "FREQ=SECONDLY", "FREQ=DAILY;BYHOUR=9,10", "FREQ=DAILY;BYMINUTE=0,30", "FREQ=DAILY;BYSECOND=5",
                    "FREQ=YEARLY;BYYEARDAY=1,100,200", "FREQ=YEARLY;BYWEEKNO=20;BYDAY=MO", "FREQ=FORTNIGHTLY", "INTERVAL=2", "FREQ=DAILY;INTERVAL=0", "FREQ=DAILY;INTERVAL=-2", "FREQ=DAILY;COUNT=0",
                    "FREQ=DAILY;COUNT=-4", "FREQ=WEEKLY;BYDAY=XX", "FREQ=WEEKLY;BYDAY=2MO", "FREQ=MONTHLY;BYMONTHDAY=40", "FREQ=MONTHLY;BYMONTH=13", "FREQ=DAILY;UNTIL=soon", "nonsense", "FREQ=DAILY;;=;COUNT=x",
                    "FREQ=DAILY;INTERVAL=99999999999999999999", "FREQ=MONTHLY;BYSETPOS=0;BYDAY=MO", "" })
                {
                    List<CalendarEvent> list = CalList(CalFile(CalEvent("UID:n", "SUMMARY:n", "DTSTART:20260105T100000Z", "RRULE:" + rule)), 2026, 2030, CalPacific);
                    Eq(CalStarts(list), "2026-01-05 10:00", "RRULE:" + rule);
                }
            });

            Run("calendar: broken and hostile files", () =>
            {
                Eq(IcalReader.Read(null, null).Events.Count, 0, "nothing");
                Check(!IcalReader.Read("", null).IsCalendar, "empty text is not a calendar");
                Check(!IcalReader.Read("<!DOCTYPE html><html><body>Sign in</body></html>", null).IsCalendar, "a web page is not a calendar");
                string good = CalFile(CalEvent("UID:a", "SUMMARY:a", "DTSTART:20260105T100000Z"), CalEvent("UID:b", "SUMMARY:b", "DTSTART:20260106T100000Z"));
                IcalFile cut = IcalReader.Read(good.Substring(0, good.IndexOf("SUMMARY:b") + 4), null);
                Eq(cut.Events.Count, 1, "a file cut in the middle of a line keeps what was complete");
                Eq(IcalReader.Read(CalFile(CalEvent("UID:x", "SUMMARY:no start"), CalEvent("UID:y", "SUMMARY:bad start", "DTSTART:tomorrow"), CalEvent("UID:z", "SUMMARY:ok", "DTSTART:20260105T100000Z")), null).Events.Count, 1, "an event without a (readable) start is left out");
                IcalFile longLine = IcalReader.Read(CalFile(CalEvent("UID:l", "SUMMARY:" + new string('s', 5000), "DTSTART:20260105T100000Z", "DESCRIPTION:" + new string('d', 100000))), null);
                Eq(longLine.Events.Count == 1 ? longLine.Events[0].Summary.Length : -1, 200, "a 5,000-character line");
                string nested = CalFile("BEGIN:VEVENT", "UID:n1", "SUMMARY:outer", "DTSTART:20260105T100000Z", "BEGIN:VALARM", "TRIGGER:-PT10M", "SUMMARY:alarm", "DTSTART:20200101T000000Z", "END:VEVENT",
                    CalEvent("UID:n2", "SUMMARY:next", "DTSTART:20260106T100000Z"), "BEGIN:VTODO", "UID:t", "SUMMARY:todo", "DTSTART:20260107T100000Z", "END:VTODO", "BEGIN:VJOURNAL", "BEGIN:VEVENT", "UID:lost");
                IcalFile n = IcalReader.Read(nested, null);
                Eq(string.Join(",", n.Events.Select(e => e.Summary + "@" + e.Start.Wall.Day)), "outer@5,next@6", "a block that is never closed does not swallow what follows; alarms and to-dos are not events");
                var deep = new StringBuilder("BEGIN:VCALENDAR\r\n");
                for (int i = 0; i < 5000; i++) deep.Append("BEGIN:VEVENT\r\nBEGIN:X\r\n");
                Eq(IcalReader.Read(deep.ToString(), null).Events.Count, 0, "five thousand blocks that never close");
                Eq(IcalReader.Read("BEGIN:VCALENDAR\r\n" + new string(' ', 300000) + "\r\n :::;;;\"\"\r\nEND:VEVENT\r\nEND:VCALENDAR", null).Events.Count, 0, "spaces, colons and quotes only");
                IcalFile odd = IcalReader.Read(CalFile(CalEvent("UID:o", "SUMMARY:o", "DTSTART:00010101T000000Z", "RRULE:FREQ=WEEKLY;WKST=SU;BYDAY=MO"), CalEvent("UID:p", "SUMMARY:p", "DTSTART:99991231T235959Z", "DURATION:P3660D", "RRULE:FREQ=DAILY"),
                    CalEvent("UID:q", "SUMMARY:q", "DTSTART;VALUE=DATE:99991231", "RRULE:FREQ=YEARLY;INTERVAL=10000")), null);
                Check(CalendarExpander.Expand(odd, "T", DateTime.MinValue, DateTime.MaxValue, CalPacific).Count >= 0, "the first and the last year a date can hold");
                Check(CalendarExpander.Expand(odd, "T", CalUtc(2026, 1, 1), CalUtc(2026, 2, 1), CalPacific).Count == 4, "and a weekly rule from the year 1 still lands on this January's Mondays");
            });

            Run("calendar: limits", () =>
            {
                var big = new StringBuilder("BEGIN:VCALENDAR\r\n");
                for (int i = 0; i < 30000; i++) big.Append("BEGIN:VEVENT\r\nUID:e").Append(i).Append("\r\nSUMMARY:e\r\nDTSTART:20260105T100000Z\r\nEND:VEVENT\r\n");
                big.Append("END:VCALENDAR\r\n");
                IcalFile f = IcalReader.Read(big.ToString(), null);
                Eq(f.Events.Count, 20000, "a file of 30,000 events is cut at 20,000");
                Check(f.CutShort, "and says so");
                bool cutShort;
                Eq(CalendarExpander.Expand(f, "T", CalUtc(2026, 1, 1), CalUtc(2026, 2, 1), CalPacific, out cutShort).Count, 20000, "all of them are listed, without an error");
                Check(cutShort, "the list knows it is cut short");

                // every day since 1900, until the year 9999: the walk starts at the window, not in 1900
                string hostile = CalFile(CalEvent("UID:h", "SUMMARY:h", "DTSTART:19000101T100000Z", "RRULE:FREQ=DAILY;INTERVAL=1;UNTIL=99991231T000000Z"));
                double best = double.MaxValue;
                int found = 0;
                for (int i = 0; i < 3; i++)
                {
                    Stopwatch sw = Stopwatch.StartNew();
                    found = CalendarExpander.Expand(IcalReader.Read(hostile, null), "T", CalUtc(2026, 10, 1), CalUtc(2028, 1, 1), CalPacific).Count;
                    best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
                }
                Eq(found, 457, "every day from October 2026 to the end of 2027");
                Check(best < 50, "the hostile daily rule returns in under 50 ms (took " + best.ToString("0.0", CultureInfo.InvariantCulture) + " ms)");

                IcalFile wide = IcalReader.Read(hostile, null);
                Eq(CalendarExpander.Expand(wide, "T", CalUtc(1900, 1, 1), CalUtc(2100, 1, 1), CalPacific, out cutShort).Count, CalendarExpander.MaxPerEvent, "at most 4,000 occurrences of one event in one window");
                Check(cutShort, "and the list says it is cut short");

                // COUNT has to be counted from the start: thousands of such rules must give up instead of hanging
                var counting = new StringBuilder("BEGIN:VCALENDAR\r\n");
                for (int i = 0; i < 3000; i++) counting.Append("BEGIN:VEVENT\r\nUID:c").Append(i).Append("\r\nSUMMARY:c\r\nDTSTART:00010101T100000Z\r\nRRULE:FREQ=DAILY;COUNT=1000000;BYMONTH=2;BYMONTHDAY=30\r\nEND:VEVENT\r\n");
                Stopwatch all = Stopwatch.StartNew();
                List<CalendarEvent> none = CalendarExpander.Expand(IcalReader.Read(counting.Append("END:VCALENDAR").ToString(), null), "T", CalUtc(2026, 1, 1), CalUtc(2027, 1, 1), CalPacific, out cutShort);
                Check(all.Elapsed.TotalSeconds < 3, "3,000 rules that would each need 740,000 steps are given up in bounded time (took " + all.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms)");
                Check(none.Count == 0 && cutShort, "they give no wrong events, and the list says it is cut short");
                Eq(IcalReader.Read(new string('x', IcalReader.MaxChars + 10), null).CutShort, true, "more than 8 MB of text is cut");
            });

            Run("calendar: fuzz (fixed seed)", () =>
            {
                var rnd = new Random(20261204);
                string sample = CalFile("X-WR-CALNAME:Fuzz", "X-WR-TIMEZONE:Europe/Berlin",
                    "BEGIN:VTIMEZONE", "TZID:Own", "BEGIN:STANDARD", "DTSTART:16011028T030000", "RRULE:FREQ=YEARLY;BYDAY=-1SU;BYMONTH=10", "TZOFFSETFROM:+0300", "TZOFFSETTO:+0200", "END:STANDARD",
                    "BEGIN:DAYLIGHT", "DTSTART:16010325T020000", "RRULE:FREQ=YEARLY;BYDAY=-1SU;BYMONTH=3", "TZOFFSETFROM:+0200", "TZOFFSETTO:+0300", "END:DAYLIGHT", "END:VTIMEZONE",
                    CalEvent("UID:a", "SUMMARY:Lecture\\, hall 2", "LOCATION:Room 204", "DTSTART;TZID=America/Los_Angeles:20260302T090000", "DTEND;TZID=America/Los_Angeles:20260302T100000", "RRULE:FREQ=WEEKLY;BYDAY=MO,WE;UNTIL=20261231T000000Z", "EXDATE;TZID=America/Los_Angeles:20260309T090000"),
                    CalEvent("UID:a", "SUMMARY:moved", "RECURRENCE-ID;TZID=America/Los_Angeles:20260316T090000", "DTSTART;TZID=Own:20260317T140000", "DURATION:PT1H"),
                    CalEvent("UID:b", "SUMMARY:Holiday", "DTSTART;VALUE=DATE:20260701", "DTEND;VALUE=DATE:20260715", "RRULE:FREQ=YEARLY;COUNT=5"),
                    CalEvent("UID:c", "SUMMARY:Pay day", "DTSTART:20260130T120000", "RRULE:FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1", "RDATE:20260215T120000Z", "BEGIN:VALARM", "TRIGGER:-PT15M", "END:VALARM"));
                string[] soup = { "FREQ=", "DAILY", "WEEKLY", "MONTHLY", "YEARLY", "HOURLY", ";", "=", ",", "INTERVAL=", "COUNT=", "UNTIL=", "BYDAY=", "BYMONTHDAY=", "BYMONTH=", "BYSETPOS=", "WKST=", "BYHOUR=",
                    "MO", "TU", "-1FR", "53SU", "-53SA", "1", "0", "-1", "31", "-31", "366", "9999", "99999999", "20260101", "20260101T000000Z", "99991231T235959Z", "00010101", "X", " ", "\"", ":" };
                string[] starts = { "20260105T100000Z", "19000101T000000", "00010101T000000Z", "99991231T235959Z", "20240229", "20260308T023000", "99990101", "00010101" };
                DateTime from = CalUtc(2026, 1, 1), to = CalUtc(2027, 3, 1);
                int cases = 0;
                double slowest = 0;
                Action<string> feed = text =>
                {
                    Stopwatch sw = Stopwatch.StartNew();
                    IcalFile f = IcalReader.Read(text, id => id.Length % 2 == 0 ? "Pacific Standard Time" : "No Such Zone");
                    List<CalendarEvent> list = CalendarExpander.Expand(f, "F", from, to, cases % 2 == 0 ? CalPacific : CalBerlin);
                    slowest = Math.Max(slowest, sw.Elapsed.TotalMilliseconds);
                    cases++;
                    bool sane = f.Events.Count <= IcalReader.MaxEvents && list.Count <= CalendarExpander.MaxTotal && f.Name.Length <= 60;
                    DateTime last = DateTime.MinValue;
                    foreach (CalendarEvent e in list)
                    {
                        DateTime s, end;
                        CalendarSpan.Utc(e, cases % 2 == 1 ? CalPacific : CalBerlin, out s, out end);
                        if (e.EndUtc < e.StartUtc || e.Title.Length > 200 || e.Where.Length > 200 || e.Key.Length == 0 || s < last) sane = false;
                        last = s;
                    }
                    if (!sane) Check(false, "fuzz case " + cases + " gave a list that breaks its own rules");
                };
                for (int i = 0; i < 400; i++)
                {
                    var bytes = new byte[rnd.Next(1, 3000)];
                    rnd.NextBytes(bytes);
                    feed(Encoding.UTF8.GetString(bytes));               // random bytes
                    feed(Encoding.GetEncoding(28591).GetString(bytes)); // the same, every byte a character
                }
                for (int i = 0; i < 1500; i++)
                {
                    var sb = new StringBuilder(sample);                 // a real file, damaged
                    int hits = rnd.Next(1, 12);
                    for (int h = 0; h < hits && sb.Length > 0; h++)
                    {
                        int at = rnd.Next(sb.Length), kind = rnd.Next(6);
                        if (kind == 0) sb.Remove(at, Math.Min(sb.Length - at, rnd.Next(1, 40)));
                        else if (kind == 1) sb.Insert(at, soup[rnd.Next(soup.Length)]);
                        else if (kind == 2) sb[at] = (char)rnd.Next(1, 0x3000);
                        else if (kind == 3) sb.Insert(at, "\r\n ");
                        else if (kind == 4) sb.Insert(at, sample.Substring(rnd.Next(sample.Length / 2), rnd.Next(1, 200)));
                        else sb.Length = at;
                    }
                    feed(sb.ToString());
                }
                for (int i = 0; i < 1500; i++)
                {
                    var rule = new StringBuilder();                     // rules made of the right words in the wrong order
                    int words = rnd.Next(1, 14);
                    for (int w = 0; w < words; w++) rule.Append(soup[rnd.Next(soup.Length)]);
                    string start = starts[rnd.Next(starts.Length)];
                    feed(CalFile(CalEvent("UID:z", "SUMMARY:z", (start.Length == 8 ? "DTSTART;VALUE=DATE:" : "DTSTART:") + start, "RRULE:" + rule, "EXDATE:" + soup[rnd.Next(soup.Length)], "DURATION:P" + rnd.Next(0, 5000) + "D")));
                }
                Eq(cases, 3800, "3,800 broken files were read");
                Check(slowest < 2000, "none took long (the slowest " + slowest.ToString("0", CultureInfo.InvariantCulture) + " ms)");
            });

            Run("calendar: the examples of RFC 5545 (3.8.5.3)", () =>
            {
                CalRfc("daily for 10 occurrences", "19970902T090000", "FREQ=DAILY;COUNT=10", 1997, 1999, "1997: 9/2 9/3 9/4 9/5 9/6 9/7 9/8 9/9 9/10 9/11");
                CalRfc("every 10 days, 5 occurrences", "19970902T090000", "FREQ=DAILY;INTERVAL=10;COUNT=5", 1997, 1999, "1997: 9/2 9/12 9/22 10/2 10/12");
                CalRfc("weekly until December 24, 1997", "19970902T090000", "FREQ=WEEKLY;UNTIL=19971224T000000Z", 1997, 1999, "1997: 9/2 9/9 9/16 9/23 9/30 10/7 10/14 10/21 10/28 11/4 11/11 11/18 11/25 12/2 12/9 12/16 12/23");
                CalRfc("every other week on Monday, Wednesday and Friday until December 24, 1997", "19970901T090000", "FREQ=WEEKLY;INTERVAL=2;UNTIL=19971224T000000Z;WKST=SU;BYDAY=MO,WE,FR", 1997, 1999,
                    "1997: 9/1 9/3 9/5 9/15 9/17 9/19 9/29 10/1 10/3 10/13 10/15 10/17 10/27 10/29 10/31 11/10 11/12 11/14 11/24 11/26 11/28 12/8 12/10 12/12 12/22");
                CalRfc("monthly on the first Friday for 10 occurrences", "19970905T090000", "FREQ=MONTHLY;COUNT=10;BYDAY=1FR", 1997, 2000, "1997: 9/5 10/3 11/7 12/5; 1998: 1/2 2/6 3/6 4/3 5/1 6/5");
                CalRfc("every other month on the first and last Sunday for 10 occurrences", "19970907T090000", "FREQ=MONTHLY;INTERVAL=2;COUNT=10;BYDAY=1SU,-1SU", 1997, 2000, "1997: 9/7 9/28 11/2 11/30; 1998: 1/4 1/25 3/1 3/29 5/3 5/31");
                CalRfc("monthly on the second-to-last Monday for 6 months", "19970922T090000", "FREQ=MONTHLY;COUNT=6;BYDAY=-2MO", 1997, 2000, "1997: 9/22 10/20 11/17 12/22; 1998: 1/19 2/16");
                CalRfc("monthly on the third-to-the-last day of the month", "19970928T090000", "FREQ=MONTHLY;BYMONTHDAY=-3", 1997, 1998, "1997: 9/28 10/29 11/28 12/29");
                CalRfc("monthly on the first and last day of the month for 10 occurrences", "19970930T090000", "FREQ=MONTHLY;COUNT=10;BYMONTHDAY=1,-1", 1997, 2000, "1997: 9/30 10/1 10/31 11/1 11/30 12/1 12/31; 1998: 1/1 1/31 2/1");
                CalRfc("every 18 months on the 10th thru 15th for 10 occurrences", "19970910T090000", "FREQ=MONTHLY;INTERVAL=18;COUNT=10;BYMONTHDAY=10,11,12,13,14,15", 1997, 2002, "1997: 9/10 9/11 9/12 9/13 9/14 9/15; 1999: 3/10 3/11 3/12 3/13");
                CalRfc("every other year on January, February and March for 10 occurrences", "19970310T090000", "FREQ=YEARLY;INTERVAL=2;COUNT=10;BYMONTH=1,2,3", 1997, 2010, "1997: 3/10; 1999: 1/10 2/10 3/10; 2001: 1/10 2/10 3/10; 2003: 1/10 2/10 3/10");
                CalRfc("every 20th Monday of the year", "19970519T090000", "FREQ=YEARLY;BYDAY=20MO", 1997, 2000, "1997: 5/19; 1998: 5/18; 1999: 5/17");
                CalRfc("every Friday the 13th", "19970902T090000", "FREQ=MONTHLY;BYDAY=FR;BYMONTHDAY=13", 1997, 2001, "1998: 2/13 3/13 11/13; 1999: 8/13; 2000: 10/13", "EXDATE;TZID=America/New_York:19970902T090000");
                CalRfc("the first Saturday that follows the first Sunday of the month", "19970913T090000", "FREQ=MONTHLY;BYDAY=SA;BYMONTHDAY=7,8,9,10,11,12,13", 1997, 1998, "1997: 9/13 10/11 11/8 12/13");
                CalRfc("every 4 years, the first Tuesday after a Monday in November", "19961105T090000", "FREQ=YEARLY;INTERVAL=4;BYMONTH=11;BYDAY=TU;BYMONTHDAY=2,3,4,5,6,7,8", 1996, 2005, "1996: 11/5; 2000: 11/7; 2004: 11/2");
                CalRfc("the third instance into the month of one of Tuesday, Wednesday or Thursday", "19970904T090000", "FREQ=MONTHLY;COUNT=3;BYDAY=TU,WE,TH;BYSETPOS=3", 1997, 1999, "1997: 9/4 10/7 11/6");
                CalRfc("the second-to-last weekday of the month", "19970929T090000", "FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-2", 1997, 1998, "1997: 9/29 10/30 11/27 12/30");
                CalRfc("the days differ because of WKST (MO)", "19970805T090000", "FREQ=WEEKLY;INTERVAL=2;COUNT=4;BYDAY=TU,SU;WKST=MO", 1997, 1998, "1997: 8/5 8/10 8/19 8/24");
                CalRfc("the days differ because of WKST (SU)", "19970805T090000", "FREQ=WEEKLY;INTERVAL=2;COUNT=4;BYDAY=TU,SU;WKST=SU", 1997, 1998, "1997: 8/5 8/17 8/19 8/31");
                CalRfc("an invalid date (30 February) is ignored", "20070115T090000", "FREQ=MONTHLY;BYMONTHDAY=15,30;COUNT=5", 2007, 2008, "2007: 1/15 1/30 2/15 3/15 3/30");
                CalRfc("every Thursday in March", "19970313T090000", "FREQ=YEARLY;BYMONTH=3;BYDAY=TH", 1997, 2000, "1997: 3/13 3/20 3/27; 1998: 3/5 3/12 3/19 3/26; 1999: 3/4 3/11 3/18 3/25");
                CalRfc("every Tuesday, every other month", "19970902T090000", "FREQ=MONTHLY;INTERVAL=2;BYDAY=TU", 1997, 1998, "1997: 9/2 9/9 9/16 9/23 9/30 11/4 11/11 11/18 11/25");
            });

            Run("calendar: addresses and what a failed fetch means", () =>
            {
                Eq(CalendarAddress.Clean("  https://calendar.example.com/x/basic.ics \r\n"), "https://calendar.example.com/x/basic.ics", "spaces and line breaks around the paste are dropped");
                Eq(CalendarAddress.Clean("webcal://p12-caldav.icloud.com/published/2/AbC"), "https://p12-caldav.icloud.com/published/2/AbC", "webcal becomes https");
                Check(CalendarAddress.Clean("http://example.com/a.ics") == null, "plain http is refused");
                Check(CalendarAddress.Clean("ftp://example.com/a.ics") == null && CalendarAddress.Clean("file:///C:/a.ics") == null && CalendarAddress.Clean("C:\\a.ics") == null, "nothing but https");
                Check(CalendarAddress.Clean("https://example.com/a b.ics") == null && CalendarAddress.Clean("see https://example.com/a.ics") == null, "one address, nothing around it");
                Check(CalendarAddress.Clean("https://example.com/" + new string('a', 2000)) == null, "longer than 2000 characters");
                Check(CalendarAddress.Clean("") == null && CalendarAddress.Clean(null) == null && CalendarAddress.Clean("https://") == null, "empty");
                Check(CalendarAddress.Clean("https://example.com/calendar?id=1") != null, "an https address in a form that is not known beforehand is still accepted");
                Check(CalendarAddress.Same("https://Example.com/a.ics", "https://example.com/a.ics") && !CalendarAddress.Same("https://example.com/a.ics", "https://example.com/A.ics"), "the same calendar: the host's capitals do not matter, the path's do");
                foreach (int status in new[] { 401, 403, 404, 410 })
                {
                    Eq(CalendarAddress.Outcome(status, false), CalendarAddResult.Refused, "the server answered " + status + ": refused");
                    Eq(CalendarAddress.Outcome(status, true), CalendarAddResult.Refused, status + " with a page of text is still refused");
                }
                Eq(CalendarAddress.Outcome(0, false), CalendarAddResult.NoAnswer, "no answer at all");
                Eq(CalendarAddress.Outcome(500, false), CalendarAddResult.NoAnswer, "a server error counts as no answer");
                Eq(CalendarAddress.Outcome(200, false), CalendarAddResult.TooBig, "an answer that was not read to its end: too big");
                Eq(CalendarAddress.Outcome(200, true), CalendarAddResult.Ok, "an answer");
                Eq(CalendarWords.Problem(CalendarAddResult.Refused), "The calendar refused this address. Copy the secret address again.", "the message for a refused address");
                foreach (CalendarAddResult r in Enum.GetValues(typeof(CalendarAddResult)))
                    Check(r == CalendarAddResult.Ok ? CalendarWords.Problem(r).Length == 0 : CalendarWords.Problem(r).EndsWith(".", StringComparison.Ordinal), "a sentence for " + r);
                Eq(string.Join(",", new[] { 1, 2, 3, 4, 5, 6, 40 }.Select(n => CalendarAddress.RetryMinutes(n))), "1,2,5,15,30,30,30", "the next try after 1, 2, 5, 15, then every 30 minutes");
            });

            Run("calendar: names", () =>
            {
                Eq(CalendarWords.PickName("School", "Google calendar", new string[0]), "School", "the file's own name");
                Eq(CalendarWords.PickName("", "Google calendar", new string[0]), "Google calendar", "no name: by the chip that was chosen");
                Eq(CalendarWords.PickName("someone@example.com", "Outlook calendar", new string[0]), "Outlook calendar", "an e-mail address is not a name");
                Eq(CalendarWords.PickName(null, null, null), "Calendar", "nothing at all");
                Eq(CalendarWords.PickName("School", "x", new[] { "school" }), "School 2", "a name that is taken");
                Eq(CalendarWords.PickName("School", "x", new[] { "School", "School 2" }), "School 3", "twice");
                Eq(CalendarWords.PickName(new string('n', 90), "x", null).Length, 60, "at most 60 characters");
            });

            Run("calendar: words", () =>
            {
                Eq(CalendarWords.In(TimeSpan.FromSeconds(1)), "in 1 min", "never \"in 0 min\"");
                Eq(CalendarWords.In(TimeSpan.FromSeconds(24 * 60 + 1)), "in 25 min", "minutes round up");
                Eq(CalendarWords.In(TimeSpan.FromMinutes(59)), "in 59 min", "59 minutes");
                Eq(CalendarWords.In(TimeSpan.FromMinutes(60)), "in 1 h", "an hour");
                Eq(CalendarWords.In(TimeSpan.FromMinutes(115)), "in 1 h 55 min", "under two hours the minutes stay");
                Eq(CalendarWords.In(TimeSpan.FromMinutes(120)), "in 2 h", "two hours");
                Eq(CalendarWords.In(TimeSpan.FromMinutes(239)), "in 3 h", "then whole hours, rounded down");
                Eq(CalendarWords.Ago(TimeSpan.FromSeconds(40)), "just now", "under a minute");
                Eq(CalendarWords.Ago(TimeSpan.FromMinutes(5.5)), "5 min ago", "minutes");
                Eq(CalendarWords.Ago(TimeSpan.FromMinutes(150)), "2 h ago", "hours");
                Eq(CalendarWords.Ago(TimeSpan.FromHours(30)), "yesterday", "a day");
                Eq(CalendarWords.Coming(0) + "/" + CalendarWords.Coming(1) + "/" + CalendarWords.Coming(38), "No events coming up/1 event coming up/38 events coming up", "how many are coming up");
                var today = new DateTime(2026, 12, 4);
                Eq(CalendarWords.DayLine(today, today, CalUs), "TODAY · FRI DEC 4", "today, US order");
                Eq(CalendarWords.DayLine(today, today, CalDe), "TODAY · FR 4. DEZ", "today, German order");
                Eq(CalendarWords.DayLine(today.AddDays(1), today, CalUs), "TOMORROW · SAT DEC 5", "tomorrow");
                Eq(CalendarWords.DayLine(today.AddDays(-1), today, CalUs), "YESTERDAY · THU DEC 3", "yesterday");
                Eq(CalendarWords.DayLine(today.AddDays(10), today, CalUs), "MON DEC 14 · IN 10 DAYS", "soon");
                Eq(CalendarWords.DayLine(today.AddDays(-3), today, CalUs), "TUE DEC 1 · 3 DAYS AGO", "a few days ago");
                Eq(CalendarWords.DayLine(today.AddDays(60), today, CalUs), "TUE FEB 2 · IN 60 DAYS", "sixty days is the last with a count");
                Eq(CalendarWords.DayLine(new DateTime(2027, 3, 15), today, CalUs), "MON MAR 15 2027", "far away: the date, with the year when it is another year");
                Eq(CalendarWords.DayLine(new DateTime(2026, 8, 3), today, CalUs), "MON AUG 3", "far back in the same year: the date only");
                Eq(CalendarWords.MonthTitle(today, CalUs), "December 2026", "the month's title");
                Eq(CalendarWords.CellName(today, CalUs), "4 December 2026", "a day's name has no comma");
                Eq(CalendarWords.ShortDate(today.AddDays(10), CalUs), "Mon Dec 14", "a short date");
                Eq(CalendarWords.Time(new DateTime(2026, 12, 4, 9, 0, 0), CalUs), "9:00 AM", "12-hour clock");
                Eq(CalendarWords.Time(new DateTime(2026, 12, 4, 14, 5, 0), CalDe), "14:05", "24-hour clock");
                Check(CalendarWords.TwelveHour(CalUs) && !CalendarWords.TwelveHour(CalDe), "which clock a culture uses");
                Eq(CalendarWords.Cut("Calculus II", 60), "Calculus II", "a short text stays");
                Eq(CalendarWords.Cut(new string('a', 70), 60).Length, 61, "a long one is cut and gets its dots");
                Eq(CalendarWords.Join("a", "", null, "b"), "a · b", "empty parts are left out");
            });

            Run("calendar: the month grid and its dots", () =>
            {
                Eq(CalendarMonth.GridStart(new DateTime(2026, 12, 4), DayOfWeek.Sunday), new DateTime(2026, 11, 29), "December 2026, week from Sunday");
                Eq(CalendarMonth.GridStart(new DateTime(2026, 12, 4), DayOfWeek.Monday), new DateTime(2026, 11, 30), "December 2026, week from Monday");
                Eq(CalendarMonth.GridStart(new DateTime(2026, 2, 14), DayOfWeek.Sunday), new DateTime(2026, 2, 1), "a month that starts on the first day of the week");
                Eq(CalendarMonth.GridStart(new DateTime(2026, 3, 1), DayOfWeek.Monday), new DateTime(2026, 2, 23), "a month that starts on the last day of the week");
                Eq(CalendarMonth.GridStart(new DateTime(1, 1, 1), DayOfWeek.Sunday), new DateTime(1, 1, 1), "the first month there is does not go below the first date");
                DateTime g = new DateTime(2026, 11, 29);
                var events = new List<CalendarEvent>
                {
                    CalTimed("class", new DateTime(2026, 12, 4, 9, 0, 0), new DateTime(2026, 12, 4, 10, 0, 0), CalPacific),
                    CalTimed("party", new DateTime(2026, 12, 5, 22, 0, 0), new DateTime(2026, 12, 6, 1, 0, 0), CalPacific),
                    CalTimed("until midnight", new DateTime(2026, 12, 8, 22, 0, 0), new DateTime(2026, 12, 9, 0, 0, 0), CalPacific),
                    CalWhole("exam days", new DateTime(2026, 12, 14), 3),
                    CalWhole("holiday", new DateTime(2026, 12, 19), 16),
                    CalWhole("a week", new DateTime(2026, 12, 21), 7),
                    CalWhole("before the grid", new DateTime(2026, 11, 20), 3),
                    CalWhole("into the grid", new DateTime(2026, 11, 27), 4),
                };
                bool[] dots = CalendarMonth.Dots(events, g, CalPacific);
                var on = new List<string>();
                for (int i = 0; i < dots.Length; i++) if (dots[i]) on.Add(g.AddDays(i).ToString("M/d", CultureInfo.InvariantCulture));
                Eq(string.Join(" ", on), "11/29 11/30 12/4 12/5 12/6 12/8 12/14 12/15 12/16 12/19 12/21 12/22 12/23 12/24 12/25 12/26 12/27",
                    "a dot under every day that has something; a whole-day event of more than 7 days only under its first; an end at midnight is not the next day");
                Eq(CalendarMonth.Dots(null, g, CalPacific).Count(d => d), 0, "no events, no dots");
                var camp = new List<CalendarEvent> { CalTimed("camp", new DateTime(2026, 12, 1, 14, 0, 0), new DateTime(2026, 12, 10, 11, 0, 0), CalPacific) };
                Eq(CalendarMonth.Dots(camp, g, CalPacific).Count(d => d), 10, "an event with times that runs for ten days has a dot under each of them");
            });

            Run("calendar: a day's list", () =>
            {
                var day = new DateTime(2026, 12, 4);
                var events = new List<CalendarEvent>
                {
                    CalTimed("Physics lab", new DateTime(2026, 12, 4, 11, 30, 0), new DateTime(2026, 12, 4, 13, 0, 0), CalPacific),
                    CalTimed("Calculus II", new DateTime(2026, 12, 4, 9, 0, 0), new DateTime(2026, 12, 4, 10, 30, 0), CalPacific),
                    CalTimed("Breakfast", new DateTime(2026, 12, 4, 7, 0, 0), new DateTime(2026, 12, 4, 7, 30, 0), CalPacific),
                    CalTimed("Study group", new DateTime(2026, 12, 4, 15, 0, 0), new DateTime(2026, 12, 4, 16, 0, 0), CalPacific),
                    CalWhole("Essay due", day, 1),
                    CalWhole("Book fair", day.AddDays(-1), 3),
                    CalTimed("Hackathon", new DateTime(2026, 12, 3, 18, 0, 0), new DateTime(2026, 12, 5, 10, 0, 0), CalPacific),
                    CalTimed("Tomorrow's thing", new DateTime(2026, 12, 5, 9, 0, 0), new DateTime(2026, 12, 5, 10, 0, 0), CalPacific),
                    CalTimed("Reminder", new DateTime(2026, 12, 4, 8, 0, 0), new DateTime(2026, 12, 4, 8, 0, 0), CalPacific),
                };
                var now = new DateTime(2026, 12, 4, 9, 35, 0);
                Eq(CalRows(CalendarMonth.Agenda(events, day, now, CalPacific, CalUs)),
                    "All day Book fair | All day Essay due | All day Hackathon | 9:00 AM Calculus II (now) | 11:30 AM Physics lab (in 1 h 55 min) | 3:00 PM Study group | 7:00 AM Breakfast [over] | 8:00 AM Reminder [over]",
                    "today: whole days by title, then what runs or comes (the running one says now, the next one says when), then what is over");
                Eq(CalRows(CalendarMonth.Agenda(events, day, now, CalPacific, CalDe)),
                    "All day Book fair | All day Essay due | All day Hackathon | 09:00 Calculus II (now) | 11:30 Physics lab (in 1 h 55 min) | 15:00 Study group | 07:00 Breakfast [over] | 08:00 Reminder [over]",
                    "the same with a 24-hour clock");
                Eq(CalRows(CalendarMonth.Agenda(events, day.AddDays(-1), now, CalPacific, CalUs)), "All day Book fair | 6:00 PM Hackathon", "the first day of a long event shows its start; another day has no hints and nothing is \"over\"");
                Eq(CalRows(CalendarMonth.Agenda(events, day.AddDays(1), now, CalPacific, CalUs)), "All day Book fair | to 10:00 AM Hackathon | 9:00 AM Tomorrow's thing", "its last day says until when");
                Eq(CalRows(CalendarMonth.Agenda(events, day.AddDays(1), now.AddDays(1), CalPacific, CalUs)), "All day Book fair | to 10:00 AM Hackathon (now) | 9:00 AM Tomorrow's thing (now)", "and while it still runs on that day it says now");
                Eq(CalendarMonth.Agenda(events, day.AddDays(2), now, CalPacific, CalUs).Count, 0, "a free day");
                Eq(CalendarMonth.Agenda(null, day, now, CalPacific, CalUs).Count, 0, "no events");
                List<AgendaRow> rows = CalendarMonth.Agenda(events, day, now, CalPacific, CalUs);
                Eq(CalendarWords.Range(rows[3], CalUs), "9:00 AM – 10:30 AM", "from when to when");
                Eq(CalendarWords.Range(rows[1], CalUs), "All day", "a whole day");
                Eq(CalendarWords.Range(rows[0], CalUs), "Thu Dec 3 – Sat Dec 5", "several whole days");
                Eq(CalendarWords.Range(rows[2], CalUs), "Thu Dec 3 6:00 PM – Sat Dec 5 10:00 AM", "from one day into another");
                Eq(CalendarWords.Range(rows[7], CalUs), "8:00 AM", "no length");
            });

            Run("calendar: more examples of RFC 5545 (3.8.5.3), with the hour in UTC on both sides of the clock change", () =>
            {
                Func<string, string, int, int, List<CalendarEvent>> rfc = (start, rule, fromYear, toYear) =>
                    CalList(CalFile(CalEvent("UID:rfc2", "SUMMARY:x", "DTSTART;TZID=America/New_York:" + start, "RRULE:" + rule)), fromYear, toYear, CalBerlin);

                List<CalendarEvent> daily = rfc("19970902T090000", "FREQ=DAILY;UNTIL=19971224T000000Z", 1997, 1999);
                Eq(daily.Count, 113, "daily until December 24, 1997: September 2 to December 23");
                Eq(daily[53].StartUtc, CalUtc(1997, 10, 25, 13, 0), "October 25 is the last one at 9:00 EDT (13:00 UTC)");
                Eq(daily[54].StartUtc, CalUtc(1997, 10, 26, 14, 0), "October 26 is the first one at 9:00 EST (14:00 UTC)");
                Eq(daily[112].StartUtc, CalUtc(1997, 12, 23, 14, 0), "December 23 is the last one");

                List<CalendarEvent> other = rfc("19970902T090000", "FREQ=DAILY;INTERVAL=2", 1997, 1998);
                Eq(other.Count, 61, "every other day, forever: 15 in September, 15 in October, 15 in November, 16 in December 1997");
                Eq(CalDays(other.GetRange(24, 12), CalEastern), "1997: 10/20 10/22 10/24 10/26 10/28 10/30 11/1 11/3 11/5 11/7 11/9 11/11", "October 20 to November 11");
                Eq(other[26].StartUtc, CalUtc(1997, 10, 24, 13, 0), "October 24 at 9:00 EDT");
                Eq(other[27].StartUtc, CalUtc(1997, 10, 26, 14, 0), "October 26 at 9:00 EST");
                Eq(other[60].StartUtc, CalUtc(1997, 12, 31, 14, 0), "December 31 is the last one of that year");

                foreach (string rule in new[] { "FREQ=YEARLY;UNTIL=20000131T140000Z;BYMONTH=1;BYDAY=SU,MO,TU,WE,TH,FR,SA", "FREQ=DAILY;UNTIL=20000131T140000Z;BYMONTH=1" })
                {
                    List<CalendarEvent> jan = rfc("19980101T090000", rule, 1998, 2002);
                    Eq(jan.Count, 93, "every day in January, for 3 years (" + rule.Substring(0, 11) + ")");
                    Check(jan.All(e => e.StartUtc.Month == 1 && e.StartUtc.Hour == 14), "all in January at 9:00 EST");
                    Eq(jan.Count == 93 ? jan[0].StartUtc : DateTime.MinValue, CalUtc(1998, 1, 1, 14, 0), "from January 1, 1998");
                    Eq(jan.Count == 93 ? jan[92].StartUtc : DateTime.MinValue, CalUtc(2000, 1, 31, 14, 0), "to January 31, 2000 (the moment of UNTIL itself counts)");
                }

                List<CalendarEvent> weekly = rfc("19970902T090000", "FREQ=WEEKLY;COUNT=10", 1997, 1999);
                Eq(CalDays(weekly, CalEastern), "1997: 9/2 9/9 9/16 9/23 9/30 10/7 10/14 10/21 10/28 11/4", "weekly for 10 occurrences");
                Eq(weekly[7].StartUtc, CalUtc(1997, 10, 21, 13, 0), "October 21 at 9:00 EDT");
                Eq(weekly[8].StartUtc, CalUtc(1997, 10, 28, 14, 0), "October 28 at 9:00 EST");

                Eq(CalDays(rfc("19970902T090000", "FREQ=WEEKLY;UNTIL=19971007T000000Z;WKST=SU;BYDAY=TU,TH", 1997, 1999), CalEastern), "1997: 9/2 9/4 9/9 9/11 9/16 9/18 9/23 9/25 9/30 10/2", "weekly on Tuesday and Thursday for five weeks (UNTIL)");
                Eq(CalDays(rfc("19970902T090000", "FREQ=WEEKLY;COUNT=10;WKST=SU;BYDAY=TU,TH", 1997, 1999), CalEastern), "1997: 9/2 9/4 9/9 9/11 9/16 9/18 9/23 9/25 9/30 10/2", "the same with COUNT");
                Eq(CalDays(rfc("19970902T090000", "FREQ=WEEKLY;INTERVAL=2;COUNT=8;WKST=SU;BYDAY=TU,TH", 1997, 1999), CalEastern), "1997: 9/2 9/4 9/16 9/18 9/30 10/2 10/14 10/16", "every other week on Tuesday and Thursday, for 8 occurrences");
                Eq(CalDays(rfc("19970905T090000", "FREQ=MONTHLY;UNTIL=19971224T000000Z;BYDAY=1FR", 1997, 1999), CalEastern), "1997: 9/5 10/3 11/7 12/5", "monthly on the first Friday until December 24, 1997");
                Eq(CalDays(rfc("19970902T090000", "FREQ=MONTHLY;COUNT=10;BYMONTHDAY=2,15", 1997, 1999), CalEastern), "1997: 9/2 9/15 10/2 10/15 11/2 11/15 12/2 12/15; 1998: 1/2 1/15", "monthly on the 2nd and 15th for 10 occurrences");
                Eq(CalDays(rfc("19970610T090000", "FREQ=YEARLY;COUNT=10;BYMONTH=6,7", 1997, 2010), CalEastern), "1997: 6/10 7/10; 1998: 6/10 7/10; 1999: 6/10 7/10; 2000: 6/10 7/10; 2001: 6/10 7/10", "yearly in June and July for 10 occurrences");
                Eq(CalDays(rfc("19970605T090000", "FREQ=YEARLY;BYDAY=TH;BYMONTH=6,7,8", 1997, 2000), CalEastern),
                    "1997: 6/5 6/12 6/19 6/26 7/3 7/10 7/17 7/24 7/31 8/7 8/14 8/21 8/28; 1998: 6/4 6/11 6/18 6/25 7/2 7/9 7/16 7/23 7/30 8/6 8/13 8/20 8/27; 1999: 6/3 6/10 6/17 6/24 7/1 7/8 7/15 7/22 7/29 8/5 8/12 8/19 8/26",
                    "every Thursday, but only during June, July and August");

                // the RFC's examples this reader does not support give their first occurrence, never a wrong series
                Eq(CalDays(rfc("19970101T090000", "FREQ=YEARLY;INTERVAL=3;COUNT=10;BYYEARDAY=1,100,200", 1997, 2010), CalEastern), "1997: 1/1", "the 1st, 100th and 200th day of the year: first occurrence only");
                Eq(CalDays(rfc("19970512T090000", "FREQ=YEARLY;BYWEEKNO=20;BYDAY=MO", 1997, 2010), CalEastern), "1997: 5/12", "Monday of week number 20: first occurrence only");
                Eq(CalDays(rfc("19970902T090000", "FREQ=HOURLY;INTERVAL=3;UNTIL=19970902T170000Z", 1997, 2010), CalEastern), "1997: 9/2", "every 3 hours: first occurrence only");
                Eq(CalDays(rfc("19970902T090000", "FREQ=MINUTELY;INTERVAL=15;COUNT=6", 1997, 2010), CalEastern), "1997: 9/2", "every 15 minutes: first occurrence only");
                Eq(CalDays(rfc("19970902T090000", "FREQ=DAILY;BYHOUR=9,10,11,12,13,14,15,16;BYMINUTE=0,20,40", 1997, 2010), CalEastern), "1997: 9/2", "every 20 minutes: first occurrence only");

                // other zones: Europe changes on another night, Sydney the other way round, Phoenix never, India is half an hour off
                Func<string, string, string, string> at = (tzid, start, rule) => CalStarts(CalList(CalFile(CalEvent("UID:z", "SUMMARY:z", "DTSTART;TZID=" + tzid + ":" + start, "RRULE:" + rule)), 2026, 2027, CalPacific));
                Eq(at("Europe/Berlin", "20260323T090000", "FREQ=WEEKLY;COUNT=3"), "2026-03-23 08:00, 2026-03-30 07:00, 2026-04-06 07:00", "9:00 in Berlin across 29 March 2026");
                Eq(at("Australia/Sydney", "20260330T090000", "FREQ=WEEKLY;COUNT=2"), "2026-03-29 22:00, 2026-04-05 23:00", "9:00 in Sydney across 5 April 2026");
                Eq(at("America/Phoenix", "20260302T090000", "FREQ=WEEKLY;COUNT=3"), "2026-03-02 16:00, 2026-03-09 16:00, 2026-03-16 16:00", "Phoenix has no summer time");
                Eq(at("Asia/Kolkata", "20260601T090000", "FREQ=DAILY;COUNT=2"), "2026-06-01 03:30, 2026-06-02 03:30", "India is five and a half hours ahead");
                List<CalendarEvent> night = CalList(CalFile(CalEvent("UID:n", "SUMMARY:n", "DTSTART;TZID=America/Los_Angeles:20261031T230000", "DTEND;TZID=America/Los_Angeles:20261101T030000")), 2026, 2027, CalBerlin);
                Eq(night[0].StartUtc, CalUtc(2026, 11, 1, 6, 0), "11 PM on the night the clocks go back");
                Eq(night[0].EndUtc, CalUtc(2026, 11, 1, 11, 0), "to 3 AM: that night it lasts five hours");
            });

            Run("calendar: the month grid for every month and every first day of the week", () =>
            {
                var seen = new HashSet<DayOfWeek>();
                bool ok = true;
                for (int y = 2024; y <= 2031; y++)
                    for (int m = 1; m <= 12; m++)
                        for (int w = 0; w < 7; w++)
                        {
                            var first = new DateTime(y, m, 1);
                            DateTime g = CalendarMonth.GridStart(first.AddDays(10), (DayOfWeek)w);
                            DateTime lastDay = first.AddMonths(1).AddDays(-1);
                            if (g.DayOfWeek != (DayOfWeek)w || g > first || (first - g).TotalDays > 6 || g.AddDays(CalendarMonth.Cells - 1) < lastDay) ok = false;
                            seen.Add(first.DayOfWeek);
                        }
                Check(ok, "the first cell is the first day of the week on or before the 1st, and 42 cells always hold the whole month");
                Eq(seen.Count, 7, "months that start on each of the seven weekdays were among them");
                Eq(CalendarMonth.Cells, 42, "six weeks");
                DateTime aug = CalendarMonth.GridStart(new DateTime(2026, 8, 1), DayOfWeek.Sunday);
                Eq(aug, new DateTime(2026, 7, 26), "August 2026 starts on a Saturday: the first row is nearly all July");
                Eq((int)(new DateTime(2026, 8, 31) - aug).TotalDays / 7, 5, "and the 31st is in the sixth row");
                DateTime feb = CalendarMonth.GridStart(new DateTime(2026, 2, 1), DayOfWeek.Sunday);
                Eq((int)(new DateTime(2026, 2, 28) - feb).TotalDays, 27, "February 2026 fills exactly four rows; the last two are March");
                Eq(CalendarMonth.GridStart(new DateTime(2027, 2, 9), DayOfWeek.Monday), new DateTime(2027, 2, 1), "February 2027 with the week from Monday");
                Eq(CalendarMonth.GridStart(new DateTime(2026, 12, 4), DayOfWeek.Saturday), new DateTime(2026, 11, 28), "a week that starts on Saturday");
            });

            Run("calendar: events at the edges of a day and of the month grid", () =>
            {
                var d4 = new DateTime(2026, 12, 4);
                var noon = new DateTime(2026, 12, 1, 12, 0, 0);
                var events = new List<CalendarEvent>
                {
                    CalTimed("late", new DateTime(2026, 12, 4, 23, 30, 0), new DateTime(2026, 12, 5, 0, 30, 0), CalPacific),
                    CalTimed("to midnight", new DateTime(2026, 12, 3, 20, 0, 0), new DateTime(2026, 12, 5, 0, 0, 0), CalPacific),
                    CalTimed("at midnight", new DateTime(2026, 12, 5, 0, 0, 0), new DateTime(2026, 12, 5, 0, 0, 0), CalPacific),
                    CalWhole("one day", new DateTime(2026, 12, 5), 1),
                };
                Eq(CalRows(CalendarMonth.Agenda(events, d4.AddDays(-1), noon, CalPacific, CalUs)), "8:00 PM to midnight", "the evening it starts");
                Eq(CalRows(CalendarMonth.Agenda(events, d4, noon, CalPacific, CalUs)), "All day to midnight | 11:30 PM late", "a day it covers from end to end; an event that starts at 11:30 PM");
                Eq(CalRows(CalendarMonth.Agenda(events, d4.AddDays(1), noon, CalPacific, CalUs)), "All day one day | to 12:30 AM late | 12:00 AM at midnight",
                    "an event that ended at midnight is not on the next day; one that runs past midnight is, with its end");
                Eq(CalendarMonth.Agenda(events, d4.AddDays(2), noon, CalPacific, CalUs).Count, 0, "a whole day does not reach into the day after");
                DateTime g = new DateTime(2026, 11, 29);
                Func<List<CalendarEvent>, string> dotted = list =>
                {
                    bool[] dots = CalendarMonth.Dots(list, g, CalPacific);
                    var on = new List<string>();
                    for (int i = 0; i < dots.Length; i++) if (dots[i]) on.Add(g.AddDays(i).ToString("M/d", CultureInfo.InvariantCulture));
                    return string.Join(" ", on);
                };
                Eq(dotted(events), "12/3 12/4 12/5", "their dots");
                Eq(dotted(new List<CalendarEvent> { CalWhole("a", new DateTime(2026, 11, 28), 1), CalWhole("b", new DateTime(2026, 11, 29), 1), CalWhole("c", new DateTime(2027, 1, 9), 1), CalWhole("d", new DateTime(2027, 1, 10), 1) }),
                    "11/29 1/9", "the first and the last cell of the grid, and nothing for the days just outside it");
                Eq(dotted(new List<CalendarEvent> { CalWhole("seven", new DateTime(2026, 12, 1), 7), CalWhole("eight", new DateTime(2026, 12, 20), 8) }),
                    "12/1 12/2 12/3 12/4 12/5 12/6 12/7 12/20", "seven whole days get seven dots, eight get one");
                Eq(dotted(new List<CalendarEvent> { CalWhole("long ago", new DateTime(2026, 11, 20), 30) }), "", "a holiday that began before the grid has its dot on a day that is not shown");
                Eq(dotted(new List<CalendarEvent> { CalTimed("across", new DateTime(2026, 11, 27, 9, 0, 0), new DateTime(2026, 11, 30, 9, 0, 0), CalPacific), CalTimed("out", new DateTime(2027, 1, 9, 22, 0, 0), new DateTime(2027, 1, 12, 9, 0, 0), CalPacific) }),
                    "11/29 11/30 1/9", "events that cross the edges of the grid");
            });

            Run("calendar: fuzz by the checker (another seed: nested blocks, huge counts, absurd rules, cut-off files, odd windows)", () =>
            {
                var rnd = new Random(5545);
                string evil = (char)0x202E + "evil" + (char)0 + (char)7;
                string[] blocks = { "VCALENDAR", "VEVENT", "VALARM", "VTIMEZONE", "STANDARD", "DAYLIGHT", "VTODO", "VJOURNAL", "VFREEBUSY", "X-THING", "", "vevent", "VEVENT " };
                string[] keys = { "FREQ", "INTERVAL", "COUNT", "UNTIL", "BYDAY", "BYMONTHDAY", "BYMONTH", "BYSETPOS", "WKST", "BYHOUR", "BYYEARDAY", "BYWEEKNO", "X-A", "" };
                string[] vals = { "DAILY", "WEEKLY", "MONTHLY", "YEARLY", "SECONDLY", "1", "0", "-1", "2", "7", "31", "-31", "53", "-53", "366", "-366", "400", "10000", "999999", "1000000", "2147483647", "2147483648", "99999999999999999999",
                    "MO", "SU", "MO,TU,WE,TH,FR,SA,SU", "1MO", "-1SU", "53MO", "-53FR", "5TH,-5TH", "0MO", "1,2,3,4,5,6,7,8,9,10,11,12", "1,-1", "29,30,31", "-29,-30,-31", "00010101T000000Z", "99991231T235959Z", "20260229", "19000101", "20261301T000000", "", ",", ",,,," };
                string[] times = { "20261204T093000Z", "20261204T093000", "20261204", "20261130T230000", "20270109", "00010101T000000Z", "00010101", "99991231T235959Z", "99991231", "19000101T000000", "16010101T000000", "20240229T000000", "20260308T023000", "20261101T013000", "20261204T250000", "2026", "", "20261204T093000ZZ", "-0261204" };
                string[] zones = { "", ";TZID=America/Los_Angeles", ";TZID=Europe/Berlin", ";TZID=Own", ";TZID=\"Pacific Standard Time\"", ";TZID=Nowhere/Special", ";TZID=", ";TZID=\"", ";VALUE=DATE", ";VALUE=DATE-TIME;TZID=UTC", ";X=\"a:b;c\";TZID=Asia/Kolkata" };
                string[] offsets = { "+0000", "-0800", "+1400", "-1400", "+9999", "+053000", "0100", "+01", "", "+2359", "-0001" };
                string[] lengths = { "PT1H", "P1D", "-P1D", "P99999999W", "P9999999999D", "PT", "P", "P1H", "PT1D", "P1DT", "P3660D", "P1000000D" };
                string[] names = { "UID:", "SUMMARY:", "LOCATION:", "TZID:", "X-WR-CALNAME:", "X-WR-TIMEZONE:", "STATUS:" };
                string[] texts = { "a", "Own", "CANCELLED", "Europe/Berlin", new string('\\', 301), new string('x', 20000), evil, "a@b.c" };
                DateTime[] froms = { CalUtc(2026, 1, 1), DateTime.MinValue, CalUtc(1, 1, 2), CalUtc(9998, 1, 1), CalUtc(2026, 11, 1), CalUtc(1900, 1, 1) };
                DateTime[] tos = { CalUtc(2027, 3, 1), DateTime.MaxValue, CalUtc(1, 3, 1), DateTime.MaxValue, CalUtc(2026, 11, 2), CalUtc(2200, 1, 1) };
                TimeZoneInfo[] locals = { CalPacific, CalBerlin, TimeZoneInfo.Utc, TimeZoneInfo.FindSystemTimeZoneById("India Standard Time"), TimeZoneInfo.FindSystemTimeZoneById("Line Islands Standard Time"), TimeZoneInfo.FindSystemTimeZoneById("Dateline Standard Time") };
                Func<string[], string> pick = a => a[rnd.Next(a.Length)];
                int cases = 0, events = 0;
                double slowest = 0;
                for (int i = 0; i < 2500; i++)
                {
                    var sb = new StringBuilder();
                    int lines = rnd.Next(1, 120);
                    if (rnd.Next(10) > 0) sb.Append("BEGIN:VCALENDAR\r\n");
                    for (int l = 0; l < lines; l++)
                    {
                        switch (rnd.Next(14))
                        {
                            case 0: case 1: sb.Append("BEGIN:").Append(pick(blocks)); break;
                            case 2: case 3: sb.Append("END:").Append(pick(blocks)); break;
                            case 4: case 5: sb.Append("DTSTART").Append(pick(zones)).Append(':').Append(pick(times)); break;
                            case 6: sb.Append(rnd.Next(2) == 0 ? "DTEND" : "RECURRENCE-ID").Append(pick(zones)).Append(':').Append(pick(times)); break;
                            case 7: case 8:
                                sb.Append("RRULE:");
                                int parts = rnd.Next(1, 9);
                                for (int p = 0; p < parts; p++) sb.Append(p == 0 && rnd.Next(4) > 0 ? "FREQ" : pick(keys)).Append('=').Append(pick(vals)).Append(';');
                                break;
                            case 9:
                                sb.Append(rnd.Next(2) == 0 ? "EXDATE" : "RDATE").Append(pick(zones)).Append(':');
                                int n = rnd.Next(4) == 0 ? 3000 : rnd.Next(1, 6);
                                for (int x = 0; x < n; x++) sb.Append(pick(times)).Append(x % 7 == 6 ? "/PT1H," : ",");
                                break;
                            case 10: sb.Append("DURATION:").Append(pick(lengths)); break;
                            case 11: sb.Append(rnd.Next(2) == 0 ? "TZOFFSETFROM:" : "TZOFFSETTO:").Append(pick(offsets)); break;
                            case 12: sb.Append(pick(names)).Append(pick(texts)); break;
                            default:
                                var junk = new byte[rnd.Next(1, 60)];
                                rnd.NextBytes(junk);
                                sb.Append(Encoding.GetEncoding(28591).GetString(junk));
                                break;
                        }
                        sb.Append(rnd.Next(8) == 0 ? "\n" : (rnd.Next(12) == 0 ? "\r\n " : "\r\n"));
                    }
                    string text = sb.ToString();
                    if (rnd.Next(3) == 0) text = text.Substring(0, rnd.Next(text.Length + 1)); // a file cut off anywhere
                    int w = rnd.Next(froms.Length);
                    Stopwatch sw = Stopwatch.StartNew();
                    IcalFile f = IcalReader.Read(text, id => { if (id.Length % 3 == 0) throw new InvalidOperationException(); return id.Length % 3 == 1 ? "India Standard Time" : new string('z', 500); });
                    bool cut;
                    List<CalendarEvent> list = CalendarExpander.Expand(f, "F", froms[w], tos[w], locals[rnd.Next(locals.Length)], out cut);
                    bool[] dots = CalendarMonth.Dots(list, new DateTime(2026, 11, 29), CalPacific);
                    List<AgendaRow> rows = CalendarMonth.Agenda(list, new DateTime(2026, 12, 4), new DateTime(2026, 12, 4, 9, 35, 0), CalPacific, CalUs);
                    foreach (AgendaRow r in rows) CalendarWords.Range(r, CalDe);
                    slowest = Math.Max(slowest, sw.Elapsed.TotalMilliseconds);
                    cases++;
                    events += list.Count;
                    bool sane = dots.Length == CalendarMonth.Cells && f.Events.Count <= IcalReader.MaxEvents && list.Count <= CalendarExpander.MaxTotal && f.Name.Length <= 60;
                    foreach (CalendarEvent e in list)
                        if (e.EndUtc < e.StartUtc || e.Title.Length > 200 || e.Where.Length > 200 || e.Key.Length == 0 || (e.AllDay && e.StartUtc.TimeOfDay != TimeSpan.Zero)) sane = false;
                    if (!sane) Check(false, "the checker's fuzz case " + cases + " gave a list that breaks its own rules");
                }
                Eq(cases, 2500, "2,500 more broken files were read, spread over days and listed");
                Check(events > 1000, "and they were not all empty (" + events + " events came out of them)");
                Check(slowest < 1000, "none took long (the slowest " + slowest.ToString("0", CultureInfo.InvariantCulture) + " ms)");
            });

            Run("calendar: the most expensive files there can be", () =>
            {
                // 20,000 rules that must each be counted through two thousand years and never give a day
                var sb = new StringBuilder("BEGIN:VCALENDAR\r\n");
                for (int i = 0; i < 20000; i++) sb.Append("BEGIN:VEVENT\r\nUID:y").Append(i).Append("\r\nDTSTART:00010101T100000Z\r\nRRULE:FREQ=YEARLY;COUNT=1000000;BYDAY=53MO,-53TU,53WE\r\nEND:VEVENT\r\n");
                IcalFile years = IcalReader.Read(sb.Append("END:VCALENDAR").ToString(), null);
                bool cut;
                Stopwatch sw = Stopwatch.StartNew();
                CalendarExpander.Expand(years, "T", CalUtc(2026, 1, 1), CalUtc(2027, 3, 1), CalPacific, out cut);
                Check(sw.Elapsed.TotalSeconds < 3, "20,000 yearly rules that have to be counted from the year 1 end in bounded time (took " + sw.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms)");
                Check(cut, "and the list says it is cut short");

                // 8 MB of real events: read up to the limit, quickly
                sb = new StringBuilder("BEGIN:VCALENDAR\r\n");
                for (int i = 0; sb.Length < IcalReader.MaxChars + 1000; i++) sb.Append("BEGIN:VEVENT\r\nUID:f").Append(i).Append("\r\nSUMMARY:Lecture\r\nDTSTART;TZID=America/Los_Angeles:20261204T090000\r\nRRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR\r\nEND:VEVENT\r\n");
                sw = Stopwatch.StartNew();
                IcalFile full = IcalReader.Read(sb.ToString(), null);
                List<CalendarEvent> list = CalendarExpander.Expand(full, "T", CalUtc(2026, 10, 1), CalUtc(2028, 1, 1), CalPacific, out cut);
                Check(sw.Elapsed.TotalSeconds < 5, "8 MB of weekly lectures are read and spread out in bounded time (took " + sw.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms)");
                Eq(full.Events.Count, IcalReader.MaxEvents, "20,000 of them are kept");
                Check(cut && list.Count <= CalendarExpander.MaxTotal, "and the list stops at its own limit and says so");

                // one line of 8 MB, 8 MB of line continuations, 8 MB of blocks that open and never close
                foreach (string unit in new[] { "x", "\r\n ", "BEGIN:VEVENT\r\n", "END:VEVENT\r\n", "RRULE:FREQ=DAILY\r\n", "A;\"", ":\r\n" })
                {
                    var big = new StringBuilder("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nDTSTART:20261204T090000Z\r\n");
                    while (big.Length < IcalReader.MaxChars) big.Append(unit);
                    sw = Stopwatch.StartNew();
                    IcalFile f = IcalReader.Read(big.ToString(), null);
                    CalendarExpander.Expand(f, "T", CalUtc(2026, 1, 1), CalUtc(2027, 3, 1), CalPacific);
                    Check(sw.Elapsed.TotalSeconds < 3 && f.Events.Count <= IcalReader.MaxEvents, "8 MB of \"" + unit.Trim() + "\" (took " + sw.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms)");
                }
            });
        }
    }
}
