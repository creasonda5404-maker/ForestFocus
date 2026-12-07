using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// The app's one loudness meter: how loud the default speakers are (Windows' own peak level; nothing is recorded).
    /// The light around the screen and the small island share it: it is opened when the first of them asks and
    /// closed when the last one is done, so there is never a second meter. Its Windows object lives in the
    /// multi-threaded apartment: call it only from worker threads (the light's thread, the island's reading timer),
    /// never from the window thread.
    /// </summary>
    internal static class Loudness
    {
        public const int Light = 1, Island = 2;

        private static readonly object Gate = new object();
        private static CoreAudio.Meter _meter;
        private static DateTime _triedUtc = DateTime.MinValue;
        private static int _users;

        /// <summary>The peak right now (0..1); 0 while there is no meter (it is looked for again every 3 s).</summary>
        public static double Peak(int who)
        {
            lock (Gate)
            {
                _users |= who;
                if (_meter == null)
                {
                    if ((DateTime.UtcNow - _triedUtc).TotalSeconds <= 3) return 0;
                    _triedUtc = DateTime.UtcNow;
                    _meter = CoreAudio.Meter.Open();
                    if (_meter == null) return 0;
                }
                double p = _meter.Peak();
                if (p >= 0) return p;
                _meter.Dispose(); // the speakers changed: open the new ones shortly
                _meter = null;
                return 0;
            }
        }

        /// <summary>This user needs no readings for now; the meter closes when nobody does.</summary>
        public static void Done(int who)
        {
            lock (Gate)
            {
                _users &= ~who;
                if (_users != 0 || _meter == null) return;
                _meter.Dispose();
                _meter = null;
            }
        }
    }

    /// <summary>
    /// Reads the loudness for the small islands, at most 15 times a second and only while at least one island asks for
    /// it (music plays, the island shows, something on it moves with the music, no game is open). A test run never
    /// listens to the PC: it gets silence, or the fixed loudness of --pill-loud=0..1.
    /// </summary>
    internal sealed class IslandPulse : IDisposable
    {
        private readonly object _gate = new object();
        private readonly Dispatcher _ui;
        private readonly HashSet<IslandWindow> _wanting = new HashSet<IslandWindow>();
        private readonly bool _test;
        private readonly double _fixed = -1;
        private Timer _timer;
        private bool _running, _disposed;

        /// <summary>A reading for the islands (window thread): the loudness 0..1.</summary>
        public event Action<double> Sampled;

        public IslandPulse(Dispatcher ui, bool test)
        {
            _ui = ui;
            _test = test;
            string f = TestArgs.Get("pill-loud");
            double v;
            if (f != null && double.TryParse(f, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) _fixed = Math.Max(0, Math.Min(1, v));
        }

        /// <summary>True when the loudness is fixed by a test switch: the sprout's swing then holds still so pictures repeat.</summary>
        public bool Fixed { get { return _fixed >= 0; } }

        /// <summary>An island asks for readings or is done with them (window thread).</summary>
        public void Want(IslandWindow who, bool on)
        {
            lock (_gate)
            {
                if (_disposed) return;
                bool changed = on ? _wanting.Add(who) : _wanting.Remove(who);
                if (!changed) return;
                bool run = _wanting.Count > 0;
                if (run == _running) return;
                _running = run;
                if (run)
                {
                    if (_timer == null) _timer = new Timer(Read, null, 0, PillMotion.SampleMs);
                    else _timer.Change(0, PillMotion.SampleMs);
                }
            }
        }

        private void Read(object state)
        {
            try
            {
                if (Stopped()) return;
                double level = _fixed >= 0 ? _fixed : (_test ? 0 : PillMotion.LevelOf(Loudness.Peak(Loudness.Island)));
                // the islands may have stopped asking while this reading was taken: then give the meter back now,
                // or it would stay open with nobody to close it
                if (Stopped()) return;
                _ui.BeginInvoke(new Action(() => { Action<double> h = Sampled; if (h != null) h(level); }), DispatcherPriority.Background);
            }
            catch (Exception) { }
        }

        /// <summary>True when nobody asks any more: the readings stop and the meter closes (here, on this worker thread).</summary>
        private bool Stopped()
        {
            lock (_gate)
            {
                if (_running && !_disposed) return false;
                if (_timer != null) _timer.Change(Timeout.Infinite, Timeout.Infinite);
                if (!_test) Loudness.Done(Loudness.Island); // inside the gate: an island asking again right now cannot be undone by this
            }
            return true;
        }

        public void Dispose()
        {
            Timer t;
            lock (_gate) { _disposed = true; _running = false; t = _timer; _timer = null; }
            if (t != null) t.Dispose();
            if (!_test) ThreadPool.QueueUserWorkItem(o => Loudness.Done(Loudness.Island));
        }
    }
}
