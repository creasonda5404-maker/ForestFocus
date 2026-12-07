using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using ForestFocus.Core;
using Windows.Foundation;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace ForestFocus.App
{
    /// <summary>What one player is doing right now (a Windows media session, or Spotify's light player).</summary>
    internal sealed class MediaTrack
    {
        public string Id = "";          // "win:<app id>" or MediaHub.SpotifyId
        public string App = "";         // friendly player name
        public bool IsSpotifyLight;
        public string Title = "", Artist = "", Album = "";
        public byte[] Cover;            // encoded picture (jpg / png) or null
        public string CoverKey = "";    // changes whenever the picture does
        public double DurationMs;       // 0 = unknown
        public double PositionMs;       // at PositionUtc
        public DateTime PositionUtc = DateTime.MinValue;
        public double Rate = 1;
        public bool Playing;
        public bool Alive = true;       // false once the player closed its session
        public bool CanPlayPause = true, CanNext, CanPrev, CanSeek;
        public bool? Shuffle;           // null = this player does not offer it
        public string Repeat;           // null (not offered) | off | context | track
        public double Volume = -1;      // 0..100, the light Spotify player only
        public DateTime LastPlayedUtc = DateTime.MinValue;

        public double PositionNow(DateTime nowUtc) { return MediaTime.Extrapolate(PositionMs, PositionUtc, nowUtc, Rate, Playing, DurationMs); }
        public bool HasInfo { get { return !string.IsNullOrEmpty(Title); } }
        /// <summary>Identifies the song (not its position): changes exactly when a different track starts.</summary>
        public string TrackKey { get { return Id + "\n" + Title + "\n" + Artist + "\n" + Album; } }
    }

    /// <summary>await for Windows Runtime operations without the SDK's helper library (this app builds with the in-box compiler).</summary>
    internal static class Rt
    {
        public static Task<T> AsTask<T>(IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = new AsyncOperationCompletedHandler<T>((o, status) =>
            {
                try
                {
                    if (status == AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                    else if (status == AsyncStatus.Canceled) tcs.TrySetCanceled();
                    else tcs.TrySetException(o.ErrorCode ?? new Exception("Windows Runtime operation failed"));
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            });
            return tcs.Task;
        }

        public static Task<uint> AsTask(DataReaderLoadOperation op)
        {
            var tcs = new TaskCompletionSource<uint>();
            op.Completed = new AsyncOperationCompletedHandler<uint>((o, status) =>
            {
                try
                {
                    if (status == AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                    else if (status == AsyncStatus.Canceled) tcs.TrySetCanceled();
                    else tcs.TrySetException(o.ErrorCode ?? new Exception("Windows Runtime operation failed"));
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            });
            return tcs.Task;
        }
    }

    /// <summary>
    /// "Now playing" for the whole PC. Windows already knows what every well-behaved player is playing (Spotify, a
    /// browser tab with YouTube Music, Media Player ...) and lets apps press play / pause / next for it; this class
    /// reads that, adds Spotify's light player, and keeps ONE current track for the rest of the app. Everything here
    /// runs on the UI thread; nothing is polled.
    /// </summary>
    internal sealed class MediaHub
    {
        public const string SpotifyId = "spotify-light";

        private sealed class Src
        {
            public GlobalSystemMediaTransportControlsSession S;
            public string Aumid = "";
            public MediaTrack T;
            public TypedEventHandler<GlobalSystemMediaTransportControlsSession, MediaPropertiesChangedEventArgs> OnProps;
            public TypedEventHandler<GlobalSystemMediaTransportControlsSession, PlaybackInfoChangedEventArgs> OnPlayback;
            public TypedEventHandler<GlobalSystemMediaTransportControlsSession, TimelinePropertiesChangedEventArgs> OnTimeline;
            public int PropsVersion;
            public DateTime ResumedUtc = DateTime.MinValue;
            public bool Dead;
        }

        private readonly Dispatcher _ui;
        private string _manual = "";   // the player you switched to by hand ("" = follow whatever is playing)
        private GlobalSystemMediaTransportControlsSessionManager _mgr;
        private TypedEventHandler<GlobalSystemMediaTransportControlsSessionManager, SessionsChangedEventArgs> _onSessions;
        private TypedEventHandler<GlobalSystemMediaTransportControlsSessionManager, CurrentSessionChangedEventArgs> _onCurrent;
        private readonly List<Src> _srcs = new List<Src>();
        private Soloist _spotify;
        private readonly MediaTrack _spotifyTrack = new MediaTrack { Id = SpotifyId, App = "Spotify", IsSpotifyLight = true, Alive = false };
        private readonly CoverCache _covers = new CoverCache();
        private string _spotifyCoverUrl = "";
        private MediaTrack _current;
        private bool _started, _raisePending;

        /// <summary>Raised (UI thread, coalesced) whenever anything about the current track, its state or the list of players changed.</summary>
        public event Action Changed;

        public MediaHub(Dispatcher ui)
        {
            _ui = ui;
        }

        public MediaTrack Current { get { return _current; } }
        public bool IsPlaying { get { return _current != null && _current.Playing; } }
        /// <summary>False when Windows' media-session service could not be reached (very old or stripped-down Windows).</summary>
        public bool WindowsSessions { get; private set; }

        public void Attach(Soloist spotify)
        {
            _spotify = spotify;
            if (spotify != null) spotify.Changed += OnSpotifyChanged;
        }

        public async void Start()
        {
            if (_started) return;
            _started = true;
            try
            {
                _mgr = await Rt.AsTask(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
                _onSessions = (m, a) => _ui.BeginInvoke(new Action(SyncSessions));
                _onCurrent = (m, a) => _ui.BeginInvoke(new Action(() => { Pick(); Raise(); }));
                _mgr.SessionsChanged += _onSessions;
                _mgr.CurrentSessionChanged += _onCurrent;
                WindowsSessions = true;
                SyncSessions();
            }
            catch (Exception) { WindowsSessions = false; }
        }

        public void Stop()
        {
            try
            {
                if (_mgr != null)
                {
                    if (_onSessions != null) _mgr.SessionsChanged -= _onSessions;
                    if (_onCurrent != null) _mgr.CurrentSessionChanged -= _onCurrent;
                }
            }
            catch (Exception) { }
            foreach (Src s in _srcs) Unhook(s);
            _srcs.Clear();
            _mgr = null;
        }

        // ================================================================================ Windows media sessions

        private void SyncSessions()
        {
            if (_mgr == null) return;
            IReadOnlyList<GlobalSystemMediaTransportControlsSession> list;
            try { list = _mgr.GetSessions(); }
            catch (Exception) { return; }
            var old = new List<Src>(_srcs);
            foreach (Src s in old) Unhook(s);
            _srcs.Clear();
            var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (GlobalSystemMediaTransportControlsSession session in list)
            {
                string aumid;
                try { aumid = session.SourceAppUserModelId ?? ""; }
                catch (Exception) { continue; }
                int n;
                seen.TryGetValue(aumid, out n);
                seen[aumid] = n + 1;
                string id = "win:" + aumid + (n == 0 ? "" : "#" + n.ToString(System.Globalization.CultureInfo.InvariantCulture));
                var src = new Src { S = session, Aumid = aumid };
                Src prev = old.FirstOrDefault(o => o.T.Id == id);
                // keep what we already know about a player that is still there (no flicker while Windows reshuffles)
                src.T = prev != null ? prev.T : new MediaTrack { Id = id, App = MediaApp.Pretty(aumid) };
                src.T.Alive = true;
                if (prev != null) src.ResumedUtc = prev.ResumedUtc;
                Hook(src);
                _srcs.Add(src);
                ReadPlayback(src);
                ReadTimeline(src);
                ReadProps(src);
            }
            foreach (Src o in old) if (!_srcs.Any(s => s.T == o.T)) { o.T.Alive = false; o.T.Playing = false; }
            Pick();
            Raise();
        }

        private void Hook(Src src)
        {
            src.OnProps = (s, a) => _ui.BeginInvoke(new Action(() => { if (!src.Dead) ReadProps(src); }));
            src.OnPlayback = (s, a) => _ui.BeginInvoke(new Action(() => { if (!src.Dead) { ReadPlayback(src); Pick(); Raise(); } }));
            src.OnTimeline = (s, a) => _ui.BeginInvoke(new Action(() => { if (!src.Dead) { ReadTimeline(src); Raise(); } }));
            try
            {
                src.S.MediaPropertiesChanged += src.OnProps;
                src.S.PlaybackInfoChanged += src.OnPlayback;
                src.S.TimelinePropertiesChanged += src.OnTimeline;
            }
            catch (Exception) { }
        }

        private static void Unhook(Src src)
        {
            src.Dead = true;
            try { if (src.OnProps != null) src.S.MediaPropertiesChanged -= src.OnProps; } catch (Exception) { }
            try { if (src.OnPlayback != null) src.S.PlaybackInfoChanged -= src.OnPlayback; } catch (Exception) { }
            try { if (src.OnTimeline != null) src.S.TimelinePropertiesChanged -= src.OnTimeline; } catch (Exception) { }
        }

        private void ReadPlayback(Src src)
        {
            MediaTrack t = src.T;
            try
            {
                GlobalSystemMediaTransportControlsSessionPlaybackInfo info = src.S.GetPlaybackInfo();
                if (info == null) return;
                GlobalSystemMediaTransportControlsSessionPlaybackStatus st = info.PlaybackStatus;
                bool playing = st == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                DateTime now = DateTime.UtcNow;
                if (playing != t.Playing)
                {
                    // freeze / restart our own clock at the flip: some players do not refresh their timeline on resume
                    t.PositionMs = t.PositionNow(now);
                    t.PositionUtc = now;
                    if (playing) { src.ResumedUtc = now; Started(t); }
                }
                t.Playing = playing;
                t.Alive = st != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed;
                if (playing) t.LastPlayedUtc = now;
                GlobalSystemMediaTransportControlsSessionPlaybackControls c = info.Controls;
                if (c != null)
                {
                    t.CanPlayPause = c.IsPlayPauseToggleEnabled || c.IsPlayEnabled || c.IsPauseEnabled;
                    t.CanNext = c.IsNextEnabled;
                    t.CanPrev = c.IsPreviousEnabled;
                    t.CanSeek = c.IsPlaybackPositionEnabled;
                    bool? shuffle = info.IsShuffleActive;
                    t.Shuffle = c.IsShuffleEnabled ? (bool?)(shuffle ?? false) : null;
                    if (c.IsRepeatEnabled)
                    {
                        MediaPlaybackAutoRepeatMode? mode = info.AutoRepeatMode;
                        t.Repeat = mode == MediaPlaybackAutoRepeatMode.Track ? "track" : (mode == MediaPlaybackAutoRepeatMode.List ? "context" : "off");
                    }
                    else t.Repeat = null;
                }
                double? rate = info.PlaybackRate;
                t.Rate = rate.HasValue && rate.Value > 0.05 && rate.Value < 16 ? rate.Value : 1;
            }
            catch (Exception) { }
        }

        private void ReadTimeline(Src src)
        {
            MediaTrack t = src.T;
            try
            {
                GlobalSystemMediaTransportControlsSessionTimelineProperties tl = src.S.GetTimelineProperties();
                if (tl == null) return;
                double dur = (tl.EndTime - tl.StartTime).TotalMilliseconds;
                double pos = (tl.Position - tl.StartTime).TotalMilliseconds;
                DateTime now = DateTime.UtcNow;
                DateTime at = tl.LastUpdatedTime.UtcDateTime;
                if (at.Year < 2000 || at > now.AddSeconds(2)) at = now;       // players that never stamp their updates
                if (t.Playing && at < src.ResumedUtc) at = src.ResumedUtc;     // a stamp from before the pause would run ahead
                t.DurationMs = dur > 0 && dur < 48 * 3600 * 1000.0 ? dur : 0;
                t.PositionMs = pos > 0 ? pos : 0;
                t.PositionUtc = at;
            }
            catch (Exception) { }
        }

        private async void ReadProps(Src src)
        {
            int ver = ++src.PropsVersion;
            MediaTrack t = src.T;
            try
            {
                GlobalSystemMediaTransportControlsSessionMediaProperties p = await Rt.AsTask(src.S.TryGetMediaPropertiesAsync());
                if (ver != src.PropsVersion || src.Dead || p == null) return;
                string title = (p.Title ?? "").Trim(), artist = (p.Artist ?? "").Trim(), album = (p.AlbumTitle ?? "").Trim();
                bool newTrack = title != t.Title || artist != t.Artist || album != t.Album;
                t.Title = title;
                t.Artist = artist;
                t.Album = album;
                if (newTrack)
                {
                    // a new song starts from the top unless the player says otherwise in a moment
                    ReadTimeline(src);
                    Pick();
                    Raise();
                }
                byte[] cover = null;
                IRandomAccessStreamReference thumb = p.Thumbnail;
                if (thumb != null)
                {
                    try { cover = await ReadThumb(thumb); } catch (Exception) { cover = null; }
                }
                if (ver != src.PropsVersion || src.Dead) return;
                string key = cover == null ? "" : KeyOf(cover);
                if (cover == null && !newTrack && t.Cover != null) return; // a transient miss: keep the picture we have
                if (key != t.CoverKey)
                {
                    t.Cover = cover;
                    t.CoverKey = key;
                    Raise();
                }
                if (cover == null && newTrack) RetryCover(src, ver);
            }
            catch (Exception) { }
        }

        /// <summary>Browsers publish the picture a moment after the title: look once more shortly after a track change.</summary>
        private async void RetryCover(Src src, int ver)
        {
            await Task.Delay(900);
            if (ver == src.PropsVersion && !src.Dead && src.T.Cover == null) ReadProps(src);
        }

        private static async Task<byte[]> ReadThumb(IRandomAccessStreamReference reference)
        {
            IRandomAccessStreamWithContentType st = await Rt.AsTask(reference.OpenReadAsync());
            if (st == null) return null;
            try
            {
                ulong size = st.Size;
                if (size == 0 || size > 8 * 1024 * 1024) return null;
                var reader = new DataReader(st.GetInputStreamAt(0));
                uint got = await Rt.AsTask(reader.LoadAsync((uint)size));
                if (got == 0) return null;
                var buf = new byte[got];
                reader.ReadBytes(buf);
                return buf;
            }
            finally
            {
                var d = (object)st as IDisposable;
                if (d != null) { try { d.Dispose(); } catch (Exception) { } }
            }
        }

        private static string KeyOf(byte[] b)
        {
            unchecked
            {
                uint h = 2166136261;
                for (int i = 0; i < b.Length; i++) h = (h ^ b[i]) * 16777619;
                return b.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + h.ToString("x8");
            }
        }

        // ================================================================================ Spotify light player

        private void OnSpotifyChanged()
        {
            SoloistState s = _spotify.State;
            MediaTrack t = _spotifyTrack;
            bool live = _spotify.Ready && !s.Item.IsEmpty;
            t.Alive = live;
            t.App = "Spotify";
            if (!live)
            {
                t.Playing = false;
                t.Title = t.Artist = t.Album = "";
                t.Cover = null; t.CoverKey = ""; _spotifyCoverUrl = "";
            }
            else
            {
                t.Title = s.Item.Title;
                t.Artist = s.Item.Artist;
                t.Album = s.Item.Album;
                t.DurationMs = s.Item.DurationMs;
                t.PositionMs = s.PositionMs;
                t.PositionUtc = s.PositionUtc;
                t.Rate = s.Speed > 0.05 ? s.Speed : 1;
                bool playing = s.Playing && s.IsActive;
                if (playing) t.LastPlayedUtc = DateTime.UtcNow;
                if (playing && !t.Playing) Started(t);
                t.Playing = playing;
                t.CanPlayPause = true;
                t.CanNext = s.Can("skip_next", true);
                t.CanPrev = s.Can("skip_prev", true);
                t.CanSeek = s.Can("seek", true) && s.Item.DurationMs > 0;
                t.Shuffle = s.Shuffle;
                t.Repeat = s.Repeat;
                t.Volume = s.Volume;
                if (s.Item.CoverUrl != _spotifyCoverUrl)
                {
                    _spotifyCoverUrl = s.Item.CoverUrl;
                    byte[] have = _covers.Get(_spotifyCoverUrl, OnSpotifyCover);
                    t.Cover = have;
                    t.CoverKey = have == null ? "" : _spotifyCoverUrl;
                }
            }
            Pick();
            Raise();
        }

        private void OnSpotifyCover(string url, byte[] bytes)
        {
            if (url != _spotifyCoverUrl) return; // the song moved on while the picture was loading
            _spotifyTrack.Cover = bytes;
            _spotifyTrack.CoverKey = url;
            Raise();
        }

        // ================================================================================ which player is "the" player

        /// <summary>Every player that has something to show, the current one included.</summary>
        public List<MediaTrack> Sources()
        {
            var l = new List<MediaTrack>();
            if (_sample != null) { l.Add(_sample); return l; }
            if (_spotifyTrack.Alive) l.Add(_spotifyTrack);
            foreach (Src s in _srcs) if (s.T.Alive && (s.T.HasInfo || s.T.Playing)) l.Add(s.T);
            return l;
        }

        private MediaTrack _sample;

        /// <summary>
        /// Test runs only: a made-up player with a made-up song becomes the only one, so a picture of the Music tab
        /// never shows what the owner is listening to. Commands to it stay dry like every command of a test run.
        /// </summary>
        public void ShowSample(MediaTrack t)
        {
            if (!TestArgs.Active || t == null) return;
            _sample = t;
            Pick();
            Raise();
        }

        private void Pick()
        {
            List<MediaTrack> all = Sources();
            MediaTrack pick = null;
            if (_manual.Length > 0)
            {
                pick = all.FirstOrDefault(t => t.Id == _manual);
                if (pick == null) _manual = ""; // that player is gone: follow the music again
            }
            if (pick == null)
            {
                List<MediaTrack> playing = all.Where(t => t.Playing).ToList();
                if (playing.Count > 0)
                {
                    // the current one stays if it is still playing; else the light player; else Windows' own choice; else the newest
                    if (_current != null && playing.Contains(_current)) pick = _current;
                    else if (playing.Contains(_spotifyTrack)) pick = _spotifyTrack;
                    else
                    {
                        MediaTrack sys = SystemCurrent();
                        pick = sys != null && playing.Contains(sys) ? sys : playing.OrderByDescending(t => t.LastPlayedUtc).First();
                    }
                }
                else if (_current != null && all.Contains(_current)) pick = _current; // paused: stay put
                else if (all.Count > 0)
                {
                    MediaTrack sys = SystemCurrent();
                    pick = sys != null && all.Contains(sys) ? sys : all.OrderByDescending(t => t.LastPlayedUtc).First();
                }
            }
            _current = pick;
        }

        private MediaTrack SystemCurrent()
        {
            try
            {
                if (_mgr == null) return null;
                GlobalSystemMediaTransportControlsSession cur = _mgr.GetCurrentSession();
                if (cur == null) return null;
                string aumid = cur.SourceAppUserModelId ?? "";
                Src s = _srcs.FirstOrDefault(x => string.Equals(x.Aumid, aumid, StringComparison.OrdinalIgnoreCase));
                return s == null ? null : s.T;
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// A player just started playing. If you had switched to another player by hand and that one is silent, the
        /// island follows the music again; a hand-picked player that is itself playing is left alone.
        /// </summary>
        private void Started(MediaTrack t)
        {
            if (_manual.Length == 0 || t.Id == _manual) return;
            MediaTrack m = Sources().FirstOrDefault(x => x.Id == _manual);
            if (m == null || !m.Playing) _manual = "";
        }

        /// <summary>Choose a player by hand ("" = follow whatever is playing).</summary>
        public void SelectSource(string id)
        {
            _manual = id ?? "";
            Pick();
            Raise();
        }

        /// <summary>Steps to the next open player.</summary>
        public void CycleSource()
        {
            List<MediaTrack> all = Sources();
            if (all.Count < 2) { SelectSource(""); return; }
            int i = _current == null ? -1 : all.IndexOf(_current);
            SelectSource(all[(i + 1) % all.Count].Id);
        }

        private void Raise()
        {
            if (_raisePending) return;
            _raisePending = true;
            _ui.BeginInvoke(new Action(() =>
            {
                _raisePending = false;
                Action h = Changed;
                if (h != null) { try { h(); } catch (Exception) { } }
            }), DispatcherPriority.Background);
        }

        // ================================================================================ commands (current player)

        private Src SrcOf(MediaTrack t) { return t == null ? null : _srcs.FirstOrDefault(s => s.T == t && !s.Dead); }

        /// <summary>What a test run would have sent to a real player (see Dry).</summary>
        public static readonly List<string> DryLog = new List<string>();

        /// <summary>
        /// A test run only looks at the real players (a browser, Spotify's own program ...): it never sends one of
        /// them a command, because the owner may be listening. True = do not send; the command is kept in DryLog.
        /// </summary>
        private static bool Dry(string what)
        {
            if (!TestArgs.Active) return false;
            lock (DryLog) { if (DryLog.Count < 200) DryLog.Add(what); }
            return true;
        }

        public void PlayPause()
        {
            MediaTrack t = _current;
            if (t == null)
            {
                if (_spotify != null && _spotify.Ready) _spotify.PlayPause(); // resume what Spotify had last
                return;
            }
            if (t.IsSpotifyLight) { _spotify.PlayPause(); return; }
            Src s = SrcOf(t);
            if (s == null) return;
            if (Dry("PlayPause")) return;
            try { var sent = s.S.TryTogglePlayPauseAsync(); } catch (Exception) { }
        }

        /// <summary>Pauses the current player if it is playing. Never a toggle (for automations).</summary>
        public void Pause()
        {
            MediaTrack t = _current;
            if (t == null || !t.Playing) return;
            if (Dry("Pause")) return;
            if (t.IsSpotifyLight) { _spotify.Pause(); return; }
            Src s = SrcOf(t);
            if (s == null) return;
            try { var sent = s.S.TryPauseAsync(); } catch (Exception) { }
        }

        /// <summary>Goes on playing if the current player is paused. Never a toggle (for automations).</summary>
        public void Play()
        {
            MediaTrack t = _current;
            if (t == null || t.Playing) return;
            if (Dry("Play")) return;
            if (t.IsSpotifyLight) { _spotify.Resume(); return; }
            Src s = SrcOf(t);
            if (s == null) return;
            try { var sent = s.S.TryPlayAsync(); } catch (Exception) { }
        }

        public void Next()
        {
            MediaTrack t = _current;
            if (t == null) return;
            if (t.IsSpotifyLight) { _spotify.Next(); return; }
            Src s = SrcOf(t);
            if (s == null) return;
            if (Dry("Next")) return;
            try { var sent = s.S.TrySkipNextAsync(); } catch (Exception) { }
        }

        public void Prev()
        {
            MediaTrack t = _current;
            if (t == null) return;
            if (t.IsSpotifyLight) { _spotify.Prev(); return; }
            Src s = SrcOf(t);
            if (s == null) return;
            if (Dry("Prev")) return;
            try { var sent = s.S.TrySkipPreviousAsync(); } catch (Exception) { }
        }

        public void Seek(double ms)
        {
            MediaTrack t = _current;
            if (t == null || !t.CanSeek) return;
            if (ms < 0) ms = 0;
            if (t.DurationMs > 0 && ms > t.DurationMs - 500) ms = Math.Max(0, t.DurationMs - 500);
            t.PositionMs = ms;                 // show it at once; the player's own report follows
            t.PositionUtc = DateTime.UtcNow;
            if (t.IsSpotifyLight) { _spotify.Seek(ms); Raise(); return; }
            Src s = SrcOf(t);
            if (s == null) return;
            if (Dry("Seek")) { Raise(); return; }
            try { var sent = s.S.TryChangePlaybackPositionAsync((long)(ms * 10000.0)); } catch (Exception) { }
            Raise();
        }

        public void ToggleShuffle()
        {
            MediaTrack t = _current;
            if (t == null || !t.Shuffle.HasValue) return;
            bool want = !t.Shuffle.Value;
            if (t.IsSpotifyLight) { _spotify.SetShuffle(want); return; }
            Src s = SrcOf(t);
            if (s == null) return;
            if (Dry("Shuffle")) return;
            try { var sent = s.S.TryChangeShuffleActiveAsync(want); } catch (Exception) { }
        }

        /// <summary>off -> repeat all -> repeat one -> off</summary>
        public void CycleRepeat()
        {
            MediaTrack t = _current;
            if (t == null || t.Repeat == null) return;
            string want = t.Repeat == "off" ? "context" : (t.Repeat == "context" ? "track" : "off");
            if (t.IsSpotifyLight) { _spotify.SetRepeat(want); return; }
            Src s = SrcOf(t);
            if (s == null) return;
            MediaPlaybackAutoRepeatMode mode = want == "track" ? MediaPlaybackAutoRepeatMode.Track : (want == "context" ? MediaPlaybackAutoRepeatMode.List : MediaPlaybackAutoRepeatMode.None);
            if (Dry("Repeat")) return;
            try { var sent = s.S.TryChangeAutoRepeatModeAsync(mode); } catch (Exception) { }
        }
    }
}
