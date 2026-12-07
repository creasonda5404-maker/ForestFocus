using System;
using System.Collections.Generic;
using System.Text;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        /// <summary>Unit tests of: the shelf (the list of paths, shelf.json, the words of rows and cards).</summary>
        private static void ShelfTests()
        {
            Console.WriteLine("Shelf");
            DateTime t0 = new DateTime(2026, 12, 5, 14, 0, 0, DateTimeKind.Utc);

            Run("shelf: add keeps paths, newest first, the first of a drop on top", () =>
            {
                var s = new ShelfList();
                Eq(s.Add(new[] { @"C:\a\one.pdf" }, t0), 1, "one taken");
                Eq(s.Add(new[] { @"C:\a\two.pdf", @"C:\a\three.pdf" }, t0.AddMinutes(1)), 2, "two taken");
                Eq(s.Count, 3, "three on the shelf");
                Eq(s.Items[0].Path, @"C:\a\two.pdf", "the first of the last drop is on top");
                Eq(s.Items[1].Path, @"C:\a\three.pdf", "then the second of it");
                Eq(s.Items[2].Path, @"C:\a\one.pdf", "the oldest at the bottom");
                Eq(s.Items[0].AddedUtc, t0.AddMinutes(1), "the time it was put there");
            });

            Run("shelf: a path already there moves to the top instead of showing twice", () =>
            {
                var s = new ShelfList();
                s.Add(new[] { @"C:\a\one.pdf", @"C:\a\two.pdf" }, t0);
                Eq(s.Add(new[] { @"c:\A\ONE.pdf" }, t0.AddMinutes(5)), 1, "counted as on the shelf");
                Eq(s.Count, 2, "still two");
                Eq(s.Items[0].Path, @"c:\A\ONE.pdf", "moved to the top (letter case does not make it another file)");
                Eq(s.Add(new[] { @"C:\a\x.txt", @"C:\a\X.TXT" }, t0), 1, "the same path twice in one drop counts once");
                Check(s.Contains(@"C:\a\two.pdf\"), "a closing backslash is the same path");
            });

            Run("shelf: at most 30, the oldest falls off", () =>
            {
                var s = new ShelfList();
                for (int i = 1; i <= 30; i++) s.Add(new[] { @"C:\f\" + i + ".txt" }, t0.AddSeconds(i));
                Eq(s.Count, 30, "thirty");
                s.Add(new[] { @"C:\f\31.txt" }, t0.AddSeconds(31));
                Eq(s.Count, 30, "still thirty");
                Check(!s.Contains(@"C:\f\1.txt"), "the oldest fell off");
                Eq(s.Items[0].Path, @"C:\f\31.txt", "the newest on top");
                var many = new List<string>();
                for (int i = 0; i < 45; i++) many.Add(@"D:\drop\" + i + ".png");
                Eq(s.Add(many, t0), 30, "a drop of 45 keeps 30");
                Eq(s.Items[0].Path, @"D:\drop\0.png", "the first of the drop on top");
                Eq(s.Items[29].Path, @"D:\drop\29.png", "the 30th of the drop at the bottom");
            });

            Run("shelf: remove and clear touch only the list", () =>
            {
                var s = new ShelfList();
                s.Add(new[] { @"C:\a\one.pdf", @"C:\a\two.pdf" }, t0);
                Check(s.Remove(@"C:\A\TWO.PDF"), "removed");
                Check(!s.Remove(@"C:\a\two.pdf"), "a second time: not there");
                Check(!s.Remove("not a path"), "nonsense: nothing");
                Eq(s.Count, 1, "one left");
                s.Clear();
                Eq(s.Count, 0, "empty");
            });

            Run("shelf: only plain file and folder paths are taken", () =>
            {
                Check(ShelfList.IsSafePath(@"C:\Users\me\Desktop\report.pdf"), "a file");
                Check(ShelfList.IsSafePath(@"C:\"), "a whole drive");
                Check(ShelfList.IsSafePath(@"\\server\share\notes.docx"), "a network file");
                Check(ShelfList.IsSafePath(@"\\server\share"), "a network share");
                Check(ShelfList.IsSafePath(@"C:\Users\me\Café ß İ\a b.txt"), "accents and blanks inside");
                Check(!ShelfList.IsSafePath(null), "null");
                Check(!ShelfList.IsSafePath(""), "empty");
                Check(!ShelfList.IsSafePath(@"report.pdf"), "relative");
                Check(!ShelfList.IsSafePath(@"\Users\me\a.txt"), "no drive");
                Check(!ShelfList.IsSafePath("https://example.com/a.pdf"), "a web address");
                Check(!ShelfList.IsSafePath("file:///C:/a.pdf"), "a file address");
                Check(!ShelfList.IsSafePath(@"\\?\C:\a.txt"), "the long-path device form");
                Check(!ShelfList.IsSafePath(@"\\.\PhysicalDrive0"), "a device");
                Check(!ShelfList.IsSafePath(@"C:\a\NUL"), "a reserved device name");
                Check(!ShelfList.IsSafePath(@"C:\a\con.txt"), "a reserved name with an extension");
                Check(!ShelfList.IsSafePath(@"C:\a\b.txt:hidden"), "a hidden stream");
                Check(!ShelfList.IsSafePath(@"C:\a\*.txt"), "a wildcard");
                Check(!ShelfList.IsSafePath("C:\\a\\\"x\".txt"), "a quote");
                Check(!ShelfList.IsSafePath("C:\\a\\b\nc.txt"), "a line break");
                Check(!ShelfList.IsSafePath(@"C:\a\..\Windows\x.exe"), "a step up");
                Check(!ShelfList.IsSafePath(@"C:\a\\b.txt"), "an empty step");
                Check(!ShelfList.IsSafePath(@" C:\a.txt"), "a blank in front");
                Check(!ShelfList.IsSafePath("C:/a/b.txt"), "forward slashes");
                Check(!ShelfList.IsSafePath(@"\\server"), "a server without a share");
                Check(!ShelfList.IsSafePath(@"C:\" + new string('a', 2100)), "too long");
                var s = new ShelfList();
                Eq(s.Add(new[] { "https://x.y/z", @"C:\ok.txt", @"\\.\pipe\x" }, t0), 1, "only the plain path of three is taken");
            });

            Run("shelf: names shown", () =>
            {
                Eq(ShelfList.NameOf(@"C:\Users\me\Lecture 12.pdf"), "Lecture 12.pdf", "a file");
                Eq(ShelfList.NameOf(@"C:\Users\me\Group project\"), "Group project", "a folder with a closing backslash");
                Eq(ShelfList.NameOf(@"C:\"), "C:", "a drive");
                Eq(ShelfList.NameOf(@"\\server\share"), "share", "a share");
                Eq(ShelfList.Clean(@"C:\a\b\"), @"C:\a\b", "kept without the closing backslash");
                Eq(ShelfList.Clean(@"C:\"), @"C:\", "a drive keeps its backslash");
            });

            Run("shelf: shelf.json round trip", () =>
            {
                var s = new ShelfList();
                s.Add(new[] { @"C:\a\one.pdf", @"\\nas\share\two ""q"".txt", @"D:\Fotos\Ü ß é" }, t0);
                string json = s.ToJson();
                ShelfList back = ShelfList.FromJson(json);
                Eq(back.Count, 2, "the path with quotes was never taken, the other two come back");
                Eq(back.Items[0].Path, @"C:\a\one.pdf", "first");
                Eq(back.Items[1].Path, @"D:\Fotos\Ü ß é", "second, with its letters");
                Eq(back.Items[0].AddedUtc, t0, "the time comes back");
                Check(json.Contains("\"items\""), "the file names its list");
            });

            Run("shelf: shelf.json that is broken, too big or edited by someone", () =>
            {
                Eq(ShelfList.FromJson(null).Count, 0, "no file");
                Eq(ShelfList.FromJson("").Count, 0, "empty file");
                Eq(ShelfList.FromJson("{\"items\":[").Count, 0, "cut off");
                Eq(ShelfList.FromJson("[1,2,3]").Count, 0, "not an object");
                Eq(ShelfList.FromJson("{\"items\":\"C:\\\\a.txt\"}").Count, 0, "items that are not a list");
                string mixed = "{\"items\":[{\"path\":\"C:\\\\ok.txt\",\"added\":\"2026-12-05T14:00:00Z\"},{\"path\":5},{\"nopath\":1},\"C:\\\\loose.txt\","
                    + "{\"path\":\"https://evil.example/run.exe\"},{\"path\":\"C:\\\\ok.txt\"},{\"path\":\"C:\\\\x\\\\..\\\\y.exe\"},{\"path\":\"D:\\\\fine.png\",\"added\":\"not a date\"}]}";
                ShelfList m = ShelfList.FromJson(mixed);
                Eq(m.Count, 2, "only the two plain paths are kept");
                Eq(m.Items[1].Path, @"D:\fine.png", "the second one");
                Eq(m.Items[1].AddedUtc, DateTime.MinValue, "a broken time is no time, not a failure");
                var big = new StringBuilder("{\"items\":[");
                for (int i = 0; i < 40; i++) big.Append(i > 0 ? "," : "").Append("{\"path\":\"C:\\\\f\\\\" + i + ".txt\"}");
                big.Append("]}");
                Eq(ShelfList.FromJson(big.ToString()).Count, 30, "never more than 30");
                Eq(ShelfList.FromJson("{\"items\":[{\"path\":\"C:\\\\a.txt\"}]," + new string(' ', ShelfList.MaxFileBytes) + "\"x\":1}").Count, 0, "too big: not read at all");
            });

            Run("shelf: hostile entries in shelf.json are never taken", () =>
            {
                string[] hostile =
                {
                    "relative\\run.exe", "..\\..\\Windows\\System32\\cmd.exe", "C:\\a\\..\\..\\Windows\\cmd.exe", "C:\\a\\.\\b.txt",
                    "\\\\?\\C:\\Windows\\System32\\cmd.exe", "\\\\.\\PhysicalDrive0", "\\\\?\\UNC\\server\\share\\x", "\\??\\C:\\x",
                    "C:\\a\\COM1", "C:\\a\\com0.txt", "C:\\a\\LPT\u00B9", "C:\\a\\CONIN$", "C:\\a\\conout$.log", "\\\\server\\share\\AUX",
                    "https://example.com/x.exe", "file:///C:/x.exe", "ms-settings:privacy", "javascript:alert(1)", "C:x.txt",
                    "C:\\a\\b\u0007.txt", "C:\\a\\b\u0000.txt", "C:\\a\\b\u007F.txt", "C:\\a\\b.txt\r\nC:\\c.txt", "C:\\" + new string('x', 3000),
                    "C:\\a\\b.txt::$DATA", "C:\\a\\run.exe ", "\\\\", "\\\\\\server\\share",
                };
                var sb = new StringBuilder("{\"items\":[");
                for (int i = 0; i < hostile.Length; i++) sb.Append(i > 0 ? "," : "").Append("{\"path\":" + Json.Quote(hostile[i]) + "}");
                sb.Append(",{\"path\":\"D:\\\\Study\\\\plan.txt\"}]}");
                ShelfList s = ShelfList.FromJson(sb.ToString());
                Eq(s.Count, 1, "of the hostile entries none is kept, the plain one is");
                Eq(s.Items[0].Path, @"D:\Study\plan.txt", "the plain one");
                foreach (string h in hostile) Check(!ShelfList.IsSafePath(h), "refused: " + h.Substring(0, Math.Min(40, h.Length)).Replace("\r", "\\r").Replace("\n", "\\n").Replace("\u0000", "\\0").Replace("\u0007", "\\a").Replace("\u007F", "\\x7F"));
                Check(ShelfList.IsSafePath(@"C:\a\console.txt") && ShelfList.IsSafePath(@"C:\a\COM10.txt") && ShelfList.IsSafePath(@"C:\a\nul-notes.txt"), "names that only start like a device are fine");
            });

            Run("shelf: sizes as text", () =>
            {
                Eq(ShelfWords.Size(0), "0 bytes", "empty file");
                Eq(ShelfWords.Size(1), "1 byte", "one byte");
                Eq(ShelfWords.Size(512), "512 bytes", "bytes");
                Eq(ShelfWords.Size(1024), "1 KB", "one KB");
                Eq(ShelfWords.Size(1025), "2 KB", "KB round up, as Explorer does");
                Eq(ShelfWords.Size(88064), "86 KB", "86 KB");
                Eq(ShelfWords.Size(1023 * 1024), "1.0 MB", "four digits of KB never show");
                Eq(ShelfWords.Size(2516582), "2.4 MB", "the PC part's MB");
                Eq(ShelfWords.Size(3L * 1024 * 1024 * 1024), "3.0 GB", "GB");
                Eq(ShelfWords.Size(-1), "", "unknown");
            });

            Run("shelf: a row's second line", () =>
            {
                Eq(ShelfWords.Detail(true, true, false, 88064), "86 KB", "a file: its size");
                Eq(ShelfWords.Detail(true, true, true, 0), "Folder", "a folder");
                Eq(ShelfWords.Detail(true, false, false, 0), "Not found", "gone");
                Eq(ShelfWords.Detail(false, false, false, 0), "", "not looked at yet");
            });

            Run("shelf: the card after a drop", () =>
            {
                Eq(ShelfWords.DropTitle(1, 0), "1 file on the shelf", "one file");
                Eq(ShelfWords.DropTitle(3, 0), "3 files on the shelf", "three files");
                Eq(ShelfWords.DropTitle(0, 1), "1 folder on the shelf", "one folder");
                Eq(ShelfWords.DropTitle(0, 2), "2 folders on the shelf", "two folders");
                Eq(ShelfWords.DropTitle(1, 2), "2 folders and a file on the shelf", "two folders and a file");
                Eq(ShelfWords.DropTitle(3, 1), "A folder and 3 files on the shelf", "a folder and three files");
                Eq(ShelfWords.DropTitle(1, 1), "A folder and a file on the shelf", "one of each");
                Eq(ShelfWords.DropLine(3, 3), "In Tools > Clipboard", "where to find them");
                Eq(ShelfWords.DropLine(30, 45), "The shelf holds 30 at most", "a drop bigger than the shelf");
                Eq(ShelfWords.DropLine(2, 3), "In Tools > Clipboard", "one odd item skipped is not the limit");
            });
        }
    }
}
