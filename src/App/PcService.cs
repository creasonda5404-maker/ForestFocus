using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// What Tools > PC shows below its tiles: monitor brightness, free disk space and the programs that use the most
    /// memory. Nothing here runs while that view is closed: the view calls Tick about once a second while it is on
    /// screen, and every reading is made on another thread.
    ///
    /// Monitors are only talked to when the owner opens the view or moves a slider (or a rule of theirs says so),
    /// never while a game is open, one call at a time, and a monitor that did not answer is left alone until the view
    /// is opened the next time. In a test run there are no real monitors, disks or programs at all: sample data
    /// stands in, and a brightness change only becomes a line in DryLog.
    /// </summary>
    internal sealed class PcService : IDisposable
    {
        private const int ReadTimeoutMs = 4000, SetTimeoutMs = 2500;
        private const double ProgramsEverySeconds = 5, DisksEverySeconds = 60;

        /// <summary>Test runs: every brightness change that was only written down ("pc dry brightness ...").</summary>
        public static readonly List<string> DryLog = new List<string>();

        public static void Dry(string line)
        {
            lock (DryLog) { if (DryLog.Count < 200) DryLog.Add(line); }
        }

        private readonly Controller _c;
        private readonly IMonitorControl _hands;
        private readonly BrightnessBoard _board = new BrightnessBoard();
        private readonly HashSet<object> _views = new HashSet<object>();
        private readonly Dictionary<string, SendLimiter> _limits = new Dictionary<string, SendLimiter>();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private Task _line = Task.FromResult(0);    // calls to the monitors, one after the other
        private DispatcherTimer _sendTimer;
        private bool _asking, _stuck, _noneAnswered, _wasPaused, _wasOn, _disksBusy, _programsBusy, _disposed;
        private DateTime _disksUtc = DateTime.MinValue, _programsUtc = DateTime.MinValue;
        private List<DiskInfo> _disks = new List<DiskInfo>();
        private List<ProgramUse> _programs = new List<ProgramUse>();

        /// <summary>Something that is shown changed. UI thread.</summary>
        public event Action Changed;

        public PcService(Controller c)
        {
            _c = c;
            // The one place that decides whether a monitor is ever talked to. Never in a test run.
            _hands = TestArgs.Active ? (IMonitorControl)new DemoMonitors(PcDemo.Monitors()) : new DdcMonitors();
            _wasOn = On;
        }

        /// <summary>The monitors that answered, with their brightness in percent.</summary>
        public IList<BrightnessBoard.Row> Monitors { get { return _board.Rows; } }
        public IList<DiskInfo> Disks { get { return _disks; } }
        public IList<ProgramUse> Programs { get { return _programs; } }

        /// <summary>"Brightness sliders" in Settings.</summary>
        public bool On { get { return _c.Settings.PcBrightness; } }

        /// <summary>A game is open: no monitor is talked to (test runs: --pc-game=1 plays one).</summary>
        public bool Paused { get { return _c.GameOpen || _c.Exclusive || TestArgs.Get("pc-game") == "1"; } }

        /// <summary>Why brightness may not be touched right now (null = it may): the switch is off, or a game is open.</summary>
        public string Refusal { get { return !On ? RuleText.BrightnessOff : (Paused ? RuleText.GameInFront : null); } }

        /// <summary>The view says "Paused while a game is open" (not on a PC whose monitors did not answer the last time).</summary>
        public bool ShowPaused { get { return On && Paused && !_noneAnswered; } }

        private bool LineFree
        {
            get
            {
                if (_stuck && _line.IsCompleted) _stuck = false;
                return !_stuck;
            }
        }

        /// <summary>The PC view of an island came on screen / left it.</summary>
        public void Viewing(object view, bool on)
        {
            if (view == null || _disposed) return;
            bool first = on && _views.Count == 0;
            if (on) _views.Add(view); else _views.Remove(view);
            if (!first) return;
            _board.Opened();
            _disksUtc = _programsUtc = DateTime.MinValue;
            Tick();
        }

        /// <summary>About once a second while the view is on screen: a few comparisons, unless a reading is due.</summary>
        public void Tick()
        {
            if (_views.Count == 0 || _disposed) return;
            DateTime now = DateTime.UtcNow;
            bool paused = Paused, on = On;
            if (paused != _wasPaused || on != _wasOn)
            {
                _wasPaused = paused;
                _wasOn = on;
                if (paused || !on) StopSending();
                else _board.Opened(); // the game closed (or the switch came on) while the view is open: as if it had just been opened
                if (!on) _board.Apply((IList<MonitorLevel>)null);
                Raise();
            }
            if (on && !paused && !_board.Asked) Ask();
            if (!_programsBusy && (now - _programsUtc).TotalSeconds >= ProgramsEverySeconds) ReadPrograms(now);
            if (!_disksBusy && (now - _disksUtc).TotalSeconds >= DisksEverySeconds) ReadDisks(now);
        }

        // ------------------------------------------------------------ brightness

        private Task<T> OnLine<T>(Func<T> call)
        {
            Task<T> job = _line.ContinueWith(prev =>
            {
                try { return call(); }
                catch (Exception) { return default(T); }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            _line = job;
            return job;
        }

        private static async Task<bool> InTime(Task job, int ms)
        {
            Task first = await Task.WhenAny(job, Task.Delay(ms));
            return first == job && job.Status == TaskStatus.RanToCompletion;
        }

        private async void Ask()
        {
            if (_asking || !LineFree) return;
            _asking = true;
            try
            {
                List<string> skip = _board.Skip();
                Task<List<MonitorLevel>> job = OnLine(() => _hands.Read(skip));
                bool ok = await InTime(job, ReadTimeoutMs);
                if (_disposed) return;
                if (!ok) _stuck = !job.IsCompleted;
                // an answer that comes after a game opened or the switch went off is not shown
                bool use = ok && On && !Paused;
                _board.Apply(use ? job.Result : null);
                ForgetSent();
                if (use) _noneAnswered = _board.Rows.Count == 0;
                Raise();
            }
            catch (Exception) { }
            finally { _asking = false; }
        }

        /// <summary>A slider moved. The monitor hears of it at most five times a second, and always of the last value.</summary>
        public void Slide(string id, int percent)
        {
            BrightnessBoard.Row row = _board.Find(id);
            if (row == null || Paused || !On || _disposed) return;
            percent = Math.Max(0, Math.Min(100, percent));
            row.Percent = percent;
            SendLimiter limit;
            if (!_limits.TryGetValue(id, out limit)) _limits[id] = limit = new SendLimiter();
            int send;
            if (limit.Offer(percent, _clock.ElapsedMilliseconds, out send)) Send(row, limit, send);
            else if (limit.Waiting) StartSending();
        }

        private async void Send(BrightnessBoard.Row row, SendLimiter limit, int percent)
        {
            try
            {
                string id = row.Id;
                int raw = Brightness.FromPercent(row.Min, row.Max, percent);
                if (!LineFree) { limit.Completed(); return; }
                Task<bool> job = OnLine(() => _hands.Set(id, raw));
                bool inTime = await InTime(job, SetTimeoutMs);
                limit.Completed();
                if (_disposed) return;
                if (!inTime) _stuck = !job.IsCompleted;
                if (!inTime || !job.Result)
                {
                    _board.Failed(id);
                    _limits.Remove(id);
                    Raise();
                }
                else if (limit.Waiting) StartSending();
            }
            catch (Exception) { }
        }

        private void StartSending()
        {
            if (_sendTimer == null)
            {
                _sendTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                _sendTimer.Tick += (s, e) => SendDue();
            }
            if (!_sendTimer.IsEnabled) _sendTimer.Start();
        }

        private void StopSending()
        {
            _limits.Clear();
            if (_sendTimer != null) _sendTimer.Stop();
        }

        /// <summary>Runs only while a value waits for its turn.</summary>
        private void SendDue()
        {
            if (Paused || !On || _disposed) { StopSending(); return; }
            bool waiting = false;
            long now = _clock.ElapsedMilliseconds;
            foreach (KeyValuePair<string, SendLimiter> kv in new List<KeyValuePair<string, SendLimiter>>(_limits))
            {
                BrightnessBoard.Row row = _board.Find(kv.Key);
                if (row == null) { _limits.Remove(kv.Key); continue; }
                int send;
                if (kv.Value.Due(now, out send)) Send(row, kv.Value, send);
                if (kv.Value.Waiting) waiting = true;
            }
            if (!waiting) _sendTimer.Stop();
        }

        /// <summary>
        /// The rule action "Set brightness": every monitor that answers. Null = it is on its way; otherwise why not.
        /// The monitors are asked and set on another thread, so the answer cannot wait for them: when none of them
        /// takes it, the rule says so the next time it runs.
        /// </summary>
        public string SetAll(int percent)
        {
            if (_disposed) return RuleText.CouldNot;
            string refusal = Refusal;
            if (refusal != null) return refusal;
            if (!LineFree || (_board.Asked && _board.Rows.Count == 0)) return RuleText.NoMonitor;
            RunSetAll(Math.Max(0, Math.Min(100, percent)));
            return null;
        }

        private async void RunSetAll(int percent)
        {
            try
            {
                List<string> skip = _board.Skip();
                Task<BrightnessBoard.SetAllResult> job = OnLine(() => BrightnessBoard.SetAll(_hands, skip, percent));
                bool ok = await InTime(job, ReadTimeoutMs + SetTimeoutMs);
                if (_disposed) return;
                if (!ok) _stuck = !job.IsCompleted;
                _board.Apply(ok ? job.Result : null);
                ForgetSent();
                if (ok) _noneAnswered = _board.Rows.Count == 0;
                Raise();
            }
            catch (Exception) { }
        }

        /// <summary>The levels were read again or set by a rule: a slider's next value goes out even if it sent the same one before.</summary>
        private void ForgetSent()
        {
            foreach (SendLimiter limit in _limits.Values) limit.Forget();
        }

        // ------------------------------------------------------------ disks and programs

        private async void ReadDisks(DateTime now)
        {
            _disksUtc = now;
            if (TestArgs.Active) { _disks = DiskText.Rows(PcDemo.Disks()); Raise(); return; } // a test run never looks at the real disks
            _disksBusy = true;
            try
            {
                List<DiskInfo> list = await Task.Run(() => DisksNow());
                if (_disposed || list == null) return;
                _disks = list;
                Raise();
            }
            catch (Exception) { }
            finally { _disksBusy = false; }
        }

        /// <summary>Fixed drives only: a network or removable drive that sleeps would make this wait for seconds.</summary>
        private static List<DiskInfo> DisksNow()
        {
            var list = new List<DiskInfo>();
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                        list.Add(new DiskInfo { Name = d.Name, FreeBytes = d.AvailableFreeSpace, TotalBytes = d.TotalSize });
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { return null; }
            return DiskText.Rows(list);
        }

        private async void ReadPrograms(DateTime now)
        {
            _programsUtc = now;
            if (TestArgs.Active) { _programs = TopPrograms.Top(PcDemo.Processes(), TopPrograms.Count); Raise(); return; } // nor at the real programs
            _programsBusy = true;
            try
            {
                List<ProgramUse> list = await Task.Run(() => ProgramsNow());
                if (_disposed || list == null) return;
                _programs = list;
                Raise();
            }
            catch (Exception) { }
            finally { _programsBusy = false; }
        }

        /// <summary>
        /// Windows' own list of processes, the one Task Manager shows. The name and the memory in use are part of
        /// that list (.NET fills them from NtQuerySystemInformation), so no process is opened: nothing else of a
        /// Process object may be read here (MainModule, StartTime, HasExited, Handle and PriorityClass all open it).
        /// </summary>
        private static List<ProgramUse> ProgramsNow()
        {
            var rows = new List<KeyValuePair<string, long>>();
            Process[] all;
            try { all = Process.GetProcesses(); }
            catch (Exception) { return null; }
            try
            {
                foreach (Process p in all)
                {
                    try { rows.Add(new KeyValuePair<string, long>(p.ProcessName, p.WorkingSet64)); }
                    catch (Exception) { }
                }
            }
            finally
            {
                foreach (Process p in all) { try { p.Dispose(); } catch (Exception) { } }
            }
            return TopPrograms.Top(rows, TopPrograms.Count);
        }

        private void Raise()
        {
            Action h = Changed;
            if (h != null) { try { h(); } catch (Exception) { } }
        }

        public void Dispose()
        {
            _disposed = true;
            if (_sendTimer != null) _sendTimer.Stop();
            _limits.Clear();
            _views.Clear();
            Changed = null;
        }
    }

    /// <summary>
    /// Test runs only: invented monitors, disks and programs, so no picture ever shows what this PC really has.
    /// --pc-monitors=0..3 (default 0: no monitor answers), --pc-disks=0..4 (default 1; the third of four is almost
    /// full), --pc-programs=long (long names) or 0 (none), --pc-game=1 (a game is open), --pc-end=1 (the view opens
    /// scrolled to its end), --pc-slow=read or set (the invented monitors take six seconds over it, as one that hangs).
    /// </summary>
    internal static class PcDemo
    {
        private static int Number(string name, int fallback, int max)
        {
            int n;
            if (!int.TryParse(TestArgs.Get(name) ?? "", NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return fallback;
            return Math.Max(0, Math.Min(max, n));
        }

        public static List<MonitorLevel> Monitors()
        {
            var all = new List<MonitorLevel>
            {
                new MonitorLevel { Id = "demo1", Name = "Aurora 27Q", Ok = true, Min = 0, Max = 100, Current = 70 },
                new MonitorLevel { Id = "demo2", Name = "Lumen 24", Ok = true, Min = 0, Max = 255, Current = 97 },
                new MonitorLevel { Id = "demo3", Name = "UltraView Curved 34 WQHD Pro", Ok = true, Min = 10, Max = 90, Current = 50 },
            };
            return all.GetRange(0, Number("pc-monitors", 0, all.Count));
        }

        public static List<DiskInfo> Disks()
        {
            const long Gb = 1024L * 1024 * 1024;
            var all = new List<DiskInfo>
            {
                new DiskInfo { Name = @"C:\", FreeBytes = 412 * Gb, TotalBytes = 931 * Gb },
                new DiskInfo { Name = @"D:\", FreeBytes = 1229 * Gb, TotalBytes = 1863 * Gb },
                new DiskInfo { Name = @"E:\", FreeBytes = 18 * Gb, TotalBytes = 465 * Gb },
                new DiskInfo { Name = @"F:\", FreeBytes = 96 * Gb, TotalBytes = 238 * Gb },
            };
            return all.GetRange(0, Number("pc-disks", 1, all.Count));
        }

        /// <summary>Rows as Windows lists them: several processes per program, with and without ".exe", and Windows' own rows.</summary>
        public static List<KeyValuePair<string, long>> Processes()
        {
            const long Mb = 1024L * 1024;
            var rows = new List<KeyValuePair<string, long>>();
            Action<string, int, long> add = (name, count, each) => { for (int i = 0; i < count; i++) rows.Add(new KeyValuePair<string, long>(name, each * Mb)); };
            string kind = TestArgs.Get("pc-programs") ?? "";
            if (kind == "0") return rows;
            add("Idle", 1, 1);
            add("System", 1, 12);
            add("Memory Compression", 1, 3900);
            add("svchost", 40, 6);
            if (kind == "long")
            {
                add("Northwind Video Editor Pro Background Renderer.exe", 3, 1400);
                add("SuperLongGameLauncherWithoutAnySpacesInItsNameAtAll", 2, 910);
                add("FortniteClient-Win64-Shipping", 1, 1536);
                add("International Language Learning Companion", 4, 160);
                add("msedgewebview2", 9, 62);
                return rows;
            }
            add("chrome", 23, 94);
            add("Discord.exe", 5, 280);
            add("steamwebhelper", 6, 130);
            add("steam", 1, 142);
            add("Spotify", 4, 160);
            add("explorer", 1, 310);
            return rows;
        }
    }

    /// <summary>Test runs: sample monitors. A change is written down and remembered, nothing else.</summary>
    internal sealed class DemoMonitors : IMonitorControl
    {
        private readonly List<MonitorLevel> _list;

        public DemoMonitors(List<MonitorLevel> list) { _list = list ?? new List<MonitorLevel>(); }

        /// <summary>--pc-slow: longer than the service waits for a monitor.</summary>
        private static void Slow(string what)
        {
            if (TestArgs.Get("pc-slow") == what) Thread.Sleep(6000);
        }

        public List<MonitorLevel> Read(ICollection<string> skip)
        {
            Slow("read");
            var answer = new List<MonitorLevel>();
            lock (_list)
                foreach (MonitorLevel m in _list)
                    if (skip == null || !skip.Contains(m.Id))
                        answer.Add(new MonitorLevel { Id = m.Id, Name = m.Name, Ok = m.Ok, Min = m.Min, Max = m.Max, Current = m.Current });
            return answer;
        }

        public bool Set(string id, int raw)
        {
            Slow("set");
            lock (_list)
                foreach (MonitorLevel m in _list)
                {
                    if (m.Id != id) continue;
                    m.Current = raw;
                    PcService.Dry(Brightness.DryLine(m.Name, Brightness.ToPercent(m.Min, m.Max, raw), raw));
                    return true;
                }
            return false;
        }
    }

    /// <summary>
    /// The real monitors, through Windows' own monitor configuration functions (dxva2.dll). Written from Microsoft's
    /// documentation; never constructed in a test run. Every handle from GetPhysicalMonitorsFromHMONITOR is given
    /// back with DestroyPhysicalMonitors before the call returns. A laptop's own screen does not answer these
    /// functions, so it is simply not listed.
    /// </summary>
    internal sealed class DdcMonitors : IMonitorControl
    {
        private const int DescriptionChars = 128; // PHYSICAL_MONITOR: a handle, then always 128 characters of description

        private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);
        [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, IntPtr array);
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool DestroyPhysicalMonitors(uint count, IntPtr array);
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetMonitorBrightness(IntPtr physical, out uint min, out uint current, out uint max);
        [DllImport("dxva2.dll", SetLastError = true)] private static extern bool SetMonitorBrightness(IntPtr physical, uint value);

        // Windows' own table of which screen is which monitor (the names come from there, not from the monitor)
        private const uint QDC_ONLY_ACTIVE_PATHS = 2;
        private const int PathSize = 72, ModeSize = 64, SourceNameSize = 84, TargetNameSize = 420;
        [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] byte[] pathArray, ref uint modes, [Out] byte[] modeArray, IntPtr topology);
        [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo([In, Out] byte[] packet);

        private static List<IntPtr> Screens()
        {
            var list = new List<IntPtr>();
            MonitorEnumProc each = (monitor, hdc, rect, data) => { list.Add(monitor); return true; };
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, each, IntPtr.Zero);
            GC.KeepAlive(each);
            return list;
        }

        /// <summary>Lends the physical monitors of one screen to <paramref name="use"/> and always gives them back.</summary>
        private static void WithPhysical(IntPtr screen, Action<IntPtr[], string[]> use)
        {
            uint count;
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(screen, out count) || count == 0 || count > 16) return;
            int size = IntPtr.Size + DescriptionChars * 2;
            IntPtr array = Marshal.AllocHGlobal(size * (int)count);
            try
            {
                for (int i = 0; i < size * (int)count; i++) Marshal.WriteByte(array, i, 0);
                if (!GetPhysicalMonitorsFromHMONITOR(screen, count, array)) return;
                try
                {
                    var handles = new IntPtr[count];
                    var descriptions = new string[count];
                    for (int i = 0; i < count; i++)
                    {
                        handles[i] = Marshal.ReadIntPtr(array, i * size);
                        string text = Marshal.PtrToStringUni(IntPtr.Add(array, i * size + IntPtr.Size), DescriptionChars);
                        int end = text.IndexOf('\0');
                        descriptions[i] = end >= 0 ? text.Substring(0, end) : text;
                    }
                    use(handles, descriptions);
                }
                finally { DestroyPhysicalMonitors(count, array); }
            }
            finally { Marshal.FreeHGlobal(array); }
        }

        public List<MonitorLevel> Read(ICollection<string> skip)
        {
            var answer = new List<MonitorLevel>();
            if (TestArgs.Active) return answer; // a second lock on the door: a test run never gets here
            Dictionary<string, List<string>> names = Names();
            foreach (IntPtr screen in Screens())
            {
                string device = Native.MonitorInfo(screen).szDevice ?? "";
                List<string> friendly;
                names.TryGetValue(device, out friendly);
                WithPhysical(screen, (handles, descriptions) =>
                {
                    for (int i = 0; i < handles.Length; i++)
                    {
                        string id = device + "#" + i.ToString(CultureInfo.InvariantCulture);
                        if (skip != null && skip.Contains(id)) continue;
                        // the name Windows has for it only when it is clear which one is meant
                        string own = friendly != null && friendly.Count == handles.Length ? friendly[i] : null;
                        var m = new MonitorLevel { Id = id, Name = Brightness.Name(own, descriptions[i], device, i) };
                        uint min, current, max;
                        if (GetMonitorBrightness(handles[i], out min, out current, out max) && max <= 100000 && min < max)
                        {
                            m.Ok = true;
                            m.Min = (int)min;
                            m.Max = (int)max;
                            m.Current = (int)Math.Max(min, Math.Min(max, current));
                        }
                        answer.Add(m);
                    }
                });
            }
            return answer;
        }

        public bool Set(string id, int raw)
        {
            if (TestArgs.Active || string.IsNullOrEmpty(id) || raw < 0) return false;
            int hash = id.LastIndexOf('#');
            int index;
            if (hash <= 0 || !int.TryParse(id.Substring(hash + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out index)) return false;
            string device = id.Substring(0, hash);
            bool done = false;
            foreach (IntPtr screen in Screens())
            {
                if ((Native.MonitorInfo(screen).szDevice ?? "") != device) continue;
                WithPhysical(screen, (handles, descriptions) =>
                {
                    if (index < handles.Length) done = SetMonitorBrightness(handles[index], (uint)raw);
                });
                break;
            }
            return done;
        }

        /// <summary>
        /// Screen ("\\.\DISPLAY1") to the names of the monitors that show it, from Windows' own list of active
        /// displays. Windows read these names when the monitors were plugged in; the monitors are not asked here.
        /// </summary>
        private static Dictionary<string, List<string>> Names()
        {
            var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                uint paths, modes;
                if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out paths, out modes) != 0 || paths == 0 || paths > 64 || modes > 256) return map;
                var pathArray = new byte[PathSize * (int)paths];
                var modeArray = new byte[ModeSize * (int)Math.Max(1, modes)];
                if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref paths, pathArray, ref modes, modeArray, IntPtr.Zero) != 0) return map;
                for (int i = 0; i < paths && (i + 1) * PathSize <= pathArray.Length; i++)
                {
                    int at = i * PathSize;
                    // a path: the source (adapter 8 bytes, id 4, 8 more), then the target (adapter 8 bytes at 20, id 4 at 28)
                    string source = DeviceText(1, SourceNameSize, pathArray, at, 20, 32);
                    string target = DeviceText(2, TargetNameSize, pathArray, at + 20, 36, 64);
                    if (string.IsNullOrEmpty(source)) continue;
                    List<string> list;
                    if (!map.TryGetValue(source, out list)) map[source] = list = new List<string>();
                    list.Add(target ?? "");
                }
            }
            catch (Exception) { map.Clear(); }
            return map;
        }

        /// <summary>One DisplayConfigGetDeviceInfo question: the header (type, size, adapter, id), then the text at its place in the answer.</summary>
        private static string DeviceText(int type, int size, byte[] path, int adapterAt, int textAt, int chars)
        {
            var packet = new byte[size];
            BitConverter.GetBytes(type).CopyTo(packet, 0);
            BitConverter.GetBytes(size).CopyTo(packet, 4);
            Array.Copy(path, adapterAt, packet, 8, 12); // the adapter (8 bytes) and the id (4 bytes) sit together in both places
            if (DisplayConfigGetDeviceInfo(packet) != 0) return null;
            string text = Encoding.Unicode.GetString(packet, textAt, chars * 2);
            int end = text.IndexOf('\0');
            return end >= 0 ? text.Substring(0, end) : text;
        }
    }
}
