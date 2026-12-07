using System;

namespace ForestFocus.Core
{
    /// <summary>What the small island knows at one moment, for deciding its music look.</summary>
    public struct PillMoment
    {
        public string Look;           // the owner's choice (PillMusic.Sprout / Cover / CoverTitle)
        public bool HasSong;          // a player reports a song with a title
        public bool Playing;
        public double PausedSeconds;  // how long the song has been paused (0 while it plays)
        public bool HasCover;         // the song has a picture
        public bool InSession;        // a focus session (or its eye break) runs: the countdown pill wins
        public bool Attention;        // the leaf would be gold (an eye break waits, a timer card waits): the leaf shows
    }

    /// <summary>What the small island shows: narrow or wide, the cover or the leaf, the title and bars or not.</summary>
    public struct PillShow
    {
        public bool Wide;    // the wider island with the song's title and three bars
        public bool Cover;   // the album cover in the leaf's place
        public bool Music;   // a song counts (playing, or paused for less than the grace time)

        public bool Same(PillShow o) { return Wide == o.Wide && Cover == o.Cover && Music == o.Music; }
    }

    /// <summary>
    /// The small island while music plays: the owner's choice of look ("Sprout" = today's pill), which look shows at
    /// a given moment, and how wide the island is in each look. Pure rules, no window.
    /// </summary>
    public static class PillMusic
    {
        public const string Sprout = "Sprout", Cover = "Cover", CoverTitle = "CoverTitle";
        public static readonly string[] Looks = { Sprout, Cover, CoverTitle };
        public static readonly string[] Labels = { "Sprout", "Cover", "Cover and title" };

        /// <summary>A paused song keeps its look this long; then the leaf comes back.</summary>
        public const double PauseGraceSeconds = 10;

        /// <summary>An unknown or missing choice is the sprout (today's pill).</summary>
        public static string Clean(string look)
        {
            return look == Cover || look == CoverTitle ? look : Sprout;
        }

        public static PillShow Decide(PillMoment m)
        {
            var s = new PillShow();
            string look = Clean(m.Look);
            s.Music = m.HasSong && (m.Playing || (m.PausedSeconds >= 0 && m.PausedSeconds < PauseGraceSeconds));
            if (look == Sprout || !s.Music) return new PillShow { Music = s.Music };
            s.Wide = look == CoverTitle && !m.InSession;
            s.Cover = m.HasCover && !m.Attention;
            return s;
        }

        /// <summary>
        /// Width of the island in physical pixels: today's capsule, or the wide one (fixed for the look, so a new song
        /// never makes it jump). It grows a little with the display's scale, like the capsule's height.
        /// </summary>
        public static int WidthPx(bool wide, double scale)
        {
            if (!wide) return CompactIsland.WidthPx(scale);
            int w = (int)Math.Round(CompactIsland.HeightPx(scale) * 8.5);
            return w < 180 ? 180 : (w > 240 ? 240 : w);
        }

        public static double WidthDip(bool wide, double scale)
        {
            if (scale <= 0) scale = 1;
            return WidthPx(wide, scale) / scale;
        }

        /// <summary>The words a screen reader gets for the island while a song shows: "Song · Artist".</summary>
        public static string Words(string title, string artist)
        {
            title = (title ?? "").Trim();
            artist = (artist ?? "").Trim();
            if (title.Length == 0) return "";
            return artist.Length == 0 ? title : title + " · " + artist;
        }
    }

    /// <summary>
    /// How long the music on the island has been paused, as this island saw it. Nothing counts as music until the
    /// island has seen something play (a song left paused before the app started does not). A new song that arrives
    /// paused (a skip, a browser loading the next video) keeps the pause time of the one before, so the island never
    /// shrinks and grows again between two songs. A closed player is no music at once.
    /// </summary>
    public sealed class PillSongClock
    {
        private bool _seen;
        private DateTime _pausedUtc = DateTime.MinValue;

        /// <summary>live: a player is there; playing: a song plays now. 0 while it plays, else the seconds since it stopped, or -1 = no music.</summary>
        public double PausedSeconds(bool live, bool playing, DateTime nowUtc)
        {
            if (!live) { _seen = false; _pausedUtc = DateTime.MinValue; return -1; }
            if (playing) { _seen = true; _pausedUtc = DateTime.MinValue; return 0; }
            if (!_seen) return -1;
            if (_pausedUtc == DateTime.MinValue || nowUtc < _pausedUtc) _pausedUtc = nowUtc;
            return (nowUtc - _pausedUtc).TotalSeconds;
        }
    }

    /// <summary>What decides whether the loudness is read at all (it costs a little, so only while it shows).</summary>
    public struct PillNeeds
    {
        public bool Playing;     // music plays right now (not paused)
        public bool Visible;     // the island is on screen as the small pill (not the card, not the dashboard, not tucked away)
        public bool Bars;        // the wide look shows its bars
        public bool Sway;        // the leaf is shown and the owner wants it to sway
        public bool Game;        // a game is open, an exclusive full screen or a presentation runs
        public bool Reduced;     // reduced motion

        /// <summary>Read the loudness only while it moves something on screen.</summary>
        public bool Sample { get { return Playing && Visible && (Bars || Sway) && !Game && !Reduced; } }
    }

    /// <summary>
    /// The island's movement with the music: the loudness (0..1) moves three bars and the sprout's sway. Smoothing
    /// makes the bars jump up quickly and fall back slowly, and the sway widen and calm down gently.
    /// </summary>
    public sealed class PillMotion
    {
        /// <summary>The fastest the loudness is read (times per second) and the matching wait between two readings.</summary>
        public const int MaxRate = 15;
        public const int SampleMs = 67;

        /// <summary>The sway at full loudness (degrees either way) and one full swing (seconds), as the old fixed sway.</summary>
        public const double MaxSway = 9;
        public const double SwayPeriod = 3.2;

        public static readonly double[] BarGain = { 0.78, 1.0, 0.62 };
        private static readonly double[] BarFall = { 0.22, 0.34, 0.16 };
        private const double BarRise = 0.05, SwayRise = 0.25, SwayFall = 0.9;

        private readonly double[] _bars = new double[3];
        private double _sway, _phase;

        /// <summary>Each bar's height now (0 = resting, 1 = full).</summary>
        public double Bar(int i) { return _bars[i]; }
        /// <summary>How wide the sway is now (0 = still, 1 = full).</summary>
        public double SwayAmount { get { return _sway; } }
        /// <summary>Where in its swing the sprout is (0..1).</summary>
        public double Phase { get { return _phase; } set { _phase = Wrap(value); } }

        /// <summary>The sprout's angle now, in degrees (0 when still).</summary>
        public double Angle { get { return MaxSway * _sway * Math.Sin(2 * Math.PI * _phase); } }

        /// <summary>
        /// The speakers' peak (0..1, linear, as Windows reports it) as a loudness the eye follows: quieter than
        /// about -40 dB is silence, -6 dB and louder is full. Bad readings count as silence.
        /// </summary>
        public static double LevelOf(double peak)
        {
            if (double.IsNaN(peak) || double.IsInfinity(peak) || peak < 0.01) return 0;
            if (peak >= 1) return 1;
            double db = 20 * Math.Log10(peak);
            return Clamp01((db + 40) / 34.0);
        }

        /// <summary>One reading: the loudness now (0..1) and the seconds since the last one. A still phase keeps its place.</summary>
        public void Step(double level, double dt, bool movePhase)
        {
            if (double.IsNaN(level)) level = 0;
            level = Clamp01(level);
            if (double.IsNaN(dt) || dt < 0) dt = 0;
            if (dt > 0.25) dt = 0.25; // after a pause in the readings: catch up calmly, never in one jump
            for (int i = 0; i < 3; i++)
            {
                double target = Clamp01(level * BarGain[i]);
                _bars[i] = Toward(_bars[i], target, dt, target > _bars[i] ? BarRise : BarFall[i]);
            }
            double sw = Math.Pow(level, 1.3);
            _sway = Toward(_sway, sw, dt, sw > _sway ? SwayRise : SwayFall);
            if (movePhase) _phase = Wrap(_phase + dt / SwayPeriod);
        }

        /// <summary>Everything at rest: bars down, the sprout upright.</summary>
        public void Rest()
        {
            for (int i = 0; i < 3; i++) _bars[i] = 0;
            _sway = 0;
            _phase = 0;
        }

        /// <summary>A bar's height between its resting height and its full height.</summary>
        public static double BarHeight(double value, double min, double max)
        {
            return min + (max - min) * Clamp01(value);
        }

        private static double Toward(double from, double to, double dt, double seconds)
        {
            if (dt <= 0) return from;
            double k = 1 - Math.Exp(-dt / seconds);
            double v = from + (to - from) * k;
            return Math.Abs(v - to) < 0.0005 ? to : v;
        }

        private static double Wrap(double p)
        {
            if (double.IsNaN(p) || double.IsInfinity(p)) return 0;
            p = p - Math.Floor(p);
            return p >= 1 ? 0 : p;
        }

        private static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }
    }
}
