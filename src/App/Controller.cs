using System;
using System.Globalization;
using System.IO;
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
        private TrayIcon _tray;
        private readonly DispatcherTimer _timer;
        private readonly double? _workOverride, _breakOverride;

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

        public Controller(string dataDirOverride, double? workSecondsOverride, double? breakSecondsOverride)
        {
            _workOverride = workSecondsOverride;
            _breakOverride = breakSecondsOverride;
            DataDir = dataDirOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForestFocus");
            Directory.CreateDirectory(DataDir);
            Settings = JsonStore.Load<AppSettings>(SettingsPath) ?? new AppSettings();
            Settings.Normalize();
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
            Theme.Apply(res, Settings.Theme, Settings.Glass);

            Manager = new IslandManager(this);
            Manager.Reconcile();
            _tray = new TrayIcon(this);
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            Sound.WarmUp();
            _timer.Start();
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
        }

        public void SetLaunchAtStartup(bool on)
        {
            // Per-user Run entry only (no admin, no scheduled tasks). Written only when the user turns it on.
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (k == null) return;
                    if (on) k.SetValue("ForestFocus", "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --startup");
                    else if (k.GetValue("ForestFocus") != null) k.DeleteValue("ForestFocus", false);
                }
                Settings.LaunchAtStartup = on;
                SaveSettings();
            }
            catch { }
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
            }
            catch { }
            finally
            {
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
                if (_tray != null) _tray.Dispose();
                Sound.Dispose();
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
        }

        // ------------------------------------------------------------ ticking

        private void OnTick()
        {
            DateTime utc = DateTime.UtcNow;

            if ((utc - _lastBusyCheckUtc).TotalSeconds >= 2)
            {
                _lastBusyCheckUtc = utc;
                int state = Native.NotificationState(); // 3 = exclusive D3D fullscreen, 4 = presentation, 6 = quiet time
                string fsDisplay = Displays.FullscreenDisplayName(_pid);
                bool exclusive = state == 3 || state == 4;
                QuietTime = state == 6;
                bool hideAll = Settings.QuietInFullscreen && exclusive;
                // A fullscreen window hides only the island on ITS display; breaks continue on the other islands.
                Manager.SetFullscreen(Settings.QuietInFullscreen ? fsDisplay : null, hideAll);
                // Defer breaks (and stay silent) only for exclusive games/presentations, or when no island is visible at all.
                Busy = hideAll || (Settings.QuietInFullscreen && !Manager.AnyVisible);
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
                        break;
                    case SessionSwitchReason.SessionUnlock:
                    case SessionSwitchReason.ConsoleConnect:
                    case SessionSwitchReason.RemoteConnect:
                        _locked = false;
                        SystemResume();
                        Manager.ScheduleReconcile();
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
