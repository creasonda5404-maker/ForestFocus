using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ForestFocus.Core
{
    /// <summary>What one key press in the recorder means.</summary>
    public enum KeyStep { Waiting, Cancel, Clear, Refused, Taken }

    /// <summary>
    /// A keyboard shortcut as one number: the modifier keys (Windows' own bits: Alt 1, Ctrl 2, Shift 4, Windows 8)
    /// in the high half and the key's virtual-key code in the low half. 0 = none. Pure: no window, no keyboard.
    /// </summary>
    public static class KeyCombo
    {
        public const int Alt = 1, Ctrl = 2, Shift = 4, Win = 8;

        public const int VkBack = 0x08, VkTab = 0x09, VkEnter = 0x0D, VkPause = 0x13, VkEsc = 0x1B, VkSpace = 0x20,
            VkPageUp = 0x21, VkPageDown = 0x22, VkEnd = 0x23, VkHome = 0x24, VkLeft = 0x25, VkUp = 0x26, VkRight = 0x27, VkDown = 0x28,
            VkPrint = 0x2C, VkInsert = 0x2D, VkDelete = 0x2E, VkF1 = 0x70, VkF4 = 0x73, VkF12 = 0x7B, VkF24 = 0x87;

        // the refusal lines (one plain line under the field)
        public const string NeedModifier = "Add Ctrl, Alt or Shift.";
        public const string ShiftOnlyF = "Shift alone works only with F1 to F24. Add Ctrl or Alt.";
        public const string NoWinKey = "The Windows key cannot be used here.";
        public const string BadKey = "This key cannot be used. Try a letter, a digit or F1 to F24.";
        public const string WindowsKeys = "Windows needs these keys.";
        public const string F12Kept = "Windows keeps F12 for itself.";
        public const string FlowKeys = "Alt + Space opens Flow Launcher.";
        public const string VoiceKeys = "Ctrl + Space is your voice typing key.";
        public const string RightAlt = "The right Alt key types letters on some keyboards. Use the left Alt.";
        public const string Taken = "Another program already uses these keys.";

        /// <summary>The letters that every program uses with Ctrl alone (copy, paste, undo, save ...).</summary>
        private const string Everyday = "CVXZYASFPNTW";

        public static int Make(int mods, int vk) { return vk <= 0 || vk > 0xFF ? 0 : ((mods & 0xF) << 16) | vk; }
        public static int Mods(int code) { return (code >> 16) & 0xF; }
        public static int Vk(int code) { return code & 0xFF; }

        public static bool IsModifierKey(int vk)
        {
            return vk == 0x10 || vk == 0x11 || vk == 0x12 || (vk >= 0xA0 && vk <= 0xA5) || vk == 0x5B || vk == 0x5C;
        }

        /// <summary>A letter, a digit, F1 to F24, Home, End, Insert, Page Up, Page Down, an arrow or Pause.</summary>
        public static bool IsOfferedKey(int vk)
        {
            return (vk >= 0x41 && vk <= 0x5A) || (vk >= 0x30 && vk <= 0x39) || (vk >= VkF1 && vk <= VkF24)
                || vk == VkHome || vk == VkEnd || vk == VkInsert || vk == VkPageUp || vk == VkPageDown
                || (vk >= VkLeft && vk <= VkDown) || vk == VkPause;
        }

        private static bool IsF(int vk) { return vk >= VkF1 && vk <= VkF24; }

        /// <summary>Null when the combination may be used; otherwise the plain reason why not.</summary>
        public static string Refusal(int code)
        {
            int m = Mods(code), vk = Vk(code);
            if (vk == 0) return BadKey;
            if (vk == VkSpace && m == Alt) return FlowKeys;
            if (vk == VkSpace && m == Ctrl) return VoiceKeys;
            if ((vk == VkTab && (m & Alt) != 0) || (vk == VkF4 && m == Alt) || (vk == VkEsc && (m == Alt || m == Ctrl || m == (Ctrl | Shift)))
                || (vk == VkDelete && m == (Ctrl | Alt)) || vk == VkPrint) return WindowsKeys;
            if ((m & Win) != 0) return NoWinKey;
            if (m == 0) return NeedModifier;
            if (!IsOfferedKey(vk)) return BadKey;
            if (vk == VkF12) return F12Kept;
            if (m == Shift && !IsF(vk)) return ShiftOnlyF;
            if (m == Ctrl && vk >= 0x41 && vk <= 0x5A && Everyday.IndexOf((char)vk) >= 0) return "Every program uses Ctrl + " + (char)vk + ".";
            return null;
        }

        public static bool Allowed(int code) { return code != 0 && Refusal(code) == null; }

        /// <summary>
        /// One key press in the recorder (from our own field's key event). Modifiers alone keep it waiting; Esc alone
        /// cancels; Backspace or Delete alone clears; anything else is taken or refused (why = the line to show).
        /// <paramref name="rightAltDown"/>: the right Alt key is held, which on many keyboards also reports Ctrl.
        /// </summary>
        public static KeyStep Press(int mods, int vk, bool rightAltDown, out int code, out string why)
        {
            code = 0;
            why = null;
            mods &= 0xF;
            if (vk <= 0 || vk > 0xFF || IsModifierKey(vk)) return KeyStep.Waiting;
            if (mods == 0 && vk == VkEsc) return KeyStep.Cancel;
            if (mods == 0 && (vk == VkBack || vk == VkDelete)) return KeyStep.Clear;
            int c = Make(mods, vk);
            if (rightAltDown && (mods & Ctrl) != 0 && (mods & Alt) != 0 && Refusal(c) == null) { why = RightAlt; return KeyStep.Refused; }
            why = Refusal(c);
            if (why != null) return KeyStep.Refused;
            code = c;
            return KeyStep.Taken;
        }

        /// <summary>The held modifiers while the recorder waits for the key: "Ctrl + Alt + …" ("" for none).</summary>
        public static string Partial(int mods)
        {
            string s = ModsText(mods & 0xF, " + ");
            return s.Length == 0 ? "" : s + " + …";
        }

        private static string ModsText(int m, string join)
        {
            var parts = new List<string>();
            if ((m & Ctrl) != 0) parts.Add("Ctrl");
            if ((m & Alt) != 0) parts.Add("Alt");
            if ((m & Shift) != 0) parts.Add("Shift");
            if ((m & Win) != 0) parts.Add("Win");
            return string.Join(join, parts);
        }

        public static string KeyName(int vk)
        {
            if ((vk >= 0x41 && vk <= 0x5A) || (vk >= 0x30 && vk <= 0x39)) return ((char)vk).ToString();
            if (IsF(vk)) return "F" + (vk - VkF1 + 1).ToString(CultureInfo.InvariantCulture);
            switch (vk)
            {
                case VkHome: return "Home";
                case VkEnd: return "End";
                case VkInsert: return "Insert";
                case VkPageUp: return "Page Up";
                case VkPageDown: return "Page Down";
                case VkLeft: return "Left";
                case VkUp: return "Up";
                case VkRight: return "Right";
                case VkDown: return "Down";
                case VkPause: return "Pause";
                case VkSpace: return "Space";
                case VkTab: return "Tab";
                case VkEsc: return "Esc";
                case VkDelete: return "Delete";
                case VkBack: return "Backspace";
                case VkEnter: return "Enter";
                case VkPrint: return "Print Screen";
            }
            return "";
        }

        private static int KeyFromName(string name)
        {
            if (name.Length == 1)
            {
                char ch = char.ToUpperInvariant(name[0]);
                if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9')) return ch;
                return 0;
            }
            if (name.Length >= 2 && name.Length <= 3 && (name[0] == 'F' || name[0] == 'f'))
            {
                int n;
                if (int.TryParse(name.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out n) && n >= 1 && n <= 24 && name.Substring(1) == n.ToString(CultureInfo.InvariantCulture))
                    return VkF1 + n - 1;
                return 0;
            }
            string flat = name.Replace(" ", "").ToLowerInvariant();
            int[] named = { VkHome, VkEnd, VkInsert, VkPageUp, VkPageDown, VkLeft, VkUp, VkRight, VkDown, VkPause, VkSpace, VkTab, VkEsc, VkDelete, VkBack, VkEnter, VkPrint };
            foreach (int vk in named) if (KeyName(vk).Replace(" ", "").ToLowerInvariant() == flat) return vk;
            return 0;
        }

        /// <summary>The words shown in the field: "Ctrl + Alt + T". "" for none.</summary>
        public static string Text(int code)
        {
            string key = KeyName(Vk(code));
            if (code == 0 || key.Length == 0) return "";
            string m = ModsText(Mods(code), " + ");
            return m.Length == 0 ? key : m + " + " + key;
        }

        /// <summary>The form kept in the settings: "Ctrl+Alt+T". "" for none.</summary>
        public static string Store(int code)
        {
            string key = KeyName(Vk(code));
            if (code == 0 || key.Length == 0) return "";
            string m = ModsText(Mods(code), "+");
            return (m.Length == 0 ? key : m + "+" + key).Replace(" ", "");
        }

        /// <summary>
        /// Reads a stored (or shown) combination back. Each modifier at most once, exactly one key, at the end.
        /// Anything damaged = 0. Whether it may be used is a separate question (Refusal).
        /// </summary>
        public static int Read(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 40) return 0;
            string[] parts = s.Split('+');
            int mods = 0;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string p = parts[i].Trim().ToLowerInvariant();
                int bit = p == "ctrl" ? Ctrl : p == "alt" ? Alt : p == "shift" ? Shift : p == "win" ? Win : 0;
                if (bit == 0 || (mods & bit) != 0) return 0;
                mods |= bit;
            }
            string last = parts[parts.Length - 1].Trim();
            if (last.Length == 0) return 0;
            int vk = KeyFromName(last);
            return vk == 0 ? 0 : Make(mods, vk);
        }
    }

    /// <summary>The five shortcuts: which are kept, and which are handed to Windows right now. Pure.</summary>
    public static class ShortcutPlan
    {
        public const int Count = 5;
        public const int Open = 0, Focus = 1, Timer = 2, Mic = 3, Claude = 4;

        /// <summary>The actions as the owner reads them (the duplicate line names them).</summary>
        public static readonly string[] Titles = { "Open or close", "Start or pause focus", "Start the timer", "Mute the microphone", "Ask Claude" };

        public const string Resting = "Shortcuts rest while a game is open.";
        public const string RestingNow = "Shortcuts rest now: a game is open.";

        /// <summary>The line for a combination another action already has.</summary>
        public static string UsedBy(int slot) { return slot < 0 || slot >= Count ? "" : "“" + Titles[slot] + "” already uses these keys."; }

        /// <summary>Five stored values, each kept only when it reads back, may be used and is not a repeat of an earlier one.</summary>
        public static string[] Clean(string[] stored)
        {
            var o = new string[Count];
            var seen = new HashSet<int>();
            for (int i = 0; i < Count; i++)
            {
                int code = stored != null && i < stored.Length ? KeyCombo.Read(stored[i]) : 0;
                o[i] = KeyCombo.Allowed(code) && seen.Add(code) ? KeyCombo.Store(code) : "";
            }
            return o;
        }

        public static int[] Codes(string[] stored)
        {
            string[] clean = Clean(stored);
            var codes = new int[Count];
            for (int i = 0; i < Count; i++) codes[i] = KeyCombo.Read(clean[i]);
            return codes;
        }

        /// <summary>The other slot that already has this combination, or -1.</summary>
        public static int Duplicate(int code, int[] codes, int slot)
        {
            if (code == 0 || codes == null) return -1;
            for (int i = 0; i < codes.Length; i++) if (i != slot && codes[i] == code) return i;
            return -1;
        }

        /// <summary>
        /// What must be registered with Windows right now (0 = nothing for that slot). While a game is open (also
        /// an exclusive full-screen program or a presentation), while the recorder listens, and at exit: nothing at all,
        /// so every key reaches the game.
        /// </summary>
        public static int[] Wanted(int[] codes, bool gameOpen, bool exclusive, bool busy, bool recording, bool exiting)
        {
            var w = new int[Count];
            if (codes == null || gameOpen || exclusive || busy || recording || exiting) return w;
            for (int i = 0; i < Count && i < codes.Length; i++) w[i] = KeyCombo.Allowed(codes[i]) ? codes[i] : 0;
            return w;
        }

        public static bool AnySet(int[] codes)
        {
            if (codes == null) return false;
            foreach (int c in codes) if (c != 0) return true;
            return false;
        }

        public static bool Same(int[] a, int[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return a == b;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }

    /// <summary>
    /// The one door to Windows' RegisterHotKey / UnregisterHotKey. In a test run (dry) the real call is never made:
    /// only a line is written down ("keys dry register 1 Ctrl + Alt + F"), and the answer is the given dry answer.
    /// </summary>
    public static class KeyGate
    {
        public static bool Register(bool dry, bool dryAnswer, int id, int code, Func<bool> real, Action<string> log)
        {
            if (dry)
            {
                if (log != null) log("keys dry register " + id.ToString(CultureInfo.InvariantCulture) + " " + KeyCombo.Text(code) + (dryAnswer ? "" : " (taken)"));
                return dryAnswer;
            }
            return real != null && real();
        }

        public static void Unregister(bool dry, int id, int code, Action real, Action<string> log)
        {
            if (dry)
            {
                if (log != null) log("keys dry unregister " + id.ToString(CultureInfo.InvariantCulture) + " " + KeyCombo.Text(code));
                return;
            }
            if (real != null) real();
        }
    }
}
