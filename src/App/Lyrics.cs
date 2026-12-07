using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    internal enum LyricsState
    {
        None,           // nothing is playing
        Loading,
        Synced,         // line-by-line, timed
        Plain,          // the words only, no timing
        Instrumental,
        Missing,        // looked, found nothing (or this is not a song)
        Off,            // online lookup is turned off and nothing is saved for this song
    }

    /// <summary>
    /// Finds the words for the song that is playing. Looks in its own small folder first; otherwise asks lrclib.net (a
    /// free, open lyrics library) with the song's title and artist only, and keeps the answer for next time.
    /// </summary>
    internal sealed class LyricsService
    {
        private const string Api = "https://lrclib.net/api/";
        private readonly Dispatcher _ui;
        private readonly string _dir;
        private readonly Func<AppSettings> _settings;
        private readonly DispatcherTimer _debounce;
        private MediaTrack _track;
        private string _key = "";
        private int _ver;

        public LyricsState State { get; private set; }
        public List<LrcLine> Lines = new List<LrcLine>();
        public string Plain = "";
        public string TrackKey { get { return _key; } }
        /// <summary>True once lyrics were found for the current track: a good sign that it really is a song.</summary>
        public bool Found { get { return State == LyricsState.Synced || State == LyricsState.Plain || State == LyricsState.Instrumental; } }
        public event Action Changed;

        public LyricsService(Dispatcher ui, string dataDir, Func<AppSettings> settings)
        {
            _ui = ui;
            _dir = Path.Combine(dataDir, "lyrics");
            _settings = settings;
            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _debounce.Tick += (s, e) => { _debounce.Stop(); Lookup(_ver); };
        }

        private void Set(LyricsState s)
        {
            State = s;
            Action h = Changed;
            if (h != null) { try { h(); } catch (Exception) { } }
        }

        /// <summary>Call whenever the player state changes; it only does something when a different song starts.</summary>
        public void Follow(MediaTrack t)
        {
            string key = t == null || !t.HasInfo ? "" : t.TrackKey;
            if (key == _key) return;
            _key = key;
            _track = t;
            ++_ver;
            Lines = new List<LrcLine>();
            Plain = "";
            _debounce.Stop();
            if (key.Length == 0) { Set(LyricsState.None); return; }
            Set(LyricsState.Loading);
            _debounce.Start(); // players often report the title first and the artist a moment later
        }

        /// <summary>Look again for the current song (after the online switch was turned on, for example).</summary>
        public void Retry()
        {
            if (_key.Length == 0 || State == LyricsState.Loading) return;
            ++_ver;
            Set(LyricsState.Loading);
            Lookup(_ver);
        }

        public int IndexAt(double posMs) { return State == LyricsState.Synced ? Lrc.IndexAt(Lines, posMs) : -1; }

        public string LineAt(int index) { return index >= 0 && index < Lines.Count ? Lines[index].Text : ""; }

        private sealed class Result
        {
            public LyricsState State = LyricsState.Missing;
            public List<LrcLine> Lines = new List<LrcLine>();
            public string Plain = "";
        }

        private async void Lookup(int ver)
        {
            MediaTrack t = _track;
            if (t == null || ver != _ver) return;
            bool browser = MediaApp.IsBrowser(t.Id);
            string track, who;
            LyricQuery.Clean(t.Title, t.Artist, t.Album, browser, out track, out who);
            double dur = t.DurationMs;
            // a long video or a stream in a browser is not a song: do not send its title anywhere
            bool plausible = track.Length > 0 && who.Length > 0 && (dur <= 0 ? !browser : dur >= 40000 && dur <= (browser ? 12 : 25) * 60000.0);
            // ...and neither is an ordinary video: from a browser, only what clearly is a song is ever looked up
            if (plausible && browser && !LyricQuery.SongInBrowser(t.Title, t.Artist, t.Album)) plausible = false;
            if (!plausible) { Set(LyricsState.Missing); return; }
            int secs = dur > 0 ? (int)Math.Round(dur / 1000.0) : 0;
            bool online = _settings().LyricsOnline;
            string dir = _dir;
            Result r;
            try { r = await Task.Run(() => Find(dir, track, who, secs, online)); }
            catch (Exception) { r = new Result(); }
            if (ver != _ver) return;
            Lines = r.Lines;
            Plain = r.Plain;
            Set(r.State);
        }

        // ---------------------------------------------------------------- background work (no UI, no shared state)

        private static Result Find(string dir, string track, string who, int secs, bool online)
        {
            string file = Path.Combine(dir, Hash(track.ToLowerInvariant() + "\n" + who.ToLowerInvariant() + "\n" + (secs / 4).ToString(System.Globalization.CultureInfo.InvariantCulture)) + ".json");
            try
            {
                if (File.Exists(file))
                {
                    object saved;
                    if (Json.TryParse(File.ReadAllText(file, Encoding.UTF8), out saved))
                    {
                        if (!Json.Bool(saved, "missing")) return FromRecord(saved, secs);
                        if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalDays < 3) return new Result();
                    }
                }
            }
            catch (Exception) { }
            if (!online) return new Result { State = LyricsState.Off };

            bool reached = false;
            object best = Search(track, who, secs, ref reached);
            string first = LyricQuery.PrimaryArtist(who);
            if (best == null && first != who) best = Search(track, first, secs, ref reached);
            if (best == null)
            {
                int status;
                string body = Http.GetString(Api + "get?track_name=" + Uri.EscapeDataString(track) + "&artist_name=" + Uri.EscapeDataString(first)
                    + (secs > 0 ? "&duration=" + secs.ToString(System.Globalization.CultureInfo.InvariantCulture) : ""), 7000, 600 * 1024, out status);
                if (status != 0) reached = true;
                object one;
                if (body != null && Json.TryParse(body, out one) && Json.Obj(one, "") != null && Matches(one, track, first)) best = one;
            }
            if (!reached) return new Result(); // no connection: nothing is saved, so it is tried again next time
            try
            {
                Directory.CreateDirectory(dir);
                var keep = new Dictionary<string, object>();
                if (best == null) keep["missing"] = true;
                else
                {
                    keep["trackName"] = Json.Str(best, "trackName", "");
                    keep["artistName"] = Json.Str(best, "artistName", "");
                    keep["duration"] = Json.Num(best, "duration", 0);
                    keep["instrumental"] = Json.Bool(best, "instrumental");
                    keep["syncedLyrics"] = Json.Str(best, "syncedLyrics", "");
                    keep["plainLyrics"] = Json.Str(best, "plainLyrics", "");
                }
                File.WriteAllText(file, Json.Write(keep), new UTF8Encoding(false));
                Prune(dir);
            }
            catch (Exception) { }
            return best == null ? new Result() : FromRecord(best, secs);
        }

        private static object Search(string track, string who, int secs, ref bool reached)
        {
            int status;
            string body = Http.GetString(Api + "search?track_name=" + Uri.EscapeDataString(track) + "&artist_name=" + Uri.EscapeDataString(who), 7000, 3 * 1024 * 1024, out status);
            if (status != 0) reached = true;
            object root;
            if (body == null || !Json.TryParse(body, out root)) return null;
            object best = null;
            double bestScore = double.MinValue;
            foreach (object rec in Json.List(root, ""))
            {
                if (!Matches(rec, track, who)) continue;
                bool synced = Json.Str(rec, "syncedLyrics", "").Length > 20;
                bool plain = Json.Str(rec, "plainLyrics", "").Length > 20;
                bool instrumental = Json.Bool(rec, "instrumental");
                if (!synced && !plain && !instrumental) continue;
                double d = Json.Num(rec, "duration", 0);
                double off = secs > 0 && d > 0 ? Math.Abs(d - secs) : 3;
                // timed lyrics only help when they belong to this recording (same length, give or take)
                double score = (synced && off <= 4 ? 100 : 0) + (synced ? 10 : 0) + (plain ? 5 : 0) - off * 2;
                if (score > bestScore) { bestScore = score; best = rec; }
            }
            return best;
        }

        private static bool Matches(object rec, string track, string who)
        {
            string a = LyricQuery.Key(Json.Str(rec, "trackName", "")), b = LyricQuery.Key(track);
            string c = LyricQuery.Key(Json.Str(rec, "artistName", "")), d = LyricQuery.Key(who);
            if (a.Length == 0 || b.Length == 0 || c.Length == 0 || d.Length == 0) return false;
            return (a == b || a.Contains(b) || b.Contains(a)) && (c == d || c.Contains(d) || d.Contains(c));
        }

        private static Result FromRecord(object rec, int secs)
        {
            var r = new Result();
            string synced = Json.Str(rec, "syncedLyrics", ""), plain = Json.Str(rec, "plainLyrics", "");
            double d = Json.Num(rec, "duration", 0);
            bool sameLength = secs <= 0 || d <= 0 || Math.Abs(d - secs) <= 6;
            if (synced.Length > 0 && sameLength)
            {
                List<LrcLine> lines = Lrc.Parse(synced);
                if (lines.Count >= 2) { r.Lines = lines; r.State = LyricsState.Synced; }
            }
            if (r.State != LyricsState.Synced)
            {
                if (plain.Length == 0 && synced.Length > 0) plain = string.Join("\n", Lrc.Parse(synced).Select(l => l.Text).ToArray());
                if (plain.Trim().Length > 0) { r.Plain = plain.Replace("\r\n", "\n").Trim(); r.State = LyricsState.Plain; }
                else if (Json.Bool(rec, "instrumental")) r.State = LyricsState.Instrumental;
            }
            else r.Plain = plain;
            return r;
        }

        private static string Hash(string s)
        {
            using (SHA1 sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
                var sb = new StringBuilder();
                for (int i = 0; i < 10; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>Keeps the saved-lyrics folder small: past 400 songs the 100 least recently used go.</summary>
        private static void Prune(string dir)
        {
            try
            {
                FileInfo[] files = new DirectoryInfo(dir).GetFiles("*.json");
                if (files.Length <= 400) return;
                foreach (FileInfo f in files.OrderBy(x => x.LastWriteTimeUtc).Take(100)) { try { f.Delete(); } catch (Exception) { } }
            }
            catch (Exception) { }
        }
    }

    /// <summary>
    /// The line being sung, in a small black capsule just above the taskbar. It never takes clicks or the keyboard
    /// (the mouse goes straight through it) and it is only on screen while a song with timed lyrics plays.
    /// </summary>
    internal sealed class LyricsOverlay : Window
    {
        private readonly TextBlock _text;
        private readonly Border _capsule;
        private IntPtr _hwnd;
        private string _line = "";
        private bool _up;
        private PxRect _work;
        private double _scale = 1;

        public LyricsOverlay()
        {
            Title = "Forest Focus lyrics";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Manual;
            Focusable = false;
            IsHitTestVisible = false;
            UseLayoutRounding = true;
            Width = 200;
            Height = 40;
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            _capsule = new Border { CornerRadius = new CornerRadius(19), BorderThickness = new Thickness(1), Padding = new Thickness(16, 0, 18, 1), Height = 38,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Opacity = 0 };
            _capsule.SetResourceReference(Border.BackgroundProperty, "IslandBrush");
            _capsule.SetResourceReference(Border.BorderBrushProperty, "IslandRim");
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var note = new TextBlock { Text = "", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 10, 0) };
            note.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            note.SetResourceReference(TextBlock.ForegroundProperty, "PillText");
            _text = new TextBlock { FontSize = 14.5, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 720 };
            _text.SetResourceReference(TextBlock.FontFamilyProperty, "UiFont");
            _text.SetResourceReference(TextBlock.ForegroundProperty, "IslandText");
            row.Children.Add(note);
            row.Children.Add(_text);
            _capsule.Child = row;
            Content = _capsule;

            SourceInitialized += (s, e) =>
            {
                _hwnd = new WindowInteropHelper(this).Handle;
                int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
                ex |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | 0x20; // 0x20 = WS_EX_TRANSPARENT: clicks pass through
                ex &= ~Native.WS_EX_APPWINDOW;
                Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex);
            };
        }

        /// <summary>Shows a line (or hides the capsule when the text is empty) on the given display's work area.</summary>
        public void ShowLine(string line, PxRect work, double scale, bool reduced)
        {
            line = (line ?? "").Trim();
            if (line.Length == 0) { HideLine(reduced); return; }
            bool moved = work.L != _work.L || work.T != _work.T || work.R != _work.R || work.B != _work.B || scale != _scale;
            if (_up && line == _line && !moved) return;
            _work = work;
            _scale = scale <= 0 ? 1 : scale;
            _line = line;
            _text.Text = line;
            _capsule.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = Math.Ceiling(_capsule.DesiredSize.Width) + 2, h = 40;
            if (!IsVisible) { Left = work.L / _scale; Top = work.T / _scale; Show(); }
            Width = w;
            Height = h;
            int wp = (int)Math.Round(w * _scale), hp = (int)Math.Round(h * _scale);
            int gap = (int)Math.Round(10 * _scale);
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, work.L + (work.W - wp) / 2, work.B - hp - gap, wp, hp, Native.SWP_NOACTIVATE);
            if (reduced)
            {
                _capsule.BeginAnimation(OpacityProperty, null);
                _capsule.Opacity = 1;
            }
            else
            {
                // a new line arrives with a soft dip, so the eye notices the change without a jump
                var a = new DoubleAnimation(_up ? 0.35 : 0, 1, TimeSpan.FromMilliseconds(_up ? 200 : 260));
                Timeline.SetDesiredFrameRate(a, 30);
                _capsule.BeginAnimation(OpacityProperty, a);
            }
            _up = true;
        }

        public void HideLine(bool reduced)
        {
            if (!_up) return;
            _up = false;
            _line = "";
            if (reduced || !IsVisible)
            {
                _capsule.BeginAnimation(OpacityProperty, null);
                _capsule.Opacity = 0;
                if (IsVisible) Hide();
                return;
            }
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(240));
            Timeline.SetDesiredFrameRate(a, 30);
            a.Completed += (s, e) => { if (!_up && IsVisible) Hide(); };
            _capsule.BeginAnimation(OpacityProperty, a);
        }

        private bool _allowClose;
        public void CloseForExit() { _allowClose = true; try { Close(); } catch (Exception) { } }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!_allowClose) { e.Cancel = true; return; }
            base.OnClosing(e);
        }
    }
}
