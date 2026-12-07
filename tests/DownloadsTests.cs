using System;
using System.Collections.Generic;
using System.Text;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        /// <summary>Unit tests of: download and Steam cards.</summary>
        private static void DownloadsTests()
        {
            DateTime t0 = new DateTime(2026, 12, 5, 14, 0, 0, DateTimeKind.Utc);

            Run("downloads: a test run never watches or reads anything real", () =>
            {
                Eq(DownloadGuard.For(true, true, null), WatchSource.None, "test run, no demo: nothing at all");
                Eq(DownloadGuard.For(true, true, ""), WatchSource.Demo, "test run with a demo switch: the demo");
                Eq(DownloadGuard.For(true, true, "file|a.pdf|10"), WatchSource.Demo, "test run: demo events only");
                Eq(DownloadGuard.For(true, false, "file|a.pdf|10"), WatchSource.None, "switch off: nothing, also in a test run");
                Eq(DownloadGuard.For(false, true, null), WatchSource.Real, "the real app with the switch on: the real folder");
                Eq(DownloadGuard.For(false, true, "file|a.pdf|10"), WatchSource.Real, "a demo switch means nothing outside a test run");
                Eq(DownloadGuard.For(false, false, null), WatchSource.None, "switch off: nothing is watched");
                foreach (bool on in new[] { true, false })
                    foreach (string demo in new[] { null, "", "x" })
                        Check(DownloadGuard.For(true, on, demo) != WatchSource.Real, "never Real in a test run (" + on + ", " + (demo ?? "null") + ")");
            });

            Run("downloads: temporary and final names", () =>
            {
                foreach (string n in new[] { "report.pdf.crdownload", "REPORT.PDF.CRDOWNLOAD", "Unconfirmed 381924.crdownload", "unconfirmed 1.crdownload",
                    "movie.mkv.part", "Movie.MKV.PART", "setup.exe.partial", "x.tmp", "X.TMP", "photo.jpg.download", "a.zip.opdownload",
                    "~$report.docx", "~lock.tmp", ".crdownload", ".part", "", "   ", null, "Unconfirmed" })
                    Check(DownloadNames.IsTemporary(n), "temporary: " + (n ?? "null"));
                foreach (string n in new[] { "report.pdf", "README", "notes", ".gitignore", ".hidden-config", "part.txt", "tmp", "download.zip", "my.part.zip",
                    "Lecture 3 (final).pptx", "Über-Plan.docx", "日本語のファイル.txt", "archive.tar.gz", "crdownload.txt" })
                    Check(!DownloadNames.IsTemporary(n), "final: " + n);
            });

            Run("downloads: which folder events mean a file arrived", () =>
            {
                string d = "C:\\D\\";
                var r = new ArrivalRule();
                Check(r.Arrived("a.pdf", d + "a.pdf", null, null, t0), "a new file (or one moved in)");
                Check(!r.Arrived("a.pdf.crdownload", d + "a.pdf.crdownload", null, null, t0), "a new temporary file: not yet");
                // Chrome / Edge: Unconfirmed -> name.crdownload -> name
                Check(!r.Arrived("b.zip.crdownload", d + "b.zip.crdownload", "Unconfirmed 4711.crdownload", d + "Unconfirmed 4711.crdownload", t0), "Chrome's first rename: still temporary");
                Check(r.Arrived("b.zip", d + "b.zip", "b.zip.crdownload", d + "b.zip.crdownload", t0.AddSeconds(1)), "Chrome's last rename: arrived");
                Check(r.Arrived("c.mp3", d + "c.mp3", "c.mp3.part", d + "c.mp3.part", t0), "Firefox replaces its empty file: arrived");
                Check(r.Arrived("e.exe", d + "e.exe", "e.exe.opdownload", d + "e.exe.opdownload", t0), "Opera: arrived");
                // the owner renames a file inside the folder: no new card
                Check(!r.Arrived("Essay final.docx", d + "Essay final.docx", "Essay.docx", d + "Essay.docx", t0), "renamed by the owner: no card");
                Check(!r.Arrived("Essay.docx", d + "Essay.docx", "Essay final.docx", d + "Essay final.docx", t0.AddSeconds(60)), "and renamed back a minute later: no card either");
                // Word saves a document opened from Downloads: the old file is renamed away, the temporary file takes its name
                Check(!r.Arrived("~WRL0001.tmp", d + "~WRL0001.tmp", "Lab.docx", d + "Lab.docx", t0), "the old file renamed away");
                Check(!r.Arrived("Lab.docx", d + "Lab.docx", "~WRD0000.tmp", d + "~WRD0000.tmp", t0.AddMilliseconds(40)), "Word's save: no card");
                Check(!r.Arrived("Sheet.xlsx", d + "Sheet.xlsx", "1A2B3C4D", d + "1A2B3C4D", t0), "Excel's save (a temporary name without a type): no card");
                // a name that left and comes back after a while is a new arrival again
                Check(!r.Arrived("~x.tmp", d + "~x.tmp", "Old.pdf", d + "Old.pdf", t0), "Old.pdf renamed away");
                Check(r.Arrived("Old.pdf", d + "Old.pdf", "Old.pdf.crdownload", d + "Old.pdf.crdownload", t0.AddSeconds(30)), "downloaded again half a minute later: arrived");
                Check(!r.Arrived("~y.tmp", d + "~y.tmp", "New.pdf", d + "New.pdf", t0), "New.pdf renamed away");
                Check(!r.Arrived("New.pdf", d + "New.pdf", null, null, t0.AddSeconds(2)), "made again at once under that name (a save): no card");
                Check(r.Arrived("New.pdf", d + "New.pdf", null, null, t0.AddSeconds(3)), "remembered only once");
                // the memory stays small
                for (int i = 0; i < ArrivalRule.MaxRemembered * 3; i++) r.Arrived("~" + i + ".tmp", d + "~" + i + ".tmp", "f" + i + ".pdf", d + "f" + i + ".pdf", t0);
                Check(r.Arrived("fresh.pdf", d + "fresh.pdf", null, null, t0), "still works after many renames");
                Check(!r.Arrived(null, null, null, null, t0), "nothing");
            });

            Run("downloads: the settled rule with a clock passed in", () =>
            {
                var big = new FileLook { Exists = true, Size = 5000, CanOpen = true };
                SettleTrack t = DownloadSettle.Start("C:\\D\\a.pdf", "a.pdf", t0);
                Eq(DownloadSettle.Judge(t, big, t0), Settle.Wait, "just arrived: waits");
                Eq(DownloadSettle.Judge(t, big, t0.AddSeconds(1)), Settle.Wait, "one second unchanged: waits");
                Eq(DownloadSettle.Judge(t, big, t0.AddSeconds(2)), Settle.Finished, "two seconds unchanged and it opens: finished");

                // Chrome / Edge: only the final name counts, the temporary one is dropped at once
                SettleTrack cr = DownloadSettle.Start("C:\\D\\a.pdf.crdownload", "a.pdf.crdownload", t0);
                Eq(DownloadSettle.Judge(cr, big, t0.AddSeconds(5)), Settle.Drop, "a .crdownload never finishes");

                // Firefox: the final name is an EMPTY file at the start
                SettleTrack ff = DownloadSettle.Start("C:\\D\\b.zip", "b.zip", t0);
                var empty = new FileLook { Exists = true, Size = 0, CanOpen = true };
                Eq(DownloadSettle.Judge(ff, empty, t0.AddSeconds(3)), Settle.Wait, "empty final name: not finished");
                Eq(DownloadSettle.Judge(ff, empty, t0.AddSeconds(60)), Settle.Wait, "still empty after a minute: still waits");
                Eq(DownloadSettle.Judge(ff, empty, t0.AddSeconds(121)), Settle.Drop, "empty for two minutes: given up (the replacement is a new event)");
                // ... and Firefox replaces it at the end: a new event for the same name
                SettleTrack ff2 = DownloadSettle.Start("C:\\D\\b.zip", "b.zip", t0);
                Eq(DownloadSettle.Judge(ff2, empty, t0.AddSeconds(1)), Settle.Wait, "empty at first");
                DownloadSettle.Again(ff2, t0.AddSeconds(30));
                var full = new FileLook { Exists = true, Size = 900000, CanOpen = true };
                Eq(DownloadSettle.Judge(ff2, full, t0.AddSeconds(30)), Settle.Wait, "replaced by the full file: waits two seconds");
                Eq(DownloadSettle.Judge(ff2, full, t0.AddSeconds(32)), Settle.Finished, "then finished");

                // a big file copied into the folder grows for a long time
                SettleTrack g = DownloadSettle.Start("C:\\D\\big.iso", "big.iso", t0);
                for (int s = 0; s < 600; s++)
                {
                    var growing = new FileLook { Exists = true, Size = 1000L * (s + 1), CanOpen = true };
                    if (DownloadSettle.Judge(g, growing, t0.AddSeconds(s)) != Settle.Wait) { Check(false, "a growing file finished at " + s + " s"); break; }
                }
                Check(true, "a file that grows for ten minutes never counts as finished while it grows");
                var stopped = new FileLook { Exists = true, Size = 650000, CanOpen = true };
                Eq(DownloadSettle.Judge(g, stopped, t0.AddSeconds(601)), Settle.Wait, "it stopped growing: waits");
                Eq(DownloadSettle.Judge(g, stopped, t0.AddSeconds(602)), Settle.Wait, "one second after: waits");
                Eq(DownloadSettle.Judge(g, stopped, t0.AddSeconds(603)), Settle.Finished, "two seconds after: finished");

                // still written by someone (cannot be opened): waits
                SettleTrack w = DownloadSettle.Start("C:\\D\\c.mp4", "c.mp4", t0);
                var locked = new FileLook { Exists = true, Size = 7000, CanOpen = false };
                Eq(DownloadSettle.Judge(w, locked, t0), Settle.Wait, "locked: waits");
                Eq(DownloadSettle.Judge(w, locked, t0.AddSeconds(10)), Settle.Wait, "locked and unchanged: still waits");
                Check(DownloadSettle.ReadyToOpen(w, 7000, t0.AddSeconds(10)), "unchanged for long enough: worth trying to open");
                Check(!DownloadSettle.ReadyToOpen(w, 7001, t0.AddSeconds(10)), "a changed size is not ready to open");
                Check(!DownloadSettle.ReadyToOpen(w, 0, t0.AddSeconds(10)), "an empty file is never opened");
                Check(!DownloadSettle.ReadyToOpen(null, 10, t0), "no track: nothing to open");
                Eq(DownloadSettle.Judge(w, locked, t0.AddHours(6)), Settle.Drop, "given up after six hours");

                // gone, folder, hidden, system
                Eq(DownloadSettle.Judge(DownloadSettle.Start("p", "a.txt", t0), new FileLook { Exists = false }, t0), Settle.Drop, "gone: dropped");
                Eq(DownloadSettle.Judge(DownloadSettle.Start("p", "New folder", t0), new FileLook { Exists = true, Folder = true, Size = 0 }, t0.AddSeconds(9)), Settle.Drop, "a new folder alone gives no card");
                Eq(DownloadSettle.Judge(DownloadSettle.Start("p", "desktop.ini", t0), new FileLook { Exists = true, Hidden = true, Size = 100, CanOpen = true }, t0.AddSeconds(9)), Settle.Drop, "hidden: dropped");
                Eq(DownloadSettle.Judge(DownloadSettle.Start("p", "thumbs.db", t0), new FileLook { Exists = true, System = true, Size = 100, CanOpen = true }, t0.AddSeconds(9)), Settle.Drop, "system file: dropped");
                Eq(DownloadSettle.Judge(null, big, t0), Settle.Drop, "no track: dropped");

                // the clock set back does not finish a file early
                SettleTrack back = DownloadSettle.Start("p", "d.txt", t0);
                Eq(DownloadSettle.Judge(back, big, t0), Settle.Wait, "first look");
                Eq(DownloadSettle.Judge(back, big, t0.AddMinutes(-30)), Settle.Wait, "clock set back: starts over, waits");
                Eq(DownloadSettle.Judge(back, big, t0.AddMinutes(-30).AddSeconds(2)), Settle.Finished, "then finishes normally");
            });

            Run("downloads: many at once become one card", () =>
            {
                var b = new DownloadBatcher();
                Check(b.Take(t0, false).Count == 0, "nothing waiting: no card");
                Check(b.Add(F("a.pdf", 100), t0), "first file");
                Check(!b.Add(F("a.pdf", 100), t0), "the same file twice: once");
                Eq(b.Take(t0.AddSeconds(1), false).Count, 0, "within a few seconds: still collecting");
                List<DownloadCard> one = b.Take(t0.AddSeconds(3), false);
                Eq(one.Count, 1, "one file: one card");
                Eq(one[0].Title, "Downloaded", "title");
                Eq(one[0].Action, "Show in folder", "its button");
                Check(!one[0].Many, "a single file's card");
                Eq(one[0].Line, "a.pdf · 100 bytes", "name and size (the size kept with its dot)");
                Eq(one[0].Key, "dl:file:C:\\Downloads\\a.pdf", "its own key");
                Check(!b.Any, "taken");

                for (int i = 0; i < 3; i++) b.Add(F("f" + i + ".txt", 2048), t0.AddSeconds(i));
                List<DownloadCard> three = b.Take(t0.AddSeconds(6), false);
                Eq(three.Count, 3, "three files: a card each");
                Eq(three[2].Line, "f2.txt · 2 KB", "the third card's line");

                for (int i = 0; i < 4; i++) b.Add(F("g" + i + ".txt", 10), t0);
                List<DownloadCard> four = b.Take(t0.AddSeconds(3), false);
                Eq(four.Count, 1, "four files: one card");
                Check(four[0].Many, "the many-files card");
                Eq(four[0].Line, "4 new files in Downloads", "four in words");
                Eq(four[0].Action, "Open folder", "its button");
                Eq(four[0].Key, "dl:many", "its key");

                for (int i = 0; i < 12; i++) b.Add(F("h" + i + ".jpg", 10), t0.AddMilliseconds(200 * i));
                Eq(b.Take(t0.AddSeconds(4), false).Count, 0, "files still coming: waits");
                List<DownloadCard> twelve = b.Take(t0.AddSeconds(6), false);
                Eq(twelve[0].Line, "12 new files in Downloads", "twelve in words");

                // a slow unpack (a file every two seconds) stays one card, but does not keep it away for ever
                int firstAt = -1, cards = 0;
                string firstLine = "";
                for (int i = 0; i < 40; i++)
                {
                    DateTime at = t0.AddSeconds(2 * i);
                    b.Add(F("s" + i + ".txt", 10), at);
                    List<DownloadCard> got = b.Take(at.AddSeconds(1), false);
                    cards += got.Count;
                    if (got.Count > 0 && firstAt < 0) { firstAt = 2 * i + 1; firstLine = got[0].Line; }
                }
                Eq(firstAt, 61, "a file every two seconds: the card comes after a minute, not before");
                Eq(firstLine, "31 new files in Downloads", "with every file of that minute");
                Eq(cards, 1, "one card while they kept coming");
                List<DownloadCard> rest = b.Take(t0.AddSeconds(82), false);
                Eq(rest.Count, 1, "the rest: one more card once it is quiet");
                Eq(rest[0].Line, "9 new files in Downloads", "the nine after the first card");

                for (int i = 0; i < 500; i++) b.Add(F("x" + i + ".dat", 10), t0);
                Eq(b.Count, 500, "500 counted");
                Eq(b.Take(t0.AddSeconds(3), false)[0].Line, "500 new files in Downloads", "500 in words");
                for (int i = 0; i < DownloadBatcher.MaxKept + 300; i++) b.Add(F("y" + i + ".dat", 10), t0);
                Eq(b.Count, DownloadBatcher.MaxKept + 300, "more than are kept: all counted");
                Eq(b.Take(t0.AddSeconds(3), false)[0].Line, "2,300 new files in Downloads", "big numbers with a separator");
            });

            Run("downloads: while a game is open the files wait, then one card", () =>
            {
                var b = new DownloadBatcher();
                b.Add(F("a.pdf", 10), t0);
                Eq(b.Take(t0.AddSeconds(5), true).Count, 0, "quiet: no card");
                Check(b.Held, "held");
                b.Add(F("b.pdf", 10), t0.AddSeconds(20));
                Eq(b.Take(t0.AddSeconds(30), true).Count, 0, "still quiet");
                List<DownloadCard> after = b.Take(t0.AddSeconds(40), false);
                Eq(after.Count, 1, "two files that waited: one card");
                Eq(after[0].Line, "2 new files in Downloads", "two in words");
                Check(!b.Held, "no longer held");

                b.Add(F("c.pdf", 10), t0);
                b.Take(t0.AddSeconds(1), true);
                List<DownloadCard> single = b.Take(t0.AddSeconds(2), false);
                Eq(single.Count, 1, "one file that waited: its own card");
                Check(!single[0].Many, "with its name");

                // a card that was handed over but taken back (a game opened before it showed) comes back as one
                b.PutBack(new[] { F("d.pdf", 10), F("e.pdf", 10) }, 2, t0);
                Check(b.Held, "put back: held");
                Eq(b.Take(t0, false)[0].Line, "2 new files in Downloads", "put back: one card at once");
                b.PutBack(new[] { F("z.pdf", 10) }, 40, t0);
                Eq(b.Count, 40, "put back with a count larger than the list");
                b.Clear();
                Check(!b.Any && !b.Held, "cleared");
            });

            Run("downloads: words and sizes", () =>
            {
                Eq(DownloadWords.Many(1), "1 new file in Downloads", "1");
                Eq(DownloadWords.Many(3), "3 new files in Downloads", "3");
                Eq(DownloadWords.Many(4), "4 new files in Downloads", "4");
                Eq(DownloadWords.Many(12), "12 new files in Downloads", "12");
                Eq(DownloadWords.Many(500), "500 new files in Downloads", "500");
                Eq(DownloadWords.Size(0), "0 bytes", "0");
                Eq(DownloadWords.Size(1), "1 byte", "1 byte");
                Eq(DownloadWords.Size(512), "512 bytes", "512 bytes");
                Eq(DownloadWords.Size(1023), "1023 bytes", "1023 bytes");
                Eq(DownloadWords.Size(1024), "1 KB", "1 KB");
                Eq(DownloadWords.Size(1536), "2 KB", "rounded");
                Eq(DownloadWords.Size(512 * 1024), "512 KB", "512 KB");
                Eq(DownloadWords.Size(999 * 1024), "999 KB", "999 KB");
                Eq(DownloadWords.Size(1000 * 1024), "1.0 MB", "1000 KB reads as MB");
                Eq(DownloadWords.Size(2516582), "2.4 MB", "2.4 MB");
                Eq(DownloadWords.Size(1717986918), "1.6 GB", "1.6 GB");
                Eq(DownloadWords.Size(-5), "0 bytes", "never negative");

                Eq(DownloadWords.ShortName("report.pdf", 40), "report.pdf", "short names stay");
                string longName = "Assignment 4 - Thermodynamics problem set with worked solutions (final version).pdf";
                string s = DownloadWords.ShortName(longName, 40);
                Check(s.Length <= 40, "a long name fits: " + s);
                Check(s.EndsWith(".pdf", StringComparison.Ordinal), "its type stays: " + s);
                Check(s.StartsWith("Assignment 4", StringComparison.Ordinal), "its start stays: " + s);
                Check(s.Contains("…"), "shortened in the middle: " + s);
                Check(s.EndsWith("version).pdf", StringComparison.Ordinal), "its last short word stays: " + s);
                string card = DownloadWords.One(F(longName, 1845000)).Line;
                Check(card.Length <= DownloadWords.NameMax + 10, "the card's line stays short: " + card);
                Eq(DownloadWords.One(F(longName, 1845000)).Tip, longName, "a shortened name: the whole name is the button's tooltip");
                Eq(DownloadWords.One(F("report.pdf", 10)).Tip, "", "a name shown whole: no tooltip");
                Eq(DownloadWords.One(F(new string('n', 600) + ".pdf", 10)).Tip.Length, 260, "an absurdly long name: the tooltip is capped");
                string noExt = DownloadWords.ShortName(new string('a', 100), 40);
                Eq(noExt.Length, 40, "no extension: cut to the length");
                Eq(DownloadWords.ShortName("a\u0000b\tc\u202Ed.txt", 40), "ab cd.txt", "control and direction characters go");
                Eq(DownloadWords.ShortName("  spaced   name.txt  ", 40), "spaced name.txt", "spaces tidied");
                Eq(DownloadWords.Clean(null), "", "nothing");

                Eq(DownloadWords.SteamLine("Ridge Runner"), "Ridge Runner is ready to play", "Steam line");
                Eq(DownloadWords.SteamGame(""), "A game", "a game without a name");
                Eq(DownloadWords.SteamGame("Ведьмак 3: Дикая Охота"), "Ведьмак 3: Дикая Охота", "Cyrillic kept");
                Eq(DownloadWords.SteamGame("ゼルダの冒険"), "ゼルダの冒険", "Japanese kept");
                Check(DownloadWords.SteamGame(new string('x', 200)).Length <= DownloadWords.GameMax, "a very long game name is cut");
            });

            Run("downloads: Show in folder only inside the Downloads folder", () =>
            {
                string d = "C:\\Users\\Sam\\Downloads";
                Check(DownloadPath.IsDirectChild(d, d + "\\report.pdf"), "a file in the folder");
                Check(DownloadPath.IsDirectChild(d + "\\", d + "\\report.pdf"), "folder with a trailing backslash");
                Check(DownloadPath.IsDirectChild(d, "c:\\users\\sam\\downloads\\Report.PDF"), "other case");
                Check(DownloadPath.IsDirectChild(d, "C:/Users/Sam/Downloads/report.pdf"), "forward slashes");
                Check(DownloadPath.IsDirectChild(d, d + "\\日本語.txt"), "other languages");
                Check(DownloadPath.IsDirectChild("\\\\nas\\home\\Downloads", "\\\\nas\\home\\Downloads\\a.zip"), "a network folder");
                Check(DownloadPath.IsDirectChild("D:\\Downloads", "D:\\Downloads\\a.zip"), "a moved folder on another drive");
                Check(!DownloadPath.IsDirectChild(d, "C:\\Users\\Sam\\Documents\\a.pdf"), "outside the folder");
                Check(!DownloadPath.IsDirectChild(d, "C:\\Users\\Sam\\DownloadsX\\a.pdf"), "a folder that only starts the same");
                Check(!DownloadPath.IsDirectChild(d, d + "\\..\\Documents\\a.pdf"), "..");
                Check(!DownloadPath.IsDirectChild(d, d + "\\.."), ".. alone");
                Check(!DownloadPath.IsDirectChild(d, d + "\\."), ". alone");
                Check(!DownloadPath.IsDirectChild(d, d + "\\sub\\a.pdf"), "a subfolder");
                Check(!DownloadPath.IsDirectChild(d, "D:\\Users\\Sam\\Downloads\\a.pdf"), "another drive");
                Check(!DownloadPath.IsDirectChild(d, d + "\\CON"), "a device name");
                Check(!DownloadPath.IsDirectChild(d, d + "\\nul.txt"), "a device name with a type");
                Check(!DownloadPath.IsDirectChild(d, d + "\\COM1"), "COM1");
                Check(!DownloadPath.IsDirectChild(d, d + "\\lpt9.log"), "LPT9");
                Check(!DownloadPath.IsDirectChild(d, d + "\\Aux"), "AUX");
                Check(DownloadPath.IsDirectChild(d, d + "\\CONTRACT.pdf"), "a name that only starts like a device");
                Check(DownloadPath.IsDirectChild(d, d + "\\COM10.txt"), "COM10 is a normal name");
                Check(!DownloadPath.IsDirectChild(d, d + "\\a.pdf:secret"), "a stream");
                Check(!DownloadPath.IsDirectChild(d, d + "\\a.pdf."), "a trailing dot");
                Check(!DownloadPath.IsDirectChild(d, d + "\\a.pdf "), "a trailing space");
                Check(!DownloadPath.IsDirectChild(d, "\\\\?\\" + d + "\\a.pdf"), "a \\\\?\\ prefix");
                Check(!DownloadPath.IsDirectChild(d, "\\\\.\\" + d + "\\a.pdf"), "a \\\\.\\ prefix");
                Check(!DownloadPath.IsDirectChild(d, d + "\\a\"b.pdf"), "a quote");
                Check(!DownloadPath.IsDirectChild(d, d + "\\a\nb.pdf"), "a line break");
                Check(!DownloadPath.IsDirectChild(d, d + "\\"), "the folder itself");
                Check(!DownloadPath.IsDirectChild(d, d), "the folder itself without a slash");
                Check(!DownloadPath.IsDirectChild(d, ""), "empty");
                Check(!DownloadPath.IsDirectChild(d, null), "null");
                Check(!DownloadPath.IsDirectChild("", d + "\\a.pdf"), "no folder");
                Check(!DownloadPath.IsDirectChild("Downloads", "Downloads\\a.pdf"), "a relative folder");
                Check(!DownloadPath.IsDirectChild("C:\\Users\\..\\Downloads", "C:\\Users\\..\\Downloads\\a.pdf"), "a folder with ..");
                Check(!DownloadPath.IsDirectChild(d, d + "\\" + new string('a', 1100)), "far too long");
                Check(DownloadPath.IsPlainFolder(d), "plain folder");
                Check(!DownloadPath.IsPlainFolder("\\\\?\\C:\\x"), "no prefix folder");
                Check(!DownloadPath.IsPlainFolder("C:\\x\\CON"), "no device folder");
                Check(!DownloadPath.IsPlainFolder("C:"), "a drive without a backslash");
            });

            Run("downloads: a failed watcher starts again at most once a minute", () =>
            {
                Eq(WatchRestart.Next(DateTime.MinValue, t0), t0, "never started: now");
                Eq(WatchRestart.Next(t0, t0.AddSeconds(5)), t0.AddSeconds(60), "five seconds after a start: at the minute");
                Eq(WatchRestart.Next(t0, t0.AddMinutes(5)), t0.AddMinutes(5), "long after: now");
                Eq(WatchRestart.Next(t0.AddHours(2), t0), t0.AddSeconds(60), "clock set back: one minute from now, not two hours");
            });

            Run("downloads: Steam's text files", () =>
            {
                string acf = "\"AppState\"\n{\n\t\"appid\"\t\t\"2440510\"\n\t\"Universe\"\t\t\"1\"\n\t\"name\"\t\t\"Ridge Runner\"\n\t\"StateFlags\"\t\t\"1026\"\n"
                    + "\t\"installdir\"\t\t\"Ridge Runner\"\n\t\"BytesToDownload\"\t\t\"1048576000\"\n\t\"BytesDownloaded\"\t\t\"52428800\"\n"
                    + "\t\"InstalledDepots\"\n\t{\n\t\t\"2440511\"\n\t\t{\n\t\t\t\"manifest\"\t\t\"123\"\n\t\t\t\"size\"\t\t\"99\"\n\t\t}\n\t}\n"
                    + "\t\"UserConfig\"\n\t{\n\t\t\"language\"\t\t\"english\"\n\t}\n}\n";
                SteamApp a = SteamFiles.ReadManifest(acf);
                Check(a != null, "a manifest is read");
                Eq(a.Id, "2440510", "its id");
                Eq(a.Name, "Ridge Runner", "its name");
                Eq(a.Flags, 1026L, "its state");
                Eq(a.ToDownload, 1048576000L, "bytes to download");
                Eq(a.Downloaded, 52428800L, "bytes downloaded");
                Check(SteamFiles.IsDownloading(a), "1026 = update started: downloading");
                Check(!SteamFiles.IsReady(a), "not ready");

                KvNode root = SteamKv.Parse(acf);
                Eq(root.Child("AppState").Child("InstalledDepots").Child("2440511").Get("size"), "99", "nested blocks");

                Eq(SteamFiles.ReadManifest(acf.Substring(0, acf.Length - 3)), (SteamApp)null, "cut off before the last brace: refused");
                Eq(SteamFiles.ReadManifest(acf.Substring(0, 60)), (SteamApp)null, "cut off inside a text: refused");
                Eq(SteamFiles.ReadManifest(""), (SteamApp)null, "empty file");
                Eq(SteamFiles.ReadManifest(null), (SteamApp)null, "no file");
                Eq(SteamFiles.ReadManifest(acf + "}"), (SteamApp)null, "a stray brace: refused");
                Eq(SteamFiles.ReadManifest("\"AppState\"\n{\n\"name\" \"x\"\n}"), (SteamApp)null, "no id: refused");
                Eq(SteamFiles.ReadManifest("\"AppState\"\n{\n\"appid\" \"12\"\n\"StateFlags\" \"many\"\n}"), (SteamApp)null, "a state that is not a number: refused");
                Eq(SteamFiles.ReadManifest("\"AppState\"\n{\n\"appid\" \"12a\"\n\"StateFlags\" \"4\"\n}"), (SteamApp)null, "an id that is not a number: refused");
                var huge = new StringBuilder("\"AppState\"\n{\n\"appid\" \"1\"\n\"StateFlags\" \"4\"\n");
                while (huge.Length <= SteamKv.MaxChars) huge.Append("\"pad\" \"xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx\"\n");
                huge.Append("}\n");
                Eq(SteamFiles.ReadManifest(huge.ToString()), (SteamApp)null, "a huge file is refused");
                var deep = new StringBuilder();
                for (int i = 0; i < 40; i++) deep.Append("\"k\" {");
                for (int i = 0; i < 40; i++) deep.Append("}");
                Eq(SteamKv.Parse(deep.ToString()), (KvNode)null, "too deep: refused");

                string other = "// written by Steam\n\"AppState\" { \"appid\" \"377160\" \"name\" \"Ведьмак: \\\"Охота\\\" 日本\" \"StateFlags\" \"4\" \"LastOwner\" \"1\" [$WIN32] }";
                SteamApp b = SteamFiles.ReadManifest(other);
                Check(b != null, "one line, a comment, a condition");
                Eq(b.Name, "Ведьмак: \"Охота\" 日本", "other languages and escaped quotes in a name");
                Eq(b.ToDownload, -1L, "bytes missing: -1");
                Check(SteamFiles.IsReady(b), "4 = fully installed");
                Check(!SteamFiles.IsDownloading(b), "not downloading");
                Eq(SteamFiles.ReadManifest("\uFEFF\"appstate\"\r\n{\r\n\"APPID\" \"7\"\r\n\"stateflags\" \"4\"\r\n}\r\n").Id, "7", "any case, Windows line ends, a byte-order mark");
                Eq(SteamFiles.ReadManifest("AppState { appid 99 StateFlags 6 name Plain }").Name, "Plain", "plain words without quotes");

                Check(SteamFiles.IsManifestName("appmanifest_2440510.acf"), "manifest name");
                Check(SteamFiles.IsManifestName("APPMANIFEST_7.ACF"), "manifest name in capitals");
                Eq(SteamFiles.IdFromName("appmanifest_730.acf"), "730", "the id from the name");
                foreach (string n in new[] { "appmanifest_.acf", "appmanifest_12a.acf", "appmanifest_12.acf.tmp", "libraryfolders.vdf", "appmanifest_1.vdf", "x_appmanifest_1.acf", "", null, "appmanifest_1234567890123.acf" })
                    Check(!SteamFiles.IsManifestName(n), "not a manifest: " + (n ?? "null"));
            });

            Run("downloads: Steam's library list", () =>
            {
                string vdf = "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n\t\t\"label\"\t\t\"\"\n"
                    + "\t\t\"apps\"\n\t\t{\n\t\t\t\"228980\"\t\t\"1000\"\n\t\t}\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"E:\\\\SteamLibrary\"\n\t}\n"
                    + "\t\"2\"\n\t{\n\t\t\"path\"\t\t\"e:\\\\steamlibrary\\\\\"\n\t}\n}\n";
                List<string> libs = SteamFiles.LibraryPaths(vdf);
                Eq(libs.Count, 2, "two libraries (the same one twice counts once)");
                Eq(libs[0], "C:\\Program Files (x86)\\Steam", "escaped backslashes read");
                Eq(libs[1], "E:\\SteamLibrary", "the second one");
                string old = "\"LibraryFolders\"\n{\n\t\"TimeNextStatsReport\"\t\t\"1\"\n\t\"ContentStatsID\"\t\t\"2\"\n\t\"1\"\t\t\"D:\\\\Games\\\\Steam\"\n}\n";
                List<string> o = SteamFiles.LibraryPaths(old);
                Eq(o.Count, 1, "the old form");
                Eq(o[0], "D:\\Games\\Steam", "its path");
                Eq(SteamFiles.LibraryPaths(vdf.Substring(0, 50)).Count, 0, "cut off: none");
                Eq(SteamFiles.LibraryPaths(null).Count, 0, "no file: none");
                var many = new StringBuilder("\"libraryfolders\" {");
                for (int i = 0; i < 40; i++) many.Append("\"" + i + "\" { \"path\" \"D:\\\\L" + i + "\" }");
                many.Append("}");
                Eq(SteamFiles.LibraryPaths(many.ToString()).Count, SteamFiles.MaxLibraries, "at most sixteen");
            });

            Run("downloads: Steam finished = we saw it downloading, now it is ready", () =>
            {
                var rule = new SteamWatchRule();
                SteamApp ready = new SteamApp { Id = "10", Name = "A", Flags = 4, ToDownload = 100, Downloaded = 100 };
                Check(!rule.Seen(ready), "ready without having seen a download: no card (true at start too)");
                SteamApp dl = new SteamApp { Id = "10", Flags = 1026, ToDownload = 100, Downloaded = 10 };
                Check(!rule.Seen(dl), "downloading: no card yet");
                Eq(rule.Watching, 1, "watched");
                Check(!rule.Seen(new SteamApp { Id = "10", Flags = 4 | 2 | 512, ToDownload = 100, Downloaded = 60 }), "paused: no card");
                Check(rule.Seen(ready), "ready after the download: the card");
                Check(!rule.Seen(ready), "only once");
                Check(!rule.Seen(new SteamApp { Id = "11", Flags = 1048576 }), "a new game downloading");
                Check(!rule.Seen(new SteamApp { Id = "11", Flags = 4, ToDownload = 100, Downloaded = 50 }), "installed flag but bytes missing: not yet");
                Check(rule.Seen(new SteamApp { Id = "11", Flags = 4, ToDownload = 100, Downloaded = 100 }), "then ready");
                Check(!rule.Seen(new SteamApp { Id = "12", Flags = 4 | 131072 }), "checking files is not a download");
                Check(!rule.Seen(new SteamApp { Id = "12", Flags = 4 }), "so no card after it");
                rule.Seen(new SteamApp { Id = "13", Flags = 1026 });
                Check(!rule.Seen(new SteamApp { Id = "13", Flags = 2048 }), "uninstalled while downloading");
                Check(!rule.Seen(new SteamApp { Id = "13", Flags = 4 }), "no card after an uninstall");
                rule.Seen(new SteamApp { Id = "14", Flags = 1026 });
                rule.Gone("14");
                Check(!rule.Seen(new SteamApp { Id = "14", Flags = 4 }), "manifest gone: forgotten");
                Check(!rule.Seen(null), "nothing");
                Check(SteamFiles.IsDownloading(new SteamApp { Flags = 4 | 4194304 }), "committing counts as downloading");
                Check(!SteamFiles.IsReady(new SteamApp { Flags = 4 | 2 }), "an update is due: not ready");
                Check(!SteamFiles.IsReady(new SteamApp { Flags = 1 }), "uninstalled: not ready");
                Check(SteamFiles.IsReady(new SteamApp { Flags = 4 | 64 }), "ready while the game runs");
                Check(SteamFiles.IsDownloading(SteamFiles.ReadManifest(DownloadDemo.Manifest("5", "Demo", true))), "the demo's downloading manifest");
                Check(SteamFiles.IsReady(SteamFiles.ReadManifest(DownloadDemo.Manifest("5", "Demo \"Q\"", false))), "the demo's ready manifest");
                Eq(SteamFiles.ReadManifest(DownloadDemo.Manifest("5", "Demo \"Q\" \\", false)).Name, "Demo \"Q\" \\", "the demo's name survives escaping");
            });

            Run("downloads: the demo switch", () =>
            {
                List<DownloadDemoEvent> e = DownloadDemo.Parse("file|Field notes.pdf|2516582|500;chrome|Lab 3.zip|9000|1500;firefox|Song.mp3|4000|2500;grow|Lecture.mp4|90000|4000;many|12|6000;steam|2440510|Ridge Runner|7000");
                Eq(e.Count, 6, "six events");
                Eq(e[0].Kind, "file", "kind");
                Eq(e[0].Name, "Field notes.pdf", "name with a space");
                Eq(e[0].Size, 2516582L, "size");
                Eq(e[0].AtMs, 500, "moment");
                Eq(e[4].Count, 12, "many");
                Eq(e[5].AppId, "2440510", "steam id");
                Eq(e[5].Name, "Ridge Runner", "steam name");
                Eq(DownloadDemo.Parse("file|..\\evil.txt|5;file|a/b|5;file||5;file|x|-3;nope|1;many|0;steam|abc|X;file|ok.txt|5|-1").Count, 0, "broken items are left out");
                List<DownloadDemoEvent> rs = DownloadDemo.Parse("rename|Essay.docx|30000|900;save|Lab.docx|20000|1200");
                Eq(rs.Count, 2, "rename and save items");
                Eq(rs[0].Kind + "|" + rs[0].Name + "|" + rs[0].AtMs, "rename|Essay.docx|900", "rename");
                Eq(rs[1].Kind + "|" + rs[1].Name + "|" + rs[1].Size, "save|Lab.docx|20000", "save");
                Eq(DownloadDemo.Parse(null).Count, 0, "no switch");
                Eq(DownloadDemo.Parse("many|999999").Count == 1 ? DownloadDemo.Parse("many|999999")[0].Count : 0, DownloadDemo.MaxMany, "many is capped");
                Check(DownloadDemo.GameOpenAt("1", 5), "1 = a game all the time");
                Check(!DownloadDemo.GameOpenAt(null, 5), "no switch: no game");
                Check(DownloadDemo.GameOpenAt("1000-5000", 3000), "inside the window");
                Check(!DownloadDemo.GameOpenAt("1000-5000", 6000), "after the window");
                Check(!DownloadDemo.GameOpenAt("x-y", 10), "broken: no game");
            });
        }

        private static FinishedFile F(string name, long size)
        {
            return new FinishedFile { Path = "C:\\Downloads\\" + name, Name = name, Size = size };
        }
    }
}
