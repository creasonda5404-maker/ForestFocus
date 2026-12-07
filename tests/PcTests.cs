using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        /// <summary>A stand-in for the monitors: answers from a script and writes down everything it was asked.</summary>
        private sealed class FakeMonitors : IMonitorControl
        {
            public readonly List<MonitorLevel> List = new List<MonitorLevel>();
            public readonly List<string> Asked = new List<string>(), Sets = new List<string>();
            public readonly HashSet<string> Refuses = new HashSet<string>();
            public bool NoAnswer;

            public FakeMonitors Add(string id, string name, bool ok, int min, int max, int current)
            {
                List.Add(new MonitorLevel { Id = id, Name = name, Ok = ok, Min = min, Max = max, Current = current });
                return this;
            }

            public List<MonitorLevel> Read(ICollection<string> skip)
            {
                if (NoAnswer) return null;
                var answer = new List<MonitorLevel>();
                foreach (MonitorLevel m in List)
                {
                    if (skip.Contains(m.Id)) continue;
                    Asked.Add(m.Id);
                    answer.Add(new MonitorLevel { Id = m.Id, Name = m.Name, Ok = m.Ok, Min = m.Min, Max = m.Max, Current = m.Current });
                }
                return answer;
            }

            public bool Set(string id, int raw)
            {
                Sets.Add(id + "=" + raw);
                if (Refuses.Contains(id)) return false;
                foreach (MonitorLevel m in List) if (m.Id == id) m.Current = raw;
                return true;
            }
        }

        private static KeyValuePair<string, long> Proc(string name, long mb) { return new KeyValuePair<string, long>(name, mb * 1024L * 1024); }

        /// <summary>Unit tests of: brightness, disks and top programs.</summary>
        private static void PcTests()
        {
            const long Mb = 1024L * 1024, Gb = 1024L * 1024 * 1024;

            Run("pc: sizes as text", () =>
            {
                Eq(SizeText.Of(412 * Gb), "412 GB", "whole numbers from 10 up");
                Eq(SizeText.Of(931 * Gb), "931 GB", "a 1 TB disk as Windows counts it");
                Eq(SizeText.Of((long)(9.5 * Gb)), "9.5 GB", "one decimal under 10");
                Eq(SizeText.Of((long)(2.14 * Gb)), "2.1 GB", "rounded to one decimal");
                Eq(SizeText.Of((long)(9.96 * Gb)), "10 GB", "9.96 is 10, not 10.0");
                Eq(SizeText.Of(10 * Gb), "10 GB", "exactly ten");
                Eq(SizeText.Of(1863 * Gb), "1.8 TB", "terabytes");
                Eq(SizeText.Of(12 * 1024 * Gb), "12 TB", "big terabytes");
                Eq(SizeText.Of(640 * Mb), "640 MB", "megabytes");
                Eq(SizeText.Of((long)(9.4 * Mb)), "9.4 MB", "small megabytes");
                Eq(SizeText.Of(999 * Mb), "999 MB", "three digits stay");
                Eq(SizeText.Of(1000 * Mb), "1.0 GB", "four digits never show");
                Eq(SizeText.Of(1023 * Gb), "1.0 TB", "nor in GB");
                Eq(SizeText.Of(1024 * Mb), "1.0 GB", "one gigabyte");
                Eq(SizeText.Of(0), "0 MB", "nothing");
                Eq(SizeText.Of(-5), "0 MB", "less than nothing");
                Eq(SizeText.Of(1), "0.1 MB", "a few bytes are not nothing");
                CultureInfo was = CultureInfo.CurrentCulture;
                try
                {
                    System.Threading.Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                    Eq(SizeText.Of((long)(9.5 * Gb)), "9.5 GB", "a point also where the PC writes a comma");
                }
                finally { System.Threading.Thread.CurrentThread.CurrentCulture = was; }
            });

            Run("pc: a disk's row", () =>
            {
                var c = new DiskInfo { Name = @"C:\", FreeBytes = 412 * Gb, TotalBytes = 931 * Gb };
                var e = new DiskInfo { Name = @"E:\", FreeBytes = 18 * Gb, TotalBytes = 465 * Gb };
                Eq(DiskText.Letter(@"C:\"), "C:", "the letter");
                Eq(DiskText.Letter("d"), "D:", "a small letter");
                Eq(DiskText.Letter(""), "?", "no name");
                Eq(DiskText.Letter(null), "?", "null");
                Eq(DiskText.Letter(@"\\server\share"), "?", "a network path has no letter");
                Eq(DiskText.Line(c), "412 GB free of 931 GB", "the words");
                Eq(DiskText.Line(e), "Only 18 GB free of 465 GB", "a low disk says so in words");
                Eq(DiskText.Line(null), "", "no disk");
                Check(!DiskText.IsLow(c), "44% free is not low");
                Check(DiskText.IsLow(e), "4% free is low");
                Check(!DiskText.IsLow(new DiskInfo { Name = "F:", FreeBytes = 10 * Gb, TotalBytes = 100 * Gb }), "exactly 10% free is not low");
                Check(DiskText.IsLow(new DiskInfo { Name = "F:", FreeBytes = 10 * Gb - 1, TotalBytes = 100 * Gb }), "just under 10% is");
                Check(DiskText.IsLow(new DiskInfo { Name = "F:", FreeBytes = 0, TotalBytes = 100 * Gb }), "a full disk is low");
                Check(!DiskText.IsLow(new DiskInfo { Name = "F:", FreeBytes = 0, TotalBytes = 0 }) && !DiskText.IsLow(null), "a disk without a size is not low");
                Check(Math.Abs(DiskText.Used(c) - (1 - 412.0 / 931)) < 1e-9, "the bar shows what is used");
                Eq(DiskText.Used(new DiskInfo { Name = "F:", FreeBytes = 200 * Gb, TotalBytes = 100 * Gb }), 0.0, "never below empty");
                Eq(DiskText.Used(new DiskInfo { Name = "F:", FreeBytes = -5, TotalBytes = 100 * Gb }), 1.0, "never above full");
                Eq(DiskText.Used(null), 0.0, "no disk, no bar");
                Eq(DiskText.Tip(c), "C: is 56% full", "the tooltip");
                Eq(DiskText.Tip(e), "E: is almost full (96%)", "the tooltip of a low disk");
            });

            Run("pc: the list of disks", () =>
            {
                var raw = new List<DiskInfo>
                {
                    new DiskInfo { Name = @"D:\", FreeBytes = 5 * Gb, TotalBytes = 10 * Gb },
                    null,
                    new DiskInfo { Name = @"C:\", FreeBytes = 50 * Gb, TotalBytes = 20 * Gb },
                    new DiskInfo { Name = @"E:\", FreeBytes = 0, TotalBytes = 0 },
                    new DiskInfo { Name = "", FreeBytes = 1, TotalBytes = 2 },
                };
                List<DiskInfo> rows = DiskText.Rows(raw);
                Eq(rows.Count, 2, "no gaps, no disk without a size, no disk without a letter");
                Eq(rows[0].Name + rows[1].Name, @"C:\D:\", "by letter");
                Eq(rows[0].FreeBytes, 20 * Gb, "free is never more than the size");
                Eq(raw[2].FreeBytes, 50 * Gb, "the list it was given is left as it was");
                Eq(DiskText.Rows(null).Count, 0, "no list");
                var many = new List<DiskInfo>();
                for (char ch = 'A'; ch <= 'Z'; ch++) many.Add(new DiskInfo { Name = ch + @":\", FreeBytes = 1, TotalBytes = 2 });
                Eq(DiskText.Rows(many).Count, DiskText.MaxRows, "twelve rows at most");
            });

            Run("pc: processes are added up by program", () =>
            {
                var rows = new List<KeyValuePair<string, long>>
                {
                    Proc("chrome", 300), Proc("chrome.exe", 200), Proc("CHROME.EXE", 100),
                    Proc("Idle", 9000), Proc("System", 9000), Proc("Registry", 9000), Proc("Memory Compression", 9000), Proc("Secure System", 9000),
                    Proc("4812", 9000), Proc("", 9000), Proc(null, 9000),
                    Proc("steam", 100), Proc("steamwebhelper", 250),
                    Proc("Discord", 400),
                };
                List<ProgramUse> top = TopPrograms.Top(rows, 5);
                Eq(top.Count, 3, "three programs");
                Eq(top[0].Name, "Chrome", "the biggest first");
                Eq(top[0].Bytes, 600 * Mb, "with and without .exe, in any case: one program");
                Eq(top[0].Processes, 3, "and it knows how many processes");
                Eq(top[1].Name, "Discord", "then the next");
                Eq(top[2].Name, "Steam", "Steam and its helper are one program");
                Eq(top[2].Bytes, 350 * Mb, "added up");
                Check(TopPrograms.IsSystemRow("Idle") && TopPrograms.IsSystemRow("System") && TopPrograms.IsSystemRow("Registry"), "Windows' own rows");
                Check(TopPrograms.IsSystemRow("Memory Compression") && TopPrograms.IsSystemRow("Secure System"), "its memory rows");
                Check(TopPrograms.IsSystemRow("4812") && TopPrograms.IsSystemRow("") && TopPrograms.IsSystemRow(null), "a row without a name");
                Check(!TopPrograms.IsSystemRow("chrome") && !TopPrograms.IsSystemRow("system32helper") && !TopPrograms.IsSystemRow("7zip"), "programs are not system rows");
                Eq(TopPrograms.NameOf("chrome.exe"), "Chrome", "a name from the file name");
                Eq(TopPrograms.NameOf("svchost"), "Windows services", "a name that says more than the file name");
                Eq(TopPrograms.NameOf("explorer.EXE"), "File Explorer", "whatever the case");
                Eq(TopPrograms.NameOf("FortniteClient-Win64-Shipping"), "Fortnite", "the names the Mixer knows");
                Eq(TopPrograms.NameOf("my_cool-tool"), "My cool tool", "tidied up");
                Check(TopPrograms.NameOf(new string('x', 80)).Length <= 30, "a very long name is cut");
            });

            Run("pc: the top five, their order and ties", () =>
            {
                var rows = new List<KeyValuePair<string, long>>
                {
                    Proc("zeta", 500), Proc("alpha", 500), Proc("Beta", 500), Proc("gamma", 900), Proc("delta", 100), Proc("epsilon", 50), Proc("eta", 700),
                };
                List<ProgramUse> top = TopPrograms.Top(rows, TopPrograms.Count);
                Eq(TopPrograms.Count, 5, "five");
                Eq(top.Count, 5, "five rows");
                Eq(string.Join(",", top.ConvertAll(p => p.Name).ToArray()), "Gamma,Eta,Alpha,Beta,Zeta", "biggest first; equal sizes by name, whatever the case");
                rows.Reverse();
                Eq(string.Join(",", TopPrograms.Top(rows, 5).ConvertAll(p => p.Name).ToArray()), "Gamma,Eta,Alpha,Beta,Zeta", "the same order whichever way Windows lists them");
                Eq(TopPrograms.Top(rows, 2).Count, 2, "fewer when asked");
                Eq(TopPrograms.Top(rows, 50).Count, 7, "all when there are fewer");
                Eq(TopPrograms.Top(null, 5).Count, 0, "no list");
                Eq(TopPrograms.Top(new List<KeyValuePair<string, long>> { Proc("a", -5), Proc("a", 10) }, 5)[0].Bytes, 10 * Mb, "a size below zero counts as zero");
                Eq(TopPrograms.Tip(new ProgramUse { Name = "Chrome", Bytes = 2200 * Mb, Processes = 23 }), "Chrome uses 2.1 GB in 23 processes", "the tooltip");
                Eq(TopPrograms.Tip(new ProgramUse { Name = "Notepad", Bytes = 20 * Mb, Processes = 1 }), "Notepad uses 20 MB", "one process is not counted out loud");
            });

            Run("pc: brightness in percent and on the monitor's own scale", () =>
            {
                Eq(Brightness.ToPercent(0, 100, 70), 70, "the usual scale");
                Eq(Brightness.ToPercent(0, 255, 255), 100, "another scale: its top");
                Eq(Brightness.ToPercent(0, 255, 97), 38, "another scale: in between");
                Eq(Brightness.ToPercent(10, 90, 50), 50, "a scale that does not start at zero");
                Eq(Brightness.ToPercent(10, 90, 10), 0, "its bottom is 0%");
                Eq(Brightness.ToPercent(0, 100, 140), 100, "a value above the scale");
                Eq(Brightness.ToPercent(20, 100, 5), 0, "a value below the scale");
                Eq(Brightness.ToPercent(50, 50, 50), -1, "a scale without room");
                Eq(Brightness.ToPercent(80, 20, 50), -1, "a scale upside down");
                Eq(Brightness.ToPercent(-5, 100, 50), -1, "a scale below zero");
                Eq(Brightness.FromPercent(0, 100, 40), 40, "and back");
                Eq(Brightness.FromPercent(0, 255, 100), 255, "the top");
                Eq(Brightness.FromPercent(0, 255, 50), 128, "the middle, rounded");
                Eq(Brightness.FromPercent(10, 90, 0), 10, "0% is the monitor's own minimum");
                Eq(Brightness.FromPercent(10, 90, 100), 90, "100% is its maximum");
                Eq(Brightness.FromPercent(0, 100, 250), 100, "never above the maximum");
                Eq(Brightness.FromPercent(10, 90, -40), 10, "never below the minimum");
                bool round = true;
                for (int p = 0; p <= 100; p++) round = round && Brightness.ToPercent(0, 255, Brightness.FromPercent(0, 255, p)) == p && Brightness.ToPercent(0, 100, Brightness.FromPercent(0, 100, p)) == p;
                Check(round, "what is sent reads back as the same percent");
                Check(Brightness.Usable(0, 100) && !Brightness.Usable(0, 0) && !Brightness.Usable(5, 2), "which scales can be used");
            });

            Run("pc: what a monitor is called", () =>
            {
                Eq(Brightness.Name("Aurora 27Q", "Generic PnP Monitor", @"\\.\DISPLAY1", 0), "Aurora 27Q", "its own name first");
                Eq(Brightness.Name("", "Aurora Monitor Driver", @"\\.\DISPLAY1", 0), "Aurora Monitor Driver", "then the driver's description");
                Eq(Brightness.Name(null, "Generic PnP Monitor", @"\\.\DISPLAY2", 0), "Monitor 2", "the generic description says nothing: the display's number");
                Eq(Brightness.Name(null, "PnP-Monitor (Standard)", @"\\.\DISPLAY3", 0), "Monitor 3", "also in another language");
                Eq(Brightness.Name(null, null, "", 1), "Monitor 2", "without a display name: its place in the list");
                Eq(Brightness.Name("  Lumen 24\0junk", null, null, 0), "Lumen 24", "cleaned up");
                string cut = Brightness.Name(new string('m', 90), null, null, 0);
                Check(cut.Length == Brightness.MaxName && cut.EndsWith("\u2026", StringComparison.Ordinal), "a very long name is cut");
                Eq(Brightness.DryLine("Aurora 27Q", 40, 102), "pc dry brightness Aurora 27Q 40% (value 102)", "the line of a test run");
            });

            Run("pc: at most five values a second, and always the last one", () =>
            {
                var limit = new SendLimiter();
                int send;
                Eq(SendLimiter.GapMs, 200, "five a second");
                Check(limit.Offer(50, 1000, out send) && send == 50, "the first value goes at once");
                Check(!limit.Offer(51, 1010, out send) && limit.Waiting, "the next one waits");
                limit.Completed();
                Check(!limit.Offer(52, 1100, out send), "still inside the fifth of a second");
                Check(!limit.Due(1199, out send), "not yet");
                Check(limit.Due(1200, out send) && send == 52, "then the newest value goes, not the ones in between");
                Check(!limit.Waiting, "and nothing waits any more");
                limit.Completed();
                Check(!limit.Due(5000, out send), "nothing new: nothing is sent");

                // a drag: a value every 10 ms for two seconds, the monitor answers at once
                limit = new SendLimiter();
                var sent = new List<int>();
                for (int ms = 0; ms <= 2000; ms += 10)
                {
                    if (limit.Offer(ms / 20, ms, out send)) { sent.Add(send); limit.Completed(); }
                }
                Check(sent.Count >= 10 && sent.Count <= 11, "two seconds of dragging: ten or eleven values (" + sent.Count + ")");
                for (int ms = 2010; ms <= 2400; ms += 10)
                    if (limit.Due(ms, out send)) { sent.Add(send); limit.Completed(); }
                Eq(sent[sent.Count - 1], 100, "the value the drag ended on is the last one sent");
                Check(!limit.Waiting, "and then it is quiet");

                // a slow monitor: nothing new goes out while it has not answered
                limit = new SendLimiter();
                Check(limit.Offer(10, 0, out send), "a value goes out");
                Check(!limit.Offer(20, 500, out send) && !limit.Due(900, out send), "the monitor is still busy: the next one waits however long");
                limit.Completed();
                Check(limit.Due(901, out send) && send == 20, "it answered: now the next one goes");
                limit.Completed();

                // back to the value the monitor already has
                limit = new SendLimiter();
                limit.Offer(30, 0, out send);
                limit.Completed();
                limit.Offer(31, 50, out send);
                Check(!limit.Offer(30, 60, out send) && !limit.Waiting, "moved away and back before anything went out: nothing to send");
                Check(limit.Offer(-4, 1000, out send) && send == 0, "never a value below zero");

                // the level changed behind the slider's back (a rule at night, the monitor's own buttons, a new reading)
                limit = new SendLimiter();
                Check(limit.Offer(40, 0, out send) && send == 40, "40% goes out");
                limit.Completed();
                Check(!limit.Offer(40, 1000, out send) && !limit.Waiting, "the monitor has 40%: nothing to send");
                limit.Forget();
                Check(limit.Offer(40, 2000, out send) && send == 40, "after a rule or a new reading the same 40% is sent again");
                limit.Completed();
                limit.Offer(60, 2010, out send);
                limit.Forget();
                Check(limit.Waiting && limit.Due(2200, out send) && send == 60, "a value that was waiting is still the one that goes out");
            });

            Run("pc: monitors are asked when the view opens, and a silent one is left alone", () =>
            {
                var hands = new FakeMonitors().Add("a", "Aurora 27Q", true, 0, 100, 70).Add("b", "Old one", false, 0, 0, 0).Add("c", "Lumen 24", true, 0, 255, 97);
                var board = new BrightnessBoard();
                Check(!board.Asked && board.Rows.Count == 0, "nothing is known before the view opens");
                board.Opened();
                board.Apply(hands.Read(board.Skip()));
                Check(board.Asked, "asked");
                Eq(board.Rows.Count, 2, "the monitor that did not answer is not listed");
                Eq(board.Rows[0].Name + "/" + board.Rows[0].Percent, "Aurora 27Q/70", "the first, in percent");
                Eq(board.Rows[1].Name + "/" + board.Rows[1].Percent, "Lumen 24/38", "the second, from its own scale");
                Check(board.IsFailed("b") && !board.IsFailed("a") && !board.IsFailed(null), "and it is remembered");
                Eq(string.Join(",", hands.Asked.ToArray()), "a,b,c", "each was asked once");

                hands.Asked.Clear();
                board.Apply(hands.Read(board.Skip()));
                Eq(string.Join(",", hands.Asked.ToArray()), "a,c", "asking again while the view is open leaves the silent one alone");

                hands.Asked.Clear();
                board.Opened();
                Check(!board.Asked, "the view opened again");
                Eq(board.Rows.Count, 2, "what was shown stays until the new answer is in");
                board.Apply(hands.Read(board.Skip()));
                Eq(string.Join(",", hands.Asked.ToArray()), "a,b,c", "now everything is asked once more");

                board.Apply((IList<MonitorLevel>)null);
                Check(board.Asked && board.Rows.Count == 0, "no answer in time: nothing is listed, and it is not asked again by itself");
                Check(board.Find("a") == null && board.Find(null) == null, "a row that is not there");

                var odd = new BrightnessBoard();
                odd.Apply(new List<MonitorLevel>
                {
                    null,
                    new MonitorLevel { Id = "", Ok = true, Min = 0, Max = 100 },
                    new MonitorLevel { Id = "x", Ok = true, Min = 50, Max = 50, Current = 50 },
                    new MonitorLevel { Id = "y", Name = null, Ok = true, Min = 0, Max = 100, Current = 30 },
                    new MonitorLevel { Id = "y", Name = "twice", Ok = true, Min = 0, Max = 100, Current = 90 },
                });
                Eq(odd.Rows.Count, 1, "gaps, a monitor without an id, one without a scale and a double are not listed");
                Check(odd.IsFailed("x") && odd.Rows[0].Name == "" && odd.Rows[0].Percent == 30, "a scale without room counts as not answering");
            });

            Run("pc: a monitor that does not take a value loses its row", () =>
            {
                var hands = new FakeMonitors().Add("a", "Aurora 27Q", true, 0, 100, 70).Add("c", "Lumen 24", true, 0, 255, 97);
                var board = new BrightnessBoard();
                board.Opened();
                board.Apply(hands.Read(board.Skip()));
                BrightnessBoard.Row row = board.Find("c");
                Check(hands.Set(row.Id, Brightness.FromPercent(row.Min, row.Max, 50)), "a value on its own scale");
                Eq(hands.Sets[0], "c=128", "50% of 0..255");
                board.Failed("c");
                Eq(board.Rows.Count, 1, "it refused: its row goes");
                Check(board.IsFailed("c"), "and it is left alone");
                hands.Asked.Clear();
                board.Apply(hands.Read(board.Skip()));
                Eq(string.Join(",", hands.Asked.ToArray()), "a", "until the view is opened the next time");
                board.Failed(null);
                board.Failed("");
                Eq(board.Rows.Count, 1, "nothing happens for no monitor");
            });

            Run("pc: the rule sets every monitor that answers", () =>
            {
                var hands = new FakeMonitors().Add("a", "Aurora 27Q", true, 0, 100, 70).Add("b", "Old one", false, 0, 0, 0).Add("c", "Lumen 24", true, 0, 255, 97).Add("d", "Stubborn", true, 10, 90, 50);
                hands.Refuses.Add("d");
                var board = new BrightnessBoard();
                BrightnessBoard.SetAllResult result = BrightnessBoard.SetAll(hands, board.Skip(), 40);
                Eq(string.Join(",", hands.Sets.ToArray()), "a=40,c=102,d=42", "each on its own scale; the silent one is not set");
                Eq(result.Done, 2, "two took it");
                Eq(string.Join(",", result.Refused.ToArray()), "d", "one refused");
                Eq(board.Apply(result), 2, "the board takes it in");
                Eq(board.Rows.Count, 2, "the rows of the two");
                Eq(board.Rows[0].Percent + "/" + board.Rows[1].Percent, "40/40", "with the new level");
                Check(board.IsFailed("b") && board.IsFailed("d"), "the silent and the stubborn one are left alone");

                hands.Asked.Clear();
                hands.Sets.Clear();
                board.Apply(BrightnessBoard.SetAll(hands, board.Skip(), 80));
                Eq(string.Join(",", hands.Asked.ToArray()), "a,c", "the next run does not ask them");
                Eq(string.Join(",", hands.Sets.ToArray()), "a=80,c=204", "nor set them");

                var none = new FakeMonitors { NoAnswer = true };
                var empty = new BrightnessBoard();
                Eq(empty.Apply(BrightnessBoard.SetAll(none, null, 40)), 0, "no answer at all: nothing is set");
                Check(empty.Asked && empty.Rows.Count == 0, "and the board knows there is no monitor to set");
                Eq(empty.Apply((BrightnessBoard.SetAllResult)null), 0, "a run that never came back");
                Eq(BrightnessBoard.SetAll(new FakeMonitors().Add("a", "A", true, 0, 100, 5), new List<string> { "a" }, 40).Done, 0, "a monitor on the skip list is not touched");
            });

            Run("pc: the rule action, its words and its checks", () =>
            {
                ActionKind kind;
                Check(RuleCheck.TryAction("BrightnessSet", out kind) && kind == ActionKind.BrightnessSet, "the stored name");
                Check(!RuleCheck.TryAction("brightnessset", out kind) && !RuleCheck.TryAction("Brightness", out kind), "and nothing like it");
                Eq(RuleText.Does("DailyTime", "BrightnessSet", "40"), "Set the brightness to 40%", "the sentence");
                Eq(RuleText.Does("DailyTime", "BrightnessSet", "0"), "Set the brightness to 0%", "zero is a level");
                Eq(RuleText.Does("DailyTime", "BrightnessSet", ""), "Set the brightness to \u2026", "no level yet");
                Eq(RuleText.Does("DailyTime", "BrightnessSet", "bright"), "Set the brightness to \u2026", "a level that is no number");
                Eq(RuleCheck.ActionState("DailyTime", "BrightnessSet", "40"), RuleState.Ready, "ready with a level");
                Eq(RuleCheck.ActionState("DailyTime", "BrightnessSet", "100"), RuleState.Ready, "100 is a level");
                Eq(RuleCheck.ActionState("DailyTime", "BrightnessSet", ""), RuleState.NotComplete, "not complete without one");
                Eq(RuleCheck.ActionState("DailyTime", "BrightnessSet", "101"), RuleState.NotComplete, "nor above 100");
                Eq(RuleCheck.ActionState("DailyTime", "BrightnessSet", "-5"), RuleState.NotComplete, "nor below 0");
                Eq(RuleCheck.State(new Rule { Id = "a", On = true, When = "DailyTime", WhenArg = "23:00", Do = "BrightnessSet", DoArg = "30" }), RuleState.Ready, "\"at 23:00, set the brightness to 30%\" is a whole rule");

                var rules = new List<Rule>
                {
                    new Rule { Id = "a", On = true, When = "DailyTime", WhenArg = "23:00", Do = "BrightnessSet", DoArg = "250" },
                    new Rule { Id = "b", On = true, When = "Lock", WhenArg = "", Do = "BrightnessSet", DoArg = "dim" },
                    new Rule { Id = "c", On = true, When = "Lock", WhenArg = "", Do = "BrightnessSet", DoArg = " 35 " },
                };
                RuleCheck.Clean(rules);
                Eq(rules[0].DoArg, "100", "a stored level above 100 becomes 100");
                Eq(rules[1].DoArg, "", "a stored level that is no number is emptied");
                Eq(rules[2].DoArg, "35", "spaces around it are dropped");

                // rules that were stored before this action existed load as they were
                var old = new List<Rule>
                {
                    new Rule { Id = "v", On = true, When = "DailyTime", WhenArg = "23:00", Do = "VolumeSet", DoArg = "30" },
                    new Rule { Id = "s", On = true, When = "Lock", WhenArg = "", Do = "Style", DoArg = "Meadow" },
                    new Rule { Id = "m", On = false, When = "GameStart", WhenArg = "", Do = "MusicPause", DoArg = "" },
                };
                RuleCheck.Clean(old);
                Eq(old.Count, 3, "older rules are all kept");
                Eq(old[0].Do + " " + old[0].DoArg + " / " + old[1].Do + " " + old[1].DoArg + " / " + old[2].Do, "VolumeSet 30 / Style Meadow / MusicPause", "with their actions and values");
                Check(RuleCheck.State(old[0]) == RuleState.Ready && RuleCheck.State(old[1]) == RuleState.Ready && RuleCheck.State(old[2]) == RuleState.Ready && old[0].On && !old[2].On, "ready and switched as before");

                var hands = new RecordingHands();
                Check(RuleRunner.Run(hands, ActionKind.BrightnessSet, "40", null, p => true) == null, "the runner hands it on");
                Eq(hands.Calls[0], "BrightnessSet 40", "with the level as a number");
                Eq(RuleRunner.Run(hands, ActionKind.BrightnessSet, "", null, p => true), RuleText.NotComplete, "without a level it does not run");
                Eq(RuleRunner.Run(hands, ActionKind.BrightnessSet, "140", null, p => true), RuleText.NotComplete, "nor with one that is out of range");
                Eq(hands.Calls.Count, 1, "and the hands are not reached");
                hands.Answer = RuleText.GameInFront;
                Eq(RuleRunner.Run(hands, ActionKind.BrightnessSet, "40", null, p => true), "Skipped: a game was in front.", "a reason is handed back as it is");
                Check(RuleText.NoMonitor.Length > 0 && RuleText.BrightnessOff.Length > 0 && RuleText.NoMonitor != RuleText.BrightnessOff, "the two reasons of its own");

                string dir = Path.Combine(Path.GetTempPath(), "ff-pc-test-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    string log = Path.Combine(dir, "automations.log");
                    var dry = new DryRuleActions(log, () => new DateTime(2026, 12, 4, 23, 0, 0), null);
                    dry.About("Every day at 23:00");
                    Check(RuleRunner.Run(dry, ActionKind.BrightnessSet, "30", null, p => true) == null, "a test run counts it as done");
                    Eq(File.ReadAllText(log).Trim(), "2026-12-04 23:00:00 dry BrightnessSet 30 (rule \"Every day at 23:00\")", "and only writes it down");
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
            });

            Run("pc: the new setting", () =>
            {
                Check(new AppSettings().PcBrightness, "brightness sliders are on unless switched off");
                var s = new AppSettings { PcBrightness = false };
                Check(s.DefaultsKeepingPlacement().PcBrightness, "\"Restore defaults\" switches them on again");
                string dir = Path.Combine(Path.GetTempPath(), "ff-pc-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    string file = Path.Combine(dir, "settings.json");
                    File.WriteAllText(file, "{\"Theme\":\"Meadow\",\"BatteryWatch\":false}");
                    AppSettings old = JsonStore.Load<AppSettings>(file);
                    Check(old != null && old.PcBrightness && old.Theme == "Meadow" && !old.BatteryWatch, "a settings file from before this switch existed: on, and the rest as it was");
                    JsonStore.Save(file, new AppSettings { PcBrightness = false });
                    Check(!JsonStore.Load<AppSettings>(file).PcBrightness, "switched off, it stays off after a restart");
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
            });
        }
    }
}
