using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// "Desktop when tabbed out": Forza Horizon leaves a black full-screen window behind while you are in another
    /// program, so the wallpaper, the desktop icons and the widgets stay hidden. When another program has been in
    /// front for a moment, this makes that one window see-through and click-through and folds the game away (as
    /// Win+D would); when the game is in front again, the window gets its old look back.
    /// Only the windows listed in <see cref="GameBackdrop.Known"/> are touched. No handle to the game's process is
    /// opened (its name comes from the list of programs), nothing is hooked or injected. A game that runs as
    /// administrator refuses the change: that is tried once per game start, then left alone.
    /// A test run never looks at or changes another program's windows.
    /// </summary>
    internal sealed class GameBackdropService : IDisposable
    {
        public static readonly List<string> DryLog = new List<string>();

        private readonly Controller _c;
        private readonly bool _dry;
        private readonly uint _ownPid = (uint)Process.GetCurrentProcess().Id;
        private readonly GameBackdrop _plan = new GameBackdrop();
        private DateTime _lastUtc = DateTime.MinValue;

        private IntPtr _shade;        // the game's black backdrop window (Zero = none seen)
        private uint _gamePid;
        private long _oldEx;           // its own extended style before the clear
        private bool _hadAlpha;        // it was see-through in part already: these are its own values
        private uint _oldKey, _oldFlags;
        private byte _oldAlpha;

        private uint _namePid;         // the last program whose name was asked (asked once per program)
        private string _name;

        public GameBackdropService(Controller c)
        {
            _c = c;
            _dry = c.Offscreen || TestArgs.Active;
            if (_dry) Log("backdrop dry: a test run never looks at or changes another program's windows");
        }

        public static void Log(string line)
        {
            if (!TestArgs.Active) return;
            lock (DryLog) { if (DryLog.Count < 400) DryLog.Add(line); }
        }

        /// <summary>Called on every tick of the app's timer; looks about twice a second, and only when the switch is on.</summary>
        public void Tick(DateTime utc)
        {
            if (_dry) return;
            if (utc >= _lastUtc && (utc - _lastUtc).TotalMilliseconds < 450) return;
            _lastUtc = utc;
            try { Step(utc); }
            catch (Exception) { }
        }

        private void Step(DateTime utc)
        {
            bool enabled = _c.Settings.GameDesktop;
            if (!enabled && !_plan.Cleared) { _shade = IntPtr.Zero; return; } // off: not one look at other windows

            uint pid;
            IntPtr shade = FindShade(out pid);
            if (shade != _shade)
            {
                if (_plan.Cleared && _shade != IntPtr.Zero && IsWindow(_shade)) Restore(); // a different window now: give the old one back
                _plan.Reset();
                _shade = shade;
                _gamePid = pid;
            }

            BackdropFront front = BackdropFront.Nothing;
            if (shade != IntPtr.Zero) front = Front(shade);
            switch (_plan.Next(enabled, shade != IntPtr.Zero, front, utc))
            {
                case BackdropStep.Clear:
                    if (!Clear()) _plan.ClearFailed();
                    break;
                case BackdropStep.Restore:
                    Restore();
                    break;
            }
        }

        private IntPtr FindShade(out uint pid)
        {
            pid = 0;
            foreach (string[] k in GameBackdrop.Known)
            {
                IntPtr h = FindWindow(k[0], null);
                if (h == IntPtr.Zero) continue;
                uint p;
                GetWindowThreadProcessId(h, out p);
                if (p == 0) continue;
                if (h == _shade && p == _gamePid) { pid = p; return h; } // already checked
                if (!GameBackdrop.IsKnown(k[0], NameOf(p))) continue;
                pid = p;
                return h;
            }
            return IntPtr.Zero;
        }

        private BackdropFront Front(IntPtr shade)
        {
            IntPtr fg = Native.GetForegroundWindowSafe();
            if (fg == IntPtr.Zero) return BackdropFront.Nothing;
            uint pid;
            GetWindowThreadProcessId(fg, out pid);
            if (pid == 0) return BackdropFront.Nothing;
            if (pid == _gamePid) return BackdropFront.Game;
            if (pid == _ownPid) return BackdropFront.Neutral;
            var cls = new StringBuilder(96);
            GetClassName(fg, cls, cls.Capacity);
            string c = cls.ToString();
            long ex = GetWindowLongPtr(fg, GWL_EXSTYLE).ToInt64();
            // The desktop spans every display: there the pointer's display counts.
            IntPtr fgMon;
            if (c == "Progman" || c == "WorkerW") { Native.POINT pt; fgMon = Native.GetCursorPos(out pt) ? Native.MonitorFromPoint(pt, 2) : IntPtr.Zero; }
            else fgMon = MonitorFromWindow(fg, 2);
            bool same = fgMon == IntPtr.Zero || fgMon == MonitorFromWindow(shade, 2);
            return GameBackdrop.Classify(pid, _gamePid, _ownPid, NameOf(pid), c, ex, same);
        }

        private string NameOf(uint pid)
        {
            if (pid == _namePid) return _name;
            string name = null;
            try { using (Process p = Process.GetProcessById((int)pid)) name = p.ProcessName; } // from the list of programs: no handle
            catch (Exception) { }
            _namePid = pid;
            _name = name;
            return name;
        }

        /// <summary>See-through and click-through, then the game folds away. False = Windows said no (nothing changed).</summary>
        private bool Clear()
        {
            IntPtr h = _shade;
            if (h == IntPtr.Zero || !IsWindow(h)) return false;
            long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            _hadAlpha = (ex & WS_EX_LAYERED) != 0 && GetLayeredWindowAttributes(h, out _oldKey, out _oldAlpha, out _oldFlags);
            _oldEx = ex;
            SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr(ex | WS_EX_LAYERED | WS_EX_TRANSPARENT));
            long now = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            if ((now & WS_EX_LAYERED) == 0 || (now & WS_EX_TRANSPARENT) == 0) return false; // refused (administrator game)
            if (!SetLayeredWindowAttributes(h, 0, 0, LWA_ALPHA))
            {
                SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr(ex));
                return false;
            }
            IntPtr game = MainWindowOf(_gamePid, h);
            if (game != IntPtr.Zero && !IsIconic(game)) PostMessage(game, WM_SYSCOMMAND, new IntPtr(SC_MINIMIZE), IntPtr.Zero);
            return true;
        }

        /// <summary>The backdrop gets its own look back (the game is not touched: it came back by itself).</summary>
        private void Restore()
        {
            IntPtr h = _shade;
            if (h == IntPtr.Zero || !IsWindow(h)) return;
            if (_hadAlpha) SetLayeredWindowAttributes(h, _oldKey, _oldAlpha, _oldFlags);
            else SetLayeredWindowAttributes(h, 0, 255, LWA_ALPHA);
            SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr(_oldEx));
        }

        /// <summary>The game's own big window: a visible top-level window of the same program that is not the backdrop.</summary>
        private static IntPtr MainWindowOf(uint pid, IntPtr shade)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, l) =>
            {
                if (h == shade || !IsWindowVisible(h)) return true;
                uint p;
                GetWindowThreadProcessId(h, out p);
                if (p != pid) return true;
                if ((GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() & 0x80) != 0) return true; // a tool window
                found = h;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        public void Dispose()
        {
            if (_dry) return;
            try { if (_plan.Cleared && _shade != IntPtr.Zero && IsWindow(_shade)) Restore(); }
            catch (Exception) { }
        }

        private const int GWL_EXSTYLE = -20;
        private const long WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20;
        private const uint LWA_ALPHA = 0x2, WM_SYSCOMMAND = 0x112;
        private const int SC_MINIMIZE = 0xF020;

        private delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
        [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc p, IntPtr l);
    }
}
