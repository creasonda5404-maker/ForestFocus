using System;
using System.Collections.Generic;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ForestFocus.App
{
    internal sealed class ClipEntry
    {
        public string Text = "";
        public DateTime AtUtc;
    }

    /// <summary>
    /// The last few pieces of text you copied, so an earlier one can be used again. Kept in memory only (never
    /// written to disk, gone when Forest Focus closes), text only, and anything a password manager marks as private
    /// is left alone. It listens to Windows' own "the clipboard changed" message; nothing is polled. Texts you pin
    /// are the exception: they stay (see <see cref="Pins"/>). A test run never listens: its list comes from switches.
    /// </summary>
    internal sealed class ClipboardHistory : IDisposable
    {
        public const int Max = 20;
        private const int WM_CLIPBOARDUPDATE = 0x031D;
        private HwndSource _src;
        private bool _listening;
        private readonly DispatcherTimer _read;
        public readonly List<ClipEntry> Items = new List<ClipEntry>();
        public event Action Changed;

        /// <summary>Texts that must never be listed (a calendar's secret address). Asked for every copied text.</summary>
        public Func<string, bool> Private;

        /// <summary>The texts you pinned. They are listed on top and survive "Forget all" and a restart.</summary>
        public ForestFocus.Core.ClipPins Pins = new ForestFocus.Core.ClipPins();

        /// <summary>Called with the pins whenever they changed, to store them.</summary>
        public Action<ForestFocus.Core.ClipPins> KeepPins;

        /// <summary>Test runs only: the list is exactly what a switch asked for, and nothing more is added to it.</summary>
        public bool Fixed;

        private bool _testOn;

        [DllImport("user32.dll", SetLastError = true)] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        public ClipboardHistory()
        {
            // read a moment after the change: the app that copied is often still filling the clipboard in
            _read = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            _read.Tick += (s, e) => { _read.Stop(); Read(0); };
        }

        public bool Listening { get { return _listening; } }

        public void SetEnabled(bool on)
        {
            if (TestArgs.Active)
            {
                // the one place that decides about listening: a test run never looks at the real clipboard
                if (_testOn && !on) Clear();
                _testOn = on;
                return;
            }
            if (on == _listening) return;
            try
            {
                if (on)
                {
                    if (_src == null)
                    {
                        var p = new HwndSourceParameters("Forest Focus clipboard") { ParentWindow = new IntPtr(-3), WindowStyle = 0, Width = 0, Height = 0 }; // -3 = message-only window
                        _src = new HwndSource(p);
                        _src.AddHook(Hook);
                    }
                    _listening = AddClipboardFormatListener(_src.Handle);
                }
                else
                {
                    if (_src != null) RemoveClipboardFormatListener(_src.Handle);
                    _listening = false;
                    _read.Stop();
                    Clear();
                }
            }
            catch (Exception) { _listening = false; }
        }

        private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_CLIPBOARDUPDATE && _listening) { _read.Stop(); _read.Start(); }
            return IntPtr.Zero;
        }

        private void Read(int attempt)
        {
            if (!_listening) return;
            string text = null;
            try
            {
                IDataObject data = Clipboard.GetDataObject();
                if (data == null) return;
                // password managers and private windows ask clipboard tools to look away
                if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing")) return;
                if (data.GetDataPresent("CanIncludeInClipboardHistory"))
                {
                    var ms = data.GetData("CanIncludeInClipboardHistory") as MemoryStream;
                    if (ms == null || ms.Length < 4) return;
                    var four = new byte[4];
                    ms.Position = 0;
                    ms.Read(four, 0, 4);
                    if (BitConverter.ToInt32(four, 0) == 0) return;
                }
                if (data.GetDataPresent(DataFormats.UnicodeText)) text = data.GetData(DataFormats.UnicodeText) as string;
            }
            catch (COMException)
            {
                // another program has the clipboard open right now: look once more in a moment
                if (attempt < 2)
                {
                    var again = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                    again.Tick += (s, e) => { again.Stop(); Read(attempt + 1); };
                    again.Start();
                }
                return;
            }
            catch (Exception) { return; }
            Add(text);
        }

        /// <summary>Puts a piece of text at the top of the list (one that is already in it just moves up).</summary>
        public void Add(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || Fixed) return;
            Func<string, bool> secret = Private;
            if (secret != null)
            {
                bool skip = false;
                try { skip = secret(text); } catch (Exception) { }
                if (skip) return;
            }
            if (text.Length > 20000) text = text.Substring(0, 20000);
            Items.RemoveAll(x => x.Text == text);
            Items.Insert(0, new ClipEntry { Text = text, AtUtc = DateTime.UtcNow });
            if (Items.Count > Max) Items.RemoveRange(Max, Items.Count - Max);
            Raise();
        }

        public void Remove(ClipEntry e)
        {
            if (Items.Remove(e)) Raise();
        }

        /// <summary>Takes a text out of the list wherever it is, pins included (a secret that was copied before it could be told apart).</summary>
        public void Forget(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            string t = text.Trim();
            bool pin = Pins.Forget(text);
            if (pin) StorePins();
            if (Items.RemoveAll(x => x.Text != null && x.Text.Trim() == t) > 0 || pin) Raise();
        }

        /// <summary>Pins a text of the list (never one that must not be listed). The answer says why when it did not.</summary>
        public ForestFocus.Core.PinResult Pin(string text)
        {
            Func<string, bool> secret = Private;
            bool skip = false;
            try { skip = secret != null && secret(text); } catch (Exception) { }
            if (skip) return ForestFocus.Core.PinResult.Empty;
            ForestFocus.Core.PinResult r = Pins.Add(text);
            if (r == ForestFocus.Core.PinResult.Added) { StorePins(); Raise(); }
            return r;
        }

        /// <summary>Takes the pin off. The text goes back among the copied ones, on top, as if it had just been copied.</summary>
        public void Unpin(string text)
        {
            if (!Pins.Remove(text)) return;
            StorePins();
            Items.RemoveAll(x => x.Text == text);
            Items.Insert(0, new ClipEntry { Text = text, AtUtc = DateTime.UtcNow });
            if (Items.Count > Max) Items.RemoveRange(Max, Items.Count - Max);
            Raise();
        }

        private void StorePins()
        {
            Action<ForestFocus.Core.ClipPins> keep = KeepPins;
            if (keep != null) { try { keep(Pins); } catch (Exception) { } }
        }

        public void Clear()
        {
            if (Items.Count == 0) return;
            Items.Clear();
            Raise();
        }

        private void Raise()
        {
            Action h = Changed;
            if (h != null) { try { h(); } catch (Exception) { } }
        }

        public void Dispose()
        {
            try
            {
                _read.Stop();
                if (_src != null)
                {
                    if (_listening) RemoveClipboardFormatListener(_src.Handle);
                    _src.RemoveHook(Hook);
                    _src.Dispose();
                    _src = null;
                }
            }
            catch (Exception) { }
            _listening = false;
            Items.Clear();
        }
    }

    /// <summary>
    /// How busy the PC is: processor, memory, graphics card, network. Read with plain Windows calls (and the NVIDIA
    /// driver's own library for the graphics card); sampled only while the Tools tab is open.
    /// </summary>
    internal sealed class SysMon
    {
        public const int History = 48;
        public double Cpu = -1;                         // percent, -1 = not known yet
        public double MemUsedGb, MemTotalGb;
        public double Gpu = -1, GpuTemp = -1, VramUsedGb = -1, VramTotalGb = -1;
        public string GpuName = "";
        public double DownBps = -1, UpBps = -1;
        public readonly double[] CpuHistory = new double[History], GpuHistory = new double[History];

        [StructLayout(LayoutKind.Sequential)]
        private struct MemStatus
        {
            public uint Length, MemoryLoad;
            public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtended;
        }

        [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemStatus s);

        [StructLayout(LayoutKind.Sequential)] private struct NvUtil { public uint Gpu, Memory; }
        [StructLayout(LayoutKind.Sequential)] private struct NvMem { public ulong Total, Free, Used; }
        [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] private static extern int NvInit();
        [DllImport("nvml.dll", EntryPoint = "nvmlShutdown")] private static extern int NvShutdown();
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")] private static extern int NvHandle(uint index, out IntPtr device);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUtilizationRates")] private static extern int NvGetUtil(IntPtr device, out NvUtil u);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")] private static extern int NvGetTemp(IntPtr device, int sensor, out uint degrees);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryInfo")] private static extern int NvGetMem(IntPtr device, out NvMem m);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetName", CharSet = CharSet.Ansi)] private static extern int NvGetName(IntPtr device, StringBuilder name, uint length);

        private long _idle, _kernel, _user;
        private bool _haveCpu;
        private int _nv;                 // 0 = not tried, 1 = working, -1 = not available
        private IntPtr _nvDev;
        private long _rx = -1, _tx = -1;
        private string _nic;
        private DateTime _netUtc, _nicPickedUtc = DateTime.MinValue;

        public void Sample()
        {
            SampleCpu();
            SampleMemory();
            SampleGpu();
            SampleNetwork();
            Push(CpuHistory, Cpu);
            Push(GpuHistory, Gpu);
        }

        private static void Push(double[] h, double v)
        {
            Array.Copy(h, 1, h, 0, h.Length - 1);
            h[h.Length - 1] = v < 0 ? 0 : v;
        }

        private void SampleCpu()
        {
            try
            {
                long idle, kernel, user;
                if (!GetSystemTimes(out idle, out kernel, out user)) return;
                if (_haveCpu)
                {
                    long total = (kernel - _kernel) + (user - _user); // "kernel" already contains the idle time
                    long busy = total - (idle - _idle);
                    if (total > 0) Cpu = Math.Max(0, Math.Min(100, 100.0 * busy / total));
                }
                _idle = idle; _kernel = kernel; _user = user;
                _haveCpu = true;
            }
            catch (Exception) { }
        }

        private void SampleMemory()
        {
            try
            {
                var m = new MemStatus { Length = (uint)Marshal.SizeOf(typeof(MemStatus)) };
                if (!GlobalMemoryStatusEx(ref m)) return;
                const double Gb = 1024.0 * 1024 * 1024;
                MemTotalGb = m.TotalPhys / Gb;
                MemUsedGb = (m.TotalPhys - m.AvailPhys) / Gb;
            }
            catch (Exception) { }
        }

        private void SampleGpu()
        {
            if (_nv < 0) return;
            try
            {
                if (_nv == 0)
                {
                    if (NvInit() != 0 || NvHandle(0, out _nvDev) != 0) { _nv = -1; return; }
                    var name = new StringBuilder(96);
                    if (NvGetName(_nvDev, name, 96) == 0) GpuName = name.ToString().Replace("NVIDIA ", "").Replace("GeForce ", "");
                    _nv = 1;
                }
                NvUtil u;
                if (NvGetUtil(_nvDev, out u) == 0) Gpu = Math.Min(100, u.Gpu);
                uint deg;
                if (NvGetTemp(_nvDev, 0, out deg) == 0) GpuTemp = deg;
                NvMem mem;
                if (NvGetMem(_nvDev, out mem) == 0)
                {
                    const double Gb = 1024.0 * 1024 * 1024;
                    VramTotalGb = mem.Total / Gb;
                    VramUsedGb = mem.Used / Gb;
                }
            }
            catch (Exception) { _nv = -1; } // no NVIDIA card or driver library: the tile just says so
        }

        /// <summary>Speed of the busiest real network adapter (adding all of them up would count virtual ones twice).</summary>
        private void SampleNetwork()
        {
            try
            {
                DateTime now = DateTime.UtcNow;
                NetworkInterface pick = null;
                long bestTotal = -1;
                bool repick = _nic == null || (now - _nicPickedUtc).TotalSeconds > 20;
                foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up) continue;
                    if (n.NetworkInterfaceType == NetworkInterfaceType.Loopback || n.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    if (!repick) { if (n.Id == _nic) { pick = n; break; } continue; }
                    string d = (n.Description ?? "").ToLowerInvariant();
                    if (d.Contains("virtual") || d.Contains("hyper-v") || d.Contains("vmware") || d.Contains("loopback") || d.Contains("bluetooth") || d.Contains("tap-") || d.Contains("wintun") || d.Contains("wireguard")) continue;
                    IPInterfaceStatistics st = n.GetIPStatistics();
                    long total = st.BytesReceived + st.BytesSent;
                    if (total > bestTotal) { bestTotal = total; pick = n; }
                }
                if (pick == null) { _nic = null; DownBps = UpBps = -1; _rx = _tx = -1; return; }
                if (repick) _nicPickedUtc = now;
                IPInterfaceStatistics s = pick.GetIPStatistics();
                long rx = s.BytesReceived, tx = s.BytesSent;
                if (pick.Id == _nic && _rx >= 0)
                {
                    double secs = (now - _netUtc).TotalSeconds;
                    if (secs > 0.2 && rx >= _rx && tx >= _tx)
                    {
                        DownBps = (rx - _rx) / secs;
                        UpBps = (tx - _tx) / secs;
                    }
                }
                else { DownBps = UpBps = 0; }
                _nic = pick.Id; _rx = rx; _tx = tx; _netUtc = now;
            }
            catch (Exception) { DownBps = UpBps = -1; }
        }

        public void Dispose()
        {
            try { if (_nv == 1) NvShutdown(); } catch (Exception) { }
            _nv = -1;
        }

        public static string Speed(double bytesPerSecond)
        {
            if (bytesPerSecond < 0) return "–";
            double bits = bytesPerSecond;
            if (bits >= 1024 * 1024) return (bits / (1024 * 1024)).ToString(bits >= 10 * 1024 * 1024 ? "0" : "0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB/s";
            if (bits >= 1024) return (bits / 1024).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " KB/s";
            return "0 KB/s";
        }
    }

    /// <summary>A small filled line chart of recent values (0..100), drawn like the app's other charts: no bitmap effects.</summary>
    internal sealed class Spark : FrameworkElement
    {
        public double[] Values;
        public Brush Line = Brushes.LightGreen, Fill = Brushes.Transparent;

        protected override void OnRender(DrawingContext dc)
        {
            try
            {
                double w = ActualWidth, h = ActualHeight;
                if (Values == null || Values.Length < 2 || w <= 2 || h <= 2) return;
                int n = Values.Length;
                var line = new StreamGeometry();
                var area = new StreamGeometry();
                using (StreamGeometryContext l = line.Open())
                using (StreamGeometryContext a = area.Open())
                {
                    a.BeginFigure(new Point(0, h), true, true);
                    for (int i = 0; i < n; i++)
                    {
                        double v = Math.Max(0, Math.Min(100, Values[i]));
                        var p = new Point(w * i / (n - 1), 1 + (h - 2) * (1 - v / 100.0));
                        if (i == 0) l.BeginFigure(p, false, false); else l.LineTo(p, true, true);
                        a.LineTo(p, false, false);
                    }
                    a.LineTo(new Point(w, h), false, false);
                }
                line.Freeze();
                area.Freeze();
                dc.DrawGeometry(Fill, null, area);
                dc.DrawGeometry(null, new Pen(Line, 1.4) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, line);
            }
            catch (Exception) { }
        }
    }
}
