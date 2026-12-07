using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.Serialization;

namespace ForestFocus.Core
{
    /// <summary>What can set an automation off. The names are stored in settings: never rename one.</summary>
    public enum TriggerKind
    {
        SessionStart, SessionEnd,   // a focus session
        BreakStart, BreakEnd,       // an eye break
        GameStart, GameEnd,         // a game opens / closes
        Lock, Unlock,               // the PC
        MusicStart, MusicStop,
        DailyTime,                  // every day at HH:mm
        BatteryLow,                 // a wireless device
        EventSoon,                  // a calendar event starts in N minutes
        TimerEnd,                   // the free timer is up
    }

    /// <summary>What an automation can do. The names are stored in settings: never rename one.</summary>
    public enum ActionKind
    {
        MusicPause, MusicPlay, MusicNext,
        VolumeSet, VolumeMute, VolumeUnmute,    // the PC's own volume
        AppMute, AppUnmute,                     // one program's sound
        FocusStart, FocusPause, FocusEnd,
        TimerStart,                             // the free timer: minutes and a label
        Message,                                // a small card on the island
        Open,                                   // a link or a file
        LightOn, LightOff,                      // the light around the screen
        LyricsOn, LyricsOff,                    // the lyrics on the desktop
        Style,                                  // the dashboard's theme
        BrightnessSet,                          // every monitor that can take it
    }

    /// <summary>One automation: "when X, do Y".</summary>
    [DataContract]
    public sealed class Rule
    {
        [DataMember] public string Id;
        [DataMember] public bool On;
        [DataMember] public string When;     // a TriggerKind name
        [DataMember] public string WhenArg;  // e.g. "22:30"
        [DataMember] public string Do;       // an action name
        [DataMember] public string DoArg;    // e.g. "30" (percent) or a message

        public Rule Copy() { return new Rule { Id = Id, On = On, When = When, WhenArg = WhenArg, Do = Do, DoArg = DoArg }; }

        public bool SameAs(Rule o)
        {
            return o != null && Id == o.Id && On == o.On && When == o.When && WhenArg == o.WhenArg && Do == o.Do && DoArg == o.DoArg;
        }
    }

    public enum RuleState
    {
        Ready,
        NotComplete,    // a part is missing: it can be finished in the editor
        OtherVersion,   // a newer or older version wrote something this one does not know
    }

    /// <summary>Checking and cleaning rules as they are stored.</summary>
    public static class RuleCheck
    {
        public const int MaxRules = 40, MaxMessage = 60, MaxWhenArg = 16, MaxDoArg = 2100;
        public static readonly int[] Leads = { 0, 5, 10, 15, 30, 60 };

        public static bool TryTrigger(string name, out TriggerKind kind)
        {
            kind = TriggerKind.SessionStart;
            if (string.IsNullOrEmpty(name) || !char.IsLetter(name[0])) return false; // a number would pass as a value
            return Enum.TryParse(name, false, out kind) && kind.ToString() == name;
        }

        public static bool TryAction(string name, out ActionKind kind)
        {
            kind = ActionKind.MusicPause;
            if (string.IsNullOrEmpty(name) || !char.IsLetter(name[0])) return false;
            return Enum.TryParse(name, false, out kind) && kind.ToString() == name;
        }

        /// <summary>"7:05" or "22:30" (24 hours).</summary>
        public static bool TryTime(string s, out int hour, out int minute)
        {
            hour = 0; minute = 0;
            if (s == null) return false;
            int colon = s.IndexOf(':');
            if (colon < 1 || colon > 2 || s.Length != colon + 3) return false;
            foreach (char c in s) if (c != ':' && (c < '0' || c > '9')) return false;
            hour = int.Parse(s.Substring(0, colon), CultureInfo.InvariantCulture);
            minute = int.Parse(s.Substring(colon + 1), CultureInfo.InvariantCulture);
            return hour <= 23 && minute <= 59;
        }

        public static string Time(int hour, int minute)
        {
            return hour.ToString("00", CultureInfo.InvariantCulture) + ":" + minute.ToString("00", CultureInfo.InvariantCulture);
        }

        private static bool TryNumber(string s, out int n)
        {
            n = 0;
            if (string.IsNullOrEmpty(s) || s.Length > 3) return false;
            foreach (char c in s) if (c < '0' || c > '9') return false;
            n = int.Parse(s, CultureInfo.InvariantCulture);
            return true;
        }

        /// <summary>The minutes before an event: one of Leads.</summary>
        public static bool TryLead(string s, out int minutes)
        {
            return TryNumber(s, out minutes) && Array.IndexOf(Leads, minutes) >= 0;
        }

        public static bool TryPercent(string s, out int percent)
        {
            return TryNumber(s, out percent) && percent <= 100;
        }

        /// <summary>A program is stored as its mixer key, then "|", then the name it is shown by.</summary>
        public static string JoinApp(string key, string name) { return (key ?? "") + "|" + (name ?? ""); }

        public static void SplitApp(string arg, out string key, out string name)
        {
            arg = arg ?? "";
            int bar = arg.IndexOf('|');
            key = bar < 0 ? arg : arg.Substring(0, bar);
            name = bar < 0 ? "" : arg.Substring(bar + 1).Trim();
            if (name.Length == 0) name = key.Trim();
        }

        public static RuleState TriggerState(string when, string whenArg)
        {
            if (string.IsNullOrEmpty(when)) return RuleState.NotComplete;
            TriggerKind k;
            if (!TryTrigger(when, out k)) return RuleState.OtherVersion;
            int a, b;
            if (k == TriggerKind.DailyTime && !TryTime(whenArg, out a, out b)) return RuleState.NotComplete;
            if (k == TriggerKind.EventSoon && !TryLead(whenArg, out a)) return RuleState.NotComplete;
            return RuleState.Ready;
        }

        /// <summary>The second half. A message may be empty only for a calendar reminder (the card shows the event's own name).</summary>
        public static RuleState ActionState(string when, string does, string doArg)
        {
            if (string.IsNullOrEmpty(does)) return RuleState.NotComplete;
            ActionKind k;
            if (!TryAction(does, out k)) return RuleState.OtherVersion;
            string arg = doArg ?? "";
            int n;
            switch (k)
            {
                case ActionKind.VolumeSet:
                    return TryPercent(arg, out n) ? RuleState.Ready : RuleState.NotComplete;
                case ActionKind.AppMute:
                case ActionKind.AppUnmute:
                    string key, name;
                    SplitApp(arg, out key, out name);
                    return key.Length > 0 ? RuleState.Ready : RuleState.NotComplete;
                case ActionKind.TimerStart:
                    int timerMinutes;
                    string timerLabel;
                    return TimeWords.TryRule(arg, out timerMinutes, out timerLabel) ? RuleState.Ready : RuleState.NotComplete;
                case ActionKind.Message:
                    return arg.Trim().Length > 0 || when == TriggerKind.EventSoon.ToString() ? RuleState.Ready : RuleState.NotComplete;
                case ActionKind.Open:
                    return OpenTarget.Check(arg, null) == OpenProblem.None ? RuleState.Ready : RuleState.NotComplete;
                case ActionKind.Style:
                    if (arg.Length == 0) return RuleState.NotComplete;
                    return Looks.IsStyle(arg) ? RuleState.Ready : RuleState.OtherVersion;
                case ActionKind.BrightnessSet:
                    return TryPercent(arg, out n) ? RuleState.Ready : RuleState.NotComplete;
            }
            return RuleState.Ready;
        }

        public static RuleState State(Rule r)
        {
            if (r == null) return RuleState.NotComplete;
            RuleState w = TriggerState(r.When, r.WhenArg), d = ActionState(r.When, r.Do, r.DoArg);
            if (w == RuleState.OtherVersion || d == RuleState.OtherVersion) return RuleState.OtherVersion;
            return w == RuleState.Ready && d == RuleState.Ready ? RuleState.Ready : RuleState.NotComplete;
        }

        private static string Cap(string s, int max)
        {
            s = (s ?? "").Trim();
            return s.Length <= max ? s : s.Substring(0, max).Trim();
        }

        /// <summary>
        /// Makes a stored list safe to work with: no gaps, at most 40, every rule with an id of its own, texts
        /// capped, values in range. What cannot be understood is kept as it is (it is shown as "cannot run" and can
        /// be deleted); a value that is out of range is emptied, so the rule shows as not complete.
        /// </summary>
        public static void Clean(List<Rule> rules)
        {
            if (rules == null) return;
            rules.RemoveAll(r => r == null);
            if (rules.Count > MaxRules) rules.RemoveRange(MaxRules, rules.Count - MaxRules);
            var ids = new HashSet<string>();
            foreach (Rule r in rules)
            {
                r.Id = Cap(r.Id, 40);
                if (r.Id.Length == 0 || !ids.Add(r.Id))
                {
                    do { r.Id = Guid.NewGuid().ToString("N").Substring(0, 12); } while (!ids.Add(r.Id));
                }
                r.When = Cap(r.When, 32);
                r.Do = Cap(r.Do, 32);
                r.WhenArg = Cap(r.WhenArg, MaxWhenArg);
                r.DoArg = Cap(r.DoArg, MaxDoArg);

                TriggerKind t;
                bool knownTrigger = TryTrigger(r.When, out t);
                if (knownTrigger)
                {
                    int a, b;
                    if (t == TriggerKind.DailyTime) r.WhenArg = TryTime(r.WhenArg, out a, out b) ? Time(a, b) : "";
                    else if (t == TriggerKind.EventSoon) r.WhenArg = TryLead(r.WhenArg, out a) ? a.ToString(CultureInfo.InvariantCulture) : "";
                    else r.WhenArg = "";
                }

                ActionKind k;
                if (!TryAction(r.Do, out k)) continue;
                switch (k)
                {
                    case ActionKind.VolumeSet:
                        int p;
                        r.DoArg = TryNumber(r.DoArg, out p) ? Math.Min(100, p).ToString(CultureInfo.InvariantCulture) : "";
                        break;
                    case ActionKind.AppMute:
                    case ActionKind.AppUnmute:
                    case ActionKind.Style:
                        break;
                    case ActionKind.TimerStart:
                        int timerMinutes;
                        string timerLabel;
                        r.DoArg = TimeWords.TryRule(r.DoArg, out timerMinutes, out timerLabel) ? TimeWords.JoinRule(timerMinutes, timerLabel) : "";
                        break;
                    case ActionKind.BrightnessSet:
                        int b;
                        r.DoArg = TryNumber(r.DoArg, out b) ? Math.Min(100, b).ToString(CultureInfo.InvariantCulture) : "";
                        break;
                    case ActionKind.Message:
                        r.DoArg = knownTrigger && t == TriggerKind.EventSoon ? "" : Cap(r.DoArg, MaxMessage);
                        break;
                    case ActionKind.Open:
                        r.DoArg = OpenTarget.Clean(r.DoArg);
                        break;
                    default:
                        r.DoArg = "";
                        break;
                }
            }
        }
    }

    public enum OpenProblem { None, Empty, NotHttps, NotFound }

    /// <summary>
    /// What the "open" action may open: an https link, or a file, folder or program on this PC by its full path.
    /// Nothing else: no other kind of link, no command line, no relative path, no network path.
    /// </summary>
    public static class OpenTarget
    {
        public const int MaxLink = 2000, MaxPath = 259;
        public const string LinkProblem = "Links must start with https://.";
        public const string PathProblem = "File not found. Use \"Copy as path\" in File Explorer.";

        /// <summary>Without spaces around it and without one pair of quotation marks ("Copy as path" adds them).</summary>
        public static string Clean(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"') s = s.Substring(1, s.Length - 2).Trim();
            return s;
        }

        public static bool IsLink(string target)
        {
            return Clean(target).StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsDrivePath(string s)
        {
            return s.Length >= 3 && ((s[0] >= 'A' && s[0] <= 'Z') || (s[0] >= 'a' && s[0] <= 'z')) && s[1] == ':' && (s[2] == '\\' || s[2] == '/');
        }

        /// <summary>
        /// <paramref name="exists"/> answers "is there a file or folder with this path"; null = do not look at the
        /// disk (the form alone is checked).
        /// </summary>
        public static OpenProblem Check(string target, Func<string, bool> exists)
        {
            string s = Clean(target);
            if (s.Length == 0) return OpenProblem.Empty;
            bool drive = IsDrivePath(s);
            foreach (char c in s) if (char.IsControl(c)) return drive ? OpenProblem.NotFound : OpenProblem.NotHttps;

            if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                if (s.Length > MaxLink) return OpenProblem.NotHttps;
                foreach (char c in s) if (char.IsWhiteSpace(c)) return OpenProblem.NotHttps;
                Uri u;
                if (!Uri.TryCreate(s, UriKind.Absolute, out u) || u.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(u.Host)) return OpenProblem.NotHttps;
                return OpenProblem.None;
            }
            if (!drive)
            {
                // a network path, a relative path or a drive without a folder is a path we do not take;
                // everything else (http:, file:, ms-settings:, shell:, a bare site name) is a link we do not take
                bool pathLike = s[0] == '\\' || s[0] == '/' || s[0] == '.' || s.IndexOf('\\') >= 0 || (s.Length >= 2 && s[1] == ':');
                return pathLike ? OpenProblem.NotFound : OpenProblem.NotHttps;
            }
            if (s.Length > MaxPath) return OpenProblem.NotFound;
            if (s.IndexOfAny(new[] { '*', '?', '"', '<', '>', '|' }) >= 0 || s.IndexOf(':', 2) >= 0) return OpenProblem.NotFound;
            if (exists != null)
            {
                bool there;
                try { there = exists(s); } catch (Exception) { there = false; }
                if (!there) return OpenProblem.NotFound;
            }
            return OpenProblem.None;
        }

        /// <summary>The short name used in a rule's sentence: a link's site, a file's name.</summary>
        public static string Label(string target)
        {
            string s = Clean(target);
            if (s.Length == 0) return "";
            if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                Uri u;
                if (!Uri.TryCreate(s, UriKind.Absolute, out u) || string.IsNullOrEmpty(u.Host)) return s;
                string host = u.Host;
                return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && host.Length > 4 ? host.Substring(4) : host;
            }
            string p = s.TrimEnd('\\', '/');
            int cut = p.LastIndexOfAny(new[] { '\\', '/' });
            string name = cut >= 0 ? p.Substring(cut + 1) : p;
            return name.Length == 0 ? s : name;
        }
    }

    /// <summary>The sentences a rule is shown by, and the reasons an action can give for not having worked.</summary>
    public static class RuleText
    {
        public const string WhenPlaceholder = "Choose what starts it", DoPlaceholder = "Choose what happens";
        public const string UnknownWhen = "A rule from another version";
        public const string Missing = "…";

        // why an action did not happen
        public const string NothingPlaying = "Nothing is playing.";
        public const string NoPlayer = "No music player is open.";
        public const string AlreadyPlaying = "Music is already playing.";
        public const string NoSession = "No focus session is running.";
        public const string SessionRunning = "A focus session is already running.";
        public const string TimerRunning = "A timer is already running.";
        public const string NoOutput = "No sound output.";
        public const string CouldNotOpen = "Could not open it.";
        public const string FileNotFound = "This file was not found.";
        public const string GameInFront = "Skipped: a game was in front.";
        public const string NoEvent = "No event is coming up.";
        public const string Paused = "Rules are paused.";
        public const string CouldNot = "Could not do it.";
        public const string NoMonitor = "No monitor here can be set from the PC.";
        public const string BrightnessOff = "Brightness is switched off in Settings.";
        public static string NotRunning(string program) { return (string.IsNullOrEmpty(program) ? "The program" : program) + " is not running."; }

        // a rule's row
        public const string NotComplete = "Not complete. Click to finish it.";
        public const string OtherVersion = "Cannot run in this version.";
        public const string NeedsCalendar = "Connect a calendar first";
        public const string NeedsBattery = "Battery levels are switched off";
        public const string Done = "Done";

        // the card when too many rules ran
        public const string PausedTitle = "Rules paused";
        public const string PausedLine = "Too many ran in one minute";
        public const string PausedTip = "Too many rules ran in one minute. They start again by themselves.";

        /// <summary>A time of day in the PC's own format ("22:30" or "10:30 PM").</summary>
        public static string Clock(int hour, int minute, CultureInfo culture)
        {
            return new DateTime(2000, 1, 1, hour, minute, 0).ToString("t", culture ?? CultureInfo.InvariantCulture);
        }

        /// <summary>An hour alone, in the PC's own format ("22" or "10 PM").</summary>
        public static string Hour(int hour, CultureInfo culture)
        {
            culture = culture ?? CultureInfo.InvariantCulture;
            string pattern = culture.DateTimeFormat.ShortTimePattern;
            if (pattern.IndexOf('H') >= 0) return hour.ToString(CultureInfo.InvariantCulture);
            return new DateTime(2000, 1, 1, hour, 0, 0).ToString("h tt", culture).Trim();
        }

        public static string Lead(int minutes)
        {
            if (minutes == 0) return "When a calendar event starts";
            return (minutes == 60 ? "1 hour" : minutes + " min") + " before a calendar event";
        }

        /// <summary>The first sentence: what starts the rule. "" when nothing is chosen yet.</summary>
        public static string When(string when, string whenArg, CultureInfo culture)
        {
            if (string.IsNullOrEmpty(when)) return "";
            TriggerKind k;
            if (!RuleCheck.TryTrigger(when, out k)) return UnknownWhen;
            switch (k)
            {
                case TriggerKind.SessionStart: return "When a focus session starts";
                case TriggerKind.SessionEnd: return "When a focus session ends";
                case TriggerKind.BreakStart: return "When an eye break starts";
                case TriggerKind.BreakEnd: return "When an eye break ends";
                case TriggerKind.GameStart: return "When a game opens";
                case TriggerKind.GameEnd: return "When a game closes";
                case TriggerKind.Lock: return "When the PC locks";
                case TriggerKind.Unlock: return "When the PC unlocks";
                case TriggerKind.MusicStart: return "When music starts";
                case TriggerKind.MusicStop: return "When music stops";
                case TriggerKind.BatteryLow: return "When a device's battery is low";
                case TriggerKind.DailyTime:
                    int h, m;
                    return "Every day at " + (RuleCheck.TryTime(whenArg, out h, out m) ? Clock(h, m, culture) : Missing);
                case TriggerKind.EventSoon:
                    int lead;
                    return RuleCheck.TryLead(whenArg, out lead) ? Lead(lead) : Missing + " before a calendar event";
                case TriggerKind.TimerEnd: return "When a timer ends";
            }
            return UnknownWhen;
        }

        /// <summary>The second sentence: what happens. A part that is still missing reads "…". "" when nothing is chosen yet.</summary>
        public static string Does(string when, string does, string doArg)
        {
            if (string.IsNullOrEmpty(does)) return "";
            ActionKind k;
            if (!RuleCheck.TryAction(does, out k)) return OtherVersion;
            string arg = (doArg ?? "").Trim();
            switch (k)
            {
                case ActionKind.MusicPause: return "Pause the music";
                case ActionKind.MusicPlay: return "Play the music";
                case ActionKind.MusicNext: return "Skip to the next track";
                case ActionKind.VolumeSet:
                    int p;
                    return "Set the PC volume to " + (RuleCheck.TryPercent(arg, out p) ? p + "%" : Missing);
                case ActionKind.VolumeMute: return "Mute the PC";
                case ActionKind.VolumeUnmute: return "Unmute the PC";
                case ActionKind.AppMute:
                case ActionKind.AppUnmute:
                    string key, name;
                    RuleCheck.SplitApp(arg, out key, out name);
                    return (k == ActionKind.AppMute ? "Mute " : "Unmute ") + (key.Length > 0 ? name : Missing);
                case ActionKind.FocusStart: return "Start a focus session";
                case ActionKind.FocusPause: return "Pause the focus session";
                case ActionKind.FocusEnd: return "End the focus session";
                case ActionKind.TimerStart:
                    int timerMinutes;
                    string timerLabel;
                    if (!TimeWords.TryRule(arg, out timerMinutes, out timerLabel)) return "Start a " + Missing + " timer";
                    return "Start a " + TimeWords.Length(timerMinutes) + " timer" + (timerLabel.Length > 0 ? " \"" + timerLabel + "\"" : "");
                case ActionKind.Message:
                    if (when == TriggerKind.EventSoon.ToString()) return "Show the event's name";
                    return "Show \"" + (arg.Length > 0 ? arg : Missing) + "\"";
                case ActionKind.Open:
                    return "Open " + (arg.Length > 0 ? OpenTarget.Label(arg) : Missing);
                case ActionKind.LightOn: return "Turn on the light around the screen";
                case ActionKind.LightOff: return "Turn off the light around the screen";
                case ActionKind.LyricsOn: return "Show the lyrics on the desktop";
                case ActionKind.LyricsOff: return "Hide the lyrics on the desktop";
                case ActionKind.Style: return "Switch the theme to " + (arg.Length > 0 ? arg : Missing);
                case ActionKind.BrightnessSet:
                    int b;
                    return "Set the brightness to " + (RuleCheck.TryPercent(arg, out b) ? b + "%" : Missing);
            }
            return OtherVersion;
        }

        /// <summary>A text cut to a number of letters; a cut text ends with "…" (which counts as one of them).</summary>
        public static string Cut(string s, int max)
        {
            s = (s ?? "").Trim();
            if (s.Length <= max) return s;
            return max <= 1 ? Missing : s.Substring(0, max - 1).TrimEnd() + Missing;
        }
    }

    /// <summary>The words of a calendar reminder's card.</summary>
    public static class ReminderText
    {
        public const int MaxTitle = 60, MaxShort = 26;
        public const string NoTitle = "No title";

        /// <summary>The card's title: the event's own, cut to 60 letters plus "…".</summary>
        public static string Title(string title)
        {
            string s = (title ?? "").Trim();
            if (s.Length == 0) return NoTitle;
            return s.Length <= MaxTitle ? s : s.Substring(0, MaxTitle).TrimEnd() + RuleText.Missing;
        }

        /// <summary>When it starts, seen from now: "Starts in 10 min", "Starts now", "Started 2 min ago".</summary>
        public static string Line(DateTime startUtc, DateTime nowUtc)
        {
            double seconds = (startUtc - nowUtc).TotalSeconds;
            if (seconds <= 0)
            {
                long ago = (long)Math.Floor(-seconds / 60.0);
                return ago < 1 ? "Starts now" : "Started " + ago + " min ago";
            }
            long min = Math.Max(1, (long)Math.Ceiling(seconds / 60.0 - 0.0001));
            if (min < 60) return "Starts in " + min + " min";
            if (min == 60) return "Starts in 1 hour";
            if (min < 120) return "Starts in 1 h " + (min - 60) + " min";
            long hours = (long)Math.Floor(seconds / 3600.0);
            if (hours < 24) return "Starts in " + Math.Max(2, hours) + " h";
            long days = hours / 24;
            return days == 1 ? "Starts in 1 day" : "Starts in " + days + " days";
        }

        /// <summary>For the combined card: the time first, then the title ("10:00 AM Calculus II"). Only the title is ever cut.</summary>
        public static string Short(string title, DateTime startLocal, CultureInfo culture)
        {
            string time = startLocal.ToString("t", culture ?? CultureInfo.InvariantCulture);
            string name = (title ?? "").Trim();
            if (name.Length == 0) name = NoTitle;
            int room = MaxShort - time.Length - 1;
            if (room < 2) return time;
            return time + " " + RuleText.Cut(name, room);
        }

        /// <summary>
        /// What makes one occurrence of an event the same after every fetch: the calendar's own key, or (when it
        /// gave none) the calendar's name plus the title.
        /// </summary>
        public static string Key(CalendarEvent e)
        {
            if (e == null) return "";
            return string.IsNullOrEmpty(e.Key) ? (e.Calendar ?? "") + "\n" + (e.Title ?? "") : e.Key;
        }

        /// <summary>The next event with a time of day that starts after now and within seven days, or null.</summary>
        public static CalendarEvent Next(IList<CalendarEvent> events, DateTime nowUtc)
        {
            CalendarEvent best = null;
            if (events == null) return null;
            foreach (CalendarEvent e in events)
            {
                if (e == null || e.AllDay || e.StartUtc <= nowUtc || e.StartUtc > nowUtc.AddDays(7)) continue;
                if (best == null || e.StartUtc < best.StartUtc) best = e;
            }
            return best;
        }
    }

    /// <summary>The ready-made rules offered while the list is short.</summary>
    public static class RuleIdeas
    {
        public const int Room = 5; // ideas fill what is free of the first five rows

        public static List<Rule> All()
        {
            return new List<Rule>
            {
                new Rule { Id = "", On = true, When = "GameStart", WhenArg = "", Do = "FocusPause", DoArg = "" },
                new Rule { Id = "", On = true, When = "EventSoon", WhenArg = "10", Do = "Message", DoArg = "" },
                new Rule { Id = "", On = true, When = "Lock", WhenArg = "", Do = "MusicPause", DoArg = "" },
                new Rule { Id = "", On = true, When = "DailyTime", WhenArg = "23:00", Do = "Message", DoArg = "Time to sleep" },
            };
        }

        /// <summary>The ideas to show for this list: the ones it does not hold yet, as many as there is room for.</summary>
        public static List<Rule> For(IList<Rule> rules)
        {
            var list = new List<Rule>();
            int have = rules == null ? 0 : rules.Count;
            foreach (Rule idea in All())
            {
                if (list.Count >= Room - have) break;
                bool owned = false;
                if (rules != null)
                    foreach (Rule r in rules)
                        if (r != null && r.When == idea.When && (r.WhenArg ?? "") == idea.WhenArg && r.Do == idea.Do && (r.DoArg ?? "") == idea.DoArg) { owned = true; break; }
                if (!owned) list.Add(idea);
            }
            return list;
        }
    }
}
