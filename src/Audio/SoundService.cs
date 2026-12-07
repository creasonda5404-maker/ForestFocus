using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Threading;
using ForestFocus.Core;

namespace ForestFocus.Audio
{
    /// <summary>
    /// Plays synthesized sounds through the default Windows output device (so Windows volume, mute and the
    /// chosen output device are respected). Only one sound plays at a time and the same sound cannot repeat
    /// within a short window, so alerts can never stack up or spam.
    /// </summary>
    public sealed class SoundService : IDisposable, ISoundSink
    {
        private readonly object _lock = new object();
        private readonly Dictionary<string, float[]> _cache = new Dictionary<string, float[]>();
        private SoundPlayer _player;
        private MemoryStream _stream;
        private DateTime _lastPlayUtc = DateTime.MinValue;
        private SoundEvent _lastEvent;

        public SoundTheme Theme = SoundTheme.ForestChimes;
        public double Volume = 0.6;   // 0..1, perceptual (squared)
        public bool Enabled = true;
        /// <summary>Nothing is ever played, previews included (a test run: someone may be listening to something else).</summary>
        public bool Silent;
        /// <summary>Returns true when Windows says now is not a good time (fullscreen, presentation, quiet time).</summary>
        public Func<bool> ShouldStayQuiet;

        public int PlayCount { get; private set; }
        public event Action<SoundEvent> Played;
        public int SuppressedCount { get; private set; }

        public static SoundTheme ParseTheme(string s)
        {
            if (s == "SoftMarimba") return SoundTheme.SoftMarimba;
            if (s == "MorningGarden") return SoundTheme.MorningGarden;
            return SoundTheme.ForestChimes;
        }

        public float[] Get(SoundTheme theme, SoundEvent ev)
        {
            string key = theme + "/" + ev;
            lock (_lock)
            {
                float[] s;
                if (_cache.TryGetValue(key, out s)) return s;
            }
            float[] r = SoundSynth.Render(theme, ev);
            lock (_lock) { _cache[key] = r; }
            return r;
        }

        /// <summary>Pre-render the current theme on a background thread so the first chime has no delay.</summary>
        public void WarmUp()
        {
            SoundTheme t = Theme;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { foreach (SoundEvent e in Enum.GetValues(typeof(SoundEvent))) Get(t, e); } catch { }
            });
        }

        /// <summary>Play an event sound. Previews ignore the mute switch and quiet hours (the user asked for them).</summary>
        public bool Play(SoundEvent ev, bool preview)
        {
            if (Silent) { SuppressedCount++; return false; }
            if (!preview)
            {
                if (!Enabled) { SuppressedCount++; return false; }
                Func<bool> q = ShouldStayQuiet;
                if (q != null && q()) { SuppressedCount++; return false; }
                if (ev == _lastEvent && (DateTime.UtcNow - _lastPlayUtc).TotalSeconds < 2.0) { SuppressedCount++; return false; }
            }
            double gain = Volume * Volume;
            if (gain <= 0.0001) return false;
            try
            {
                byte[] wav = SoundSynth.ToWav(Get(Theme, ev), gain);
                lock (_lock)
                {
                    StopInternal();
                    _stream = new MemoryStream(wav);
                    _player = new SoundPlayer(_stream);
                    _player.Play(); // asynchronous; replaces anything still playing
                }
                _lastEvent = ev;
                _lastPlayUtc = DateTime.UtcNow;
                PlayCount++;
                Action<SoundEvent> h = Played;
                if (h != null && !preview) h(ev);
                return true;
            }
            catch
            {
                return false; // no audio device etc. - visuals still carry the message
            }
        }

        private void StopInternal()
        {
            if (_player != null)
            {
                try { _player.Stop(); } catch { }
                _player.Dispose();
                _player = null;
            }
            if (_stream != null) { _stream.Dispose(); _stream = null; }
        }

        public void Dispose()
        {
            lock (_lock) StopInternal();
        }
    }
}
