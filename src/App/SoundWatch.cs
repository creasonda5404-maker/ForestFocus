using System;
using System.Threading;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// The two things about sound that are not simply read when a view asks:
    /// - Windows' notice that a sound device came, went or became the default. It is only listened for while a Mixer
    ///   view is open, and it arrives on a thread of Windows: it is posted to the UI thread, never waited for.
    /// - the optional dot on the small island while a program uses the microphone: looked up every five seconds on
    ///   a background thread, and only while that setting is on. With the setting off nothing runs at all.
    /// Nothing here changes the PC's sound.
    /// </summary>
    internal sealed class SoundWatch : IDisposable
    {
        private const int MicCheckMs = 5000;

        private readonly Controller _c;
        private readonly Dispatcher _ui;
        private CoreAudio.DeviceNotice _notice;
        private Timer _micTimer;
        private int _viewers, _noticePending, _checking;
        private bool _disposed;

        /// <summary>UI thread: the list of sound devices or the default one changed (only while a Mixer view is open).</summary>
        public event Action DevicesChanged;
        /// <summary>UI thread: what the dot on the small island shows changed, or is confirmed while it is on.</summary>
        public event Action MicChanged;

        /// <summary>A program is using the microphone right now (always false while the setting is off).</summary>
        public bool MicInUse { get; private set; }
        public bool MicMuted { get; private set; }
        /// <summary>The dot in words: "Microphone in use by Discord".</summary>
        public string MicWords { get; private set; }

        public SoundWatch(Controller c, Dispatcher ui)
        {
            _c = c;
            _ui = ui;
            MicWords = "";
            SoundDemo demo = AudioMixer.Demo;
            if (demo != null && demo.Player.Length > 0 && c.Media != null)
            {
                // test runs only (--sound-demo=...;play=Spotify.exe): a made-up song in that player, which is never looked up online
                c.Settings.LyricsOnline = false;
                c.Media.ShowSample(SampleTrack(demo.Player));
            }
            ApplySettings();
        }

        private static MediaTrack SampleTrack(string appId)
        {
            bool browser = MediaApp.IsBrowser(appId);
            return new MediaTrack
            {
                Id = "win:" + appId, App = MediaApp.Pretty(appId), Playing = true,
                Title = browser ? "Rain on the window (study mix)" : "Morning in the pines",
                Artist = browser ? "Quiet Hours" : "The Sample Leaves",
                Album = browser ? "" : "Sample album",
                DurationMs = 214000, PositionMs = 72000, // the position stands still, so two pictures of it are the same
                CanNext = true, CanPrev = true, CanSeek = true,
                Shuffle = browser ? (bool?)null : false, Repeat = browser ? null : "off",
            };
        }

        // ---------------------------------------------------------------- devices

        /// <summary>A Mixer view came on screen or left it. Windows' notice is only wanted while one is open.</summary>
        public void View(bool open)
        {
            _viewers = Math.Max(0, _viewers + (open ? 1 : -1));
            if (_viewers > 0 && _notice == null && !_disposed && AudioMixer.Demo == null)
                _notice = CoreAudio.DeviceNotice.Start(OnWindowsNotice);
            else if (_viewers == 0) StopNotice();
        }

        private void StopNotice()
        {
            CoreAudio.DeviceNotice n = _notice;
            _notice = null;
            if (n != null) n.Dispose(); // cannot hang: OnWindowsNotice never waits for this thread
        }

        /// <summary>Called by Windows on a thread of its own, often several times for one change: post once, return at once.</summary>
        private void OnWindowsNotice()
        {
            if (Interlocked.Exchange(ref _noticePending, 1) != 0) return;
            _ui.BeginInvoke(new Action(() =>
            {
                Interlocked.Exchange(ref _noticePending, 0);
                if (_notice == null || _disposed) return;
                _c.Volume.Reopen();
                Raise(DevicesChanged);
            }), DispatcherPriority.Background);
        }

        // ---------------------------------------------------------------- the microphone dot

        /// <summary>Starts or stops the five-second look at the microphone, as the setting says. UI thread.</summary>
        public void ApplySettings()
        {
            bool want = _c.Settings.MicDot && !_disposed;
            if (want && _micTimer == null) _micTimer = new Timer(o => CheckMic(), null, 0, MicCheckMs);
            else if (!want && _micTimer != null)
            {
                _micTimer.Dispose();
                _micTimer = null;
                ShowMic(false, false, "");
            }
        }

        /// <summary>
        /// Mutes or un-mutes the microphone: the Mixer's button, a shortcut and a command all come here. want null =
        /// the other way round from <paramref name="now"/>. The new mute, or null when there is no microphone or
        /// Windows did not take the change.
        /// </summary>
        public bool? MuteMic(MicState now, bool? want)
        {
            if (now == null || !now.Present) return null;
            bool to = want ?? !now.Muted;
            if (!AudioMixer.SetMicMute(to)) return null;
            LookAtMicNow();
            return to;
        }

        /// <summary>The microphone was just muted or un-muted from a view: do not wait five seconds to show it.</summary>
        public void LookAtMicNow()
        {
            if (_micTimer != null) ThreadPool.QueueUserWorkItem(o => CheckMic());
        }

        /// <summary>Background thread: everything it opens it releases again before it returns; the result is posted.</summary>
        private void CheckMic()
        {
            if (Interlocked.Exchange(ref _checking, 1) != 0) return;
            try
            {
                MicState m = AudioMixer.Mic();
                bool use = m.Present && m.Users.Count > 0;
                bool muted = m.Muted;
                string words = use ? MicText.Dot(muted, m.Users) : "";
                _ui.BeginInvoke(new Action(() => ShowMic(use, muted, words)), DispatcherPriority.Background);
            }
            catch (Exception) { }
            finally { Interlocked.Exchange(ref _checking, 0); }
        }

        private void ShowMic(bool use, bool muted, string words)
        {
            if (_micTimer == null) { use = false; muted = false; words = ""; } // the setting was switched off in the meantime
            bool same = use == MicInUse && muted == MicMuted && words == MicWords;
            if (same && !use) return;
            MicInUse = use;
            MicMuted = muted;
            MicWords = words;
            Raise(MicChanged); // also while nothing changed but the dot is on: an island that was built since then gets its dot
        }

        private static void Raise(Action h)
        {
            if (h != null) { try { h(); } catch (Exception) { } }
        }

        public void Dispose()
        {
            _disposed = true;
            if (_micTimer != null) { _micTimer.Dispose(); _micTimer = null; }
            StopNotice();
        }
    }
}
