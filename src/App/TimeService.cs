using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using ForestFocus.Audio;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>What is kept in the data folder (time.json, beside the settings): the free timer and the reminders.</summary>
    [DataContract]
    internal sealed class TimeData
    {
        [DataMember] public FreeTimerData Timer;
        [DataMember] public List<Reminder> Reminders;
    }

    /// <summary>
    /// The free timer, the stopwatch and the reminders: one place that owns them, keeps them in the data folder,
    /// shows their cards and plays their chime. It has no timer of its own: the controller's tick calls Tick, which
    /// returns at once unless a timer runs, a card or a chime is owed, or the next reminder's moment has come.
    /// While a game is open (or anything else is in front full screen) cards and chimes are held and come once
    /// the way is free.
    /// </summary>
    internal sealed class TimeService
    {
        public const string FileName = "time.json";
        public const string ClockGlyph = "", BellGlyph = "";
        private const string TimerKey = "time:timer", ReminderKey = "time:reminder:";
        private const double LateSeconds = 60;      // told later than this, the card says when it ended
        private const double HeldLookSeconds = 2;   // while a game is open: how often a held reminder looks whether the way is free
        private const double PlanMinutes = 10;      // the longest sleep between two looks at the list (a changed time zone is noticed)
        private const int MaxHanded = 3;            // reminder cards in the line at one time; more follow as these get their turn (the line keeps six)

        private readonly Controller _c;
        private readonly string _path, _logPath;
        private readonly Dictionary<string, IslandNote> _handed = new Dictionary<string, IslandNote>(); // reminder id -> its card, waiting to get on screen

        private bool _tellTimer;            // the time is up and the card is still owed
        private IslandNote _timerNote;      // the "Time is up" card: handed over, waiting or on screen
        private bool _timerShown;
        private bool _alarmOn;
        private DateTime _alarmFromUtc;
        private int _alarmPlayed;
        private bool _held;                 // a reminder is due and waits for the game to close
        private DateTime _nextUtc = DateTime.MinValue, _plannedUtc = DateTime.MinValue, _lastTickUtc = DateTime.MinValue;
        private string _storedLabel = "";   // the timer's label as the file has it

        public FreeTimer Timer { get; private set; }
        public readonly LapWatch Watch = new LapWatch();
        public ReminderBook Reminders { get; private set; }

        /// <summary>Something the views show has changed (not raised for time passing). UI thread.</summary>
        public event Action Changed;

        public TimeService(Controller c)
        {
            _c = c;
            _path = Path.Combine(c.DataDir, FileName);
            _logPath = TestArgs.Active ? Path.Combine(c.DataDir, "time.log") : null;
            DateTime now = Now;
            TimeData d = null;
            try { d = JsonStore.Load<TimeData>(_path); } catch (Exception) { }
            if (d == null) KeepUnreadable();
            if (TestArgs.Active) d = Demo(d, now);
            bool tell;
            Timer = FreeTimer.FromData(d == null ? null : d.Timer, now, out tell);
            _storedLabel = Timer.Label;
            _tellTimer = tell;
            Reminders = new ReminderBook(d == null ? null : d.Reminders, TimeZoneInfo.Local);
            if (Reminders.Clean(now)) Save();
            if (tell) Log("timer ended while the app was closed");
        }

        /// <summary>The moment it is. A test run can set the clock (--now=...).</summary>
        public DateTime Now { get { return TestArgs.Active ? TestArgs.UtcNow : DateTime.UtcNow; } }
        public DateTime LocalNow { get { return TimeZoneInfo.ConvertTimeFromUtc(Now, Reminders.Zone); } }

        /// <summary>No card and no chime right now: a game is open, or something is in front full screen.</summary>
        public bool Quiet { get { return _c.GameOpen || _c.Busy || TestArgs.Get("time-quiet") == "1"; } }

        /// <summary>Something waits for an answer (the leaf on the small island turns gold).</summary>
        public bool Waiting { get { return Timer.State == FreeTimerState.Done || _held || Reminders.AnyWaiting; } }

        // ------------------------------------------------------------------ the tick

        public void Tick(DateTime nowUtc)
        {
            DateTime last = _lastTickUtc;
            _lastTickUtc = nowUtc;
            if (last != DateTime.MinValue && (last - nowUtc).TotalSeconds > 2) ClockSetBack(nowUtc - last);
            if (Timer.State == FreeTimerState.Running && Timer.Tick(nowUtc)) TimerEnded();
            if (!_tellTimer && !_alarmOn && _handed.Count == 0 && nowUtc < _nextUtc && nowUtc >= _plannedUtc && (_timerNote == null || _timerShown)) return;

            bool quiet = Quiet;
            if (_tellTimer) { if (!quiet) HandTimerNote(nowUtc); }
            else if (_timerNote != null && !_timerShown && quiet)
            {
                // a game opened before the card got its turn: it is taken back and comes when the way is free
                _timerNote = null;
                _c.DropNote(TimerKey);
                _tellTimer = true;
            }
            if (_alarmOn) Alarm(nowUtc);
            if (quiet && _handed.Count > 0)
            {
                foreach (string id in new List<string>(_handed.Keys)) { _c.DropNote(ReminderKey + id); Reminders.Forget(id); }
                _handed.Clear();
                _nextUtc = nowUtc;
            }
            if (nowUtc >= _nextUtc || nowUtc < _plannedUtc) LookAtReminders(nowUtc, quiet);
        }

        private void LookAtReminders(DateTime nowUtc, bool quiet)
        {
            if (quiet)
            {
                bool held = Reminders.NextUtc(nowUtc) <= nowUtc;
                _plannedUtc = nowUtc;
                _nextUtc = held ? nowUtc.AddSeconds(HeldLookSeconds) : PlanFrom(nowUtc);
                if (held != _held) { _held = held; Raise(); }
                return;
            }
            bool changed;
            List<Reminder> due = Reminders.TakeDue(nowUtc, out changed);
            bool wasHeld = _held, more = false;
            _held = false;
            foreach (Reminder r in due)
            {
                if (_handed.Count < MaxHanded) HandReminderNote(r, nowUtc);
                else { Reminders.Forget(r.Id); more = true; }  // the line of cards is short: the rest follow when these had their turn
            }
            if (changed) Save();
            Plan(nowUtc);
            if (more) _nextUtc = nowUtc.AddSeconds(HeldLookSeconds);
            if (due.Count > 0 || changed || wasHeld) Raise();
        }

        /// <summary>The PC's clock was set back (time did not pass): the timer and the stopwatch keep what they had.</summary>
        private void ClockSetBack(TimeSpan by)
        {
            Watch.ClockMoved(by);
            if (!Timer.ClockMoved(by)) return;
            Log("the clock was set back: the timer keeps its time");
            Save();
        }

        private DateTime PlanFrom(DateTime nowUtc)
        {
            DateTime next = Reminders.NextUtc(nowUtc), cap = nowUtc.AddMinutes(PlanMinutes);
            return next < cap ? next : cap;
        }

        private void Plan(DateTime nowUtc)
        {
            _plannedUtc = nowUtc;
            _nextUtc = PlanFrom(nowUtc);
        }

        // ------------------------------------------------------------------ the free timer

        private void TimerEnded()
        {
            _tellTimer = true;
            Save();
            Log("timer ended" + (Timer.Label.Length > 0 ? " \"" + Timer.Label + "\"" : "") + (Timer.FromRule ? " (started by an automation: sets off no automation)" : ""));
            // a timer that an automation started does not set automations off again: "when a timer ends, start a timer" stops after one round
            if (!Timer.FromRule) _c.Auto.Signal(TriggerKind.TimerEnd, Timer.Label);
            Raise();
        }

        private void HandTimerNote(DateTime nowUtc)
        {
            _tellTimer = false;
            if (Timer.State != FreeTimerState.Done) return;
            bool late = (nowUtc - Timer.EndUtc).TotalSeconds > LateSeconds;
            var note = new IslandNote
            {
                Glyph = ClockGlyph, Attention = true, Title = TimeWords.UpTitle,
                Line = TimeWords.CardLine(Timer.Label, Timer.Total, TimeZoneInfo.ConvertTimeFromUtc(Timer.EndUtc, Reminders.Zone), late, CultureInfo.CurrentCulture),
                Short = TimeWords.CardShort(Timer.Label), Seconds = 20, Key = TimerKey,
                Sticky = true, Action1 = TimeWords.Again, Action2 = TimeWords.Done,
            };
            note.StillTrue = n =>
            {
                if (Timer.State != FreeTimerState.Done || _timerNote != n) return false;
                if (!Quiet) return true;
                // it had to wait (pushed away, or the line was busy) and a game is open now: it comes again, chime and
                // all, once the way is free (a game in a window does not stop the line of cards by itself)
                _timerNote = null;
                _timerShown = false;
                _alarmOn = false;
                _tellTimer = true;
                return false;
            };
            note.Shown = () =>
            {
                if (_timerNote != note) return;
                Log("card: " + note.Title + " | " + note.Line + " | [" + note.Action1 + "] [" + note.Action2 + "]");
                if (_timerShown) return;        // it came back after something pushed it away: the chimes do not start over
                _timerShown = true;
                _alarmOn = true;
                _alarmFromUtc = Now;
                _alarmPlayed = 0;
            };
            note.Answer = which =>
            {
                if (_timerNote != note) return;
                Log("answer: " + (which == 1 ? note.Action1 : note.Action2));
                if (which == 1) StartTimer(); else ResetTimer();
            };
            _timerNote = note;
            _timerShown = false;
            _c.Notify(note);
        }

        private void Alarm(DateTime nowUtc)
        {
            if (Timer.State != FreeTimerState.Done || _timerNote == null) { _alarmOn = false; return; }
            bool repeat = _c.Settings.TimerSoundRepeat;
            if (AlarmPlan.Due((nowUtc - _alarmFromUtc).TotalSeconds, repeat, ref _alarmPlayed)) Chime();
            if (AlarmPlan.Over(repeat, _alarmPlayed)) _alarmOn = false;
        }

        /// <summary>The soft chime: an app sound (the owner's sound switch, volume, quiet time), never while a game is open.</summary>
        private void Chime()
        {
            if (!_c.Settings.TimerSound) { Log("chime: off in Settings"); return; }
            if (Quiet) { Log("chime: held (a game is open)"); return; }
            _c.Sound.Play(SoundEvent.TimerDone, false);
            Log("chime");
        }

        private void ClearTimerCard()
        {
            _tellTimer = false;
            _alarmOn = false;
            _timerShown = false;
            if (_timerNote == null) return;
            _timerNote = null;
            _c.DropNote(TimerKey);
        }

        /// <summary>Start, or "Again" when the time is up: the chosen length from the beginning.</summary>
        public bool StartTimer()
        {
            if (!Timer.Start(Now, false)) return false;
            ClearTimerCard();
            Save();
            Raise();
            return true;
        }

        /// <summary>One tap on a length: choose it and start.</summary>
        public bool StartTimer(int minutes)
        {
            return Timer.SetMinutes(minutes) && StartTimer();
        }

        /// <summary>The automation "Start a timer". Null = done; otherwise why not.</summary>
        public string StartFromRule(int minutes, string label)
        {
            if (Timer.IsActive) return RuleText.TimerRunning;
            // the timer that just ended still owes its "Time is up": its card with Again and Done would now act on the
            // new timer, so it becomes a plain card that closes by itself
            IslandNote ended = null;
            if (Timer.State == FreeTimerState.Done && (_tellTimer || _timerNote != null) && !Quiet)
                ended = new IslandNote
                {
                    Glyph = ClockGlyph, Attention = true, Title = TimeWords.UpTitle,
                    Line = TimeWords.CardLine(Timer.Label, Timer.Total, TimeZoneInfo.ConvertTimeFromUtc(Timer.EndUtc, Reminders.Zone), (Now - Timer.EndUtc).TotalSeconds > LateSeconds, CultureInfo.CurrentCulture),
                    Short = TimeWords.CardShort(Timer.Label), Seconds = 8, Key = TimerKey,
                };
            Timer.SetMinutes(minutes);
            Timer.SetLabel(label);
            Timer.Start(Now, true);
            ClearTimerCard();
            Save();
            Raise();
            if (ended != null) { Log("card: " + ended.Title + " | " + ended.Line + " (plain: an automation started the next timer)"); _c.Notify(ended); }
            return null;
        }

        public void PauseOrResume()
        {
            DateTime now = Now;
            if (!(Timer.State == FreeTimerState.Running ? Timer.Pause(now) : Timer.Resume(now))) return;
            Save();
            Raise();
        }

        public void AddMinute()
        {
            if (!Timer.AddMinute(Now)) return;
            Save();
            Raise();
        }

        /// <summary>Reset; also the answer "Done" when the time is up.</summary>
        public void ResetTimer()
        {
            if (!Timer.Reset()) return;
            ClearTimerCard();
            Save();
            Raise();
        }

        public void SetMinutes(int minutes)
        {
            bool wasDone = Timer.State == FreeTimerState.Done;
            if (!Timer.SetMinutes(minutes)) return;
            if (wasDone) ClearTimerCard();
            Save();
            Raise();
        }

        /// <summary>The label as it is typed. It is stored with the next thing that is stored anyway.</summary>
        public void SetLabel(string label) { Timer.SetLabel(label); }

        // ------------------------------------------------------------------ the stopwatch (not kept across a restart)

        public void WatchStartOrPause()
        {
            DateTime now = Now;
            if (Watch.Running) Watch.Pause(now); else Watch.Start(now);
            Raise();
        }

        public void WatchLap() { if (Watch.Lap(Now)) Raise(); }

        public void WatchReset() { Watch.Reset(); Raise(); }

        // ------------------------------------------------------------------ reminders

        private void HandReminderNote(Reminder r, DateTime nowUtc)
        {
            string id = r.Id;
            DateTime due = ReminderPlan.DueAt(r, nowUtc, Reminders.Zone);
            if (due == DateTime.MinValue) due = nowUtc;
            DateTime nowLocal = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, Reminders.Zone);
            var note = new IslandNote
            {
                Glyph = BellGlyph, Attention = true, Title = r.Text,
                Line = ReminderWords.CardLine(TimeZoneInfo.ConvertTimeFromUtc(due, Reminders.Zone), nowLocal, CultureInfo.CurrentCulture),
                Short = ReminderWords.CardShort(r.Text), Seconds = 20, Key = ReminderKey + id,
                Sticky = true, Action1 = ReminderWords.Snooze, Action2 = ReminderWords.Done,
            };
            note.StillTrue = n =>
            {
                if (!Reminders.IsWaiting(id)) return false;
                if (!Quiet) return true;
                // a game is open now: it is taken back and comes again, with its chime, once the way is free
                _handed.Remove(id);
                Reminders.Forget(id);
                _nextUtc = Now;
                return false;
            };
            note.Shown = () =>
            {
                Log("card: " + note.Title + " | " + note.Line + " | [" + note.Action1 + "] [" + note.Action2 + "]");
                if (!_handed.Remove(id)) return;    // it came back after something pushed it away: one chime is enough
                Chime();
            };
            note.Answer = which =>
            {
                Log("answer: " + (which == 1 ? note.Action1 : note.Action2));
                DateTime now = Now;
                if (which == 1) Reminders.Snooze(id, now); else Reminders.Done(id, now);
                AfterReminderChange(now);
            };
            _handed[id] = note;
            _c.Notify(note);
        }

        private void AfterReminderChange(DateTime nowUtc)
        {
            Save();
            Plan(nowUtc);
            Raise();
        }

        private void DropReminderCard(string id)
        {
            _handed.Remove(id ?? "");
            _c.DropNote(ReminderKey + id);
        }

        public bool AddReminder(Reminder r)
        {
            DateTime now = Now;
            if (!Reminders.Add(r, now)) return false;
            AfterReminderChange(now);
            return true;
        }

        public bool ChangeReminder(Reminder r)
        {
            DateTime now = Now;
            if (r == null || !Reminders.Replace(r, now)) return false;
            DropReminderCard(r.Id);
            AfterReminderChange(now);
            return true;
        }

        public void RemoveReminder(string id)
        {
            if (!Reminders.Remove(id)) return;
            DropReminderCard(id);
            AfterReminderChange(Now);
        }

        public bool SetReminderOn(string id, bool on)
        {
            DateTime now = Now;
            if (!Reminders.SetOn(id, on, now)) return false;
            DropReminderCard(id);
            AfterReminderChange(now);
            return true;
        }

        // ------------------------------------------------------------------ keeping

        private void Save()
        {
            try
            {
                JsonStore.Save(_path, new TimeData { Timer = Timer.ToData(), Reminders = Reminders.Items });
                _storedLabel = Timer.Label;
            }
            catch (Exception) { }
        }

        /// <summary>
        /// The file is there but neither it nor its backup can be read: it is kept aside (time.unreadable.json) before
        /// the next save writes over it, so reminders that might still be in it are not lost without a trace.
        /// </summary>
        private void KeepUnreadable()
        {
            try
            {
                if (!File.Exists(_path) || new FileInfo(_path).Length == 0) return;
                File.Copy(_path, Path.Combine(Path.GetDirectoryName(_path), "time.unreadable.json"), true);
                Log("time.json could not be read: kept as time.unreadable.json");
            }
            catch (Exception) { }
        }

        /// <summary>A label that was typed since the last save goes into the file with the app's last breath; nothing else is written here.</summary>
        public void Stop()
        {
            if (Timer.Label != _storedLabel) Save();
        }

        private void Raise()
        {
            Action h = Changed;
            if (h != null) h();
        }

        /// <summary>Test runs only: what would have been shown or played, one line each (time.log in the run's own data folder).</summary>
        private void Log(string line)
        {
            if (_logPath == null) return;
            try { File.AppendAllText(_logPath, TestArgs.LocalNow.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + line + Environment.NewLine); }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ test runs: sample data

        /// <summary>
        /// --timer-demo=STATE;MINUTES;SECONDSLEFT;LABEL   STATE: idle, running, paused, done (ends a moment after the
        ///   start), closed (ended SECONDSLEFT seconds ago, while the app was closed)
        /// --watch-demo=LAPS[;run]                        a stopwatch with that many laps, paused (or running)
        /// --reminders-demo=N[;due]                       N sample reminders (up to 50); "due": one more that is due right now
        /// </summary>
        private TimeData Demo(TimeData d, DateTime nowUtc)
        {
            string timer = TestArgs.Get("timer-demo"), watch = TestArgs.Get("watch-demo"), rem = TestArgs.Get("reminders-demo");
            if (timer == null && watch == null && rem == null) return d;
            d = d ?? new TimeData();
            if (timer != null)
            {
                string[] p = timer.Split(';');
                int minutes, left;
                if (p.Length < 2 || !int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out minutes)) minutes = 25;
                if (p.Length < 3 || !int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out left)) left = minutes * 60;
                var t = new FreeTimerData { Minutes = minutes, TotalSeconds = minutes * 60, Label = p.Length > 3 ? p[3] : "", State = "Idle" };
                switch (p[0])
                {
                    case "running": t.State = "Running"; t.EndUtcTicks = nowUtc.AddSeconds(left).Ticks; break;
                    case "paused": t.State = "Paused"; t.LeftSeconds = left; break;
                    case "done": t.State = "Running"; t.EndUtcTicks = nowUtc.AddSeconds(0.5).Ticks; break;
                    case "closed": t.State = "Running"; t.EndUtcTicks = nowUtc.AddSeconds(-left).Ticks; break;
                }
                d.Timer = t;
            }
            if (watch != null)
            {
                string[] p = watch.Split(';');
                int laps;
                int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out laps);
                DateTime at = nowUtc.AddHours(-1);
                Watch.Start(at);
                for (int i = 0; i < laps; i++)
                {
                    at = at.AddSeconds(41.37 + (i * 37 % 23) * 1.93);
                    Watch.Lap(at);
                }
                at = at.AddSeconds(12.8);
                Watch.Pause(at);
                if (p.Length > 1 && p[1] == "run") Watch.Start(nowUtc);
            }
            if (rem != null)
            {
                string[] p = rem.Split(';');
                int n;
                int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
                DateTime local = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, TimeZoneInfo.Local);
                DateTime day = local.Date;
                int today = 1 << (int)day.DayOfWeek, later = 1 << (((int)day.DayOfWeek + 3) % 7);
                long handled = nowUtc.AddMinutes(-2).Ticks;
                var all = new List<Reminder>
                {
                    new Reminder { Text = "Stretch and drink water", On = true, Days = ReminderPlan.EveryDay, At = "16:00" },
                    new Reminder { Text = "Call the dentist", On = true, Days = 0, At = ReminderPlan.OnceText(day.AddHours(17).AddMinutes(30)) },
                    new Reminder { Text = "Take out the bins", On = true, Days = today | later, At = "19:00" },
                    new Reminder { Text = "Renew the library books", On = true, Days = 0, At = ReminderPlan.OnceText(day.AddDays(1).AddHours(9)) },
                    new Reminder { Text = "Plan the week", On = false, Days = 1, At = "18:00" },
                    new Reminder { Text = "Send the signed rental papers to the landlord and keep a copy in the tax folder", On = true, Days = 0, At = ReminderPlan.OnceText(day.AddDays(3).AddHours(10)) },
                };
                d.Reminders = new List<Reminder>();
                for (int i = 0; i < n && i < ReminderBook.Max; i++)
                {
                    Reminder r = all[i % all.Count].Copy();
                    if (i >= all.Count) r.Text = r.Text + " " + (i / all.Count + 1).ToString(CultureInfo.InvariantCulture);
                    r.Id = "demo" + i.ToString(CultureInfo.InvariantCulture);
                    r.HandledUtc = handled;
                    d.Reminders.Add(r);
                }
                if (p.Length > 1 && p[1] == "due")
                {
                    DateTime at = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0);
                    d.Reminders.Insert(0, new Reminder { Id = "due", Text = p.Length > 2 ? p[2] : "Take the pizza out of the oven", On = true, Days = 0, At = ReminderPlan.OnceText(at), HandledUtc = handled });
                }
            }
            return d;
        }
    }
}
