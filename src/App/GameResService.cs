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
        /// The screen the game runs on (the main one): Default (its own size, even while the desktop is stretched) and
        /// the stretched sizes it can show at its full refresh rate.
        /// </summary>
        public List<ResChoice> Choices()
        {
            _modes = ScreenModes.All();
            int w, h, hz;
            if (!GameRes.PickNative(_modes, out w, out h, out hz))
            {
                // no list from Windows: the desktop's size is the best guess (a test run without one: 1080p)
                hz = 0;
                if (!ScreenModes.Desktop(out w, out h) && TestArgs.Active) { w = 1920; h = 1080; }
            }
            NativeW = w;
            NativeH = h;
            NativeHz = hz;
            return GameRes.Choices(w, h, hz > 0 ? GameRes.SizesAt(_modes, hz) : null);
        }

        /// <summary>The size the Windows desktop runs at (its saved setting, not a game's fullscreen mode of the moment).</summary>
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
            return ScreenModes.Desktop(out width, out height);
        }

        /// <summary>True when the desktop runs at a size other than the screen's own ("Stretch the whole PC" is on).</summary>
        public bool PcStretched
        {
            get
            {
                int w, h;
                return NativeW > 0 && ReadDesktop(out w, out h) && (w != NativeW || h != NativeH);
            }
        }

        /// <summary>
        /// Run the whole PC at this size (the screen's own size turns the stretch off). Windows takes a moment to change
        /// the screen, so it runs off the UI thread; Changed is raised when it is done. Test runs only write a dry line.
        /// </summary>
        public void SetPc(int width, int height)
        {
            if (PcBusy || width <= 0 || height <= 0) return;
            int cw, ch;
            if (ReadDesktop(out cw, out ch) && cw == width && ch == height) return;
            Problem = null;
            int hz = GameRes.BestHz(_modes, width, height, NativeHz > 0 ? NativeHz + 1 : 0);
            string what = width + "x" + height + (hz > 0 ? "@" + hz : "");
            if (TestArgs.Active)
            {
                _fakeW = width;
                _fakeH = height;
                lock (DryLog) { if (DryLog.Count < 100) DryLog.Add("game dry pc-res " + what); }
                Raise();
                return;
            }
            PcBusy = true;
            Raise();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err;
                try { err = ScreenModes.Set(width, height, hz); }
                catch (Exception ex) { err = "Could not change the screen: " + ex.Message; }
                _ui.BeginInvoke(new Action(() => { PcBusy = false; if (err != null) Problem = err; Raise(); }));
            });
        }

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

    /// <summary>The main screen's modes (Windows' own list), the desktop's saved size, and changing that size.</summary>
    internal static class ScreenModes
    {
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

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettingsW(string device, int mode, ref DEVMODE dm);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsExW(string device, ref DEVMODE dm, IntPtr hwnd, int flags, IntPtr param);

        private const int EnumCurrentSettings = -1, EnumRegistrySettings = -2;
        private const int CdsUpdateRegistry = 1, CdsTest = 2;
        private const int DmPelsWidth = 0x80000, DmPelsHeight = 0x100000, DmDisplayFrequency = 0x400000;

        private static DEVMODE New()
        {
            var dm = new DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            return dm;
        }

        /// <summary>Every mode of the main screen: {width, height, hz}.</summary>
        public static List<int[]> All()
        {
            var list = new List<int[]>();
            try
            {
                for (int i = 0; ; i++)
                {
                    DEVMODE m = New();
                    if (!EnumDisplaySettingsW(null, i, ref m)) break;
                    list.Add(new[] { m.dmPelsWidth, m.dmPelsHeight, m.dmDisplayFrequency });
                }
            }
            catch (Exception) { }
            return list;
        }

        /// <summary>The desktop's saved size (not a game's fullscreen size of the moment).</summary>
        public static bool Desktop(out int width, out int height)
        {
            width = height = 0;
            try
            {
                DEVMODE dm = New();
                if (!EnumDisplaySettingsW(null, EnumRegistrySettings, ref dm)) return false;
                width = dm.dmPelsWidth;
                height = dm.dmPelsHeight;
                return width > 0 && height > 0;
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// Run the main screen's desktop at this size (and refresh rate, 0 = Windows picks), saved so it stays after a
        /// restart. Tried first, so a size the screen cannot show is never set. Null = done, else what went wrong.
        /// </summary>
        public static string Set(int width, int height, int hz)
        {
            DEVMODE dm = New();
            if (!EnumDisplaySettingsW(null, EnumCurrentSettings, ref dm)) return "Windows did not say what the screen runs at. Nothing was changed.";
            dm.dmPelsWidth = width;
            dm.dmPelsHeight = height;
            dm.dmFields = DmPelsWidth | DmPelsHeight;
            if (hz > 0) { dm.dmDisplayFrequency = hz; dm.dmFields |= DmDisplayFrequency; }
            int r = ChangeDisplaySettingsExW(null, ref dm, IntPtr.Zero, CdsTest, IntPtr.Zero);
            if (r != 0) return "This screen can't run at " + width + " × " + height + ". Nothing was changed.";
            r = ChangeDisplaySettingsExW(null, ref dm, IntPtr.Zero, CdsUpdateRegistry, IntPtr.Zero);
            if (r == 1) return "Windows will use " + width + " × " + height + " after a restart.";
            if (r != 0) return "Windows refused " + width + " × " + height + " (" + r + ").";
            return null;
        }
    }
}
