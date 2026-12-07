using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using ForestFocus.Core;
using Microsoft.Win32;

namespace ForestFocus.App
{
    /// <summary>
    /// The download and Steam cards. One watcher on the Downloads folder (new and renamed files, no subfolders) and
    /// one on each Steam library's "steamapps" folder (only "appmanifest_*.acf"). Nothing polls: the watchers wake
    /// it, a short look once a second runs only while a file is still arriving or a card waits, and every look at the
    /// disk is made off the UI thread. Files are never read, run or unpacked; of Steam only two kinds of small text
    /// files are read, with a size limit. Steam's program and the games are never opened in any way.
    ///
    /// In a test run (--snapshot / --data-dir) nothing real is watched or read: no folder, no registry key, no Steam
    /// file. The invented events of --downloads-demo stand in, and "Show in folder" only becomes a line in DryLog.
    /// </summary>
    internal sealed class DownloadService : IDisposable
    {
        public const string DownloadGlyph = "\uE896", SteamGlyph = "\uE7FC";
        private const double CardSeconds = 8;
        private const int MaxTracks = 3000, MaxSteamText = 256 * 1024;

        /// <summary>Test runs: what was done or would have been done ("downloads dry ..."). Only invented names.</summary>
        public static readonly List<string> DryLog = new List<string>();

        private static void Dry(string line)
        {
            lock (DryLog) { if (DryLog.Count < 300) DryLog.Add("downloads dry " + line); }
        }

        private readonly Controller _c;
        private readonly Dispatcher _ui;
        private readonly bool _test;
        private readonly DownloadBatcher _batch = new DownloadBatcher();
        private readonly Dictionary<string, IslandNote> _steamHeld = new Dictionary<string, IslandNote>();
        private readonly Stopwatch _since = Stopwatch.StartNew();
        private DispatcherTimer _look;
        private bool _locked, _asleep, _hooked, _disposed;

        private FileSide _files;
        private SteamSide _steam;
        private WatchSource _filesOn = WatchSource.None, _steamOn = WatchSource.None;
        private DemoWorld _demo;

        public DownloadService(Controller c, Dispatcher ui)
        {
            _c = c;
            _ui = ui;
            _test = TestArgs.Active || c.Offscreen;
            if (!_test) return;
            // test runs can start with a switch off: --downloads-cards=0, --steam-cards=0
            if (TestArgs.Get("downloads-cards") != null) c.Settings.DownloadCards = TestArgs.Get("downloads-cards") != "0";
            if (TestArgs.Get("steam-cards") != null) c.Settings.SteamCards = TestArgs.Get("steam-cards") != "0";
        }

        private bool FilesWanted { get { return _c.Settings.DownloadCards; } }
        private bool SteamWanted { get { return _c.Settings.SteamCards; } }

        /// <summary>No card now: a game is open, something is in front full screen, or the PC is locked.</summary>
        private bool Quiet
        {
            get
            {
                if (_c.GameOpen || _c.Busy || _locked || _asleep) return true;
                return _test && DownloadDemo.GameOpenAt(TestArgs.Get("downloads-game"), _since.Elapsed.TotalMilliseconds);
            }
        }

        // ================================================================================ start, stop, the switches

        /// <summary>Starts or stops each side to match its switch. Cheap to call again with nothing changed.</summary>
        public void Apply()
        {
            if (_disposed) return;
            string demo = _test ? TestArgs.Get("downloads-demo") : null;
            WatchSource files = DownloadGuard.For(_test, FilesWanted, demo);
            WatchSource steam = DownloadGuard.For(_test, SteamWanted, demo);
            if ((files == WatchSource.Demo || steam == WatchSource.Demo) && _demo == null)
            {
                _demo = new DemoWorld(this, DownloadDemo.Parse(demo));
                Dry("watch: invented events only (no real folder, no registry, no Steam file)");
            }
            if (files != _filesOn)
            {
                if (_files != null) { _files.Dispose(); _files = null; }
                if (files == WatchSource.None) { _batch.Clear(); StopLookIfIdle(); }
                else _files = new FileSide(this, files == WatchSource.Demo ? _demo : null);
                _filesOn = files;
                if (_test) Dry("download cards: " + (files == WatchSource.None ? "off" : "on"));
            }
            if (steam != _steamOn)
            {
                if (_steam != null) { _steam.Dispose(); _steam = null; }
                if (steam == WatchSource.None) { _steamHeld.Clear(); StopLookIfIdle(); }
                else _steam = new SteamSide(this, steam == WatchSource.Demo ? _demo : null);
                _steamOn = steam;
                if (_test) Dry("Steam cards: " + (steam == WatchSource.None ? "off" : "on"));
            }
            if (_demo != null) _demo.Start();
            bool any = files == WatchSource.Real || steam == WatchSource.Real;
            if (any && !_hooked)
            {
                _hooked = true;
                SystemEvents.SessionSwitch += OnSessionSwitch;
                SystemEvents.PowerModeChanged += OnPowerModeChanged;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_hooked)
            {
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            }
            if (_look != null) _look.Stop();
            if (_demo != null) _demo.Stop();
            if (_files != null) _files.Dispose();
            if (_steam != null) _steam.Dispose();
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            bool? locked = null;
            if (e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.ConsoleDisconnect || e.Reason == SessionSwitchReason.RemoteDisconnect) locked = true;
            else if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.ConsoleConnect || e.Reason == SessionSwitchReason.RemoteConnect) locked = false;
            if (locked.HasValue) OnUi(() => _locked = locked.Value);
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend) OnUi(() => _asleep = true);
            else if (e.Mode == PowerModes.Resume) OnUi(() => _asleep = false);
        }

        /// <summary>Hands work to the UI thread without waiting for it. Nothing thrown there escapes.</summary>
        private void OnUi(Action a)
        {
            if (_disposed) return;
            try
            {
                _ui.BeginInvoke(new Action(() =>
                {
                    if (_disposed) return;
                    try { a(); } catch (Exception) { }
                }));
            }
            catch (Exception) { }
        }

        // ================================================================================ cards (UI thread)

        private void FilesFinished(List<FinishedFile> files)
        {
            if (_filesOn == WatchSource.None) return;
            DateTime now = DateTime.UtcNow;
            foreach (FinishedFile f in files)
            {
                if (!_batch.Add(f, now)) continue;
                if (_test) Dry("finished " + f.Name + " (" + DownloadWords.Size(f.Size) + ")");
            }
            StartLook();
        }

        private void SteamFinished(string id, string name)
        {
            if (_steamOn == WatchSource.None) return;
            string game = DownloadWords.SteamGame(name);
            var note = new IslandNote
            {
                Glyph = SteamGlyph, Title = DownloadWords.SteamTitle, Line = DownloadWords.SteamLine(name), Short = game,
                Seconds = CardSeconds, Key = DownloadWords.KeySteam + id,
            };
            note.StillTrue = n =>
            {
                if (_steamOn == WatchSource.None) return false;
                if (!Quiet) return true;
                HoldSteam(n);           // a game opened before the card got its turn: it comes when the way is free
                return false;
            };
            note.Shown = () => { if (_test) Dry("card " + note.Title + " | " + note.Line); };
            if (_test) Dry("Steam finished " + game);
            if (Quiet) HoldSteam(note); else _c.Notify(note);
        }

        private void HoldSteam(IslandNote note)
        {
            _steamHeld[note.Key] = note;
            if (_test) Dry("held (a game is open): " + note.Short);
            StartLook();
        }

        private void StartLook()
        {
            if (_disposed) return;
            if (_look == null)
            {
                _look = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
                _look.Tick += (s, e) => { try { LookNow(); } catch (Exception) { } };
            }
            if (!_look.IsEnabled) _look.Start();
        }

        private void StopLookIfIdle()
        {
            if (_look != null && !_batch.Any && _steamHeld.Count == 0) _look.Stop();
        }

        /// <summary>Once a second while something waits: hands over the cards that are due, unless the way is not free.</summary>
        private void LookNow()
        {
            bool quiet = Quiet;
            bool wasHeld = _batch.Held;
            int count = _batch.Count;
            foreach (DownloadCard card in _batch.Take(DateTime.UtcNow, quiet)) Hand(card);
            if (_test && quiet && count > 0 && !wasHeld) Dry("held (a game is open): " + DownloadWords.Many(count).Replace(" in Downloads", ""));
            if (!quiet && _steamHeld.Count > 0)
            {
                var notes = new List<IslandNote>(_steamHeld.Values);
                _steamHeld.Clear();
                foreach (IslandNote n in notes) _c.Notify(n);
            }
            StopLookIfIdle();
        }

        private void Hand(DownloadCard card)
        {
            var note = new IslandNote
            {
                Glyph = DownloadGlyph, Title = card.Title, Line = card.Line, Short = card.Short, Seconds = CardSeconds,
                Key = card.Key, Action1 = card.Action, Tip = card.Tip,
            };
            note.StillTrue = n =>
            {
                if (_filesOn == WatchSource.None) return false;
                if (!Quiet) return true;
                _batch.PutBack(card.Files, card.Count, DateTime.UtcNow); // it comes again, together with what follows
                StartLook();
                if (_test) Dry("held (a game is open): " + card.Short);
                return false;
            };
            note.Shown = () => { if (_test) Dry("card " + note.Title + " | " + note.Line + " | [" + note.Action1 + "]" + (note.Tip.Length > 0 ? " tip: " + note.Tip : "")); };
            note.Answer = which => Answered(card, which);
            _c.Notify(note);
        }

        private void Answered(DownloadCard card, int which)
        {
            if (which != 1) return;
            if (Quiet) { if (_test) Dry("closed only (a game is open)"); return; }
            string folder = _files != null ? _files.Folder : null;
            if (folder == null) return;
            if (card.Many)
            {
                if (!DownloadPath.IsPlainFolder(folder)) return;
                if (_test) { Dry("open folder"); return; }
                if (!Directory.Exists(folder)) return;
                string dir = folder.TrimEnd('\\');
                Explorer(dir.Length == 2 ? dir + "\\" : "\"" + dir + "\"");   // a drive root ("D:\") without quotes: "D:\" would hide its closing quote
                return;
            }
            FinishedFile f = card.File;
            if (f == null || !DownloadPath.IsDirectChild(folder, f.Path)) return;
            if (_test)
            {
                Dry(_demo != null && _demo.Has(f.Path) ? "show " + f.Name : "show refused (gone) " + f.Name);
                return;
            }
            if (!File.Exists(f.Path)) return;
            Explorer("/select,\"" + f.Path + "\"");
        }

        /// <summary>The only program this part ever starts: Explorer, on the owner's click, never in a test run.</summary>
        private void Explorer(string args)
        {
            if (_test) return;
            try
            {
                string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                using (Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false })) { }
            }
            catch (Exception) { }
        }

        // ================================================================================ the Downloads folder

        /// <summary>A look at one file: real (off the UI thread) or invented.</summary>
        private interface IFileLooks
        {
            FileLook Look(SettleTrack t, DateTime nowUtc);
        }

        private sealed class RealLooks : IFileLooks
        {
            public FileLook Look(SettleTrack t, DateTime nowUtc)
            {
                var f = new FileLook();
                try
                {
                    var fi = new FileInfo(t.Path);
                    if (!fi.Exists) { f.Folder = Directory.Exists(t.Path); f.Exists = f.Folder; return f; }
                    f.Exists = true;
                    FileAttributes a = fi.Attributes;
                    f.Folder = (a & FileAttributes.Directory) != 0;
                    f.Hidden = (a & FileAttributes.Hidden) != 0;
                    f.System = (a & FileAttributes.System) != 0;
                    f.Size = fi.Length;
                    // only opened when all else says "finished"; shared, so nobody is blocked; nothing is read
                    if (DownloadSettle.ReadyToOpen(t, f.Size, nowUtc))
                    {
                        try
                        {
                            using (new FileStream(t.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None)) { }
                            f.CanOpen = true;
                        }
                        catch (Exception) { f.CanOpen = false; }
                    }
                }
                catch (Exception) { f.Exists = false; }
                return f;
            }
        }

        /// <summary>The Downloads side: the watcher, the files still arriving, the look once a second while there are any.</summary>
        private sealed class FileSide : IDisposable
        {
            private readonly DownloadService _s;
            private readonly IFileLooks _looks;
            private readonly Dictionary<string, SettleTrack> _tracks = new Dictionary<string, SettleTrack>(StringComparer.OrdinalIgnoreCase);
            private readonly ArrivalRule _arrivals = new ArrivalRule();
            private readonly object _gate = new object();
            private readonly Timer _pump;
            private FolderWatch _watch;
            private bool _pumping, _disposed;
            private int _busy;

            public string Folder { get; private set; }

            public FileSide(DownloadService s, DemoWorld demo)
            {
                _s = s;
                _pump = new Timer(_ => Pump(), null, Timeout.Infinite, Timeout.Infinite);
                if (demo != null)
                {
                    _looks = demo;
                    Folder = demo.Folder;
                    demo.Files = this;
                    return;
                }
                _looks = new RealLooks();
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        string dir = KnownDownloads();
                        if (dir == null || !DownloadPath.IsPlainFolder(dir)) return;
                        lock (_gate)
                        {
                            if (_disposed) return;
                            Folder = dir;
                            _watch = new FolderWatch(dir, "*", NotifyFilters.FileName, Seen, null);
                        }
                    }
                    catch (Exception) { }
                });
            }

            /// <summary>A new or renamed file (any thread; cheap: the look happens on the pump). The old name is null for a new file.</summary>
            public void Seen(string name, string path, string oldName, string oldPath)
            {
                try
                {
                    DateTime now = DateTime.UtcNow;
                    lock (_gate)
                    {
                        if (_disposed) return;
                        if (!_arrivals.Arrived(name, path, oldName, oldPath, now)) return;
                        SettleTrack t;
                        if (_tracks.TryGetValue(path, out t)) DownloadSettle.Again(t, now);
                        else if (_tracks.Count < MaxTracks) _tracks[path] = DownloadSettle.Start(path, name, now);
                        else return;
                        if (!_pumping) { _pumping = true; _pump.Change(1000, 1000); }
                    }
                }
                catch (Exception) { }
            }

            private void Pump()
            {
                if (Interlocked.Exchange(ref _busy, 1) == 1) return;
                try
                {
                    List<SettleTrack> list;
                    lock (_gate) list = new List<SettleTrack>(_tracks.Values);
                    var done = new List<FinishedFile>();
                    var gone = new List<SettleTrack>();
                    foreach (SettleTrack t in list)
                    {
                        DateTime now = DateTime.UtcNow;
                        Settle v = DownloadSettle.Judge(t, _looks.Look(t, now), now);
                        if (v == Settle.Wait) continue;
                        gone.Add(t);
                        if (v == Settle.Finished) done.Add(new FinishedFile { Path = t.Path, Name = t.Name, Size = t.Size });
                    }
                    lock (_gate)
                    {
                        foreach (SettleTrack t in gone)
                        {
                            SettleTrack now;
                            if (_tracks.TryGetValue(t.Path, out now) && now == t) _tracks.Remove(t.Path);
                        }
                        if (_tracks.Count == 0 && _pumping && !_disposed) { _pumping = false; _pump.Change(Timeout.Infinite, Timeout.Infinite); }
                    }
                    if (done.Count > 0) _s.OnUi(() => _s.FilesFinished(done));
                }
                catch (Exception) { }
                finally { Interlocked.Exchange(ref _busy, 0); }
            }

            public void Dispose()
            {
                lock (_gate)
                {
                    _disposed = true;
                    _tracks.Clear();
                    if (_watch != null) _watch.Dispose();
                    _watch = null;
                }
                try { _pump.Dispose(); } catch (Exception) { }
            }
        }

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

        private static readonly Guid DownloadsId = new Guid("374DE290-123F-4565-9164-39C4925E467B");

        /// <summary>The owner's Downloads folder, wherever they moved it (null when Windows does not know one).</summary>
        private static string KnownDownloads()
        {
            IntPtr p = IntPtr.Zero;
            try
            {
                if (SHGetKnownFolderPath(DownloadsId, 0, IntPtr.Zero, out p) != 0 || p == IntPtr.Zero) return null;
                string dir = Marshal.PtrToStringUni(p);
                return string.IsNullOrEmpty(dir) || !Directory.Exists(dir) ? null : dir;
            }
            catch (Exception) { return null; }
            finally { if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p); }
        }

        // ================================================================================ Steam

        /// <summary>The Steam side: one watcher per library's steamapps folder, a short wait after the last change, one read.</summary>
        private sealed class SteamSide : IDisposable
        {
            private const int SettleMs = 1500, LatestMs = 5000, Retries = 3;
            private readonly DownloadService _s;
            private readonly DemoWorld _demo;
            private readonly SteamWatchRule _rule = new SteamWatchRule();
            private readonly Dictionary<string, int> _due = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // manifest path -> tries
            private readonly List<FolderWatch> _watches = new List<FolderWatch>();
            private readonly object _gate = new object();
            private readonly Timer _settle;
            private readonly Dictionary<string, long> _stamp = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase); // manifest path -> its latest change
            private long _changes;
            private DateTime _dueSinceUtc = DateTime.MinValue;   // the oldest change not read yet
            private bool _disposed;
            private int _busy;

            public SteamSide(DownloadService s, DemoWorld demo)
            {
                _s = s;
                _demo = demo;
                _settle = new Timer(_ => ReadDue(), null, Timeout.Infinite, Timeout.Infinite);
                if (demo != null) { demo.Steam = this; return; }
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        foreach (string dir in SteamApps())
                            lock (_gate)
                            {
                                if (_disposed) return;
                                _watches.Add(new FolderWatch(dir, "*.acf", NotifyFilters.FileName | NotifyFilters.LastWrite, Changed, Gone));
                            }
                    }
                    catch (Exception) { }
                });
            }

            /// <summary>Steam's folder from the registry (read only), then the libraries of libraryfolders.vdf.</summary>
            private static List<string> SteamApps()
            {
                var dirs = new List<string>();
                string root = null;
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam", false))
                    if (k != null) root = k.GetValue("SteamPath") as string;
                if (string.IsNullOrEmpty(root) || root.Length > 400) return dirs;
                root = root.Replace('/', '\\').TrimEnd('\\');
                if (!DownloadPath.IsPlainFolder(root)) return dirs;
                string main = Path.Combine(root, "steamapps");
                if (!Directory.Exists(main)) return dirs;
                dirs.Add(main);
                string vdf = ReadSmall(Path.Combine(main, "libraryfolders.vdf"));
                if (vdf == null) return dirs;
                foreach (string lib in SteamFiles.LibraryPaths(vdf))
                {
                    if (!DownloadPath.IsPlainFolder(lib)) continue;
                    string apps = Path.Combine(lib, "steamapps");
                    if (dirs.Exists(d => string.Equals(d, apps, StringComparison.OrdinalIgnoreCase)) || !Directory.Exists(apps)) continue;
                    dirs.Add(apps);
                }
                return dirs;
            }

            /// <summary>
            /// A manifest was written (any thread): it is read once the writing has stopped for a moment, and at the
            /// latest a few seconds after the first change (Steam may write it again and again while it downloads).
            /// </summary>
            public void Changed(string name, string path, string oldName, string oldPath)
            {
                try
                {
                    if (!SteamFiles.IsManifestName(name)) return;
                    lock (_gate)
                    {
                        if (_disposed) return;
                        if (!_due.ContainsKey(path) && _due.Count >= 512) return;
                        _due[path] = 0;
                        _stamp[path] = ++_changes;
                        DateTime now = DateTime.UtcNow;
                        if (_dueSinceUtc == DateTime.MinValue || _dueSinceUtc > now) _dueSinceUtc = now;
                        double left = LatestMs - (now - _dueSinceUtc).TotalMilliseconds;
                        _settle.Change((long)Math.Max(0, Math.Min(SettleMs, left)), Timeout.Infinite);
                    }
                }
                catch (Exception) { }
            }

            public void Gone(string name, string path)
            {
                string id = SteamFiles.IdFromName(name);
                if (id == null) return;
                lock (_gate) _rule.Gone(id);
            }

            private void ReadDue()
            {
                if (Interlocked.Exchange(ref _busy, 1) == 1) return;
                try
                {
                    List<string> paths;
                    var stamps = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                    lock (_gate)
                    {
                        paths = new List<string>(_due.Keys);
                        foreach (string p in paths) { long st; _stamp.TryGetValue(p, out st); stamps[p] = st; }
                        _dueSinceUtc = DateTime.MinValue;
                    }
                    bool again = false;
                    foreach (string path in paths)
                    {
                        string text = _demo != null ? _demo.ReadSteam(path) : ReadSmall(path);
                        SteamApp app = SteamFiles.ReadManifest(text);
                        lock (_gate)
                        {
                            if (_disposed) return;
                            int tries;
                            if (!_due.TryGetValue(path, out tries)) continue;
                            long latest;
                            bool newer = _stamp.TryGetValue(path, out latest) && latest != stamps[path];
                            if (app == null && (newer || tries + 1 < Retries)) { if (!newer) _due[path] = tries + 1; again = true; continue; } // Steam may be in the middle of writing it
                            if (newer) again = true;            // written again while it was read: that newer text is read too
                            else { _due.Remove(path); _stamp.Remove(path); }
                            if (app == null || !_rule.Seen(app)) continue;
                        }
                        string id = app.Id, name = app.Name;
                        _s.OnUi(() => _s.SteamFinished(id, name));
                    }
                    lock (_gate)
                        if (!_disposed && (again || _due.Count > 0))
                        {
                            if (_dueSinceUtc == DateTime.MinValue) _dueSinceUtc = DateTime.UtcNow;
                            _settle.Change(SettleMs, Timeout.Infinite);
                        }
                }
                catch (Exception) { }
                finally { Interlocked.Exchange(ref _busy, 0); }
            }

            public void Dispose()
            {
                lock (_gate)
                {
                    _disposed = true;
                    _due.Clear();
                    _stamp.Clear();
                    foreach (FolderWatch w in _watches) w.Dispose();
                    _watches.Clear();
                }
                try { _settle.Dispose(); } catch (Exception) { }
            }
        }

        /// <summary>A small text file of Steam's, or null (too big, gone, in use). Only ever these files are read.</summary>
        private static string ReadSmall(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.None))
                {
                    if (fs.Length > MaxSteamText) return null;
                    var buf = new byte[(int)fs.Length];
                    int got = 0, n;
                    while (got < buf.Length && (n = fs.Read(buf, got, buf.Length - got)) > 0) got += n;
                    return Encoding.UTF8.GetString(buf, 0, got);
                }
            }
            catch (Exception) { return null; }
        }

        // ================================================================================ test runs: an invented world

        /// <summary>
        /// Test runs only: an invented Downloads folder and invented Steam files that follow --downloads-demo. They feed
        /// the same watcher entry points, the same "finished" rule and the same cards as the real ones.
        /// </summary>
        private sealed class DemoWorld : IFileLooks
        {
            private sealed class DemoFile { public long Size; public long GrowTo; public double GrowFromMs, GrowToMs; }

            private readonly DownloadService _s;
            private readonly List<DownloadDemoEvent> _events;
            private readonly Dictionary<string, DemoFile> _disk = new Dictionary<string, DemoFile>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, string> _steamText = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            private readonly List<DispatcherTimer> _timers = new List<DispatcherTimer>();
            private bool _started;

            public readonly string Folder = @"D:\DemoHome\Downloads"; // invented (a written-out user folder fails the Setup privacy check)
            private const string SteamApps = @"D:\DemoSteam\steamapps";
            public FileSide Files;
            public SteamSide Steam;

            public DemoWorld(DownloadService s, List<DownloadDemoEvent> events)
            {
                _s = s;
                _events = events;
            }

            private double Ms { get { return _s._since.Elapsed.TotalMilliseconds; } }

            public void Start()
            {
                if (_started) return;
                _started = true;
                foreach (DownloadDemoEvent e in _events)
                {
                    DownloadDemoEvent ev = e;
                    Begin(ev);
                    At(ev.AtMs, () => End(ev));
                }
            }

            public void Stop()
            {
                foreach (DispatcherTimer t in _timers) t.Stop();
                _timers.Clear();
            }

            private void At(int ms, Action a)
            {
                var t = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(Math.Max(1, ms - Ms)) };
                t.Tick += (s, e) => { t.Stop(); _timers.Remove(t); try { a(); } catch (Exception) { } };
                _timers.Add(t);
                t.Start();
            }

            private string P(string name) { return Folder + "\\" + name; }

            private void Put(string name, long size)
            {
                lock (_disk) _disk[P(name)] = new DemoFile { Size = size };
            }

            private void Remove(string name)
            {
                lock (_disk) _disk.Remove(P(name));
            }

            private void Event(string name)
            {
                if (Files != null) Files.Seen(name, P(name), null, null);
            }

            private void Rename(string from, string to)
            {
                lock (_disk)
                {
                    DemoFile d;
                    if (!_disk.TryGetValue(P(from), out d)) return;
                    _disk.Remove(P(from));
                    _disk[P(to)] = d;
                }
                if (Files != null) Files.Seen(to, P(to), from, P(from));
            }

            /// <summary>What a download looks like while it is still arriving.</summary>
            private void Begin(DownloadDemoEvent e)
            {
                switch (e.Kind)
                {
                    case "chrome":
                        Put(e.Name + ".crdownload", e.Size / 3);
                        Event(e.Name + ".crdownload");
                        break;
                    case "firefox":
                        Put(e.Name, 0);
                        Event(e.Name);
                        Put(e.Name + ".part", e.Size / 3);
                        Event(e.Name + ".part");
                        break;
                    case "rename":
                    case "save":
                        Put(e.Name, e.Size);    // it was there before: no event
                        break;
                    case "grow":
                        lock (_disk) _disk[P(e.Name)] = new DemoFile { Size = 1, GrowTo = e.Size, GrowFromMs = Ms, GrowToMs = e.AtMs };
                        Event(e.Name);
                        break;
                    case "steam":
                        SteamWrite(e, true);
                        break;
                }
            }

            /// <summary>The moment it is done.</summary>
            private void End(DownloadDemoEvent e)
            {
                switch (e.Kind)
                {
                    case "file":
                        Put(e.Name, e.Size);
                        Event(e.Name);
                        break;
                    case "chrome":
                        lock (_disk) _disk[P(e.Name + ".crdownload")] = new DemoFile { Size = e.Size };
                        Rename(e.Name + ".crdownload", e.Name);   // the temporary name becomes the final one
                        break;
                    case "firefox":
                        lock (_disk) _disk[P(e.Name + ".part")] = new DemoFile { Size = e.Size };
                        Rename(e.Name + ".part", e.Name);   // the full file replaces the empty one
                        break;
                    case "rename":
                        Rename(e.Name, "Renamed " + e.Name);
                        break;
                    case "save":
                        Put("~WRD0001.tmp", e.Size);
                        Event("~WRD0001.tmp");
                        Rename(e.Name, "~WRL0001.tmp");
                        Rename("~WRD0001.tmp", e.Name);
                        Remove("~WRL0001.tmp");
                        break;
                    case "many":
                        for (int i = 1; i <= e.Count; i++)
                        {
                            string n = "Photo " + i.ToString("000", CultureInfo.InvariantCulture) + ".jpg";
                            Put(n, 180000 + i * 731);
                            Event(n);
                        }
                        break;
                    case "steam":
                        SteamWrite(e, false);
                        break;
                }
            }

            private void SteamWrite(DownloadDemoEvent e, bool downloading)
            {
                string path = SteamApps + "\\appmanifest_" + e.AppId + ".acf";
                lock (_steamText) _steamText[path] = DownloadDemo.Manifest(e.AppId, e.Name, downloading);
                if (Steam != null) Steam.Changed("appmanifest_" + e.AppId + ".acf", path, null, null);
            }

            public string ReadSteam(string path)
            {
                lock (_steamText)
                {
                    string t;
                    return _steamText.TryGetValue(path, out t) ? t : null;
                }
            }

            public bool Has(string path)
            {
                lock (_disk) return _disk.ContainsKey(path);
            }

            public FileLook Look(SettleTrack t, DateTime nowUtc)
            {
                var f = new FileLook();
                DemoFile d;
                lock (_disk) { if (!_disk.TryGetValue(t.Path, out d)) return f; }
                f.Exists = true;
                f.Size = d.Size;
                if (d.GrowTo > 0)
                {
                    double ms = Ms;
                    f.Size = ms >= d.GrowToMs ? d.GrowTo : Math.Max(1, (long)(d.GrowTo * (ms - d.GrowFromMs) / Math.Max(1, d.GrowToMs - d.GrowFromMs)));
                }
                f.CanOpen = DownloadSettle.ReadyToOpen(t, f.Size, nowUtc);
                return f;
            }
        }
    }

    /// <summary>
    /// One FileSystemWatcher that survives: its events are handed on at once (on the watcher's thread; the receiver
    /// only notes them down), and when it fails (too many events at once, the folder gone, a drive unplugged) it is
    /// started again, at most once a minute. No exception leaves it.
    /// </summary>
    internal sealed class FolderWatch : IDisposable
    {
        private readonly string _dir, _filter;
        private readonly NotifyFilters _what;
        private readonly Action<string, string, string, string> _seen;   // name, path, old name, old path (the old ones only for a rename)
        private readonly Action<string, string> _gone;
        private readonly object _gate = new object();
        private FileSystemWatcher _w;
        private Timer _again;
        private DateTime _lastStartUtc = DateTime.MinValue;
        private bool _disposed;

        public FolderWatch(string dir, string filter, NotifyFilters what, Action<string, string, string, string> seen, Action<string, string> gone)
        {
            _dir = dir;
            _filter = filter;
            _what = what;
            _seen = seen;
            _gone = gone;
            Start();
        }

        private void Start()
        {
            lock (_gate)
            {
                if (_disposed) return;
                Drop();
                _lastStartUtc = DateTime.UtcNow;
                try
                {
                    if (!Directory.Exists(_dir)) { Later(); return; }
                    var w = new FileSystemWatcher(_dir, _filter) { IncludeSubdirectories = false, NotifyFilter = _what, InternalBufferSize = 64 * 1024 };
                    w.Created += (s, e) => Pass(_seen, e.Name, e.FullPath, null, null);
                    w.Renamed += (s, e) => Pass(_seen, e.Name, e.FullPath, e.OldName ?? "", e.OldFullPath ?? "");
                    if ((_what & NotifyFilters.LastWrite) != 0) w.Changed += (s, e) => Pass(_seen, e.Name, e.FullPath, null, null);
                    if (_gone != null) w.Deleted += (s, e) => { try { if (e.Name != null && e.FullPath != null) _gone(e.Name, e.FullPath); } catch (Exception) { } };
                    w.Error += (s, e) => Failed();
                    w.EnableRaisingEvents = true;
                    _w = w;
                }
                catch (Exception) { Drop(); Later(); }
            }
        }

        private static void Pass(Action<string, string, string, string> to, string name, string path, string oldName, string oldPath)
        {
            try { if (to != null && name != null && path != null) to(name, path, oldName, oldPath); } catch (Exception) { }
        }

        private void Failed()
        {
            try
            {
                lock (_gate)
                {
                    if (_disposed) return;
                    Drop();
                    Later();
                }
            }
            catch (Exception) { }
        }

        /// <summary>Starts it again, but not sooner than a minute after the last start.</summary>
        private void Later()
        {
            DateTime now = DateTime.UtcNow;
            double ms = Math.Max(0, (WatchRestart.Next(_lastStartUtc, now) - now).TotalMilliseconds);
            if (_again == null) _again = new Timer(_ => { try { Start(); } catch (Exception) { } }, null, Timeout.Infinite, Timeout.Infinite);
            _again.Change((long)ms, Timeout.Infinite);
        }

        private void Drop()
        {
            FileSystemWatcher w = _w;
            _w = null;
            if (w == null) return;
            try { w.EnableRaisingEvents = false; } catch (Exception) { }
            try { w.Dispose(); } catch (Exception) { }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _disposed = true;
                Drop();
                if (_again != null) { try { _again.Dispose(); } catch (Exception) { } _again = null; }
            }
        }
    }
}
