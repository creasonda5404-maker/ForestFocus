using System;
using System.Collections.Generic;

namespace ForestFocus.Core
{
    /// <summary>One STANDARD or DAYLIGHT part of a VTIMEZONE block, as far as it is understood.</summary>
    public sealed class IcalObservance
    {
        public bool Daylight;
        public DateTime Start;              // DTSTART: its time of day is when the change happens
        public bool HasFrom, HasTo;
        public TimeSpan OffsetFrom, OffsetTo;
        public bool Yearly;                 // repeats every year on Month / Week / Day (or MonthDay)
        public int Month, Week, MonthDay;
        public DayOfWeek Day;
    }

    /// <summary>A VTIMEZONE block: a zone the file describes itself.</summary>
    public sealed class IcalZoneDef
    {
        public string Tzid;
        public readonly List<IcalObservance> Parts = new List<IcalObservance>();
    }

    /// <summary>
    /// Time zones for calendar files. Windows knows its own names ("Pacific Standard Time"); Google sends IANA names
    /// ("America/Los_Angeles"); Outlook sends Windows names or describes the zone in the file.
    /// </summary>
    public static class IcalZones
    {
        // The usual IANA names and the Windows zone each belongs to. Rarer ones are asked from Windows itself.
        private static readonly string[] Table =
        {
            "America/Los_Angeles", "Pacific Standard Time", "America/Vancouver", "Pacific Standard Time", "America/Tijuana", "Pacific Standard Time (Mexico)",
            "America/Denver", "Mountain Standard Time", "America/Edmonton", "Mountain Standard Time", "America/Boise", "Mountain Standard Time",
            "America/Phoenix", "US Mountain Standard Time", "America/Chicago", "Central Standard Time", "America/Winnipeg", "Central Standard Time",
            "America/Mexico_City", "Central Standard Time (Mexico)", "America/New_York", "Eastern Standard Time", "America/Toronto", "Eastern Standard Time",
            "America/Detroit", "Eastern Standard Time", "America/Indiana/Indianapolis", "US Eastern Standard Time", "America/Halifax", "Atlantic Standard Time",
            "America/St_Johns", "Newfoundland Standard Time", "America/Anchorage", "Alaskan Standard Time", "Pacific/Honolulu", "Hawaiian Standard Time",
            "America/Bogota", "SA Pacific Standard Time", "America/Lima", "SA Pacific Standard Time", "America/Caracas", "Venezuela Standard Time",
            "America/Santiago", "Pacific SA Standard Time", "America/Sao_Paulo", "E. South America Standard Time",
            "America/Argentina/Buenos_Aires", "Argentina Standard Time", "America/Buenos_Aires", "Argentina Standard Time",
            "Europe/London", "GMT Standard Time", "Europe/Dublin", "GMT Standard Time", "Europe/Lisbon", "GMT Standard Time",
            "Atlantic/Reykjavik", "Greenwich Standard Time", "Europe/Berlin", "W. Europe Standard Time", "Europe/Amsterdam", "W. Europe Standard Time",
            "Europe/Rome", "W. Europe Standard Time", "Europe/Vienna", "W. Europe Standard Time", "Europe/Zurich", "W. Europe Standard Time",
            "Europe/Stockholm", "W. Europe Standard Time", "Europe/Oslo", "W. Europe Standard Time", "Europe/Paris", "Romance Standard Time",
            "Europe/Madrid", "Romance Standard Time", "Europe/Brussels", "Romance Standard Time", "Europe/Copenhagen", "Romance Standard Time",
            "Europe/Warsaw", "Central European Standard Time", "Europe/Prague", "Central Europe Standard Time", "Europe/Budapest", "Central Europe Standard Time",
            "Europe/Belgrade", "Central Europe Standard Time", "Europe/Athens", "GTB Standard Time", "Europe/Bucharest", "GTB Standard Time",
            "Europe/Helsinki", "FLE Standard Time", "Europe/Kiev", "FLE Standard Time", "Europe/Kyiv", "FLE Standard Time", "Europe/Sofia", "FLE Standard Time",
            "Europe/Istanbul", "Turkey Standard Time", "Europe/Moscow", "Russian Standard Time", "Asia/Jerusalem", "Israel Standard Time",
            "Africa/Cairo", "Egypt Standard Time", "Africa/Johannesburg", "South Africa Standard Time", "Africa/Lagos", "W. Central Africa Standard Time",
            "Africa/Nairobi", "E. Africa Standard Time", "Asia/Riyadh", "Arab Standard Time", "Asia/Dubai", "Arabian Standard Time",
            "Asia/Tehran", "Iran Standard Time", "Asia/Karachi", "Pakistan Standard Time", "Asia/Kolkata", "India Standard Time", "Asia/Calcutta", "India Standard Time",
            "Asia/Dhaka", "Bangladesh Standard Time", "Asia/Bangkok", "SE Asia Standard Time", "Asia/Jakarta", "SE Asia Standard Time",
            "Asia/Ho_Chi_Minh", "SE Asia Standard Time", "Asia/Saigon", "SE Asia Standard Time", "Asia/Shanghai", "China Standard Time",
            "Asia/Hong_Kong", "China Standard Time", "Asia/Singapore", "Singapore Standard Time", "Asia/Kuala_Lumpur", "Singapore Standard Time",
            "Asia/Manila", "Singapore Standard Time", "Asia/Taipei", "Taipei Standard Time", "Asia/Seoul", "Korea Standard Time", "Asia/Tokyo", "Tokyo Standard Time",
            "Australia/Perth", "W. Australia Standard Time", "Australia/Adelaide", "Cen. Australia Standard Time", "Australia/Brisbane", "E. Australia Standard Time",
            "Australia/Sydney", "AUS Eastern Standard Time", "Australia/Melbourne", "AUS Eastern Standard Time", "Pacific/Auckland", "New Zealand Standard Time",
        };

        private static readonly string[] Areas = { "America/", "Europe/", "Asia/", "Africa/", "Australia/", "Pacific/", "Atlantic/", "Indian/", "Antarctica/", "Etc/" };

        /// <summary>The Windows name for an IANA name from the built-in table, or null.</summary>
        public static string FromTable(string iana)
        {
            if (iana == null) return null;
            for (int i = 0; i + 1 < Table.Length; i += 2)
                if (string.Equals(Table[i], iana, StringComparison.OrdinalIgnoreCase)) return Table[i + 1];
            return null;
        }

        private static TimeZoneInfo Sys(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 120) return null;
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// The zone a TZID names: a Windows name as it is, or an IANA name through the table and then through
        /// <paramref name="ianaToWindows"/> (Windows' own translation; may be null). Null = not known.
        /// </summary>
        public static TimeZoneInfo Find(string tzid, Func<string, string> ianaToWindows)
        {
            if (tzid == null) return null;
            string id = tzid.Trim();
            if (id.Length == 0 || id.Length > 120) return null;
            TimeZoneInfo tz = Sys(id);
            if (tz != null) return tz;
            string up = id.ToUpperInvariant();
            if (up == "UTC" || up == "GMT" || up == "Z" || up == "ETC/UTC" || up == "ETC/GMT") return TimeZoneInfo.Utc;
            // some programs put their own folder in front: "/mozilla.org/20050126_1/Europe/Berlin"
            foreach (string area in Areas)
            {
                int at = id.IndexOf(area, StringComparison.OrdinalIgnoreCase);
                if (at > 0) { id = id.Substring(at); break; }
            }
            tz = Sys(FromTable(id));
            if (tz != null) return tz;
            if (ianaToWindows == null) return null;
            string win = null;
            try { win = ianaToWindows(id); } catch (Exception) { }
            return Sys(win);
        }

        /// <summary>
        /// A wall-clock time in a zone, as UTC. A time that does not exist (the hour skipped in spring) moves forward
        /// by the gap; one that exists twice (autumn) is read as standard time. Never throws.
        /// </summary>
        public static DateTime ToUtc(DateTime wall, TimeZoneInfo tz)
        {
            DateTime w = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
            if (tz == null) tz = TimeZoneInfo.Utc;
            try
            {
                for (int i = 0; i < 6 && tz.IsInvalidTime(w); i++) w = w.AddMinutes(i == 0 ? Gap(tz, w) : 30);
                return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(w, tz), DateTimeKind.Utc);
            }
            catch (Exception)
            {
                try { return DateTime.SpecifyKind(w - tz.BaseUtcOffset, DateTimeKind.Utc); }
                catch (Exception) { return DateTime.SpecifyKind(w, DateTimeKind.Utc); }
            }
        }

        private static double Gap(TimeZoneInfo tz, DateTime wall)
        {
            foreach (TimeZoneInfo.AdjustmentRule r in tz.GetAdjustmentRules())
            {
                if (wall.Date < r.DateStart || wall.Date > r.DateEnd) continue;
                double m = Math.Abs(r.DaylightDelta.TotalMinutes);
                if (m >= 1) return m;
            }
            return 60;
        }

        /// <summary>A UTC moment as wall-clock time in a zone. Never throws.</summary>
        public static DateTime FromUtc(DateTime utc, TimeZoneInfo tz)
        {
            DateTime u = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
            if (tz == null) return DateTime.SpecifyKind(u, DateTimeKind.Unspecified);
            try { return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(u, tz), DateTimeKind.Unspecified); }
            catch (Exception)
            {
                try { return DateTime.SpecifyKind(u + tz.BaseUtcOffset, DateTimeKind.Unspecified); }
                catch (Exception) { return DateTime.SpecifyKind(u, DateTimeKind.Unspecified); }
            }
        }

        /// <summary>
        /// A zone built from a file's own VTIMEZONE block (best effort): the newest standard offset, and the newest
        /// yearly daylight rule when there is one. Null when the block says too little.
        /// </summary>
        public static TimeZoneInfo Custom(IcalZoneDef def)
        {
            if (def == null || string.IsNullOrEmpty(def.Tzid)) return null;
            try
            {
                IcalObservance std = null, dst = null;
                foreach (IcalObservance o in def.Parts)
                {
                    if (!o.HasTo) continue;
                    if (o.Daylight) { if (dst == null || o.Start > dst.Start) dst = o; }
                    else if (std == null || o.Start > std.Start) std = o;
                }
                if (std == null && dst == null) return null;
                TimeSpan baseOffset = Minutes(std != null ? std.OffsetTo : (dst.HasFrom ? dst.OffsetFrom : dst.OffsetTo));
                if (Math.Abs(baseOffset.TotalHours) > 14) return null;
                string id = def.Tzid.Length > 60 ? def.Tzid.Substring(0, 60) : def.Tzid;
                if (std != null && dst != null && std.Yearly && dst.Yearly)
                {
                    TimeSpan delta = Minutes(dst.OffsetTo) - baseOffset;
                    if (delta != TimeSpan.Zero && Math.Abs(delta.TotalHours) <= 14)
                    {
                        TimeZoneInfo.TransitionTime on = Transition(dst), off = Transition(std);
                        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, delta, on, off);
                        return TimeZoneInfo.CreateCustomTimeZone(id, baseOffset, id, id, id, new[] { rule });
                    }
                }
                return TimeZoneInfo.CreateCustomTimeZone(id, baseOffset, id, id);
            }
            catch (Exception) { return null; }
        }

        private static TimeSpan Minutes(TimeSpan t) { return TimeSpan.FromMinutes(Math.Round(t.TotalMinutes)); }

        private static TimeZoneInfo.TransitionTime Transition(IcalObservance o)
        {
            var time = new DateTime(1, 1, 1, o.Start.Hour, o.Start.Minute, 0);
            if (o.MonthDay > 0) return TimeZoneInfo.TransitionTime.CreateFixedDateRule(time, o.Month, o.MonthDay);
            int week = o.Week < 0 || o.Week > 4 ? 5 : o.Week; // "last" is week 5 for Windows
            return TimeZoneInfo.TransitionTime.CreateFloatingDateRule(time, o.Month, week, o.Day);
        }
    }
}
