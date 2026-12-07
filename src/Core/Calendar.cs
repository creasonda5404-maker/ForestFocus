using System;
using System.Runtime.Serialization;

namespace ForestFocus.Core
{
    /// <summary>One calendar you connected: a name and its secret address.</summary>
    [DataContract]
    public sealed class CalendarFeed
    {
        [DataMember] public string Name;    // shown in the list of calendars
        [DataMember] public string Secret;  // the address, protected by Windows for this user (never the plain address)
        [DataMember] public bool Hidden;    // still connected, but its events are not shown (the eye on the Calendars page)
    }

    /// <summary>How an attempt to connect a calendar ended.</summary>
    public enum CalendarAddResult
    {
        Ok,
        NothingCopied,      // the clipboard holds no text
        NotAnAddress,       // not https, or too long
        NoAnswer,           // no internet, a time-out, a server error
        Refused,            // the server answered 401, 403, 404 or 410
        NotACalendar,       // an answer came, but it is not an iCal file
        TooBig,
        AlreadyConnected,
        Full,               // eight calendars already
        ClipboardBusy,      // another program held the clipboard
    }

    /// <summary>Recognising and checking a calendar's (secret) address, before anything is fetched.</summary>
    public static class CalendarAddress
    {
        public const int MaxLength = 2000;
        public const int MaxCalendars = 8;

        /// <summary>
        /// True for a single web address that looks like a calendar feed: webcal://..., or https://... whose path
        /// ends in .ics or holds one of the usual feed folders. Used to keep such an address out of the list of
        /// copied texts, and to offer "use the address you copied".
        /// </summary>
        public static bool LooksLikeOne(string text)
        {
            if (text == null) return false;
            string s = text.Trim();
            if (s.Length < 12 || s.Length > MaxLength) return false;
            foreach (char c in s) if (char.IsWhiteSpace(c) || char.IsControl(c)) return false;
            string low = s.ToLowerInvariant();
            if (low.StartsWith("webcal://", StringComparison.Ordinal)) return true;
            if (!low.StartsWith("https://", StringComparison.Ordinal)) return false;
            int q = low.IndexOfAny(new[] { '?', '#' });
            string path = q < 0 ? low : low.Substring(0, q);
            return path.EndsWith(".ics", StringComparison.Ordinal)
                || path.Contains("/ical/") || path.Contains("/calendar/ical")
                || path.Contains("/feeds/calendars/") || path.Contains("caldav.icloud.com/published/");
        }

        /// <summary>
        /// What was pasted, as the address that is fetched: spaces and line breaks around it are dropped and
        /// webcal:// becomes https://. Null when it is not one https address (or longer than 2000 characters).
        /// </summary>
        public static string Clean(string text)
        {
            if (text == null) return null;
            string s = text.Trim();
            if (s.Length < 12 || s.Length > MaxLength) return null;
            foreach (char c in s) if (char.IsWhiteSpace(c) || char.IsControl(c)) return null;
            if (s.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) s = "https://" + s.Substring(9);
            if (!s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return null;
            Uri u;
            if (!Uri.TryCreate(s, UriKind.Absolute, out u) || u.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(u.Host)) return null;
            return s;
        }

        /// <summary>True when two cleaned addresses are the same calendar (the host's capitals do not matter).</summary>
        public static bool Same(string a, string b)
        {
            if (a == null || b == null) return false;
            if (string.Equals(a, b, StringComparison.Ordinal)) return true;
            Uri ua, ub;
            if (!Uri.TryCreate(a, UriKind.Absolute, out ua) || !Uri.TryCreate(b, UriKind.Absolute, out ub)) return false;
            return string.Equals(ua.AbsoluteUri, ub.AbsoluteUri, StringComparison.Ordinal);
        }

        /// <summary>
        /// What a fetch that brought no usable file means. <paramref name="status"/> is the server's answer (0 = none),
        /// <paramref name="gotBytes"/> whether a body arrived within the size limit.
        /// </summary>
        public static CalendarAddResult Outcome(int status, bool gotBytes)
        {
            if (status == 401 || status == 403 || status == 404 || status == 410) return CalendarAddResult.Refused;
            if (gotBytes) return CalendarAddResult.Ok;
            return status == 200 ? CalendarAddResult.TooBig : CalendarAddResult.NoAnswer;
        }

        /// <summary>Minutes until the next try after the n-th failed fetch in a row: 1, 2, 5, 15, then every 30.</summary>
        public static int RetryMinutes(int failures)
        {
            if (failures <= 1) return 1;
            if (failures == 2) return 2;
            if (failures == 3) return 5;
            return failures == 4 ? 15 : 30;
        }
    }

    /// <summary>One thing in a calendar, as the rest of the app sees it.</summary>
    public sealed class CalendarEvent
    {
        public DateTime StartUtc, EndUtc;
        public bool AllDay;                 // then StartUtc / EndUtc hold the LOCAL calendar days (time of day 00:00)
        public string Title = "";
        public string Where = "";
        public string Calendar = "";        // the name of the calendar it came from
        public string Link = "";            // an http(s) link the event carries (checked by EventLink), or ""
        /// <summary>
        /// The same text for the same occurrence after every fetch, also when its time or title was changed: the
        /// calendar's name, the event's own id and, for a repeating event, the occurrence's original start.
        /// </summary>
        public string Key = "";
    }
}
