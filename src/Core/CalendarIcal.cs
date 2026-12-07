using System;
using System.Collections.Generic;
using System.Text;

namespace ForestFocus.Core
{
    /// <summary>A date or a date and time as a calendar file writes it.</summary>
    public sealed class IcalTime
    {
        public DateTime Wall;       // the digits as written
        public bool DateOnly;       // a whole day
        public bool Utc;            // written with a Z
        public string Tzid;         // the zone it names; null = none ("floating": the PC's own time)
    }

    /// <summary>A repeat rule (RRULE), as far as it is supported.</summary>
    public sealed class IcalRule
    {
        public const int Daily = 0, Weekly = 1, Monthly = 2, Yearly = 3;
        public int Freq, Interval = 1;
        public int Count;                   // 0 = no COUNT
        public IcalTime Until;              // null = no UNTIL
        public readonly List<DayOfWeek> ByDay = new List<DayOfWeek>();
        public readonly List<int> ByDayOrd = new List<int>();   // beside ByDay: 1 = first, -1 = last, 0 = every
        public readonly List<int> ByMonthDay = new List<int>(), ByMonth = new List<int>(), BySetPos = new List<int>();
        public DayOfWeek WeekStart = DayOfWeek.Monday;
        public bool Unsupported;            // then the event is shown as its first occurrence only
    }

    /// <summary>One VEVENT block.</summary>
    public sealed class IcalEvent
    {
        public string Uid = "", Summary = "", Location = "";
        public string Url = "", LocationLink = "", DescriptionLink = "";   // URL, and the first link in LOCATION and in DESCRIPTION (EventLink)
        public IcalTime Start, End, RecurrenceId;
        public bool HasDuration;
        public TimeSpan Duration;
        public IcalRule Rule;
        public readonly List<IcalTime> ExDates = new List<IcalTime>(), RDates = new List<IcalTime>();
        public bool Cancelled;
    }

    /// <summary>A calendar file after reading: its events as written, not yet spread over days.</summary>
    public sealed class IcalFile
    {
        public bool IsCalendar;             // it had a BEGIN:VCALENDAR line
        public string Name = "";            // X-WR-CALNAME
        public bool CutShort;               // more text or more events than the limits allow
        public readonly List<IcalEvent> Events = new List<IcalEvent>();
        public TimeZoneInfo FloatingZone;   // X-WR-TIMEZONE: the zone of times that name none (null = the PC's)
        internal readonly Dictionary<string, TimeZoneInfo> Zones = new Dictionary<string, TimeZoneInfo>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The zone a TZID of this file stands for, or null when nobody knows it.</summary>
        public TimeZoneInfo Zone(string tzid)
        {
            TimeZoneInfo tz;
            return tzid != null && Zones.TryGetValue(tzid, out tz) ? tz : null;
        }
    }

    /// <summary>
    /// Reads iCal text (RFC 5545). The text comes from the network and is not trusted: whatever it holds, reading
    /// never throws, never loops without end and never keeps more than the limits below.
    /// </summary>
    public static class IcalReader
    {
        public const int MaxChars = 8 * 1024 * 1024, MaxEvents = 20000;
        private const int MaxLine = 16384, MaxDepth = 32, MaxDates = 2000, MaxZones = 256, MaxList = 64;
        private const double MaxDays = 3660;

        /// <summary><paramref name="ianaToWindows"/>: Windows' own translation of zone names (may be null).</summary>
        public static IcalFile Read(string text, Func<string, string> ianaToWindows)
        {
            var p = new Parser();
            try { p.Run(text ?? ""); } catch (Exception) { }
            try { p.Zones(ianaToWindows); } catch (Exception) { }
            return p.File;
        }

        private sealed class Parser
        {
            public readonly IcalFile File = new IcalFile();
            private readonly List<string> _open = new List<string>();   // the blocks we are inside of
            private readonly List<IcalZoneDef> _defs = new List<IcalZoneDef>();
            private readonly HashSet<string> _tzids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private IcalEvent _ev;
            private IcalZoneDef _zone;
            private IcalObservance _part;
            private int _evDepth, _zoneDepth;
            private string _wrZone;
            private bool _stop;

            public void Run(string text)
            {
                int n = text.Length;
                if (n > MaxChars) { n = MaxChars; File.CutShort = true; }
                int pos = n > 0 && text[0] == (char)0xFEFF ? 1 : 0;
                var sb = new StringBuilder(256);
                while (pos < n && !_stop)
                {
                    // one logical line: a line that starts with a space or a tab continues the one before
                    sb.Length = 0;
                    for (; ; )
                    {
                        int end = pos;
                        while (end < n && text[end] != '\n' && text[end] != '\r') end++;
                        int take = Math.Min(end - pos, MaxLine - sb.Length);
                        if (take > 0) sb.Append(text, pos, take);
                        pos = end;
                        if (pos < n && text[pos] == '\r') pos++;
                        if (pos < n && text[pos] == '\n') pos++;
                        if (pos < n && (text[pos] == ' ' || text[pos] == '\t')) { pos++; continue; }
                        break;
                    }
                    if (sb.Length == 0) continue;
                    string name, pars, value;
                    if (!Split(sb.ToString(), out name, out pars, out value)) continue;
                    try { Line(name, pars, value); } catch (Exception) { }
                }
            }

            /// <summary>NAME[;PARAMETERS]:VALUE. Only the first colon outside quotes splits.</summary>
            private static bool Split(string line, out string name, out string pars, out string value)
            {
                name = pars = value = null;
                int n = line.Length, i = 0;
                while (i < n && line[i] != ';' && line[i] != ':') i++;
                if (i == 0 || i >= n || i > 64) return false;
                name = line.Substring(0, i).Trim().ToUpperInvariant();
                if (line[i] == ':') { pars = ""; value = line.Substring(i + 1); return true; }
                int j = i + 1;
                bool quoted = false;
                for (; j < n; j++)
                {
                    char c = line[j];
                    if (c == '"') quoted = !quoted;
                    else if (c == ':' && !quoted) break;
                }
                if (j >= n) return false;
                pars = line.Substring(i + 1, j - i - 1);
                value = line.Substring(j + 1);
                return true;
            }

            private void Line(string name, string pars, string value)
            {
                if (name == "BEGIN")
                {
                    string what = value.Trim().ToUpperInvariant();
                    if (_open.Count >= MaxDepth) return;
                    _open.Add(what);
                    if (what == "VCALENDAR") File.IsCalendar = true;
                    else if (what == "VEVENT" && _ev == null && _zone == null && (_open.Count == 1 || _open[_open.Count - 2] == "VCALENDAR"))
                    {
                        if (File.Events.Count >= MaxEvents) { File.CutShort = true; _stop = true; }
                        else { _ev = new IcalEvent(); _evDepth = _open.Count; }
                    }
                    else if (what == "VTIMEZONE" && _ev == null && _zone == null) { _zone = new IcalZoneDef(); _zoneDepth = _open.Count; }
                    else if (_zone != null && _part == null && _open.Count == _zoneDepth + 1 && (what == "STANDARD" || what == "DAYLIGHT"))
                        _part = new IcalObservance { Daylight = what == "DAYLIGHT" };
                    return;
                }
                if (name == "END")
                {
                    // closes the nearest open block of that name, and with it whatever was left open inside
                    int at = _open.LastIndexOf(value.Trim().ToUpperInvariant());
                    if (at < 0) return;
                    _open.RemoveRange(at, _open.Count - at);
                    if (_ev != null && _open.Count < _evDepth)
                    {
                        if (_ev.Start != null)
                        {
                            if (_ev.Uid.Length == 0) _ev.Uid = "no-id:" + _ev.Start.Wall.Ticks + ":" + _ev.Summary;
                            File.Events.Add(_ev);
                        }
                        _ev = null;
                    }
                    if (_zone != null)
                    {
                        if (_part != null && _open.Count <= _zoneDepth)
                        {
                            if (_zone.Parts.Count < MaxList) _zone.Parts.Add(_part);
                            _part = null;
                        }
                        if (_open.Count < _zoneDepth)
                        {
                            if (_defs.Count < MaxList && !string.IsNullOrEmpty(_zone.Tzid)) _defs.Add(_zone);
                            _zone = null;
                        }
                    }
                    return;
                }
                if (_ev != null)
                {
                    if (_open.Count == _evDepth) EventLine(_ev, name, pars, value);
                    return;
                }
                if (_zone != null)
                {
                    if (_part != null && _open.Count == _zoneDepth + 1) PartLine(_part, name, value);
                    else if (_open.Count == _zoneDepth && name == "TZID") _zone.Tzid = Cap(value.Trim(), 120);
                    return;
                }
                if (_open.Count == 0 || _open[_open.Count - 1] != "VCALENDAR") return;
                if (name == "X-WR-CALNAME" && File.Name.Length == 0) File.Name = Text(value, 60);
                else if (name == "X-WR-TIMEZONE" && _wrZone == null) _wrZone = Cap(value.Trim(), 120);
            }

            private void EventLine(IcalEvent ev, string name, string pars, string value)
            {
                if (name == "LOCATION") ev.LocationLink = EventLink.FirstIn(value); // from the whole value: Location is cut at 200
                switch (name)
                {
                    case "UID": ev.Uid = Cap(value.Trim(), 255); break;
                    case "SUMMARY": ev.Summary = Text(value, 200); break;
                    case "LOCATION": ev.Location = Text(value, 200); break;
                    case "URL": ev.Url = Cap(value.Trim(), EventLink.Max + 1); break; // one more: a cut link must not pass the check
                    case "DESCRIPTION": if (ev.DescriptionLink.Length == 0) ev.DescriptionLink = EventLink.FirstIn(value); break;
                    case "DTSTART": ev.Start = Time(value, pars); break;
                    case "DTEND": ev.End = Time(value, pars); break;
                    case "RECURRENCE-ID": ev.RecurrenceId = Time(value, pars); break;
                    case "DURATION":
                        TimeSpan d;
                        if (Duration(value, out d)) { ev.HasDuration = true; ev.Duration = d; }
                        break;
                    case "RRULE": if (ev.Rule == null) ev.Rule = ParseRule(value); break;
                    case "EXDATE": Times(ev.ExDates, value, pars); break;
                    case "RDATE": Times(ev.RDates, value, pars); break;
                    case "STATUS": ev.Cancelled = value.Trim().ToUpperInvariant() == "CANCELLED"; break;
                }
            }

            private void PartLine(IcalObservance part, string name, string value)
            {
                TimeSpan off;
                if (name == "DTSTART")
                {
                    IcalTime t = Time(value, "");
                    if (t != null) part.Start = t.Wall;
                }
                else if (name == "TZOFFSETFROM") { if (Offset(value, out off)) { part.HasFrom = true; part.OffsetFrom = off; } }
                else if (name == "TZOFFSETTO") { if (Offset(value, out off)) { part.HasTo = true; part.OffsetTo = off; } }
                else if (name == "RRULE")
                {
                    IcalRule r = ParseRule(value);
                    if (r.Unsupported || r.Freq != IcalRule.Yearly || r.Interval != 1 || r.Until != null || r.Count != 0 || r.ByMonth.Count != 1) return;
                    if (r.ByDay.Count == 1 && r.ByDayOrd[0] != 0 && r.ByMonthDay.Count == 0)
                    {
                        part.Month = r.ByMonth[0]; part.Week = r.ByDayOrd[0]; part.Day = r.ByDay[0]; part.Yearly = true;
                    }
                    else if (r.ByDay.Count == 0 && r.ByMonthDay.Count == 1 && r.ByMonthDay[0] > 0 && r.ByMonthDay[0] <= 28)
                    {
                        part.Month = r.ByMonth[0]; part.MonthDay = r.ByMonthDay[0]; part.Yearly = true;
                    }
                }
            }

            /// <summary>Every zone name the events use gets its zone once, here, after the whole file was read.</summary>
            public void Zones(Func<string, string> ianaToWindows)
            {
                foreach (string tzid in _tzids)
                {
                    TimeZoneInfo tz = IcalZones.Find(tzid, ianaToWindows);
                    if (tz == null)
                        foreach (IcalZoneDef def in _defs)
                            if (string.Equals(def.Tzid, tzid, StringComparison.OrdinalIgnoreCase)) { tz = IcalZones.Custom(def); break; }
                    File.Zones[tzid] = tz;
                }
                if (_wrZone != null) File.FloatingZone = IcalZones.Find(_wrZone, ianaToWindows);
            }

            // ------------------------------------------------------------ values

            private static string Cap(string s, int max) { return s.Length <= max ? s : s.Substring(0, max); }

            /// <summary>A parameter's value (TZID, VALUE), without its quotes; null when it is not there.</summary>
            private static string Param(string pars, string key)
            {
                int n = pars.Length, i = 0;
                while (i < n)
                {
                    int start = i;
                    bool quoted = false;
                    while (i < n && (quoted || pars[i] != ';')) { if (pars[i] == '"') quoted = !quoted; i++; }
                    int eq = pars.IndexOf('=', start, i - start);
                    if (eq > start && string.Equals(pars.Substring(start, eq - start).Trim(), key, StringComparison.OrdinalIgnoreCase))
                        return Cap(pars.Substring(eq + 1, i - eq - 1).Trim().Trim('"').Trim(), 120);
                    i++;
                }
                return null;
            }

            private static int Digits(string v, int at, int len)
            {
                if (at + len > v.Length) return -1;
                int r = 0;
                for (int i = at; i < at + len; i++)
                {
                    char c = v[i];
                    if (c < '0' || c > '9') return -1;
                    r = r * 10 + (c - '0');
                }
                return r;
            }

            /// <summary>20261204, 20261204T093000 or 20261204T093000Z. Null for anything else.</summary>
            private IcalTime Time(string value, string pars)
            {
                string v = value.Trim();
                bool dateOnly = v.Length == 8, utc = false;
                if (!dateOnly && (v.Length < 15 || v.Length > 16 || (v[8] != 'T' && v[8] != 't'))) return null;
                int y = Digits(v, 0, 4), mo = Digits(v, 4, 2), d = Digits(v, 6, 2), h = 0, mi = 0, s = 0;
                if (!dateOnly)
                {
                    h = Digits(v, 9, 2); mi = Digits(v, 11, 2); s = Digits(v, 13, 2);
                    if (v.Length == 16)
                    {
                        if (v[15] != 'Z' && v[15] != 'z') return null;
                        utc = true;
                    }
                }
                if (y < 1 || y > 9999 || mo < 1 || mo > 12 || d < 1 || d > DateTime.DaysInMonth(y, mo) || h < 0 || h > 23 || mi < 0 || mi > 59 || s < 0 || s > 60) return null;
                var t = new IcalTime { Wall = new DateTime(y, mo, d, h, mi, Math.Min(s, 59)), DateOnly = dateOnly, Utc = utc };
                if (!dateOnly && !utc)
                {
                    t.Tzid = Param(pars, "TZID");
                    if (string.IsNullOrEmpty(t.Tzid)) t.Tzid = null;
                    else if (!_tzids.Contains(t.Tzid))
                    {
                        if (_tzids.Count < MaxZones) _tzids.Add(t.Tzid);
                        else t.Tzid = null;
                    }
                }
                return t;
            }

            /// <summary>A comma list of dates or times (EXDATE, RDATE). The PERIOD form (start/end) is left out.</summary>
            private void Times(List<IcalTime> list, string value, string pars)
            {
                int n = value.Length, i = 0;
                while (i < n && list.Count < MaxDates)
                {
                    int comma = value.IndexOf(',', i);
                    if (comma < 0) comma = n;
                    string item = value.Substring(i, comma - i);
                    i = comma + 1;
                    if (item.IndexOf('/') >= 0) continue;
                    IcalTime t = Time(item, pars);
                    if (t != null) list.Add(t);
                }
            }

            /// <summary>P1W, P1DT2H30M, PT45M. A negative length counts as none.</summary>
            private static bool Duration(string value, out TimeSpan d)
            {
                d = TimeSpan.Zero;
                string v = value.Trim().ToUpperInvariant();
                int n = v.Length, i = 0;
                bool neg = false, time = false, any = false;
                if (i < n && (v[i] == '+' || v[i] == '-')) { neg = v[i] == '-'; i++; }
                if (i >= n || v[i] != 'P') return false;
                i++;
                double secs = 0;
                while (i < n)
                {
                    if (v[i] == 'T') { time = true; i++; continue; }
                    int digits = 0;
                    double num = 0;
                    while (i < n && v[i] >= '0' && v[i] <= '9') { num = num * 10 + (v[i] - '0'); i++; if (++digits > 9) return false; }
                    if (digits == 0 || i >= n) return false;
                    char unit = v[i++];
                    if (unit == 'W' && !time) secs += num * 604800;
                    else if (unit == 'D' && !time) secs += num * 86400;
                    else if (unit == 'H' && time) secs += num * 3600;
                    else if (unit == 'M' && time) secs += num * 60;
                    else if (unit == 'S' && time) secs += num;
                    else return false;
                    any = true;
                }
                if (!any) return false;
                d = neg ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Min(secs, MaxDays * 86400));
                return true;
            }

            /// <summary>+0100, -0800, +053000.</summary>
            private static bool Offset(string value, out TimeSpan off)
            {
                off = TimeSpan.Zero;
                string v = value.Trim();
                if ((v.Length != 5 && v.Length != 7) || (v[0] != '+' && v[0] != '-')) return false;
                int h = Digits(v, 1, 2), m = Digits(v, 3, 2);
                if (h < 0 || h > 14 || m < 0 || m > 59) return false;
                off = new TimeSpan(h, m, 0);
                if (v[0] == '-') off = off.Negate();
                return true;
            }

            private static bool Whole(string v, int min, int max, out int result)
            {
                result = 0;
                if (v.Length == 0 || v.Length > 8) return false;
                int i = 0;
                bool neg = false;
                if (v[0] == '+' || v[0] == '-') { neg = v[0] == '-'; i = 1; }
                if (i >= v.Length) return false;
                for (; i < v.Length; i++)
                {
                    if (v[i] < '0' || v[i] > '9') return false;
                    result = result * 10 + (v[i] - '0');
                }
                if (neg) result = -result;
                return result >= min && result <= max;
            }

            private static bool Day(string two, out DayOfWeek day)
            {
                int at = Array.IndexOf(DayNames, two);
                day = at < 0 ? DayOfWeek.Monday : (DayOfWeek)at;
                return at >= 0;
            }
            private static readonly string[] DayNames = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };

            private static bool Numbers(List<int> list, string v, int min, int max)
            {
                foreach (string item in v.Split(','))
                {
                    int x;
                    if (!Whole(item.Trim(), min, max, out x) || x == 0 || list.Count >= MaxList) return false;
                    if (!list.Contains(x)) list.Add(x);
                }
                list.Sort();
                return list.Count > 0;
            }

            /// <summary>An RRULE value. Whatever is not understood marks the rule "Unsupported"; nothing throws.</summary>
            private IcalRule ParseRule(string value)
            {
                var r = new IcalRule();
                bool freq = false;
                string[] parts = Cap(value, 2000).Split(';');
                if (parts.Length > MaxList) { r.Unsupported = true; return r; }
                foreach (string raw in parts)
                {
                    string part = raw.Trim();
                    if (part.Length == 0) continue;
                    int eq = part.IndexOf('=');
                    if (eq <= 0) { r.Unsupported = true; continue; }
                    string k = part.Substring(0, eq).Trim().ToUpperInvariant(), v = part.Substring(eq + 1).Trim().ToUpperInvariant();
                    bool ok = true;
                    switch (k)
                    {
                        case "FREQ":
                            freq = true;
                            if (v == "DAILY") r.Freq = IcalRule.Daily;
                            else if (v == "WEEKLY") r.Freq = IcalRule.Weekly;
                            else if (v == "MONTHLY") r.Freq = IcalRule.Monthly;
                            else if (v == "YEARLY") r.Freq = IcalRule.Yearly;
                            else ok = false;
                            break;
                        case "INTERVAL": ok = Whole(v, 1, 10000, out r.Interval); if (!ok) r.Interval = 1; break;
                        case "COUNT": ok = Whole(v, 1, 1000000, out r.Count); if (!ok) r.Count = 0; break;
                        case "UNTIL": r.Until = Time(v, ""); ok = r.Until != null; break;
                        case "WKST": ok = Day(v, out r.WeekStart); break;
                        case "BYMONTH": ok = Numbers(r.ByMonth, v, 1, 12); break;
                        case "BYMONTHDAY": ok = Numbers(r.ByMonthDay, v, -31, 31); break;
                        case "BYSETPOS": ok = Numbers(r.BySetPos, v, -366, 366); break;
                        case "BYDAY":
                            foreach (string item in v.Split(','))
                            {
                                string t = item.Trim();
                                DayOfWeek day;
                                int ord = 0;
                                if (t.Length < 2 || r.ByDay.Count >= MaxList || !Day(t.Substring(t.Length - 2), out day)) { ok = false; break; }
                                if (t.Length > 2 && (!Whole(t.Substring(0, t.Length - 2), -53, 53, out ord) || ord == 0)) { ok = false; break; }
                                r.ByDay.Add(day);
                                r.ByDayOrd.Add(ord);
                            }
                            break;
                        default: ok = k.StartsWith("X-", StringComparison.Ordinal); break; // BYHOUR, BYYEARDAY, BYWEEKNO ...: not supported
                    }
                    if (!ok) r.Unsupported = true;
                }
                if (!freq) r.Unsupported = true;
                if (r.Freq != IcalRule.Monthly && r.Freq != IcalRule.Yearly)
                    foreach (int ord in r.ByDayOrd) if (ord != 0) r.Unsupported = true; // "2nd Monday" needs a month or a year
                return r;
            }

            /// <summary>A text value (SUMMARY, LOCATION): escapes undone, one line, no control characters, capped.</summary>
            private static string Text(string value, int max)
            {
                var sb = new StringBuilder(Math.Min(value.Length, max));
                bool space = false;
                for (int i = 0; i < value.Length && sb.Length < max; i++)
                {
                    char c = value[i];
                    if (c == '\\' && i + 1 < value.Length)
                    {
                        c = value[++i];
                        if (c == 'n' || c == 'N') c = ' ';
                    }
                    else if (c == '\r' || c == '\n' || c == '\t') c = ' ';
                    if (c != ' ' && (char.IsControl(c) || (c >= (char)0x202A && c <= (char)0x202E) || (c >= (char)0x2066 && c <= (char)0x2069))) continue;
                    if (c == ' ')
                    {
                        if (space || sb.Length == 0) continue;
                        space = true;
                    }
                    else space = false;
                    sb.Append(c);
                }
                if (sb.Length > 0 && char.IsHighSurrogate(sb[sb.Length - 1])) sb.Length--;
                return sb.ToString().Trim();
            }
        }
    }
}
