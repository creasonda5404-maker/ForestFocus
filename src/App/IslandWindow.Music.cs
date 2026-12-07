using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// The Music tab: what is playing on this PC (any app), with the usual buttons, the lyrics, the queue, and the
    /// set-up + controls of Spotify's light player.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        // now playing
        private Grid _mNow, _mSeekRow;
        private StackPanel _mEmpty, _mTransport;
        private Border _mCover;
        private TextBlock _mCoverGlyph, _mTitle, _mArtist, _mSourceText, _mPos, _mDur;
        private Button _mSource, _mShuffle, _mPrev, _mPlay, _mNext, _mRepeat;
        private Slider _mSeek;
        private bool _mSeeking, _mSetting;
        private string _mCoverKey = "\n";
        private DispatcherTimer _mTimer;
        private RadioButton[] _mChips;
        private static readonly string[] MusicViews = { "Lyrics" }; // the Spotify player, its queue and the Calendar chip were removed (the calendar is a tab)
        private Grid _mvLyrics, _mvQueue, _mvSpotify;

        // lyrics view
        private StackPanel _lyStack;
        private TranslateTransform _lyShift;
        private TextBlock[] _lyLines;
        private TextBlock _lyInfo, _lyPlainText;
        private ScrollViewer _lyPlain;
        private int _lyIndex = -2;
        private string _lyShown = "";

        // queue view
        private StackPanel _quStack;
        private ScrollViewer _quScroll;
        private TextBlock _quInfo;
        private string _quSig = "\n";

        // Spotify view
        private Border _spHost;
        private string _spSig;
        private TextBox _spLink;
        private PasswordBox _spKey;
        private TextBlock _spMsg;
        private Button _spCopied;
        private Slider _spVol;
        private bool _spSetting, _spChangeKey;
        private string _spCopiedUri;
        private DateTime _spForgetArmedUtc = DateTime.MinValue;

        private Grid BuildMusicPanel()
        {
            var p = new Grid();
            for (int i = 0; i < 4; i++) p.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            p.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // ---- what is playing
            _mNow = new Grid { Visibility = Visibility.Collapsed };
            _mNow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _mNow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _mCover = new Border { Width = 76, Height = 76, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1) };
            _mCover.SetResourceReference(Border.BackgroundProperty, "Surface");
            _mCover.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            _mCoverGlyph = Glyph("", 24, "Muted");
            _mCoverGlyph.HorizontalAlignment = HorizontalAlignment.Center;
            _mCover.Child = _mCoverGlyph;
            _mNow.Children.Add(_mCover);
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
            _mTitle = Text("", 15.5, "Cream", FontWeights.SemiBold, "DisplayFont");
            _mTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            _mArtist = Text("", 12.5, "Muted", FontWeights.Normal, null);
            _mArtist.TextTrimming = TextTrimming.CharacterEllipsis;
            _mArtist.Margin = new Thickness(0, 1, 0, 0);
            var srcRow = new StackPanel { Orientation = Orientation.Horizontal };
            var dot = new Ellipse { Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 7, 0) };
            dot.SetResourceReference(Shape.FillProperty, "Sage");
            _mSourceText = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            TextBlock chev = Glyph("", 8, "Muted");
            chev.Margin = new Thickness(7, 2, 0, 0);
            srcRow.Children.Add(dot);
            srcRow.Children.Add(_mSourceText);
            srcRow.Children.Add(chev);
            _mSource = Btn("Soft", srcRow, "Switch to another player", (s, e) => _c.Media.CycleSource());
            _mSource.Padding = new Thickness(10, 4, 10, 4);
            _mSource.FontSize = 11.5;
            _mSource.HorizontalAlignment = HorizontalAlignment.Left;
            // the player's name and, to its right, the volume of that program alone (IslandWindow.Sound.cs)
            var srcLine = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            srcLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            srcLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            srcLine.Children.Add(_mSource);
            StackPanel volume = BuildPlayerVolume();
            Grid.SetColumn(volume, 1);
            srcLine.Children.Add(volume);
            info.Children.Add(_mTitle);
            info.Children.Add(_mArtist);
            info.Children.Add(srcLine);
            Grid.SetColumn(info, 1);
            _mNow.Children.Add(info);
            p.Children.Add(_mNow);

            // ---- nothing playing
            _mEmpty = new StackPanel { Orientation = Orientation.Horizontal };
            var emptyIcon = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(22), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            emptyIcon.SetResourceReference(Border.BackgroundProperty, "Surface");
            emptyIcon.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            TextBlock eg = Glyph("", 17, "Sage");
            eg.HorizontalAlignment = HorizontalAlignment.Center;
            emptyIcon.Child = eg;
            var emptyText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(13, 0, 0, 0), Width = 270 };
            emptyText.Children.Add(Text("Nothing playing", 15, "Cream", FontWeights.SemiBold, "DisplayFont"));
            emptyText.Children.Add(Note("Start music in any app and it shows up here.", 12, "Muted"));
            _mEmpty.Children.Add(emptyIcon);
            _mEmpty.Children.Add(emptyText);
            p.Children.Add(_mEmpty);

            // ---- position
            _mSeekRow = new Grid { Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
            _mSeekRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _mSeekRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _mSeek = new Slider { Minimum = 0, Maximum = 1, Value = 0, SmallChange = 5000, LargeChange = 15000 };
            _mSeek.SetResourceReference(StyleProperty, "SoftSlider");
            System.Windows.Automation.AutomationProperties.SetName(_mSeek, "Position in the song");
            _mSeek.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((s, e) => { _mSeeking = true; }), true);
            _mSeek.AddHandler(PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((s, e) => CommitSeek()), true);
            _mSeek.LostMouseCapture += (s, e) => CommitSeek();
            _mSeek.ValueChanged += (s, e) => { if (_mSeeking && !_mSetting) _mPos.Text = MediaTime.Clock(_mSeek.Value); };
            _mSeekRow.Children.Add(_mSeek);
            var times = new Grid { Margin = new Thickness(1, -3, 1, 0) };
            _mPos = Num(11, "Muted", FontWeights.Normal);
            _mDur = Num(11, "Muted", FontWeights.Normal);
            _mDur.HorizontalAlignment = HorizontalAlignment.Right;
            times.Children.Add(_mPos);
            times.Children.Add(_mDur);
            Grid.SetRow(times, 1);
            _mSeekRow.Children.Add(times);
            Grid.SetRow(_mSeekRow, 1);
            p.Children.Add(_mSeekRow);

            // ---- buttons
            _mTransport = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0), Visibility = Visibility.Collapsed };
            _mShuffle = Btn("Icon", "", "Shuffle", (s, e) => _c.Media.ToggleShuffle());
            _mPrev = Btn("Icon", "", "Previous", (s, e) => _c.Media.Prev());
            _mPlay = Btn("IconPrimary", "", "Play", (s, e) => _c.Media.PlayPause());
            _mNext = Btn("Icon", "", "Next", (s, e) => _c.Media.Next());
            _mRepeat = Btn("Icon", "", "Repeat", (s, e) => _c.Media.CycleRepeat());
            _mShuffle.Width = _mShuffle.Height = _mRepeat.Width = _mRepeat.Height = 32;
            _mShuffle.FontSize = _mRepeat.FontSize = 12;
            _mPrev.FontSize = _mNext.FontSize = 13;
            foreach (Button b in new[] { _mShuffle, _mPrev, _mPlay, _mNext, _mRepeat })
            {
                b.Margin = new Thickness(6, 0, 6, 0);
                b.VerticalAlignment = VerticalAlignment.Center;
                _mTransport.Children.Add(b);
            }
            Grid.SetRow(_mTransport, 2);
            p.Children.Add(_mTransport);

            // ---- lyrics (a row of chips only while there is more than one view)
            var chips = new WrapPanel { Margin = new Thickness(0, 14, 0, 0), Visibility = MusicViews.Length > 1 ? Visibility.Visible : Visibility.Collapsed };
            _mChips = new RadioButton[MusicViews.Length];
            string group = "mv" + Guid.NewGuid().ToString("N");
            for (int i = 0; i < MusicViews.Length; i++)
            {
                string v = MusicViews[i];
                var rb = new RadioButton { Content = v, GroupName = group, IsChecked = v == _c.Settings.MusicView };
                rb.SetResourceReference(StyleProperty, "Chip");
                rb.Checked += (s, e) => { if (_c.Settings.MusicView != v) { _c.Settings.MusicView = v; _c.SaveSettings(); } ShowMusicView(); };
                _mChips[i] = rb;
                chips.Children.Add(rb);
            }
            Grid.SetRow(chips, 3);
            p.Children.Add(chips);

            var host = new Grid { Margin = new Thickness(0, MusicViews.Length > 1 ? 4 : 16, 0, 0) };
            _mvLyrics = BuildLyricsView();
            _mvQueue = BuildQueueView();
            _mvSpotify = new Grid();
            _spHost = new Border();
            _mvSpotify.Children.Add(_spHost);
            host.Children.Add(_mvLyrics);
            Grid.SetRow(host, 4);
            p.Children.Add(host);

            _mTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _mTimer.Tick += (s, e) => MusicTick(true);
            ShowMusicView();
            return p;
        }

        // ---------------------------------------------------------------- lifetime

        /// <summary>Called by the controller (all islands) whenever the current track or its state changed.</summary>
        public void MediaChanged()
        {
            UpdateSway();
            if (Showing(TabMusic)) RefreshMusic();
        }

        public void SpotifyChanged()
        {
            if (Showing(TabMusic)) RefreshMusic();
        }

        public void LyricsChanged()
        {
            if (Showing(TabMusic)) { _lyIndex = -2; RefreshLyricsView(); MusicTick(false); }
        }

        /// <summary>The position clock only runs while the Music tab is on screen.</summary>
        private void MusicActive(bool on)
        {
            if (_mTimer == null) return;
            if (on == _mTimer.IsEnabled) return;
            if (on)
            {
                _mTimer.Start();
                _spSig = null;
                _pvSource = "\n"; // the player's volume is read again when the tab opens
                RefreshMusic();
            }
            else
            {
                _mTimer.Stop();
                _mSeeking = false;
                FlushPlayerVolume(); // a volume you were still dragging is not lost when the tab closes
            }
        }

        private void CommitSeek()
        {
            if (!_mSeeking) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_mSeeking) return;
                _mSeeking = false;
                _c.Media.Seek(_mSeek.Value);
            }), DispatcherPriority.Input);
        }

        // ---------------------------------------------------------------- now playing

        private void RefreshMusic()
        {
            if (_mTitle == null) return;
            MediaTrack t = _c.Media.Current;
            bool has = t != null && t.Alive && (t.HasInfo || t.Playing);
            _mNow.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            _mEmpty.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            _mSeekRow.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            _mTransport.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            if (has)
            {
                string title = t.HasInfo ? t.Title : "Playing in " + t.App;
                if (_mTitle.Text != title) { _mTitle.Text = title; _mTitle.ToolTip = title; }
                string by = !string.IsNullOrEmpty(t.Artist) ? t.Artist : t.Album;
                if (_mArtist.Text != by) { _mArtist.Text = by; _mArtist.ToolTip = string.IsNullOrEmpty(t.Album) || t.Album == by ? by : by + " · " + t.Album; }
                _mArtist.Visibility = string.IsNullOrEmpty(by) ? Visibility.Collapsed : Visibility.Visible;
                int players = _c.Media.Sources().Count;
                _mSourceText.Text = t.IsSpotifyLight ? "Spotify light" : t.App;
                _mSource.IsHitTestVisible = players > 1;
                _mSource.ToolTip = players > 1 ? "Switch to another player (" + players + " are open)" : "Playing in " + t.App;

                if (t.CoverKey != _mCoverKey)
                {
                    _mCoverKey = t.CoverKey;
                    BitmapSource pic = Art.Decode(t.Cover, 160);
                    if (pic == null)
                    {
                        _mCover.SetResourceReference(Border.BackgroundProperty, "Surface");
                        _mCoverGlyph.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        var brush = new ImageBrush(pic) { Stretch = Stretch.UniformToFill };
                        brush.Freeze();
                        _mCover.Background = brush;
                        _mCoverGlyph.Visibility = Visibility.Collapsed;
                        if (!Reduced) _mCover.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(220)));
                    }
                }

                string playGlyph = t.Playing ? "" : "";
                if (!Equals(_mPlay.Content, playGlyph))
                {
                    _mPlay.Content = playGlyph;
                    _mPlay.ToolTip = t.Playing ? "Pause" : "Play";
                    System.Windows.Automation.AutomationProperties.SetName(_mPlay, t.Playing ? "Pause" : "Play");
                }
                _mPlay.IsEnabled = t.CanPlayPause;
                _mPrev.IsEnabled = t.CanPrev;
                _mNext.IsEnabled = t.CanNext;
                // shuffle / repeat exist only for players that offer them; the space is kept so nothing jumps
                _mShuffle.Visibility = t.Shuffle.HasValue ? Visibility.Visible : Visibility.Hidden;
                OptionFace(_mShuffle, "", t.Shuffle == true);
                _mShuffle.ToolTip = t.Shuffle == true ? "Shuffle is on" : "Shuffle is off";
                _mRepeat.Visibility = t.Repeat != null ? Visibility.Visible : Visibility.Hidden;
                OptionFace(_mRepeat, t.Repeat == "track" ? "" : "", t.Repeat == "track" || t.Repeat == "context");
                _mRepeat.ToolTip = t.Repeat == "track" ? "Repeating this song" : (t.Repeat == "context" ? "Repeating the list" : "Repeat is off");

                bool timed = t.DurationMs > 0;
                _mSeek.IsEnabled = timed && t.CanSeek;
                _mSeek.Opacity = timed ? 1 : 0.35;
                _mSetting = true;
                _mSeek.Maximum = timed ? t.DurationMs : 1;
                _mSetting = false;
                _mDur.Text = timed ? MediaTime.Clock(t.DurationMs) : "";
            }
            else
            {
                _mCoverKey = "\n";
            }
            RefreshPlayerVolume(false);
            MusicTick(false);
            ShowMusicView();
        }

        /// <summary>
        /// Shuffle / repeat: sage with a small dot underneath while the option is on, quiet while it is off. (Sage and
        /// the muted text colour are close, so colour alone would not say which it is.)
        /// </summary>
        private static void OptionFace(Button b, string glyph, bool on)
        {
            string sig = glyph + (on ? "+" : "-");
            if (Equals(b.Tag, sig)) return;
            b.Tag = sig;
            var g = new Grid { Width = 30, Height = 30 };
            TextBlock t = Glyph(glyph, 12, on ? "Sage" : "Muted");
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Opacity = on ? 1 : 0.62;
            g.Children.Add(t);
            if (on)
            {
                var dot = new Ellipse { Width = 3, Height = 3, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) };
                dot.SetResourceReference(Shape.FillProperty, "Sage");
                g.Children.Add(dot);
            }
            b.Content = g;
        }

        /// <summary>Five times a second while the tab is open: the position and the lyric line.</summary>
        private void MusicTick(bool animate)
        {
            MediaTrack t = _c.Media.Current;
            if (animate) RefreshPlayerVolume(false); // the timer's own ticks: looks again every two seconds
            if (t == null || _mPos == null) return;
            double pos = t.PositionNow(DateTime.UtcNow);
            if (!_mSeeking)
            {
                string clock = MediaTime.Clock(pos);
                if (_mPos.Text != clock) _mPos.Text = clock;
                if (t.DurationMs > 0 && Math.Abs(_mSeek.Value - pos) > 250)
                {
                    _mSetting = true;
                    _mSeek.Value = Math.Min(pos, _mSeek.Maximum);
                    _mSetting = false;
                }
            }
            if (_c.Settings.MusicView == "Lyrics") UpdateLyricLines(pos, animate);
        }

        // ---------------------------------------------------------------- the three views

        private void ShowMusicView()
        {
            if (_mvLyrics == null) return;
            string v = _c.Settings.MusicView;
            for (int i = 0; i < MusicViews.Length; i++)
                if (_mChips[i].IsChecked != (MusicViews[i] == v)) _mChips[i].IsChecked = MusicViews[i] == v;
            _mvLyrics.Visibility = v == "Lyrics" ? Visibility.Visible : Visibility.Collapsed;
            if (v == "Lyrics") RefreshLyricsView();
        }

        private Grid BuildLyricsView()
        {
            var g = new Grid();
            _lyShift = new TranslateTransform();
            _lyStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, RenderTransform = _lyShift, Visibility = Visibility.Collapsed };
            _lyLines = new TextBlock[5];
            for (int i = 0; i < 5; i++)
            {
                bool now = i == 2, near = i == 1 || i == 3;
                TextBlock tb = Text("", now ? 15 : (near ? 12.5 : 12), now ? "Cream" : "Muted", now ? FontWeights.SemiBold : FontWeights.Normal, null);
                tb.TextAlignment = TextAlignment.Center;
                tb.TextTrimming = TextTrimming.CharacterEllipsis;
                tb.Opacity = now ? 1 : (near ? 0.85 : 0.5);
                tb.Margin = new Thickness(0, now ? 5 : 2, 0, now ? 5 : 2);
                if (now) { tb.TextWrapping = TextWrapping.Wrap; tb.MaxHeight = 42; }
                _lyLines[i] = tb;
                _lyStack.Children.Add(tb);
            }
            g.Children.Add(_lyStack);
            _lyPlainText = Note("", 12.5, "Muted");
            _lyPlainText.LineHeight = 19;
            _lyPlainText.Margin = new Thickness(2, 0, 12, 14);
            _lyPlain = Scroller(_lyPlainText);
            _lyPlain.Visibility = Visibility.Collapsed;
            g.Children.Add(_lyPlain);
            _lyInfo = Note("", 12.5, "Muted");
            _lyInfo.TextAlignment = TextAlignment.Center;
            _lyInfo.VerticalAlignment = VerticalAlignment.Center;
            _lyInfo.Margin = new Thickness(18, 0, 18, 0);
            g.Children.Add(_lyInfo);
            return g;
        }

        private void RefreshLyricsView()
        {
            LyricsService ly = _c.Lyrics;
            LyricsState st = ly.State;
            string info = null;
            switch (st)
            {
                case LyricsState.None: info = "Lyrics show up here while a song plays."; break;
                case LyricsState.Loading: info = "Looking for the lyrics…"; break;
                case LyricsState.Instrumental: info = "This one is instrumental."; break;
                case LyricsState.Missing: info = "No lyrics found for this one."; break;
                case LyricsState.Off: info = "Looking up lyrics online is turned off in Settings."; break;
            }
            _lyInfo.Text = info ?? "";
            _lyInfo.Visibility = info != null ? Visibility.Visible : Visibility.Collapsed;
            _lyStack.Visibility = st == LyricsState.Synced ? Visibility.Visible : Visibility.Collapsed;
            _lyPlain.Visibility = st == LyricsState.Plain ? Visibility.Visible : Visibility.Collapsed;
            string shown = st + "\n" + ly.TrackKey;
            if (shown == _lyShown) return;
            _lyShown = shown;
            _lyIndex = -2;
            if (st == LyricsState.Plain)
            {
                _lyPlainText.Text = ly.Plain;
                _lyPlain.ScrollToTop();
            }
        }

        private void UpdateLyricLines(double posMs, bool animate)
        {
            LyricsService ly = _c.Lyrics;
            if (ly.State != LyricsState.Synced || _lyStack.Visibility != Visibility.Visible) return;
            int idx = ly.IndexAt(posMs + 180); // a touch early: reading takes a moment
            if (idx == _lyIndex) return;
            bool forward = idx == _lyIndex + 1;
            _lyIndex = idx;
            // The line being sung sits in the middle. The lines around it skip the empty ones (pauses in the song), so
            // the block never shows a hole.
            int count = ly.Lines.Count;
            string sung = ly.LineAt(idx);
            _lyLines[2].Text = sung.Length == 0 ? "♪" : sung;
            int at = idx;
            for (int i = 1; i >= 0; i--)
            {
                do { at--; } while (at >= 0 && ly.LineAt(at).Length == 0);
                _lyLines[i].Text = ly.LineAt(at);
            }
            at = idx;
            for (int i = 3; i < 5; i++)
            {
                do { at++; } while (at < count && ly.LineAt(at).Length == 0);
                _lyLines[i].Text = ly.LineAt(at);
            }
            if (animate && forward && !Reduced)
            {
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                _lyShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
                _lyLines[2].BeginAnimation(OpacityProperty, new DoubleAnimation(0.45, 1, TimeSpan.FromMilliseconds(240)));
            }
        }

        private Grid BuildQueueView()
        {
            var g = new Grid();
            _quStack = new StackPanel { Margin = new Thickness(0, 0, 10, 12) };
            _quScroll = Scroller(_quStack);
            g.Children.Add(_quScroll);
            _quInfo = Note("", 12.5, "Muted");
            _quInfo.TextAlignment = TextAlignment.Center;
            _quInfo.VerticalAlignment = VerticalAlignment.Center;
            _quInfo.Margin = new Thickness(18, 0, 18, 0);
            g.Children.Add(_quInfo);
            return g;
        }

        private void RefreshQueueView()
        {
            MediaTrack t = _c.Media.Current;
            SoloistState st = _c.Spotify.State;
            string info = null;
            if (t == null || !t.IsSpotifyLight)
                info = t == null ? "What comes next shows up here." : "Only Spotify's light player says what comes next. " + t.App + " keeps its queue to itself.";
            else if (st.Upcoming.Count == 0) info = "Nothing is queued after this song.";
            _quInfo.Text = info ?? "";
            _quInfo.Visibility = info != null ? Visibility.Visible : Visibility.Collapsed;
            _quScroll.Visibility = info == null ? Visibility.Visible : Visibility.Collapsed;
            if (info != null) { _quSig = "\n"; return; }
            string sig = string.Join("|", st.Upcoming.Select(q => q.Uid + q.Item.Uri).ToArray());
            if (sig == _quSig) return;
            _quSig = sig;
            _quStack.Children.Clear();
            int n = 0;
            foreach (SoloistQueueEntry q in st.Upcoming)
            {
                if (q.Item.IsEmpty) continue;
                n++;
                var row = new Grid { Margin = new Thickness(0, 0, 0, 9) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                TextBlock num = Num(11.5, "Muted", FontWeights.Normal);
                num.Text = n.ToString(CultureInfo.InvariantCulture);
                num.Margin = new Thickness(2, 2, 0, 0);
                row.Children.Add(num);
                var texts = new StackPanel();
                TextBlock title = Text(q.Item.Title, 12.5, "Cream", FontWeights.Normal, null);
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                string by = q.Item.Artist + (q.Source == "queue" ? "  ·  added by you" : "");
                TextBlock artist = Text(by, 11.5, "Muted", FontWeights.Normal, null);
                artist.TextTrimming = TextTrimming.CharacterEllipsis;
                texts.Children.Add(title);
                texts.Children.Add(artist);
                Grid.SetColumn(texts, 1);
                row.Children.Add(texts);
                _quStack.Children.Add(row);
            }
            _quScroll.ScrollToTop();
        }

        // ---------------------------------------------------------------- Spotify's light player

        private void FillSpotify(bool force)
        {
            if (_spHost == null) return;
            Soloist so = _c.Spotify;
            SoloistState st = so.State;
            SpotifyPhase ph = so.Phase;
            if (ph == SpotifyPhase.Off && !so.Installed) ph = SpotifyPhase.NotInstalled;
            string pins = string.Join(",", _c.Settings.Pins.Select(x => x.Uri + "=" + x.Title).ToArray());
            string sig = ph + "|" + so.Detail + "|" + so.Installed + "|" + pins + "|" + st.ContextUri + "|" + st.ContextName + "|" + st.IsActive + "|" + st.LastError + "|" + so.ExpiresInDays + "|" + so.Version + "|" + _spChangeKey;
            if (!force && sig == _spSig) { SyncSpotifyVolume(); return; }
            _spSig = sig;
            _spLink = null; _spKey = null; _spMsg = null; _spCopied = null; _spVol = null;

            var sp = new StackPanel { Margin = new Thickness(0, 2, 10, 14) };
            if (ph == SpotifyPhase.Ready && !_spChangeKey) BuildSpotifyReady(sp, so);
            else if (ph == SpotifyPhase.Off && !_spChangeKey) BuildSpotifyOff(sp);
            else if (ph == SpotifyPhase.Failed && !_spChangeKey) BuildSpotifyFailed(sp, so);
            else BuildSpotifySetup(sp, so, ph);
            _spHost.Child = Scroller(sp);
            LookForCopiedLink();
        }

        private static UIElement SetupStep(int n, string title, string body, int state, UIElement action)
        {
            // state: 0 = still to do, 1 = this is the step you are on, 2 = done
            var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var badge = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
            TextBlock mark;
            if (state == 2)
            {
                badge.SetResourceReference(Border.BackgroundProperty, "Sage");
                badge.SetResourceReference(Border.BorderBrushProperty, "Sage");
                mark = Glyph("", 11, "OnAccent");
            }
            else
            {
                badge.SetResourceReference(Border.BorderBrushProperty, state == 1 ? "Sage" : "Hairline");
                mark = Text(n.ToString(CultureInfo.InvariantCulture), 11.5, state == 1 ? "Sage" : "Muted", FontWeights.SemiBold, null);
                mark.VerticalAlignment = VerticalAlignment.Center;
            }
            mark.HorizontalAlignment = HorizontalAlignment.Center;
            badge.Child = mark;
            g.Children.Add(badge);
            var sp = new StackPanel();
            Grid.SetColumn(sp, 1);
            TextBlock tt = Text(title, 13, state == 0 ? "Muted" : "Cream", state == 1 ? FontWeights.SemiBold : FontWeights.Normal, null);
            tt.Margin = new Thickness(0, 3, 0, 0);
            sp.Children.Add(tt);
            if (state == 1 && body != null)
            {
                TextBlock b = Note(body, 11.5, "Muted");
                b.Margin = new Thickness(0, 3, 0, 0);
                sp.Children.Add(b);
            }
            if (state == 1 && action != null)
            {
                var fe = action as FrameworkElement;
                if (fe != null) fe.Margin = new Thickness(0, 9, 0, 2);
                sp.Children.Add(action);
            }
            g.Children.Add(sp);
            return g;
        }

        private static Button Small(Button b)
        {
            b.Padding = new Thickness(11, 6, 12, 6);
            b.FontSize = 12;
            b.Margin = new Thickness(0, 0, 6, 6);
            b.HorizontalAlignment = HorizontalAlignment.Left;
            return b;
        }

        private void BuildSpotifySetup(StackPanel sp, Soloist so, SpotifyPhase ph)
        {
            bool installed = so.Installed;
            int s1 = installed ? 2 : 1;
            int s2 = !installed ? 0 : (ph == SpotifyPhase.NeedsKey || _spChangeKey ? 1 : 2);
            int s3 = s1 == 2 && s2 == 2 ? 1 : 0;

            TextBlock intro = Note("Spotify's own small player with this tab as its screen, so the big Spotify app can stay closed. Optional, and it needs Spotify Premium.", 11.5, "Muted");
            intro.Margin = new Thickness(0, 0, 0, 12);
            if (!installed) sp.Children.Add(intro); // once the player is here, the steps speak for themselves

            // 1 - the player itself
            UIElement a1;
            if (ph == SpotifyPhase.Installing)
            {
                var busy = new StackPanel();
                busy.Children.Add(Busy());
                a1 = busy;
            }
            else a1 = Small(IconText("", "Get it from Spotify", "Downloads the player from Spotify and checks Spotify's signature on it", (s, e) => _c.Spotify.Install()));
            string b1 = ph == SpotifyPhase.Installing ? "Downloading from Spotify and checking its signature…"
                : (so.Detail ?? "One small download, straight from Spotify. It is only installed if Spotify's own signature on it is valid.");
            sp.Children.Add(SetupStep(1, "Get Spotify's light player", b1, s1, a1));

            // 2 - your key
            var a2 = new StackPanel();
            a2.Children.Add(Small(IconText("", "Open Spotify's key page", "Opens developer.spotify.com in your browser", (s, e) => OpenUrl(Soloist.KeyPage))));
            Border kf = KeyField(out _spKey);
            kf.Margin = new Thickness(0, 2, 0, 8);
            a2.Children.Add(kf);
            var row2 = new WrapPanel();
            row2.Children.Add(Small(IconText("", "Paste", "Paste the key you copied", (s, e) =>
            {
                try { if (Clipboard.ContainsText()) _spKey.Password = (Clipboard.GetText() ?? "").Trim(); } catch (Exception) { }
            })));
            Button save = Btn("Primary", "Save key", "Give the key to the player", (s, e) => SaveSpotifyKey());
            save.Padding = new Thickness(14, 6, 14, 6);
            save.FontSize = 12.5;
            save.Margin = new Thickness(0, 0, 6, 6);
            row2.Children.Add(save);
            if (_spChangeKey) row2.Children.Add(Small(Btn("Soft", "Cancel", "Keep the key you have", (s, e) => { _spChangeKey = false; FillSpotify(true); })));
            a2.Children.Add(row2);
            string b2 = ph == SpotifyPhase.NeedsKey && so.Detail != null ? so.Detail
                : "Sign in on Spotify's page, create a key, copy it and paste it here. The key goes straight to the player; Forest Focus does not keep it.";
            sp.Children.Add(SetupStep(2, "Add your own key", b2, s2, a2));

            // 3 - sign in by picking the device once
            string b3 = ph == SpotifyPhase.Starting ? "Starting the player…"
                : "Open Spotify on your phone (same Wi-Fi) or on this PC, tap the devices icon and choose \"" + so.DeviceName + "\". You only do this once.";
            sp.Children.Add(SetupStep(3, "Pick \"" + so.DeviceName + "\" in Spotify", b3, s3, ph == SpotifyPhase.Starting ? (UIElement)Busy() : null));
        }

        /// <summary>A thin bar that slides back and forth while something is being fetched (still with reduced motion).</summary>
        private FrameworkElement Busy()
        {
            var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Width = 200, HorizontalAlignment = HorizontalAlignment.Left, ClipToBounds = true };
            track.SetResourceReference(Border.BackgroundProperty, "Track");
            var bar = new Border { Height = 4, Width = 64, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
            bar.SetResourceReference(Border.BackgroundProperty, "Sage");
            var tt = new TranslateTransform(Reduced ? 68 : -64, 0);
            bar.RenderTransform = tt;
            track.Child = bar;
            if (!Reduced)
            {
                var a = new DoubleAnimation(-64, 200, TimeSpan.FromMilliseconds(1300)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                Timeline.SetDesiredFrameRate(a, 30);
                track.Loaded += (s, e) => tt.BeginAnimation(TranslateTransform.XProperty, a);
                track.Unloaded += (s, e) => tt.BeginAnimation(TranslateTransform.XProperty, null);
            }
            return track;
        }

        private Border KeyField(out PasswordBox box)
        {
            var b = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(12, 2, 8, 2) };
            b.SetResourceReference(Border.BackgroundProperty, "Surface");
            b.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            var g = new Grid();
            var pb = new PasswordBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0, 5, 0, 5), MaxLength = 4096, ContextMenu = null };
            pb.SetResourceReference(ForegroundProperty, "Cream");
            pb.SetResourceReference(PasswordBox.CaretBrushProperty, "Sage");
            pb.SetResourceReference(PasswordBox.SelectionBrushProperty, "Sage");
            pb.PreviewMouseLeftButtonDown += (s, e) => TakeKeyboard(pb);
            pb.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; SaveSpotifyKey(); } };
            TextBlock h = Text("Paste your key here", 13, "Muted", FontWeights.Normal, null);
            h.IsHitTestVisible = false;
            h.VerticalAlignment = VerticalAlignment.Center;
            h.Margin = new Thickness(2, 0, 0, 0);
            pb.PasswordChanged += (s, e) => { h.Visibility = pb.SecurePassword.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            System.Windows.Automation.AutomationProperties.SetName(pb, "Spotify player key");
            g.Children.Add(h);
            g.Children.Add(pb);
            b.Child = g;
            box = pb;
            return b;
        }

        private void SaveSpotifyKey()
        {
            if (_spKey == null) return;
            string key = _spKey.Password;
            _spKey.Clear();
            _spChangeKey = false;
            _c.Spotify.SaveKey(key);
        }

        private void BuildSpotifyOff(StackPanel sp)
        {
            TextBlock t = Note("Spotify's light player is switched off.", 12.5, "Cream");
            t.Margin = new Thickness(0, 4, 0, 10);
            sp.Children.Add(t);
            sp.Children.Add(Small(IconText("", "Start it", "Start Spotify's light player", (s, e) => _c.Spotify.Start())));
        }

        private void BuildSpotifyFailed(StackPanel sp, Soloist so)
        {
            TextBlock head = Text("Spotify's light player stopped", 13, "Cream", FontWeights.SemiBold, null);
            head.Margin = new Thickness(0, 2, 0, 4);
            sp.Children.Add(head);
            TextBlock why = Note(so.Detail ?? "It did not say why.", 12, "Gold");
            why.Margin = new Thickness(0, 0, 0, 10);
            sp.Children.Add(why);
            var row = new WrapPanel();
            row.Children.Add(Small(IconText("", "Try again", "Start the player again", (s, e) => _c.Spotify.Restart())));
            row.Children.Add(Small(IconText("", "Download it again", "Fetch the current player from Spotify", (s, e) => _c.Spotify.Install())));
            row.Children.Add(Small(Btn("Soft", "Change key", "Enter a different key", (s, e) => { _spChangeKey = true; FillSpotify(true); })));
            sp.Children.Add(row);
            string tail = so.LogTail(4);
            if (!string.IsNullOrEmpty(tail))
            {
                TextBlock log = Note(tail, 10.5, "Muted");
                log.Margin = new Thickness(0, 6, 0, 0);
                sp.Children.Add(log);
            }
        }

        private void BuildSpotifyReady(StackPanel sp, Soloist so)
        {
            SoloistState st = so.State;
            string status = st.IsActive ? "Playing on this PC as \"" + so.DeviceName + "\"."
                : "Ready. Choose \"" + so.DeviceName + "\" in the device list of any Spotify app, or paste a link here.";
            var statusRow = new Grid { Margin = new Thickness(0, 2, 0, 10) };
            statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var dot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(1, 5, 0, 0) };
            dot.SetResourceReference(Shape.FillProperty, "Sage");
            statusRow.Children.Add(dot);
            TextBlock stText = Note(status, 12, "Cream");
            Grid.SetColumn(stText, 1);
            statusRow.Children.Add(stText);
            sp.Children.Add(statusRow);

            // a link to play
            var linkRow = new Grid();
            linkRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            linkRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            linkRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Border field = Field(out _spLink, "Paste a Spotify link", "Spotify link");
            _spLink.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; PlayLink(false); } };
            linkRow.Children.Add(field);
            Button play = Btn("Icon", "", "Play this link", (s, e) => PlayLink(false));
            Button queue = Btn("Icon", "", "Add this song to the queue", (s, e) => PlayLink(true));
            play.Width = play.Height = queue.Width = queue.Height = 34;
            play.FontSize = queue.FontSize = 12;
            play.Margin = new Thickness(7, 0, 0, 0);
            queue.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(play, 1);
            Grid.SetColumn(queue, 2);
            linkRow.Children.Add(play);
            linkRow.Children.Add(queue);
            sp.Children.Add(linkRow);
            _spMsg = Note(st.LastError ?? "", 11.5, "Gold");
            _spMsg.Margin = new Thickness(2, 6, 0, 0);
            _spMsg.Visibility = string.IsNullOrEmpty(st.LastError) ? Visibility.Collapsed : Visibility.Visible;
            sp.Children.Add(_spMsg);
            _spCopied = Small(IconText("", "Play the link you copied", "Play the Spotify link that is on the clipboard", (s, e) =>
            {
                if (_spCopiedUri == null) return;
                _c.Spotify.Play(_spCopiedUri);
                _spCopied.Visibility = Visibility.Collapsed;
            }));
            _spCopied.Margin = new Thickness(0, 8, 0, 0);
            _spCopied.Visibility = Visibility.Collapsed;
            sp.Children.Add(_spCopied);

            // pinned music
            TextBlock cap = Caption("PINNED");
            cap.Margin = new Thickness(0, 16, 0, 6);
            sp.Children.Add(cap);
            var pins = new WrapPanel();
            foreach (MusicPin pin in _c.Settings.Pins)
            {
                MusicPin p = pin;
                string name = string.IsNullOrEmpty(p.Title) ? "Pinned music" : p.Title;
                var label = new TextBlock { Text = name, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis };
                Button b = Small(Btn("Soft", label, name + "  ·  click to play, right-click to unpin", (s, e) => _c.Spotify.Play(p.Uri)));
                b.MouseRightButtonUp += (s, e) =>
                {
                    e.Handled = true;
                    _c.Settings.Pins.Remove(p);
                    _c.SaveSettings();
                    FillSpotify(true);
                };
                pins.Children.Add(b);
            }
            string kind, ctxUri;
            bool canPin = SpotifyLink.TryParse(st.ContextUri, out ctxUri, out kind) && (kind == "playlist" || kind == "album") && !_c.Settings.Pins.Any(x => x.Uri == ctxUri);
            if (canPin)
            {
                string ctxName = st.ContextName;
                pins.Children.Add(Small(IconText("", "Pin what is playing", "Keep this " + kind + " here so it starts with one click", (s, e) => AddPin(ctxUri, ctxName, kind))));
            }
            sp.Children.Add(pins);
            if (_c.Settings.Pins.Count == 0 && !canPin)
                sp.Children.Add(Note("Play a playlist or an album, then pin it here: after that it starts with one click.", 11.5, "Muted"));

            // the player's own volume
            _spVol = new Slider { Minimum = 0, Maximum = 100, Width = 132, SmallChange = 2, LargeChange = 10, Value = st.Volume >= 0 ? st.Volume : _c.Settings.SpotifyVolume };
            _spVol.SetResourceReference(StyleProperty, "SoftSlider");
            System.Windows.Automation.AutomationProperties.SetName(_spVol, "Spotify player volume");
            _spVol.ValueChanged += (s, e) => { if (!_spSetting) _c.Spotify.SetVolume(_spVol.Value); };
            Grid volRow = Row("Player volume", "Only this player, not the whole PC", _spVol);
            volRow.Margin = new Thickness(0, 14, 0, 6);
            sp.Children.Add(volRow);

            // housekeeping
            var foot = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foot.Children.Add(Small(Btn("Soft", "Restart player", "Stop and start Spotify's light player", (s, e) => _c.Spotify.Restart())));
            foot.Children.Add(Small(Btn("Soft", "Change key", "Enter a different key", (s, e) => { _spChangeKey = true; FillSpotify(true); })));
            Button forget = null;
            forget = Small(Btn("Soft", "Sign out", "Remove the saved key and sign-in from this PC", (s, e) =>
            {
                // two clicks, so a slip of the mouse cannot sign you out
                if ((DateTime.UtcNow - _spForgetArmedUtc).TotalSeconds > 5)
                {
                    _spForgetArmedUtc = DateTime.UtcNow;
                    forget.Content = "Click again to sign out";
                    return;
                }
                _spForgetArmedUtc = DateTime.MinValue;
                _c.Spotify.Forget();
            }));
            foot.Children.Add(forget);
            sp.Children.Add(foot);
            string about = "Spotify light player" + (string.IsNullOrEmpty(so.Version) ? "" : " " + so.Version);
            if (so.ExpiresInDays >= 0) about += "  ·  refreshes itself from Spotify in about " + so.ExpiresInDays + " days";
            sp.Children.Add(Note(about, 10.5, "Muted"));
        }

        private void SyncSpotifyVolume()
        {
            if (_spVol == null || _spVol.IsMouseCaptureWithin) return;
            double v = _c.Spotify.State.Volume;
            if (v < 0 || Math.Abs(_spVol.Value - v) < 0.5) return;
            _spSetting = true;
            _spVol.Value = v;
            _spSetting = false;
        }

        private void SpotifyMessage(string text)
        {
            if (_spMsg == null) return;
            _spMsg.Text = text ?? "";
            _spMsg.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void PlayLink(bool queue)
        {
            if (_spLink == null) return;
            string uri, kind;
            if (!SpotifyLink.TryParse(_spLink.Text, out uri, out kind) || !SpotifyLink.Playable(kind))
            {
                SpotifyMessage("That is not a link to a song, an album or a playlist on Spotify.");
                return;
            }
            if (queue && kind != "track")
            {
                SpotifyMessage("Only single songs can be added to the queue. Press play for an album or a playlist.");
                return;
            }
            SpotifyMessage(null);
            if (queue) _c.Spotify.AddToQueue(uri); else _c.Spotify.Play(uri);
            _spLink.Text = "";
        }

        /// <summary>When the Spotify view opens and a Spotify link is on the clipboard, offer to play it (nothing is read otherwise).</summary>
        private void LookForCopiedLink()
        {
            if (_spCopied == null || !Showing(TabMusic) || _c.Settings.MusicView != "Spotify") return;
            string uri = null, kind = null;
            try
            {
                if (Clipboard.ContainsText())
                {
                    string text = Clipboard.GetText() ?? "";
                    if (text.Length > 400 || !SpotifyLink.TryParse(text, out uri, out kind) || !SpotifyLink.Playable(kind)) uri = null;
                }
            }
            catch (Exception) { uri = null; }
            _spCopiedUri = uri;
            _spCopied.Visibility = uri != null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void AddPin(string uri, string name, string kind)
        {
            if (_c.Settings.Pins.Any(x => x.Uri == uri)) return;
            var pin = new MusicPin { Uri = uri, Title = string.IsNullOrEmpty(name) ? (kind == "album" ? "Album" : "Playlist") : name, CoverUrl = "" };
            _c.Settings.Pins.Add(pin);
            _c.SaveSettings();
            FillSpotify(true);
            if (string.IsNullOrEmpty(name)) NamePin(pin);
        }

        /// <summary>Asks Spotify's public "oEmbed" page for the name of a pinned playlist / album (sends only its link).</summary>
        private async void NamePin(MusicPin pin)
        {
            string url = SpotifyLink.ToUrl(pin.Uri);
            if (url == null) return;
            string json = null;
            try { json = await Task.Run(() => { int st; return Http.GetString("https://open.spotify.com/oembed?url=" + Uri.EscapeDataString(url), 6000, 64 * 1024, out st); }); }
            catch (Exception) { }
            object o;
            if (json == null || !Json.TryParse(json, out o)) return;
            string title = (Json.Str(o, "title", "") ?? "").Trim();
            if (title.Length == 0 || !_c.Settings.Pins.Contains(pin)) return;
            pin.Title = title.Length > 60 ? title.Substring(0, 60) : title;
            _c.SaveSettings();
            if (Showing(TabMusic)) FillSpotify(true);
        }

        private static void OpenUrl(string url)
        {
            if (!Http.IsHttps(url)) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception) { }
        }
    }
}
