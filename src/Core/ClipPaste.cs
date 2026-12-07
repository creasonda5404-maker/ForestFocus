using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace ForestFocus.Core
{
    /// <summary>What a click on a copied text leads to.</summary>
    public enum PasteStep
    {
        CopyOnly,           // the text goes on the clipboard, nothing is typed
        Paste,              // clipboard, then Ctrl+V into the window in front
        GiveBackThenPaste,  // clipboard, the keyboard goes back to the window that had it, then Ctrl+V
    }

    /// <summary>Why a click only copies (or that it may paste).</summary>
    public enum PasteWhy { Ok, Asked, SettingOff, Game, FullScreen, KeyHeld, NoWindow, OwnWindow, Admin, AdminUnknown }

    /// <summary>Everything the decision looks at. Nothing else is read while deciding.</summary>
    public sealed class PasteFacts
    {
        public bool TestRun;        // a test run: nothing real may be touched
        public bool CopyAsked;      // Shift+click or the copy button
        public bool SettingOn;      // Settings > Click pastes
        public bool GameOpen;       // a game is in front or was a moment ago
        public bool Exclusive;      // an exclusive full screen program or a presentation
        public bool KeyHeld;        // Ctrl, Alt or a Windows key is down right now
        public long Front;          // the window in front (0 = none)
        public bool FrontIsOurs;    // it is a window of Forest Focus
        public long Before;         // the window that had the keyboard before one of our text boxes took it (0 = not known)
        public bool BeforeThere;    // that window still exists, can be seen and is not ours
        public int TargetAdmin;     // the window the keys would go to: 0 = an ordinary program, 1 = runs as administrator, -1 = could not be read
    }

    public sealed class PastePlan
    {
        public PasteStep Step;
        public PasteWhy Why;
        public long Target;         // the window the keys go to (0 when the click only copies)
        public bool Dry;            // a test run: say what would happen, touch nothing
    }

    /// <summary>
    /// "Paste or only copy?" as a plain function, so every case can be tested without a window, a clipboard or a
    /// key press. Made-up keys must never reach a game or a program that runs as administrator.
    /// </summary>
    public static class ClipPaste
    {
        public const int MediumLevel = 0x2000, HighLevel = 0x3000;

        /// <summary>The window a paste would go to, before the question of its rights is asked (0 = there is none).</summary>
        public static long Target(PasteFacts f)
        {
            if (f == null || f.Front == 0) return 0;
            if (!f.FrontIsOurs) return f.Front;
            return f.Before != 0 && f.BeforeThere && f.Before != f.Front ? f.Before : 0;
        }

        public static PastePlan Decide(PasteFacts f)
        {
            var plan = new PastePlan { Step = PasteStep.CopyOnly, Why = PasteWhy.NoWindow, Dry = f == null || f.TestRun };
            if (f == null) return plan;
            if (f.CopyAsked) plan.Why = PasteWhy.Asked;
            else if (!f.SettingOn) plan.Why = PasteWhy.SettingOff;
            else if (f.GameOpen) plan.Why = PasteWhy.Game;
            else if (f.Exclusive) plan.Why = PasteWhy.FullScreen;
            else if (f.KeyHeld) plan.Why = PasteWhy.KeyHeld;
            else if (f.Front == 0) plan.Why = PasteWhy.NoWindow;
            else if (Target(f) == 0) plan.Why = PasteWhy.OwnWindow;
            else if (f.TargetAdmin == 1) plan.Why = PasteWhy.Admin;
            else if (f.TargetAdmin != 0) plan.Why = PasteWhy.AdminUnknown;
            else
            {
                plan.Why = PasteWhy.Ok;
                plan.Target = Target(f);
                plan.Step = f.FrontIsOurs ? PasteStep.GiveBackThenPaste : PasteStep.Paste;
            }
            return plan;
        }

        /// <summary>
        /// Asked again right before the keys are sent, a moment after the keyboard was given back: only when the
        /// wanted window is really in front now, and nothing that forbids a paste has come up meanwhile.
        /// </summary>
        public static bool StillRight(PastePlan plan, long frontNow, bool gameOpen, bool exclusive, bool keyHeld)
        {
            if (plan == null || plan.Step == PasteStep.CopyOnly || plan.Target == 0) return false;
            return frontNow == plan.Target && !gameOpen && !exclusive && !keyHeld;
        }

        /// <summary>
        /// 1 = the program runs with more rights than an ordinary one (or than Forest Focus), 0 = it does not,
        /// -1 = one of the two levels could not be read (then nothing is pasted).
        /// </summary>
        public static int AdminState(int targetLevel, int ownLevel)
        {
            if (targetLevel < 0 || ownLevel < 0) return -1;
            return targetLevel >= HighLevel || targetLevel > ownLevel ? 1 : 0;
        }

        /// <summary>
        /// The facts a test run pretends (--clip-front=...). A test run never looks at the real windows, keys or
        /// programs: "app" (the default) an ordinary program in front, "game", "full" (a full screen program),
        /// "admin" (it runs as administrator), "unknown" (its rights cannot be read), "none" (no window in front),
        /// "key" (Ctrl, Alt or a Windows key is held). <paramref name="keyboardOurs"/>: one of our text boxes has the keyboard.
        /// </summary>
        public static PasteFacts Sample(string front, bool copyAsked, bool settingOn, bool keyboardOurs)
        {
            string k = (front ?? "").Trim().ToLowerInvariant();
            var f = new PasteFacts { TestRun = true, CopyAsked = copyAsked, SettingOn = settingOn, Front = k == "none" ? 0 : 1, FrontIsOurs = keyboardOurs, Before = 2, BeforeThere = true };
            f.GameOpen = k == "game";
            f.Exclusive = k == "full";
            f.KeyHeld = k == "key";
            f.TargetAdmin = k == "admin" ? 1 : (k == "unknown" ? -1 : 0);
            return f;
        }

        /// <summary>One line for the test log. It never holds the text itself, only its length.</summary>
        public static string Words(PastePlan plan, string text)
        {
            string n = (text ?? "").Length.ToString(CultureInfo.InvariantCulture) + " letters";
            if (plan == null || plan.Step == PasteStep.CopyOnly) return "copy " + n + " (" + (plan == null ? PasteWhy.NoWindow : plan.Why) + ")";
            return (plan.Step == PasteStep.Paste ? "paste " : "paste after giving the keyboard back ") + n;
        }
    }

    /// <summary>The four key events of one Ctrl+V, in the shape Windows' SendInput wants them.</summary>
    public static class ClipKeys
    {
        public const uint Keyboard = 1, KeyUp = 2;
        public const ushort Ctrl = 0x11, V = 0x56;

        [StructLayout(LayoutKind.Sequential)]
        public struct MouseInput { public int X, Y; public uint Data, Flags, Time; public IntPtr Extra; }

        [StructLayout(LayoutKind.Sequential)]
        public struct KeyInput { public ushort Key, Scan; public uint Flags, Time; public IntPtr Extra; }

        // Windows' INPUT holds one of several shapes in the same place. The mouse shape is the largest, so it is
        // declared too: without it the size would be wrong (40 bytes on 64-bit Windows) and SendInput would refuse.
        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)] public MouseInput Mouse;
            [FieldOffset(0)] public KeyInput Key;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Input { public uint Type; public InputUnion U; }

        public static int InputSize { get { return Marshal.SizeOf(typeof(Input)); } }

        /// <summary>Ctrl down, V down, V up, Ctrl up.</summary>
        public static Input[] CtrlV()
        {
            return new[] { Key(Ctrl, false), Key(V, false), Key(V, true), Key(Ctrl, true) };
        }

        /// <summary>Lets both keys go again (used when Windows took only a part of the four events).</summary>
        public static Input[] Release()
        {
            return new[] { Key(V, true), Key(Ctrl, true) };
        }

        private static Input Key(ushort key, bool up)
        {
            var i = new Input { Type = Keyboard };
            i.U.Key.Key = key;
            i.U.Key.Flags = up ? KeyUp : 0;
            return i;
        }
    }

    /// <summary>
    /// The only way a text of the clipboard tools reaches the real clipboard, the keyboard or another window. In a
    /// test run (and for a plan made in one) none of the real hands is called: one line is logged instead.
    /// </summary>
    public sealed class ClipHands
    {
        private readonly bool _dry;
        private readonly Func<string, bool> _write;
        private readonly Func<string> _read;
        private readonly Func<long, bool> _front;
        private readonly Func<int> _keys;
        private readonly Action<string> _log;

        /// <summary>What a test run finds "on the clipboard" (--clipboard=TEXT).</summary>
        public string TestText = "";

        public ClipHands(bool dry, Func<string, bool> write, Func<string> read, Func<long, bool> front, Func<int> keys, Action<string> log)
        {
            _dry = dry;
            _write = write;
            _read = read;
            _front = front;
            _keys = keys;
            _log = log;
        }

        public bool Dry { get { return _dry; } }

        /// <summary>The one guard: true = this is a test run, the line was logged and nothing real may follow.</summary>
        private bool Held(bool planDry, string line)
        {
            if (!_dry && !planDry) return false;
            if (_log != null) _log("clip dry " + line);
            return true;
        }

        /// <summary>Puts a text on the clipboard.</summary>
        public bool Copy(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (Held(false, "copy " + text.Length.ToString(CultureInfo.InvariantCulture) + " letters")) return true;
            return _write(text);
        }

        /// <summary>The text on the clipboard ("" when there is none).</summary>
        public string Read()
        {
            if (Held(false, "read")) return TestText ?? "";
            return _read() ?? "";
        }

        /// <summary>
        /// Carries out the first half of a plan: the clipboard, and then the keys or the hand-over of the keyboard.
        /// Returns the step that was really taken: CopyOnly (also when the keys could not be sent), Paste (the keys
        /// are out), GiveBackThenPaste (wait, then call <see cref="Finish"/>).
        /// </summary>
        public PasteStep Start(PastePlan plan, string text)
        {
            if (plan == null || string.IsNullOrEmpty(text)) return PasteStep.CopyOnly;
            if (Held(plan.Dry, ClipPaste.Words(plan, text))) return plan.Step == PasteStep.CopyOnly ? PasteStep.CopyOnly : PasteStep.Paste;
            if (!_write(text) || plan.Step == PasteStep.CopyOnly) return PasteStep.CopyOnly;
            if (plan.Step == PasteStep.Paste) return _keys() == 4 ? PasteStep.Paste : PasteStep.CopyOnly;
            return _front(plan.Target) ? PasteStep.GiveBackThenPaste : PasteStep.CopyOnly;
        }

        /// <summary>The second half after the keyboard was given back: sends the keys. True = they are out.</summary>
        public bool Finish(PastePlan plan)
        {
            if (plan == null || plan.Step != PasteStep.GiveBackThenPaste) return false;
            if (Held(plan.Dry, "keys")) return true;
            return _keys() == 4;
        }
    }
}
