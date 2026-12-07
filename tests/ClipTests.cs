using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        /// <summary>Unit tests of: clipboard and notes upgrade.</summary>
        private static void ClipTests()
        {
            Console.WriteLine("Clipboard and notes");
            ClipPasteTests();
            ClipHandsTests();
            ClipListTests();
            QrMakerTests();
            QrReferenceTests();
            NoteCountTests();
            NotebookTests();
            NotebookStoreTests();
            ClipTestRunTests();
        }

        // ====================================================================== paste or only copy

        /// <summary>A click with everything in favour of a paste: an ordinary window in front, nothing held, no game.</summary>
        private static PasteFacts GoodClick()
        {
            return new PasteFacts { SettingOn = true, Front = 1001, TargetAdmin = 0 };
        }

        private static void ClipPasteTests()
        {
            Run("paste: an ordinary window in front gets the paste", () =>
            {
                PastePlan p = ClipPaste.Decide(GoodClick());
                Eq(p.Step, PasteStep.Paste, "step");
                Eq(p.Why, PasteWhy.Ok, "why");
                Eq(p.Target, 1001L, "the keys go to the window in front");
                Check(!p.Dry, "a real run is not dry");
            });

            Run("paste: every reason to only copy", () =>
            {
                PasteFacts f = GoodClick(); f.CopyAsked = true;
                Eq(ClipPaste.Decide(f).Step, PasteStep.CopyOnly, "Shift+click / copy button: step");
                Eq(ClipPaste.Decide(f).Why, PasteWhy.Asked, "Shift+click / copy button: why");

                f = GoodClick(); f.SettingOn = false;
                Eq(ClipPaste.Decide(f).Step, PasteStep.CopyOnly, "setting off: step");
                Eq(ClipPaste.Decide(f).Why, PasteWhy.SettingOff, "setting off: why");

                f = GoodClick(); f.GameOpen = true;
                Eq(ClipPaste.Decide(f).Step, PasteStep.CopyOnly, "game open: step");
                Eq(ClipPaste.Decide(f).Why, PasteWhy.Game, "game open: why");

                f = GoodClick(); f.Exclusive = true;
                Eq(ClipPaste.Decide(f).Step, PasteStep.CopyOnly, "exclusive full screen: step");
                Eq(ClipPaste.Decide(f).Why, PasteWhy.FullScreen, "exclusive full screen: why");

                f = GoodClick(); f.KeyHeld = true;
                Eq(ClipPaste.Decide(f).Step, PasteStep.CopyOnly, "a modifier key is held: step");
                Eq(ClipPaste.Decide(f).Why, PasteWhy.KeyHeld, "a modifier key is held: why");

                f = GoodClick(); f.Front = 0;
                Eq(ClipPaste.Decide(f).Step, PasteStep.CopyOnly, "no window in front: step");
                Eq(ClipPaste.Decide(f).Why, PasteWhy.NoWindow, "no window in front: why");

                f = GoodClick(); f.FrontIsOurs = true;
                Eq(ClipPaste.Decide(f).Step, PasteStep.CopyOnly, "Forest Focus itself in front, nothing known before: step");
                Eq(ClipPaste.Decide(f).Why, PasteWhy.OwnWindow, "Forest Focus itself in front: why");

                f = GoodClick(); f.TargetAdmin = 1;
                Eq(ClipPaste.Decide(f).Step, PasteStep.CopyOnly, "administrator window: step");
                Eq(ClipPaste.Decide(f).Why, PasteWhy.Admin, "administrator window: why");

                f = GoodClick(); f.TargetAdmin = -1;
                Eq(ClipPaste.Decide(f).Step, PasteStep.CopyOnly, "rights could not be read: step");
                Eq(ClipPaste.Decide(f).Why, PasteWhy.AdminUnknown, "rights could not be read: why");

                f = GoodClick(); f.TargetAdmin = 7;
                Eq(ClipPaste.Decide(f).Step, PasteStep.CopyOnly, "any other value for the rights is treated as unknown");

                Eq(ClipPaste.Decide(null).Step, PasteStep.CopyOnly, "no facts: only copy");
                Check(ClipPaste.Decide(null).Dry, "no facts: nothing real");
                f = GoodClick(); f.GameOpen = true;
                Eq(ClipPaste.Decide(f).Target, 0L, "a plan that only copies names no window");
            });

            Run("paste: a game or full screen wins over everything that would allow it", () =>
            {
                // every combination of the yes/no facts: a paste is planned only when none of the reasons holds
                int pastes = 0;
                for (int bits = 0; bits < 256; bits++)
                {
                    var f = new PasteFacts
                    {
                        CopyAsked = (bits & 1) != 0, SettingOn = (bits & 2) != 0, GameOpen = (bits & 4) != 0, Exclusive = (bits & 8) != 0,
                        KeyHeld = (bits & 16) != 0, Front = (bits & 32) != 0 ? 55 : 0, FrontIsOurs = (bits & 64) != 0, TargetAdmin = (bits & 128) != 0 ? 1 : 0,
                    };
                    bool allowed = !f.CopyAsked && f.SettingOn && !f.GameOpen && !f.Exclusive && !f.KeyHeld && f.Front != 0 && !f.FrontIsOurs && f.TargetAdmin == 0;
                    PastePlan p = ClipPaste.Decide(f);
                    if (p.Step != PasteStep.CopyOnly) pastes++;
                    if ((p.Step == PasteStep.Paste) != allowed) Check(false, "combination " + bits + " decided " + p.Step);
                    if (p.Step == PasteStep.CopyOnly && p.Target != 0) Check(false, "combination " + bits + " copies but names a window");
                }
                Eq(pastes, 1, "of 256 combinations exactly one may paste");
            });

            Run("paste: after one of our text boxes had the keyboard", () =>
            {
                PasteFacts f = GoodClick();
                f.FrontIsOurs = true; f.Before = 2002; f.BeforeThere = true;
                PastePlan p = ClipPaste.Decide(f);
                Eq(p.Step, PasteStep.GiveBackThenPaste, "the keyboard goes back first");
                Eq(p.Target, 2002L, "to the window that had it before");
                Eq(ClipPaste.Target(f), 2002L, "Target names the same window");

                f.BeforeThere = false;
                Eq(ClipPaste.Decide(f).Step, PasteStep.CopyOnly, "that window is gone: only copy");
                Eq(ClipPaste.Decide(f).Why, PasteWhy.OwnWindow, "that window is gone: why");

                f.BeforeThere = true; f.Before = f.Front;
                Eq(ClipPaste.Decide(f).Step, PasteStep.CopyOnly, "the window before is the one in front (ours): only copy");

                f.Before = 2002; f.TargetAdmin = 1;
                Eq(ClipPaste.Decide(f).Step, PasteStep.CopyOnly, "the window before runs as administrator: only copy");
                f.TargetAdmin = 0; f.GameOpen = true;
                Eq(ClipPaste.Decide(f).Step, PasteStep.CopyOnly, "a game is open: only copy");
                f.GameOpen = false; f.KeyHeld = true;
                Eq(ClipPaste.Decide(f).Step, PasteStep.CopyOnly, "a key is held: only copy");

                PasteFacts g = GoodClick(); g.Before = 2002; g.BeforeThere = true;
                Eq(ClipPaste.Decide(g).Target, 1001L, "another program in front: the earlier window does not matter");
                Eq(ClipPaste.Decide(g).Step, PasteStep.Paste, "another program in front: a plain paste");
                Eq(ClipPaste.Target(new PasteFacts { Front = 0, Before = 2002, BeforeThere = true }), 0L, "no window in front: no target");
                Eq(ClipPaste.Target(null), 0L, "no facts: no target");
            });

            Run("paste: asked again before the keys go out", () =>
            {
                PasteFacts f = GoodClick();
                f.FrontIsOurs = true; f.Before = 2002; f.BeforeThere = true;
                PastePlan p = ClipPaste.Decide(f);
                Check(ClipPaste.StillRight(p, 2002, false, false, false), "the wanted window is in front: go");
                Check(!ClipPaste.StillRight(p, 1001, false, false, false), "Forest Focus is still in front: no keys");
                Check(!ClipPaste.StillRight(p, 3003, false, false, false), "a third window came up: no keys");
                Check(!ClipPaste.StillRight(p, 0, false, false, false), "no window in front: no keys");
                Check(!ClipPaste.StillRight(p, 2002, true, false, false), "a game opened meanwhile: no keys");
                Check(!ClipPaste.StillRight(p, 2002, false, true, false), "full screen meanwhile: no keys");
                Check(!ClipPaste.StillRight(p, 2002, false, false, true), "a key went down meanwhile: no keys");
                Check(!ClipPaste.StillRight(null, 2002, false, false, false), "no plan: no keys");
                PasteFacts c = GoodClick(); c.GameOpen = true;
                Check(!ClipPaste.StillRight(ClipPaste.Decide(c), 0, false, false, false), "a plan that only copies never sends keys");
                Check(!ClipPaste.StillRight(new PastePlan { Step = PasteStep.Paste, Target = 0 }, 0, false, false, false), "a plan without a window never sends keys");
            });

            Run("paste: who runs as administrator", () =>
            {
                Eq(ClipPaste.AdminState(0x2000, 0x2000), 0, "an ordinary program, seen from an ordinary Forest Focus");
                Eq(ClipPaste.AdminState(0x1000, 0x2000), 0, "a low-rights program (a browser tab)");
                Eq(ClipPaste.AdminState(0x3000, 0x2000), 1, "an administrator window");
                Eq(ClipPaste.AdminState(0x4000, 0x2000), 1, "a system program");
                Eq(ClipPaste.AdminState(0x2100, 0x2000), 1, "anything above our own level");
                Eq(ClipPaste.AdminState(0x3000, 0x3000), 1, "an administrator window stays one even when Forest Focus was started as administrator");
                Eq(ClipPaste.AdminState(-1, 0x2000), -1, "the other program could not be read");
                Eq(ClipPaste.AdminState(0x2000, -1), -1, "our own level could not be read");
                Eq(ClipPaste.MediumLevel, 0x2000, "medium");
                Eq(ClipPaste.HighLevel, 0x3000, "high");
            });

            Run("paste: a test run is told apart, and the log line never holds the text", () =>
            {
                PasteFacts f = GoodClick(); f.TestRun = true;
                PastePlan p = ClipPaste.Decide(f);
                Check(p.Dry, "a plan made in a test run is dry");
                Eq(p.Step, PasteStep.Paste, "it still says what would happen");
                string secret = "my-secret-text";
                Eq(ClipPaste.Words(p, secret), "paste 14 letters", "words for a paste");
                f.GameOpen = true;
                Eq(ClipPaste.Words(ClipPaste.Decide(f), secret), "copy 14 letters (Game)", "words for a copy");
                f.GameOpen = false; f.FrontIsOurs = true; f.Before = 9; f.BeforeThere = true;
                Eq(ClipPaste.Words(ClipPaste.Decide(f), secret), "paste after giving the keyboard back 14 letters", "words for the hand-over");
                Eq(ClipPaste.Words(null, null), "copy 0 letters (NoWindow)", "no plan, no text");
                Check(ClipPaste.Words(p, secret).IndexOf("secret", StringComparison.Ordinal) < 0, "the text itself is not in the line");
            });

            Run("keys: the INPUT structure and the four events", () =>
            {
                Eq(IntPtr.Size, 8, "the tests run as a 64-bit program, like the app on this PC");
                Eq(ClipKeys.InputSize, IntPtr.Size == 8 ? 40 : 28, "Marshal.SizeOf(INPUT)");
                Eq(System.Runtime.InteropServices.Marshal.SizeOf(typeof(ClipKeys.KeyInput)), IntPtr.Size == 8 ? 24 : 16, "KEYBDINPUT");
                Eq(System.Runtime.InteropServices.Marshal.SizeOf(typeof(ClipKeys.MouseInput)), IntPtr.Size == 8 ? 32 : 24, "MOUSEINPUT (the largest shape)");
                Eq((int)System.Runtime.InteropServices.Marshal.OffsetOf(typeof(ClipKeys.Input), "U"), IntPtr.Size == 8 ? 8 : 4, "the union starts after the type and its padding");
                ClipKeys.Input[] k = ClipKeys.CtrlV();
                Eq(k.Length, 4, "four events");
                for (int i = 0; i < 4; i++)
                {
                    Eq(k[i].Type, 1u, "event " + i + " is a keyboard event");
                    Eq(k[i].U.Key.Scan, (ushort)0, "event " + i + " has no scan code");
                    Eq(k[i].U.Key.Time, 0u, "event " + i + " lets Windows set the time");
                    Eq(k[i].U.Key.Extra, IntPtr.Zero, "event " + i + " carries nothing extra");
                }
                Eq(k[0].U.Key.Key, (ushort)0x11, "1: Ctrl");
                Eq(k[0].U.Key.Flags, 0u, "1: down");
                Eq(k[1].U.Key.Key, (ushort)0x56, "2: V");
                Eq(k[1].U.Key.Flags, 0u, "2: down");
                Eq(k[2].U.Key.Key, (ushort)0x56, "3: V");
                Eq(k[2].U.Key.Flags, 2u, "3: up");
                Eq(k[3].U.Key.Key, (ushort)0x11, "4: Ctrl");
                Eq(k[3].U.Key.Flags, 2u, "4: up");
                ClipKeys.Input[] r = ClipKeys.Release();
                Eq(r.Length, 2, "release: two events");
                Check(r[0].U.Key.Flags == 2u && r[1].U.Key.Flags == 2u, "release: both are key-ups");
                Check(r[0].U.Key.Key == 0x56 && r[1].U.Key.Key == 0x11, "release: V, then Ctrl");
            });
        }

        // ====================================================================== the one guard

        private sealed class FakeHands
        {
            public int Writes, Reads, Fronts, Keys;
            public bool WriteOk = true, FrontOk = true;
            public int KeysTaken = 4;
            public string OnClipboard = "real clipboard";
            public readonly List<string> Log = new List<string>();
            public ClipHands Make(bool dry)
            {
                return new ClipHands(dry, t => { Writes++; return WriteOk; }, () => { Reads++; return OnClipboard; }, w => { Fronts++; return FrontOk; }, () => { Keys++; return KeysTaken; }, Log.Add);
            }
            public int Touched { get { return Writes + Reads + Fronts + Keys; } }
        }

        private static void ClipHandsTests()
        {
            Run("hands: in a test run nothing real is touched, whatever the plan", () =>
            {
                var fake = new FakeHands();
                ClipHands hands = fake.Make(true);
                hands.TestText = "from the switch";
                int lines = 0;
                for (int bits = 0; bits < 512; bits++)
                {
                    var f = new PasteFacts
                    {
                        CopyAsked = (bits & 1) != 0, SettingOn = (bits & 2) != 0, GameOpen = (bits & 4) != 0, Exclusive = (bits & 8) != 0,
                        KeyHeld = (bits & 16) != 0, Front = (bits & 32) != 0 ? 55 : 0, FrontIsOurs = (bits & 64) != 0, TargetAdmin = (bits & 128) != 0 ? 1 : 0,
                        Before = 77, BeforeThere = (bits & 256) != 0, TestRun = true,
                    };
                    PastePlan p = ClipPaste.Decide(f);
                    hands.Start(p, "some text");
                    hands.Finish(p);
                    lines++;
                }
                Check(hands.Copy("some text"), "a dry copy says it worked");
                Eq(hands.Read(), "from the switch", "a dry read gives the test text");
                Eq(fake.Touched, 0, "clipboard written, clipboard read, window brought to front, keys sent");
                Check(fake.Log.Count >= lines + 2, "every action left a line");
                foreach (string line in fake.Log)
                {
                    if (!line.StartsWith("clip dry ", StringComparison.Ordinal)) Check(false, "line without the mark: " + line);
                    if (line.IndexOf("some text", StringComparison.Ordinal) >= 0) Check(false, "the text is in the log: " + line);
                }
                Check(hands.Dry, "the hands know they are dry");
            });

            Run("hands: a plan made in a test run stays dry even in real hands", () =>
            {
                var fake = new FakeHands();
                ClipHands hands = fake.Make(false);
                PasteFacts f = GoodClick(); f.TestRun = true;
                Eq(hands.Start(ClipPaste.Decide(f), "abc"), PasteStep.Paste, "it reports what would have happened");
                f.FrontIsOurs = true; f.Before = 9; f.BeforeThere = true;
                PastePlan back = ClipPaste.Decide(f);
                Eq(hands.Start(back, "abc"), PasteStep.Paste, "the hand-over too");
                Check(hands.Finish(back), "and its second half");
                Eq(fake.Touched, 0, "nothing real");
                Eq(fake.Log[0], "clip dry paste 3 letters", "the line");
                Eq(fake.Log[1], "clip dry paste after giving the keyboard back 3 letters", "the line of the hand-over");
            });

            Run("hands: a real paste writes the clipboard once and sends the keys once", () =>
            {
                var fake = new FakeHands();
                ClipHands hands = fake.Make(false);
                Eq(hands.Start(ClipPaste.Decide(GoodClick()), "abc"), PasteStep.Paste, "pasted");
                Eq(fake.Writes, 1, "clipboard");
                Eq(fake.Keys, 1, "keys");
                Eq(fake.Fronts, 0, "no window is moved");
                Eq(fake.Log.Count, 0, "a real run logs nothing");
            });

            Run("hands: when it only copies, no key is sent", () =>
            {
                var fake = new FakeHands();
                ClipHands hands = fake.Make(false);
                PasteFacts f = GoodClick(); f.GameOpen = true;
                Eq(hands.Start(ClipPaste.Decide(f), "abc"), PasteStep.CopyOnly, "copied");
                Eq(fake.Writes, 1, "clipboard");
                Eq(fake.Keys + fake.Fronts, 0, "no keys, no window");
                Check(hands.Copy("abc"), "the copy button");
                Eq(fake.Writes, 2, "clipboard again");
                Check(!hands.Copy(""), "nothing to copy");
                Check(!hands.Copy(null), "nothing to copy (null)");
                Eq(hands.Start(null, "abc"), PasteStep.CopyOnly, "no plan");
                Eq(hands.Start(ClipPaste.Decide(GoodClick()), ""), PasteStep.CopyOnly, "no text");
                Eq(fake.Writes, 2, "neither touched the clipboard");
                Eq(hands.Read(), "real clipboard", "a real read");
                Eq(fake.Reads, 1, "read once");
            });

            Run("hands: failures end as a copy, never as half a paste", () =>
            {
                var fake = new FakeHands { WriteOk = false };
                ClipHands hands = fake.Make(false);
                Eq(hands.Start(ClipPaste.Decide(GoodClick()), "abc"), PasteStep.CopyOnly, "the clipboard could not be written");
                Eq(fake.Keys, 0, "then no key is sent (it would paste something else)");

                fake = new FakeHands { KeysTaken = 0 };
                Eq(fake.Make(false).Start(ClipPaste.Decide(GoodClick()), "abc"), PasteStep.CopyOnly, "Windows refused the keys");
                fake = new FakeHands { KeysTaken = 3 };
                Eq(fake.Make(false).Start(ClipPaste.Decide(GoodClick()), "abc"), PasteStep.CopyOnly, "Windows took only a part of the keys");
            });

            Run("hands: the hand-over of the keyboard", () =>
            {
                var fake = new FakeHands();
                ClipHands hands = fake.Make(false);
                PasteFacts f = GoodClick(); f.FrontIsOurs = true; f.Before = 2002; f.BeforeThere = true;
                PastePlan p = ClipPaste.Decide(f);
                Eq(hands.Start(p, "abc"), PasteStep.GiveBackThenPaste, "first half");
                Eq(fake.Writes, 1, "clipboard");
                Eq(fake.Fronts, 1, "the window is asked to the front");
                Eq(fake.Keys, 0, "no key yet");
                Check(hands.Finish(p), "second half");
                Eq(fake.Keys, 1, "the keys");
                Check(!hands.Finish(ClipPaste.Decide(GoodClick())), "a plain paste has no second half");
                Check(!hands.Finish(null), "no plan has no second half");
                Eq(fake.Keys, 1, "nothing more was sent");

                fake = new FakeHands { FrontOk = false };
                Eq(fake.Make(false).Start(p, "abc"), PasteStep.CopyOnly, "the window could not be brought to the front: copied only");
                Eq(fake.Keys, 0, "and no key");
            });
        }

        // ====================================================================== pins, search, highlight

        private static List<ClipRow> History(params string[] texts)
        {
            var list = new List<ClipRow>();
            for (int i = 0; i < texts.Length; i++) list.Add(new ClipRow { Text = texts[i], AtUtc = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc).AddMinutes(-i) });
            return list;
        }

        private static string Texts(List<ClipRow> rows)
        {
            var sb = new StringBuilder();
            foreach (ClipRow r in rows) sb.Append(r.Pinned ? "*" : "").Append(r.Text).Append('|');
            return sb.ToString();
        }

        private static void ClipListTests()
        {
            Run("pins: order and limits", () =>
            {
                var pins = new ClipPins();
                Eq(pins.Add("first"), PinResult.Added, "first");
                Eq(pins.Add("second"), PinResult.Added, "second");
                Eq(pins.Add("first"), PinResult.Already, "twice the same");
                Eq(pins.Count, 2, "two pins");
                Eq(pins.Items[0], "first", "the order they were pinned in");
                Eq(pins.Items[1], "second", "the order they were pinned in (2)");
                Eq(pins.Add(""), PinResult.Empty, "nothing");
                Eq(pins.Add("   \n"), PinResult.Empty, "only blanks");
                Eq(pins.Add(null), PinResult.Empty, "null");
                Eq(pins.Add(new string('a', 4000)), PinResult.Added, "4000 letters fit");
                Eq(pins.Add(new string('b', 4001)), PinResult.TooLong, "4001 do not");
                Check(pins.Has("second") && !pins.Has("third") && !pins.Has(null), "Has");
                Check(pins.Remove("first"), "unpin");
                Check(!pins.Remove("first"), "unpin twice");
                Eq(pins.Items[0], "second", "the others move up");
                for (int i = pins.Count; i < ClipPins.Max; i++) Eq(pins.Add("pin " + i), PinResult.Added, "pin " + i);
                Eq(pins.Count, 30, "thirty");
                Eq(pins.Check("one more"), PinResult.Full, "Check: full");
                Eq(pins.Add("one more"), PinResult.Full, "full");
                Eq(pins.Add("second"), PinResult.Already, "a pinned one is still known when full");
                Eq(pins.Count, 30, "still thirty");
                Check(pins.Forget("  pin 7 "), "Forget ignores blanks around the text");
                Check(!pins.Has("pin 7"), "it is gone");
                Check(!pins.Forget("never there") && !pins.Forget(" "), "Forget of something else");
            });

            Run("pins: the store comes back the same", () =>
            {
                var pins = new ClipPins();
                string[] texts = { "plain", "two\r\nlines\twith a tab", "  blanks stay  ", "√(b² − 4ac) · ñ · 日本語 · 😀", "https://example.org/?a=1&b=2", "FFPINS1", new string('x', 4000) };
                foreach (string t in texts) pins.Add(t);
                byte[] packed = pins.Pack();
                ClipPins back = ClipPins.Unpack(packed);
                Eq(back.Count, texts.Length, "all came back");
                for (int i = 0; i < texts.Length; i++) Eq(back.Items[i], texts[i], "pin " + i);
                Eq(Encoding.ASCII.GetString(packed, 0, 8), "FFPINS1\n", "the store names itself");
                Check(Encoding.ASCII.GetString(packed).IndexOf("plain", StringComparison.Ordinal) < 0, "no pin stands readable in the packed bytes");
                Eq(ClipPins.Unpack(new ClipPins().Pack()).Count, 0, "an empty list");
            });

            Run("pins: a damaged store never throws", () =>
            {
                Eq(ClipPins.Unpack(null).Count, 0, "nothing");
                Eq(ClipPins.Unpack(new byte[0]).Count, 0, "empty");
                Eq(ClipPins.Unpack(new byte[] { 1, 2, 3, 255, 0 }).Count, 0, "rubbish");
                Eq(ClipPins.Unpack(Encoding.ASCII.GetBytes("FFPINS9\nYQ==\n")).Count, 0, "another version");
                ClipPins some = ClipPins.Unpack(Encoding.ASCII.GetBytes("FFPINS1\nYQ==\n%%%not base64%%%\n/w==\nYg==\n\n"));
                Eq(some.Count, 2, "the lines that can be read are kept");
                Eq(some.Items[0] + some.Items[1], "ab", "a and b");
                var many = new StringBuilder("FFPINS1\n");
                for (int i = 0; i < 40; i++) many.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes("pin " + i))).Append('\n');
                many.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(new string('z', 5000)))).Append('\n');
                Eq(ClipPins.Unpack(Encoding.ASCII.GetBytes(many.ToString())).Count, 30, "a store with too many pins is cut to thirty");
                byte[] cut = new ClipPins().Pack();
                var pins = new ClipPins();
                pins.Add("keep me");
                pins.Add("and me");
                byte[] full = pins.Pack();
                cut = new byte[full.Length - 5];
                Array.Copy(full, cut, cut.Length);
                Check(ClipPins.Unpack(cut).Count >= 1, "a store cut off at the end keeps the pins before the cut");
                Eq(ClipPins.Unpack(cut).Items[0], "keep me", "the first pin of a cut store");
            });

            Run("list: pins on top, then what was copied", () =>
            {
                var pins = new ClipPins();
                pins.Add("B");
                pins.Add("zeta");
                List<ClipRow> rows = ClipRows.Build(pins.Items, History("A", "B", "C"), "");
                Eq(Texts(rows), "*B|*zeta|A|C|", "a pinned text is listed once, as a pin");
                Eq(rows[2].AtUtc, new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc), "a copied text keeps its time");
                Eq(Texts(ClipRows.Build(null, History("A", "B"), null)), "A|B|", "no pins");
                Eq(Texts(ClipRows.Build(pins.Items, null, null)), "*B|*zeta|", "nothing copied: the pins alone");
                Eq(ClipRows.Build(null, null, null).Count, 0, "nothing at all");
                Eq(Texts(ClipRows.Build(new[] { "B", "B", "", null }, History("", null, "B"), "")), "*B|", "doubles and empty texts are left out");
            });

            Run("search: case, several words, no match", () =>
            {
                Check(ClipRows.Matches("Remember to drink water", "WATER"), "large or small letters");
                Check(ClipRows.Matches("Remember to drink water", "water remember"), "several words, any order");
                Check(ClipRows.Matches("Remember to drink water", "  drink   wat "), "blanks around and between, parts of words");
                Check(!ClipRows.Matches("Remember to drink water", "water tea"), "every word must be there");
                Check(!ClipRows.Matches("Remember to drink water", "juice"), "no match");
                Check(ClipRows.Matches("anything", ""), "an empty search finds everything");
                Check(ClipRows.Matches("anything", "   "), "a search of blanks finds everything");
                Check(ClipRows.Matches("anything", null), "no search finds everything");
                Check(!ClipRows.Matches("", "x") && !ClipRows.Matches(null, "x"), "an empty text holds no word");
                Check(ClipRows.Matches("ÄRGER über Ñandú", "ärger ñANDÚ"), "letters of other languages, large or small");
                Check(ClipRows.Matches("https://open.spotify.com/playlist/37i9", "spotify 37i"), "inside a link");
                var pins = new ClipPins();
                pins.Add("Water bottle");
                pins.Add("Tea");
                Eq(Texts(ClipRows.Build(pins.Items, History("drink water", "coffee", "WATERFALL"), "water")), "*Water bottle|drink water|WATERFALL|", "pins and copied texts are searched alike");
                Eq(ClipRows.Build(pins.Items, History("drink water"), "nothing like it").Count, 0, "no match: an empty list");
            });

            Run("highlight: the arrow keys", () =>
            {
                Eq(ClipRows.Move(-1, 5, 1), 0, "Down from nothing: the first");
                Eq(ClipRows.Move(-1, 5, -1), 4, "Up from nothing: the last");
                Eq(ClipRows.Move(0, 5, 1), 1, "Down");
                Eq(ClipRows.Move(3, 5, 1), 4, "Down to the last");
                Eq(ClipRows.Move(4, 5, 1), 4, "Down at the last stays");
                Eq(ClipRows.Move(1, 5, -1), 0, "Up");
                Eq(ClipRows.Move(0, 5, -1), 0, "Up at the first stays");
                Eq(ClipRows.Move(9, 5, 1), 4, "a highlight beyond the list comes back in");
                Eq(ClipRows.Move(2, 0, 1), -1, "an empty list has no highlight");
                Eq(ClipRows.Move(-1, 0, -1), -1, "an empty list has no highlight (Up)");
                Eq(ClipRows.Move(0, 1, 1), 0, "one row");
                Eq(ClipRows.Start("wat", 3), 0, "while searching, the first match is ready for Enter");
                Eq(ClipRows.Start("wat", 0), -1, "no match, no highlight");
                Eq(ClipRows.Start("", 3), -1, "no search, no highlight");
                Eq(ClipRows.Start("  ", 3), -1, "blanks are no search");
            });
        }

        // ====================================================================== QR codes: a reader of its own

        /// <summary>
        /// What the test's own reader found in a finished code. The reader shares no code with the maker: it has its
        /// own picture of the fixed parts, its own mask rules, its own walk through the modules and its own arithmetic.
        /// </summary>
        private sealed class QrRead
        {
            public int Version, Level = -1, Mask = -1;
            public bool FormatOk, CopiesAgree, VersionOk = true, SyndromesZero, RemainderClear, PadOk, FixedOk;
            public int Mode, Blocks, EcPerBlock, DataCodewords, Codewords;
            public byte[] Data = new byte[0];
            public string Text = "";
            public bool AllOk { get { return FormatOk && CopiesAgree && VersionOk && SyndromesZero && RemainderClear && PadOk && FixedOk && Mode == 4; } }
        }

        // The standard's table of data codewords per version (1..13) and level, and of the number of blocks.
        private static readonly int[][] QrRefData =
        {
            new[] { 19, 34, 55, 80, 108, 136, 156, 194, 232, 274, 324, 370, 428 },
            new[] { 16, 28, 44, 64, 86, 108, 124, 154, 182, 216, 254, 290, 334 },
            new[] { 13, 22, 34, 48, 62, 76, 88, 110, 132, 154, 180, 206, 244 },
            new[] { 9, 16, 26, 36, 46, 60, 66, 86, 100, 122, 140, 158, 180 },
        };
        private static readonly int[][] QrRefBlocks =
        {
            new[] { 1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4 },
            new[] { 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9 },
            new[] { 1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12 },
            new[] { 1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16 },
        };
        private static readonly int[] QrRefRemainderBits = { 0, 7, 7, 7, 7, 7, 0, 0, 0, 0, 0, 0, 0 };

        private static int GfTimes(int a, int b)
        {
            int p = 0;
            while (b != 0)
            {
                if ((b & 1) != 0) p ^= a;
                a <<= 1;
                if ((a & 0x100) != 0) a ^= 0x11D;
                b >>= 1;
            }
            return p;
        }

        private static bool ReaderMask(int mask, int r, int c)
        {
            int rc = r * c;
            if (mask == 0) return ((r + c) & 1) == 0;
            if (mask == 1) return (r & 1) == 0;
            if (mask == 2) return c % 3 == 0;
            if (mask == 3) return (r + c) % 3 == 0;
            if (mask == 4) return (((r >> 1) + c / 3) & 1) == 0;
            if (mask == 5) return (rc & 1) + rc % 3 == 0;
            if (mask == 6) return (((rc & 1) + rc % 3) & 1) == 0;
            return ((((r + c) & 1) + rc % 3) & 1) == 0;
        }

        /// <summary>Where the alignment patterns sit, worked out from the version (not taken from a table).</summary>
        private static int[] ReaderAlignment(int version)
        {
            if (version < 2) return new int[0];
            int n = 17 + 4 * version, count = version / 7 + 2;
            int step = (version * 8 + count * 3 + 5) / (count * 4 - 4) * 2;
            var at = new int[count];
            at[0] = 6;
            for (int i = count - 1, pos = n - 7; i >= 1; i--, pos -= step) at[i] = pos;
            return at;
        }

        /// <summary>The modules that carry no data, and what the fixed patterns among them must look like (null = any).</summary>
        private static bool[,] ReaderFixed(int version, out bool?[,] must)
        {
            int n = 17 + 4 * version;
            var f = new bool[n, n];
            must = new bool?[n, n];
            for (int r = 0; r < 9; r++)
                for (int c = 0; c < 9; c++) f[r, c] = true;                 // top left finder, its light line, format
            for (int r = 0; r < 9; r++)
                for (int c = n - 8; c < n; c++) f[r, c] = true;             // top right
            for (int r = n - 8; r < n; r++)
                for (int c = 0; c < 9; c++) f[r, c] = true;                 // bottom left
            for (int i = 0; i < n; i++) { f[6, i] = true; f[i, 6] = true; } // timing
            for (int i = 8; i < n - 8; i++) { must[6, i] = i % 2 == 0; must[i, 6] = i % 2 == 0; }
            int[][] corners = { new[] { 0, 0 }, new[] { 0, n - 7 }, new[] { n - 7, 0 } };
            foreach (int[] k in corners)
                for (int r = -1; r <= 7; r++)
                    for (int c = -1; c <= 7; c++)
                    {
                        int rr = k[0] + r, cc = k[1] + c;
                        if (rr < 0 || cc < 0 || rr >= n || cc >= n) continue;
                        bool edge = r == 0 || r == 6 || c == 0 || c == 6, core = r >= 2 && r <= 4 && c >= 2 && c <= 4;
                        bool outside = r < 0 || r > 6 || c < 0 || c > 6;
                        must[rr, cc] = !outside && (edge || core);
                    }
            int[] at = ReaderAlignment(version);
            foreach (int ar in at)
                foreach (int ac in at)
                {
                    if ((ar < 9 && ac < 9) || (ar < 9 && ac >= n - 8) || (ar >= n - 8 && ac < 9)) continue; // a finder is there
                    for (int r = ar - 2; r <= ar + 2; r++)
                        for (int c = ac - 2; c <= ac + 2; c++)
                        {
                            f[r, c] = true;
                            must[r, c] = r == ar - 2 || r == ar + 2 || c == ac - 2 || c == ac + 2 || (r == ar && c == ac);
                        }
                }
            if (version >= 7)
                for (int a = 0; a < 6; a++)
                    for (int b = n - 11; b < n - 8; b++) { f[a, b] = true; f[b, a] = true; }
            must[n - 8, 8] = true; // the module that is always dark
            return f;
        }

        private static int ReaderBits(bool[,] m, int[][] cells)
        {
            int v = 0;
            foreach (int[] rc in cells) v = (v << 1) | (m[rc[0], rc[1]] ? 1 : 0);
            return v;
        }

        private static QrRead ReadQr(bool[,] m)
        {
            var q = new QrRead();
            int n = m.GetLength(0);
            if (m.GetLength(1) != n || n < 21 || (n - 17) % 4 != 0) return q;
            q.Version = (n - 17) / 4;
            if (q.Version > 13) return q;

            // format information, most significant bit first, as the standard's figure draws both copies
            var a = new List<int[]>();
            foreach (int c in new[] { 0, 1, 2, 3, 4, 5, 7, 8 }) a.Add(new[] { 8, c });
            foreach (int r in new[] { 7, 5, 4, 3, 2, 1, 0 }) a.Add(new[] { r, 8 });
            var b = new List<int[]>();
            for (int r = n - 1; r >= n - 7; r--) b.Add(new[] { r, 8 });
            for (int c = n - 8; c < n; c++) b.Add(new[] { 8, c });
            int rawA = ReaderBits(m, a.ToArray()), rawB = ReaderBits(m, b.ToArray());
            q.CopiesAgree = rawA == rawB;
            int word = rawA ^ 0x5412, rest = word;
            for (int i = 14; i >= 10; i--) if (((rest >> i) & 1) != 0) rest ^= 0x537 << (i - 10);
            q.FormatOk = rest == 0;
            int levelBits = word >> 13;
            q.Level = levelBits == 1 ? 0 : (levelBits == 0 ? 1 : (levelBits == 3 ? 2 : 3));
            q.Mask = (word >> 10) & 7;

            // version information (from version 7 on): 18 bits, two copies
            if (q.Version >= 7)
            {
                int v1 = 0, v2 = 0;
                for (int i = 17; i >= 0; i--)
                {
                    v1 = (v1 << 1) | (m[i / 3, n - 11 + i % 3] ? 1 : 0);
                    v2 = (v2 << 1) | (m[n - 11 + i % 3, i / 3] ? 1 : 0);
                }
                int vr = v1;
                for (int i = 17; i >= 12; i--) if (((vr >> i) & 1) != 0) vr ^= 0x1F25 << (i - 12);
                q.VersionOk = v1 == v2 && vr == 0 && (v1 >> 12) == q.Version;
            }

            bool?[,] must;
            bool[,] fixedAt = ReaderFixed(q.Version, out must);
            q.FixedOk = true;
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++)
                    if (must[r, c].HasValue && must[r, c].Value != m[r, c]) q.FixedOk = false;

            // the walk: column pairs from the right, up then down, never the upright timing line
            var bits = new List<bool>();
            bool up = true;
            for (int col = n - 1; col > 0; col -= 2)
            {
                if (col == 6) col--;
                for (int k = 0; k < n; k++)
                {
                    int row = up ? n - 1 - k : k;
                    for (int d = 0; d < 2; d++)
                    {
                        if (fixedAt[row, col - d]) continue;
                        bits.Add(m[row, col - d] != ReaderMask(q.Mask, row, col - d));
                    }
                }
                up = !up;
            }
            q.Codewords = bits.Count / 8;
            q.RemainderClear = bits.Count % 8 == QrRefRemainderBits[q.Version - 1];
            for (int i = q.Codewords * 8; i < bits.Count; i++) if (bits[i]) q.RemainderClear = false;
            var words = new byte[q.Codewords];
            for (int i = 0; i < q.Codewords * 8; i++) if (bits[i]) words[i / 8] |= (byte)(0x80 >> (i % 8));

            // blocks
            q.DataCodewords = QrRefData[q.Level][q.Version - 1];
            q.Blocks = QrRefBlocks[q.Level][q.Version - 1];
            q.EcPerBlock = (q.Codewords - q.DataCodewords) / q.Blocks;
            if (q.EcPerBlock <= 0 || q.EcPerBlock * q.Blocks + q.DataCodewords != q.Codewords) return q;
            int shortLen = q.DataCodewords / q.Blocks, longOnes = q.DataCodewords % q.Blocks;
            var block = new List<byte>[q.Blocks];
            var dataLen = new int[q.Blocks];
            for (int k = 0; k < q.Blocks; k++) { block[k] = new List<byte>(); dataLen[k] = shortLen + (k >= q.Blocks - longOnes ? 1 : 0); }
            int at = 0;
            for (int i = 0; i < shortLen + 1; i++)
                for (int k = 0; k < q.Blocks; k++)
                    if (i < dataLen[k]) block[k].Add(words[at++]);
            for (int i = 0; i < q.EcPerBlock; i++)
                for (int k = 0; k < q.Blocks; k++) block[k].Add(words[at++]);

            // every syndrome of every block must be zero
            q.SyndromesZero = at == words.Length;
            for (int k = 0; k < q.Blocks; k++)
            {
                int x = 1;
                for (int j = 0; j < q.EcPerBlock; j++)
                {
                    int s = 0;
                    foreach (byte w in block[k]) s = GfTimes(s, x) ^ w;
                    if (s != 0) q.SyndromesZero = false;
                    x = GfTimes(x, 2);
                }
            }

            // the text
            var data = new List<bool>();
            for (int k = 0; k < q.Blocks; k++)
                for (int i = 0; i < dataLen[k]; i++)
                    for (int bit = 7; bit >= 0; bit--) data.Add(((block[k][i] >> bit) & 1) != 0);
            int p = 0;
            q.Mode = TakeBits(data, ref p, 4);
            int count = TakeBits(data, ref p, q.Version < 10 ? 8 : 16);
            if (q.Mode != 4 || p + count * 8 > data.Count) return q;
            q.Data = new byte[count];
            for (int i = 0; i < count; i++) q.Data[i] = (byte)TakeBits(data, ref p, 8);
            q.Text = Encoding.UTF8.GetString(q.Data);
            q.PadOk = true;
            int end = Math.Min(data.Count, p + 4);
            while (p < end) if (data[p++]) q.PadOk = false;         // the terminator
            while (p % 8 != 0) if (data[p++]) q.PadOk = false;      // up to a whole byte
            for (int pad = 0xEC; p < data.Count; pad ^= 0xEC ^ 0x11) if (TakeBits(data, ref p, 8) != pad) q.PadOk = false;
            return q;
        }

        private static int TakeBits(List<bool> bits, ref int p, int count)
        {
            int v = 0;
            for (int i = 0; i < count; i++, p++) v = (v << 1) | (p < bits.Count && bits[p] ? 1 : 0);
            return v;
        }

        private static bool[,] QrGrid(params string[] rows)
        {
            var g = new bool[rows.Length, rows[0].Length];
            for (int r = 0; r < rows.Length; r++)
                for (int c = 0; c < rows[r].Length; c++) g[r, c] = rows[r][c] == '1';
            return g;
        }

        /// <summary>How many modules of two codes differ (-1 = the sizes differ).</summary>
        private static int QrDiff(bool[,] x, bool[,] y)
        {
            if (x == null || y == null || x.GetLength(0) != y.GetLength(0) || x.GetLength(1) != y.GetLength(1)) return -1;
            int d = 0;
            for (int r = 0; r < x.GetLength(0); r++)
                for (int c = 0; c < x.GetLength(1); c++) if (x[r, c] != y[r, c]) d++;
            return d;
        }

        private static string QrFormatString(bool[,] m)
        {
            var sb = new StringBuilder();
            foreach (int c in new[] { 0, 1, 2, 3, 4, 5, 7, 8 }) sb.Append(m[8, c] ? '1' : '0');
            foreach (int r in new[] { 7, 5, 4, 3, 2, 1, 0 }) sb.Append(m[r, 8] ? '1' : '0');
            return sb.ToString();
        }

        private static void QrMakerTests()
        {
            Run("qr: sizes and how much fits", () =>
            {
                Eq(Qr.Size(1), 21, "version 1");
                Eq(Qr.Size(2), 25, "version 2");
                Eq(Qr.Size(5), 37, "version 5");
                Eq(Qr.Size(10), 57, "version 10");
                Eq(Qr.Size(13), 69, "version 13");
                // the standard's well-known table: bytes that fit in byte mode
                int[][] fits =
                {
                    new[] { 17, 32, 53, 78, 106, 134, 154, 192, 230, 271, 321, 367, 425 },
                    new[] { 14, 26, 42, 62, 84, 106, 122, 152, 180, 213, 251, 287, 331 },
                    new[] { 11, 20, 32, 46, 60, 74, 86, 108, 130, 151, 177, 203, 241 },
                    new[] { 7, 14, 24, 34, 44, 58, 64, 84, 98, 119, 137, 155, 177 },
                };
                for (int level = 0; level < 4; level++)
                    for (int v = 1; v <= 13; v++)
                    {
                        Eq(Qr.Capacity(v, level), fits[level][v - 1], "bytes in version " + v + " level " + level);
                        Eq(Qr.DataCodewords(v, level), QrRefData[level][v - 1], "data codewords of version " + v + " level " + level);
                    }
                Eq(Qr.VersionFor(14, Qr.M, 1), 1, "14 bytes: version 1");
                Eq(Qr.VersionFor(15, Qr.M, 1), 2, "15 bytes: version 2");
                Eq(Qr.VersionFor(0, Qr.M, 1), 1, "nothing: version 1");
                Eq(Qr.VersionFor(6, Qr.M, 5), 5, "at least version 5");
                Eq(Qr.VersionFor(331, Qr.M, 1), 13, "331 bytes: version 13");
                Eq(Qr.VersionFor(332, Qr.M, 1), 0, "332 bytes: too long");
                Check(Qr.Fits("https://example.org") && Qr.Fits(new string('a', 331)), "what fits");
                Check(!Qr.Fits(new string('a', 332)) && !Qr.Fits("") && !Qr.Fits(null), "what does not");
                Check(Qr.Fits(new string('é', 165)) && !Qr.Fits(new string('é', 166)), "letters that take two bytes count twice");
                Check(Qr.Make(new string('a', 332)) == null && Qr.Make("") == null, "no code for what does not fit");
                Check(Qr.Encode(null, Qr.M, 1, -1) == null && Qr.Encode(new byte[3], 4, 1, -1) == null && Qr.Encode(new byte[3], Qr.M, 1, 8) == null, "bad arguments give no code");
            });

            Run("qr: the data bytes (mode, length, text, padding)", () =>
            {
                // "duncan" at 1-M: 0100 00000110, six letters, 0000, then EC 11 ... up to 16 bytes
                byte[] d = Qr.DataBytes(Encoding.ASCII.GetBytes("duncan"), 1, Qr.M);
                Eq(BitConverter.ToString(d), "40-66-47-56-E6-36-16-E0-EC-11-EC-11-EC-11-EC-11", "duncan, version 1, level M");
                // a text that fills the code to the last bit has no room for the terminator
                byte[] full = Qr.DataBytes(Encoding.ASCII.GetBytes("12345678901234"), 1, Qr.M);
                Eq(full.Length, 16, "16 data bytes");
                Eq(full[15], (byte)0x40, "the last byte is the last letter's low half, no padding");
                Eq(full[0], (byte)0x40, "mode and the high half of the length");
                Eq(full[1], (byte)0xE3, "the low half of the length (14) and the first letter's high half");
                // 13 letters: terminator and one pad byte
                Eq(Qr.DataBytes(Encoding.ASCII.GetBytes("1234567890123"), 1, Qr.M)[15], (byte)0xEC, "one pad byte");
                // from version 10 on the length takes 16 bits
                byte[] ten = Qr.DataBytes(new byte[] { 0xFF }, 10, Qr.M);
                Eq(BitConverter.ToString(ten, 0, 5), "40-00-1F-F0-EC", "version 10: a length of 16 bits");
                Eq(ten.Length, 216, "version 10 level M holds 216 data bytes");
                Eq(Qr.DataBytes(new byte[0], 1, Qr.H).Length, 9, "version 1 level H holds 9");
                Eq(BitConverter.ToString(Qr.DataBytes(new byte[0], 1, Qr.H)), "40-00-EC-11-EC-11-EC-11-EC", "an empty text");
            });

            Run("qr: error correction bytes", () =>
            {
                // The worked example of the standard and of the well-known tutorial ("HELLO WORLD", 1-M): 16 data
                // bytes and their 10 error correction bytes.
                byte[] data = { 32, 91, 11, 120, 209, 114, 220, 77, 67, 64, 236, 17, 236, 17, 236, 17 };
                byte[] all = Qr.WithErrorCorrection(data, 1, Qr.M);
                Eq(all.Length, 26, "26 codewords in version 1");
                Eq(BitConverter.ToString(all, 16), "C4-23-27-77-EB-D7-E7-E2-5D-17", "the ten bytes of the worked example (196 35 39 119 235 215 231 226 93 23)");
                for (int i = 0; i < 16; i++) if (all[i] != data[i]) Check(false, "one block: the data stays in front, byte " + i);
                // every version and level: the right total, and every block passes the reader's arithmetic
                for (int level = 0; level < 4; level++)
                    for (int v = 1; v <= 13; v++)
                    {
                        var rnd = new Random(v * 10 + level);
                        var bytes = new byte[Qr.DataCodewords(v, level)];
                        rnd.NextBytes(bytes);
                        byte[] woven = Qr.WithErrorCorrection(bytes, v, level);
                        int blocks = QrRefBlocks[level][v - 1], ec = (woven.Length - bytes.Length) / blocks;
                        Check(ec * blocks + bytes.Length == woven.Length, "version " + v + " level " + level + ": blocks x error bytes + data = all codewords");
                        // the first byte of every block comes first, in block order
                        int shortLen = bytes.Length / blocks, longOnes = bytes.Length % blocks, start = 0;
                        for (int k = 0; k < blocks; k++)
                        {
                            if (woven[k] != bytes[start]) Check(false, "version " + v + " level " + level + ": block " + k + " starts the weave");
                            start += shortLen + (k >= blocks - longOnes ? 1 : 0);
                        }
                    }
            });

            Run("qr: the eight masks", () =>
            {
                string[] first =
                {
                    "101010/010101/101010/010101/101010/010101", "111111/000000/111111/000000/111111/000000", "100100/100100/100100/100100/100100/100100",
                    "100100/001001/010010/100100/001001/010010", "111000/111000/000111/000111/111000/111000", "111111/100000/100100/101010/100100/100000",
                    "111111/111000/110110/101010/101101/100011", "101010/000111/100011/010101/111000/011100",
                };
                for (int mask = 0; mask < 8; mask++)
                {
                    var sb = new StringBuilder();
                    for (int r = 0; r < 6; r++)
                    {
                        for (int c = 0; c < 6; c++) sb.Append(Qr.MaskAt(mask, r, c) ? '1' : '0');
                        if (r < 5) sb.Append('/');
                    }
                    Eq(sb.ToString(), first[mask], "mask " + mask + ", the top left 6 x 6 as the standard draws it");
                    for (int r = 0; r < 30; r++)
                        for (int c = 0; c < 30; c++)
                            if (Qr.MaskAt(mask, r, c) != ReaderMask(mask, r, c)) Check(false, "mask " + mask + " at " + r + "," + c + " differs from the reader's rule");
                }
            });

            Run("qr: format bits", () =>
            {
                // the published table of format strings (level, mask): most significant bit first
                var table = new Dictionary<string, string>
                {
                    { "1-0", "101010000010010" }, { "1-1", "101000100100101" }, { "1-2", "101111001111100" }, { "1-3", "101101101001011" },
                    { "1-4", "100010111111001" }, { "1-5", "100000011001110" }, { "1-6", "100111110010111" }, { "1-7", "100101010100000" },
                    { "0-0", "111011111000100" }, { "2-0", "011010101011111" }, { "3-0", "001011010001001" },
                };
                foreach (KeyValuePair<string, string> kv in table)
                {
                    int level = kv.Key[0] - '0', mask = kv.Key[2] - '0';
                    bool[,] m = Qr.Encode(Encoding.ASCII.GetBytes("abc"), level, 1, mask);
                    Eq(QrFormatString(m), kv.Value, "format bits of level " + level + " mask " + mask);
                    QrRead q = ReadQr(m);
                    Check(q.FormatOk && q.CopiesAgree, "level " + level + " mask " + mask + ": both copies agree and pass their check");
                    Eq(q.Level, level, "the reader finds level " + level);
                    Eq(q.Mask, mask, "the reader finds mask " + mask);
                }
            });

            Run("qr: the reader reads back every version, level and mask", () =>
            {
                int codes = 0, bad = 0;
                for (int v = 1; v <= 13; v++)
                    for (int level = 0; level < 4; level++)
                        for (int mask = 0; mask < 8; mask++)
                        {
                            string text = "v" + v + " l" + level + " m" + mask + " · ñ";
                            int room = Qr.Capacity(v, level);
                            byte[] bytes = Encoding.UTF8.GetBytes(text);
                            if (bytes.Length > room) bytes = Encoding.ASCII.GetBytes(new string('7', room));
                            bool[,] m = Qr.Encode(bytes, level, v, mask);
                            QrRead q = ReadQr(m);
                            codes++;
                            if (!(q.AllOk && q.Version == v && q.Level == level && q.Mask == mask && BitConverter.ToString(q.Data) == BitConverter.ToString(bytes)))
                            {
                                bad++;
                                Check(false, "version " + v + " level " + level + " mask " + mask + ": format " + q.FormatOk + "/" + q.CopiesAgree + " version " + q.VersionOk + " fixed " + q.FixedOk + " syndromes " + q.SyndromesZero + " remainder " + q.RemainderClear + " pad " + q.PadOk);
                            }
                        }
                Eq(codes, 416, "13 versions x 4 levels x 8 masks");
                Eq(bad, 0, "codes the reader could not read back");
            });

            Run("qr: full codes, as Forest Focus makes them", () =>
            {
                string[] texts =
                {
                    "a", "https://open.spotify.com/playlist/37i9dQZF1DX8NTLI2TtZa6", "Remember to drink water before the next ranked game",
                    "git commit -m \"tidy the forest\"", "√(b² − 4ac) · ñ · 日本語 · 😀", new string('x', 14), new string('x', 15), new string('y', 213), new string('z', 331),
                    "Line one\r\nLine two\tend",
                };
                foreach (string t in texts)
                {
                    bool[,] m = Qr.Make(t);
                    QrRead q = ReadQr(m);
                    string what = t.Length > 20 ? t.Substring(0, 20) + "…" : t;
                    Check(q.AllOk, "\"" + what + "\": format, version, fixed patterns, all syndromes zero, padding");
                    Eq(q.Text, t, "\"" + what + "\": the text comes back");
                    Eq(q.Level, 1, "\"" + what + "\": level M");
                    Eq(q.Version, Qr.VersionFor(Encoding.UTF8.GetByteCount(t), Qr.M, 1), "\"" + what + "\": the smallest version that fits");
                    // the mask that was picked is the one with the lowest score
                    int best = int.MaxValue, bestMask = -1;
                    for (int mask = 0; mask < 8; mask++)
                    {
                        int p = Qr.Penalty(Qr.Encode(Encoding.UTF8.GetBytes(t), Qr.M, 1, mask));
                        if (p < best) { best = p; bestMask = mask; }
                    }
                    Eq(q.Mask, bestMask, "\"" + what + "\": the mask with the lowest score");
                }
            });

            Run("qr: the reader notices damage", () =>
            {
                bool[,] m = Qr.Make("https://example.org/a-link-to-check");
                Check(ReadQr(m).AllOk, "the untouched code is fine");
                bool[,] hit = (bool[,])m.Clone();
                hit[m.GetLength(0) - 1, m.GetLength(0) - 1] ^= true;
                Check(!ReadQr(hit).SyndromesZero, "one flipped data module: the syndromes are not zero");
                hit = (bool[,])m.Clone();
                hit[8, 0] ^= true;
                Check(!ReadQr(hit).FormatOk || !ReadQr(hit).CopiesAgree, "one flipped format module is noticed");
                hit = (bool[,])m.Clone();
                hit[3, 3] ^= true;
                Check(!ReadQr(hit).FixedOk, "a hole in a finder is noticed");
                hit = (bool[,])m.Clone();
                hit[6, 10] ^= true;
                Check(!ReadQr(hit).FixedOk, "a broken timing line is noticed");
                // a code drawn sideways (rows and columns swapped) is not the same code
                int n = m.GetLength(0);
                var turned = new bool[n, n];
                for (int r = 0; r < n; r++)
                    for (int c = 0; c < n; c++) turned[r, c] = m[c, r];
                Check(!ReadQr(turned).AllOk || ReadQr(turned).Text != "https://example.org/a-link-to-check", "a mirrored code does not read as the text");
            });

            Run("qr: scoring", () =>
            {
                // all light, 21 x 21: lines 2 x 21 x (3 + 16), blocks 400 x 3, balance 9 steps of 10
                Eq(Qr.Penalty(new bool[21, 21]), 798 + 1200 + 90, "an empty square");
                var checker = new bool[21, 21];
                for (int r = 0; r < 21; r++)
                    for (int c = 0; c < 21; c++) checker[r, c] = (r + c) % 2 == 0;
                Eq(Qr.Penalty(checker), 0, "a chessboard has no lines, no blocks, no finder look-alikes and is balanced");
                var one = new bool[21, 21];
                for (int r = 0; r < 21; r++)
                    for (int c = 0; c < 21; c++) one[r, c] = (r + c) % 2 == 0;
                // a finder look-alike in one row: 1011101 followed by four light modules
                string pattern = "10111010000";
                for (int c = 0; c < 11; c++) one[10, c + 5] = pattern[c] == '1';
                Check(Qr.Penalty(one) >= 40, "a finder look-alike costs at least 40");
            });
        }

        // ====================================================================== QR codes published elsewhere

        private static void QrReferenceTests()
        {
            // Reference 1: the test data of the open-source Ruby library rqrcode_core
            // (github.com/whomwah/rqrcode_core, test/rqrcode_core/data.rb and rqrcode_test.rb):
            // MATRIX_1_M = RQRCodeCore::QRCode.new("duncan", size: 1, level: :m).modules
            bool[,] duncan1M = QrGrid(
                "111111101010001111111", "100000100110101000001", "101110101001101011101", "101110100010001011101", "101110100100101011101",
                "100000101010001000001", "111111101010101111111", "000000000101000000000", "101000110101100100101", "001111011100000001011",
                "101100110010001000101", "001111011110100011000", "000100101100001001001", "000000001101011001101", "111111101111110111001",
                "100000100011011011001", "101110100101111001001", "101110100000000010000", "101110101110001010011", "100000100000100101000",
                "111111101100001111001");
            Run("qr reference: rqrcode_core \"duncan\", version 1, level M", () =>
            {
                QrRead q = ReadQr(duncan1M);
                Check(q.AllOk, "the reader accepts the published code");
                Eq(q.Text, "duncan", "and reads its text");
                Eq(q.Version, 1, "version");
                Eq(q.Level, 1, "level M");
                bool[,] mine = Qr.Encode(Encoding.ASCII.GetBytes("duncan"), Qr.M, 1, q.Mask);
                Eq(QrDiff(mine, duncan1M), 0, "modules that differ from the published code (same mask)");
            });

            // MATRIX_4_M = RQRCodeCore::QRCode.new("www.bbc.co.uk/programmes/b0090blw", level: :m, size: 4).modules
            bool[,] bbc4M = QrGrid(
                "111111101101010100100001101111111", "100000100100111010110000001000001", "101110100110001111101100001011101",
                "101110101110000011010110001011101", "101110101000110011010110001011101", "100000101100111100001111101000001",
                "111111101010101010101010101111111", "000000001010000001111100100000000", "100010111010100111001111111111001",
                "110100010110101101100111010001111", "000010101000111110101001100000100", "101111011011110110000011110110011",
                "011101111111110010010010011001001", "101101011000111000111000101111000", "011101100010010101101111111101110",
                "110010000011110111100111001000111", "011100111001100011011110001010101", "001110011111111100000011010101100",
                "000101111110110111000111011100110", "110100010100111111110100101111000", "001001100011011000111001100100000",
                "111100001111101010010010011000100", "000111111001101010010010000010010", "000001000111001001111110111111010",
                "111110110010100111100111111111111", "000000001100010101100100100011010", "111111101111110110101000101011110",
                "100000100011100010011011100010001", "101110101001111010010010111110011", "101110100011111001111101001011010",
                "101110100101100100101000101011100", "100000100110000111100100000100100", "111111101111011001011110101000101");
            Run("qr reference: rqrcode_core \"www.bbc.co.uk/programmes/b0090blw\", version 4, level M (two blocks)", () =>
            {
                QrRead q = ReadQr(bbc4M);
                Check(q.AllOk, "the reader accepts the published code");
                Eq(q.Text, "www.bbc.co.uk/programmes/b0090blw", "and reads its text");
                Eq(q.Version, 4, "version");
                Eq(q.Level, 1, "level M");
                Eq(q.Blocks, 2, "two blocks woven together");
                bool[,] mine = Qr.Encode(Encoding.ASCII.GetBytes("www.bbc.co.uk/programmes/b0090blw"), Qr.M, 4, q.Mask);
                Eq(QrDiff(mine, bbc4M), 0, "modules that differ from the published code (same mask)");
            });

            // MATRIX_5_H = RQRCodeCore::QRCode.new("duncan", size: 5).modules (level H is that library's default)
            bool[,] duncan5H = QrGrid(
                "1111111001010000100010001001101111111", "1000001000111011110000100000101000001", "1011101011001011011110011001101011101",
                "1011101011010101011001110000101011101", "1011101001110100001110111111101011101", "1000001001101101101110011111101000001",
                "1111111010101010101010101010101111111", "0000000001101000001101101011100000000", "0001101101010011010100111110000001100",
                "0001010000111101010010001010101100111", "0001001011000010110010101011111000011", "1110100111100111111111000010100110101",
                "1011001101111011011001011111001110111", "1001100010001011110000101000000001001", "1111111101110010000001111011010111110",
                "1100110101100111101000010110100101100", "0110101011001001111111111001000110100", "1001110001100001100001100000011000110",
                "0100101100111111001000000110111010101", "1110110011111111011000000101111110000", "0000011100111110111101111100101110111",
                "1110110011110000011011001000111111001", "0010001001111011011100101011011001100", "1010100101101001100110111011001111010",
                "0001011100000101001111100110111011100", "1011010010000100111101101000111111101", "1111001010100100010100100010101001010",
                "1000000011001100111000001111011011000", "1011001100100010101101110000111111000", "0000000010100010001100011000100011101",
                "1111111010100010000000110111101010111", "1000001001100100011111001101100011011", "1011101010010110011110101100111111001",
                "1011101011111100011100100100011111001", "1011101001111010000101001100110011111", "1000001001011001110001000101111101011",
                "1111111001100010101100001101101111101");
            Run("qr reference: rqrcode_core \"duncan\", version 5, level H (four blocks of two sizes)", () =>
            {
                QrRead q = ReadQr(duncan5H);
                Check(q.AllOk, "the reader accepts the published code");
                Eq(q.Text, "duncan", "and reads its text");
                Eq(q.Version, 5, "version");
                Eq(q.Level, 3, "level H");
                Eq(q.Blocks, 4, "four blocks woven together");
                bool[,] mine = Qr.Encode(Encoding.ASCII.GetBytes("duncan"), Qr.H, 5, q.Mask);
                Eq(QrDiff(mine, duncan5H), 0, "modules that differ from the published code (same mask)");
            });

            // Reference 2: the test of the open-source JavaScript library node-qrcode
            // (github.com/soldair/node-qrcode, test/e2e/toString.test.js, "toString utf8"):
            // QRCode.toString('http://www.google.com', { errorCorrectionLevel: 'M', type: 'utf8' })
            // Every sign is two modules, one above the other; four modules of quiet zone on every side.
            string[] google =
            {
                "                                 ",
                "                                 ",
                "    █▀▀▀▀▀█ █ ▄█  ▀ █ █▀▀▀▀▀█    ",
                "    █ ███ █ ▀█▄▀▄█ ▀▄ █ ███ █    ",
                "    █ ▀▀▀ █ ▀▄ ▄ ▄▀ █ █ ▀▀▀ █    ",
                "    ▀▀▀▀▀▀▀ ▀ ▀ █▄▀ █ ▀▀▀▀▀▀▀    ",
                "    ▀▄ ▀▀▀▀█▀▀█▄ ▄█▄▀█ ▄█▄██▀    ",
                "    █▄ ▄▀▀▀▄▄█ █▀▀▄█▀ ▀█ █▄▄█    ",
                "    █▄ ▄█▄▀█▄▄  ▀ ▄██▀▀ ▄  ▄▀    ",
                "    █▀▄▄▄▄▀▀█▀▀█▀▀▀█ ▀ ▄█▀█▀█    ",
                "    ▀ ▀▀▀▀▀▀███▄▄▄▀ █▀▀▀█ ▀█     ",
                "    █▀▀▀▀▀█ █▀█▀▄ ▄▄█ ▀ █▀ ▄█    ",
                "    █ ███ █ █ █ ▀▀██▀███▀█ ██    ",
                "    █ ▀▀▀ █  █▀ ▀ █ ▀▀▄██ ███    ",
                "    ▀▀▀▀▀▀▀ ▀▀▀  ▀▀ ▀    ▀  ▀    ",
                "                                 ",
                "                                 ",
            };
            Run("qr reference: node-qrcode 'http://www.google.com', version 2, level M", () =>
            {
                var g = new bool[25, 25];
                bool quiet = true;
                for (int line = 0; line < google.Length; line++)
                    for (int c = 0; c < 33; c++)
                    {
                        char ch = google[line][c];
                        bool top = ch == '█' || ch == '▀', bottom = ch == '█' || ch == '▄';
                        for (int half = 0; half < 2; half++)
                        {
                            int r = line * 2 + half - 4, col = c - 4;
                            bool on = half == 0 ? top : bottom;
                            if (r >= 0 && r < 25 && col >= 0 && col < 25) g[r, col] = on;
                            else if (on) quiet = false;
                        }
                    }
                Check(quiet, "the published picture has four light modules around the code");
                QrRead q = ReadQr(g);
                Check(q.AllOk, "the reader accepts the published code");
                Eq(q.Text, "http://www.google.com", "and reads its text");
                Eq(q.Version, 2, "version");
                Eq(q.Level, 1, "level M");
                bool[,] mine = Qr.Encode(Encoding.ASCII.GetBytes("http://www.google.com"), Qr.M, 1, q.Mask);
                Eq(QrDiff(mine, g), 0, "modules that differ from the published code (same mask)");
            });
        }

        // ====================================================================== the count line

        private static void NoteCountTests()
        {
            Run("count: words", () =>
            {
                Eq(NoteCount.Words(""), 0, "nothing");
                Eq(NoteCount.Words(null), 0, "null");
                Eq(NoteCount.Words("   \r\n\t "), 0, "only blanks");
                Eq(NoteCount.Words("hello"), 1, "one");
                Eq(NoteCount.Words("hello   big    world"), 3, "several blanks between words");
                Eq(NoteCount.Words("  hello world  "), 2, "blanks at both ends");
                Eq(NoteCount.Words("one\ntwo\r\nthree\n\n\nfour"), 4, "new lines");
                Eq(NoteCount.Words("tab\tseparated\twords"), 3, "tabs");
                Eq(NoteCount.Words("don't e-mail 3.5 x²"), 4, "marks inside a word do not split it");
                Eq(NoteCount.Words("- 3 focus sessions before lunch"), 5, "a lone dash is no word");
                Eq(NoteCount.Words("... --- !!!"), 0, "marks alone are no words");
                Eq(NoteCount.Words("Things to try this week\n- 3 focus sessions before lunch\n- stretch at every eye break\n- new playlist for late study"), 20, "the sample note");
                Eq(NoteCount.Words("Привет, как дела?"), 3, "Russian");
                Eq(NoteCount.Words("مرحبا بالعالم"), 2, "Arabic");
                Eq(NoteCount.Words("안녕하세요 세계"), 2, "Korean (written with blanks)");
                Eq(NoteCount.Words("你好世界"), 4, "Chinese: every sign counts");
                Eq(NoteCount.Words("こんにちは 世界"), 7, "Japanese: every sign counts");
                Eq(NoteCount.Words("hello 世界 ok"), 4, "mixed");
                Eq(NoteCount.Words("😀 😀"), 0, "pictures are no words");
                Eq(NoteCount.Words("nice 😀 day"), 2, "pictures between words");
                Eq(NoteCount.Words("𝒜𝒷 x"), 2, "letters outside the basic plane");
                Eq(NoteCount.Words("a" + (char)0xA0 + "b"), 2, "a non-breaking blank separates");
            });

            Run("count: characters", () =>
            {
                Eq(NoteCount.Characters(""), 0, "nothing");
                Eq(NoteCount.Characters(null), 0, "null");
                Eq(NoteCount.Characters("hello"), 5, "letters");
                Eq(NoteCount.Characters("a b  c"), 6, "blanks count");
                Eq(NoteCount.Characters("ab\r\ncd\nef\r"), 6, "line breaks do not");
                Eq(NoteCount.Characters("\n\n\n"), 0, "only line breaks");
                Eq(NoteCount.Characters("😀"), 1, "a sign of two halves counts once");
                Eq(NoteCount.Characters("a😀b"), 3, "between letters too");
                Eq(NoteCount.Characters("你好"), 2, "Chinese");
                Eq(NoteCount.Characters("\uD83D"), 1, "half a sign alone still counts once");
                Eq(NoteCount.Characters("tab\there"), 8, "a tab counts");
            });

            Run("count: the line", () =>
            {
                Eq(NoteCount.Line(""), "0 words · 0 characters", "empty");
                Eq(NoteCount.Line(null), "0 words · 0 characters", "null");
                Eq(NoteCount.Line("a"), "1 word · 1 character", "one and one");
                Eq(NoteCount.Line("hi you"), "2 words · 6 characters", "two words");
                Eq(NoteCount.Line("Things to try this week\n- 3 focus sessions before lunch\n- stretch at every eye break\n- new playlist for late study"), "20 words · 111 characters", "the sample note");
                var sb = new StringBuilder();
                for (int i = 0; i < 1204; i++) sb.Append("word ");
                Eq(NoteCount.Line(sb.ToString()), "1,204 words · 6,020 characters", "thousands are grouped");
            });
        }

        // ====================================================================== the notepad

        private static void NotebookTests()
        {
            Run("notebook: a new one", () =>
            {
                var book = new Notebook();
                Eq(book.Pages.Count, 1, "one note");
                Eq(book.Current.Name, "Notes", "named Notes");
                Eq(book.Current.Text, "", "empty");
                Eq(book.Open, 0, "open");
                Check(book.CanAdd, "room for more");
                Check(!book.OldTaken, "the old notepad was not looked at yet");
            });

            Run("notebook: add, open, delete", () =>
            {
                var book = new Notebook();
                book.Current.Text = "first";
                Check(book.Add(), "add");
                Eq(book.Pages.Count, 2, "two");
                Eq(book.Open, 1, "the new one is open");
                Eq(book.Current.Name, "Note 2", "its name");
                Eq(book.Current.Text, "", "it is empty");
                book.Current.Text = "second";
                Check(book.Add(), "add again");
                Eq(book.Current.Name, "Note 3", "Note 3");
                Check(book.OpenAt(0), "open the first");
                Eq(book.Current.Text, "first", "its text");
                Check(!book.OpenAt(0), "opening the open one changes nothing");
                Check(!book.OpenAt(-1) && !book.OpenAt(3), "there is no such note");
                Check(book.Delete(1), "delete the middle one");
                Eq(book.Pages.Count, 2, "two left");
                Eq(book.Pages[1].Name, "Note 3", "the third moved up");
                Eq(book.Open, 0, "the first is still open");
                Check(book.Add(), "add after a delete");
                Eq(book.Current.Name, "Note 2", "a free name is found when the number is taken");
                Check(book.Delete(2), "delete the open, last one");
                Eq(book.Open, 1, "the one before it opens");
                Check(book.Delete(0), "delete the first while the second is open");
                Eq(book.Open, 0, "the open note stays the open note");
                Eq(book.Current.Name, "Note 3", "it is still the same note");
                Check(!book.Delete(0), "the last note cannot be deleted");
                Check(!book.Delete(5) && !book.Delete(-1), "there is no such note to delete");
                Eq(book.Pages.Count, 1, "one left");
            });

            Run("notebook: deleting the open first note opens another note at the same place", () =>
            {
                // The view tells the note it shows by the note itself, not by its place: here the place stays 0, the
                // note changes. A view that compared places would keep the deleted text and write it over this note.
                var book = new Notebook();
                book.Current.Text = "deleted text";
                book.Add();
                book.Current.Text = "keep me";
                Check(book.OpenAt(0), "the first is open");
                NotePage shown = book.Current;
                Check(book.Delete(0), "delete it");
                Eq(book.Open, 0, "the place is the same");
                Check(!ReferenceEquals(book.Current, shown), "the note is not");
                Eq(book.Current.Text, "keep me", "the note that is open now still holds its own text");
            });

            Run("notebook: twelve is the most", () =>
            {
                var book = new Notebook();
                for (int i = 1; i < Notebook.MaxPages; i++) Check(book.Add(), "note " + (i + 1));
                Eq(book.Pages.Count, 12, "twelve");
                Check(!book.CanAdd, "no room");
                Check(!book.Add(), "a thirteenth is refused");
                Eq(book.Pages.Count, 12, "still twelve");
                var names = new HashSet<string>();
                foreach (NotePage p in book.Pages) names.Add(p.Name);
                Eq(names.Count, 12, "twelve different names");
                Eq(book.Pages[11].Name, "Note 12", "the last one's name");
            });

            Run("notebook: names", () =>
            {
                Eq(Notebook.CleanName("  Ideas  "), "Ideas", "blanks at the ends go");
                Eq(Notebook.CleanName("Class\r\nnotes\t2"), "Class notes 2", "one line, single blanks");
                Eq(Notebook.CleanName("a    b"), "a b", "several blanks become one");
                Eq(Notebook.CleanName(""), null, "empty");
                Eq(Notebook.CleanName("  \t\n "), null, "only blanks");
                Eq(Notebook.CleanName(null), null, "null");
                Eq(Notebook.CleanName("\u0001\u0002"), null, "only control signs");
                Eq(Notebook.CleanName("abcdefghijklmnopqrstuvwxyz"), "abcdefghijklmnopqrst", "at most 20 letters");
                Eq(Notebook.CleanName("abcdefghijklmnopqrs😀z"), "abcdefghijklmnopqrs", "never half a sign at the cut");
                Eq(Notebook.CleanName("abcdefghijklmnopqr😀z"), "abcdefghijklmnopqr😀", "a whole sign at the cut stays");
                Eq(Notebook.CleanName("abcdefghijklmnopqrs tuv"), "abcdefghijklmnopqrs", "no blank at the cut");
                Eq(Notebook.CleanName("Mathe · Übung"), "Mathe · Übung", "other letters stay");

                var book = new Notebook();
                book.Add();
                Eq(book.NameProblem(1, "Ideas"), null, "a free name");
                Eq(book.NameProblem(1, "  "), "Give the note a name", "an empty name");
                Eq(book.NameProblem(1, "notes"), "Another note has this name", "a name another note has (large or small letters)");
                Eq(book.NameProblem(0, "NOTES"), null, "its own name in other letters is fine");
                Check(book.Rename(1, "  Ideas "), "rename");
                Eq(book.Pages[1].Name, "Ideas", "the clean name is kept");
                Check(!book.Rename(1, "Notes"), "a taken name is refused");
                Check(!book.Rename(1, ""), "an empty name is refused");
                Check(!book.Rename(7, "x") && !book.Rename(-1, "x"), "there is no such note");
                Eq(book.Pages[1].Name, "Ideas", "the name stayed");
                Eq(book.FreeName("Ideas"), "Ideas 2", "a second Ideas");
                Eq(book.FreeName("Shopping"), "Shopping", "a free name stays");
                Eq(book.FreeName(""), "Notes 2", "no name: Notes, counted up");
                book.Rename(1, "abcdefghijklmnopqrst");
                Eq(book.FreeName("abcdefghijklmnopqrst"), "abcdefghijklmnopqr 2", "a long name makes room for its number");
            });

            Run("notebook: a store with gaps is repaired, and no text is dropped", () =>
            {
                var book = new Notebook { Pages = null, Open = 9, Version = 0 };
                book.Normalize();
                Eq(book.Pages.Count, 1, "no notes: one empty note");
                Eq(book.Open, 0, "open");
                Eq(book.Version, 1, "version");

                book = new Notebook { Open = -3 };
                book.Pages = new List<NotePage> { null, new NotePage { Name = null, Text = "kept" }, new NotePage { Name = "  ", Text = null }, new NotePage { Name = "x\ny", Text = "also kept" } };
                book.Normalize();
                Eq(book.Pages.Count, 3, "the empty slot goes, the notes stay");
                Eq(book.Pages[0].Text, "kept", "text 1");
                Eq(book.Pages[0].Name, "Notes", "a note without a name gets one");
                Eq(book.Pages[1].Text, "", "a note without text is empty");
                Eq(book.Pages[1].Name, "Note 2", "and gets a name");
                Eq(book.Pages[2].Name, "x y", "a name of two lines becomes one");
                Eq(book.Pages[2].Text, "also kept", "text 3");
                Eq(book.Open, 0, "open");

                book = new Notebook();
                for (int i = 0; i < 20; i++) book.Pages.Add(new NotePage { Name = "N" + i, Text = "text " + i });
                book.Normalize();
                Eq(book.Pages.Count, 21, "more than twelve notes in a store are all kept");
                Check(!book.CanAdd, "but no more can be added");
            });
        }

        private static string NewNotebookDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "FFNotebook_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>A text with everything that could trip a store: controls, quotes, other scripts, signs of two halves.</summary>
        private static string TrickyText()
        {
            var sb = new StringBuilder("Line one\r\nLine two\nLine three\rTabs\t\tend \"quoted\" back\\slash </tag> {json: [1,2]} 100% &amp; ");
            for (int c = 1; c < 0x300; c++) sb.Append((char)c);
            foreach (int c in new[] { 0x2028, 0x2029, 0xFEFF, 0xFFFD, 0xFFFE, 0xFFFF }) sb.Append((char)c);
            sb.Append(" 日本語 한국어 Ελληνικά العربية עברית 😀🌲𝒜 trailing blanks   \r\n\r\n");
            return sb.ToString();
        }

        private static void NotebookStoreTests()
        {
            Run("notebook store: several notes come back letter for letter", () =>
            {
                string dir = NewNotebookDir();
                try
                {
                    string path = Path.Combine(dir, Notebook.FileName);
                    var book = new Notebook { OldTaken = true };
                    book.Current.Text = TrickyText();
                    book.Add();
                    book.Current.Text = "";
                    book.Add();
                    book.Rename(2, "Übung · 3");
                    book.Current.Text = new string('é', 100000);
                    book.OpenAt(1);
                    book.Save(path);
                    Notebook back = Notebook.Load(path);
                    Check(back != null, "it loads");
                    Eq(back.Pages.Count, 3, "three notes");
                    Check(string.Equals(back.Pages[0].Text, TrickyText(), StringComparison.Ordinal), "the tricky text is the same, letter for letter");
                    Eq(back.Pages[0].Text.Length, TrickyText().Length, "and as long");
                    Eq(back.Pages[1].Text, "", "the empty note");
                    Eq(back.Pages[2].Text.Length, 100000, "the long note");
                    Check(back.Pages[2].Text == new string('é', 100000), "the long note, letter for letter");
                    Eq(back.Pages[2].Name, "Übung · 3", "a name with other letters");
                    Eq(back.Open, 1, "the open note");
                    Check(back.OldTaken, "the mark that the old notepad was taken in");
                    Eq(back.Version, 1, "version");
                    // a second save keeps the one before as a backup
                    back.Pages[1].Text = "changed";
                    back.Save(path);
                    Check(File.Exists(path + ".bak"), "one backup is kept");
                    Check(!File.Exists(path + ".tmp"), "no half-written file is left");
                    Eq(Notebook.Load(path).Pages[1].Text, "changed", "the change is stored");
                }
                finally { Directory.Delete(dir, true); }
            });

            Run("notebook store: what cannot be written as text does not stop a save", () =>
            {
                string dir = NewNotebookDir();
                try
                {
                    string path = Path.Combine(dir, Notebook.FileName);
                    var book = new Notebook { OldTaken = true };
                    book.Current.Text = "before \uD83D after \0 end"; // half a sign and a zero sign
                    book.Save(path);
                    Notebook back = Notebook.Load(path);
                    Check(back != null, "it loads");
                    Check(back.Current.Text.StartsWith("before ", StringComparison.Ordinal) && back.Current.Text.EndsWith(" end", StringComparison.Ordinal), "the text around the odd signs is there");
                    Check(back.Current.Text.IndexOf(" after ", StringComparison.Ordinal) > 0, "and between them");
                    Check(back.Current.Text.IndexOf('\0') > 0, "the zero sign too");
                }
                finally { Directory.Delete(dir, true); }
            });

            Run("notebook migration: the old note becomes the first note", () =>
            {
                string dir = NewNotebookDir();
                try
                {
                    string store = Path.Combine(dir, Notebook.FileName), old = Path.Combine(dir, Notebook.OldFileName);
                    string text = "Things to try this week\r\n- 3 focus sessions before lunch\n\n  indented · ñ 日本語 😀\ttab   \r\n";
                    File.WriteAllText(old, text, new UTF8Encoding(false));
                    byte[] oldBytes = File.ReadAllBytes(old);
                    DateTime oldStamp = File.GetLastWriteTimeUtc(old);

                    bool write;
                    Notebook book = Notebook.Start(store, old, out write);
                    Check(write, "the store must be written now");
                    Check(!File.Exists(store), "Start itself writes nothing");
                    Eq(book.Pages.Count, 1, "one note");
                    Eq(book.Current.Name, "Notes", "named Notes");
                    Check(string.Equals(book.Current.Text, text, StringComparison.Ordinal), "with every letter of the old text");
                    Check(book.OldTaken, "marked as taken in");

                    // the app is closed before the store was written: the next start does it all again
                    bool write2;
                    Notebook again = Notebook.Start(store, old, out write2);
                    Check(write2 && again.Current.Text == text, "closed before the save: the next start takes the old note in again");

                    // a half-written temporary file from a save that was cut off does not get in the way
                    File.WriteAllText(store + ".tmp", "{\"Pages\":[{\"Name\":\"Notes\",\"Text\":\"Things to tr");
                    bool write3;
                    Notebook third = Notebook.Start(store, old, out write3);
                    Check(write3 && third.Current.Text == text, "closed in the middle of the save: the next start takes the old note in again");
                    third.Save(store);
                    Check(File.Exists(store), "the store is written");
                    Check(!File.Exists(store + ".tmp"), "the half-written file is gone");

                    // from now on the store counts, and the old file is never read again
                    bool write4;
                    Notebook fromStore = Notebook.Start(store, old, out write4);
                    Check(!write4, "nothing to write at the next start");
                    Check(string.Equals(fromStore.Current.Text, text, StringComparison.Ordinal), "the store holds every letter");
                    fromStore.Current.Text = "";
                    fromStore.Add();
                    fromStore.Current.Text = "a new note";
                    fromStore.Save(store);
                    bool write5;
                    Notebook later = Notebook.Start(store, old, out write5);
                    Check(!write5, "still nothing to write");
                    Eq(later.Pages.Count, 2, "two notes");
                    Eq(later.Pages[0].Text, "", "a note that was emptied stays empty: the old text does not come back");
                    Eq(later.Pages[1].Text, "a new note", "the new note");

                    Check(File.Exists(old), "the old file is still there");
                    Eq(BitConverter.ToString(File.ReadAllBytes(old)), BitConverter.ToString(oldBytes), "with the same bytes");
                    Eq(File.GetLastWriteTimeUtc(old), oldStamp, "and it was never written to");
                }
                finally { Directory.Delete(dir, true); }
            });

            Run("notebook migration: empty, missing, large and damaged old files", () =>
            {
                string dir = NewNotebookDir();
                try
                {
                    string store = Path.Combine(dir, Notebook.FileName), old = Path.Combine(dir, Notebook.OldFileName);
                    bool write;

                    // missing: a new installation
                    Notebook book = Notebook.Start(store, old, out write);
                    Check(!write, "missing: nothing to write");
                    Check(book.OldTaken, "missing: there is nothing to take in later");
                    Eq(book.Pages.Count, 1, "missing: one note");
                    Eq(book.Current.Text, "", "missing: empty");
                    Eq(book.Current.Name, "Notes", "missing: named Notes");
                    Check(!File.Exists(store) && !File.Exists(old), "missing: no file is made by starting");
                    Eq(Notebook.Start(store, null, out write).Pages.Count, 1, "no old path at all");

                    // empty
                    File.WriteAllBytes(old, new byte[0]);
                    book = Notebook.Start(store, old, out write);
                    Check(write, "empty: the store is written, so the question is settled");
                    Eq(book.Current.Text, "", "empty: an empty note");
                    Eq(book.Pages.Count, 1, "empty: one note");
                    Eq(new FileInfo(old).Length, 0L, "empty: the old file stays as it is");

                    // large: three times what the box lets you type
                    var sb = new StringBuilder();
                    for (int i = 0; sb.Length < 300000; i++) sb.Append("Line ").Append(i).Append(" · ñ 日本語\r\n");
                    string large = sb.ToString();
                    File.WriteAllText(old, large, new UTF8Encoding(false));
                    book = Notebook.Start(store, old, out write);
                    Eq(book.Current.Text.Length, large.Length, "large: not one letter is cut off");
                    Check(string.Equals(book.Current.Text, large, StringComparison.Ordinal), "large: letter for letter");
                    book.Save(store);
                    Check(string.Equals(Notebook.Load(store).Current.Text, large, StringComparison.Ordinal), "large: and it comes back from the store");
                    File.Delete(store);
                    File.Delete(store + ".bak");

                    // with a byte order mark, as some editors save it: read as before (the mark is not text)
                    File.WriteAllText(old, "with a mark", new UTF8Encoding(true));
                    Eq(Notebook.Start(store, old, out write).Current.Text, "with a mark", "a file with a byte order mark");

                    // damaged: bytes that are no text. Read as the old code read them: nothing throws, the rest stays.
                    byte[] damaged = { (byte)'o', (byte)'k', 0xFF, 0xFE, 0xC3, (byte)' ', (byte)'e', (byte)'n', (byte)'d', 0x00, (byte)'!' };
                    File.WriteAllBytes(old, damaged);
                    book = Notebook.Start(store, old, out write);
                    Check(write, "damaged: taken in");
                    Check(book.Current.Text.StartsWith("ok", StringComparison.Ordinal) && book.Current.Text.EndsWith("end\0!", StringComparison.Ordinal), "damaged: what can be read is kept");
                    Eq(book.Current.Text, File.ReadAllText(old, Encoding.UTF8), "damaged: exactly what the old code would have shown");
                    book.Save(store);
                    Eq(Notebook.Load(store).Current.Text, book.Current.Text, "damaged: and it is stored like that");
                    Eq(BitConverter.ToString(File.ReadAllBytes(old)), BitConverter.ToString(damaged), "damaged: the old file keeps its bytes");
                }
                finally { Directory.Delete(dir, true); }
            });

            Run("notebook migration: the old file cannot be read right now", () =>
            {
                string dir = NewNotebookDir();
                try
                {
                    string store = Path.Combine(dir, Notebook.FileName), old = Path.Combine(dir, Notebook.OldFileName);
                    File.WriteAllText(old, "locked text", new UTF8Encoding(false));
                    bool write;
                    Notebook book;
                    using (new FileStream(old, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                        book = Notebook.Start(store, old, out write);
                        Check(!write, "nothing to write yet");
                        Check(!book.OldTaken, "the old notepad is not marked as taken in");
                        Eq(book.Current.Text, "", "an empty note for now");
                    }
                    // the owner writes something meanwhile, in two notes
                    book.Current.Text = "written meanwhile";
                    book.Add();
                    book.Current.Text = "second";
                    book.Save(store);
                    // next start: the old file can be read again
                    Notebook next = Notebook.Start(store, old, out write);
                    Check(write, "now it is taken in");
                    Eq(next.Pages.Count, 3, "three notes: nothing was overwritten");
                    Eq(next.Pages[0].Text, "locked text", "the old text is the first note");
                    Eq(next.Pages[0].Name, "Notes 2", "under a free name");
                    Eq(next.Pages[1].Text, "written meanwhile", "what was written meanwhile stays");
                    Eq(next.Pages[2].Text, "second", "all of it");
                    Eq(next.Open, 0, "the old text is shown");
                    Check(next.OldTaken, "marked as taken in");
                    Eq(File.ReadAllText(old), "locked text", "the old file is as it was");
                }
                finally { Directory.Delete(dir, true); }
            });

            Run("notebook store: a damaged store", () =>
            {
                string dir = NewNotebookDir();
                try
                {
                    string store = Path.Combine(dir, Notebook.FileName), old = Path.Combine(dir, Notebook.OldFileName);
                    var book = new Notebook { OldTaken = true };
                    book.Current.Text = "version one";
                    book.Save(store);
                    book.Current.Text = "version two";
                    book.Save(store);
                    // the store is cut off in the middle: the backup (the save before) is used
                    byte[] bytes = File.ReadAllBytes(store);
                    var half = new byte[bytes.Length / 2];
                    Array.Copy(bytes, half, half.Length);
                    File.WriteAllBytes(store, half);
                    bool write;
                    Notebook back = Notebook.Start(store, old, out write);
                    Eq(back.Current.Text, "version one", "a cut-off store: the backup is used");
                    Check(!write, "nothing new to write");

                    // store and backup both unreadable, and the old notepad is still there: it is taken in again
                    File.WriteAllText(store, "not a store");
                    File.WriteAllText(store + ".bak", "{ broken");
                    File.WriteAllText(old, "from the old notepad", new UTF8Encoding(false));
                    back = Notebook.Start(store, old, out write);
                    Eq(back.Current.Text, "from the old notepad", "both unreadable: the old notepad is taken in");
                    Check(write, "and must be written");
                    Eq(File.ReadAllText(store + ".damaged"), "not a store", "the unreadable store is put aside before a new one replaces it");
                    back.Save(store);
                    Eq(Notebook.Load(store).Current.Text, "from the old notepad", "the new store");

                    // unreadable and no old notepad: an empty notepad, nothing thrown
                    File.Delete(old);
                    File.WriteAllBytes(store, new byte[] { 0, 1, 2, 3 });
                    File.Delete(store + ".bak");
                    back = Notebook.Start(store, old, out write);
                    Eq(back.Pages.Count, 1, "rubbish: one empty note");
                    Eq(back.Current.Text, "", "rubbish: empty");
                    Eq(Notebook.Load(Path.Combine(dir, "no-such-file.json")), null, "a missing store is null");

                    // a store someone edited by hand
                    File.WriteAllText(store, "{\"Open\":5,\"Pages\":[{\"Name\":\"\",\"Text\":\"hand made\"},null,{\"Text\":\"two\"}]}");
                    back = Notebook.Load(store);
                    Eq(back.Pages.Count, 2, "hand edited: both notes");
                    Eq(back.Pages[0].Text, "hand made", "hand edited: text 1");
                    Eq(back.Pages[0].Name, "Notes", "hand edited: a name is given");
                    Eq(back.Pages[1].Text, "two", "hand edited: text 2");
                    Eq(back.Open, 0, "hand edited: a note that exists is open");
                }
                finally { Directory.Delete(dir, true); }
            });
        }

        // ====================================================================== test runs, and how a code is drawn

        private static void ClipTestRunTests()
        {
            Run("test runs: the facts are made up, never read from the PC", () =>
            {
                PasteFacts f = ClipPaste.Sample(null, false, true, false);
                Check(f.TestRun, "a test run");
                PastePlan p = ClipPaste.Decide(f);
                Eq(p.Step, PasteStep.Paste, "default: an ordinary program in front gets the paste");
                Check(p.Dry, "and the plan is dry");
                Eq(ClipPaste.Decide(ClipPaste.Sample("app", false, true, true)).Step, PasteStep.GiveBackThenPaste, "our search had the keyboard: it goes back first");
                Eq(ClipPaste.Decide(ClipPaste.Sample("game", false, true, false)).Why, PasteWhy.Game, "game");
                Eq(ClipPaste.Decide(ClipPaste.Sample("full", false, true, false)).Why, PasteWhy.FullScreen, "full screen");
                Eq(ClipPaste.Decide(ClipPaste.Sample("admin", false, true, false)).Why, PasteWhy.Admin, "administrator");
                Eq(ClipPaste.Decide(ClipPaste.Sample("unknown", false, true, false)).Why, PasteWhy.AdminUnknown, "rights unknown");
                Eq(ClipPaste.Decide(ClipPaste.Sample("none", false, true, false)).Why, PasteWhy.NoWindow, "no window");
                Eq(ClipPaste.Decide(ClipPaste.Sample("key", false, true, false)).Why, PasteWhy.KeyHeld, "a key held");
                Eq(ClipPaste.Decide(ClipPaste.Sample("GAME ", false, true, false)).Why, PasteWhy.Game, "large letters and blanks");
                Eq(ClipPaste.Decide(ClipPaste.Sample("app", true, true, false)).Why, PasteWhy.Asked, "only copy");
                Eq(ClipPaste.Decide(ClipPaste.Sample("app", false, false, false)).Why, PasteWhy.SettingOff, "setting off");
                foreach (string k in new[] { "app", "game", "full", "admin", "unknown", "none", "key", "other" })
                    for (int bits = 0; bits < 8; bits++)
                        Check(ClipPaste.Decide(ClipPaste.Sample(k, (bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0)).Dry, "every made-up plan is dry: " + k + " " + bits);
            });

            Run("qr ink: dark modules on a light square in every style", () =>
            {
                string light, dark;
                QrInk.Pick("#F3F7E9", "#142820", out light, out dark);
                Eq(light, "#F3F7E9", "the light one is the square");
                Eq(dark, "#142820", "the dark one the modules");
                QrInk.Pick("#142820", "#F3F7E9", out light, out dark);
                Eq(light, "#F3F7E9", "either order");
                foreach (string style in Looks.Styles)
                    foreach (string accent in Looks.Accents)
                    {
                        StylePalette p = Looks.PaletteOf(style, accent);
                        QrInk.Pick(p.Cream, p.OnAccent, out light, out dark);
                        Check(Looks.Luminance(light) > 0.6, style + "/" + accent + ": the square is light");
                        Check(Looks.Luminance(dark) < 0.1, style + "/" + accent + ": the modules are dark");
                        Check(Looks.Contrast(dark, light) >= 7, style + "/" + accent + ": strong contrast");
                    }
            });

            Run("qr ink: the size of a module", () =>
            {
                Eq(QrInk.QuietZone, 4, "four modules of quiet zone");
                Eq(QrInk.ModulePx(21), 6, "version 1: 6 px");
                Eq(QrInk.ModulePx(25), 6, "version 2: 6 px");
                Eq(QrInk.ModulePx(33), 4, "version 4: 4 px");
                Eq(QrInk.ModulePx(37), 4, "version 5: 4 px");
                Eq(QrInk.ModulePx(57), 3, "version 10: never under 3 px");
                Eq(QrInk.ModulePx(69), 3, "version 13: 3 px");
                for (int v = 1; v <= Qr.MaxVersion; v++)
                {
                    int n = Qr.Size(v), side = (n + 2 * QrInk.QuietZone) * QrInk.ModulePx(n);
                    Check(side <= 240, "version " + v + ": the square fits the view (" + side + " px)");
                    Check(QrInk.ModulePx(n) >= 3, "version " + v + ": a phone can still tell the modules apart");
                }
            });
        }
    }
}
