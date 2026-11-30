using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace ForestFocus.Core
{
    [DataContract]
    public sealed class DayStats
    {
        [DataMember] public double Study;      // seconds of active study
        [DataMember] public int Intervals;     // completed eye-care work intervals
        [DataMember] public int Breaks;        // completed eye breaks
        [DataMember] public double BreakSecs;  // seconds spent on eye breaks (kept separate from study)
    }

    [DataContract]
    public sealed class SessionRecord
    {
        [DataMember] public string Id;
        [DataMember] public string Start;  // local ISO time
        [DataMember] public string End;
        [DataMember] public double Study;
        [DataMember] public int Intervals;
        [DataMember] public int Breaks;
        [DataMember] public double BreakSecs;
        [DataMember] public bool Open;
    }

    [DataContract]
    public sealed class StatsData
    {
        [DataMember] public int Version = 1;
        [DataMember] public Dictionary<string, DayStats> Days = new Dictionary<string, DayStats>();
        [DataMember] public List<SessionRecord> Sessions = new List<SessionRecord>();
        [DataMember] public double LongestSession;
        [DataMember] public double AllTimeStudy;
        [DataMember] public int AllTimeIntervals;
        [DataMember] public int AllTimeBreaks;
        [DataMember] public double AllTimeBreakSecs;
    }

    /// <summary>Snapshot of the running session's cumulative totals.</summary>
    public struct SessionTotals
    {
        public double Study;
        public int Intervals;
        public int Breaks;
        public double BreakSecs;

        public static SessionTotals From(TimerEngine e)
        {
            return new SessionTotals
            {
                Study = e.StudyTime().TotalSeconds,
                Intervals = e.IntervalsCompleted,
                Breaks = e.BreaksCompleted,
                BreakSecs = e.BreakTime().TotalSeconds,
            };
        }
    }

    /// <summary>
    /// Local statistics. Each flush adds only the DELTA between the session's cumulative totals and what was
    /// already recorded for that session, and the day bucket + session record are written together atomically.
    /// So a crash loses at most the time since the last flush, and nothing can ever be counted twice.
    /// </summary>
    public sealed class StatsStore
    {
        private const int MaxSessions = 5000;
        private readonly string _path;
        private readonly Func<DateTime> _nowLocal;
        private SessionRecord _open;

        public StatsData Data { get; private set; }

        public StatsStore(string path, Func<DateTime> nowLocal)
        {
            _path = path;
            _nowLocal = nowLocal ?? (() => DateTime.Now);
            Data = new StatsData();
        }

        public static string Key(DateTime d) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        /// <summary>Load, then close any session left open by a crash or power loss (its flushed time is kept, once).</summary>
        public int Load()
        {
            StatsData d = JsonStore.Load<StatsData>(_path);
            Data = d ?? new StatsData();
            if (Data.Days == null) Data.Days = new Dictionary<string, DayStats>();
            if (Data.Sessions == null) Data.Sessions = new List<SessionRecord>();
            int recovered = 0;
            foreach (SessionRecord s in Data.Sessions)
            {
                if (s.Open)
                {
                    s.Open = false;
                    if (s.Study > Data.LongestSession) Data.LongestSession = s.Study;
                    if (string.IsNullOrEmpty(s.End)) s.End = s.Start;
                    recovered++;
                }
            }
            if (recovered > 0) Save();
            return recovered;
        }

        public void Save()
        {
            try { JsonStore.Save(_path, Data); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private DayStats Day(DateTime d)
        {
            string k = Key(d);
            DayStats ds;
            if (!Data.Days.TryGetValue(k, out ds))
            {
                ds = new DayStats();
                Data.Days[k] = ds;
            }
            return ds;
        }

        public void BeginSession()
        {
            if (_open != null) EndSession(new SessionTotals { Study = _open.Study, Intervals = _open.Intervals, Breaks = _open.Breaks, BreakSecs = _open.BreakSecs });
            DateTime now = _nowLocal();
            _open = new SessionRecord
            {
                Id = Guid.NewGuid().ToString("N"),
                Start = now.ToString("s", CultureInfo.InvariantCulture),
                End = now.ToString("s", CultureInfo.InvariantCulture),
                Open = true,
            };
            Data.Sessions.Add(_open);
            if (Data.Sessions.Count > MaxSessions) Data.Sessions.RemoveRange(0, Data.Sessions.Count - MaxSessions);
            Save();
        }

        public bool HasOpenSession { get { return _open != null; } }

        /// <summary>Study seconds of the running session not yet flushed to disk (may be negative after an idle rewind).</summary>
        public double PendingStudy(SessionTotals t) { return _open == null ? 0 : t.Study - _open.Study; }
        public int PendingBreaks(SessionTotals t) { return _open == null ? 0 : t.Breaks - _open.Breaks; }
        public int PendingIntervals(SessionTotals t) { return _open == null ? 0 : t.Intervals - _open.Intervals; }

        /// <summary>Record the delta since the last flush. Negative study deltas (retroactive idle pause) are applied too.</summary>
        public void Flush(SessionTotals t, bool save)
        {
            if (_open == null) return;
            DateTime now = _nowLocal();
            DayStats day = Day(now);

            double dStudy = t.Study - _open.Study;
            int dInt = t.Intervals - _open.Intervals;
            int dBrk = t.Breaks - _open.Breaks;
            double dBrkSecs = t.BreakSecs - _open.BreakSecs;

            day.Study = Math.Max(0, day.Study + dStudy);
            day.Intervals = Math.Max(0, day.Intervals + dInt);
            day.Breaks = Math.Max(0, day.Breaks + dBrk);
            day.BreakSecs = Math.Max(0, day.BreakSecs + dBrkSecs);

            Data.AllTimeStudy = Math.Max(0, Data.AllTimeStudy + dStudy);
            Data.AllTimeIntervals = Math.Max(0, Data.AllTimeIntervals + dInt);
            Data.AllTimeBreaks = Math.Max(0, Data.AllTimeBreaks + dBrk);
            Data.AllTimeBreakSecs = Math.Max(0, Data.AllTimeBreakSecs + dBrkSecs);

            _open.Study = t.Study;
            _open.Intervals = t.Intervals;
            _open.Breaks = t.Breaks;
            _open.BreakSecs = t.BreakSecs;
            _open.End = now.ToString("s", CultureInfo.InvariantCulture);

            if (save) Save();
        }

        public void EndSession(SessionTotals t)
        {
            if (_open == null) return;
            Flush(t, false);
            _open.Open = false;
            if (_open.Study > Data.LongestSession) Data.LongestSession = _open.Study;
            // Drop empty sessions (started and ended with no study) to keep history tidy.
            if (_open.Study < 1 && _open.Breaks == 0) Data.Sessions.Remove(_open);
            _open = null;
            Save();
        }

        // ---------------------------------------------------------------- queries (seconds)

        /// <summary>Recorded totals plus the not-yet-flushed part of the running session (pending).</summary>
        public double StudyOn(DateTime date, double pending)
        {
            DayStats ds;
            double v = Data.Days.TryGetValue(Key(date), out ds) ? ds.Study : 0;
            if (date.Date == _nowLocal().Date) v += pending;
            return Math.Max(0, v);
        }

        public DayStats DayOrEmpty(DateTime date)
        {
            DayStats ds;
            return Data.Days.TryGetValue(Key(date), out ds) ? ds : new DayStats();
        }

        public static DateTime WeekStart(DateTime d)
        {
            int diff = ((int)d.DayOfWeek + 6) % 7; // Monday = 0
            return d.Date.AddDays(-diff);
        }

        public double SumRange(DateTime fromInclusive, DateTime toInclusive, double pending)
        {
            double sum = 0;
            for (DateTime d = fromInclusive.Date; d <= toInclusive.Date; d = d.AddDays(1)) sum += StudyOn(d, 0);
            DateTime today = _nowLocal().Date;
            if (today >= fromInclusive.Date && today <= toInclusive.Date) sum += pending;
            return Math.Max(0, sum);
        }

        public double WeekStudy(double pending)
        {
            DateTime today = _nowLocal().Date;
            return SumRange(WeekStart(today), today, pending);
        }

        public double MonthStudy(double pending)
        {
            DateTime today = _nowLocal().Date;
            return SumRange(new DateTime(today.Year, today.Month, 1), today, pending);
        }

        public double AllTime(double pending) { return Math.Max(0, Data.AllTimeStudy + pending); }

        public double Longest(double currentSessionStudy) { return Math.Max(Data.LongestSession, currentSessionStudy); }

        public double[] LastDays(int n, double pending)
        {
            var r = new double[n];
            DateTime today = _nowLocal().Date;
            for (int i = 0; i < n; i++) r[i] = StudyOn(today.AddDays(i - (n - 1)), i == n - 1 ? pending : 0);
            return r;
        }

        public int SessionCount { get { return Data.Sessions.Count(s => !s.Open || s == _open); } }
    }
}

