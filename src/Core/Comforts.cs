using System;
using System.Globalization;

namespace ForestFocus.Core
{
    /// <summary>Why the open dashboard would fold right now.</summary>
    public enum FoldWhy
    {
        OutsideClick,   // a click somewhere else on the screen
        AutoCollapse,   // the mouse has been away for a while ("Auto-collapse")
        Game,           // a game opened
        EyeBreak,       // the eye-break card comes in front (the dashboard comes back after it)
        Owner,          // the fold button in the header, or anything else that folds on purpose
    }

    /// <summary>The pin in the dashboard's header: while it is on, only the owner and a game fold the dashboard.</summary>
    public static class DashPin
    {
        /// <summary>May the dashboard fold for this reason?</summary>
        public static bool MayFold(bool pinned, FoldWhy why)
        {
            return !pinned || (why != FoldWhy.OutsideClick && why != FoldWhy.AutoCollapse);
        }

        /// <summary>Is it still pinned afterwards? An eye break keeps the pin; the owner folding it or a game lets go.</summary>
        public static bool PinnedAfter(bool pinned, FoldWhy why)
        {
            return pinned && (why == FoldWhy.OutsideClick || why == FoldWhy.AutoCollapse || why == FoldWhy.EyeBreak);
        }

        /// <summary>
        /// Does a game let go of the pin now? Only while the game is really in front (a full-screen window): a game
        /// counts as open for half a minute after it left the front, and a dashboard pinned in that half minute (the
        /// owner tabbed out to change the music) must stay.
        /// </summary>
        public static bool GameLetsGo(bool pinned, bool gameOpen, bool fullscreenInFront)
        {
            return pinned && gameOpen && fullscreenInFront;
        }
    }

    /// <summary>
    /// The thin line at the bottom of a card that runs out with the card's time. It stands still while the mouse is
    /// on the card, and the card's time waits with it. A card that stays until it is answered has no line.
    /// </summary>
    public sealed class CardClock
    {
        private readonly DateTime _startUtc;
        private readonly double _seconds;
        private DateTime _pausedSinceUtc = DateTime.MinValue;
        private TimeSpan _paused = TimeSpan.Zero;

        public CardClock(DateTime startUtc, double seconds)
        {
            _startUtc = startUtc;
            _seconds = seconds;
        }

        /// <summary>Only a card with a time of its own gets a line (not one that stays, not one without a time).</summary>
        public bool HasLine { get { return Shows(_seconds); } }

        public static bool Shows(double seconds) { return seconds > 0 && seconds <= 3600 && !double.IsNaN(seconds); }

        public bool Paused { get { return _pausedSinceUtc != DateTime.MinValue; } }

        /// <summary>The mouse came onto the card.</summary>
        public void Pause(DateTime nowUtc)
        {
            if (Paused) return;
            _pausedSinceUtc = nowUtc < _startUtc ? _startUtc : nowUtc;
        }

        /// <summary>The mouse left the card.</summary>
        public void Resume(DateTime nowUtc)
        {
            if (!Paused) return;
            if (nowUtc > _pausedSinceUtc) _paused += nowUtc - _pausedSinceUtc; // a clock set back adds nothing
            _pausedSinceUtc = DateTime.MinValue;
        }

        /// <summary>When the card's time is over: its own time plus every moment the mouse held it.</summary>
        public DateTime EndUtc { get { return _startUtc.AddSeconds(HasLine ? _seconds : 0) + _paused; } }

        /// <summary>How much of the line is left: 1 at the start, 0 at the end. Held while paused; never outside 0..1.</summary>
        public double Fraction(DateTime nowUtc)
        {
            if (!HasLine) return 0;
            DateTime at = Paused ? _pausedSinceUtc : nowUtc;
            double gone = (at - _startUtc - _paused).TotalSeconds;
            if (double.IsNaN(gone) || gone <= 0) return 1;
            return Math.Max(0, Math.Min(1, 1 - gone / _seconds));
        }

        /// <summary>Seconds of line still to run.</summary>
        public double SecondsLeft(DateTime nowUtc) { return Fraction(nowUtc) * (HasLine ? _seconds : 0); }
    }

    /// <summary>
    /// "Back after a crash": Windows starts the app again after a crash or a hang, but never twice in ten minutes.
    /// The registration (RegisterApplicationRestart) is made when this says so; the stored value is the moment of
    /// the last start that Windows made.
    /// </summary>
    public static class Comeback
    {
        /// <summary>What Windows adds after the program's path when it starts it again.</summary>
        public const string CommandLine = "--startup --restarted";
        /// <summary>RESTART_NO_PATCH (4) | RESTART_NO_REBOOT (8): never after an update or a restart of Windows.</summary>
        public const int Flags = 4 | 8;
        /// <summary>RESTART_MAX_CMD_LINE in winbase.h.</summary>
        public const int MaxCommandLine = 1024;
        public const string FileName = "restart.txt";
        public static readonly TimeSpan Gap = TimeSpan.FromMinutes(10);

        /// <summary>The command line fits the documented limit (characters, with the terminating zero).</summary>
        public static bool Fits(string commandLine) { return commandLine != null && commandLine.Length > 0 && commandLine.Length + 1 <= MaxCommandLine; }

        /// <summary>The stored form of a moment (UTC ticks).</summary>
        public static string Stamp(DateTime utc) { return utc.Ticks.ToString(CultureInfo.InvariantCulture); }

        /// <summary>The stored moment, or null when there is none or it is damaged.</summary>
        public static DateTime? Read(string stored)
        {
            long ticks;
            if (string.IsNullOrEmpty(stored) || !long.TryParse(stored.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out ticks)) return null;
            if (ticks <= 0 || ticks > DateTime.MaxValue.Ticks) return null;
            return new DateTime(ticks, DateTimeKind.Utc);
        }

        /// <summary>
        /// How long to wait before registering. A start that Windows made waits the full ten minutes (so a second
        /// crash inside them stays closed); any other start waits out what is left of the ten minutes after the last
        /// one. A stored moment in the future (the clock was set back) counts as "just now".
        /// </summary>
        public static TimeSpan Wait(DateTime nowUtc, string stored, bool thisIsARestart)
        {
            if (thisIsARestart) return Gap;
            DateTime? last = Read(stored);
            if (!last.HasValue) return TimeSpan.Zero;
            if (last.Value > nowUtc) return Gap;
            TimeSpan left = last.Value + Gap - nowUtc;
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    /// <summary>The gear in the Music, Calendar and Tools tabs: which section of Settings it opens (its gold title), or null.</summary>
    public static class GearTarget
    {
        public static string Section(string tab, string toolsView)
        {
            if (tab == "Music") return "MUSIC";
            if (tab == "Calendar") return "TIMER & REMINDERS";
            if (tab != "Tools") return null;
            switch (toolsView)
            {
                case "PC": return "PC";
                case "Mixer": return "MICROPHONE";
                case "Clipboard":
                case "Notes": return "CLIPBOARD & NOTES";
                case "Calendar": return "TIMER & REMINDERS";
                default: return null;
            }
        }

        /// <summary>The gear's tooltip: "Music settings", "Clipboard & notes settings".</summary>
        public static string Tip(string section)
        {
            if (string.IsNullOrEmpty(section)) return null;
            if (section == "PC") return "PC settings";
            return section.Substring(0, 1) + section.Substring(1).ToLowerInvariant() + " settings";
        }
    }

    /// <summary>"Remind me" in Notes: the words of the line the cursor is in, ready to be a reminder's text.</summary>
    public static class NoteLine
    {
        /// <summary>The line around a cursor position, without a list mark in front ("- ", "* ", "[ ] ") and cut to a reminder's 80 letters. "" when it has no words.</summary>
        public static string At(string text, int caret)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int at = Math.Max(0, Math.Min(caret, text.Length));
            int start = at > 0 ? text.LastIndexOf('\n', at - 1) + 1 : 0;
            int end = text.IndexOf('\n', at);
            if (end < 0) end = text.Length;
            string line = text.Substring(start, end - start).Trim();
            line = Unmark(line);
            return ReminderPlan.CleanText(line);
        }

        private static string Unmark(string line)
        {
            string[] marks = { "[ ]", "[x]", "[X]", "-", "*", "\u2022", "+" };
            foreach (string m in marks)
                if (line.StartsWith(m, StringComparison.Ordinal) && (line.Length == m.Length || line[m.Length] == ' '))
                    return line.Substring(m.Length).Trim();
            return line;
        }
    }

    /// <summary>A connected calendar can be hidden: it stays connected, but its events are not handed out (CalendarService).</summary>
    public static class CalendarShow
    {
        public static bool Hides(CalendarFeed feed) { return feed != null && feed.Hidden; }
    }

    /// <summary>
    /// The link of a calendar event. It comes from a file on the internet: only http and https, only with a
    /// host, no name or password in front of the host, nothing invisible, nothing that is not one plain address.
    /// </summary>
    public static class EventLink
    {
        public const int Max = 2000;

        /// <summary>The link an event carries: its URL, else the first link of its place, else the first link of its description.</summary>
        public static string Pick(string url, string locationLink, string descriptionLink)
        {
            foreach (string c in new[] { (url ?? "").Trim(), (locationLink ?? "").Trim(), (descriptionLink ?? "").Trim() })
                if (Check(c)) return c;
            return "";
        }

        /// <summary>
        /// The first http or https link in a text as it stands in a calendar file: "\," and "\;" are a comma and a
        /// semicolon of the link, any other backslash ("\n") ends it. A link longer than Max is no link (never a cut one).
        /// </summary>
        public static string FirstIn(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int a = IndexOfLink(text);
            if (a < 0) return "";
            var sb = new System.Text.StringBuilder();
            for (int b = a; b < text.Length && sb.Length <= Max; b++)
            {
                char c = text[b];
                if (c == '\\')
                {
                    if (b + 1 < text.Length && (text[b + 1] == ',' || text[b + 1] == ';')) { sb.Append(text[++b]); continue; }
                    break;
                }
                if (char.IsWhiteSpace(c) || char.IsControl(c) || c == '"' || c == '<' || c == '>' || Invisible(c)) break;
                sb.Append(c);
            }
            string s = TrimEnd(sb.ToString());
            return Check(s) ? s : "";
        }

        /// <summary>Takes off what ends a sentence after a link ("see https://x.example/a."); a bracket only when it has no partner in the link.</summary>
        private static string TrimEnd(string s)
        {
            while (s.Length > 0)
            {
                char c = s[s.Length - 1];
                bool cut = c == '.' || c == ',' || c == ';' || c == ':' || c == '!' || c == '?' || c == '\'';
                if (c == ')') cut = Count(s, '(') < Count(s, ')');
                else if (c == ']') cut = Count(s, '[') < Count(s, ']');
                else if (c == '}') cut = Count(s, '{') < Count(s, '}');
                if (!cut) break;
                s = s.Substring(0, s.Length - 1);
            }
            return s;
        }

        private static int Count(string s, char c)
        {
            int n = 0;
            foreach (char x in s) if (x == c) n++;
            return n;
        }

        private static int IndexOfLink(string text)
        {
            int https = text.IndexOf("https://", StringComparison.OrdinalIgnoreCase);
            int http = text.IndexOf("http://", StringComparison.OrdinalIgnoreCase);
            if (https < 0) return http;
            if (http < 0) return https;
            return Math.Min(http, https);
        }

        /// <summary>Marks that change the direction of text or take no room: they could make a link look like another.</summary>
        private static bool Invisible(char c)
        {
            return (c >= '\u200B' && c <= '\u200F') || (c >= '\u202A' && c <= '\u202E') || (c >= '\u2060' && c <= '\u2069') || c == '\uFEFF';
        }

        /// <summary>
        /// May this be opened? The same check as the Automations action "Open" (OpenTarget.Check), which takes
        /// https only; an http link must pass it with https in its place.
        /// </summary>
        public static bool Check(string link)
        {
            if (string.IsNullOrEmpty(link) || link.Length > Max) return false;
            foreach (char c in link) if (char.IsWhiteSpace(c) || char.IsControl(c) || Invisible(c)) return false;
            string asHttps;
            if (link.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) asHttps = link;
            else if (link.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) asHttps = "https://" + link.Substring(7);
            else return false;
            if (OpenTarget.Check(asHttps, null) != OpenProblem.None) return false;
            Uri u;
            if (!Uri.TryCreate(link, UriKind.Absolute, out u)) return false;
            if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return false;
            return !string.IsNullOrEmpty(u.Host) && string.IsNullOrEmpty(u.UserInfo);
        }

        /// <summary>The tooltip of the "Open link" button: the whole link, as it will be opened.</summary>
        public static string Tip(string link) { return "Open link" + Environment.NewLine + link; }
    }
}
