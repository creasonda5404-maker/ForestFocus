using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// The Game tab's crosshair: a tiny click-through window in the middle of the screen, shaped exactly like the
    /// crosshair. In a colour it is painted that colour (with an optional black outline). Inverted, it holds a Windows
    /// magnifier control (Magnification API, the one Windows Magnifier uses) at 1x with a colour-invert matrix, so
    /// every pixel is the opposite of what the game draws behind it; it is refreshed at the monitor's own rate on a
    /// thread of its own. It never touches the game: no hooks, no injection, no reading of the game's memory, nothing
    /// saved, and it is not hidden from screen capture.
    /// </summary>
    internal sealed class CrosshairService : IDisposable
    {
        private readonly Func<AppSettings> _settings;
        private readonly DispatcherTimer _watch;
        private readonly Thread _thread;
        private readonly AutoResetEvent _ready = new AutoResetEvent(false);
        private readonly object _lock = new object();
        private IntPtr _host, _mag;
        private volatile bool _quit;
        // wanted state, handed from the UI thread to the overlay thread
        private CrosshairSpec _wantSpec;
        private bool _wantShow;
        private int _wantCx, _wantCy, _wantHz;
        private DateTime _previewUntil = DateTime.MinValue;
        private int _fgPid = -1;
        private string _fgName = "";
        private string _applied = "";
        public string State { get; private set; }

        public CrosshairService(Dispatcher ui, Func<AppSettings> settings)
        {
            _settings = settings;
            State = "off";
            if (TestArgs.Active) { _watch = null; return; }   // test runs never put anything on the real screen
            _thread = new Thread(Run) { IsBackground = true, Name = "Crosshair" };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            _ready.WaitOne(3000);
            _watch = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(250) };
            _watch.Tick += (s, e) => Update();
            _watch.Start();
        }

        /// <summary>Shows the crosshair for a few seconds (while it is being changed in the Game tab).</summary>
        public void Preview()
        {
            _previewUntil = DateTime.UtcNow.AddSeconds(4);
            Update();
        }

        /// <summary>Decides whether it shows, where, and how; tells the overlay thread when anything changed.</summary>
        public void Update()
        {
            if (_host == IntPtr.Zero) return;
            AppSettings s = _settings();
            IntPtr fg = GetForegroundWindow();
            bool preview = DateTime.UtcNow < _previewUntil;
            bool show = preview || (s.CrosshairOn && Wanted(s.CrosshairWhen, fg));
            // centre of the screen the game is on (or the main screen)
            IntPtr mon = show && !preview && fg != IntPtr.Zero ? MonitorFromWindow(fg, 2) : MonitorFromPoint(new POINT(), 1);
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
            int cx = 960, cy = 540, hz = 60;
            if (GetMonitorInfo(mon, ref mi))
            {
                cx = (mi.rcMonitor.Left + mi.rcMonitor.Right) / 2;
                cy = (mi.rcMonitor.Top + mi.rcMonitor.Bottom) / 2;
                var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
                if (EnumDisplaySettingsW(mi.szDevice, -1, ref dm) && dm.dmDisplayFrequency > 1) hz = dm.dmDisplayFrequency;
            }
            CrosshairSpec spec = s.CrosshairSpec();
            string key = show + "|" + cx + "|" + cy + "|" + hz + "|" + spec.Key();
            bool changed = key != _applied;
            lock (_lock) { _wantSpec = spec; _wantShow = show; _wantCx = cx; _wantCy = cy; _wantHz = hz; }
            _applied = key;
            // every change, and once a second anyway (it stays the top window above a game that took that place)
            if (changed || DateTime.UtcNow.Millisecond < 250) PostMessage(_host, WM_APPLY, IntPtr.Zero, IntPtr.Zero);
            State = show ? (spec.Color == Crosshair.Invert ? "inverted" : spec.Color) + " " + spec.Style + " at " + cx + "," + cy + " " + hz + "Hz" : "hidden";
        }

        private bool Wanted(string when, IntPtr fg)
        {
            when = Crosshair.CleanWhen(when);
            if (when == Crosshair.WhenAlways) return true;
            if (fg == IntPtr.Zero) return false;
            if (when == Crosshair.WhenFortnite) return ProcessName(fg) == "FortniteClient-Win64-Shipping";
            // any fullscreen window that is not the desktop and not Forest Focus itself
            RECT r;
            if (!GetWindowRect(fg, out r)) return false;
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
            if (!GetMonitorInfo(MonitorFromWindow(fg, 2), ref mi)) return false;
            bool full = r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top && r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
            if (!full) return false;
            string n = ProcessName(fg);
            return n != "explorer" && n != "ForestFocus" && n != "TopLeaf" && n.Length > 0;
        }

        /// <summary>The foreground program's name (looked up only when the foreground program changes).</summary>
        private string ProcessName(IntPtr h)
        {
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if ((int)pid == _fgPid) return _fgName;
            _fgPid = (int)pid;
            try { using (Process p = Process.GetProcessById((int)pid)) _fgName = p.ProcessName; }
            catch (Exception) { _fgName = ""; }
            return _fgName;
        }

        public void Dispose()
        {
            if (_watch != null) _watch.Stop();
            _quit = true;
            if (_host != IntPtr.Zero) PostMessage(_host, WM_APPLY, IntPtr.Zero, IntPtr.Zero);
            if (_thread != null) _thread.Join(1500);
        }

        // ------------------------------------------------------------------ the overlay thread

        private WndProc _proc;
        private IntPtr _timer;
        private bool _shown, _inverted;
        private RECT _src;
        private int[] _px;      // 0xAARRGGBB per pixel of the window, for painting
        private int _side;

        private void Run()
        {
            try
            {
                bool mag = false;
                try { mag = MagInitialize(); } catch (Exception) { mag = false; }
                IntPtr inst = GetModuleHandle(null);
                _proc = WindowProc;
                var wc = new WNDCLASSEX { cbSize = Marshal.SizeOf(typeof(WNDCLASSEX)), lpfnWndProc = _proc, hInstance = inst, lpszClassName = "ForestFocusCrosshair" };
                RegisterClassEx(ref wc);
                _host = CreateWindowEx(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
                    "ForestFocusCrosshair", "Forest Focus|crosshair", WS_POPUP, -32000, -32000, 1, 1, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
                if (mag && _host != IntPtr.Zero)
                {
                    _mag = CreateWindowEx(0, "Magnifier", "ForestFocusCrosshairLens", WS_CHILD, 0, 0, 1, 1, _host, IntPtr.Zero, inst, IntPtr.Zero);
                    if (_mag != IntPtr.Zero)
                    {
                        var t = new MAGTRANSFORM { v = new float[9] };
                        t.v[0] = 1; t.v[4] = 1; t.v[8] = 1;
                        MagSetWindowTransform(_mag, ref t);
                        var e = new MAGCOLOREFFECT { v = new float[25] };
                        e.v[0] = -1; e.v[6] = -1; e.v[12] = -1; e.v[18] = 1;
                        e.v[20] = 1; e.v[21] = 1; e.v[22] = 1; e.v[24] = 1;
                        MagSetColorEffect(_mag, ref e);
                        MagSetWindowFilterList(_mag, 0 /* exclude */, 1, new[] { _host });
                    }
                }
                _timer = CreateWaitableTimerExW(IntPtr.Zero, null, 0x2 /* high resolution */, 0x1F0003);
                if (_timer == IntPtr.Zero) _timer = CreateWaitableTimerExW(IntPtr.Zero, null, 0, 0x1F0003);
            }
            finally { _ready.Set(); }
            if (_host == IntPtr.Zero) return;

            var handles = new[] { _timer };
            MSG msg;
            while (!_quit)
            {
                uint r = MsgWaitForMultipleObjectsEx(_timer == IntPtr.Zero ? 0u : 1u, handles, 1000, 0x04FF /* QS_ALLINPUT */, 0x4 /* input available */);
                if (r == 0 && _shown && _inverted) { MagSetWindowSource(_mag, _src); InvalidateRect(_mag, IntPtr.Zero, false); }
                while (PeekMessage(out msg, IntPtr.Zero, 0, 0, 1))
                {
                    if (msg.message == WM_APPLY && msg.hwnd == _host) Apply();
                    else { TranslateMessage(ref msg); DispatchMessage(ref msg); }
                }
            }
            if (_timer != IntPtr.Zero) { CancelWaitableTimer(_timer); CloseHandle(_timer); }
            DestroyWindow(_host);
        }

        private void Apply()
        {
            if (_quit) { ShowWindow(_host, 0); return; }
            CrosshairSpec spec; bool show; int cx, cy, hz;
            lock (_lock) { spec = _wantSpec; show = _wantShow; cx = _wantCx; cy = _wantCy; hz = _wantHz; }
            if (spec == null || !show)
            {
                if (_shown) { ShowWindow(_host, 0); _shown = false; }
                if (_timer != IntPtr.Zero) CancelWaitableTimer(_timer);
                return;
            }
            int half;
            int[] mask = Crosshair.Mask(spec, out half);
            int n = 2 * half + 1;
            bool invert = spec.Color == Crosshair.Invert && _mag != IntPtr.Zero;
            uint rgb = invert ? 0 : Crosshair.Rgb(spec.Color);
            if (spec.Color == Crosshair.Invert && _mag == IntPtr.Zero) rgb = 0xFFFFFF;   // no magnifier: plain white
            _px = new int[n * n];
            for (int i = 0; i < mask.Length; i++)
                _px[i] = mask[i] == 1 ? unchecked((int)(0xFF000000 | rgb)) : unchecked((int)0xFF000000);
            _side = n;
            int x = cx - half, y = cy - half;
            _src = new RECT { Left = x, Top = y, Right = x + n, Bottom = y + n };
            SetWindowPos(_host, HWND_TOPMOST, x, y, n, n, SWP_NOACTIVATE);
            SetLayeredWindowAttributes(_host, 0, (byte)Math.Round(255 * Math.Max(20, Math.Min(100, spec.Opacity)) / 100.0), 2);
            SetWindowRgn(_host, Region(Crosshair.Runs(mask, n, true, true)), true);
            _inverted = invert;
            if (_mag != IntPtr.Zero)
            {
                if (invert)
                {
                    SetWindowPos(_mag, IntPtr.Zero, 0, 0, n, n, SWP_NOACTIVATE | SWP_NOZORDER);
                    SetWindowRgn(_mag, Region(Crosshair.Runs(mask, n, true, false)), true);   // the outline stays painted black
                    ShowWindow(_mag, 4);
                    MagSetWindowSource(_mag, _src);
                }
                else ShowWindow(_mag, 0);
            }
            InvalidateRect(_host, IntPtr.Zero, false);
            if (!_shown) { ShowWindow(_host, 4 /* SW_SHOWNOACTIVATE */); _shown = true; }
            if (_timer != IntPtr.Zero)
            {
                if (invert)
                {
                    int period = Math.Max(3, 1000 / Math.Max(30, hz));   // about once per screen refresh
                    long due = -10000L * period;
                    SetWaitableTimer(_timer, ref due, period, IntPtr.Zero, IntPtr.Zero, false);
                }
                else CancelWaitableTimer(_timer);
            }
        }

        private IntPtr WindowProc(IntPtr h, uint m, IntPtr w, IntPtr l)
        {
            if (m == WM_NCHITTEST) return new IntPtr(-1);   // HTTRANSPARENT: clicks go to the game
            if (m == WM_ERASEBKGND) return new IntPtr(1);
            if (m == WM_PAINT && h == _host)
            {
                var ps = new PAINTSTRUCT();
                IntPtr dc = BeginPaint(h, out ps);
                int[] px = _px;
                int n = _side;
                if (px != null && n > 0)
                {
                    var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = n, biHeight = -n, biPlanes = 1, biBitCount = 32 };
                    SetDIBitsToDevice(dc, 0, 0, (uint)n, (uint)n, 0, 0, 0, (uint)n, px, ref bi, 0);
                }
                EndPaint(h, ref ps);
                return IntPtr.Zero;
            }
            return DefWindowProc(h, m, w, l);
        }

        private static IntPtr Region(List<int[]> runs)
        {
            int n = runs.Count;
            if (n == 0) return CreateRectRgn(0, 0, 0, 0);
            int size = 32 + n * 16;
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                int l = int.MaxValue, t = int.MaxValue, r = int.MinValue, b = int.MinValue;
                for (int i = 0; i < n; i++)
                {
                    int[] q = runs[i];
                    int off = 32 + i * 16;
                    Marshal.WriteInt32(buf, off, q[1]); Marshal.WriteInt32(buf, off + 4, q[0]);
                    Marshal.WriteInt32(buf, off + 8, q[2]); Marshal.WriteInt32(buf, off + 12, q[0] + 1);
                    l = Math.Min(l, q[1]); t = Math.Min(t, q[0]); r = Math.Max(r, q[2]); b = Math.Max(b, q[0] + 1);
                }
                Marshal.WriteInt32(buf, 0, 32); Marshal.WriteInt32(buf, 4, 1); Marshal.WriteInt32(buf, 8, n); Marshal.WriteInt32(buf, 12, n * 16);
                Marshal.WriteInt32(buf, 16, l); Marshal.WriteInt32(buf, 20, t); Marshal.WriteInt32(buf, 24, r); Marshal.WriteInt32(buf, 28, b);
                IntPtr rgn = ExtCreateRegion(IntPtr.Zero, size, buf);
                return rgn != IntPtr.Zero ? rgn : CreateRectRgn(0, 0, 0, 0);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        // ------------------------------------------------------------------ Win32

        private const uint WM_APPLY = 0x8000 + 0x43, WM_NCHITTEST = 0x84, WM_PAINT = 0xF, WM_ERASEBKGND = 0x14;
        private const int WS_POPUP = unchecked((int)0x80000000), WS_CHILD = 0x40000000;
        private const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOPMOST = 0x8, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
        private const uint SWP_NOACTIVATE = 0x10, SWP_NOZORDER = 0x4;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        private delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; }
        [StructLayout(LayoutKind.Sequential)]
        private struct PAINTSTRUCT
        {
            public IntPtr hdc; public bool fErase; public RECT rcPaint; public bool fRestore, fIncUpdate;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] rgbReserved;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEX
        {
            public int cbSize; public uint style; public WndProc lpfnWndProc; public int cbClsExtra, cbWndExtra;
            public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string lpszMenuName, lpszClassName; public IntPtr hIconSm;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEX
        {
            public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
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
        [StructLayout(LayoutKind.Sequential)] private struct MAGTRANSFORM { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 9)] public float[] v; }
        [StructLayout(LayoutKind.Sequential)] private struct MAGCOLOREFFECT { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 25)] public float[] v; }

        [DllImport("Magnification.dll")] private static extern bool MagInitialize();
        [DllImport("Magnification.dll")] private static extern bool MagSetWindowSource(IntPtr h, RECT r);
        [DllImport("Magnification.dll")] private static extern bool MagSetWindowTransform(IntPtr h, ref MAGTRANSFORM t);
        [DllImport("Magnification.dll")] private static extern bool MagSetColorEffect(IntPtr h, ref MAGCOLOREFFECT e);
        [DllImport("Magnification.dll")] private static extern bool MagSetWindowFilterList(IntPtr h, int mode, int count, IntPtr[] list);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, int flags);
        [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
        [DllImport("user32.dll")] private static extern bool InvalidateRect(IntPtr h, IntPtr r, bool erase);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG m);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("user32.dll")] private static extern uint MsgWaitForMultipleObjectsEx(uint count, IntPtr[] handles, uint ms, uint wake, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr h, out PAINTSTRUCT ps);
        [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr h, ref PAINTSTRUCT ps);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFOEX mi);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettingsW(string device, int mode, ref DEVMODE dm);
        [DllImport("gdi32.dll")] private static extern int SetDIBitsToDevice(IntPtr dc, int x, int y, uint w, uint h, int sx, int sy, uint start, uint lines, int[] bits, ref BITMAPINFOHEADER bi, uint usage);
        [DllImport("gdi32.dll")] private static extern IntPtr ExtCreateRegion(IntPtr xform, int count, IntPtr data);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWaitableTimerExW(IntPtr attr, string name, uint flags, uint access);
        [DllImport("kernel32.dll")] private static extern bool SetWaitableTimer(IntPtr t, ref long due, int periodMs, IntPtr fn, IntPtr arg, bool resume);
        [DllImport("kernel32.dll")] private static extern bool CancelWaitableTimer(IntPtr t);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    }
}
