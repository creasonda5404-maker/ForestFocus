using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.Serialization;

namespace ForestFocus.Core
{
    public enum FreeTimerState { Idle, Running, Paused, Done }

    /// <summary>The free timer as it is kept in the data folder. The end is a moment, never a count, so a restart keeps it right.</summary>
    [DataContract]
    public sealed class FreeTimerData
    {
        [DataMember] public string State;        // Idle | Running | Paused | Done
        [DataMember] public int Minutes;         // the length that was chosen
        [DataMember] public int TotalSeconds;    // that length plus every "+1 min" of this run
        [DataMember] public long EndUtcTicks;    // Running: when it ends. Done: when it ended.
        [DataMember] public double LeftSeconds;  // Paused: what is left
        [DataMember] public string Label;
        [DataMember] public bool FromRule;       // an automation started it
    }

    /// <summary>
    /// A countdown that has nothing to do with the study session: a length, an optional label, pause, "+1 min".
    /// It runs on the wall clock (the caller passes "now"), so it is still right after the app was closed.
    /// </summary>
    public sealed class FreeTimer
    {
        public const int MinMinutes = 1, MaxMinutes = 12 * 60, MaxLabel = 30;
        public const double LateHours = 24; // an end that is older than this is not told any more
        public static readonly int[] Presets = { 5, 10, 15, 25 };

        private TimeSpan _left;

        public FreeTimerState State { get; private set; }
        /// <summary>The chosen length ("Again" runs this once more).</summary>
        public int Minutes { get; private set; }
        /// <summary>This run's whole length: the chosen one plus every "+1 min".</summary>
        public TimeSpan Total { get; private set; }
        /// <summary>Running: when it ends. Done: when it ended.</summary>
        public DateTime EndUtc { get; private set; }
        public string Label { get; private set; }
        /// <summary>An automation started this run: its end does not set off automations again.</summary>
        public bool FromRule { get; private set; }

        public FreeTimer()
        {
            Minutes = 25;
            Total = TimeSpan.FromMinutes(Minutes);
            Label = "";
        }

        public static int ClampMinutes(int minutes)
        {
            return minutes < MinMinutes ? MinMinutes : (minutes > MaxMinutes ? MaxMinutes : minutes);
        }

        /// <summary>One line, no control characters, at most 30 letters.</summary>
        public static string CleanLabel(string label)
        {
            if (label == null) return "";
            var sb = new System.Text.StringBuilder();
            foreach (char c in label) sb.Append(char.IsControl(c) ? ' ' : c);
            string s = sb.ToString().Trim();
            if (s.Length > MaxLabel) s = s.Substring(0, char.IsHighSurrogate(s[MaxLabel - 1]) ? MaxLabel - 1 : MaxLabel).Trim();
            return s;
        }

        /// <summary>The next length a stepper offers: by 1 up to 10 minutes, by 5 up to an hour, by 15 after that.</summary>
        public static int Step(int minutes, int dir)
        {
            int m = ClampMinutes(minutes);
            if (dir > 0)
            {
                if (m < 10) m += 1;
                else if (m < 60) m = (m / 5 + 1) * 5;
                else m = (m / 15 + 1) * 15;
            }
            else if (dir < 0)
            {
                if (m <= 10) m -= 1;
                else if (m <= 60) m = ((m - 1) / 5) * 5;
                else m = ((m - 1) / 15) * 15;
            }
            return ClampMinutes(m);
        }

        public bool IsActive { get { return State == FreeTimerState.Running || State == FreeTimerState.Paused; } }

        /// <summary>Chooses a length. Only while nothing runs; a timer that is up counts as answered by it.</summary>
        public bool SetMinutes(int minutes)
        {
            if (IsActive) return false;
            Minutes = ClampMinutes(minutes);
            Total = TimeSpan.FromMinutes(Minutes);
            State = FreeTimerState.Idle;
            FromRule = false;
            return true;
        }

        public void SetLabel(string label) { Label = CleanLabel(label); }

        /// <summary>Starts the chosen length from the beginning (also "Again").</summary>
        public bool Start(DateTime nowUtc, bool fromRule)
        {
            if (IsActive) return false;
            Total = TimeSpan.FromMinutes(Minutes);
            EndUtc = nowUtc + Total;
            _left = Total;
            FromRule = fromRule;
            State = FreeTimerState.Running;
            return true;
        }

        public bool Pause(DateTime nowUtc)
        {
            if (State != FreeTimerState.Running) return false;
            _left = Left(nowUtc);
            State = FreeTimerState.Paused;
            return true;
        }

        public bool Resume(DateTime nowUtc)
        {
            if (State != FreeTimerState.Paused) return false;
            EndUtc = nowUtc + _left;
            State = FreeTimerState.Running;
            return true;
        }

        /// <summary>One more minute for this run. Never past twelve hours in all.</summary>
        public bool AddMinute(DateTime nowUtc)
        {
            if (!IsActive || Total.TotalMinutes + 1 > MaxMinutes) return false;
            Total += TimeSpan.FromMinutes(1);
            if (State == FreeTimerState.Running) EndUtc = (EndUtc < nowUtc ? nowUtc : EndUtc).AddMinutes(1);
            else _left += TimeSpan.FromMinutes(1);
            return true;
        }

        /// <summary>Back to the chosen length, not running. Also the answer "Done" when the time is up.</summary>
        public bool Reset()
        {
            if (State == FreeTimerState.Idle) return false;
            State = FreeTimerState.Idle;
            Total = TimeSpan.FromMinutes(Minutes);
            FromRule = false;
            return true;
        }

        public TimeSpan Left(DateTime nowUtc)
        {
            switch (State)
            {
                case FreeTimerState.Running:
                    TimeSpan t = EndUtc - nowUtc;
                    return t < TimeSpan.Zero ? TimeSpan.Zero : (t > Total ? Total : t); // a clock that was set back never shows more than the whole
                case FreeTimerState.Paused: return _left;
                case FreeTimerState.Done: return TimeSpan.Zero;
                default: return TimeSpan.FromMinutes(Minutes);
            }
        }

        /// <summary>How much is left, 1 (all of it) to 0 (time is up).</summary>
        public double Fraction(DateTime nowUtc)
        {
            if (State == FreeTimerState.Idle) return 1;
            double total = Total.TotalSeconds;
            if (total <= 0) return 0;
            double f = Left(nowUtc).TotalSeconds / total;
            return f < 0 ? 0 : (f > 1 ? 1 : f);
        }

        /// <summary>
        /// The PC's clock was moved by this much while no time passed (it was set back): a running timer keeps what it
        /// had left. True when the timer was running.
        /// </summary>
        public bool ClockMoved(TimeSpan by)
        {
            if (State != FreeTimerState.Running) return false;
            EndUtc += by;
            return true;
        }

        /// <summary>True exactly once: at the first call at or after the end.</summary>
        public bool Tick(DateTime nowUtc)
        {
            if (State != FreeTimerState.Running || nowUtc < EndUtc) return false;
            State = FreeTimerState.Done;
            _left = TimeSpan.Zero;
            return true;
        }

        public FreeTimerData ToData()
        {
            return new FreeTimerData
            {
                State = State.ToString(), Minutes = Minutes, TotalSeconds = (int)Math.Round(Total.TotalSeconds),
                EndUtcTicks = State == FreeTimerState.Running || State == FreeTimerState.Done ? EndUtc.Ticks : 0,
                LeftSeconds = State == FreeTimerState.Paused ? _left.TotalSeconds : 0, Label = Label, FromRule = FromRule,
            };
        }

        /// <summary>
        /// The timer as it was stored, seen from now. One that ended while the app was closed (or whose card was
        /// never answered) is "Done" and <paramref name="tell"/> is true: it says so once. An end older than a day
        /// is forgotten silently. Anything that cannot be understood becomes a timer at rest.
        /// </summary>
        public static FreeTimer FromData(FreeTimerData d, DateTime nowUtc, out bool tell)
        {
            tell = false;
            var t = new FreeTimer();
            if (d == null) return t;
            t.Minutes = ClampMinutes(d.Minutes <= 0 ? 25 : d.Minutes);
            t.Total = TimeSpan.FromMinutes(t.Minutes);
            t.Label = CleanLabel(d.Label);
            FreeTimerState state;
            if (string.IsNullOrEmpty(d.State) || !char.IsLetter(d.State[0]) || !Enum.TryParse(d.State, false, out state) || state == FreeTimerState.Idle) return t;

            int total = d.TotalSeconds;
            if (total < t.Minutes * 60 || total > MaxMinutes * 60) total = t.Minutes * 60;
            if (state == FreeTimerState.Paused)
            {
                if (double.IsNaN(d.LeftSeconds) || d.LeftSeconds <= 0 || d.LeftSeconds > total) return t;
                t.Total = TimeSpan.FromSeconds(total);
                t._left = TimeSpan.FromSeconds(d.LeftSeconds);
                t.FromRule = d.FromRule;
                t.State = FreeTimerState.Paused;
                return t;
            }
            if (d.EndUtcTicks <= DateTime.MinValue.Ticks || d.EndUtcTicks >= DateTime.MaxValue.Ticks) return t;
            var end = new DateTime(d.EndUtcTicks, DateTimeKind.Utc);
            if (end > nowUtc)
            {
                if (state == FreeTimerState.Done) return t; // "ended" in the future: the clock was changed
                t.Total = TimeSpan.FromSeconds(total);
                t.EndUtc = end > nowUtc + t.Total ? nowUtc + t.Total : end;
                t.FromRule = d.FromRule;
                t.State = FreeTimerState.Running;
                return t;
            }
            if ((nowUtc - end).TotalHours >= LateHours) return t;
            t.Total = TimeSpan.FromSeconds(total);
            t.EndUtc = end;
            t.FromRule = d.FromRule;
            t.State = FreeTimerState.Done;
            tell = true;
            return t;
        }
    }

    /// <summary>One lap of the stopwatch.</summary>
    public sealed class Lap
    {
        public int Number;
        public TimeSpan Time;   // this lap alone
        public TimeSpan Total;  // the stopwatch when the lap was taken
    }

    /// <summary>A stopwatch with laps. Newest lap first, 99 at most.</summary>
    public sealed class LapWatch
    {
        public const int MaxLaps = 99;

        private readonly List<Lap> _laps = new List<Lap>();
        private DateTime _startUtc;
        private TimeSpan _before;   // what was counted before the current run

        public bool Running { get; private set; }
        public IList<Lap> Laps { get { return _laps.AsReadOnly(); } }
        public bool Full { get { return _laps.Count >= MaxLaps; } }

        public TimeSpan Elapsed(DateTime nowUtc)
        {
            if (!Running) return _before;
            TimeSpan run = nowUtc - _startUtc;
            return _before + (run < TimeSpan.Zero ? TimeSpan.Zero : run);
        }

        /// <summary>True while there is something to reset.</summary>
        public bool Started { get { return Running || _before > TimeSpan.Zero || _laps.Count > 0; } }

        public bool Start(DateTime nowUtc)
        {
            if (Running) return false;
            _startUtc = nowUtc;
            Running = true;
            return true;
        }

        public bool Pause(DateTime nowUtc)
        {
            if (!Running) return false;
            _before = Elapsed(nowUtc);
            Running = false;
            return true;
        }

        /// <summary>The PC's clock was moved by this much while no time passed: a running stopwatch keeps its time.</summary>
        public void ClockMoved(TimeSpan by)
        {
            if (Running) _startUtc += by;
        }

        /// <summary>Marks a lap. Not at zero, not twice at the same moment, not past 99.</summary>
        public bool Lap(DateTime nowUtc)
        {
            TimeSpan total = Elapsed(nowUtc);
            TimeSpan last = _laps.Count == 0 ? TimeSpan.Zero : _laps[0].Total;
            if (Full || total <= last) return false;
            _laps.Insert(0, new Lap { Number = _laps.Count + 1, Time = total - last, Total = total });
            return true;
        }

        public void Reset()
        {
            Running = false;
            _before = TimeSpan.Zero;
            _laps.Clear();
        }
    }

    /// <summary>
    /// When the chime sounds while a "Time is up" card waits: at once, then a few more times, each a little
    /// further apart, the last one well within a minute. Without "repeat" only the first.
    /// </summary>
    public static class AlarmPlan
    {
        private static readonly double[] Repeats = { 0, 6, 15, 28, 45 };
        private static readonly double[] Once = { 0 };

        /// <summary>The seconds after the card came at which a chime is due.</summary>
        public static double[] Offsets(bool repeat) { return (double[])(repeat ? Repeats : Once).Clone(); }

        /// <summary>
        /// Is a chime due now? <paramref name="played"/> counts the offsets that are behind us and is moved on. Chimes
        /// that were missed (it had to stay quiet) are not made up for: one sounds, not several.
        /// </summary>
        public static bool Due(double secondsSinceShown, bool repeat, ref int played)
        {
            double[] at = repeat ? Repeats : Once;
            int passed = 0;
            while (passed < at.Length && secondsSinceShown >= at[passed]) passed++;
            if (passed <= played) return false;
            played = passed;
            return true;
        }

        /// <summary>True when no further chime will come.</summary>
        public static bool Over(bool repeat, int played) { return played >= (repeat ? Repeats : Once).Length; }
    }

    /// <summary>Every word the timer and the stopwatch say, in one place.</summary>
    public static class TimeWords
    {
        public const string UpTitle = "Time is up", Again = "Again", Done = "Done";

        /// <summary>"25 min", "1 h", "1 h 30 min".</summary>
        public static string Length(int minutes)
        {
            if (minutes < 60) return minutes.ToString(CultureInfo.InvariantCulture) + " min";
            string h = (minutes / 60).ToString(CultureInfo.InvariantCulture) + " h";
            return minutes % 60 == 0 ? h : h + " " + (minutes % 60).ToString(CultureInfo.InvariantCulture) + " min";
        }

        public static string Length(TimeSpan total) { return Length(Math.Max(1, (int)Math.Round(total.TotalMinutes))); }

        private static string Clock(DateTime local, CultureInfo culture)
        {
            culture = culture ?? CultureInfo.InvariantCulture;
            return local.ToString(culture.DateTimeFormat.ShortTimePattern, culture);
        }

        /// <summary>The line under a running timer: "until 4:13 PM · 25 min in all" (or "until 16:13 · …").</summary>
        public static string Until(DateTime endLocal, TimeSpan total, CultureInfo culture)
        {
            return "until " + Clock(endLocal, culture) + " · " + Length(total) + " in all";
        }

        public static string PausedLine(TimeSpan total) { return "paused · " + Length(total) + " in all"; }

        public static string EndedLine(DateTime endLocal, TimeSpan total, CultureInfo culture)
        {
            return "ended at " + Clock(endLocal, culture) + " · " + Length(total) + " in all";
        }

        /// <summary>The card's second line: "Report · 25 min", "25 min timer"; told late: "Report · ended at 4:13 PM".</summary>
        public static string CardLine(string label, TimeSpan total, DateTime endLocal, bool late, CultureInfo culture)
        {
            label = (label ?? "").Trim();
            if (late) return (label.Length > 0 ? label + " · ended at " : "Ended at ") + Clock(endLocal, culture);
            return label.Length > 0 ? label + " · " + Length(total) : Length(total) + " timer";
        }

        /// <summary>The few words for the combined card.</summary>
        public static string CardShort(string label)
        {
            label = (label ?? "").Trim();
            return label.Length == 0 ? "Timer is up" : RuleText.Cut("Timer: " + label, 26);
        }

        /// <summary>The stopwatch: "01:23.4", from an hour on "1:01:23.4".</summary>
        public static string Watch(TimeSpan t)
        {
            return Watch(t, 1);
        }

        /// <summary>A lap: "01:23.45".</summary>
        public static string Lap(TimeSpan t)
        {
            return Watch(t, 2);
        }

        private static string Watch(TimeSpan t, int decimals)
        {
            long unit = decimals == 1 ? TimeSpan.TicksPerSecond / 10 : TimeSpan.TicksPerSecond / 100;
            long n = Math.Max(0, t.Ticks) / unit;           // cut, never rounded up: a stopwatch does not show a time before it is reached
            long perSecond = decimals == 1 ? 10 : 100;
            long s = n / perSecond, frac = n % perSecond;
            string tail = (s % 60).ToString("00", CultureInfo.InvariantCulture) + "." + frac.ToString(decimals == 1 ? "0" : "00", CultureInfo.InvariantCulture);
            if (s >= 3600) return (s / 3600).ToString(CultureInfo.InvariantCulture) + ":" + ((s / 60) % 60).ToString("00", CultureInfo.InvariantCulture) + ":" + tail;
            return (s / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + tail;
        }

        /// <summary>What a "Start a timer" automation keeps: the minutes, then "|", then the label.</summary>
        public static string JoinRule(int minutes, string label)
        {
            return FreeTimer.ClampMinutes(minutes).ToString(CultureInfo.InvariantCulture) + "|" + FreeTimer.CleanLabel(label);
        }

        public static bool TryRule(string arg, out int minutes, out string label)
        {
            minutes = 0;
            label = "";
            arg = arg ?? "";
            int bar = arg.IndexOf('|');
            string number = bar < 0 ? arg : arg.Substring(0, bar);
            if (number.Length == 0 || number.Length > 3) return false;
            foreach (char c in number) if (c < '0' || c > '9') return false;
            minutes = int.Parse(number, CultureInfo.InvariantCulture);
            if (minutes < FreeTimer.MinMinutes || minutes > FreeTimer.MaxMinutes) return false;
            label = FreeTimer.CleanLabel(bar < 0 ? "" : arg.Substring(bar + 1));
            return true;
        }
    }
}
