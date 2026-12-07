using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>Display enumeration and read-only desktop probes (no hooks, no injection, nothing modified).</summary>
    internal static class Displays
    {
        private delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, ref Native.RECT r, IntPtr data);
        [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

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
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string device, uint devNum, ref DISPLAY_DEVICE dd, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        private const uint EDD_GET_DEVICE_INTERFACE_NAME = 1;
        private const int DISPLAY_DEVICE_ACTIVE = 1;

        /// <summary>All active logical displays (mirrored outputs collapse into one), physical pixels, per-monitor DPI.</summary>
        public static List<DisplayInfo> Enumerate()
        {
            var raw = new List<DisplayInfo>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr hdc, ref Native.RECT r, IntPtr d) =>
            {
                Native.MONITORINFOEX mi = Native.MonitorInfo(h);
                raw.Add(new DisplayInfo
                {
                    Name = mi.szDevice,
                    Key = StableKey(mi.szDevice),
                    Bounds = new PxRect(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom),
                    Work = new PxRect(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right, mi.rcWork.Bottom),
                    Scale = Native.ScaleOf(h),
                    Primary = (mi.dwFlags & 1) != 0,
                });
                return true;
            }, IntPtr.Zero);
            return IslandLayout.Normalize(raw);
        }

        /// <summary>Monitor device-interface path (stable for the same monitor on the same port); falls back to \\.\DISPLAYn.</summary>
        private static string StableKey(string adapterDevice)
        {
            try
            {
                var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE)) };
                for (uint i = 0; EnumDisplayDevices(adapterDevice, i, ref dd, EDD_GET_DEVICE_INTERFACE_NAME); i++)
                {
                    if ((dd.StateFlags & DISPLAY_DEVICE_ACTIVE) != 0 && !string.IsNullOrEmpty(dd.DeviceID)) return dd.DeviceID;
                    dd.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));
                }
            }
            catch { }
            return adapterDevice;
        }

        // ------------------------------------------------------------------ HeyClicky (read-only)

        /// <summary>
        /// Locates HeyClicky's visible island: finds its notch window (read-only window query), then analyses a small
        /// screenshot strip at the top of it for the dark capsule. Our own windows are masked out of the strip.
        /// Returns null when HeyClicky is not running or the island can't be identified unambiguously.
        /// </summary>
        public static PxRect? FindHeyClickyIsland(IList<PxRect> ownWindows, out PxRect notchWindow, out string how)
        {
            notchWindow = new PxRect();
            how = "HeyClicky not running";
            Native.RECT n;
            if (!Native.TryFindHeyClickyNotch(out n)) return null;
            notchWindow = new PxRect(n.Left, n.Top, n.Right, n.Bottom);
            if (notchWindow.IsEmpty) { how = "notch window has no size"; return null; }
            IntPtr mon = Native.MonitorAt((n.Left + n.Right) / 2, Math.Max(n.Top, 0) + 2);
            Native.MONITORINFOEX mi = Native.MonitorInfo(mon);
            double s = Native.ScaleOf(mon);
            int top = Math.Max(n.Top, mi.rcMonitor.Top);
            int h = Math.Min((int)(70 * s), n.Bottom - top);
            int w = notchWindow.W;
            if (h < 8 || w < 32) { how = "notch window too small"; return null; }
            try
            {
                using (var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp)) g.CopyFromScreen(n.Left, top, 0, 0, new Size(w, h));
                    var lum = new byte[w * h];
                    BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                    try
                    {
                        var row = new byte[bd.Stride];
                        for (int y = 0; y < h; y++)
                        {
                            Marshal.Copy(IntPtr.Add(bd.Scan0, y * bd.Stride), row, 0, bd.Stride);
                            for (int x = 0; x < w; x++)
                            {
                                int b = row[x * 3], gg = row[x * 3 + 1], r = row[x * 3 + 2];
                                lum[y * w + x] = (byte)((r * 299 + gg * 587 + b * 114) / 1000);
                            }
                        }
                    }
                    finally { bmp.UnlockBits(bd); }
                    // mask our own (also dark) pills so they can never be mistaken for HeyClicky
                    foreach (PxRect o in ownWindows)
                    {
                        for (int y = Math.Max(0, o.T - top); y < Math.Min(h, o.B - top); y++)
                            for (int x = Math.Max(0, o.L - n.Left); x < Math.Min(w, o.R - n.Left); x++)
                                lum[y * w + x] = 255;
                    }
                    PxRect f;
                    if (IslandLayout.FindDarkCapsule(lum, w, h, out f))
                    {
                        how = "detected from screen pixels";
                        return new PxRect(f.L + n.Left, f.T + top, f.R + n.Left, f.B + top);
                    }
                    how = "island not identifiable (dark background or expanded)";
                }
            }
            catch (Exception ex) { how = "capture failed: " + ex.GetType().Name; }
            return null;
        }

        // ------------------------------------------------------------------ fullscreen apps, per display

        /// <summary>
        /// The display (if any) on which the foreground window covers the whole monitor - a fullscreen game or video.
        /// Desktop/shell windows and our own/HeyClicky windows are ignored.
        /// </summary>
        public static string FullscreenDisplayName(int ownPid)
        {
            string process;
            int pid;
            return FullscreenDisplayName(ownPid, out process, out pid);
        }

        /// <summary>The same, and also which program the fullscreen window belongs to (its name without ".exe", and its process id).</summary>
        private static uint _fsPid;      // the program that last filled a display, and its name (asked once)
        private static string _fsName;

        public static string FullscreenDisplayName(int ownPid, out string process, out int processId)
        {
            process = null;
            processId = 0;
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return null;
                uint pid;
                GetWindowThreadProcessId(fg, out pid);
                if (pid == ownPid) return null;
                var cls = new StringBuilder(64);
                GetClassName(fg, cls, 64);
                string c = cls.ToString();
                if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" || c == "Windows.UI.Core.CoreWindow") return null;
                Native.RECT r;
                if (!Native.GetWindowRect(fg, out r)) return null;
                IntPtr mon = MonitorFromWindow(fg, 2);
                Native.MONITORINFOEX mi = Native.MonitorInfo(mon);
                bool covers = r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top && r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
                if (!covers) return null;
                // A merely maximized window on a display with an auto-hide taskbar also covers the monitor: not fullscreen.
                bool autoHideTaskbar = mi.rcWork.Left == mi.rcMonitor.Left && mi.rcWork.Top == mi.rcMonitor.Top && mi.rcWork.Right == mi.rcMonitor.Right && mi.rcWork.Bottom == mi.rcMonitor.Bottom;
                bool maximized = (Native.GetWindowLong(fg, -16) & 0x01000000) != 0;
                if (autoHideTaskbar && maximized) return null;
                // Only now ask which program it is, and only once per program: the answer comes from a list of every
                // process, which is not worth making every two seconds while a game runs. (No handle to the program is
                // opened, so a game's anti-cheat sees nothing.)
                string name;
                if (pid == _fsPid) name = _fsName;
                else
                {
                    name = null;
                    try { using (Process p = Process.GetProcessById((int)pid)) name = p.ProcessName; }
                    catch { }
                    _fsPid = pid;
                    _fsName = name;
                }
                if (name != null && (name.StartsWith("HeyClicky", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Clicky", StringComparison.OrdinalIgnoreCase))) return null;
                process = name;
                processId = (int)pid;
                return mi.szDevice;
            }
            catch { return null; }
        }
    }
}
