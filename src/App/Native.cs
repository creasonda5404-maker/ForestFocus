using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ForestFocus.App
{
    /// <summary>Read-only / own-window Win32 helpers. Nothing here hooks, injects into, or modifies other processes.</summary>
    internal static class Native
    {
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public const int WS_EX_APPWINDOW = 0x00040000;

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        public const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFOEX mi);
        [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO lii);
        [DllImport("kernel32.dll")] public static extern uint GetTickCount();
        [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr hMon, int type, out uint dpiX, out uint dpiY);
        [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")] private static extern IntPtr GetForegroundWindowRaw();
        public static IntPtr GetForegroundWindowSafe() { try { return GetForegroundWindowRaw(); } catch (Exception) { return IntPtr.Zero; } }
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint flags);

        /// <summary>The window at the top of a window's parent / owner chain (3 = GA_ROOTOWNER); read-only.</summary>
        public static IntPtr RootOwner(IntPtr h)
        {
            try { return h == IntPtr.Zero ? IntPtr.Zero : GetAncestor(h, 3); } catch (Exception) { return IntPtr.Zero; }
        }

        public static IntPtr RootOwnerAt(POINT p)
        {
            try { return RootOwner(WindowFromPoint(p)); } catch (Exception) { return IntPtr.Zero; }
        }

        /// <summary>Left or right mouse button currently down (only the two mouse buttons are ever queried).</summary>
        public static bool MouseButtonDown()
        {
            return (GetAsyncKeyState(1) & 0x8000) != 0 || (GetAsyncKeyState(2) & 0x8000) != 0;
        }

        private delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);

        public const uint MONITOR_DEFAULTTONEAREST = 2;

        public static IntPtr MonitorAt(int x, int y)
        {
            var p = new POINT { X = x, Y = y };
            return MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST);
        }

        public static MONITORINFOEX MonitorInfo(IntPtr hMon)
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
            GetMonitorInfo(hMon, ref mi);
            return mi;
        }

        /// <summary>DPI scale (1.0 = 96 dpi) of a monitor.</summary>
        public static double ScaleOf(IntPtr hMon)
        {
            try
            {
                uint dx, dy;
                if (GetDpiForMonitor(hMon, 0, out dx, out dy) == 0 && dx > 0) return dx / 96.0;
            }
            catch { }
            return 1.0;
        }

        /// <summary>Milliseconds since the last keyboard/mouse input anywhere in the session (no input content is read).</summary>
        public static uint IdleMilliseconds()
        {
            var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) };
            if (!GetLastInputInfo(ref lii)) return 0;
            return unchecked(GetTickCount() - lii.dwTime);
        }

        /// <summary>
        /// True while Windows reports a fullscreen app, a Direct3D fullscreen game, presentation mode,
        /// or quiet time - i.e. moments when reminders should stay out of the way.
        /// </summary>
        /// <summary>Raw SHQueryUserNotificationState value (0 on failure).</summary>
        public static int NotificationState()
        {
            try { int s; return SHQueryUserNotificationState(out s) == 0 ? s : 0; } catch { return 0; }
        }

        public static bool UserIsBusy(out bool quietTimeOnly)
        {
            quietTimeOnly = false;
            try
            {
                int s;
                if (SHQueryUserNotificationState(out s) != 0) return false;
                // 2 = QUNS_BUSY (fullscreen), 3 = QUNS_RUNNING_D3D_FULL_SCREEN, 4 = QUNS_PRESENTATION_MODE, 6 = QUNS_QUIET_TIME
                if (s == 6) { quietTimeOnly = true; return true; }
                return s == 2 || s == 3 || s == 4;
            }
            catch { return false; }
        }

        /// <summary>
        /// Finds the on-screen rectangle (physical pixels) of HeyClicky's notch window, read-only, so our pill can be
        /// placed beside it without covering it. Returns false if HeyClicky is not running.
        /// </summary>
        public static bool TryFindHeyClickyNotch(out RECT rect)
        {
            IntPtr h;
            return TryFindHeyClickyNotch(out rect, out h);
        }

        public static bool TryFindHeyClickyNotch(out RECT rect, out IntPtr hwnd)
        {
            rect = new RECT();
            hwnd = IntPtr.Zero;
            var pids = new HashSet<uint>();
            try
            {
                foreach (Process p in Process.GetProcessesByName("HeyClicky"))
                {
                    pids.Add((uint)p.Id);
                    p.Dispose();
                }
            }
            catch { }
            if (pids.Count == 0) return false;
            RECT found = new RECT();
            IntPtr foundH = IntPtr.Zero;
            bool ok = false;
            EnumWindows((h, l) =>
            {
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (!pids.Contains(pid) || !IsWindowVisible(h)) return true;
                var sb = new StringBuilder(128);
                GetWindowText(h, sb, 128);
                if (sb.ToString().IndexOf("Notch", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    RECT r;
                    if (GetWindowRect(h, out r)) { found = r; foundH = h; ok = true; return false; }
                }
                return true;
            }, IntPtr.Zero);
            rect = found;
            hwnd = foundH;
            return ok;
        }
    }
}
