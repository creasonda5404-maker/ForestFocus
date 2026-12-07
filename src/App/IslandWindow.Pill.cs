using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// The small island's music looks: the sprout (today's pill), the album cover in the leaf's place, or a wider
    /// island with the cover, the song's title and three bars that move with the loudness; and the sprout's sway,
    /// which follows the loudness. With the sprout look nothing here is built and the island is exactly as before.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private PillShow _pmShow;            // what the island shows now
        private bool _pmWide;                // the wide island (its width is what SizeOf gives for the pill)
        private Grid _pmCoverBox;            // the cover: an opaque square over the leaf, in the leaf's place
        private Border _pmCoverPic;
        private string _pmCoverKey;
        private BitmapSource _pmPic;
        private Grid _pmLayer;               // the cover and the row: shown and hidden with the leaf (tucked away at the edge)
        private Grid _pmRow;                 // the wide island's title and bars
        private TextBlock _pmTitle;
        private PillBars _pmBarBox;
        private readonly PillSongClock _pmClock = new PillSongClock();
        private readonly PillMotion _pmMotion = new PillMotion();
        private long _pmLastTicks;
        private bool _pmHooked;

        /// <summary>The part's section in Settings: the choice lives in MUSIC (AddPillMusicChoice), so nothing here.</summary>
        private void AddPillSettings(StackPanel sp)
        {
        }

        /// <summary>The choice in Settings > MUSIC, right below "Sprout sways to music".</summary>
        private void AddPillMusicChoice(StackPanel sp)
        {
            AppSettings st = _c.Settings;
            sp.Children.Add(Label("Small island while music plays"));
            sp.Children.Add(Chips(PillMusic.Labels, PillMusic.Looks, PillMusic.Clean(st.PillMusicLook), v =>
            {
                st.PillMusicLook = v;
                _c.SaveSettings();
                foreach (IslandWindow w in _mgr.Windows) w.UpdateSway();
            }));
        }

        /// <summary>The pill's size in the look it shows now (the anchor, clamping and peek work on this size).</summary>
        private Size PillShownSize()
        {
            Size s = PillSize();
            if (_pmWide) s.Width = PillMusic.WidthDip(true, _display.Scale);
            return s;
        }

        // =====================================================================================
        // Which look shows (every tick and whenever the music changes)
        // =====================================================================================

        private void UpdatePillMusic()
        {
            if (!_pmHooked) { _pmHooked = true; Closed += (s, e) => { if (_c.Pulse != null) _c.Pulse.Want(this, false); }; }
            AppSettings st = _c.Settings;
            MediaTrack t = _c.Media != null ? _c.Media.Current : null;
            bool live = t != null && t.Alive;
            bool titled = live && t.HasInfo;
            bool playing = titled && t.Playing;   // a moment without a title (between two songs) counts as a short pause
            string look = PillMusic.Clean(st.PillMusicLook);

            double paused = _pmClock.PausedSeconds(live, playing, DateTime.UtcNow);
            if (live && !playing && PillDemo.PausedFor >= 0) paused = PillDemo.PausedFor;

            bool cover = look != PillMusic.Sprout && live && CoverFor(t);
            bool game = _c.GameOpen || _c.Exclusive || _c.Busy;
            var show = PillMusic.Decide(new PillMoment
            {
                Look = look, HasSong = titled || (live && _pmShow.Music), Playing = playing, PausedSeconds = paused, HasCover = cover,
                InSession = _c.Engine.InSession, Attention = _c.Engine.BreakPending || _c.Time.Waiting,
            });
            ApplyShow(show, titled ? t : null, game || Reduced);

            var needs = new PillNeeds
            {
                Playing = playing,
                Visible = IsVisible && _state.Mode == IslandMode.Pill && !_peeked && !_hiddenForFullscreen,
                Bars = show.Wide,
                Sway = st.SproutDances && !show.Cover,
                Game = game,
                Reduced = Reduced,
            };
            Sampling(needs.Sample, needs.Game || needs.Reduced);
        }

        /// <summary>The song's picture, decoded once per cover (from the copy the Music tab already has in memory).</summary>
        private bool CoverFor(MediaTrack t)
        {
            if (t.CoverKey != _pmCoverKey)
            {
                _pmCoverKey = t.CoverKey;
                _pmPic = t.Cover != null && t.Cover.Length > 0 ? Art.Decode(t.Cover, 96) : null;
                if (_pmCoverPic != null) _pmCoverPic.Background = PicBrush();
            }
            return _pmPic != null;
        }

        private Brush PicBrush()
        {
            if (_pmPic == null) return null;
            var b = new ImageBrush(_pmPic) { Stretch = Stretch.UniformToFill };
            b.Freeze();
            return b;
        }

        /// <summary>still: no motion now (a game, a full screen, a presentation or reduced motion): the look changes at once.</summary>
        private void ApplyShow(PillShow show, MediaTrack t, bool still)
        {
            bool changed = !show.Same(_pmShow);
            bool wasCover = _pmShow.Cover;
            _pmShow = show;
            if (show.Cover || show.Wide) BuildPillMusic();
            if (_pmCoverBox == null) return; // the sprout look was never left: nothing of this part exists

            double h = PillHeight, s = Math.Max(4, h * 0.66);
            double c = _leaf.Progress >= 0 ? Math.Round(s * 0.6) : s;   // inside the timer ring the cover is smaller
            double slotLeft = Math.Round(h * 0.3);
            _leaf.HorizontalAlignment = show.Wide ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            _leaf.Margin = show.Wide ? new Thickness(slotLeft, 0, 0, 0) : new Thickness(0);
            _pmCoverBox.Width = c;
            _pmCoverBox.Height = c;
            _pmCoverBox.HorizontalAlignment = _leaf.HorizontalAlignment;
            _pmCoverBox.Margin = show.Wide ? new Thickness(slotLeft + (s - c) / 2, 0, 0, 0) : new Thickness(0);
            _pmCoverPic.CornerRadius = new CornerRadius(Math.Max(2, c * 0.24));
            ((Border)_pmCoverBox.Children[0]).CornerRadius = _pmCoverPic.CornerRadius;

            if (changed && show.Cover != wasCover)
            {
                // a soft cross-fade between the leaf and the cover
                if (still) { _pmCoverBox.BeginAnimation(OpacityProperty, null); _pmCoverBox.Opacity = show.Cover ? 1 : 0; }
                else _pmCoverBox.BeginAnimation(OpacityProperty, new DoubleAnimation(show.Cover ? 1 : 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }

            if (show.Wide)
            {
                if (t != null)
                {
                    // a moment without a title (between two songs) keeps the last one: the island never blinks
                    if (_pmTitle.Text != t.Title) _pmTitle.Text = t.Title;
                    System.Windows.Automation.AutomationProperties.SetName(_pmRow, PillMusic.Words(t.Title, t.Artist));
                }
                double dot = _micDot != null && _micDot.Visibility == Visibility.Visible ? h * 0.47 : 0; // the first group's microphone dot keeps its place
                double barsRight = Math.Round(h * 0.42 + dot);
                _pmBarBox.Margin = new Thickness(0, 0, barsRight, 0);
                _pmTitle.Margin = new Thickness(slotLeft + s + Math.Round(h * 0.36), 0, barsRight + _pmBarBox.Width + Math.Round(h * 0.4), Math.Round(h * 0.09)); // optically centred
            }
            if (changed)
            {
                // the title and bars fade in once the island has started to grow; they go at once when it shrinks
                _pmRow.BeginAnimation(OpacityProperty, show.Wide && !still ? new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { BeginTime = TimeSpan.FromMilliseconds(140) } : null);
                PillMusicVisibility();
            }
            if (show.Wide != _pmWide)
            {
                _pmWide = show.Wide;
                if (_state.Mode == IslandMode.Pill) ApplyMode(!still); // grows and shrinks with the island's own spring
            }
        }

        /// <summary>The cover, title and bars, made the first time a music look needs them (never for the sprout look).</summary>
        private void BuildPillMusic()
        {
            if (_pmCoverBox != null) return;
            EnsureLeafFx();
            double h = PillHeight;

            // the cover sits right above the leaf, on an opaque square so the leaf never shows through
            _pmCoverBox = new Grid { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };
            var backing = new Border();
            backing.SetResourceReference(Border.BackgroundProperty, "IslandBrush");
            _pmCoverPic = new Border { Background = PicBrush() };
            RenderOptions.SetBitmapScalingMode(_pmCoverPic, BitmapScalingMode.HighQuality); // a large cover drawn tiny stays smooth
            _pmCoverBox.Children.Add(backing);
            _pmCoverBox.Children.Add(_pmCoverPic);
            var pop = new TransformGroup();
            pop.Children.Add(_sproutScale); // the cover grows and pops with the leaf (session start, volume)
            pop.Children.Add(_lfScale);
            _pmCoverBox.RenderTransform = pop;

            // the wide island: the title, trimmed, and three bars at the right end
            _pmRow = new Grid { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            _pmTitle = Text("", Math.Round(h * 0.5 * 2) / 2, "IslandText", FontWeights.SemiBold, null);
            _pmTitle.VerticalAlignment = VerticalAlignment.Center;
            _pmTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            _pmRow.Children.Add(_pmTitle);
            double bw = Math.Max(2, Math.Round(h * 0.1)), gap = Math.Max(2, Math.Round(h * 0.1));
            _pmBarBox = new PillBars(bw, gap, _display.Scale) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Width = bw * 3 + gap * 2, Height = Math.Round(h * 0.5) };
            _pmBarBox.SetResourceReference(PillBars.FillProperty, "PillText");
            _pmRow.Children.Add(_pmBarBox);
            ShowBars();

            // both follow the leaf's visibility (hidden while the island is tucked into the top edge); a binding,
            // so nothing keeps a closed island alive
            _pmLayer = new Grid { IsHitTestVisible = false };
            _pmLayer.Children.Add(_pmCoverBox);
            _pmLayer.Children.Add(_pmRow);
            _pmLayer.SetBinding(VisibilityProperty, new System.Windows.Data.Binding("Visibility") { Source = _leaf, Mode = System.Windows.Data.BindingMode.OneWay });
            _pillView.Children.Insert(_pillView.Children.IndexOf(_leaf) + 1, _pmLayer);
            PillMusicVisibility();
        }

        private void PillMusicVisibility()
        {
            if (_pmRow == null) return;
            _pmRow.Visibility = _pmShow.Wide ? Visibility.Visible : Visibility.Collapsed;
        }

        // =====================================================================================
        // Movement with the music: three bars and the sprout's sway
        // =====================================================================================

        /// <summary>Asks for loudness readings or gives them back; at rest everything stands still.</summary>
        private void Sampling(bool on, bool still)
        {
            if (_c.Pulse == null) return;
            if (on == _swaying) return;
            _swaying = on;
            _c.Pulse.Want(this, on);
            EnsureLeafFx();
            if (on)
            {
                _lfSway.BeginAnimation(RotateTransform.AngleProperty, null);
                _pmMotion.Rest();
                if (_c.Pulse.Fixed) _pmMotion.Phase = 0.25; // test pictures: the swing holds at its widest point
                _pmLastTicks = Stopwatch.GetTimestamp();
                return;
            }
            _pmMotion.Rest();
            ShowBars();
            if (still) { _lfSway.BeginAnimation(RotateTransform.AngleProperty, null); _lfSway.Angle = 0; }
            else _lfSway.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(450)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } });
        }

        /// <summary>A loudness reading (0..1) for this island (window thread, at most 15 times a second).</summary>
        public void PulseSampled(double level)
        {
            if (!_swaying) return;
            long now = Stopwatch.GetTimestamp();
            double dt = (now - _pmLastTicks) / (double)Stopwatch.Frequency;
            _pmLastTicks = now;
            _pmMotion.Step(level, dt, !_c.Pulse.Fixed);
            _lfSway.Angle = _c.Settings.SproutDances && !_pmShow.Cover ? _pmMotion.Angle : 0;
            ShowBars();
        }

        private void ShowBars()
        {
            if (_pmBarBox == null) return;
            double h = PillHeight, min = Math.Max(2, Math.Round(h * 0.14)), max = Math.Round(h * 0.5);
            _pmBarBox.Show(Math.Round(PillMotion.BarHeight(_pmMotion.Bar(0), min, max)),
                Math.Round(PillMotion.BarHeight(_pmMotion.Bar(1), min, max)),
                Math.Round(PillMotion.BarHeight(_pmMotion.Bar(2), min, max)));
        }
    }

    /// <summary>
    /// The wide island's three bars. They are one drawing that is replaced when a height changes, so moving with the
    /// music only repaints these few pixels: nothing is measured or laid out again.
    /// </summary>
    internal sealed class PillBars : FrameworkElement
    {
        public static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(PillBars),
            new FrameworkPropertyMetadata(null, (d, e) => ((PillBars)d).Draw()));

        private readonly DrawingGroup _drawing = new DrawingGroup();
        private readonly double[] _h = new double[3];
        private readonly double _bar, _gap, _scale;

        public PillBars(double bar, double gap, double scale)
        {
            _bar = bar;
            _gap = gap;
            _scale = scale > 0 ? scale : 1;
        }

        public Brush Fill { get { return (Brush)GetValue(FillProperty); } set { SetValue(FillProperty, value); } }

        /// <summary>The three heights (DIPs); repaints only when one of them changed.</summary>
        public void Show(double a, double b, double c)
        {
            if (_h[0] == a && _h[1] == b && _h[2] == c) return;
            _h[0] = a; _h[1] = b; _h[2] = c;
            Draw();
        }

        private void Draw()
        {
            Brush fill = Fill;
            double box = double.IsNaN(Height) ? 0 : Height;
            using (DrawingContext dc = _drawing.Open())
            {
                if (fill == null) return;
                for (int i = 0; i < 3; i++)
                {
                    double v = _h[i];
                    if (v <= 0) continue;
                    double top = Math.Round((box - v) / 2 * _scale) / _scale; // centred, on whole screen pixels
                    dc.DrawRoundedRectangle(fill, null, new Rect(i * (_bar + _gap), top, _bar, v), _bar / 2, _bar / 2);
                }
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawDrawing(_drawing);
        }
    }

    /// <summary>
    /// Test runs only: a made-up song for the small island, so its pictures repeat and never show what the owner
    /// listens to. --pill-look=Sprout|Cover|CoverTitle picks the look; --pill-song=STATE;TITLE;ARTIST;COVERFILE with
    /// STATE playing, paused (a moment ago) or paused:SECONDS; an empty COVERFILE = a song without a cover.
    /// </summary>
    internal static class PillDemo
    {
        /// <summary>The made-up song has been paused this long (-1 = not a made-up pause).</summary>
        public static double PausedFor = -1;

        public static void Apply(Controller c)
        {
            if (!TestArgs.Active) return;
            string look = TestArgs.Get("pill-look");
            if (look != null) c.Settings.PillMusicLook = PillMusic.Clean(look);
            string song = TestArgs.Get("pill-song");
            if (song == null || c.Media == null) return;
            string[] p = song.Split(';');
            string state = p[0].Trim().ToLowerInvariant();
            bool playing = state == "playing";
            if (!playing)
            {
                double secs = 2;
                int colon = state.IndexOf(':');
                if (colon > 0) double.TryParse(state.Substring(colon + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out secs);
                PausedFor = Math.Max(0, secs);
            }
            byte[] cover = null;
            string file = p.Length > 3 ? p[3].Trim() : "";
            if (file.Length > 0) { try { cover = File.ReadAllBytes(file); } catch (Exception) { cover = null; } }
            c.Settings.LyricsOnline = false; // a made-up song is never looked up online
            c.Media.ShowSample(new MediaTrack
            {
                Id = "win:Spotify.exe", App = MediaApp.Pretty("Spotify.exe"), Playing = playing,
                Title = p.Length > 1 ? p[1] : "Morning in the pines", Artist = p.Length > 2 ? p[2] : "The Sample Leaves", Album = "Sample album",
                Cover = cover, CoverKey = cover != null ? "pill-demo:" + cover.Length : "",
                DurationMs = 214000, PositionMs = 72000, CanNext = true, CanPrev = true, CanSeek = true,
            });
        }
    }
}
