using System;
using System.Collections.Generic;
using System.Text;
using ForestFocus.App;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        /// <summary>Unit tests of: screenshots with markup, the colour picker, text from the screen.</summary>
        private static void GrabTests()
        {
            Run("grab: the area from two points, any direction, kept on the screen", () =>
            {
                var screen = new GrabBox(0, 0, 1920, 1080);
                GrabBox a = GrabRect.FromPoints(100, 200, 400, 500, screen);
                Eq(a.ToString(), "100,200 300x300", "down and right");
                Eq(GrabRect.FromPoints(400, 500, 100, 200, screen).ToString(), "100,200 300x300", "up and left gives the same area");
                Eq(GrabRect.FromPoints(400, 200, 100, 500, screen).ToString(), "100,200 300x300", "down and left");
                Eq(GrabRect.FromPoints(100, 500, 400, 200, screen).ToString(), "100,200 300x300", "up and right");
                Eq(GrabRect.FromPoints(1800, 1000, 2500, 1500, screen).ToString(), "1800,1000 120x80", "a drag past the edge stops at the edge");
                Eq(GrabRect.FromPoints(-50, -50, 30, 40, screen).ToString(), "0,0 30x40", "a drag from outside starts at the edge");
                Eq(GrabRect.FromPoints(5, 5, 5, 5, screen).W, 0, "a click is no area");
                Check(!GrabRect.Usable(GrabRect.FromPoints(10, 10, 12, 40, screen)), "two pixels wide is a slip, not an area");
                Check(!GrabRect.Usable(GrabRect.FromPoints(10, 10, 40, 13, screen)), "three pixels high is a slip, not an area");
                Check(GrabRect.Usable(GrabRect.FromPoints(10, 10, 14, 14, screen)), "four by four is the smallest area");
                Eq(GrabRect.SizeText(a), "300 × 300", "the size shown beside the area");
            });

            Run("grab: monitors left of and above the main one (negative coordinates)", () =>
            {
                // a second monitor to the left (-1920..0) and one above the main one (0..-1080)
                var virt = new GrabBox(-1920, -1080, 3840, 2160);
                GrabBox a = GrabRect.FromPoints(-100, -50, 200, 300, virt);
                Eq(a.ToString(), "-100,-50 300x350", "an area across the monitors' border");
                Eq(GrabRect.FromPoints(-3000, -2000, -1800, -1000, virt).ToString(), "-1920,-1080 120x80", "clamped at the far top-left corner");
                Check(a.Contains(-100, -50) && !a.Contains(200, 300), "the left/top edge is inside, the right/bottom edge is not");
                Eq(GrabRect.Clip(new GrabBox(-2000, 100, 300, 50), virt).ToString(), "-1920,100 220x50", "the part on the screen");
                Check(GrabRect.Clip(new GrabBox(2000, 100, 50, 50), virt).IsEmpty, "nothing of it on the screen");
            });

            Run("grab: screen pixels and window units at 100/125/150/175 %", () =>
            {
                Eq(GrabMap.ToDip(500, 0, 1.0), 500.0, "100 %: the same");
                Eq(GrabMap.ToDip(500, 0, 1.25), 400.0, "125 %");
                Eq(GrabMap.ToDip(600, 0, 1.5), 400.0, "150 %");
                Eq(GrabMap.ToDip(700, 0, 1.75), 400.0, "175 %");
                Eq(GrabMap.ToPx(400, 0, 1.25), 500, "125 % back");
                Eq(GrabMap.ToPx(400, 0, 1.5), 600, "150 % back");
                Eq(GrabMap.ToPx(400, 0, 1.75), 700, "175 % back");
                Eq(GrabMap.ToDip(-1920, -1920, 1.5), 0.0, "a window that starts left of the main monitor");
                Eq(GrabMap.ToPx(10, -1920, 1.5), -1905, "and back, negative");
                bool round = true;
                foreach (double s in new[] { 1.0, 1.25, 1.5, 1.75 })
                    for (int px = -2000; px <= 2000; px += 7)
                        if (GrabMap.ToPx(GrabMap.ToDip(px, -2000, s), -2000, s) != px) round = false;
                Check(round, "every pixel maps to a window unit and back to itself at every scale");
                Eq(GrabMap.ToDip(100, 0, 0), 100.0, "a missing scale counts as 100 %");
            });

            Run("grab: colours as #RRGGBB", () =>
            {
                Eq(GrabColour.Hex(167, 211, 159), "#A7D39F", "the accent");
                Eq(GrabColour.Hex(0, 0, 0), "#000000", "black");
                Eq(GrabColour.Hex(255, 255, 255), "#FFFFFF", "white");
                Eq(GrabColour.Hex(1, 2, 10), "#01020A", "two digits each, capitals");
                byte r, g, b;
                Check(GrabColour.TryParse("#a7d39f", out r, out g, out b) && r == 167 && g == 211 && b == 159, "read back, small letters");
                Check(GrabColour.TryParse("A7D39F", out r, out g, out b), "read without #");
                Check(!GrabColour.TryParse("#A7D3", out r, out g, out b), "too short");
                Check(!GrabColour.TryParse("#GGGGGG", out r, out g, out b), "not hex");
                Check(!GrabColour.TryParse(null, out r, out g, out b), "nothing");
                Eq(GrabColour.Normal(" #ff8800 "), "#FF8800", "written the one way");
                Check(GrabColour.Light(255, 255, 255) && !GrabColour.Light(0, 0, 0), "white is light, black is not");
                Check(!GrabColour.Light(30, 60, 200), "a deep blue is dark");
            });

            Run("grab: the last colours (newest first, no doubles, six at most)", () =>
            {
                var s = new GrabSwatches();
                Check(s.Add("#111111") && s.Add("#222222") && s.Add("#333333"), "added");
                Eq(s.Items[0], "#333333", "newest first");
                s.Add("#111111");
                Eq(s.Count, 3, "a colour picked again is not doubled");
                Eq(s.Items[0], "#111111", "it moves to the front");
                Eq(s.Items[2], "#222222", "the others move back");
                s.Add("#abcdef");
                Eq(s.Items[0], "#ABCDEF", "kept in capitals");
                s.Add("ABCDEF");
                Eq(s.Count, 4, "the same colour in another spelling is not doubled");
                for (int i = 0; i < 10; i++) s.Add(GrabColour.Hex((byte)i, 0, 0));
                Eq(s.Count, GrabSwatches.Max, "never more than six");
                Eq(s.Items[0], "#090000", "the newest stays");
                Check(!s.Add("blue"), "not a colour");
                s.Clear();
                Eq(s.Count, 0, "cleared");
            });

            Run("grab: the magnifier's 9 x 9 pixels and where it is drawn", () =>
            {
                int sx, sy;
                Check(GrabLoupe.Cell(100, 50, 4, 4, 200, 100, out sx, out sy) && sx == 100 && sy == 50, "the middle cell is the pointer's pixel");
                Check(GrabLoupe.Cell(100, 50, 0, 0, 200, 100, out sx, out sy) && sx == 96 && sy == 46, "the top-left cell is four pixels up and left");
                Check(GrabLoupe.Cell(100, 50, 8, 8, 200, 100, out sx, out sy) && sx == 104 && sy == 54, "the bottom-right cell");
                Check(!GrabLoupe.Cell(1, 1, 0, 0, 200, 100, out sx, out sy), "beyond the picture's corner: drawn empty");
                Check(!GrabLoupe.Cell(199, 99, 8, 8, 200, 100, out sx, out sy), "beyond the far corner: drawn empty");
                double x, y;
                GrabLoupe.Place(100, 100, 120, 150, 1600, 900, 20, out x, out y);
                Check(x == 120 && y == 120, "below and right of the pointer");
                GrabLoupe.Place(1550, 880, 120, 150, 1600, 900, 20, out x, out y);
                Check(x == 1410 && y == 710, "flipped to the left and above near the far corner");
                GrabLoupe.Place(10, 880, 120, 150, 130, 160, 20, out x, out y);
                Check(x >= 0 && y >= 0, "never off the area");
            });

            Run("grab: file names and the (2) rule", () =>
            {
                Eq(GrabFiles.Name(new DateTime(2026, 12, 5, 14, 58, 12)), "Screenshot 2026-12-05 145812.png", "the name");
                Eq(GrabFiles.Name(new DateTime(2026, 1, 2, 3, 4, 5)), "Screenshot 2026-01-02 030405.png", "leading zeros");
                var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Eq(GrabFiles.Unique("Screenshot 2026-12-05 145812.png", taken.Contains), "Screenshot 2026-12-05 145812.png", "free: the name itself");
                taken.Add("Screenshot 2026-12-05 145812.png");
                Eq(GrabFiles.Unique("Screenshot 2026-12-05 145812.png", taken.Contains), "Screenshot 2026-12-05 145812 (2).png", "taken: (2)");
                taken.Add("Screenshot 2026-12-05 145812 (2).png");
                Eq(GrabFiles.Unique("Screenshot 2026-12-05 145812.png", taken.Contains), "Screenshot 2026-12-05 145812 (3).png", "then (3)");
                taken.Add("screenshot 2026-12-05 145812 (3).PNG");
                Eq(GrabFiles.Unique("Screenshot 2026-12-05 145812.png", taken.Contains), "Screenshot 2026-12-05 145812 (4).png", "Windows names ignore case");
                Eq(GrabFiles.Unique("x.png", null), "x.png", "no check given");
                Check(GrabFiles.Name(DateTime.Now).IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) < 0, "a name Windows accepts");
            });

            Run("grab: the editor's marks and undo", () =>
            {
                var marks = new GrabMarks();
                Check(!marks.CanUndo && !marks.Undo(), "nothing to undo at first");
                var pen = new GrabMark { Kind = MarkKind.Pen };
                pen.Points.Add(new GrabPoint(1, 1));
                pen.Points.Add(new GrabPoint(5, 9));
                Check(marks.Add(pen), "a pen stroke is kept");
                var dot = new GrabMark { Kind = MarkKind.Arrow };
                dot.Points.Add(new GrabPoint(10, 10));
                dot.Points.Add(new GrabPoint(11, 11));
                Check(!marks.Add(dot), "an arrow without length is not kept");
                var flat = new GrabMark { Kind = MarkKind.Box };
                flat.Points.Add(new GrabPoint(10, 10));
                flat.Points.Add(new GrabPoint(80, 11));
                Check(!marks.Add(flat), "a box without height is not kept");
                Check(!marks.Add(new GrabMark()), "an empty mark is not kept");
                var box = new GrabMark { Kind = MarkKind.Box };
                box.Points.Add(new GrabPoint(10, 10));
                box.Points.Add(new GrabPoint(80, 60));
                Check(marks.Add(box), "a box is kept");
                Eq(marks.Count, 2, "two marks");
                Check(marks.Undo(), "undo");
                Eq(marks.Count, 1, "the box is gone");
                Check(ReferenceEquals(marks.Items[0], pen), "the pen stroke stays");
                Check(marks.Undo() && !marks.CanUndo, "undo again: empty");
                for (int i = 0; i < GrabMarks.Max + 5; i++) { var m = new GrabMark { Kind = MarkKind.Pen }; m.Points.Add(new GrabPoint(i, i)); marks.Add(m); }
                Eq(marks.Count, GrabMarks.Max, "a limit, so the editor never grows without end");
            });

            Run("grab: the arrow's head", () =>
            {
                GrabPoint l, r, n;
                GrabArrow.Head(0, 0, 100, 0, 4, out l, out r, out n);
                double head = GrabArrow.HeadLength(4, 100);
                Check(Math.Abs(l.X - (100 - head)) < 1e-9 && Math.Abs(r.X - (100 - head)) < 1e-9, "the back corners lie one head length before the tip");
                Check(Math.Abs(l.Y + r.Y) < 1e-9 && Math.Abs(l.Y) > 1, "they lie on both sides of the line, equally far");
                Check(n.X > 100 - head && n.X < 100, "the line ends inside the head");
                GrabArrow.Head(0, 0, 0, 20, 4, out l, out r, out n);
                Check(Math.Abs(GrabArrow.HeadLength(4, 20) - 10) < 1e-9, "a short arrow's head takes half of it at most");
                Check(Math.Abs(l.Y - 10) < 1e-9 && Math.Abs(r.Y - 10) < 1e-9, "pointing down: corners half way");
                GrabArrow.Head(50, 50, 50, 50, 4, out l, out r, out n);
                Check(l.X == 50 && r.Y == 50, "no length: no head, nothing odd");
                Check(GrabArrow.HeadLength(10, 1000) > GrabArrow.HeadLength(3, 1000), "a thicker line has a bigger head");
            });

            Run("grab: the editor shows at most 80 % of the monitor", () =>
            {
                Eq(GrabFit.Scale(800, 600, 1920, 1080, 0.8), 1.0, "a small picture pixel for pixel");
                Check(Math.Abs(GrabFit.Scale(1920, 1080, 1920, 1080, 0.8) - 0.8) < 1e-9, "the whole screen at 80 %");
                Check(Math.Abs(GrabFit.Scale(3840, 1080, 1920, 1080, 0.8) - 0.4) < 1e-9, "a wide picture by its width");
                Check(Math.Abs(GrabFit.Scale(500, 2000, 1920, 1080, 0.8) - 0.432) < 1e-9, "a tall picture by its height");
                Eq(GrabFit.Scale(0, 0, 1920, 1080, 0.8), 1.0, "nothing: no scaling");
                Check(GrabFit.MarkWidth(MarkKind.Pen, 0.5) > GrabFit.MarkWidth(MarkKind.Pen, 1), "a picture shown smaller gets wider marks");
                Check(GrabFit.MarkWidth(MarkKind.Highlighter, 1) > GrabFit.MarkWidth(MarkKind.Box, 1), "the highlighter is the widest");
            });

            Run("grab: the four markup colours", () =>
            {
                string[] c = GrabInk.Colours("#a7d39f");
                Eq(c.Length, 4, "four");
                Eq(c[0], "#A7D39F", "the accent first");
                Eq(GrabInk.Colours("nonsense")[0], "#A7D39F", "no accent: the forest one");
                Check(new HashSet<string>(c).Count == 4, "four different colours");
                Eq(GrabInk.Names.Length, 4, "each has a name for its tooltip");
            });

            Run("grab: text read from the screen", () =>
            {
                Eq(GrabText.Join(new[] { "  First line ", "", "Second line", "   " }), "First line\r\nSecond line", "trimmed, empty lines left out");
                Eq(GrabText.Join(new string[0]), "", "nothing read");
                Eq(GrabText.Join(null), "", "no list");
                Eq(GrabText.Join(new[] { "one" }), "one", "one line, no line break");
                Eq(GrabText.FirstLine("Hello there\r\nsecond", 40), "Hello there", "the first line for the card");
                Eq(GrabText.FirstLine("abcdefghij", 6), "abcde…", "cut with an ellipsis");
                Eq(GrabText.FirstLine("", 6), "", "empty");
                Eq(GrabText.ReadScale(300, 80, 2600), 2.0, "a small area is read twice as big");
                Eq(GrabText.ReadScale(2000, 900, 2600), 1.0, "a big one as it is");
                Eq(GrabText.ReadScale(5200, 1000, 2600), 0.5, "a too big one is shrunk to the reader's largest side");
                string t, l;
                GrabText.Card(GrabReadResult.Read, "Read pages 40 to 62\r\nnext", out t, out l);
                Check(t == "Text copied" && l == "Read pages 40 to 62", "found: Text copied and the first line");
                GrabText.Card(GrabReadResult.Read, "", out t, out l);
                Eq(t, "No text found there", "found nothing");
                GrabText.Card(GrabReadResult.NoLanguage, "", out t, out l);
                Check(t == "Text reading is not set up" && l.Contains("Settings > Time & language > Language"), "no language: what to do, in plain words");
            });

            Run("grab: the real screen is never read in a test run or during a game", () =>
            {
                Check(!GrabGate.MayReadScreen(true, false, false), "a test run never reads the screen");
                Check(!GrabGate.MayReadScreen(true, true, true), "not even when everything else would say no too");
                Check(!GrabGate.MayReadScreen(false, true, false), "not while a game is open");
                Check(!GrabGate.MayReadScreen(false, false, true), "not while a full screen program is in front");
                Check(GrabGate.MayReadScreen(false, false, false), "the real app, nothing in the way: yes");
                Eq(GrabGate.Blocked(true, false), "Not while a game is open", "what the buttons say");
                Eq(GrabGate.Blocked(false, false), null, "nothing in the way");
            });

            Run("grab: Windows reads a sentence from a picture drawn here (text recognition)", () =>
            {
                if (!GrabOcr.HasLanguage)
                {
                    Console.WriteLine("    SKIPPED: Windows has no text recognition language here (not a failure)");
                    return;
                }
                const string sentence = "Forest Focus reads this sentence";
                int w = 900, h = 140;
                byte[] px = SentencePicture(sentence, w, h);
                GrabReading r = GrabOcr.ReadAsync(px, w, h).Result;
                Eq(r.Result, GrabReadResult.Read, "read without trouble");
                Eq(Letters(r.Text), Letters(sentence), "the sentence comes back word for word (letters compared)");
                GrabReading empty = GrabOcr.ReadAsync(new byte[16 * 16 * 4], 16, 16).Result;
                Check(empty.Result != GrabReadResult.NoLanguage && empty.Text.Length == 0, "an empty picture: no text");
                int side = GrabOcr.MaxSide + 1;
                GrabReading big = GrabOcr.ReadAsync(new byte[side * 8 * 4], side, 8).Result;
                Check(big.Result != GrabReadResult.NoLanguage && big.Text.Length == 0, "wider than the reader takes: nothing read, no crash");
                GrabReading broken = GrabOcr.ReadAsync(new byte[10], 16, 16).Result;
                Eq(broken.Result, GrabReadResult.Failed, "fewer pixels than the size says: failed, no crash");
            });

            Run("grab: what the owner reads when reading fails, and the reader's size limits", () =>
            {
                string t, l;
                GrabText.Card(GrabReadResult.Failed, "", out t, out l);
                Check(t == "Could not read the text" && l.Length > 0, "a failed reading says so");
                GrabText.Card(GrabReadResult.Failed, "stale text", out t, out l);
                Eq(t, "Could not read the text", "a failed reading never claims a copy");
                Eq(GrabText.ReadScale(1200, 100, 10000), 2.0, "up to 1200 pixels: read twice as big");
                Eq(GrabText.ReadScale(1201, 100, 10000), 1.0, "past 1200 pixels: as it is");
                Eq(GrabText.ReadScale(6000, 100, 10000), 1.0, "twice as big would pass the limit: as it is");
                double f = GrabText.ReadScale(11520, 2160, 10000);
                Check(f < 1 && Math.Round(11520 * f) <= 10000 && Math.Round(2160 * f) <= 10000, "three 4K monitors side by side: shrunk inside the limit");
                Eq(GrabText.ReadScale(0, 10, 10000), 1.0, "no area: no scaling");
                Eq(GrabText.FirstLine("  \r\nsecond", 10), "", "a first line of spaces stays empty");
            });
        }

        /// <summary>Black text on white, drawn with Windows' own font, as 32-bit BGRA pixels.</summary>
        private static byte[] SentencePicture(string text, int w, int h)
        {
            using (var bmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
                using (var font = new System.Drawing.Font("Segoe UI", 34, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Pixel))
                {
                    g.Clear(System.Drawing.Color.White);
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.DrawString(text, font, System.Drawing.Brushes.Black, 30, 40);
                }
                var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    var bytes = new byte[w * h * 4];
                    for (int y = 0; y < h; y++)
                        System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * w * 4, w * 4);
                    return bytes;
                }
                finally { bmp.UnlockBits(data); }
            }
        }

        private static string Letters(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s ?? "") if (char.IsLetter(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }
    }
}
