using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ForestFocus.Core
{
    public enum CommandKind { None, Timer, TimerStop, Focus, Remind, Tab, MuteMic }

    /// <summary>What a second start of the app (or a test run) asks the running app to do.</summary>
    public enum StartStep { Start, StartThenCommand, Quit, SignalExit, SignalShow, SendCommand, Nothing }

    /// <summary>The fate of one file found in the commands folder.</summary>
    public enum FileVerdict { Skip, Delete, Read }

    /// <summary>
    /// One command for the running app. It can only choose among these fixed actions: nothing in it is ever run,
    /// opened as a path or shown beyond its short label.
    /// </summary>
    public sealed class AppCommand
    {
        public CommandKind Kind;
        public int Number;          // minutes (timer, reminder "in N minutes") or the tab
        public int Hour = -1;       // a reminder at a time of day: 0..23 (-1 = in Number minutes)
        public int Minute;
        public string Word = "";    // focus: start, pause, toggle; microphone: on, off, toggle
        public string Label = "";   // timer or reminder words (plain text, at most 60 letters)

        /// <summary>The one line the second start writes and the running app reads ("--timer=25 Report").</summary>
        public string ToLine()
        {
            string head;
            switch (Kind)
            {
                case CommandKind.Timer: head = "--timer=" + Number.ToString(CultureInfo.InvariantCulture); break;
                case CommandKind.TimerStop: head = "--timer=stop"; break;
                case CommandKind.Focus: head = "--focus=" + Word; break;
                case CommandKind.Remind:
                    head = "--remind=" + (Hour >= 0 ? Hour.ToString("00", CultureInfo.InvariantCulture) + ":" + Minute.ToString("00", CultureInfo.InvariantCulture) : Number.ToString(CultureInfo.InvariantCulture));
                    break;
                case CommandKind.Tab: head = "--tab=" + Number.ToString(CultureInfo.InvariantCulture); break;
                case CommandKind.MuteMic: head = "--mute-mic=" + Word; break;
                default: return "";
            }
            return Label.Length > 0 ? head + " " + Label : head;
        }
    }

    /// <summary>
    /// Commands for the running app: the switches, the one-line form that travels in a small file, the names of
    /// the channel, and what a start does. Pure (the only file work is building paths), covered by tests.
    /// </summary>
    public static class CommandLine
    {
        public const int MaxBytes = 400, MaxLabel = 60, MinMinutes = 1, MaxMinutes = 720, MaxAgeSeconds = 30, MaxTab = 8, MaxFilesPerLook = 8;
        public const string EventBase = @"Local\ForestFocus.Command.v1";
        public const string FolderBase = "commands";
        public const string DefaultReminder = "Reminder";

        private static readonly string[] Switches = { "--timer=", "--focus=", "--remind=", "--tab=", "--mute-mic=" };

        // ------------------------------------------------------------------ names (test runs never share one with the real app)

        /// <summary>
        /// The ending every name of a test run carries (the single-instance lock, the signals, the commands event and
        /// folder). The real app (no --data-dir, no --snapshot) has none; any test run has "." and digits.
        /// </summary>
        public static string Suffix(string dataDir)
        {
            return dataDir == null ? "" : "." + (dataDir.ToLowerInvariant().GetHashCode() & 0x7fffffff);
        }

        public static string EventName(string suffix) { return EventBase + (suffix ?? ""); }

        /// <summary>The app's data folder: the test run's own, else %LOCALAPPDATA%\ForestFocus (as the Controller has it).</summary>
        public static string DataHome(string dataDir, string localAppData)
        {
            return dataDir ?? Path.Combine(localAppData ?? "", "ForestFocus");
        }

        public static string Folder(string dataHome, string suffix) { return Path.Combine(dataHome ?? "", FolderBase + (suffix ?? "")); }

        // ------------------------------------------------------------------ what a start does

        public static bool Mentions(string[] args)
        {
            if (args == null) return false;
            foreach (string a in args) if (Switch(a) >= 0) return true;
            return false;
        }

        private static int Switch(string a)
        {
            if (a == null) return -1;
            for (int i = 0; i < Switches.Length; i++) if (a.StartsWith(Switches[i], StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private static bool HasExit(string[] args) { return args != null && Array.IndexOf(args, "--exit") >= 0; }

        /// <summary>No app is running yet: --exit quits; a command starts the app and then does it; else a normal start.</summary>
        public static StartStep FirstStart(string[] args)
        {
            if (HasExit(args)) return StartStep.Quit;
            return FromArgs(args) != null ? StartStep.StartThenCommand : StartStep.Start;
        }

        /// <summary>
        /// The app runs already: --exit asks it to close; a command is handed over; a command switch that does not
        /// parse does nothing at all; no switch opens the dashboard (as always).
        /// </summary>
        public static StartStep SecondStart(string[] args)
        {
            if (HasExit(args)) return StartStep.SignalExit;
            if (Mentions(args)) return FromArgs(args) != null ? StartStep.SendCommand : StartStep.Nothing;
            return StartStep.SignalShow;
        }

        // ------------------------------------------------------------------ parsing

        /// <summary>
        /// The command of a start's switches: exactly one command switch; the words that are not switches are the
        /// label (a long label is cut to 60 letters). Anything unknown or out of range = null (nothing happens).
        /// </summary>
        public static AppCommand FromArgs(string[] args)
        {
            if (args == null) return null;
            string head = null;
            var words = new List<string>();
            foreach (string a in args)
            {
                if (a == null) continue;
                if (Switch(a) >= 0)
                {
                    if (head != null) return null; // two commands at once: neither
                    head = a;
                }
                else if (!a.StartsWith("--", StringComparison.Ordinal)) words.Add(a);
            }
            if (head == null) return null;
            string label = CleanLabel(string.Join(" ", words), true);
            if (label == null) return null;
            return Build(head, label);
        }

        /// <summary>
        /// Reads the one line of a command file. It must be exactly the form ToLine writes (one optional line break at
        /// the end is allowed); anything else = null.
        /// </summary>
        public static AppCommand Parse(string line)
        {
            if (line == null) return null;
            if (line.EndsWith("\r\n", StringComparison.Ordinal)) line = line.Substring(0, line.Length - 2);
            else if (line.EndsWith("\n", StringComparison.Ordinal)) line = line.Substring(0, line.Length - 1);
            if (line.Length == 0 || line.Length > MaxBytes || !line.StartsWith("--", StringComparison.Ordinal)) return null;
            int sp = line.IndexOf(' ');
            string head = sp < 0 ? line : line.Substring(0, sp);
            string label = sp < 0 ? "" : line.Substring(sp + 1);
            if (sp >= 0 && label.Length == 0) return null;
            if (Switch(head) < 0) return null;
            string clean = CleanLabel(label, false);
            if (clean == null || clean != label) return null;
            AppCommand c = Build(head, clean);
            return c != null && c.ToLine() == line ? c : null;
        }

        private static AppCommand Build(string head, string label)
        {
            int eq = head.IndexOf('=');
            string name = head.Substring(0, eq + 1).ToLowerInvariant();
            string v = head.Substring(eq + 1).Trim().ToLowerInvariant();
            int n;
            switch (name)
            {
                case "--timer=":
                    if (v == "stop") return label.Length == 0 ? new AppCommand { Kind = CommandKind.TimerStop } : null;
                    if (!Whole(v, MinMinutes, MaxMinutes, out n)) return null;
                    return new AppCommand { Kind = CommandKind.Timer, Number = n, Label = label };
                case "--focus=":
                    if (label.Length > 0 || (v != "start" && v != "pause" && v != "toggle")) return null;
                    return new AppCommand { Kind = CommandKind.Focus, Word = v };
                case "--mute-mic=":
                    if (label.Length > 0 || (v != "on" && v != "off" && v != "toggle")) return null;
                    return new AppCommand { Kind = CommandKind.MuteMic, Word = v };
                case "--tab=":
                    if (label.Length > 0 || !Whole(v, 0, MaxTab, out n)) return null;
                    return new AppCommand { Kind = CommandKind.Tab, Number = n };
                case "--remind=":
                    int h, m;
                    if (Whole(v, MinMinutes, MaxMinutes, out n)) return new AppCommand { Kind = CommandKind.Remind, Number = n, Label = label };
                    if (ClockTime(v, out h, out m)) return new AppCommand { Kind = CommandKind.Remind, Hour = h, Minute = m, Label = label };
                    return null;
            }
            return null;
        }

        /// <summary>Plain digits only (no sign, no spaces, no leading zero beyond one digit), within the limits.</summary>
        private static bool Whole(string s, int lo, int hi, out int n)
        {
            n = 0;
            if (string.IsNullOrEmpty(s) || s.Length > 4 || (s.Length > 1 && s[0] == '0')) return false;
            foreach (char c in s) if (c < '0' || c > '9') return false;
            n = int.Parse(s, CultureInfo.InvariantCulture);
            return n >= lo && n <= hi;
        }

        /// <summary>"18:30", "6:30", "6:30pm", "12:05am". The first three forms are 24-hour unless am/pm follows.</summary>
        public static bool ClockTime(string s, out int hour, out int minute)
        {
            hour = -1;
            minute = 0;
            if (string.IsNullOrEmpty(s) || s.Length > 7) return false;
            s = s.ToLowerInvariant();
            int half = 0;
            if (s.EndsWith("am", StringComparison.Ordinal)) { half = 1; s = s.Substring(0, s.Length - 2); }
            else if (s.EndsWith("pm", StringComparison.Ordinal)) { half = 2; s = s.Substring(0, s.Length - 2); }
            int colon = s.IndexOf(':');
            if (colon < 1 || colon > 2 || s.Length - colon != 3) return false;
            foreach (char c in s) if (c != ':' && (c < '0' || c > '9')) return false;
            int h = int.Parse(s.Substring(0, colon), CultureInfo.InvariantCulture);
            int m = int.Parse(s.Substring(colon + 1), CultureInfo.InvariantCulture);
            if (m > 59) return false;
            if (half == 0) { if (h > 23) return false; }
            else
            {
                if (h < 1 || h > 12) return false;
                h = h % 12 + (half == 2 ? 12 : 0);
            }
            hour = h;
            minute = m;
            return true;
        }

        /// <summary>
        /// A label as plain text: spaces collapsed and trimmed, no control or invisible formatting characters (they
        /// could hide or reorder words), no half of a character pair. Null = not plain text. With
        /// <paramref name="cut"/> a long label is shortened to 60 letters; without, a longer one is refused.
        /// </summary>
        public static string CleanLabel(string s, bool cut)
        {
            if (s == null) return "";
            var sb = new StringBuilder();
            bool space = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1])) return null;
                    if (!PlainPair(s, i)) return null;
                    if (space && sb.Length > 0) sb.Append(' ');
                    space = false;
                    sb.Append(c).Append(s[i + 1]);
                    i++;
                    continue;
                }
                if (char.IsLowSurrogate(c)) return null;
                if (c == ' ') { space = true; continue; }
                if (!Plain(c)) return null;
                if (space && sb.Length > 0) sb.Append(' ');
                space = false;
                sb.Append(c);
            }
            string o = sb.ToString();
            if (o.Length > MaxLabel)
            {
                if (!cut) return null;
                o = o.Substring(0, char.IsHighSurrogate(o[MaxLabel - 1]) ? MaxLabel - 1 : MaxLabel).TrimEnd();
            }
            return o;
        }

        private static bool Plain(char c)
        {
            switch (char.GetUnicodeCategory(c))
            {
                case UnicodeCategory.Control:
                case UnicodeCategory.Format:
                case UnicodeCategory.LineSeparator:
                case UnicodeCategory.ParagraphSeparator:
                case UnicodeCategory.PrivateUse:
                case UnicodeCategory.OtherNotAssigned:
                case UnicodeCategory.SpaceSeparator: // other kinds of space (no-break, zero-width-like); a plain space is handled before
                    return false;
            }
            return true;
        }

        private static bool PlainPair(string s, int i)
        {
            UnicodeCategory k = char.GetUnicodeCategory(s, i);
            return k != UnicodeCategory.PrivateUse && k != UnicodeCategory.OtherNotAssigned && k != UnicodeCategory.Format && k != UnicodeCategory.Control;
        }

        // ------------------------------------------------------------------ the file

        /// <summary>A new file's name: "c" + the moment's ticks + "-" + the writer's process id + ".cmd".</summary>
        public static string NewFileName(DateTime utc, int pid)
        {
            return "c" + utc.Ticks.ToString(CultureInfo.InvariantCulture) + "-" + Math.Max(0, pid).ToString(CultureInfo.InvariantCulture) + ".cmd";
        }

        public static bool IsFileName(string name)
        {
            if (name == null || name.Length < 7 || name.Length > 36 || name[0] != 'c' || !name.EndsWith(".cmd", StringComparison.Ordinal)) return false;
            string mid = name.Substring(1, name.Length - 5);
            int dash = mid.IndexOf('-');
            if (dash < 1 || dash > 19 || mid.Length - dash - 1 < 1 || mid.Length - dash - 1 > 10) return false;
            for (int i = 0; i < mid.Length; i++) if (i != dash && (mid[i] < '0' || mid[i] > '9')) return false;
            return true;
        }

        /// <summary>
        /// What to do with one entry of the commands folder. Anything that is not a plain file (a folder, a link, a
        /// junction) is left alone and never read through. A wrong name, an empty or too big file, or one older than
        /// 30 seconds (or dated in the future) is deleted unread. The rest is read.
        /// </summary>
        public static FileVerdict Judge(string name, bool plainFile, long length, DateTime writeUtc, DateTime nowUtc)
        {
            if (!plainFile) return FileVerdict.Skip;
            if (!IsFileName(name)) return FileVerdict.Delete;
            if (length <= 0 || length > MaxBytes) return FileVerdict.Delete;
            double age = (nowUtc - writeUtc).TotalSeconds;
            if (age > MaxAgeSeconds || age < -MaxAgeSeconds) return FileVerdict.Delete;
            return FileVerdict.Read;
        }

        public static byte[] Encode(AppCommand c)
        {
            string line = c == null ? "" : c.ToLine();
            byte[] b = new UTF8Encoding(false).GetBytes(line);
            return line.Length == 0 || b.Length > MaxBytes ? null : b;
        }

        /// <summary>The bytes of a command file as a command: strict UTF-8 (no byte-order mark), at most 400 bytes, exact form.</summary>
        public static AppCommand Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > MaxBytes) return null;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return null;
            string s;
            try { s = new UTF8Encoding(false, true).GetString(bytes); }
            catch (ArgumentException) { return null; }
            return Parse(s);
        }

        // ------------------------------------------------------------------ what a reminder means

        /// <summary>When a reminder command is due (local time, to the minute): in N minutes, or today at that time (tomorrow when it is over).</summary>
        public static DateTime RemindAt(AppCommand c, DateTime nowLocal)
        {
            DateTime minute = new DateTime(nowLocal.Year, nowLocal.Month, nowLocal.Day, nowLocal.Hour, nowLocal.Minute, 0);
            if (c.Hour < 0) return minute.AddMinutes(c.Number);
            DateTime at = nowLocal.Date.AddHours(c.Hour).AddMinutes(c.Minute);
            return at <= nowLocal ? at.AddDays(1) : at;
        }

        public static string ReminderText(AppCommand c) { return c == null || c.Label.Length == 0 ? DefaultReminder : c.Label; }
    }
}
