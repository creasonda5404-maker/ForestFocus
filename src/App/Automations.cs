using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>What is remembered about a rule's last runs. In memory only.</summary>
    internal sealed class RuleResult
    {
        public DateTime ManualUtc = DateTime.MinValue;      // when "Run now" last answered (the PC's real clock: it times a text on screen)
        public string ManualReason;                         // that answer: null = done
        public DateTime LastRanLocal = DateTime.MinValue;   // the last time it worked
        public string Problem;                              // why it could not, the last time; null once it works again
        public bool ProblemWasItsOwn;                       // that time it ran by itself (not "Run now")
    }

    /// <summary>
    /// The real hands of the automations. Only ever used in the real app: a test run gets DryRuleActions instead
    /// (see the Automations constructor). Each method is a few lines made of calls the app already uses elsewhere.
    /// </summary>
    internal sealed class RealRuleActions : IRuleActions
    {
        private readonly Controller _c;
        private readonly Action _settingChanged;

        public RealRuleActions(Controller c, Action settingChanged)
        {
            _c = c;
            _settingChanged = settingChanged;
        }

        public void About(string rule) { }

        public string MusicPause()
        {
            MediaTrack t = _c.Media.Current;
            if (t == null) return RuleText.NoPlayer;
            if (!t.Playing) return RuleText.NothingPlaying;
            _c.Media.Pause();
            return null;
        }

        public string MusicPlay()
        {
            MediaTrack t = _c.Media.Current;
            if (t == null) return RuleText.NoPlayer;
            if (t.Playing) return RuleText.AlreadyPlaying;
            _c.Media.Play();
            return null;
        }

        public string MusicNext()
        {
            MediaTrack t = _c.Media.Current;
            if (t == null) return RuleText.NoPlayer;
            if (!t.CanNext) return RuleText.NothingPlaying;
            _c.Media.Next();
            return null;
        }

        public string VolumeSet(int percent) { return AudioMixer.SetMaster(_c.Volume, percent / 100.0, null) ? null : RuleText.NoOutput; }
        public string VolumeMute(bool mute) { return AudioMixer.SetMaster(_c.Volume, null, mute) ? null : RuleText.NoOutput; }
        public string AppMute(string key, string name, bool mute) { return AudioMixer.Set(key, null, mute) ? null : RuleText.NotRunning(name); }

        public string FocusStart() { return _c.StartOrResume() ? null : RuleText.SessionRunning; }

        public string FocusPause()
        {
            if (_c.Engine.InSession && _c.Engine.IsPaused) return null; // it is paused already: nothing to do, and nothing to complain about
            return _c.PauseSession() ? null : RuleText.NoSession;
        }

        public string FocusEnd()
        {
            if (!_c.Engine.InSession) return RuleText.NoSession;
            _c.EndSession();
            return null;
        }

        public string TimerStart(int minutes, string label) { return _c.Time.StartFromRule(minutes, label); }

        public string Message(IslandNote note)
        {
            _c.Notify(note);
            return null;
        }

        /// <summary>The way a double click would. The target was checked just before (https link, or a path that exists).</summary>
        public string Open(string target)
        {
            try
            {
                Process p = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                if (p != null) p.Dispose();
                return null;
            }
            catch (Exception) { return RuleText.CouldNotOpen; }
        }

        // The same as the switch in Settings: the value, a save (the Controller then looks again at the light and the
        // lyric line), and every island refreshes.
        public string Light(bool on)
        {
            _c.Settings.EdgeGlow = on;
            return SettingSaved();
        }

        public string Lyrics(bool on)
        {
            _c.Settings.DesktopLyrics = on;
            return SettingSaved();
        }

        private string SettingSaved()
        {
            _c.SaveSettings();
            _c.Manager.RefreshAll();
            _settingChanged();
            return null;
        }

        /// <summary>The same as the theme chips in Settings.</summary>
        public string Style(string name)
        {
            _c.Settings.Theme = name;
            _c.SaveSettings();
            _c.Manager.ApplyThemeAll();
            _settingChanged();
            return null;
        }

        /// <summary>Every monitor that answers, on another thread. Never while a game is open.</summary>
        public string BrightnessSet(int percent) { return _c.Pc.SetAll(percent); }
    }

    /// <summary>
    /// Runs your automations ("when X, do Y"). The Controller tells it what happens; the engine (Core) decides which
    /// rules are due; this class carries their actions out a moment later, from the Controller's tick, and keeps the
    /// list of rules saved. In a test run nothing is carried out: every action only becomes a line in automations.log.
    /// </summary>
    internal sealed class Automations : IDisposable
    {
        /// <summary>Where the editor's "Run now" finds its answer (the rule being edited may not be saved yet).</summary>
        public const string DraftKey = "\ndraft";

        private const string BoltGlyph = "\uE945", ReminderGlyph = "\uEC92";

        private readonly Controller _c;
        private readonly RuleEngine _engine;
        private readonly IRuleActions _actions;
        private readonly Dictionary<string, RuleResult> _results = new Dictionary<string, RuleResult>();
        private readonly List<DispatcherTimer> _testTimers = new List<DispatcherTimer>();

        /// <summary>The list of rules changed, or a rule ran (its row has something new to say). UI thread.</summary>
        public event Action Changed;

        /// <summary>Counts up whenever a rule changed one of the settings (the light, the lyrics, the theme).</summary>
        public int SettingsTouched { get; private set; }

        public Automations(Controller c)
        {
            _c = c;
            _engine = new RuleEngine(TimeZoneInfo.Local, (from, to) => _c.Calendar.Between(from, to));
            // The one place that decides whether anything really happens. Never in a test run.
            _actions = TestArgs.Active
                ? (IRuleActions)new DryRuleActions(Path.Combine(c.DataDir, "automations.log"), () => TestArgs.LocalNow, n => _c.Notify(n))
                : new RealRuleActions(c, () => SettingsTouched++);
            if (TestArgs.Active) TestSetup();
            RuleCheck.Clean(Rules);
            Sync();
        }

        // ------------------------------------------------------------ the list

        public List<Rule> Rules { get { return _c.Settings.Rules; } }

        /// <summary>A calendar is connected (a reminder rule needs one).</summary>
        public bool CalendarConnected { get { return _c.Settings.Calendars.Count > 0 || TestArgs.Get("rules-calendar") == "1"; } }

        /// <summary>Battery levels are read (a battery rule needs them).</summary>
        public bool BatteryOn { get { return _c.Settings.BatteryWatch && TestArgs.Get("rules-battery") != "0"; } }

        /// <summary>The game that counts as open right now (null = none).</summary>
        public string Game { get { return _engine.Game; } }

        public bool Paused { get { return _engine.Paused(Now()); } }
        public DateTime PausedUntilLocal { get { return _engine.PausedUntilUtc.ToLocalTime(); } }

        public Rule Find(string id)
        {
            foreach (Rule r in Rules) if (r.Id == id) return r;
            return null;
        }

        /// <summary>Adds a rule at the end. False when the list is full.</summary>
        public bool Add(Rule rule)
        {
            if (rule == null || Rules.Count >= RuleCheck.MaxRules) return false;
            rule.Id = "";
            Rules.Add(rule);
            Saved();
            return true;
        }

        /// <summary>Puts a changed rule in the place of the one with the same id. False when that one is gone.</summary>
        public bool Replace(Rule rule)
        {
            int at = rule == null ? -1 : Rules.FindIndex(r => r.Id == rule.Id);
            if (at < 0) return false;
            Rules[at] = rule;
            _results.Remove(rule.Id);
            Saved();
            return true;
        }

        public void Remove(string id)
        {
            if (Rules.RemoveAll(r => r.Id == id) == 0) return;
            _results.Remove(id);
            Saved();
        }

        public void SetOn(string id, bool on)
        {
            Rule r = Find(id);
            if (r == null || r.On == on) return;
            r.On = on;
            Saved();
        }

        private void Saved()
        {
            RuleCheck.Clean(Rules);
            _c.SaveSettings();
            Sync();
            RaiseChanged();
        }

        /// <summary>Hands the list to the engine, and tells the calendar whether a rule waits for its events.</summary>
        private void Sync()
        {
            _engine.SetRules(Rules);
            _c.Calendar.KeepFresh(_engine.WantsCalendar);
        }

        public RuleResult Result(string key)
        {
            RuleResult r;
            return key != null && _results.TryGetValue(key, out r) ? r : null;
        }

        // ------------------------------------------------------------ what happens

        /// <summary>The automations' clock: the real time, or the time a test run was told it is.</summary>
        private static DateTime Now() { return TestArgs.Active ? TestArgs.UtcNow : DateTime.UtcNow; }

        /// <summary>Something happened (UI thread). Never runs an action inside this call: it is queued for the next tick.</summary>
        public void Signal(TriggerKind kind, string arg) { _engine.Signal(kind, arg, Now()); }

        /// <summary>Every two seconds: what is in front right now. Game start / end is worked out from this.</summary>
        public void Watch(bool exclusiveFullscreen, bool fullscreen, string process, int pid)
        {
            _engine.Watch(exclusiveFullscreen, fullscreen, process, pid, Now());
        }

        /// <summary>"Run now": the rule's action once, through the same queue. The answer is found under <paramref name="key"/>.</summary>
        public void RunNow(Rule rule, string key) { _engine.RunNow(rule, key); }

        /// <summary>Every tick of the Controller's timer (4 times a second): a few comparisons, unless something is due.</summary>
        public void Tick(DateTime utcNow)
        {
            if (_engine.Tick(utcNow)) Pump(utcNow);
        }

        private void Pump(DateTime utcNow)
        {
            List<RuleRun> runs = _engine.Drain(utcNow);
            foreach (RuleRun run in runs) Carry(run, utcNow);
            bool tripped = _engine.TakeTripped();
            if (tripped)
                _c.Notify(new IslandNote { Glyph = BoltGlyph, Attention = true, Title = RuleText.PausedTitle, Line = RuleText.PausedLine, Short = RuleText.PausedTitle, Seconds = 6 });
            if (runs.Count > 0 || tripped) RaiseChanged();
        }

        /// <summary>
        /// Is there a file or folder with this path. The disk is asked on another thread and waited for only a
        /// moment: a drive that is asleep or a network drive that is gone must not hold up the island ("not found").
        /// </summary>
        private static bool Exists(string path)
        {
            try
            {
                Task<bool> ask = Task.Run(() => File.Exists(path) || Directory.Exists(path));
                return ask.Wait(1500) && ask.Result;
            }
            catch (Exception) { return false; }
        }

        private void Carry(RuleRun run, DateTime utcNow)
        {
            Rule r = run.Rule;
            ActionKind kind;
            if (!RuleCheck.TryAction(r.Do, out kind)) return;
            string when = RuleText.When(r.When, r.WhenArg, CultureInfo.CurrentCulture);
            string reason = run.Refused;
            if (reason == null)
            {
                IslandNote note = kind == ActionKind.Message ? NoteFor(run, when, utcNow, out reason) : null;
                // nothing opens over a game that fills the screen, and it is not made up for later
                if (reason == null && kind == ActionKind.Open && _c.Exclusive) reason = RuleText.GameInFront;
                // a monitor is never talked to while a game is open (some blink for a moment), and it is not made up for later
                if (reason == null && kind == ActionKind.BrightnessSet) reason = _c.Pc.Refusal;
                if (reason == null)
                {
                    _engine.BeginAction();
                    try
                    {
                        _actions.About(when);
                        reason = RuleRunner.Run(_actions, kind, r.DoArg, note, Exists);
                    }
                    catch (Exception) { reason = RuleText.CouldNot; }
                    finally { _engine.EndAction(kind, Now()); }
                }
            }

            RuleResult res;
            if (!_results.TryGetValue(run.Key, out res)) _results[run.Key] = res = new RuleResult();
            if (run.Manual) { res.ManualUtc = DateTime.UtcNow; res.ManualReason = reason; }
            if (reason == null) { res.LastRanLocal = utcNow.ToLocalTime(); res.Problem = null; }
            else { res.Problem = reason; res.ProblemWasItsOwn = !run.Manual; }
        }

        /// <summary>The card of a message action: the owner's own text, or (a calendar reminder) the event's name and when it starts.</summary>
        private IslandNote NoteFor(RuleRun run, string when, DateTime utcNow, out string reason)
        {
            reason = null;
            Rule r = run.Rule;
            if (r.When != TriggerKind.EventSoon.ToString())
            {
                string text = (r.DoArg ?? "").Trim();
                return new IslandNote { Glyph = BoltGlyph, Title = text, Line = when, Short = RuleText.Cut(text, 26), Seconds = 5 };
            }
            CalendarEvent e = run.Event;
            if (e == null)
            {
                // "Run now" on a reminder: the next event that has a time, within a week
                try { e = ReminderText.Next(_c.Calendar.Between(utcNow, utcNow.AddDays(7)), utcNow); }
                catch (Exception) { e = null; }
                if (e == null) { reason = RuleText.NoEvent; return null; }
            }
            DateTime start = DateTime.SpecifyKind(e.StartUtc, DateTimeKind.Utc);
            var note = new IslandNote
            {
                Glyph = ReminderGlyph,
                Title = ReminderText.Title(e.Title),
                Line = ReminderText.Line(start, utcNow),
                Short = ReminderText.Short(e.Title, start.ToLocalTime(), CultureInfo.CurrentCulture),
                Seconds = 6,
                Key = "event:" + ReminderText.Key(e),
                // five minutes after the start it is not worth showing any more (counted on the real clock, which is the one the cards use)
                UntilUtc = DateTime.UtcNow + (start.AddMinutes(5) - utcNow),
            };
            // a reminder that had to wait behind a game says how things stand when it finally shows
            note.StillTrue = n => { n.Line = ReminderText.Line(start, Now()); return true; };
            return note;
        }

        private void RaiseChanged() { Action h = Changed; if (h != null) h(); }

        // ------------------------------------------------------------ test runs only

        /// <summary>The sample programs for the editor's list (--rules-apps=Discord;Spotify), or null in the real app.</summary>
        public List<KeyValuePair<string, string>> TestPrograms()
        {
            string apps = TestArgs.Get("rules-apps");
            if (!TestArgs.Active) return null;
            var list = new List<KeyValuePair<string, string>>();
            if (apps != null)
                foreach (string a in apps.Split(';'))
                    if (a.Trim().Length > 0) list.Add(new KeyValuePair<string, string>(a.Trim().ToLowerInvariant().Replace(" ", ""), a.Trim()));
            return list;
        }

        /// <summary>--rules-demo=N starts with N sample rules; --signal=KIND[:ARG][@MS];... raises signals as if they had happened.</summary>
        private void TestSetup()
        {
            int n;
            if (int.TryParse(TestArgs.Get("rules-demo") ?? "", NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
            {
                List<Rule> demo = DemoRules();
                Rules.Clear();
                for (int i = 0; i < n && i < RuleCheck.MaxRules; i++) Rules.Add(demo[i % demo.Count].Copy()); // past the last sample they repeat
            }
            foreach (string one in (TestArgs.Get("signal") ?? "").Split(';'))
            {
                string s = one.Trim();
                int ms = 1000;
                int at = s.LastIndexOf('@');
                if (at > 0 && int.TryParse(s.Substring(at + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out ms)) s = s.Substring(0, at);
                int colon = s.IndexOf(':');
                string arg = colon > 0 ? s.Substring(colon + 1) : null;
                TriggerKind kind;
                if (!RuleCheck.TryTrigger(colon > 0 ? s.Substring(0, colon) : s, out kind)) continue;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(1, ms)) };
                timer.Tick += (o, e) => { timer.Stop(); Signal(kind, arg); };
                _testTimers.Add(timer);
                timer.Start();
            }
        }

        private static List<Rule> DemoRules()
        {
            Func<bool, string, string, string, string, Rule> rule = (on, when, whenArg, does, doArg) => new Rule { Id = "", On = on, When = when, WhenArg = whenArg, Do = does, DoArg = doArg };
            return new List<Rule>
            {
                rule(true, "GameStart", "", "FocusPause", ""),
                rule(true, "EventSoon", "10", "Message", ""),
                rule(false, "DailyTime", "23:00", "Message", "Time to sleep"),
                rule(true, "SessionEnd", "", "Open", @"D:\School\Shared\Documents\Study plans\Semester 2\week-14-revision-checklist.pdf"),
                rule(true, "MusicStop", "", "Teleport", ""),
                rule(true, "Unlock", "", "Message", ""),
                rule(true, "BatteryLow", "", "Message", "Charge the headset before the ranked match starts tonight"),
                rule(true, "Lock", "", "MusicPause", ""),
                rule(true, "BreakStart", "", "AppMute", "discord|Discord"),
                rule(true, "Unlock", "", "MusicPlay", ""),
                rule(true, "GameEnd", "", "Style", "Meadow"),
                rule(true, "SessionStart", "", "LyricsOff", ""),
                rule(true, "DailyTime", "07:30", "LightOn", ""),
                rule(true, "BreakEnd", "", "AppUnmute", "discord|Discord"),
                rule(true, "MusicStart", "", "VolumeSet", "30"),
                rule(true, "MusicStop", "", "MusicNext", ""),
                rule(true, "Lock", "", "VolumeMute", ""),
                rule(true, "Unlock", "", "VolumeUnmute", ""),
                rule(true, "MusicStart", "", "LyricsOn", ""),
                rule(true, "SessionEnd", "", "LightOff", ""),
                rule(true, "BreakEnd", "", "FocusStart", ""),
                rule(true, "GameStart", "", "FocusEnd", ""),
            };
        }

        public void Dispose()
        {
            foreach (DispatcherTimer t in _testTimers) t.Stop();
            _testTimers.Clear();
            Changed = null;
        }
    }
}
