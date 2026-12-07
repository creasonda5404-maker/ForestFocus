using System;
using System.Collections.Generic;
using System.Text;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        /// <summary>Unit tests of: hotkeys and commands for the running app.</summary>
        private static void KeysTests()
        {
            const int A = KeyCombo.Alt, C = KeyCombo.Ctrl, S = KeyCombo.Shift, W = KeyCombo.Win;

            Run("keys: the register door never calls Windows in a test run", () =>
            {
                bool called = false;
                var log = new List<string>();
                int code = KeyCombo.Make(C | A, 'F');
                bool ok = KeyGate.Register(true, true, 1, code, () => { called = true; return true; }, log.Add);
                Check(ok, "dry answer is given back");
                Check(!called, "the real RegisterHotKey is not called when dry");
                Eq(log.Count, 1, "one dry line");
                Eq(log[0], "keys dry register 1 Ctrl + Alt + F", "dry line text");
                ok = KeyGate.Register(true, false, 2, code, () => { called = true; return true; }, log.Add);
                Check(!ok && !called, "a dry 'taken' answer, still no real call");
                Check(log[1].EndsWith("(taken)", StringComparison.Ordinal), "taken is written down");
                bool un = false;
                KeyGate.Unregister(true, 1, code, () => un = true, log.Add);
                Check(!un, "the real UnregisterHotKey is not called when dry");
                Eq(log[2], "keys dry unregister 1 Ctrl + Alt + F", "dry unregister line");
                ok = KeyGate.Register(false, false, 1, code, () => { called = true; return true; }, null);
                Check(ok && called, "not dry: the real call is made (only in the real app)");
                Check(!KeyGate.Register(false, true, 1, code, null, null), "no real function = not registered");
            });

            Run("keys: accepted families", () =>
            {
                for (char k = 'A'; k <= 'Z'; k++)
                {
                    int code = KeyCombo.Make(C | A, k);
                    Check(KeyCombo.Allowed(code), "Ctrl+Alt+" + k);
                }
                for (char k = '0'; k <= '9'; k++) Check(KeyCombo.Allowed(KeyCombo.Make(C | S, k)), "Ctrl+Shift+" + k);
                for (int f = 1; f <= 24; f++)
                {
                    int vk = KeyCombo.VkF1 + f - 1;
                    if (f == 12) continue;
                    Check(KeyCombo.Allowed(KeyCombo.Make(S, vk)), "Shift+F" + f + " (Shift alone works with F-keys)");
                    Check(KeyCombo.Allowed(KeyCombo.Make(A, vk)) || f == 4, "Alt+F" + f);
                }
                int[] nav = { KeyCombo.VkHome, KeyCombo.VkEnd, KeyCombo.VkInsert, KeyCombo.VkPageUp, KeyCombo.VkPageDown, KeyCombo.VkLeft, KeyCombo.VkUp, KeyCombo.VkRight, KeyCombo.VkDown, KeyCombo.VkPause };
                foreach (int vk in nav) Check(KeyCombo.Allowed(KeyCombo.Make(C | A, vk)), "Ctrl+Alt+" + KeyCombo.KeyName(vk));
                Check(KeyCombo.Allowed(KeyCombo.Make(A, 'M')), "Alt+M");
                Check(KeyCombo.Allowed(KeyCombo.Make(C, 'M')), "Ctrl+M (not an everyday one)");
                Check(KeyCombo.Allowed(KeyCombo.Make(C | S, 'C')), "Ctrl+Shift+C is not Ctrl+C alone");
                Check(KeyCombo.Allowed(KeyCombo.Make(C | A | S, KeyCombo.VkPageDown)), "three modifiers");
            });

            Run("keys: every refused one says why", () =>
            {
                Eq(KeyCombo.Refusal(KeyCombo.Make(A, KeyCombo.VkSpace)), KeyCombo.FlowKeys, "Alt+Space (Flow Launcher)");
                Eq(KeyCombo.Refusal(KeyCombo.Make(C, KeyCombo.VkSpace)), KeyCombo.VoiceKeys, "Ctrl+Space (voice typing)");
                Eq(KeyCombo.Refusal(KeyCombo.Make(A, KeyCombo.VkTab)), KeyCombo.WindowsKeys, "Alt+Tab");
                Eq(KeyCombo.Refusal(KeyCombo.Make(A | S, KeyCombo.VkTab)), KeyCombo.WindowsKeys, "Alt+Shift+Tab");
                Eq(KeyCombo.Refusal(KeyCombo.Make(A, KeyCombo.VkF4)), KeyCombo.WindowsKeys, "Alt+F4");
                Eq(KeyCombo.Refusal(KeyCombo.Make(A, KeyCombo.VkEsc)), KeyCombo.WindowsKeys, "Alt+Esc");
                Eq(KeyCombo.Refusal(KeyCombo.Make(C, KeyCombo.VkEsc)), KeyCombo.WindowsKeys, "Ctrl+Esc");
                Eq(KeyCombo.Refusal(KeyCombo.Make(C | A, KeyCombo.VkDelete)), KeyCombo.WindowsKeys, "Ctrl+Alt+Delete");
                Eq(KeyCombo.Refusal(KeyCombo.Make(C | S, KeyCombo.VkEsc)), KeyCombo.WindowsKeys, "Ctrl+Shift+Esc");
                Eq(KeyCombo.Refusal(KeyCombo.Make(0, KeyCombo.VkPrint)), KeyCombo.WindowsKeys, "Print Screen");
                Eq(KeyCombo.Refusal(KeyCombo.Make(C | A, KeyCombo.VkPrint)), KeyCombo.WindowsKeys, "Ctrl+Alt+Print Screen");
                foreach (char k in "CVXZYASFPNTW")
                    Eq(KeyCombo.Refusal(KeyCombo.Make(C, k)), "Every program uses Ctrl + " + k + ".", "Ctrl+" + k);
                Eq(KeyCombo.Refusal(KeyCombo.Make(W | C, 'T')), KeyCombo.NoWinKey, "the Windows key");
                Eq(KeyCombo.Refusal(KeyCombo.Make(W, 'E')), KeyCombo.NoWinKey, "Win+E");
                Eq(KeyCombo.Refusal(KeyCombo.Make(0, 'T')), KeyCombo.NeedModifier, "a letter alone");
                Eq(KeyCombo.Refusal(KeyCombo.Make(0, KeyCombo.VkF1 + 4)), KeyCombo.NeedModifier, "F5 alone");
                Eq(KeyCombo.Refusal(KeyCombo.Make(S, 'T')), KeyCombo.ShiftOnlyF, "Shift+T");
                Eq(KeyCombo.Refusal(KeyCombo.Make(S, KeyCombo.VkHome)), KeyCombo.ShiftOnlyF, "Shift+Home");
                Eq(KeyCombo.Refusal(KeyCombo.Make(C | A, KeyCombo.VkF12)), KeyCombo.F12Kept, "F12 is kept by Windows");
                Eq(KeyCombo.Refusal(KeyCombo.Make(C | A, KeyCombo.VkEnter)), KeyCombo.BadKey, "Enter");
                Eq(KeyCombo.Refusal(KeyCombo.Make(C | A, 0xBA)), KeyCombo.BadKey, "a punctuation key");
                Eq(KeyCombo.Refusal(KeyCombo.Make(C | A, 0x60)), KeyCombo.BadKey, "a number-pad key");
                Eq(KeyCombo.Refusal(0), KeyCombo.BadKey, "nothing");
                Check(!KeyCombo.Allowed(0), "0 is never allowed");
            });

            Run("keys: the recorder's key presses", () =>
            {
                int code;
                string why;
                Eq(KeyCombo.Press(C, 0xA2, false, out code, out why), KeyStep.Waiting, "left Ctrl alone waits");
                Eq(KeyCombo.Press(C | A, 0xA4, false, out code, out why), KeyStep.Waiting, "Ctrl+Alt alone waits");
                Eq(KeyCombo.Press(S, 0x10, false, out code, out why), KeyStep.Waiting, "Shift alone waits");
                Eq(KeyCombo.Press(W, 0x5B, false, out code, out why), KeyStep.Waiting, "the Windows key alone waits");
                Eq(KeyCombo.Press(0, 0, false, out code, out why), KeyStep.Waiting, "no key waits");
                Eq(KeyCombo.Press(0, KeyCombo.VkEsc, false, out code, out why), KeyStep.Cancel, "Esc leaves it as it was");
                Eq(KeyCombo.Press(0, KeyCombo.VkBack, false, out code, out why), KeyStep.Clear, "Backspace clears");
                Eq(KeyCombo.Press(0, KeyCombo.VkDelete, false, out code, out why), KeyStep.Clear, "Delete clears");
                Eq(KeyCombo.Press(C | A, 'T', false, out code, out why), KeyStep.Taken, "Ctrl+Alt+T is taken");
                Eq(code, KeyCombo.Make(C | A, 'T'), "its code");
                Check(why == null, "no refusal line");
                Eq(KeyCombo.Press(C, 'C', false, out code, out why), KeyStep.Refused, "Ctrl+C is refused");
                Eq(code, 0, "a refused one has no code");
                Eq(why, "Every program uses Ctrl + C.", "with its line");
                Eq(KeyCombo.Press(C | A, 'Q', true, out code, out why), KeyStep.Refused, "right Alt that reports Ctrl+Alt is refused");
                Eq(why, KeyCombo.RightAlt, "with the right-Alt line");
                Eq(KeyCombo.Press(A, 'Q', true, out code, out why), KeyStep.Taken, "right Alt without Ctrl is a plain Alt");
                Eq(KeyCombo.Press(C | A, KeyCombo.VkDelete, false, out code, out why), KeyStep.Refused, "Ctrl+Alt+Delete is refused, not a clear");
                Eq(KeyCombo.Press(C, KeyCombo.VkEsc, false, out code, out why), KeyStep.Refused, "Ctrl+Esc is refused, not a cancel");
                Eq(KeyCombo.Press(0x30 | C | A, 'T', false, out code, out why), KeyStep.Taken, "stray bits above the modifiers are ignored");
            });

            Run("keys: the text and stored forms", () =>
            {
                int t = KeyCombo.Make(C | A, 'T');
                Eq(KeyCombo.Text(t), "Ctrl + Alt + T", "text form");
                Eq(KeyCombo.Store(t), "Ctrl+Alt+T", "stored form");
                Eq(KeyCombo.Read("Ctrl+Alt+T"), t, "stored form reads back");
                Eq(KeyCombo.Read("Ctrl + Alt + T"), t, "text form reads back");
                Eq(KeyCombo.Read("alt+ctrl+t"), t, "any order and case");
                int pd = KeyCombo.Make(C | S, KeyCombo.VkPageDown);
                Eq(KeyCombo.Text(pd), "Ctrl + Shift + Page Down", "two-word key");
                Eq(KeyCombo.Store(pd), "Ctrl+Shift+PageDown", "stored without spaces");
                Eq(KeyCombo.Read(KeyCombo.Store(pd)), pd, "round trip Page Down");
                int f24 = KeyCombo.Make(S, KeyCombo.VkF24);
                Eq(KeyCombo.Text(f24), "Shift + F24", "F24");
                Eq(KeyCombo.Read("Shift+F24"), f24, "F24 reads back");
                int every = 0;
                for (int vk = 1; vk < 256; vk++)
                {
                    int code = KeyCombo.Make(C | A | S, vk);
                    if (KeyCombo.Text(code).Length == 0) continue;
                    if (KeyCombo.Read(KeyCombo.Store(code)) == code && KeyCombo.Read(KeyCombo.Text(code)) == code) every++;
                    else Check(false, "round trip of key " + vk);
                }
                Check(every >= 36 + 24 + 10, "every named key round-trips (" + every + ")");
                Eq(KeyCombo.Text(0), "", "none = empty");
                Eq(KeyCombo.Store(0), "", "none stored = empty");
                Eq(KeyCombo.Partial(C | A), "Ctrl + Alt + \u2026", "waiting shows the held modifiers");
                Eq(KeyCombo.Partial(0), "", "nothing held");
            });

            Run("keys: damaged stored values read as none", () =>
            {
                string[] bad = { null, "", "+", "Ctrl+", "+T", "Ctrl+Ctrl+T", "Ctrl+Alt", "Ctrl+Hyper+T", "Ctrl+Alt+TT", "Ctrl+Alt+F25", "Ctrl+Alt+F0",
                    "Ctrl+Alt+F012", "Ctrl+Alt+\u00E9", "Ctrl+Alt+T+Shift", "Ctrl++T", new string('x', 41), "Ctrl+Alt+\u0000", "Ctrl+Alt+Page Upp", "Ctrl,Alt,T" };
                foreach (string s in bad) Eq(KeyCombo.Read(s), 0, "damaged: " + (s == null ? "null" : s.Replace("\u0000", "\\0")));
                Eq(KeyCombo.Make(C, 0), 0, "no key = none");
                Eq(KeyCombo.Make(C, 300), 0, "out of range key = none");
            });

            Run("keys: five slots, cleaned and without repeats", () =>
            {
                string[] o = ShortcutPlan.Clean(null);
                Eq(o.Length, ShortcutPlan.Count, "five slots from nothing");
                foreach (string s in o) Eq(s, "", "none is set at the start");
                o = ShortcutPlan.Clean(new[] { "ctrl + alt + f", "Ctrl+C", "Ctrl+Alt+F", "garbage", "Alt+Space", "Ctrl+Alt+M" });
                Eq(o[0], "Ctrl+Alt+F", "kept in the stored form");
                Eq(o[1], "", "a refused one is dropped");
                Eq(o[2], "", "a repeat of an earlier slot is dropped");
                Eq(o[3], "", "damaged is dropped");
                Eq(o[4], "", "Alt+Space is dropped");
                Eq(o.Length, 5, "a sixth value is ignored");
                o = ShortcutPlan.Clean(new[] { "Ctrl+Alt+F" });
                Eq(o.Length, 5, "too short a list is filled");
                int[] codes = ShortcutPlan.Codes(new[] { "Ctrl+Alt+F", "", "Ctrl+Alt+T", "", "" });
                Eq(ShortcutPlan.Duplicate(KeyCombo.Make(C | A, 'T'), codes, 0), 2, "another action already has it");
                Eq(ShortcutPlan.Duplicate(KeyCombo.Make(C | A, 'T'), codes, 2), -1, "its own slot is not a repeat");
                Eq(ShortcutPlan.Duplicate(KeyCombo.Make(C | A, 'Q'), codes, 0), -1, "a free one");
                Eq(ShortcutPlan.Duplicate(0, codes, 0), -1, "none is never a repeat");
                Eq(ShortcutPlan.UsedBy(2), "\u201CStart the timer\u201D already uses these keys.", "the duplicate line names the action");
                Eq(ShortcutPlan.UsedBy(9), "", "no such action");
                Check(ShortcutPlan.AnySet(codes), "some set");
                Check(!ShortcutPlan.AnySet(new int[5]), "none set");
            });

            Run("keys: a game open gives every shortcut back", () =>
            {
                int[] codes = ShortcutPlan.Codes(new[] { "Ctrl+Alt+F", "Ctrl+Alt+S", "", "Ctrl+Alt+M", "Ctrl+Alt+K" });
                int[] w = ShortcutPlan.Wanted(codes, false, false, false, false, false);
                Check(ShortcutPlan.Same(w, codes), "nothing in the way: all set ones are wanted");
                for (int i = 0; i < 5; i++)
                {
                    bool[] f = new bool[5];
                    f[i] = true;
                    int[] r = ShortcutPlan.Wanted(codes, f[0], f[1], f[2], f[3], f[4]);
                    Check(!ShortcutPlan.AnySet(r), "released for reason " + i + " (game, full screen, busy, recording, exit)");
                }
                Check(!ShortcutPlan.AnySet(ShortcutPlan.Wanted(codes, true, true, true, true, true)), "all reasons at once");
                Check(!ShortcutPlan.AnySet(ShortcutPlan.Wanted(null, false, false, false, false, false)), "no list");
                int[] bad = { KeyCombo.Make(A, KeyCombo.VkSpace), KeyCombo.Make(C, 'C'), 0, 0, KeyCombo.Make(C | A, 'K') };
                int[] wb = ShortcutPlan.Wanted(bad, false, false, false, false, false);
                Eq(wb[0], 0, "a refused code is never registered (Alt+Space)");
                Eq(wb[1], 0, "a refused code is never registered (Ctrl+C)");
                Eq(wb[4], bad[4], "an allowed one is");
                Check(ShortcutPlan.Same(new int[5], new int[5]), "same");
                Check(!ShortcutPlan.Same(new int[5], codes), "different");
            });

            Run("keys: test runs never share a name with the real app", () =>
            {
                Eq(CommandLine.Suffix(null), "", "the real app has no suffix");
                string[] dirs = { @"C:\Temp\snap\data", "x", "", @"C:\Users\someone\AppData\Local\ForestFocus", "DATA", " " };
                foreach (string d in dirs)
                {
                    string s = CommandLine.Suffix(d);
                    Check(s.Length >= 2 && s[0] == '.', "a test run always has a suffix: '" + d + "'");
                    Check(CommandLine.EventName(s) != CommandLine.EventName(null) && CommandLine.EventName(s) != CommandLine.EventName(""), "event differs: '" + d + "'");
                    string home = CommandLine.DataHome(d, @"C:\Users\someone\AppData\Local");
                    Check(CommandLine.Folder(home, s) != CommandLine.Folder(@"C:\Users\someone\AppData\Local\ForestFocus", ""), "folder differs: '" + d + "'");
                }
                Eq(CommandLine.Suffix("Some\\Dir"), CommandLine.Suffix("some\\dir"), "the same folder in any case gives the same suffix");
                Eq(CommandLine.EventName(""), @"Local\ForestFocus.Command.v1", "the real event's name");
                Eq(CommandLine.DataHome(null, @"C:\L"), @"C:\L\ForestFocus", "the real data folder");
                Eq(CommandLine.Folder(@"C:\L\ForestFocus", ""), @"C:\L\ForestFocus\commands", "the real commands folder");
                Check(CommandLine.Folder(@"C:\L\ForestFocus", CommandLine.Suffix(@"C:\L\ForestFocus")) != @"C:\L\ForestFocus\commands", "even a test run pointed at the real data folder uses its own commands folder");
            });

            Run("keys: commands from the start's switches", () =>
            {
                AppCommand c = CommandLine.FromArgs(new[] { "--timer=25", "Report" });
                Check(c != null && c.Kind == CommandKind.Timer && c.Number == 25 && c.Label == "Report", "timer 25 Report");
                Eq(c.ToLine(), "--timer=25 Report", "its line");
                c = CommandLine.FromArgs(new[] { "--timer=25" });
                Eq(c.ToLine(), "--timer=25", "without a label");
                c = CommandLine.FromArgs(new[] { "--timer=stop" });
                Check(c != null && c.Kind == CommandKind.TimerStop, "timer stop");
                Check(CommandLine.FromArgs(new[] { "--timer=stop", "now" }) == null, "stop takes no words");
                Check(CommandLine.FromArgs(new[] { "--timer=1" }) != null, "1 minute is the least");
                Check(CommandLine.FromArgs(new[] { "--timer=720" }) != null, "720 minutes is the most");
                string[] badTimes = { "0", "721", "-5", "+5", "05", "2.5", "1e3", "", " ", "25min", "99999", "\u0663" };
                foreach (string v in badTimes) Check(CommandLine.FromArgs(new[] { "--timer=" + v }) == null, "timer refused: '" + v + "'");
                foreach (string w in new[] { "start", "pause", "toggle", "START" })
                {
                    c = CommandLine.FromArgs(new[] { "--focus=" + w });
                    Check(c != null && c.Kind == CommandKind.Focus && c.Word == w.ToLowerInvariant(), "focus " + w);
                }
                Check(CommandLine.FromArgs(new[] { "--focus=stop" }) == null, "an unknown word does nothing");
                Check(CommandLine.FromArgs(new[] { "--focus=start", "x" }) == null, "focus takes no words");
                foreach (string w in new[] { "on", "off", "toggle" })
                {
                    c = CommandLine.FromArgs(new[] { "--mute-mic=" + w });
                    Check(c != null && c.Kind == CommandKind.MuteMic && c.Word == w, "mute-mic " + w);
                }
                Check(CommandLine.FromArgs(new[] { "--mute-mic=yes" }) == null, "mute-mic unknown word");
                for (int i = 0; i <= 8; i++) Eq(CommandLine.FromArgs(new[] { "--tab=" + i }).Number, i, "tab " + i);
                Check(CommandLine.FromArgs(new[] { "--tab=9" }) == null, "no tab 9");
                Check(CommandLine.FromArgs(new[] { "--tab=-1" }) == null, "no tab -1");
                c = CommandLine.FromArgs(new[] { "--remind=15", "Call home" });
                Check(c != null && c.Kind == CommandKind.Remind && c.Number == 15 && c.Hour == -1 && c.Label == "Call home", "remind in 15");
                c = CommandLine.FromArgs(new[] { "--remind=18:30", "Call", "home" });
                Check(c != null && c.Hour == 18 && c.Minute == 30 && c.Label == "Call home", "remind at 18:30, words joined");
                Eq(c.ToLine(), "--remind=18:30 Call home", "its line");
                c = CommandLine.FromArgs(new[] { "--remind=6:30pm", "x" });
                Check(c != null && c.Hour == 18 && c.Minute == 30, "6:30pm");
                c = CommandLine.FromArgs(new[] { "--remind=12:05am" });
                Check(c != null && c.Hour == 0 && c.Minute == 5, "12:05am is just after midnight");
                c = CommandLine.FromArgs(new[] { "--remind=7:05" });
                Eq(c.ToLine(), "--remind=07:05", "time written with two digits");
                foreach (string v in new[] { "24:00", "18:60", "18:3", "1830", "18:30:00", "13:00pm", "0:00am", "ab:cd", ":30" })
                    Check(CommandLine.FromArgs(new[] { "--remind=" + v, "x" }) == null, "remind refused: " + v);
                Check(CommandLine.FromArgs(new[] { "--timer=5", "--focus=start" }) == null, "two commands at once: neither");
                Check(CommandLine.FromArgs(new[] { "--startup" }) == null, "no command switch");
                Check(CommandLine.FromArgs(new[] { "--timer-demo=1;5;300;x" }) == null, "a test switch that only starts like one is not a command");
                Check(!CommandLine.Mentions(new[] { "--reminders-demo=3", "--timer-demo=1" }), "nor does it count as mentioning one");
                Check(CommandLine.Mentions(new[] { "--TIMER=5" }), "switches in any case");
                c = CommandLine.FromArgs(new[] { "--timer=5", "--startup", "Read" });
                Eq(c.Label, "Read", "other switches are not part of the label");
                Check(CommandLine.FromArgs(null) == null, "no args");
            });

            Run("keys: hostile labels and lines", () =>
            {
                AppCommand c = CommandLine.FromArgs(new[] { "--timer=5", new string('a', 500) });
                Eq(c.Label.Length, 60, "a very long label from the switches is cut to 60");
                Check(CommandLine.Parse("--timer=5 " + new string('a', 61)) == null, "a file line with more than 60 letters is refused");
                Check(CommandLine.Parse("--timer=5 " + new string('a', 60)) != null, "60 letters are fine");
                Check(CommandLine.FromArgs(new[] { "--timer=5", "a\u0007b" }) == null, "control character");
                Check(CommandLine.FromArgs(new[] { "--timer=5", "a\tb" }) == null, "tab in a label");
                Check(CommandLine.FromArgs(new[] { "--timer=5", "evil\u202Etxt.exe" }) == null, "right-to-left override");
                Check(CommandLine.FromArgs(new[] { "--timer=5", "a\u200Bb" }) == null, "zero-width space");
                Check(CommandLine.FromArgs(new[] { "--timer=5", "a\u00A0b" }) == null, "no-break space");
                Check(CommandLine.FromArgs(new[] { "--timer=5", "a\u2028b" }) == null, "line separator");
                Check(CommandLine.FromArgs(new[] { "--timer=5", "\uE000" }) == null, "private use");
                Check(CommandLine.FromArgs(new[] { "--timer=5", "a\uD800b" }) == null, "half a character pair");
                Check(CommandLine.FromArgs(new[] { "--timer=5", "a\uDC00" }) == null, "a lone second half");
                c = CommandLine.FromArgs(new[] { "--timer=5", "\"Report\"", "&", "del", "*.*" });
                Check(c != null && c.Label == "\"Report\" & del *.*", "quotes and signs are only words");
                c = CommandLine.FromArgs(new[] { "--timer=5", "\u041E\u0442\u0447\u0451\u0442" });
                Check(c != null && c.Label.Length == 5, "other scripts are plain text (Cyrillic)");
                c = CommandLine.FromArgs(new[] { "--timer=5", "\u5831\u544A" });
                Check(c != null && c.Label == "\u5831\u544A", "other scripts are plain text (CJK)");
                c = CommandLine.FromArgs(new[] { "--remind=5", "\u0645\u0631\u062D\u0628\u0627" });
                Check(c != null, "other scripts are plain text (Arabic)");
                c = CommandLine.FromArgs(new[] { "--timer=5", "  lots   of   space  " });
                Eq(c.Label, "lots of space", "spaces collapsed");
                Eq(CommandLine.CleanLabel(new string('b', 59) + "\uD83C\uDF31", true).Length, 59, "the cut never splits a character pair");

                string[] lines = { "", "--timer=5\r\n\r\n", "--timer=5 ", "--timer=5  Report", " --timer=5", "--TIMER=5", "--timer=05", "--timer=5\0",
                    "--timer=5 Re\u0000port", "--exit", "--timer=5\nReport", "--focus=start now", "timer=5", "--timer=5 Report\r", "--remind=6:30pm x",
                    "--remind=18:30", "\uFEFF--timer=5", "--tab=3 x", "--snapshot=C:\\x", "--timer=5 " + "\u202E", "--mute-mic=on;calc", "--timer=5|calc" };
                foreach (string l in lines)
                {
                    AppCommand p = CommandLine.Parse(l);
                    bool ok = l == "--remind=18:30";
                    Check(ok ? p != null : p == null, "line " + (ok ? "accepted" : "refused") + ": " + l.Replace("\0", "\\0").Replace("\r", "\\r").Replace("\n", "\\n"));
                }
                Check(CommandLine.Parse(null) == null, "null line");
                Check(CommandLine.Parse(new string('x', 5000)) == null, "very long line");
                Check(CommandLine.Parse("--timer=5\n") != null, "one line break at the end is fine");
                Check(CommandLine.Parse("--timer=5\r\n") != null, "one Windows line break at the end is fine");
            });

            Run("keys: every command line round-trips", () =>
            {
                string[][] all =
                {
                    new[] { "--timer=25", "Report" }, new[] { "--timer=stop" }, new[] { "--focus=start" }, new[] { "--focus=pause" }, new[] { "--focus=toggle" },
                    new[] { "--remind=15", "Call home" }, new[] { "--remind=18:30", "Call home" }, new[] { "--remind=720" }, new[] { "--tab=0" }, new[] { "--tab=6" },
                    new[] { "--mute-mic=on" }, new[] { "--mute-mic=off" }, new[] { "--mute-mic=toggle" }, new[] { "--timer=1", "\u041E\u0442\u0447\u0451\u0442 \"x\"" },
                };
                foreach (string[] a in all)
                {
                    AppCommand c = CommandLine.FromArgs(a);
                    Check(c != null, "parses: " + string.Join(" ", a));
                    byte[] b = CommandLine.Encode(c);
                    Check(b != null && b.Length <= CommandLine.MaxBytes, "fits in 400 bytes: " + string.Join(" ", a));
                    AppCommand back = CommandLine.Decode(b);
                    Check(back != null && back.ToLine() == c.ToLine() && back.Kind == c.Kind && back.Label == c.Label && back.Number == c.Number && back.Hour == c.Hour && back.Minute == c.Minute && back.Word == c.Word,
                        "round trip: " + c.ToLine());
                }
                AppCommand big = CommandLine.FromArgs(new[] { "--timer=720", new string('\u5831', 60) });
                byte[] bb = CommandLine.Encode(big);
                Check(bb != null && bb.Length <= 400, "60 wide letters still fit (" + (bb == null ? 0 : bb.Length) + " bytes)");
                Check(CommandLine.Encode(null) == null, "nothing to encode");
                Check(CommandLine.Encode(new AppCommand()) == null, "an empty command is not written");
            });

            Run("keys: the bytes of a command file", () =>
            {
                Check(CommandLine.Decode(null) == null, "null");
                Check(CommandLine.Decode(new byte[0]) == null, "empty");
                Check(CommandLine.Decode(new byte[401]) == null, "too big");
                Check(CommandLine.Decode(new byte[] { 0xEF, 0xBB, 0xBF, 0x2D, 0x2D }) == null, "byte-order mark");
                Check(CommandLine.Decode(new byte[] { 0x2D, 0x2D, 0xC3, 0x28 }) == null, "broken UTF-8");
                Check(CommandLine.Decode(Encoding.Unicode.GetBytes("--timer=5")) == null, "UTF-16 is not a command");
                Check(CommandLine.Decode(Encoding.UTF8.GetBytes("--focus=pause")) != null, "a plain line");
            });

            Run("keys: the channel's file rules", () =>
            {
                DateTime now = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
                string good = CommandLine.NewFileName(now, 4321);
                Eq(good, "c" + now.Ticks + "-4321.cmd", "the name a second start writes");
                Check(CommandLine.IsFileName(good), "our own name is accepted");
                foreach (string n in new[] { null, "", "c-1.cmd", "c1-.cmd", "c1-1.txt", "C1-1.cmd", "c1-1.cmd.lnk", "c1x-1.cmd", "c1-1-1.cmd", "..\\c1-1.cmd", "c1-12345678901.cmd", "c12345678901234567890-1.cmd", "desktop.ini" })
                    Check(!CommandLine.IsFileName(n), "wrong name: " + (n ?? "null"));
                Eq(CommandLine.Judge(good, true, 20, now.AddSeconds(-2), now), FileVerdict.Read, "a fresh small file is read");
                Eq(CommandLine.Judge(good, true, 20, now.AddSeconds(-31), now), FileVerdict.Delete, "older than 30 s is deleted unread");
                Eq(CommandLine.Judge(good, true, 20, now.AddSeconds(-30), now), FileVerdict.Read, "30 s exactly is still fine");
                Eq(CommandLine.Judge(good, true, 20, now.AddMinutes(5), now), FileVerdict.Delete, "dated in the future is deleted");
                Eq(CommandLine.Judge(good, true, 401, now, now), FileVerdict.Delete, "too big is deleted unread");
                Eq(CommandLine.Judge(good, true, 400, now, now), FileVerdict.Read, "400 bytes is fine");
                Eq(CommandLine.Judge(good, true, 0, now, now), FileVerdict.Delete, "empty is deleted");
                Eq(CommandLine.Judge("notes.txt", true, 20, now, now), FileVerdict.Delete, "a wrong name is deleted unread");
                Eq(CommandLine.Judge(good, false, 20, now, now), FileVerdict.Skip, "a link, junction or folder is never read through");
                Eq(CommandLine.Judge("x", false, 999999, now.AddDays(-9), now), FileVerdict.Skip, "and is left alone whatever else it is");
            });

            Run("keys: what a start does", () =>
            {
                Eq(CommandLine.SecondStart(new string[0]), StartStep.SignalShow, "no switch = open the dashboard, as today");
                Eq(CommandLine.SecondStart(new[] { "--startup" }), StartStep.SignalShow, "other switches = open the dashboard");
                Eq(CommandLine.SecondStart(new[] { "--exit" }), StartStep.SignalExit, "--exit as today");
                Eq(CommandLine.SecondStart(new[] { "--exit", "--timer=5" }), StartStep.SignalExit, "--exit wins over a command");
                Eq(CommandLine.SecondStart(new[] { "--timer=5", "Read" }), StartStep.SendCommand, "a command is handed over");
                Eq(CommandLine.SecondStart(new[] { "--tab=3" }), StartStep.SendCommand, "a tab is handed over too");
                Eq(CommandLine.SecondStart(new[] { "--timer=abc" }), StartStep.Nothing, "a command that does not parse does nothing (no dashboard)");
                Eq(CommandLine.SecondStart(new[] { "--focus=dance" }), StartStep.Nothing, "an unknown word does nothing");
                Eq(CommandLine.FirstStart(new string[0]), StartStep.Start, "no app running: start");
                Eq(CommandLine.FirstStart(new[] { "--exit" }), StartStep.Quit, "--exit with nothing running quits, as today");
                Eq(CommandLine.FirstStart(new[] { "--timer=25", "Report" }), StartStep.StartThenCommand, "no app running: start, then the command");
                Eq(CommandLine.FirstStart(new[] { "--timer=0" }), StartStep.Start, "a broken command still starts the app, without it");
            });

            Run("keys: when a reminder command is due", () =>
            {
                DateTime now = new DateTime(2026, 12, 5, 17, 10, 40);
                AppCommand c = CommandLine.FromArgs(new[] { "--remind=15", "Call home" });
                Eq(CommandLine.RemindAt(c, now), new DateTime(2026, 12, 5, 17, 25, 0), "in 15 minutes, to the minute");
                c = CommandLine.FromArgs(new[] { "--remind=18:30" });
                Eq(CommandLine.RemindAt(c, now), new DateTime(2026, 12, 5, 18, 30, 0), "today at 18:30");
                c = CommandLine.FromArgs(new[] { "--remind=9:00" });
                Eq(CommandLine.RemindAt(c, now), new DateTime(2026, 12, 6, 9, 0, 0), "a time that is over = tomorrow");
                c = CommandLine.FromArgs(new[] { "--remind=17:10" });
                Eq(CommandLine.RemindAt(c, now), new DateTime(2026, 12, 6, 17, 10, 0), "this very minute is over too");
                c = CommandLine.FromArgs(new[] { "--remind=720" });
                Eq(CommandLine.RemindAt(c, now), new DateTime(2026, 12, 6, 5, 10, 0), "12 hours ahead");
                Eq(CommandLine.ReminderText(CommandLine.FromArgs(new[] { "--remind=5" })), "Reminder", "a reminder without words");
                Eq(CommandLine.ReminderText(CommandLine.FromArgs(new[] { "--remind=5", "Tea" })), "Tea", "with words");
                Check(ReminderPlan.CleanText(CommandLine.ReminderText(CommandLine.FromArgs(new[] { "--remind=5", new string('a', 90) }))).Length <= 60, "fits a reminder's text");
            });

            Run("keys: settings default to none and clean up", () =>
            {
                var s = new AppSettings();
                Check(s.Shortcuts != null && s.Shortcuts.Length == 5, "five slots by default");
                foreach (string k in s.Shortcuts) Eq(k, "", "none is set at the start");
                s.Shortcuts = new[] { "Ctrl+Alt+F", "Alt+Space", "Ctrl+Alt+F" };
                s.Normalize();
                Eq(s.Shortcuts.Length, 5, "filled to five");
                Eq(s.Shortcuts[0], "Ctrl+Alt+F", "kept");
                Eq(s.Shortcuts[1], "", "a refused one is dropped on load");
                Eq(s.Shortcuts[2], "", "a repeat is dropped on load");
                s.Shortcuts = null;
                s.Normalize();
                Check(s.Shortcuts != null && s.Shortcuts.Length == 5, "a missing value (an older settings file) becomes five empty slots");
                var d = new AppSettings { Shortcuts = new[] { "Ctrl+Alt+F", "", "", "", "" } }.DefaultsKeepingPlacement();
                Eq(d.Shortcuts[0], "", "restore defaults clears the shortcuts (a preference, not content)");
            });
        }
    }
}
