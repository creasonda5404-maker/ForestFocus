using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// The five keyboard shortcuts that work from other programs. Windows' own mechanism (RegisterHotKey on a
    /// message-only window of ours): no hook, no polling, no input delay. Every shortcut is given back to Windows
    /// while a game is open, while the recorder listens and at exit. In a test run nothing is ever registered:
    /// KeyGate only writes a "keys dry ..." line. With no shortcut set nothing is created at all.
    /// </summary>
    internal sealed class Hotkeys : IDisposable
    {
        private const int WM_HOTKEY = 0x0312, MOD_NOREPEAT = 0x4000, IdBase = 1;
        public const string TakenNow = "Another program uses these keys right now.";

        [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        /// <summary>Test runs only: what would have been done (lands in snapshots.txt).</summary>
        public static readonly List<string> DryLog = new List<string>();

        private readonly Controller _c;
        private readonly bool _dry;
        private readonly DateTime _testGameUntil;   // test runs: --keys-game=1 (a game all the time) or =MS (a game for the first MS ms)
        private readonly int _testTaken;
        private HwndSource _win;
        private readonly int[] _held = new int[ShortcutPlan.Count];   // what Windows has for us right now (0 = nothing)
        private int[] _applied;                                       // the wanted set last applied (null = never)
        private readonly string[] _seen = new string[ShortcutPlan.Count];
        private int[] _codes = new int[ShortcutPlan.Count];
        private bool _seenOnce;
        private int _fresh = -1;       // a slot just recorded: if Windows refuses it at its first try it is taken back
        private int _recording = -1;
        private bool _disposed;

        /// <summary>Why a slot is not working ("Another program already uses these keys."), null = fine.</summary>
        public readonly string[] Problems = new string[ShortcutPlan.Count];

        /// <summary>Some shortcut is set and all are given back because a game is open.</summary>
        public bool Resting { get; private set; }

        /// <summary>UI thread: the resting state or a slot's problem changed.</summary>
        public event Action Changed;

        public Hotkeys(Controller c)
        {
            _c = c;
            _dry = c.Offscreen || TestArgs.Active; // the one decision: a test run never hands a key to Windows
            string game = TestArgs.Get("keys-game");
            int gameMs;
            _testGameUntil = game == "1" ? DateTime.MaxValue
                : (game != null && int.TryParse(game, NumberStyles.None, CultureInfo.InvariantCulture, out gameMs) ? DateTime.UtcNow.AddMilliseconds(gameMs) : DateTime.MinValue);
            _testTaken = KeyCombo.Read(TestArgs.Get("keys-taken"));
            string demo = TestArgs.Get("keys-demo");
            if (demo != null) c.Settings.Shortcuts = ShortcutPlan.Clean(demo.Split(';'));
        }

        public static void Log(string line)
        {
            if (!TestArgs.Active) return;
            lock (DryLog) { if (DryLog.Count < 400) DryLog.Add(line); }
        }

        /// <summary>The slot the recorder listens for (-1 = none). While it listens, all shortcuts are given back.</summary>
        public int Recording
        {
            get { return _recording; }
            set
            {
                if (_recording == value) return;
                _recording = value;
                if (value >= 0 && value < ShortcutPlan.Count) Problems[value] = null;
                Sync();
            }
        }

        public int[] Codes()
        {
            string[] s = _c.Settings.Shortcuts;
            bool same = _seenOnce && s != null && s.Length == ShortcutPlan.Count;
            for (int i = 0; same && i < ShortcutPlan.Count; i++) same = s[i] == _seen[i];
            if (!same)
            {
                _codes = ShortcutPlan.Codes(s);
                for (int i = 0; i < ShortcutPlan.Count; i++) _seen[i] = s != null && i < s.Length ? s[i] : null;
                _seenOnce = true;
            }
            return _codes;
        }

        /// <summary>Puts a new combination into a slot (0 = clear it) and tries it with Windows at once.</summary>
        public void Set(int slot, int code)
        {
            if (slot < 0 || slot >= ShortcutPlan.Count) return;
            string[] s = ShortcutPlan.Clean(_c.Settings.Shortcuts);
            s[slot] = KeyCombo.Store(code);
            _c.Settings.Shortcuts = s;
            Problems[slot] = null;
            _fresh = code != 0 ? slot : -1;
            _recording = -1;
            _c.SaveSettings();
            Sync();
        }

        private bool GameNow { get { return _c.GameOpen || DateTime.UtcNow < _testGameUntil; } }

        /// <summary>A game or an exclusive full-screen program is in front: no card of ours may show now.</summary>
        public bool QuietNow { get { return GameNow || _c.Exclusive; } }

        /// <summary>Every tick (250 ms): cheap when nothing changed. A game that opened releases everything here.</summary>
        public void Tick()
        {
            try
            {
                Sync();
                Remote.Flush(_c);
            }
            catch (Exception ex) { Log("keys tick failed: " + ex.GetType().Name); }
        }

        public void Sync()
        {
            int[] codes = Codes();
            bool any = ShortcutPlan.AnySet(codes);
            bool changed = false;
            bool rest = any && (GameNow || _c.Exclusive || _c.Busy);
            if (rest != Resting) { Resting = rest; changed = true; }
            int[] want = ShortcutPlan.Wanted(codes, GameNow, _c.Exclusive, _c.Busy, _recording >= 0, _disposed);
            if (_applied == null || !ShortcutPlan.Same(want, _applied))
            {
                _applied = want;
                for (int i = 0; i < ShortcutPlan.Count; i++)
                    if (_held[i] != 0 && _held[i] != want[i]) Release(i);
                for (int i = 0; i < ShortcutPlan.Count; i++)
                {
                    if (want[i] == 0)
                    {
                        if (codes[i] == 0 && Problems[i] == TakenNow) { Problems[i] = null; changed = true; }
                        continue;
                    }
                    if (_held[i] != 0) continue;
                    if (Take(i, want[i]))
                    {
                        if (Problems[i] != null) { Problems[i] = null; changed = true; }
                    }
                    else if (i == _fresh)
                    {
                        // just recorded and Windows says another program has it: the field stays empty
                        string[] s = ShortcutPlan.Clean(_c.Settings.Shortcuts);
                        s[i] = "";
                        _c.Settings.Shortcuts = s;
                        _c.SaveSettings();
                        Problems[i] = KeyCombo.Taken;
                        changed = true;
                    }
                    else if (Problems[i] != TakenNow) { Problems[i] = TakenNow; changed = true; }
                    if (i == _fresh) _fresh = -1;
                }
                if (_fresh >= 0 && want[_fresh] == 0 && codes[_fresh] == 0) _fresh = -1;
            }
            if (changed && Changed != null) Changed();
        }

        private bool Take(int slot, int code)
        {
            if (!_dry && _win == null)
            {
                var p = new HwndSourceParameters("Forest Focus shortcuts") { ParentWindow = new IntPtr(-3), WindowStyle = 0, Width = 0, Height = 0 }; // -3 = message-only window
                _win = new HwndSource(p);
                _win.AddHook(Hook);
            }
            HwndSource win = _win;
            bool ok = KeyGate.Register(_dry, code != _testTaken, IdBase + slot, code,
                () => RegisterHotKey(win.Handle, IdBase + slot, (uint)(KeyCombo.Mods(code) | MOD_NOREPEAT), (uint)KeyCombo.Vk(code)), Log);
            if (ok) _held[slot] = code;
            return ok;
        }

        private void Release(int slot)
        {
            HwndSource win = _win;
            KeyGate.Unregister(_dry, IdBase + slot, _held[slot], () => { if (win != null) UnregisterHotKey(win.Handle, IdBase + slot); }, Log);
            _held[slot] = 0;
        }

        private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_HOTKEY) return IntPtr.Zero;
            handled = true;
            long id = wParam.ToInt64(); // the hot key's id (Windows' own ones are negative)
            int slot = id >= IdBase && id < IdBase + ShortcutPlan.Count ? (int)id - IdBase : -1;
            if (slot >= 0 && _held[slot] != 0)
                Application.Current.Dispatcher.BeginInvoke(new Action(() => Pressed(slot)));
            return IntPtr.Zero;
        }

        /// <summary>A shortcut was pressed (or, in a test run, --keys-fire=SLOT asked for it).</summary>
        public void Pressed(int slot)
        {
            if (_disposed || _recording >= 0 || slot < 0 || slot >= ShortcutPlan.Count) return;
            try
            {
                if (GameNow || _c.Exclusive || _c.Busy) { Sync(); return; } // the game should have every key: give them back, do nothing
                Log("keys pressed " + slot.ToString(CultureInfo.InvariantCulture) + " " + ShortcutPlan.Titles[slot]);
                IslandWindow w = _c.Manager != null ? _c.Manager.Nearest() : null;
                switch (slot)
                {
                    case ShortcutPlan.Open: if (w != null) w.ToggleDash(); break;
                    case ShortcutPlan.Focus: _c.PrimaryAction(); break;
                    case ShortcutPlan.Timer: _c.Time.StartTimer(); break;
                    case ShortcutPlan.Mic: Remote.Mic(_c, null); break;
                    case ShortcutPlan.Claude: if (w != null) w.AskClaude(); break;
                }
            }
            catch (Exception ex) { Log("keys pressed failed: " + ex.GetType().Name); }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            for (int i = 0; i < ShortcutPlan.Count; i++) if (_held[i] != 0) Release(i);
            _applied = null;
            if (_win != null)
            {
                try { _win.RemoveHook(Hook); _win.Dispose(); } catch (Exception) { }
                _win = null;
            }
        }
    }

    /// <summary>
    /// Commands for the running app. A second start of ForestFocus.exe writes ONE small file (one line, at most
    /// 400 bytes) into the data folder's commands folder and sets an event; the running app reads it, deletes it
    /// and does what it says. Only the same Windows user can write there, and the file can only choose among the
    /// fixed actions of CommandLine. Its content is treated as hostile: only plain files are read (never through a
    /// link), with a size limit, parsed exactly, and deleted. Nothing in it is run, opened or shown beyond a label.
    /// </summary>
    internal static class Remote
    {
        private const uint GENERIC_READ = 0x80000000, OPEN_EXISTING = 3, FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
        private const int FILE_ATTRIBUTE_DIRECTORY = 0x10, FILE_ATTRIBUTE_DEVICE = 0x40, FILE_ATTRIBUTE_REPARSE_POINT = 0x400;

        [StructLayout(LayoutKind.Sequential, Pack = 4)] // BY_HANDLE_FILE_INFORMATION: its FILETIMEs are two 4-byte halves
        private struct FileInfoByHandle
        {
            public int Attributes;
            public long Created, Accessed, Written;
            public int Serial, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle h, out FileInfoByHandle info);

        private const uint FILE_SHARE_READ = 1;

        private static Controller _c;
        private static string _folder;
        private static Dispatcher _ui;
        private static readonly object Gate = new object();                 // one look at the folder at a time
        private static readonly HashSet<string> Done = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // read, but not deleted yet: never read twice
        private static readonly List<IslandNote> Late = new List<IslandNote>(); // UI thread: cards that wait while a game is open

        // ---------------------------------------------------------------- the second start

        /// <summary>A second start: hands its command to the running app. Never shows anything, never waits.</summary>
        public static void Hand(string dataDir, string suffix, string[] args, EventWaitHandle signal)
        {
            AppCommand cmd = CommandLine.FromArgs(args);
            if (cmd == null) return;
            string home = CommandLine.DataHome(dataDir, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            if (Write(CommandLine.Folder(home, suffix), CommandLine.Encode(cmd))) signal.Set();
        }

        private static bool Write(string folder, byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > CommandLine.MaxBytes) return false;
            try
            {
                Directory.CreateDirectory(folder);
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return false; // never through a link
                int pid;
                using (var me = System.Diagnostics.Process.GetCurrentProcess()) pid = me.Id;
                DateTime at = DateTime.UtcNow;
                for (int i = 0; i < 20; i++, at = at.AddTicks(1)) // two commands in the same moment get two names
                {
                    string path = Path.Combine(folder, CommandLine.NewFileName(at, pid));
                    if (File.Exists(path)) continue;
                    using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) fs.Write(bytes, 0, bytes.Length);
                    return true;
                }
                return false;
            }
            catch (Exception) { return false; }
        }

        // ---------------------------------------------------------------- the running app

        /// <summary>
        /// After the app has started: clears what is left in the folder, does this start's own command (a first start
        /// with --timer=... and so on; --tab is already handled by the start itself) and, in a test run, the
        /// --command=LINE[|LINE...][@MS] switch through the same file and event a second start uses.
        /// </summary>
        public static void Start(Controller c, string[] args, string suffix)
        {
            _c = c;
            _folder = CommandLine.Folder(c.DataDir, suffix);
            _ui = Application.Current.Dispatcher;
            AppCommand own = CommandLine.FirstStart(args) == StartStep.StartThenCommand ? CommandLine.FromArgs(args) : null;
            _ui.BeginInvoke(new Action(() =>
            {
                Receive();
                if (own != null && own.Kind != CommandKind.Tab) Run(c, own);
            }), DispatcherPriority.Background);

            // test runs only: --keys-fire=SLOT[@MS] does what pressing that shortcut does (nothing is registered)
            string fire = TestArgs.Get("keys-fire");
            int slot, fireMs = 2500;
            if (fire != null && fire.IndexOf('@') > 0) { int.TryParse(fire.Substring(fire.IndexOf('@') + 1), NumberStyles.None, CultureInfo.InvariantCulture, out fireMs); fire = fire.Substring(0, fire.IndexOf('@')); }
            if (fire != null && int.TryParse(fire, NumberStyles.None, CultureInfo.InvariantCulture, out slot))
            {
                var ft = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(50, fireMs)) };
                ft.Tick += (s, e) => { ft.Stop(); if (c.Keys != null) c.Keys.Pressed(slot); };
                ft.Start();
            }

            string test = TestArgs.Get("command");
            if (test == null) return;
            int ms = 2500, at = test.LastIndexOf('@');
            int parsed;
            if (at > 0 && int.TryParse(test.Substring(at + 1), NumberStyles.None, CultureInfo.InvariantCulture, out parsed)) { ms = parsed; test = test.Substring(0, at); }
            string[] lines = test.Split('|');
            string eventName = CommandLine.EventName(suffix);
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(50, ms)) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                foreach (string line in lines)
                {
                    bool ok = Write(_folder, System.Text.Encoding.UTF8.GetBytes(line));
                    Hotkeys.Log("keys test command written: " + line + (ok ? "" : " (not written)"));
                }
                try { using (EventWaitHandle ev = EventWaitHandle.OpenExisting(eventName)) ev.Set(); }
                catch (Exception ex) { Hotkeys.Log("keys test command: no event (" + ex.GetType().Name + ")"); }
            };
            t.Start();
        }

        /// <summary>
        /// Any thread: the command event was set. The folder is read on a worker thread (never on the UI thread);
        /// what it holds is done on the UI thread, in the order it was written.
        /// </summary>
        public static void Receive()
        {
            if (_c == null || _folder == null || _ui == null) return;
            ThreadPool.QueueUserWorkItem(o => Look());
        }

        /// <summary>Worker thread. A file another program still holds is tried again a few times, a quarter second apart.</summary>
        private static void Look()
        {
            try
            {
                for (int tries = 0; tries < 12; tries++)
                {
                    bool busy;
                    List<AppCommand> list;
                    lock (Gate) list = Collect(_folder, DateTime.UtcNow, out busy);
                    if (list.Count > 0)
                    {
                        Controller c = _c;
                        _ui.BeginInvoke(new Action(() => { foreach (AppCommand cmd in list) Run(c, cmd); }));
                    }
                    if (!busy) return;
                    Thread.Sleep(250);
                }
            }
            catch (Exception) { }
        }

        /// <summary>
        /// One look at the folder (under Gate): every entry is judged, at most 8 files are read, everything else that
        /// is not a link or a folder is deleted unread, so the folder is left clean. Busy = a file could not be opened yet.
        /// </summary>
        private static List<AppCommand> Collect(string folder, DateTime nowUtc, out bool busy)
        {
            busy = false;
            var list = new List<AppCommand>();
            try
            {
                if (!Directory.Exists(folder) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return list;
                FileSystemInfo[] entries = new DirectoryInfo(folder).GetFileSystemInfos();
                Array.Sort(entries, (a, b) => string.CompareOrdinal(a.Name, b.Name)); // our names start with the moment: oldest first
                int read = 0;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (FileSystemInfo e in entries)
                {
                    seen.Add(e.Name);
                    bool plain = e is FileInfo && (e.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) == 0;
                    if (plain && Done.Contains(e.Name)) { if (Delete(e.FullName)) Done.Remove(e.Name); else busy = true; continue; } // done once already
                    FileVerdict v = CommandLine.Judge(e.Name, plain, plain ? ((FileInfo)e).Length : 0, e.LastWriteTimeUtc, nowUtc);
                    if (v == FileVerdict.Skip) continue;
                    if (v == FileVerdict.Read && read < CommandLine.MaxFilesPerLook)
                    {
                        byte[] bytes;
                        if (!ReadPlain(e.FullName, out bytes)) { busy = true; continue; } // still being written or held: tried again soon
                        read++;
                        AppCommand cmd = CommandLine.Decode(bytes);
                        if (cmd != null) list.Add(cmd);
                        else Hotkeys.Log("keys command refused: " + e.Name);
                        if (!Delete(e.FullName) && Done.Count < 1000) { Done.Add(e.Name); busy = true; }
                        continue;
                    }
                    Hotkeys.Log("keys command file deleted unread: " + e.Name);
                    if (!Delete(e.FullName) && plain && Done.Count < 1000) { Done.Add(e.Name); busy = true; } // held right now: deleted soon, never read
                }
                Done.RemoveWhere(n => !seen.Contains(n)); // gone by now
            }
            catch (Exception) { }
            return list;
        }

        private static bool Delete(string path)
        {
            try { File.Delete(path); return !File.Exists(path); }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// Reads a small plain file. A link is opened as the link itself (never what it points to) and refused, and so
        /// is a file with a second name elsewhere (a hard link). False = could not be opened now (a writer still has it).
        /// </summary>
        private static bool ReadPlain(string path, out byte[] bytes)
        {
            bytes = null;
            using (SafeFileHandle h = CreateFile(path, GENERIC_READ, FILE_SHARE_READ, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero))
            {
                if (h.IsInvalid) return false;
                FileInfoByHandle info;
                if (!GetFileInformationByHandle(h, out info)) return true;
                if ((info.Attributes & (FILE_ATTRIBUTE_DIRECTORY | FILE_ATTRIBUTE_DEVICE | FILE_ATTRIBUTE_REPARSE_POINT)) != 0 || info.Links != 1) return true;
                if (info.SizeHigh != 0 || info.SizeLow <= 0 || info.SizeLow > CommandLine.MaxBytes) return true;
                var buf = new byte[CommandLine.MaxBytes + 1];
                int n = 0;
                using (var fs = new FileStream(h, FileAccess.Read))
                {
                    int got;
                    while (n < buf.Length && (got = fs.Read(buf, n, buf.Length - n)) > 0) n += got;
                }
                if (n == 0 || n > CommandLine.MaxBytes) return true;
                bytes = new byte[n];
                Array.Copy(buf, bytes, n);
                return true;
            }
        }

        // ---------------------------------------------------------------- the actions (the same members the buttons call)

        public static void Run(Controller c, AppCommand cmd)
        {
            if (c == null || cmd == null || c.Manager == null) return;
            Hotkeys.Log("keys command " + cmd.ToLine());
            try { Do(c, cmd); }
            catch (Exception ex) { Hotkeys.Log("keys command failed: " + ex.GetType().Name); }
        }

        private static void Do(Controller c, AppCommand cmd)
        {
            switch (cmd.Kind)
            {
                case CommandKind.Timer:
                    {
                        string why = c.Time.StartFromRule(cmd.Number, cmd.Label); // what the automation "Start a timer" calls
                        if (why != null) Tell(c, TimeService.ClockGlyph, "Timer", why);
                        break;
                    }
                case CommandKind.TimerStop: c.Time.ResetTimer(); break;
                case CommandKind.Focus:
                    // the members the focus automations and the big button use
                    if (cmd.Word == "start") c.StartOrResume();
                    else if (cmd.Word == "pause") c.PauseSession();
                    else c.PrimaryAction();
                    break;
                case CommandKind.Remind:
                    {
                        DateTime at = CommandLine.RemindAt(cmd, c.Time.LocalNow);
                        var r = new Reminder { Id = "", Text = ReminderPlan.CleanText(CommandLine.ReminderText(cmd)), On = true, Days = 0, At = ReminderPlan.OnceText(at) };
                        if (c.Time.AddReminder(r)) Tell(c, TimeService.BellGlyph, "Reminder set", ReminderWords.Sentence(r, c.Time.LocalNow, CultureInfo.CurrentCulture));
                        else Tell(c, TimeService.BellGlyph, "Reminder", "50 reminders is the most. Delete one first.");
                        break;
                    }
                case CommandKind.Tab:
                    {
                        IslandWindow w = c.Manager.Nearest();
                        if (w != null) w.ShowTab(cmd.Number);
                        break;
                    }
                case CommandKind.MuteMic: Mic(c, cmd.Word == "on" ? true : (cmd.Word == "off" ? (bool?)false : null)); break;
            }
        }

        /// <summary>The microphone's mute, exactly as the Mixer's button does it; null = the other way round.</summary>
        public static void Mic(Controller c, bool? want)
        {
            MicState now;
            try { now = AudioMixer.Mic(); }
            catch (Exception) { now = new MicState(); }
            if (!now.Present) { Tell(c, MicGlyph, "Microphone", "No microphone found."); return; }
            bool? done;
            try { done = c.Sounds.MuteMic(now, want); }
            catch (Exception) { done = null; }
            if (done.HasValue) Tell(c, done.Value ? MicOffGlyph : MicGlyph, done.Value ? "Microphone muted" : "Microphone on", now.Name);
        }

        private const string MicGlyph = "", MicOffGlyph = "";

        /// <summary>
        /// A short card about what a command or shortcut did. While a game is open it waits (a newer card about the same
        /// thing replaces it) and shows once the game is gone; after two minutes it is no longer worth showing.
        /// </summary>
        private static void Tell(Controller c, string glyph, string title, string line)
        {
            var n = new IslandNote { Glyph = glyph, Title = title, Line = line ?? "", Seconds = 3, Key = "keys:" + (glyph == MicGlyph || glyph == MicOffGlyph ? "mic" : title), UntilUtc = DateTime.UtcNow.AddMinutes(2) };
            if (c.Keys == null || !c.Keys.QuietNow) { c.Notify(n); return; }
            Late.RemoveAll(x => x.Key == n.Key);
            if (Late.Count < 5) Late.Add(n);
            Hotkeys.Log("keys card waits for the game: " + title);
        }

        /// <summary>UI thread, every tick: the cards that waited for a game, once it is gone. Nothing to do = one comparison.</summary>
        public static void Flush(Controller c)
        {
            if (Late.Count == 0 || c.Keys == null || c.Keys.QuietNow) return;
            DateTime now = DateTime.UtcNow;
            IslandNote[] due = Late.ToArray();
            Late.Clear();
            foreach (IslandNote n in due) if (n.UntilUtc > now) c.Notify(n);
        }
    }
}
