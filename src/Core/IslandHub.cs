using System;
using System.Collections.Generic;
using System.Linq;
using ForestFocus.Audio;

namespace ForestFocus.Core
{
    public enum IslandMode { Pill, Card, Dash }
    public enum CardKind { Break, Done, Milestone, Closing }

    /// <summary>
    /// Per-display presentation state. Each island has its own (independent dashboard, its own position),
    /// while every island renders the SAME shared TimerEngine.
    /// </summary>
    public sealed class IslandState
    {
        public IslandMode Mode { get; private set; }
        public IslandMode BeforeCard { get; private set; }
        public bool CardIsBreak { get; private set; }
        public CardKind Card { get; private set; }
        public DateTime CardUntilUtc { get; private set; }

        public IslandState() { Mode = IslandMode.Pill; BeforeCard = IslandMode.Pill; }

        /// <summary>Open the dashboard on THIS island only. During a break the card stays in front and the dashboard follows.</summary>
        public bool OpenDash()
        {
            if (Mode == IslandMode.Card && CardIsBreak) { BeforeCard = IslandMode.Dash; return false; }
            if (Mode == IslandMode.Dash) return false;
            Mode = IslandMode.Dash;
            return true;
        }

        public bool Collapse()
        {
            if (Mode == IslandMode.Card && CardIsBreak) { BeforeCard = IslandMode.Pill; return false; }
            if (Mode == IslandMode.Pill) return false;
            Mode = IslandMode.Pill;
            return true;
        }

        public bool ShowBreak()
        {
            if (Mode != IslandMode.Card) BeforeCard = Mode;
            bool changed = !(Mode == IslandMode.Card && CardIsBreak);
            Mode = IslandMode.Card;
            CardIsBreak = true;
            Card = CardKind.Break;
            return changed;
        }

        public bool ShowMessage(CardKind kind, DateTime untilUtc)
        {
            if (Mode != IslandMode.Card) BeforeCard = Mode;
            Mode = IslandMode.Card;
            CardIsBreak = false;
            Card = kind;
            CardUntilUtc = untilUtc;
            return true;
        }

        public bool EndCard()
        {
            if (Mode != IslandMode.Card) return false;
            CardIsBreak = false;
            Mode = BeforeCard == IslandMode.Dash ? IslandMode.Dash : IslandMode.Pill;
            return true;
        }

        /// <summary>Time-based transitions. Returns true when the mode changed.</summary>
        public bool Tick(DateTime utcNow, bool engineInBreak, bool mouseOver, bool autoCollapse, double autoCollapseSeconds, DateTime mouseLeftUtc)
        {
            if (Mode == IslandMode.Card && !CardIsBreak && utcNow > CardUntilUtc && !mouseOver) return EndCard();
            if (Mode == IslandMode.Card && CardIsBreak && !engineInBreak) return EndCard();
            if (Mode == IslandMode.Dash && autoCollapse && !mouseOver && mouseLeftUtc != DateTime.MaxValue
                && (utcNow - mouseLeftUtc).TotalSeconds > autoCollapseSeconds) return Collapse();
            return false;
        }
    }

    /// <summary>A view of the shared timer on one display.</summary>
    public interface IIslandView
    {
        string DisplayKey { get; }
        IslandState State { get; }
        void ShowBreak();
        void ShowMessage(CardKind kind, string title, string subtitle, double seconds);
        void EndBreakCard();
        void Refresh();
    }

    public interface ISoundSink
    {
        bool Play(SoundEvent e, bool preview);
    }

    /// <summary>
    /// Routes ONE TimerEngine's events to statistics, to the sound sink (exactly once per event, however many displays)
    /// and to every island view (all transition together).
    /// </summary>
    public sealed class IslandHub
    {
        public static readonly string[] Encouragements =
        {
            "20 minutes of progress \U0001F331",
            "Your effort is adding up.",
            "Beautiful focus. Take a breath.",
            "One peaceful step at a time.",
            "You've made time for yourself today.",
        };

        private readonly List<IIslandView> _views = new List<IIslandView>();
        private readonly Random _rnd = new Random();
        private bool _pendingMilestone;

        public readonly TimerEngine Engine;
        public readonly ISoundSink Sound;
        public readonly StatsStore Stats;            // may be null in tests
        public Func<AppSettings> Settings;
        public Func<bool> SuppressCards;             // e.g. while exiting
        public string BreakEncouragement { get; private set; }
        public event Action Flushed;

        public IslandHub(TimerEngine engine, ISoundSink sound, StatsStore stats, Func<AppSettings> settings)
        {
            Engine = engine;
            Sound = sound;
            Stats = stats;
            Settings = settings;
            Engine.Event += OnEngineEvent;
        }

        public IList<IIslandView> Views { get { return _views.AsReadOnly(); } }
        public void AddView(IIslandView v) { if (!_views.Contains(v)) _views.Add(v); }
        public void RemoveView(IIslandView v) { _views.Remove(v); }

        private AppSettings S { get { return Settings != null ? Settings() : new AppSettings(); } }
        private bool Quiet { get { return SuppressCards != null && SuppressCards(); } }

        public void Flush()
        {
            if (Stats != null && (Engine.InSession || Stats.HasOpenSession)) Stats.Flush(SessionTotals.From(Engine), true);
            Action f = Flushed;
            if (f != null) f();
        }

        private void Each(Action<IIslandView> a)
        {
            foreach (IIslandView v in _views.ToArray()) a(v);
        }

        public static string Human(double seconds)
        {
            long m = (long)Math.Floor(Math.Max(0, seconds) / 60);
            if (m <= 0) return seconds >= 1 ? "<1m" : "0m";
            if (m < 60) return m + "m";
            return (m / 60) + "h " + (m % 60).ToString("00") + "m";
        }

        private void OnEngineEvent(EngineEventKind k)
        {
            AppSettings s = S;
            switch (k)
            {
                case EngineEventKind.SessionStarted:
                    _pendingMilestone = false;
                    if (Stats != null) Stats.BeginSession();
                    if (s.SessionSounds) Sound.Play(SoundEvent.SessionStart, false);
                    break;

                case EngineEventKind.BreakStarted:
                    Flush();
                    BreakEncouragement = null;
                    if (s.Encouragement && !Engine.LastBreakWasManual && _rnd.Next(3) == 0)
                        BreakEncouragement = Encouragements[_rnd.Next(Encouragements.Length)];
                    Sound.Play(SoundEvent.IntervalComplete, false);           // once, not per display
                    if (!Quiet) Each(v => v.ShowBreak());                    // every island blooms together
                    break;

                case EngineEventKind.BreakCompleted:
                    Flush();
                    if (_pendingMilestone && s.MilestoneSounds)
                    {
                        _pendingMilestone = false;
                        Sound.Play(SoundEvent.HourMilestone, false);
                        if (!Quiet) Each(v => v.ShowMessage(CardKind.Milestone, MilestoneTitle(), "Beautiful work \U0001F33F", 4.5));
                    }
                    else
                    {
                        _pendingMilestone = false;
                        Sound.Play(SoundEvent.BreakComplete, false);
                        if (!Quiet) Each(v => v.ShowMessage(CardKind.Done, "Beautiful work \U0001F33F", "Back to growing \U0001F331", 2.8));
                    }
                    break;

                case EngineEventKind.BreakSkipped:
                    Flush();
                    Each(v => v.EndBreakCard());
                    break;

                case EngineEventKind.MilestoneReached:
                    if (!s.MilestoneSounds) break;
                    if (Engine.Phase == Phase.Break) { _pendingMilestone = true; break; } // celebrate as the break ends
                    Sound.Play(SoundEvent.HourMilestone, false);
                    if (!Quiet) Each(v => v.ShowMessage(CardKind.Milestone, MilestoneTitle(), "One peaceful step at a time.", 4.5));
                    break;

                case EngineEventKind.Paused:
                case EngineEventKind.Resumed:
                case EngineEventKind.IntervalReset:
                case EngineEventKind.WorkCompleted:
                case EngineEventKind.BreakDeferred:
                    Flush();
                    break;

                case EngineEventKind.SessionEnded:
                    if (Stats != null) Stats.EndSession(SessionTotals.From(Engine));
                    if (Quiet) break;
                    if (s.SessionSounds) Sound.Play(SoundEvent.SessionEnd, false);
                    double st = Engine.StudyTime().TotalSeconds;
                    string sub = "This session: " + Human(st) + " of focus";
                    if (Engine.BreaksCompleted > 0) sub += " · " + Engine.BreaksCompleted + " eye break" + (Engine.BreaksCompleted == 1 ? "" : "s");
                    string title = st >= 60 ? "You've made time for yourself today." : "Session closed. Rest well.";
                    Each(v => v.ShowMessage(CardKind.Closing, title, sub, 4.5));
                    break;
            }
            Each(v => v.Refresh()); // every island reflects the shared state immediately
        }

        private string MilestoneTitle()
        {
            int h = Engine.MilestonesReached;
            return h <= 1 ? "An hour of focused effort. Nicely done." : h + " hours of focused effort. Nicely done.";
        }
    }
}
