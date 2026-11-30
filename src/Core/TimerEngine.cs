using System;

namespace ForestFocus.Core
{
    public enum Phase { Idle, Work, Break }

    public enum PauseReason { None, User, System, Idle }

    public enum EngineEventKind
    {
        SessionStarted,
        WorkCompleted,     // a full eye-care work interval finished (counted once)
        BreakDeferred,     // interval finished but a fullscreen app is active; break waits
        BreakStarted,      // eye break began (automatic or "Break now")
        BreakCompleted,    // eye break ran to zero (counted)
        BreakSkipped,      // eye break skipped (not counted)
        Paused,
        Resumed,
        IntervalReset,
        MilestoneReached,  // every MilestoneInterval of active study (default 60 min)
        SessionEnded,
    }

    /// <summary>
    /// Pure, UI-free state machine for the two synchronized timers:
    ///  * the eye-care countdown (Work interval -> Break -> Work ...)
    ///  * the study stopwatch (counts up only while in Work and not paused)
    /// All time comes from an injected monotonic clock, so UI tick frequency never affects accuracy.
    /// At most ONE phase transition happens per Tick, so a stalled process can never replay a backlog
    /// of reminders.
    /// </summary>
    public sealed class TimerEngine
    {
        private readonly IClock _clock;

        private TimeSpan _segStart;      // clock time at which the current running segment began
        private TimeSpan _phaseBase;     // phase time accumulated before the current segment
        private TimeSpan _studyBase;     // study time accumulated before the current segment
        private TimeSpan _breakBase;     // break time accumulated before the current segment
        private long _lastMilestone;

        public TimeSpan WorkDuration = TimeSpan.FromMinutes(20);
        public TimeSpan BreakDuration = TimeSpan.FromSeconds(20);
        public TimeSpan MilestoneInterval = TimeSpan.FromMinutes(60);
        /// <summary>If a boundary is noticed within this lateness, the next phase starts exactly at the boundary (no drift).
        /// If noticed later (e.g. the app was frozen), the next phase starts "now" so no backlog is replayed.</summary>
        public TimeSpan Grace = TimeSpan.FromSeconds(2);

        /// <summary>Returns false while a break should not be shown (e.g. fullscreen game). Null = always allowed.</summary>
        public Func<bool> BreakGate;

        public Phase Phase { get; private set; }
        public bool IsPaused { get; private set; }
        public PauseReason PauseReason { get; private set; }
        public bool BreakPending { get; private set; }
        public bool LastBreakWasManual { get; private set; }

        public int IntervalsCompleted { get; private set; }
        public int BreaksCompleted { get; private set; }
        public int BreaksSkipped { get; private set; }
        public int MilestonesReached { get; private set; }
        public DateTime SessionStartedLocal { get; private set; }

        public event Action<EngineEventKind> Event;

        public TimerEngine(IClock clock)
        {
            _clock = clock;
            Phase = Phase.Idle;
        }

        public bool IsRunning { get { return Phase != Phase.Idle && !IsPaused; } }
        public bool InSession { get { return Phase != Phase.Idle; } }
        public TimeSpan Now { get { return _clock.Now; } }

        private TimeSpan Live(TimeSpan now)
        {
            if (!IsRunning) return TimeSpan.Zero;
            TimeSpan d = now - _segStart;
            return d < TimeSpan.Zero ? TimeSpan.Zero : d;
        }

        public TimeSpan PhaseElapsed() { return _phaseBase + Live(_clock.Now); }
        public TimeSpan StudyTime() { return _studyBase + (Phase == Phase.Work ? Live(_clock.Now) : TimeSpan.Zero); }
        public TimeSpan BreakTime() { return _breakBase + (Phase == Phase.Break ? Live(_clock.Now) : TimeSpan.Zero); }
        public TimeSpan CurrentPhaseDuration { get { return Phase == Phase.Break ? BreakDuration : WorkDuration; } }

        public TimeSpan Remaining()
        {
            if (Phase == Phase.Idle) return WorkDuration;
            TimeSpan r = CurrentPhaseDuration - PhaseElapsed();
            return r < TimeSpan.Zero ? TimeSpan.Zero : r;
        }

        /// <summary>0..1 progress of the current phase.</summary>
        public double Progress()
        {
            if (Phase == Phase.Idle) return 0;
            double total = CurrentPhaseDuration.TotalMilliseconds;
            if (total <= 0) return 1;
            double p = PhaseElapsed().TotalMilliseconds / total;
            return p < 0 ? 0 : (p > 1 ? 1 : p);
        }

        private void Raise(EngineEventKind k)
        {
            Action<EngineEventKind> h = Event;
            if (h != null) h(k);
        }

        /// <summary>Accumulate the running segment up to time t (t is clamped into [segStart, now]).</summary>
        private void Fold(TimeSpan t)
        {
            if (!IsRunning) return;
            if (t < _segStart) t = _segStart;
            TimeSpan d = t - _segStart;
            _phaseBase += d;
            if (Phase == Phase.Work) _studyBase += d;
            else if (Phase == Phase.Break) _breakBase += d;
            _segStart = t;
        }

        // ---------------------------------------------------------------- commands

        public bool Start()
        {
            if (Phase != Phase.Idle) return false;
            TimeSpan now = _clock.Now;
            _phaseBase = _studyBase = _breakBase = TimeSpan.Zero;
            _lastMilestone = 0;
            IntervalsCompleted = BreaksCompleted = BreaksSkipped = MilestonesReached = 0;
            BreakPending = false;
            IsPaused = false;
            PauseReason = PauseReason.None;
            Phase = Phase.Work;
            _segStart = now;
            SessionStartedLocal = DateTime.Now;
            Raise(EngineEventKind.SessionStarted);
            return true;
        }

        /// <summary>Pause. effectiveAt (clock time) lets idle-detection pause retroactively to the last input.</summary>
        public bool Pause(PauseReason reason, TimeSpan? effectiveAt)
        {
            if (!IsRunning) return false;
            TimeSpan now = _clock.Now;
            TimeSpan t = now;
            if (effectiveAt.HasValue && effectiveAt.Value < now) t = effectiveAt.Value;
            Fold(t);
            IsPaused = true;
            PauseReason = reason == PauseReason.None ? PauseReason.User : reason;
            Raise(EngineEventKind.Paused);
            return true;
        }

        public bool Pause() { return Pause(PauseReason.User, null); }

        public bool Resume()
        {
            if (Phase == Phase.Idle || !IsPaused) return false;
            IsPaused = false;
            PauseReason = PauseReason.None;
            _segStart = _clock.Now;
            Raise(EngineEventKind.Resumed);
            return true;
        }

        /// <summary>Start when idle, otherwise toggle pause/resume.</summary>
        public void Toggle()
        {
            if (Phase == Phase.Idle) Start();
            else if (IsPaused) Resume();
            else Pause();
        }

        /// <summary>
        /// Reset = restart the eye-care work interval from its full length. Study time already earned is kept.
        /// A break in progress is cancelled (not counted). Paused state is preserved.
        /// </summary>
        public bool ResetInterval()
        {
            if (Phase == Phase.Idle) return false;
            TimeSpan now = _clock.Now;
            Fold(now);
            Phase = Phase.Work;
            _phaseBase = TimeSpan.Zero;
            BreakPending = false;
            _segStart = now;
            Raise(EngineEventKind.IntervalReset);
            return true;
        }

        /// <summary>Start an eye break immediately. Resumes if paused. A partial interval is not counted as completed.</summary>
        public bool BreakNow()
        {
            if (Phase != Phase.Work) return false;
            TimeSpan now = _clock.Now;
            Fold(now);
            if (IsPaused) { IsPaused = false; PauseReason = PauseReason.None; }
            BeginBreak(now, true);
            return true;
        }

        public bool SkipBreak()
        {
            TimeSpan now = _clock.Now;
            if (Phase == Phase.Work && BreakPending)
            {
                Fold(now);
                BreakPending = false;
                _phaseBase = TimeSpan.Zero;
                _segStart = now;
                BreaksSkipped++;
                Raise(EngineEventKind.BreakSkipped);
                return true;
            }
            if (Phase != Phase.Break) return false;
            Fold(now);
            BreaksSkipped++;
            Phase = Phase.Work;
            _phaseBase = TimeSpan.Zero;
            _segStart = now;
            Raise(EngineEventKind.BreakSkipped);
            return true;
        }

        public bool EndSession()
        {
            if (Phase == Phase.Idle) return false;
            Fold(_clock.Now);
            Phase = Phase.Idle;
            IsPaused = false;
            PauseReason = PauseReason.None;
            BreakPending = false;
            Raise(EngineEventKind.SessionEnded);
            return true;
        }

        private void BeginBreak(TimeSpan at, bool manual)
        {
            Phase = Phase.Break;
            _phaseBase = TimeSpan.Zero;
            _segStart = at;
            BreakPending = false;
            LastBreakWasManual = manual;
            Raise(EngineEventKind.BreakStarted);
        }

        // ---------------------------------------------------------------- tick

        /// <summary>Advance the state machine. Safe to call at any frequency; at most one transition per call.</summary>
        public void Tick()
        {
            if (!IsRunning) return;
            TimeSpan now = _clock.Now;

            if (Phase == Phase.Work)
            {
                TimeSpan elapsed = PhaseElapsed();
                if (elapsed >= WorkDuration)
                {
                    bool firstNotice = !BreakPending;
                    if (firstNotice)
                    {
                        IntervalsCompleted++;
                    }
                    bool allowed = BreakGate == null || BreakGate();
                    if (!allowed)
                    {
                        if (firstNotice)
                        {
                            BreakPending = true;
                            Raise(EngineEventKind.WorkCompleted);
                            Raise(EngineEventKind.BreakDeferred);
                        }
                    }
                    else
                    {
                        TimeSpan lateness = elapsed - WorkDuration;
                        TimeSpan at = (firstNotice && lateness <= Grace) ? now - lateness : now;
                        Fold(at);
                        if (firstNotice) Raise(EngineEventKind.WorkCompleted);
                        BeginBreak(at, false);
                    }
                }
            }
            else if (Phase == Phase.Break)
            {
                TimeSpan elapsed = PhaseElapsed();
                if (elapsed >= BreakDuration)
                {
                    TimeSpan lateness = elapsed - BreakDuration;
                    TimeSpan at = lateness <= Grace ? now - lateness : now;
                    Fold(at);
                    BreaksCompleted++;
                    Phase = Phase.Work;
                    _phaseBase = TimeSpan.Zero;
                    _segStart = at;
                    Raise(EngineEventKind.BreakCompleted);
                }
            }

            CheckMilestone();
        }

        private void CheckMilestone()
        {
            if (MilestoneInterval <= TimeSpan.Zero) return;
            long m = StudyTime().Ticks / MilestoneInterval.Ticks;
            if (m > _lastMilestone)
            {
                _lastMilestone = m;           // fires once even if several were crossed at once
                MilestonesReached = (int)m;
                Raise(EngineEventKind.MilestoneReached);
            }
        }
    }
}
