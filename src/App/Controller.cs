using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using ForestFocus.Audio;
using ForestFocus.Core;
using Microsoft.Win32;

namespace ForestFocus.App
{
    internal static class Fmt
    {
        /// <summary>Countdown "18:42" (or "1:05:00").</summary>
        public static string Countdown(TimeSpan t)
        {
            long s = (long)Math.Ceiling(t.TotalSeconds - 0.0005);
            if (s < 0) s = 0;
            if (s >= 3600) return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", s / 3600, (s / 60) % 60, s % 60);
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", s / 60, s % 60);
        }

        /// <summary>Stopwatch "01:22:05".</summary>
        public static string Stopwatch(TimeSpan t)
        {
            long s = (long)Math.Floor(Math.Max(0, t.TotalSeconds));
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", s / 3600, (s / 60) % 60, s % 60);
        }

        public static string Human(double seconds) { return IslandHub.Human(seconds); }
    }

    /// <summary>
    /// Owns the ONE timer engine, statistics store and sound service, plus Windows integration (sleep/lock, idle,
    /// fullscreen, display changes, tray). Islands on every display are views managed by the IslandManager.
    /// </summary>
    internal sealed class Controller
    {
        public readonly string DataDir;
        public AppSettings Settings;
        public readonly StatsStore Stats;
        public readonly TimerEngine Engine;
        public readonly SoundService Sound = new SoundService();
        public readonly IslandHub Hub;
        public IslandManager Manager;
        public MediaHub Media;
        public Soloist Spotify;
        public LyricsService Lyrics;
        public readonly SystemVolume Volume = new SystemVolume();
        public readonly ClipboardHistory Clip = new ClipboardHistory();
        public readonly SysMon Monitor = new SysMon();
        public CalendarService Calendar;
        public BatteryService Battery;
        public Automations Auto;

        // Time: this part's services (right below this line)
        public TimeService Time;
        private IslandNote _noteUp;     // the card on screen, while it has buttons or stays until it is answered
        private IslandNote _noteBack;   // a card that stays, pushed away by the dashboard: it comes back when the dashboard folds away

        // Sound: this part's services (right below this line)
        public SoundWatch Sounds;

        // Clip: this part's services (right below this line)
        public ClipHands ClipHands;     // the only way a click reaches the clipboard, the keyboard or another window

        // Pc: this part's services (right below this line)
        public PcService Pc;
        public GameBackdropService Backdrop; // "Desktop when tabbed out" (a game's black screen goes away)
        public ControlService PcControl;    // control: quick switches and power buttons in Tools > PC

        // Game: the Game tab's Fortnite resolution switch
        public GameResService GameRes;
        public CrosshairService Crosshair;

        public void ShowCrosshairTab()
        {
            Settings.GameView = "Crosshair";
            if (Manager != null && Manager.Nearest() != null) Manager.Nearest().ShowCrosshair();
        }

        /// <summary>A crosshair setting changed (from the Game tab or the tray): save, show it, redraw the tabs.</summary>
        public void CrosshairChanged(bool preview)
        {
            Settings.Normalize();
            SaveSettings();
            if (Crosshair != null) { if (preview) Crosshair.Preview(); else Crosshair.Update(); }
            if (Manager != null) foreach (IslandWindow w in Manager.Windows) w.CrosshairSettingsChanged();
        }

        // Keys: this part's services (right below this line)
        public Hotkeys Keys;            // the shortcuts that work from other programs (none by default)

        // Pill: this part's services (right below this line)
        public IslandPulse Pulse;       // the loudness for the small islands (shares the light's meter)

        // Downloads: this part's services (right below this line)
        public DownloadService Downloads;

        // Comforts: this part's services (right below this line)

        /// <summary>
        /// A game counts as open right now (it is in front, or was until half a minute ago). New cards and new
        /// sounds wait while this is true, also when the game does not own the whole screen.
        /// </summary>
        public bool GameOpen { get { return Auto != null && Auto.Game != null; } }

        /// <summary>Test runs only (--snapshot): every window is kept far off the screen and drawn to picture files.</summary>
        public bool Offscreen;
        public const int OffscreenShift = -20000;

        /// <summary>Name of the display a fullscreen app fills right now (null = none), whatever the "quiet" setting says.</summary>
        public string FullscreenDisplay { get; private set; }
        /// <summary>An exclusive fullscreen game or a presentation is running.</summary>
        public bool Exclusive { get; private set; }

        private LyricsOverlay _lyricLine;
        private DisplayInfo _lyricHome;
        private DispatcherTimer _lyricTimer, _notesTimer;
        private EdgeLight _light;
        private string _lightCover = "\n";
        private DateTime _lastMonitorUtc = DateTime.MinValue;
        private bool _wasPlaying;
        private readonly NoteQueue _notesWaiting = new NoteQueue(); // notes wait here while a game is in front, the PC is locked or a card is showing
        private Notebook _book;
        private bool _notesDirty;
        private TrayIcon _tray;
        private readonly DispatcherTimer _timer;
        private readonly double? _workOverride, _breakOverride;
        private readonly string _spotifyWs;

        private DateTime _lastFlushUtc = DateTime.UtcNow;
        private DateTime _lastBusyCheckUtc = DateTime.MinValue;
        private DateTime _lastIdleCheckUtc = DateTime.MinValue;
        private DateTime _lastDay = DateTime.Now.Date;
        private bool _exiting;
        private bool _systemPaused;   // we paused because of sleep/lock (not the user)
        private bool _locked;         // never auto-resume behind the lock screen
        private readonly int _pid = System.Diagnostics.Process.GetCurrentProcess().Id;
        public bool Busy { get; private set; }      // fullscreen / presentation (any display)
        public bool QuietTime { get; private set; } // Windows quiet time / do-not-disturb

        public Controller(string dataDirOverride, double? workSecondsOverride, double? breakSecondsOverride, string spotifyWsOverride)
        {
            _spotifyWs = spotifyWsOverride;
            _workOverride = workSecondsOverride;
            _breakOverride = breakSecondsOverride;
            DataDir = dataDirOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForestFocus");
            Directory.CreateDirectory(DataDir);
            Settings = JsonStore.Load<AppSettings>(SettingsPath) ?? new AppSettings();
            if (TestArgs.Get("style") != null) Settings.Theme = TestArgs.Get("style");
            if (TestArgs.Get("accent") != null) Settings.Accent = TestArgs.Get("accent");
            if (TestArgs.Get("glass") != null) Settings.Glass = TestArgs.Get("glass") != "0";
            if (TestArgs.Get("reduced") != null) Settings.ReducedMotion = TestArgs.Get("reduced") == "0" ? "Off" : "On";
            if (TestArgs.Get("motion") != null) Settings.LiquidMotion = TestArgs.Get("motion") == "liquid";
            if (TestArgs.Active) Sound.Silent = true; // a test run is never heard: the owner may be listening to something
            Settings.Normalize();
            if (!TestArgs.Active) Settings.LaunchAtStartup = LaunchAtStartupNow(Settings.LaunchAtStartup);
            Stats = new StatsStore(Path.Combine(DataDir, "stats.json"), () => DateTime.Now);
            Stats.Load(); // closes any session left open by a crash (its saved time is kept exactly once)
            Engine = new TimerEngine(new UnbiasedClock());
            Engine.BreakGate = () => !(Settings.QuietInFullscreen && Busy);
            Sound.ShouldStayQuiet = () => Busy || QuietTime;
            Hub = new IslandHub(Engine, Sound, Stats, () => Settings);
            Hub.SuppressCards = () => _exiting;
            Hub.Flushed += () => _lastFlushUtc = DateTime.UtcNow;
            if (dataDirOverride != null)
            {
                // test runs only: log every sound actually played, so automated tests can verify "once per event"
                string log = Path.Combine(DataDir, "sounds.log");
                Sound.Played += ev => { try { File.AppendAllText(log, DateTime.Now.ToString("HH:mm:ss.fff") + " " + ev + Environment.NewLine); } catch { } };
            }
            ApplySettingsToEngine();
            _timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(250) };
            _timer.Tick += (s, e) => OnTick();
        }

        public string SettingsPath { get { return Path.Combine(DataDir, "settings.json"); } }

        public void Run(bool launchedAtStartup, bool autostart)
        {
            var res = Application.Current.Resources;
            using (var s = typeof(Controller).Assembly.GetManifestResourceStream("ForestFocus.Styles.xaml"))
                res.MergedDictionaries.Add((ResourceDictionary)System.Windows.Markup.XamlReader.Load(s));
            Theme.Apply(res, Settings);

            Spotify = new Soloist(Application.Current.Dispatcher, DataDir, () => Settings, _spotifyWs);
            Media = new MediaHub(Application.Current.Dispatcher);
            Media.Attach(Spotify);
            Lyrics = new LyricsService(Application.Current.Dispatcher, DataDir, () => Settings);
            Calendar = new CalendarService(Application.Current.Dispatcher, DataDir, () => Settings);
            Battery = new BatteryService(Application.Current.Dispatcher, () => Settings);
            GameRes = new GameResService(Application.Current.Dispatcher, DataDir);
            Crosshair = new CrosshairService(Application.Current.Dispatcher, () => Settings);
            Auto = new Automations(this);
            // Time: created here (right below this line)
            Time = new TimeService(this);
            Time.Changed += () => { if (Manager != null) foreach (IslandWindow w in Manager.Windows) w.TimeChanged(); };

            // Sound: created here (right below this line)
            Sounds = new SoundWatch(this, Application.Current.Dispatcher);
            Sounds.DevicesChanged += () => { foreach (IslandWindow w in Manager.Windows) w.SoundDevicesChanged(); };
            Sounds.MicChanged += () => { foreach (IslandWindow w in Manager.Windows) w.MicDotChanged(); };

            // Clip: created here (right below this line)
            ClipHands = ClipSetup.Start(this);

            // Pc: created here (right below this line)
            Pc = new PcService(this);
            Pc.Changed += () => { if (Manager != null) foreach (IslandWindow w in Manager.Windows) w.PcChanged(); };
            PcControl = new ControlService(this, Application.Current.Dispatcher);
            PcControl.Changed += () => { if (Manager != null) foreach (IslandWindow w in Manager.Windows) w.ControlChanged(); };

            // Keys: created here (right below this line)
            Keys = new Hotkeys(this);
            Keys.Changed += () => { if (Manager != null) foreach (IslandWindow w in Manager.Windows) w.KeysChanged(); };

            // Pill: created here (right below this line)
            Pulse = new IslandPulse(Application.Current.Dispatcher, TestArgs.Active);
            Pulse.Sampled += level => { if (Manager != null) foreach (IslandWindow w in Manager.Windows) w.PulseSampled(level); };
            PillDemo.Apply(this);

            // Downloads: created here (right below this line)
            Downloads = new DownloadService(this, Application.Current.Dispatcher);
            Downloads.Apply();
            Backdrop = new GameBackdropService(this);

            // Comforts: created here (right below this line)
            LoadNotes();
            Manager = new IslandManager(this);
            Media.Changed += OnMediaChanged;
            Lyrics.Changed += OnLyricsChanged;
            Spotify.Changed += () => { foreach (IslandWindow w in Manager.Windows) w.SpotifyChanged(); };
            Clip.Changed += () => { foreach (IslandWindow w in Manager.Windows) w.ClipboardChanged(); };
            Clip.Private = CalendarAddress.LooksLikeOne; // a calendar's secret address is never listed among the copied texts
            Calendar.Changed += () => { foreach (IslandWindow w in Manager.Windows) w.CalendarChanged(); };
            Battery.Changed += () => { foreach (IslandWindow w in Manager.Windows) w.BatteryChanged(); };
            Battery.Low += OnBatteryLow;
            Auto.Changed += () => { foreach (IslandWindow w in Manager.Windows) w.RulesChanged(); };
            Engine.Event += OnEngineEventForRules;
            Manager.Reconcile();
            Clip.SetEnabled(ClipboardWanted);
            Battery.Start();
            _tray = new TrayIcon(this);
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            Sound.WarmUp();
            _timer.Start();
            Media.Start();
            // The Spotify light player was removed on the owner's wish (2026-12-05): it is never started or updated.
            if (Settings.StartSessionOnLaunch || autostart) Engine.Start();
            Manager.RefreshAll();
        }

        // ------------------------------------------------------------ settings

        public void ApplySettingsToEngine()
        {
            Engine.WorkDuration = _workOverride.HasValue ? TimeSpan.FromSeconds(_workOverride.Value) : TimeSpan.FromMinutes(Settings.WorkMinutes);
            Engine.BreakDuration = _breakOverride.HasValue ? TimeSpan.FromSeconds(_breakOverride.Value) : TimeSpan.FromSeconds(Settings.BreakSeconds);
            if (_workOverride.HasValue) Engine.Grace = TimeSpan.FromMilliseconds(400);
            Sound.Enabled = Settings.SoundEnabled;
            Sound.Volume = Settings.Volume;
            SoundTheme t = SoundService.ParseTheme(Settings.SoundTheme);
            if (t != Sound.Theme) { Sound.Theme = t; Sound.WarmUp(); }
        }

        public void SaveSettings()
        {
            Settings.Normalize();
            ApplySettingsToEngine();
            try { JsonStore.Save(SettingsPath, Settings); } catch { }
            if (Manager == null || _exiting) return;
            // switches that act outside the island take effect at once
            Clip.SetEnabled(ClipboardWanted);
            if (Settings.LyricsOnline && Lyrics.State == LyricsState.Off) Lyrics.Retry();
            UpdateAmbient();
        }

        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        public void SetLaunchAtStartup(bool on)
        {
            // Per-user Run entry only (no admin, no scheduled tasks). Written only when the user turns it on.
            if (TestArgs.Active) { Settings.LaunchAtStartup = on; SaveSettings(); return; } // a test run never touches the real sign-in entry
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (k == null) return;
                    if (on) k.SetValue(StartupEntry.Name, StartupEntry.Command(System.Reflection.Assembly.GetExecutingAssembly().Location));
                    else if (k.GetValue(StartupEntry.Name) != null) k.DeleteValue(StartupEntry.Name, false);
                }
                if (on)
                {
                    // "Disabled" in Task Manager's startup list is kept in a second place: on must really be on.
                    using (RegistryKey a = Registry.CurrentUser.OpenSubKey(RunApprovedKeyPath, true))
                        if (a != null && a.GetValue(StartupEntry.Name) != null) a.DeleteValue(StartupEntry.Name, false);
                }
                Settings.LaunchAtStartup = on;
                SaveSettings();
            }
            catch { }
        }

        /// <summary>
        /// What Windows will really do at sign-in. Setup, or the startup list in Task Manager, may have changed it
        /// since the app last saved its settings, and the switch in Settings has to show the truth.
        /// </summary>
        private static bool LaunchAtStartupNow(bool fallback)
        {
            try
            {
                string run = null;
                byte[] approved = null;
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                    if (k != null) run = k.GetValue(StartupEntry.Name) as string;
                using (RegistryKey a = Registry.CurrentUser.OpenSubKey(RunApprovedKeyPath, false))
                    if (a != null) approved = a.GetValue(StartupEntry.Name) as byte[];
                return StartupEntry.IsOn(run, approved);
            }
            catch (Exception) { return fallback; }
        }

        // ------------------------------------------------------------ queries

        public SessionTotals Totals() { return SessionTotals.From(Engine); }
        public double Pending() { return Engine.InSession ? Stats.PendingStudy(Totals()) : 0; }
        public double TodayStudy() { return Stats.StudyOn(DateTime.Now.Date, Pending()); }
        public int TodayBreaks() { return Stats.DayOrEmpty(DateTime.Now).Breaks + (Engine.InSession ? Stats.PendingBreaks(Totals()) : 0); }
        public int TodayIntervals() { return Stats.DayOrEmpty(DateTime.Now).Intervals + (Engine.InSession ? Stats.PendingIntervals(Totals()) : 0); }

        public bool ReducedMotion
        {
            get
            {
                if (Settings.ReducedMotion == "On") return true;
                if (Settings.ReducedMotion == "Off") return false;
                try { return !SystemParameters.ClientAreaAnimation; } catch { return false; }
            }
        }

        // ------------------------------------------------------------ commands (from any island; all islands follow)

        public void PrimaryAction()
        {
            if (!Engine.InSession) Engine.Start();
            else if (Engine.IsPaused) { _systemPaused = false; Engine.Resume(); }
            else Engine.Pause();
            Manager.RefreshAll();
        }

        /// <summary>The two halves of the main button by themselves (for automations). False = there was nothing to do.</summary>
        public bool StartOrResume()
        {
            if (Engine.InSession && !Engine.IsPaused) return false;
            if (!Engine.InSession) Engine.Start();
            else { _systemPaused = false; Engine.Resume(); }
            Manager.RefreshAll();
            return true;
        }

        public bool PauseSession()
        {
            if (!Engine.IsRunning) return false;
            Engine.Pause();
            Manager.RefreshAll();
            return true;
        }

        public void BreakNow() { Engine.BreakNow(); Manager.RefreshAll(); }
        public void SkipBreak() { Engine.SkipBreak(); Manager.RefreshAll(); }
        public void ResetInterval() { Engine.ResetInterval(); Manager.RefreshAll(); }
        public void EndSession() { Engine.EndSession(); Manager.RefreshAll(); }

        public void Exit()
        {
            if (_exiting) return;
            _exiting = true;
            try
            {
                _timer.Stop();
                if (Engine.InSession) Engine.EndSession(); // records the session; no sound/card while exiting
                SaveSettings();
                FlushNotes();
            }
            catch { }
            finally
            {
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
                if (_tray != null) _tray.Dispose();
                Sound.Dispose();
                ShutdownExtras();
                if (Manager != null) Manager.CloseAll();
                Application.Current.Shutdown();
            }
        }

        /// <summary>Called from crash handlers / Windows shutdown: persist without UI.</summary>
        public void EmergencySave()
        {
            try
            {
                if (Engine.InSession) Stats.EndSession(Totals());
                JsonStore.Save(SettingsPath, Settings);
            }
            catch { }
            try { if (_notesDirty) _book.Save(NotesPath); } catch { }
        }

        // ------------------------------------------------------------ music, light, lyrics

        private void OnMediaChanged()
        {
            Lyrics.Follow(Media.Current);
            foreach (IslandWindow w in Manager.Windows) w.MediaChanged();
            UpdateAmbient();
            MediaTrack t = Media.Current;
            bool playing = t != null && t.Playing;
            if (playing != _wasPlaying)
            {
                _wasPlaying = playing;
                Auto.Signal(playing ? TriggerKind.MusicStart : TriggerKind.MusicStop, null);
            }
        }

        private void OnLyricsChanged()
        {
            foreach (IslandWindow w in Manager.Windows) w.LyricsChanged();
            UpdateAmbient();
        }

        /// <summary>
        /// Decides whether the two things that live outside the island are on: the light around the screen and the
        /// lyric line above the taskbar. Both need real music (not a video or a call), and both keep away from a
        /// display that a game, a film or a presentation fills, whatever the "quiet" setting says.
        /// </summary>
        private void UpdateAmbient()
        {
            if (_exiting || Manager == null || Media == null || Lyrics == null) return;
            MediaTrack t = Media.Current;
            bool playing = t != null && t.Playing && t.HasInfo && !_locked && !Offscreen && !Exclusive;
            bool music = playing && MediaApp.LooksLikeMusic(t.Id, t.IsSpotifyLight, t.Album, t.DurationMs, Lyrics.Found && Lyrics.TrackKey == t.TrackKey);

            // ---- the light around the screen
            LightArea[] areas = null;
            bool glow = music && Settings.EdgeGlow;
            if (glow)
            {
                var list = new List<LightArea>();
                foreach (DisplayInfo d in Manager.DisplaysNow)
                {
                    if (FullscreenDisplay != null && d.Name == FullscreenDisplay) continue;
                    IslandWindow w = Manager.WindowOn(d);
                    list.Add(new LightArea { L = d.Bounds.L, T = d.Bounds.T, W = d.Bounds.W, H = d.Bounds.H, Scale = d.Scale, Above = w != null && w.IsVisible ? w.Handle : IntPtr.Zero });
                }
                areas = list.ToArray();
                glow = areas.Length > 0;
            }
            if (glow || _light != null)
            {
                if (_light == null) _light = new EdgeLight();
                if (glow && t.CoverKey != _lightCover)
                {
                    _lightCover = t.CoverKey;
                    bool colourful;
                    _light.SetColours(Art.Colours(t.Cover, 4, out colourful));
                }
                _light.Set(glow, Settings.EdgeGlowStrength, ReducedMotion, areas);
            }

            // ---- the line being sung, above the taskbar of the main display
            DisplayInfo home = null;
            if (playing && Settings.DesktopLyrics && Lyrics.State == LyricsState.Synced && Lyrics.TrackKey == t.TrackKey)
            {
                foreach (DisplayInfo d in Manager.DisplaysNow)
                    if (d.Primary && !(FullscreenDisplay != null && d.Name == FullscreenDisplay)) home = d;
            }
            _lyricHome = home;
            if (home != null)
            {
                if (_lyricLine == null) _lyricLine = new LyricsOverlay();
                if (_lyricTimer == null)
                {
                    _lyricTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
                    _lyricTimer.Tick += (s, e) => LyricTick();
                }
                if (!_lyricTimer.IsEnabled) _lyricTimer.Start();
                LyricTick();
            }
            else
            {
                if (_lyricTimer != null) _lyricTimer.Stop();
                if (_lyricLine != null) _lyricLine.HideLine(ReducedMotion);
            }
        }

        private void LyricTick()
        {
            MediaTrack t = Media.Current;
            DisplayInfo home = _lyricHome;
            if (t == null || home == null || _lyricLine == null) return;
            // a touch early, so the line is there as it is sung
            int i = Lyrics.IndexAt(t.PositionNow(DateTime.UtcNow) + 180);
            _lyricLine.ShowLine(Lyrics.LineAt(i), home.Work, home.Scale, ReducedMotion);
        }

        // ------------------------------------------------------------ tools

        /// <summary>
        /// The clipboard history is fed by Windows only in the real app. A test run draws its pictures from sample
        /// entries and never looks at what you copy.
        /// </summary>
        private bool ClipboardWanted { get { return Settings.ClipboardHistory && !Offscreen; } }

        /// <summary>
        /// A short note that pops out of every island (a low battery, a calendar reminder, an automation's message):
        /// an icon, a title and one line. While a game or a presentation is in front, the PC is locked, an eye break
        /// or another card is showing, it waits and shows when the way is free (for up to two hours); several waiting
        /// notes become one card, so the end of a match is not followed by a row of cards.
        /// </summary>
        public void Notify(string glyph, bool attention, string title, string line, double seconds)
        {
            Notify(new IslandNote { Glyph = glyph ?? "", Attention = attention, Title = title ?? "", Line = line ?? "", Seconds = seconds });
        }

        /// <summary>
        /// The full form: a note can say how long it stays worth showing (UntilUtc), which waiting note it replaces
        /// (Key), what it is called on the combined card (Short), and check itself before it shows late (StillTrue).
        /// </summary>
        public void Notify(IslandNote note)
        {
            if (_exiting || Manager == null || note == null || string.IsNullOrEmpty(note.Title)) return;
            _notesWaiting.Add(note, DateTime.UtcNow);
            ShowWaitingNote();
        }

        /// <summary>Forgets a waiting note: what it was about is over.</summary>
        public void DropNote(string key)
        {
            _notesWaiting.Drop(key);
            if (_noteBack != null && !string.IsNullOrEmpty(key) && _noteBack.Key == key) _noteBack = null;
            IslandNote up = _noteUp;
            if (up == null || string.IsNullOrEmpty(key) || up.Key != key) return;
            _noteUp = null;     // it is on screen right now: it goes without an answer
            if (Manager != null) foreach (IslandWindow w in Manager.Windows) w.EndNote(up);
        }

        /// <summary>
        /// A card with buttons (or one that stays) was answered: 1 or 2 = that button, 0 = it went without one. The
        /// card closes on every island and the note's Answer is called, once.
        /// </summary>
        public void AnswerNote(IslandNote note, int which)
        {
            if (note == null || note != _noteUp) return;
            _noteUp = null;
            if (Manager != null) foreach (IslandWindow w in Manager.Windows) w.EndNote(note);
            if (note.Answer != null) note.Answer(which);
        }

        /// <summary>
        /// The card with buttons is gone from every island without an answer (its time ran out, or an eye break or
        /// another card took its place): one that stays goes back in the line, any other counts as closed. One that
        /// the dashboard pushed away waits until the dashboard folds away again, so it does not cover what you opened.
        /// </summary>
        private void LookAtNoteUp()
        {
            if ((_noteUp == null && _noteBack == null) || _exiting || Manager == null) return;
            bool dash = false;
            foreach (IslandWindow w in Manager.Windows) if (w.State.Mode == IslandMode.Dash) dash = true;
            IslandNote back = _noteBack;
            if (back != null && !dash) { _noteBack = null; _notesWaiting.Add(back, DateTime.UtcNow); }
            IslandNote up = _noteUp;
            if (up == null) return;
            foreach (IslandWindow w in Manager.Windows) if (w.ShowsNote(up)) return;
            _noteUp = null;
            if (up.Sticky) { if (dash) _noteBack = up; else _notesWaiting.Add(up, DateTime.UtcNow); }
            else if (up.Answer != null) up.Answer(0);
        }

        private const double NoteWaitsForTyping = 30; // seconds

        private void ShowWaitingNote()
        {
            LookAtNoteUp();
            if (!_notesWaiting.Any || _exiting || Manager == null) return;
            DateTime now = DateTime.UtcNow;
            bool free = !Busy && !_locked && Manager.AnyVisible && Engine.Phase != Phase.Break;
            bool inUse = false;
            if (free) foreach (IslandWindow w in Manager.Windows)
            {
                if (w.State.Mode == IslandMode.Card) { free = false; break; }
                if (w.Engaged) inUse = true;
            }
            // a note does not cut into what you are typing or setting up: it waits until you are done, half a minute at most
            if (free && inUse && !_notesWaiting.WaitedAtLeast(now, NoteWaitsForTyping)) free = false;
            IslandNote n = _notesWaiting.Next(now, free);
            if (n == null) return;
            if (n.Alone) _noteUp = n;
            foreach (IslandWindow w in Manager.Windows) w.ShowNote(n);
            if (n.Shown != null) n.Shown();
        }

        private void OnBatteryLow(BatteryDevice d)
        {
            if (d == null || _exiting) return;
            Auto.Signal(TriggerKind.BatteryLow, d.Name);
            if (!Settings.BatteryLowNotice) return;
            string id = d.Id;
            var note = new IslandNote { Attention = true, Seconds = 6, Key = "battery:" + id, UntilUtc = DateTime.MaxValue };
            FillBatteryNote(note, d);
            // A note that had to wait (a match, a locked PC) tells the level of the moment it shows, and is dropped when
            // the device is on its charger or gone by then.
            note.StillTrue = n =>
            {
                BatteryDevice now = null;
                foreach (BatteryDevice x in Battery.Devices()) if (x.Id == id) { now = x; break; }
                if (now == null || !BatteryText.IsLow(now, Settings.BatteryLowPercent)) return false;
                FillBatteryNote(n, now);
                return true;
            };
            Notify(note);
        }

        private static void FillBatteryNote(IslandNote n, BatteryDevice d)
        {
            n.Glyph = BatteryService.GlyphFor(d);
            n.Title = BatteryText.LowTitle(d);
            n.Line = BatteryText.LowLine(d);
            n.Short = BatteryText.LowShort(d);
            n.Level = d.Percent < 0 ? -1 : Math.Max(0.04, d.Percent / 100.0); // the ring shows how little is left
        }

        private void OnEngineEventForRules(EngineEventKind k)
        {
            if (_exiting || Auto == null) return;
            switch (k)
            {
                case EngineEventKind.SessionStarted: Auto.Signal(TriggerKind.SessionStart, null); break;
                case EngineEventKind.SessionEnded: Auto.Signal(TriggerKind.SessionEnd, null); break;
                case EngineEventKind.BreakStarted: Auto.Signal(TriggerKind.BreakStart, null); break;
                case EngineEventKind.BreakCompleted:
                case EngineEventKind.BreakSkipped: Auto.Signal(TriggerKind.BreakEnd, null); break;
            }
        }

        /// <summary>Reads how busy the PC is, at most once a second however many islands ask.</summary>
        public void SampleMonitor()
        {
            DateTime now = DateTime.UtcNow;
            if ((now - _lastMonitorUtc).TotalMilliseconds < 900) return;
            _lastMonitorUtc = now;
            Monitor.Sample();
        }

        /// <summary>The text of the open note.</summary>
        public string Notes { get { return _book.Current.Text; } }

        /// <summary>The notepad: up to twelve named notes, one of them open.</summary>
        public Notebook Book { get { return _book; } }
        private string NotesPath { get { return Path.Combine(DataDir, Notebook.FileName); } }

        private void LoadNotes()
        {
            // The first start with named notes takes the single note of notes.txt in as the first one. That file is
            // only ever read: it stays as it is, and until the new store is written it is taken in again.
            bool write;
            _book = Notebook.Start(NotesPath, Path.Combine(DataDir, Notebook.OldFileName), out write);
            if (TestArgs.Active) ClipSetup.Notes(_book);
            if (write) { _notesDirty = true; FlushNotes(); }
        }

        /// <summary>The open note changed on one island: the others follow, and it is written to disk a moment later.</summary>
        public void SetNotes(string text, IslandWindow from)
        {
            text = text ?? "";
            if (text == _book.Current.Text) return;
            _book.Current.Text = text;
            NotesEdited(from);
        }

        /// <summary>A note was added, opened, renamed or deleted on one island: written at once, the others follow.</summary>
        public void NotebookChanged(IslandWindow from)
        {
            NotesEdited(from);
            FlushNotes();
        }

        private void NotesEdited(IslandWindow from)
        {
            _notesDirty = true;
            if (_notesTimer == null)
            {
                _notesTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                _notesTimer.Tick += (s, e) => FlushNotes();
            }
            _notesTimer.Stop();
            _notesTimer.Start();
            foreach (IslandWindow w in Manager.Windows) if (w != from) w.NotesChanged(false);
        }

        private void FlushNotes()
        {
            if (_notesTimer != null) _notesTimer.Stop();
            if (!_notesDirty) return;
            try
            {
                _book.Save(NotesPath); // written beside the real file first, then swapped in (one backup is kept)
                _notesDirty = false;
                if (Manager != null) foreach (IslandWindow w in Manager.Windows) w.NotesChanged(true);
            }
            catch (Exception) { }
        }

        private void ShutdownExtras()
        {
            try { if (_lyricTimer != null) _lyricTimer.Stop(); if (_lyricLine != null) _lyricLine.CloseForExit(); } catch (Exception) { }
            try { if (_light != null) _light.Dispose(); } catch (Exception) { }
            try { Clip.Dispose(); } catch (Exception) { }
            // Time: stopped here (right below this line)
            try { if (Time != null) Time.Stop(); } catch (Exception) { }

            // Sound: stopped here (right below this line)
            try { if (Sounds != null) Sounds.Dispose(); } catch (Exception) { }

            // Clip: stopped here (right below this line)

            // Pc: stopped here (right below this line)
            try { if (Pc != null) Pc.Dispose(); } catch (Exception) { }
            try { if (Backdrop != null) Backdrop.Dispose(); } catch (Exception) { }
            try { if (PcControl != null) PcControl.Dispose(); } catch (Exception) { }

            // Keys: stopped here (right below this line)
            try { if (Keys != null) Keys.Dispose(); } catch (Exception) { }
            try { if (GameRes != null) GameRes.Dispose(); } catch (Exception) { }
            try { if (Crosshair != null) Crosshair.Dispose(); } catch (Exception) { }

            // Pill: stopped here (right below this line)
            try { if (Pulse != null) Pulse.Dispose(); } catch (Exception) { }

            // Downloads: stopped here (right below this line)
            try { if (Downloads != null) Downloads.Dispose(); } catch (Exception) { }

            // Comforts: stopped here (right below this line)
            try { if (Auto != null) Auto.Dispose(); } catch (Exception) { }
            try { if (Battery != null) Battery.Dispose(); } catch (Exception) { }
            try { if (Calendar != null) Calendar.Dispose(); } catch (Exception) { }
            try { Monitor.Dispose(); } catch (Exception) { }
            try { if (Spotify != null) Spotify.Dispose(); } catch (Exception) { }
            try { if (Media != null) Media.Stop(); } catch (Exception) { }
            try { Volume.Dispose(); } catch (Exception) { }
        }

        // ------------------------------------------------------------ ticking

        private void OnTick()
        {
            DateTime utc = DateTime.UtcNow;

            if ((utc - _lastBusyCheckUtc).TotalSeconds >= 2)
            {
                _lastBusyCheckUtc = utc;
                int state = Native.NotificationState(); // 3 = exclusive D3D fullscreen, 4 = presentation, 6 = quiet time
                string fsProcess = null;
                int fsPid = 0;
                string fsDisplay = Offscreen ? null : Displays.FullscreenDisplayName(_pid, out fsProcess, out fsPid);
                bool exclusive = !Offscreen && (state == 3 || state == 4);
                QuietTime = state == 6;
                FullscreenDisplay = fsDisplay;
                Exclusive = exclusive;
                bool hideAll = Settings.QuietInFullscreen && exclusive;
                // A fullscreen window hides only the island on ITS display; breaks continue on the other islands.
                Manager.SetFullscreen(Settings.QuietInFullscreen ? fsDisplay : null, hideAll);
                // Defer breaks (and stay silent) only for exclusive games/presentations, or when no island is visible at all.
                Busy = hideAll || (Settings.QuietInFullscreen && !Manager.AnyVisible);
                UpdateAmbient();
                Auto.Watch(!Offscreen && state == 3, fsDisplay != null, fsProcess, fsPid);
                ShowWaitingNote();
            }

            if (Settings.IdlePauseMinutes > 0 && (utc - _lastIdleCheckUtc).TotalSeconds >= 2)
            {
                _lastIdleCheckUtc = utc;
                uint idleMs = Native.IdleMilliseconds();
                if (Engine.IsRunning && Engine.Phase == Phase.Work && idleMs >= Settings.IdlePauseMinutes * 60000u)
                    Engine.Pause(PauseReason.Idle, Engine.Now - TimeSpan.FromMilliseconds(idleMs)); // idle minutes are not counted
                else if (Engine.IsPaused && Engine.PauseReason == PauseReason.Idle && idleMs < 3000)
                    Engine.Resume();
            }

            DateTime today = DateTime.Now.Date;
            if (today != _lastDay) { _lastDay = today; Hub.Flush(); } // keep day buckets exact around midnight

            Engine.Tick();
            if (Engine.InSession && (utc - _lastFlushUtc).TotalSeconds >= 30) Hub.Flush();

            Manager.Tick();
            Auto.Tick(TestArgs.Active ? TestArgs.UtcNow : utc); // a test run can set the clock (--now=...)
            Time.Tick(TestArgs.Active ? TestArgs.UtcNow : utc);
            Keys.Tick(); // a game that just opened gets every shortcut back on this tick
            Backdrop.Tick(utc); // a game's black screen while tabbed out
            if (_tray != null) _tray.Update();

            TimeSpan want = Manager.WantsFastTicks ? TimeSpan.FromMilliseconds(50) : TimeSpan.FromMilliseconds(250);
            if (_timer.Interval != want) _timer.Interval = want;
        }

        // ------------------------------------------------------------ Windows sleep / lock / displays

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (e.Mode == PowerModes.Suspend) SystemPause();
                else if (e.Mode == PowerModes.Resume) { SystemResume(); Manager.ScheduleReconcile(); }
            }));
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                switch (e.Reason)
                {
                    case SessionSwitchReason.SessionLock:
                    case SessionSwitchReason.ConsoleDisconnect:
                    case SessionSwitchReason.RemoteDisconnect:
                    case SessionSwitchReason.SessionLogoff:
                        _locked = true;
                        SystemPause();
                        UpdateAmbient();
                        if (e.Reason == SessionSwitchReason.SessionLock) Auto.Signal(TriggerKind.Lock, null);
                        break;
                    case SessionSwitchReason.SessionUnlock:
                    case SessionSwitchReason.ConsoleConnect:
                    case SessionSwitchReason.RemoteConnect:
                        _locked = false;
                        SystemResume();
                        UpdateAmbient();
                        Manager.ScheduleReconcile();
                        if (e.Reason == SessionSwitchReason.SessionUnlock) Auto.Signal(TriggerKind.Unlock, null);
                        break;
                }
            }));
        }

        private void OnDisplayChanged(object sender, EventArgs e)
        {
            Application.Current.Dispatcher.BeginInvoke(new Action(() => Manager.ScheduleReconcile()));
        }

        private void SystemPause()
        {
            if (Engine.IsRunning)
            {
                Engine.Pause(PauseReason.System, null);
                _systemPaused = true;
            }
            Hub.Flush();
        }

        private void SystemResume()
        {
            if (!_locked && _systemPaused && Engine.IsPaused && Engine.PauseReason == PauseReason.System && Settings.ResumeAfterLock)
            {
                Engine.Resume();
                _systemPaused = false;
            }
            Manager.RefreshAll();
        }
    }
}
