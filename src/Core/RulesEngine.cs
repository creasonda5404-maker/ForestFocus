using System;
using System.Collections.Generic;

namespace ForestFocus.Core
{
    /// <summary>
    /// Works out "a game opened" and "a game closed" from what is in front, looked at every two seconds. It only
    /// ever sees a program's name and number, as it is told them; it never looks at a program itself.
    /// </summary>
    public sealed class GameWatch
    {
        public const double CloseAfterSeconds = 30, GapSeconds = 90;

        // full screen, but not a game: browsers, video and music players, slideshows, calls, parts of Windows
        private static readonly HashSet<string> NotGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "arc", "iexplore", "msedgewebview2",
            "vlc", "mpv", "mpc-hc", "mpc-hc64", "mpc-be", "mpc-be64", "potplayer", "potplayermini", "potplayermini64", "wmplayer",
            "spotify", "netflix", "disneyplus", "primevideo", "video.ui", "microsoft.media.player", "music.ui", "kodi", "plex", "stremio",
            "powerpnt", "keynote", "acrord32", "acrobat", "photos", "microsoft.photos",
            "explorer", "applicationframehost", "shellexperiencehost", "searchhost", "startmenuexperiencehost", "lockapp", "logonui",
            "dwm", "systemsettings", "taskmgr", "snippingtool", "screenclippinghost", "textinputhost",
            "zoom", "teams", "ms-teams", "obs64", "obs32", "discord", "slack", "skype",
            "code", "devenv", "windowsterminal", "rustdesk", "mstsc", "anydesk", "vmconnect", "vmware", "virtualboxvm", "forestfocus",
        };

        private string _game, _candidate;
        private int _seen;
        private bool _locked;
        private DateTime _lastFrontUtc, _lastSampleUtc = DateTime.MinValue;

        /// <summary>The game that counts as open right now (null = none).</summary>
        public string Current { get { return _game; } }

        private static string Clean(string process)
        {
            if (process == null) return null;
            string s = process.Trim();
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            return s.Length == 0 ? null : s;
        }

        /// <summary>
        /// A game is in front when Windows says a program owns the whole screen, or when a program that is none of
        /// the known others fills it. A full-screen video in a browser is not a game.
        /// </summary>
        public static bool IsGame(bool exclusiveFullscreen, bool fullscreen, string process)
        {
            if (exclusiveFullscreen) return true;
            string name = Clean(process);
            return fullscreen && name != null && !NotGames.Contains(name);
        }

        /// <summary>The PC was locked / unlocked. A locked PC never closes a game; the 30 seconds count again from the unlock.</summary>
        public void Locked(bool locked, DateTime utcNow)
        {
            _locked = locked;
            _candidate = null;
            _seen = 0;
            if (!locked && _game != null) _lastFrontUtc = utcNow;
        }

        /// <summary>One look at what is in front. <paramref name="raise"/> is called for "opened" and "closed", with the program's name.</summary>
        public void Sample(bool exclusiveFullscreen, bool fullscreen, string process, int pid, DateTime utcNow, Action<TriggerKind, string> raise)
        {
            bool gap = _lastSampleUtc != DateTime.MinValue && (utcNow < _lastSampleUtc || (utcNow - _lastSampleUtc).TotalSeconds > GapSeconds);
            _lastSampleUtc = utcNow;
            if (gap)
            {
                // the PC slept or the clock moved: nothing can be said about the time in between
                _candidate = null;
                _seen = 0;
                if (_game != null) _lastFrontUtc = utcNow;
            }
            if (_locked) return;

            string name = Clean(process);
            string key = IsGame(exclusiveFullscreen, fullscreen, name) ? (name ?? "pid:" + pid) : null;
            if (key != null && key == _game)
            {
                _lastFrontUtc = utcNow;
                _candidate = null;
                _seen = 0;
                return;
            }
            if (key == null) { _candidate = null; _seen = 0; }
            else if (key == _candidate) _seen++;
            else { _candidate = key; _seen = 1; }

            if (_seen >= 2)
            {
                string was = _game;
                _game = key;
                _lastFrontUtc = utcNow;
                _candidate = null;
                _seen = 0;
                if (was != null) raise(TriggerKind.GameEnd, was);
                raise(TriggerKind.GameStart, key);
                return;
            }
            if (_game != null && (utcNow - _lastFrontUtc).TotalSeconds >= CloseAfterSeconds)
            {
                string was = _game;
                _game = null;
                raise(TriggerKind.GameEnd, was);
            }
        }
    }

    /// <summary>
    /// "Every day at HH:mm": keeps the next due moment as one point in time, so a tick only compares two times.
    /// A time fires when its moment passes while the app runs, also up to five minutes late after a sleep; later
    /// than that it is skipped for the day. Once per day, also on the day an hour exists twice; a time that does
    /// not exist on the day the clocks go forward fires at the next minute that does.
    /// </summary>
    public sealed class DailyClock
    {
        public const double LateSeconds = 300, JumpSeconds = 90;

        private readonly TimeZoneInfo _zone;
        private int[] _minutes = new int[0];
        private bool _planned;
        private DateTime _dueUtc = DateTime.MaxValue, _lastUtc = DateTime.MinValue;
        private int _dueMinute;
        private long _dueDay;
        private readonly HashSet<long> _fired = new HashSet<long>(); // day number * 1440 + minute of the day

        public DailyClock(TimeZoneInfo zone) { _zone = zone ?? TimeZoneInfo.Local; }

        /// <summary>The next moment something is due (DateTime.MaxValue = nothing, or not planned yet).</summary>
        public DateTime DueUtc { get { return _dueUtc; } }

        /// <summary>The times of day to watch. The same set again changes nothing; a new set is planned from the next tick on.</summary>
        public void SetTimes(IEnumerable<string> times)
        {
            var set = new SortedSet<int>();
            if (times != null)
                foreach (string t in times)
                {
                    int h, m;
                    if (RuleCheck.TryTime(t, out h, out m)) set.Add(h * 60 + m);
                }
            var now = new int[set.Count];
            set.CopyTo(now);
            bool same = now.Length == _minutes.Length;
            for (int i = 0; same && i < now.Length; i++) same = now[i] == _minutes[i];
            if (same) return;
            _minutes = now;
            _planned = false;
            _dueUtc = DateTime.MaxValue;
        }

        /// <summary>The times ("HH:mm") that are due at this moment, or null (nearly always).</summary>
        public List<string> Tick(DateTime utcNow)
        {
            DateTime last = _lastUtc;
            _lastUtc = utcNow;
            if (_minutes.Length == 0) return null;
            if (!_planned) { Plan(utcNow); return null; }
            if (last != DateTime.MinValue)
            {
                if (utcNow < last)
                {
                    // the clock was set back: plan again; what already fired today does not fire a second time
                    if ((last - utcNow).TotalHours > 3) _fired.Clear();
                    Plan(utcNow);
                    return null;
                }
                if ((utcNow - last).TotalSeconds > JumpSeconds)
                {
                    // a sleep, or the clock was set forward: only what became due in the last five minutes still counts
                    DateTime from = utcNow.AddSeconds(-LateSeconds);
                    Plan(from > last ? from : last);
                }
            }
            if (utcNow < _dueUtc) return null;
            var due = new List<string>();
            for (int i = 0; i < 64 && utcNow >= _dueUtc; i++)
            {
                due.Add(RuleCheck.Time(_dueMinute / 60, _dueMinute % 60));
                _fired.Add(_dueDay * 1440 + _dueMinute);
                Plan(_dueUtc);
            }
            return due;
        }

        private DateTime ToUtc(long day, int minute)
        {
            DateTime local = new DateTime(day * TimeSpan.TicksPerDay, DateTimeKind.Unspecified).AddMinutes(minute);
            for (int i = 0; i < 240 && _zone.IsInvalidTime(local); i++) local = local.AddMinutes(1); // the clocks go forward: the next minute that exists
            if (_zone.IsAmbiguousTime(local))
            {
                // the hour that exists twice: the first of the two
                TimeSpan[] offsets = _zone.GetAmbiguousTimeOffsets(local);
                TimeSpan max = offsets[0];
                foreach (TimeSpan o in offsets) if (o > max) max = o;
                return new DateTime((local - max).Ticks, DateTimeKind.Utc);
            }
            return TimeZoneInfo.ConvertTimeToUtc(local, _zone);
        }

        /// <summary>Finds the first moment at or after <paramref name="fromUtc"/> that has not fired yet.</summary>
        private void Plan(DateTime fromUtc)
        {
            _planned = true;
            _dueUtc = DateTime.MaxValue;
            if (fromUtc.Kind != DateTimeKind.Utc) fromUtc = DateTime.SpecifyKind(fromUtc, DateTimeKind.Utc);
            long day0 = TimeZoneInfo.ConvertTimeFromUtc(fromUtc, _zone).Date.Ticks / TimeSpan.TicksPerDay;
            _fired.RemoveWhere(k => k / 1440 < day0 - 2 || k / 1440 > day0 + 2);
            for (long day = day0 - 1; day <= day0 + 2; day++)
            {
                foreach (int minute in _minutes)
                {
                    if (_fired.Contains(day * 1440 + minute)) continue;
                    DateTime utc = ToUtc(day, minute);
                    if (utc < fromUtc || utc >= _dueUtc) continue;
                    _dueUtc = utc;
                    _dueMinute = minute;
                    _dueDay = day;
                }
                if (_dueUtc != DateTime.MaxValue && day >= day0) break;
            }
        }
    }

    /// <summary>One action that is due: which rule, why, and (for a calendar reminder) for which event.</summary>
    public sealed class RuleRun
    {
        public Rule Rule;
        public string Key = "";         // where the result is remembered: the rule's id, or the editor's own key
        public string Arg;              // what came with the signal (a device's name, a game's name, "23:00")
        public CalendarEvent Event;     // a calendar reminder's event
        public bool Manual;             // "Run now"
        public string Refused;          // not null: it must not run, and this is why (only for "Run now")
    }

    /// <summary>
    /// Decides which rules are due. It is told what happens (Signal, Watch, Tick), keeps that in a queue, and hands
    /// out the actions to carry out (Drain). It never does anything itself, so all of it can be tested without a
    /// window: the guards live here (a rule at most once in ten seconds, actions that do not set off rules, and the
    /// switch-off when too many ran in a minute).
    /// </summary>
    public sealed class RuleEngine
    {
        public const double PerRuleSeconds = 10, MusicQuietSeconds = 4, WindowSeconds = 60, PauseMinutes = 10, EventCheckSeconds = 60;
        public const int MaxRunsInWindow = 12, MaxQueue = 64;

        private sealed class Sig
        {
            public TriggerKind Kind;
            public string Arg, Key;
            public Rule Only;           // a reminder or "Run now": this rule and no other
            public CalendarEvent Event;
            public bool Manual;
        }

        private readonly DailyClock _daily;
        private readonly GameWatch _games = new GameWatch();
        private readonly Func<DateTime, DateTime, IList<CalendarEvent>> _events;
        private List<Rule> _rules = new List<Rule>();
        private readonly List<Sig> _queue = new List<Sig>();
        private readonly Dictionary<string, DateTime> _lastRun = new Dictionary<string, DateTime>();
        private readonly Dictionary<string, DateTime> _reminded = new Dictionary<string, DateTime>(); // rule + occurrence + start -> start
        private readonly List<DateTime> _runs = new List<DateTime>();
        private DateTime _musicQuietUntil = DateTime.MinValue, _pausedUntil = DateTime.MinValue;
        private DateTime _nextEventCheck = DateTime.MinValue, _lastTick = DateTime.MinValue;
        private int _maxLead = -1;      // the longest lead of a reminder rule that is on; -1 = there is none
        private bool _inAction, _tripped;

        /// <param name="zone">Where "every day at" is meant (the PC's own zone).</param>
        /// <param name="events">The calendar: the events between two moments, from memory. May be null.</param>
        public RuleEngine(TimeZoneInfo zone, Func<DateTime, DateTime, IList<CalendarEvent>> events)
        {
            _daily = new DailyClock(zone);
            _events = events;
        }

        /// <summary>True while an enabled rule waits for calendar events: the calendar should stay fresh.</summary>
        public bool WantsCalendar { get { return _maxLead >= 0; } }
        public bool Pending { get { return _queue.Count > 0; } }
        public DateTime PausedUntilUtc { get { return _pausedUntil; } }
        public bool Paused(DateTime utcNow) { return utcNow < _pausedUntil; }
        public string Game { get { return _games.Current; } }

        /// <summary>True once after the switch-off: the moment to tell the owner.</summary>
        public bool TakeTripped()
        {
            bool t = _tripped;
            _tripped = false;
            return t;
        }

        private static bool Live(Rule r, out TriggerKind kind)
        {
            kind = TriggerKind.SessionStart;
            return r != null && r.On && RuleCheck.State(r) == RuleState.Ready && RuleCheck.TryTrigger(r.When, out kind);
        }

        /// <summary>The list as it is now (call again after every change).</summary>
        public void SetRules(IList<Rule> rules)
        {
            _rules = rules == null ? new List<Rule>() : new List<Rule>(rules);
            var times = new List<string>();
            var ids = new HashSet<string>();
            int maxLead = -1;
            foreach (Rule r in _rules)
            {
                if (r == null) continue;
                if (r.Id != null) ids.Add(r.Id);
                TriggerKind k;
                if (!Live(r, out k)) continue;
                if (k == TriggerKind.DailyTime) times.Add(r.WhenArg);
                int lead;
                if (k == TriggerKind.EventSoon && RuleCheck.TryLead(r.WhenArg, out lead) && lead > maxLead) maxLead = lead;
            }
            _daily.SetTimes(times);
            _maxLead = maxLead;
            _nextEventCheck = DateTime.MinValue;
            var gone = new List<string>();
            foreach (string id in _lastRun.Keys) if (!ids.Contains(id)) gone.Add(id);
            foreach (string id in gone) _lastRun.Remove(id);
        }

        /// <summary>Something happened. It is only written down here; nothing runs inside this call.</summary>
        public void Signal(TriggerKind kind, string arg, DateTime utcNow)
        {
            if (kind == TriggerKind.Lock) _games.Locked(true, utcNow);
            else if (kind == TriggerKind.Unlock) _games.Locked(false, utcNow);
            if (_inAction) return;                                  // what a rule does never sets off a rule
            if (kind == TriggerKind.EventSoon) return;              // reminders come from the calendar, never from outside
            if (utcNow < _pausedUntil) return;
            if ((kind == TriggerKind.MusicStart || kind == TriggerKind.MusicStop) && utcNow < _musicQuietUntil && utcNow >= _musicQuietUntil.AddSeconds(-MusicQuietSeconds)) return;
            if (_queue.Count >= MaxQueue) return;
            bool wanted = false;
            foreach (Rule r in _rules)
            {
                TriggerKind k;
                if (Live(r, out k) && k == kind) { wanted = true; break; }
            }
            if (wanted) _queue.Add(new Sig { Kind = kind, Arg = arg });
        }

        /// <summary>What is in front right now (every two seconds).</summary>
        public void Watch(bool exclusiveFullscreen, bool fullscreen, string process, int pid, DateTime utcNow)
        {
            _games.Sample(exclusiveFullscreen, fullscreen, process, pid, utcNow, (kind, name) => Signal(kind, name, utcNow));
        }

        /// <summary>The clock. Costs a few comparisons. True when something waits to be carried out.</summary>
        public bool Tick(DateTime utcNow)
        {
            DateTime last = _lastTick;
            _lastTick = utcNow;
            // the clock was set back while the rules rest: the rest still ends ten minutes from now at the latest
            if (utcNow < last && _pausedUntil > utcNow.AddMinutes(PauseMinutes)) _pausedUntil = utcNow.AddMinutes(PauseMinutes);
            List<string> due = _daily.Tick(utcNow);
            if (due != null) foreach (string time in due) Signal(TriggerKind.DailyTime, time, utcNow);
            if (_maxLead >= 0 && (utcNow >= _nextEventCheck || utcNow < last)) CheckEvents(utcNow);
            return _queue.Count > 0;
        }

        /// <summary>Once a minute: which events are close enough for which reminder rule. Once per rule, occurrence and start time.</summary>
        private void CheckEvents(DateTime utcNow)
        {
            _nextEventCheck = utcNow.AddSeconds(EventCheckSeconds);
            if (_events == null || utcNow < _pausedUntil) return;
            IList<CalendarEvent> events;
            // from a minute back: an event that started within the last minute still counts for "at the start"
            try { events = _events(utcNow.AddMinutes(-1), utcNow.AddMinutes(_maxLead + 1)); }
            catch (Exception) { return; }
            if (events == null || events.Count == 0) return;

            var old = new List<string>();
            foreach (KeyValuePair<string, DateTime> kv in _reminded) if (kv.Value < utcNow.AddHours(-2) || kv.Value > utcNow.AddDays(2)) old.Add(kv.Key);
            foreach (string k in old) _reminded.Remove(k);

            foreach (Rule r in _rules)
            {
                TriggerKind kind;
                int lead;
                if (!Live(r, out kind) || kind != TriggerKind.EventSoon || !RuleCheck.TryLead(r.WhenArg, out lead)) continue;
                foreach (CalendarEvent e in events)
                {
                    if (e == null || e.AllDay) continue;
                    DateTime at = e.StartUtc.AddMinutes(-lead);
                    if (at > utcNow)
                    {
                        // not yet: look again at that very moment, so no reminder falls between two looks
                        if (at < _nextEventCheck) _nextEventCheck = at;
                        continue;
                    }
                    bool due = lead == 0 ? utcNow < e.StartUtc.AddMinutes(1) : e.StartUtc > utcNow;
                    if (!due) continue;
                    string key = r.Id + "\n" + ReminderText.Key(e) + "\n" + e.StartUtc.Ticks;
                    if (_reminded.ContainsKey(key)) continue;
                    _reminded[key] = e.StartUtc;
                    if (_queue.Count < MaxQueue) _queue.Add(new Sig { Kind = TriggerKind.EventSoon, Only = r, Event = e });
                }
            }
        }

        /// <summary>"Run now": this rule's action once, through the same queue and guards (but not the ten seconds per rule).</summary>
        public void RunNow(Rule rule, string key)
        {
            if (rule == null || _queue.Count >= MaxQueue) return;
            _queue.Add(new Sig { Only = rule, Manual = true, Key = key ?? "" });
        }

        /// <summary>The actions to carry out now, in the order things happened; rules for the same thing in list order.</summary>
        public List<RuleRun> Drain(DateTime utcNow)
        {
            var runs = new List<RuleRun>();
            if (_queue.Count == 0) return runs;
            var sigs = new List<Sig>(_queue);
            _queue.Clear();
            foreach (Sig s in sigs)
            {
                if (s.Manual)
                {
                    if (RuleCheck.ActionState(s.Only.When, s.Only.Do, s.Only.DoArg) == RuleState.Ready) Admit(runs, s.Only, s, utcNow);
                    continue;
                }
                TriggerKind k;
                if (s.Only != null)
                {
                    if (_rules.Contains(s.Only) && Live(s.Only, out k) && k == TriggerKind.EventSoon) Admit(runs, s.Only, s, utcNow);
                    continue;
                }
                foreach (Rule r in _rules)
                {
                    if (!Live(r, out k) || k != s.Kind) continue;
                    if (k == TriggerKind.DailyTime && r.WhenArg != s.Arg) continue;
                    Admit(runs, r, s, utcNow);
                }
            }
            return runs;
        }

        private void Admit(List<RuleRun> runs, Rule r, Sig s, DateTime utcNow)
        {
            if (utcNow < _pausedUntil)
            {
                if (s.Manual) runs.Add(new RuleRun { Rule = r, Key = s.Key, Manual = true, Refused = RuleText.Paused });
                return;
            }
            // a reminder is already "once per event"; two events at the same time each get their card
            if (!s.Manual && s.Kind != TriggerKind.EventSoon)
            {
                DateTime last;
                if (_lastRun.TryGetValue(r.Id ?? "", out last) && utcNow >= last && (utcNow - last).TotalSeconds < PerRuleSeconds) return;
            }
            _runs.RemoveAll(t => t > utcNow || (utcNow - t).TotalSeconds >= WindowSeconds);
            if (_runs.Count >= MaxRunsInWindow)
            {
                // too many in one minute: something keeps going round. Everything rests for ten minutes.
                _pausedUntil = utcNow.AddMinutes(PauseMinutes);
                _tripped = true;
                _runs.Clear();
                _queue.Clear();
                if (s.Manual) runs.Add(new RuleRun { Rule = r, Key = s.Key, Manual = true, Refused = RuleText.Paused });
                return;
            }
            _runs.Add(utcNow);
            if (!s.Manual) _lastRun[r.Id ?? ""] = utcNow;
            runs.Add(new RuleRun { Rule = r, Key = s.Manual ? s.Key : (r.Id ?? ""), Arg = s.Arg, Event = s.Event, Manual = s.Manual });
        }

        /// <summary>An action is about to be carried out: whatever it causes inside the call is not a signal.</summary>
        public void BeginAction() { _inAction = true; }

        /// <summary>The action is over. A player reports its new state late, so music signals are ignored for a moment.</summary>
        public void EndAction(ActionKind kind, DateTime utcNow)
        {
            _inAction = false;
            if (kind == ActionKind.MusicPause || kind == ActionKind.MusicPlay || kind == ActionKind.MusicNext)
                _musicQuietUntil = utcNow.AddSeconds(MusicQuietSeconds);
        }
    }
}
