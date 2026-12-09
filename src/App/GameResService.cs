using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// The Game tab's Fortnite resolution switch. Fortnite writes GameUserSettings.ini again when it exits, so a pick
    /// is written at once only while the game is closed; while it runs the pick waits, and is written a few seconds
    /// after the game has closed and the file has stopped changing. The game itself is never touched: it is only
    /// counted by name (no handle to its process, nothing an anti-cheat could mind).
    /// Test runs (--snapshot / --data-dir) use a copy in the test data folder (--fortnite-ini=PATH to choose one) and
    /// pretend the game runs with --fortnite-running, so the real file is never written by a test.
    /// </summary>
    internal sealed class GameResService : IDisposable
    {
        private const string GameProcess = "FortniteClient-Win64-Shipping";
        private static readonly string[] Launchers = { "FortniteClient-Win64-Shipping_EAC_EOS", "FortniteLauncher" };

        public readonly string IniPath;

        private readonly string _backupDir;
        private readonly DispatcherTimer _wait;
        private readonly Dispatcher _ui;
        private List<int[]> _modes = new List<int[]>();
        private int _fakeW, _fakeH;
        private bool _fakeLaptop;
        private List<ScreenModes.Screen> _screens = new List<ScreenModes.Screen>();

        /// <summary>Test runs: what would have been changed in Windows ("game dry pc-res 1280x1024@180").</summary>
        public static readonly List<string> DryLog = new List<string>();

        /// <summary>The screen's own size and best refresh rate (the largest mode Windows lists), set by Choices().</summary>
        public int NativeW { get; private set; }
        public int NativeH { get; private set; }
        public int NativeHz { get; private set; }

        /// <summary>True while Windows is changing the desktop's size.</summary>
        public bool PcBusy { get; private set; }
        private DateTime _stableSince = DateTime.MinValue, _seenWrite = DateTime.MinValue;

        /// <summary>The pick waiting for Fortnite to close (null = nothing waiting).</summary>
        public ResChoice Pending { get; private set; }

        /// <summary>The last thing that went wrong, in words (null = fine).</summary>
        public string Problem { get; private set; }

        /// <summary>Something changed (a pick was written, or one started or stopped waiting).</summary>
        public event Action Changed;

        public GameResService(Dispatcher d, string dataDir)
        {
            string test = TestArgs.Active ? TestArgs.Get("fortnite-ini") : null;
            if (TestArgs.Active && string.IsNullOrEmpty(test)) test = Path.Combine(dataDir, "fortnite", "GameUserSettings.ini");
            IniPath = test ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"FortniteGame\Saved\Config\WindowsClient\GameUserSettings.ini");
            _backupDir = Path.Combine(dataDir, "game");
            _ui = d;
            _wait = new DispatcherTimer(DispatcherPriority.Background, d) { Interval = TimeSpan.FromSeconds(2) };
            _wait.Tick += (s, e) => WaitTick();
        }

        /// <summary>True while Fortnite (or its launcher) runs. Counted by name only.</summary>
        public bool GameRunning
        {
            get
            {
                if (TestArgs.Active) return TestArgs.Has("fortnite-running");
                if (Count(GameProcess) > 0) return true;
                foreach (string n in Launchers) if (Count(n) > 0) return true;
                return false;
            }
        }

        private static int Count(string name)
        {
            Process[] ps;
            try { ps = Process.GetProcessesByName(name); } catch (Exception) { return 0; }
            foreach (Process p in ps) p.Dispose();
            return ps.Length;
        }

        /// <summary>
        /// Starts a game through its own launcher (Epic for Fortnite, Steam for MW4), like the desktop shortcuts.
        /// Test runs only write a dry line.
        /// </summary>
        public void Launch(string game)
        {
            string url = game == "mw4" ? "steam://rungameid/1938090"
                : "com.epicgames.launcher://apps/fn%3A4fe75bbc5a674f4f9b356b5c90567da5%3AFortnite?action=launch&silent=true";
            if (TestArgs.Active) { Dry("game dry launch " + game); return; }
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { Problem = "Could not start the game: " + ex.Message; Raise(); }
        }

        /// <summary>Whether Fortnite's settings file is there (Fortnite was started at least once).</summary>
        public bool Found { get { return File.Exists(IniPath); } }

        /// <summary>What Fortnite will start with. False when the file is missing or has no size.</summary>
        public bool ReadCurrent(out int width, out int height, out int mode)
        {
            width = height = 0;
            mode = GameRes.WindowedFullscreen;
            try { return GameRes.Read(ReadText(), out width, out height, out mode); }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// The home screen (the real monitor: the connected screen with the highest refresh rate): Default (its own
        /// size, even while the desktop is stretched), the stretched sizes it can show at full refresh rate, and Laptop res.
        /// </summary>
        public List<ResChoice> Choices()
        {
            _screens = ScreenModes.Screens();
            ScreenModes.Screen home = ScreenModes.Home(_screens);
            _modes = home != null ? home.Modes : new List<int[]>();
            int w, h, hz;
            // the monitor's own size from its EDID: NVIDIA DSR adds bigger sizes that are not the screen's real one
            if (home != null && ScreenModes.EdidSize(home.MonitorId, out w, out h) && home.Has(w, h)) hz = GameRes.BestHz(_modes, w, h, 0);
            else if (!GameRes.PickNative(_modes, out w, out h, out hz))
            {
                // no list from Windows: the desktop's size is the best guess (a test run without one: 1080p)
                hz = 0;
                if (!ScreenModes.Desktop(null, out w, out h) && TestArgs.Active) { w = 1920; h = 1080; }
            }
            NativeW = w;
            NativeH = h;
            NativeHz = hz;
            List<ResChoice> list = GameRes.Choices(w, h, hz > 0 ? GameRes.SizesAt(_modes, hz) : null);
            return list;
        }

        /// <summary>True when the home screen itself can run this size (its own modes, NVIDIA DSR sizes included).</summary>
        public bool HomeHas(int w, int h)
        {
            if (TestArgs.Active) return w <= NativeW && h <= NativeH || TestArgs.Has("dsr") && w == 2560 && h == 1440;
            ScreenModes.Screen home = ScreenModes.Home(_screens);
            return home != null && home.Has(w, h);
        }

        /// <summary>True when another connected screen (an HDMI dummy) can run Laptop res while the home screen can't.</summary>
        public bool HasLaptopScreen
        {
            get
            {
                if (TestArgs.Active) return TestArgs.Has("laptop-screen");
                return ScreenModes.LaptopScreen(_screens, ScreenModes.Home(_screens), ScreenModes.DummyW, ScreenModes.DummyH) != null;
            }
        }

        /// <summary>True while the laptop screen (the dummy) is the main screen.</summary>
        public bool LaptopMode
        {
            get
            {
                if (TestArgs.Active) return _fakeLaptop;
                ScreenModes.Screen l = ScreenModes.LaptopScreen(_screens, ScreenModes.Home(_screens), ScreenModes.DummyW, ScreenModes.DummyH);
                return l != null && l.Active && l.Primary;
            }
        }

        /// <summary>The size the home screen's desktop runs at (its saved setting, not a game's fullscreen mode of the moment).</summary>
        public bool ReadDesktop(out int width, out int height)
        {
            if (TestArgs.Active)
            {
                // --pc-res=1280x1024 pretends the desktop is stretched; otherwise it is the screen's own size
                if (_fakeW == 0 && !ParseSize(TestArgs.Get("pc-res"), out _fakeW, out _fakeH)) { _fakeW = NativeW; _fakeH = NativeH; }
                width = _fakeW;
                height = _fakeH;
                return width > 0;
            }
            ScreenModes.Screen home = ScreenModes.Home(_screens);
            return ScreenModes.Desktop(home != null ? home.Device : null, out width, out height);
        }

        /// <summary>
        /// The whole PC follows a pick: Laptop res switches Windows to only the laptop screen (an HDMI dummy) at that size;
        /// any other pick switches back to only the home screen at that size. Never two screens at once. Windows takes a moment, so it runs off the UI thread; Changed is raised when done.
        /// Test runs only write a dry line.
        /// </summary>
        public void ApplyPc(ResChoice c)
        {
            if (c == null || PcBusy) return;
            // the dummy only when the home screen itself can't run the size (with DSR it can: the monitor stays on)
            // owner's rule: the real monitor is never switched off, so the HDMI dummy is never used by a pick
            bool laptop = false;
            int cw, ch;
            if (!laptop && !LaptopMode && ReadDesktop(out cw, out ch) && cw == c.Width && ch == c.Height) return;
            if (laptop && LaptopMode) return;
            Problem = null;
            if (TestArgs.Active)
            {
                if (laptop) { _fakeLaptop = true; Dry("game dry laptop-screen " + c.Width + "x" + c.Height + " only, home screen off"); }
                else
                {
                    int hz = GameRes.BestHz(_modes, c.Width, c.Height, NativeHz > 0 ? NativeHz + 1 : 0);
                    _fakeLaptop = false; _fakeW = c.Width; _fakeH = c.Height;
                    Dry("game dry pc-res " + c.Width + "x" + c.Height + (hz > 0 ? "@" + hz : ""));
                }
                Raise();
                return;
            }
            if (!laptop && !HomeHas(c.Width, c.Height))
            {
                Problem = "Your monitor can't run " + c.Size + " (NVIDIA DSR off?). Windows stays as it is.";
                Raise();
                return;
            }
            PcBusy = true;
            Raise();
            int w = c.Width, h = c.Height;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err;
                try { err = laptop ? ScreenModes.LaptopOn(w, h) : ScreenModes.HomeOnly(w, h); }
                catch (Exception ex) { err = "Could not change the screen: " + ex.Message; }
                _ui.BeginInvoke(new Action(() => { PcBusy = false; _screens = ScreenModes.Screens(); if (err != null) Problem = err; Raise(); }));
            });
        }

        private static void Dry(string line) { lock (DryLog) { if (DryLog.Count < 100) DryLog.Add(line); } }

        private static bool ParseSize(string v, out int w, out int h)
        {
            w = h = 0;
            if (string.IsNullOrEmpty(v)) return false;
            string[] p = v.ToLowerInvariant().Split('x');
            return p.Length == 2 && int.TryParse(p[0], out w) && int.TryParse(p[1], out h) && w > 0 && h > 0;
        }

        /// <summary>
        /// The owner picked a size. Written now when the game is closed (true), or kept until it closes (false).
        /// Picking what is already set (and nothing waits) does nothing.
        /// </summary>
        public bool Choose(ResChoice c)
        {
            if (c == null) return false;
            Problem = null;
            if (!TestArgs.Active && NativeW > 0 && !HomeHas(c.Width, c.Height))
            {
                Problem = "Your monitor can't run " + c.Size + " (NVIDIA DSR off?). Nothing was changed.";
                Raise();
                return false;
            }
            if (GameRunning)
            {
                Pending = c;
                _stableSince = DateTime.MinValue;
                _wait.Start();
                Raise();
                return false;
            }
            Pending = null;
            _wait.Stop();
            Write(c);
            ApplyPc(c);
            Raise();
            return true;
        }

        /// <summary>Forget a waiting pick.</summary>
        public void CancelPending()
        {
            if (Pending == null) return;
            Pending = null;
            _wait.Stop();
            Raise();
        }

        private void WaitTick()
        {
            if (Pending == null) { _wait.Stop(); return; }
            if (GameRunning) { _stableSince = DateTime.MinValue; return; }
            // closed: wait until Fortnite has finished writing its file (no change for 4 seconds)
            DateTime w = DateTime.MinValue;
            try { if (File.Exists(IniPath)) w = File.GetLastWriteTimeUtc(IniPath); } catch (Exception) { }
            if (_stableSince == DateTime.MinValue || w != _seenWrite) { _seenWrite = w; _stableSince = DateTime.UtcNow; return; }
            if ((DateTime.UtcNow - _stableSince).TotalSeconds < 4) return;
            ResChoice c = Pending;
            Pending = null;
            _wait.Stop();
            Write(c);
            ApplyPc(c);
            Raise();
        }

        private void Write(ResChoice c)
        {
            try
            {
                if (!File.Exists(IniPath)) { Problem = "Fortnite's settings file was not found. Start Fortnite once."; return; }
                byte[] raw = File.ReadAllBytes(IniPath);
                bool bom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
                string text = new UTF8Encoding(false).GetString(raw, bom ? 3 : 0, raw.Length - (bom ? 3 : 0));
                string next = GameRes.Apply(text, c.Width, c.Height);
                if (next == null) { Problem = "Fortnite's settings file looks different than expected. Nothing was changed."; return; }
                if (next == text) return;
                // keep the very first version once, so it can always go back to how it was
                Directory.CreateDirectory(_backupDir);
                string first = Path.Combine(_backupDir, "GameUserSettings.first.ini");
                if (!File.Exists(first)) File.WriteAllBytes(first, raw);
                byte[] body = new UTF8Encoding(false).GetBytes(next);
                byte[] outBytes = body;
                if (bom) { outBytes = new byte[body.Length + 3]; outBytes[0] = 0xEF; outBytes[1] = 0xBB; outBytes[2] = 0xBF; Buffer.BlockCopy(body, 0, outBytes, 3, body.Length); }
                string tmp = IniPath + ".ff-tmp";
                File.WriteAllBytes(tmp, outBytes);
                File.Copy(tmp, IniPath, true);
                File.Delete(tmp);
            }
            catch (Exception ex) { Problem = "Could not change Fortnite's settings: " + ex.Message; }
        }

        private string ReadText()
        {
            if (!File.Exists(IniPath)) return null;
            byte[] raw = File.ReadAllBytes(IniPath);
            bool bom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
            return new UTF8Encoding(false).GetString(raw, bom ? 3 : 0, raw.Length - (bom ? 3 : 0));
        }

        private void Raise() { Action a = Changed; if (a != null) a(); }

        public void Dispose() { _wait.Stop(); }
    }

    /// <summary>
    /// The screens Windows knows (each with its modes), the desktop's saved size, and changing which screen is the main
    /// one and at what size. Every change is tried first, so a size a screen cannot show is never set.
    /// </summary>
    internal static class ScreenModes
    {
        internal sealed class Screen
        {
            public string Device, MonitorId;
            public bool Active, Primary;
            public int MaxHz;
            public List<int[]> Modes = new List<int[]>();
            public bool Has(int w, int h) { foreach (int[] m in Modes) if (m[0] == w && m[1] == h) return true; return false; }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettingsW(string device, int mode, ref DEVMODE dm);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplayDevicesW(string device, int index, ref DISPLAY_DEVICE dd, int flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsExW(string device, ref DEVMODE dm, IntPtr hwnd, int flags, IntPtr param);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsExW(string device, IntPtr dm, IntPtr hwnd, int flags, IntPtr param);

        [DllImport("user32.dll")]
        private static extern int SetDisplayConfig(uint numPaths, IntPtr paths, uint numModes, IntPtr modes, uint flags);

        private const int EnumCurrentSettings = -1, EnumRegistrySettings = -2;
        private const int CdsUpdateRegistry = 1, CdsTest = 2, CdsSetPrimary = 0x10, CdsNoReset = 0x10000000;
        private const int DmPosition = 0x20, DmPelsWidth = 0x80000, DmPelsHeight = 0x100000, DmDisplayFrequency = 0x400000;
        private const int AttachedToDesktop = 1, PrimaryDevice = 4;
        private const uint SdcTopologyExtend = 4, SdcApply = 0x80;

        private static string _homeId;

        /// <summary>The HDMI dummy's size: a second screen that can run it while the monitor can't is the dummy.</summary>
        public const int DummyW = 2560, DummyH = 1600;

        private static DEVMODE New()
        {
            var dm = new DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            return dm;
        }

        /// <summary>Every screen with a monitor plugged in (on or off), with its modes {width, height, hz}.</summary>
        public static List<Screen> Screens()
        {
            var list = new List<Screen>();
            try
            {
                for (int i = 0; ; i++)
                {
                    var dd = new DISPLAY_DEVICE(); dd.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
                    if (!EnumDisplayDevicesW(null, i, ref dd, 0)) break;
                    // the monitor on this output: an output can list a switched-off plug too, so the active one wins
                    string monId = "";
                    for (int j = 0; j < 8; j++)
                    {
                        var mon = new DISPLAY_DEVICE(); mon.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
                        if (!EnumDisplayDevicesW(dd.DeviceName, j, ref mon, 0)) break;
                        if (monId == "" || (mon.StateFlags & 1) != 0) monId = mon.DeviceID ?? "";
                        if ((mon.StateFlags & 1) != 0) break;
                    }
                    var s = new Screen { Device = dd.DeviceName, MonitorId = monId, Active = (dd.StateFlags & AttachedToDesktop) != 0, Primary = (dd.StateFlags & PrimaryDevice) != 0 };
                    for (int m = 0; ; m++)
                    {
                        DEVMODE x = New();
                        if (!EnumDisplaySettingsW(dd.DeviceName, m, ref x)) break;
                        s.Modes.Add(new[] { x.dmPelsWidth, x.dmPelsHeight, x.dmDisplayFrequency });
                        if (x.dmDisplayFrequency > s.MaxHz) s.MaxHz = x.dmDisplayFrequency;
                    }
                    // a switched-off output may still list modes (Windows can't always tell which output the plug is on)
                    if (s.Modes.Count > 0) list.Add(s);
                }
            }
            catch (Exception) { }
            return list;
        }

        /// <summary>The real monitor: the screen with the highest refresh rate, on or off (a dummy plug runs at 60 Hz).</summary>
        public static Screen Home(List<Screen> screens)
        {
            if (screens == null || screens.Count == 0) return null;
            // the monitor seen as home before (it is off while the dummy runs alone)
            if (_homeId != null) foreach (Screen s in screens) if (s.MonitorId == _homeId) return s;
            // else: the switched-on screen with the highest refresh rate (switched-off outputs list made-up modes); else the fastest
            Screen best = null;
            foreach (Screen s in screens)
                if (s.Active && (best == null || s.MaxHz > best.MaxHz)) best = s;
            if (best == null) foreach (Screen s in screens) if (best == null || s.MaxHz > best.MaxHz || (s.MaxHz == best.MaxHz && s.Active && !best.Active)) best = s;
            if (best.Active && best.Primary && !string.IsNullOrEmpty(best.MonitorId)) _homeId = best.MonitorId;
            return best;
        }

        /// <summary>Another screen (on or off) that can run w x h when the home screen can't: the HDMI dummy. Null = none.</summary>
        public static Screen LaptopScreen(List<Screen> screens, Screen home, int w, int h)
        {
            if (screens == null || home == null || home.Has(w, h)) return null;
            Screen off = null;
            foreach (Screen s in screens)
                if (s.Device != home.Device && s.Has(w, h)) { if (s.Active) return s; if (off == null) off = s; }
            return off;
        }

        /// <summary>
        /// A monitor's own size from its EDID (the first detailed timing), read from the registry. The monitor id from
        /// Windows looks like MONITOR\SAM76E3\{...}\0001; the EDID sits under Enum\DISPLAY\SAM76E3\*\Device Parameters.
        /// </summary>
        public static bool EdidSize(string monitorId, out int w, out int h)
        {
            w = h = 0;
            try
            {
                if (string.IsNullOrEmpty(monitorId)) return false;
                string[] parts = monitorId.Split('\\');
                if (parts.Length < 2) return false;
                using (Microsoft.Win32.RegistryKey model = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\DISPLAY\" + parts[1]))
                {
                    if (model == null) return false;
                    foreach (string inst in model.GetSubKeyNames())
                        using (Microsoft.Win32.RegistryKey dp = model.OpenSubKey(inst + @"\Device Parameters"))
                        {
                            byte[] e = dp == null ? null : dp.GetValue("EDID") as byte[];
                            if (e == null || e.Length < 62) continue;
                            w = e[56] + ((e[58] >> 4) << 8);
                            h = e[59] + ((e[61] >> 4) << 8);
                            if (w > 0 && h > 0) return true;
                        }
                }
            }
            catch (Exception) { }
            w = h = 0;
            return false;
        }

        /// <summary>The desktop's saved size on this screen (null = the main one).</summary>
        public static bool Desktop(string device, out int width, out int height)
        {
            width = height = 0;
            try
            {
                DEVMODE dm = New();
                if (!EnumDisplaySettingsW(device, EnumRegistrySettings, ref dm)) return false;
                width = dm.dmPelsWidth;
                height = dm.dmPelsHeight;
                return width > 0 && height > 0;
            }
            catch (Exception) { return false; }
        }

        private static int BestHz(Screen s, int w, int h)
        {
            int best = 0;
            foreach (int[] m in s.Modes) if (m[0] == w && m[1] == h && m[2] > best) best = m[2];
            return best;
        }

        private static string Stage(Screen s, int w, int h, int x, int y, bool primary)
        {
            DEVMODE dm = New();
            EnumDisplaySettingsW(s.Device, EnumRegistrySettings, ref dm);
            dm.dmPelsWidth = w;
            dm.dmPelsHeight = h;
            dm.dmPositionX = x;
            dm.dmPositionY = y;
            dm.dmFields = DmPelsWidth | DmPelsHeight | DmPosition;
            int hz = BestHz(s, w, h);
            if (hz > 0) { dm.dmDisplayFrequency = hz; dm.dmFields |= DmDisplayFrequency; }
            int r = ChangeDisplaySettingsExW(s.Device, ref dm, IntPtr.Zero, CdsTest, IntPtr.Zero);
            if (r != 0) return "That screen can't run at " + w + " × " + h + ". Nothing was changed.";
            r = ChangeDisplaySettingsExW(s.Device, ref dm, IntPtr.Zero, CdsUpdateRegistry | CdsNoReset | (primary ? CdsSetPrimary : 0), IntPtr.Zero);
            return r == 0 ? null : "Windows refused " + w + " × " + h + " (" + r + ").";
        }

        private static void Detach(Screen s)
        {
            DEVMODE dm = New();
            dm.dmFields = DmPelsWidth | DmPelsHeight | DmPosition;
            ChangeDisplaySettingsExW(s.Device, ref dm, IntPtr.Zero, CdsUpdateRegistry | CdsNoReset, IntPtr.Zero);
        }

        private static string Commit()
        {
            int r = ChangeDisplaySettingsExW(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
            return r == 0 ? null : "Windows could not change the screens (" + r + ").";
        }

        /// <summary>
        /// The laptop screen (HDMI dummy) on as the ONLY screen at w x h; the home screen goes dark until the next pick.
        /// A dummy Windows had switched off is switched on first (Extend). Null = done, else what went wrong.
        /// </summary>
        public static string LaptopOn(int w, int h)
        {
            List<Screen> all = Screens();
            Screen home = Home(all), lap = LaptopScreen(all, home, w, h);
            if (home == null || lap == null) return "No second screen (HDMI dummy) that can run " + w + " × " + h + " was found.";
            if (!lap.Active)
            {
                SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SdcTopologyExtend | SdcApply);
                Thread.Sleep(1500);
                all = Screens(); home = Home(all); lap = LaptopScreen(all, home, w, h);
                if (home == null || lap == null || !lap.Active) return "Windows would not switch the second screen on.";
            }
            string err = Stage(lap, w, h, 0, 0, true);
            if (err != null) return err;
            Detach(home);
            return Commit();
        }

        /// <summary>
        /// The home screen as the only screen at w x h; a laptop screen that is on is switched off again.
        /// Null = done, else what went wrong.
        /// </summary>
        public static string HomeOnly(int w, int h)
        {
            List<Screen> all = Screens();
            Screen home = Home(all);
            if (home == null) return "Windows did not say which screen is the main one. Nothing was changed.";
            if (!home.Active)
            {
                SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SdcTopologyExtend | SdcApply);
                Thread.Sleep(1500);
                all = Screens(); home = Home(all);
                if (home == null || !home.Active) return "Windows would not switch the main screen back on.";
            }
            string err = Stage(home, w, h, 0, 0, true);
            if (err != null) return err;
            Screen lap = LaptopScreen(all, home, ScreenModes.DummyW, ScreenModes.DummyH);
            if (lap != null && lap.Active) Detach(lap);
            return Commit();
        }
    }
}
