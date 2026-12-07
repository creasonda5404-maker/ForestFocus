using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// The few Windows calls behind "a click pastes": which window is in front, whose it is, whether it runs as
    /// administrator, whether a modifier key is down, the hand-over of the keyboard and the one Ctrl+V. Nothing here
    /// is called in a test run: every caller goes through <see cref="ClipHands"/>, whose single guard logs instead.
    /// </summary>
    internal static class ClipWin
    {
        [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, ClipKeys.Input[] inputs, int size);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int needed);
        [DllImport("advapi32.dll")] private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
        [DllImport("advapi32.dll")] private static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);

        private const uint QueryLimited = 0x1000, TokenQuery = 0x0008;
        private const int TokenIntegrityLevel = 25;
        private static readonly uint OwnPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        private static int _ownLevel = int.MinValue;

        public static long Front() { return GetForegroundWindow().ToInt64(); }

        /// <summary>True when the window belongs to Forest Focus itself.</summary>
        public static bool Ours(long hwnd)
        {
            if (hwnd == 0) return false;
            uint pid;
            GetWindowThreadProcessId(new IntPtr(hwnd), out pid);
            return pid == OwnPid;
        }

        /// <summary>The window still exists, can be seen, is not folded into the taskbar and is not ours.</summary>
        public static bool Usable(long hwnd)
        {
            if (hwnd == 0) return false;
            var h = new IntPtr(hwnd);
            return IsWindow(h) && IsWindowVisible(h) && !IsIconic(h) && !Ours(hwnd);
        }

        /// <summary>Shift, Ctrl, Alt or a Windows key is down right now (then nothing is typed for the owner).</summary>
        public static bool KeyHeld()
        {
            foreach (int vk in new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C })
                if ((GetAsyncKeyState(vk) & 0x8000) != 0) return true;
            return false;
        }

        public static bool ShiftDown() { return (GetAsyncKeyState(0x10) & 0x8000) != 0; }

        /// <summary>
        /// Asked fresh right before a paste, because the app's own game and full screen checks look only every two
        /// seconds: an exclusive full screen or a presentation, or a window in front that fills its display and is
        /// not a known non-game (a browser, a video player). True = no keys.
        /// </summary>
        public static bool FrontFull()
        {
            int state = Native.NotificationState();
            if (state == 3 || state == 4) return true;
            string process;
            int pid;
            string display = Displays.FullscreenDisplayName((int)OwnPid, out process, out pid);
            return display != null && (process == null || GameWatch.IsGame(false, true, process));
        }

        /// <summary>1 = the window's program runs as administrator (or with more rights than ours), 0 = it does not, -1 = unknown.</summary>
        public static int AdminState(long hwnd)
        {
            if (hwnd == 0) return -1;
            uint pid;
            GetWindowThreadProcessId(new IntPtr(hwnd), out pid);
            if (pid == 0) return -1;
            if (_ownLevel == int.MinValue) _ownLevel = Level(GetCurrentProcess()); // a pseudo handle: nothing to close
            IntPtr p = OpenProcess(QueryLimited, false, pid); // the least access there is; never more
            if (p == IntPtr.Zero) return -1;
            int level;
            try { level = Level(p); }
            finally { CloseHandle(p); }
            return ClipPaste.AdminState(level, _ownLevel);
        }

        /// <summary>The mandatory integrity level of a process (0x2000 = an ordinary program, 0x3000 = administrator); -1 = unknown.</summary>
        private static int Level(IntPtr process)
        {
            IntPtr token;
            if (!OpenProcessToken(process, TokenQuery, out token)) return -1;
            IntPtr buf = IntPtr.Zero;
            try
            {
                int need;
                GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out need);
                if (need <= 0 || need > 4096) return -1;
                buf = Marshal.AllocHGlobal(need);
                if (!GetTokenInformation(token, TokenIntegrityLevel, buf, need, out need)) return -1;
                IntPtr sid = Marshal.ReadIntPtr(buf); // TOKEN_MANDATORY_LABEL.Label.Sid
                int count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                if (count < 1) return -1;
                return Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)(count - 1)));
            }
            catch (Exception) { return -1; }
            finally
            {
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                CloseHandle(token);
            }
        }

        /// <summary>Gives the keyboard back to the window that had it before one of our text boxes took it.</summary>
        public static bool GiveBack(long hwnd) { return Usable(hwnd) && SetForegroundWindow(new IntPtr(hwnd)); }

        /// <summary>One Ctrl+V (four key events) for the window in front. Returns how many events Windows took.</summary>
        public static int SendCtrlV()
        {
            ClipKeys.Input[] keys = ClipKeys.CtrlV();
            uint n = SendInput((uint)keys.Length, keys, ClipKeys.InputSize);
            if (n > 0 && n < keys.Length)
            {
                ClipKeys.Input[] up = ClipKeys.Release(); // never leave Ctrl or V pressed
                SendInput((uint)up.Length, up, ClipKeys.InputSize);
            }
            return (int)n;
        }

        /// <summary>Puts text on the clipboard without waiting for other clipboard watchers.</summary>
        public static bool Write(string text)
        {
            for (int i = 0; i < 3; i++)
            {
                try { Clipboard.SetDataObject(text, false); return true; }
                catch (Exception) { System.Threading.Thread.Sleep(15); }
            }
            return false;
        }

        public static string Read()
        {
            try { return Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
            catch (Exception) { return ""; }
        }
    }

    /// <summary>
    /// The pinned texts on disk: protected by Windows for the signed-in user (DPAPI), never readable as plain text,
    /// written beside the old file first and swapped in.
    /// </summary>
    internal static class ClipPinStore
    {
        private static readonly byte[] Entropy = Encoding.ASCII.GetBytes("Forest Focus pins 1");

        public static ClipPins Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return new ClipPins();
                return ClipPins.Unpack(ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser));
            }
            catch (CryptographicException)
            {
                // another account's or a damaged file: put aside, never overwritten
                try { File.Copy(path, path + ".damaged", true); } catch (Exception) { }
                return new ClipPins();
            }
            catch (Exception) { return new ClipPins(); }
        }

        public static void Save(string path, ClipPins pins)
        {
            byte[] bytes = ProtectedData.Protect(pins.Pack(), Entropy, DataProtectionScope.CurrentUser);
            string tmp = path + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
    }

    /// <summary>Wires the clipboard tools into the app: the hands, the pins, and in test runs the sample lists.</summary>
    internal static class ClipSetup
    {
        /// <summary>What the clipboard tools would have done in a test run ("clip dry ..."), for snapshots.txt.</summary>
        public static readonly List<string> DryLog = new List<string>();

        public static ClipHands Start(Controller c)
        {
            var hands = new ClipHands(TestArgs.Active, ClipWin.Write, ClipWin.Read, ClipWin.GiveBack, ClipWin.SendCtrlV,
                line => { lock (DryLog) { if (DryLog.Count < 200) DryLog.Add(line); } });
            hands.TestText = TestArgs.Get("clipboard") ?? "";
            string pinPath = Path.Combine(c.DataDir, "pins.dat");
            c.Clip.Pins = ClipPinStore.Load(pinPath);
            if (TestArgs.Active) Samples(c);
            c.Clip.KeepPins = pins => ClipPinStore.Save(pinPath, pins);
            return hands;
        }

        // ------------------------------------------------------------ test runs only: sample lists

        private static readonly string[] SampleTexts =
        {
            "git commit -m \"tidy the forest\"",
            "https://open.spotify.com/playlist/37i9dQZF1DX8NTLI2TtZa6",
            "Remember to drink water before the next ranked game",
            "Chapter 4 summary due Friday at 9",
            "https://en.wikipedia.org/wiki/Photosynthesis",
            "(a + b)^2 = a^2 + 2ab + b^2",
            "Meet at the library, second floor",
            "python -m pip list",
            "Thanks, see you tomorrow",
            "https://www.khanacademy.org/math/algebra",
            "Room 214",
            "E = mc^2",
            "Bring the charger",
            "ssh study-pc",
            "https://docs.python.org/3/tutorial/",
            "Lab report: introduction, method, results",
            "Ask about the exam date",
            "Bus 12 leaves at 7:40",
            "Read pages 40 to 62",
            "Water the plants",
        };

        private static readonly string[] SamplePins = { "Wi-Fi: Library-Guest", "https://classroom.example/c/biology-7b", "Student number 2024-118 640" };

        private static string Long()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < 12; i++) sb.Append("A very long copied paragraph from an essay draft, with more words than fit on two lines of the list. ");
            return sb.ToString();
        }

        /// <summary>--clip-demo=N (0..20 copied texts, "long" = very long ones) and --clip-pins=N (0..30 pins).</summary>
        private static void Samples(Controller c)
        {
            string demo = TestArgs.Get("clip-demo"), pins = TestArgs.Get("clip-pins");
            int n;
            if (pins != null && int.TryParse(pins, out n))
            {
                c.Clip.Pins = new ClipPins();
                for (int i = 0; i < Math.Min(n, ClipPins.Max); i++)
                    c.Clip.Pins.Add(i < SamplePins.Length ? SamplePins[i] : "Pinned note " + (i + 1));
            }
            if (demo == null) return;
            var texts = new List<string>();
            if (demo == "long") { texts.Add(Long()); texts.Add("Short one"); texts.Add(new string('x', 600)); }
            else if (int.TryParse(demo, out n)) for (int i = 0; i < Math.Min(n, SampleTexts.Length); i++) texts.Add(SampleTexts[i]);
            DateTime now = DateTime.UtcNow;
            for (int i = texts.Count - 1; i >= 0; i--) c.Clip.Add(texts[i]);
            for (int i = 0; i < c.Clip.Items.Count; i++) c.Clip.Items[i].AtUtc = now.AddMinutes(-i * i * 3);
            c.Clip.Fixed = true; // the list stays exactly as asked: the scene adds no samples of its own
        }

        /// <summary>--notes-demo=N: N named notes with sample text (test runs only).</summary>
        public static void Notes(Notebook book)
        {
            string demo = TestArgs.Get("notes-demo");
            int n;
            if (demo == null || !int.TryParse(demo, out n) || n < 1) return;
            string[] names = { "Notes", "Biology", "Essay ideas", "Shopping", "Math", "Physics lab", "Games to try", "History", "Reading list", "Spanish", "Gift ideas", "Workouts" };
            var b = new Notebook();
            b.Pages[0].Text = "Things to try this week\n- 3 focus sessions before lunch\n- stretch at every eye break\n- new playlist for late study";
            for (int i = 1; i < Math.Min(n, Notebook.MaxPages); i++)
            {
                b.Add();
                b.Rename(i, names[i]);
                b.Pages[i].Text = names[i] + "\n- first point\n- second point";
            }
            b.Open = 0;
            b.OldTaken = true;
            book.Pages = b.Pages;
            book.Open = 0;
            book.OldTaken = true;
        }
    }
}
