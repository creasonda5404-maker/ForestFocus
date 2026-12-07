using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ForestFocus.Core
{
    /// <summary>A rectangle in physical pixels of the virtual screen (all monitors; it can start left of or above 0).</summary>
    public struct GrabBox
    {
        public int X, Y, W, H;

        public GrabBox(int x, int y, int w, int h) { X = x; Y = y; W = w; H = h; }

        public int Right { get { return X + W; } }
        public int Bottom { get { return Y + H; } }
        public bool IsEmpty { get { return W <= 0 || H <= 0; } }

        public bool Contains(int x, int y) { return x >= X && y >= Y && x < Right && y < Bottom; }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0},{1} {2}x{3}", X, Y, W, H);
        }
    }

    /// <summary>A point of a mark, in pixels of the picture.</summary>
    public struct GrabPoint
    {
        public double X, Y;
        public GrabPoint(double x, double y) { X = x; Y = y; }
    }

    /// <summary>The area you drag over the frozen screen.</summary>
    public static class GrabRect
    {
        /// <summary>A drag smaller than this (in either direction) is a click, not an area.</summary>
        public const int MinSize = 4;

        /// <summary>
        /// The rectangle between where the drag started and where the pointer is now, whatever the direction of the
        /// drag, kept inside <paramref name="bounds"/> (the virtual screen). Both points are first moved into the
        /// bounds, so a drag that leaves the screen ends at its edge.
        /// </summary>
        public static GrabBox FromPoints(int x1, int y1, int x2, int y2, GrabBox bounds)
        {
            x1 = Clamp(x1, bounds.X, bounds.Right);
            x2 = Clamp(x2, bounds.X, bounds.Right);
            y1 = Clamp(y1, bounds.Y, bounds.Bottom);
            y2 = Clamp(y2, bounds.Y, bounds.Bottom);
            return new GrabBox(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));
        }

        /// <summary>True when the area is big enough to be meant (not a slip of the mouse).</summary>
        public static bool Usable(GrabBox r) { return r.W >= MinSize && r.H >= MinSize; }

        /// <summary>The part of <paramref name="r"/> that lies inside <paramref name="bounds"/> (empty when none).</summary>
        public static GrabBox Clip(GrabBox r, GrabBox bounds)
        {
            int l = Math.Max(r.X, bounds.X), t = Math.Max(r.Y, bounds.Y);
            int rr = Math.Min(r.Right, bounds.Right), b = Math.Min(r.Bottom, bounds.Bottom);
            if (rr <= l || b <= t) return new GrabBox(l, t, 0, 0);
            return new GrabBox(l, t, rr - l, b - t);
        }

        /// <summary>The size shown beside the area while you drag: "1280 × 720".</summary>
        public static string SizeText(GrabBox r)
        {
            return r.W.ToString(CultureInfo.InvariantCulture) + " × " + r.H.ToString(CultureInfo.InvariantCulture);
        }

        private static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }
    }

    /// <summary>
    /// Physical pixels (what Windows' screen copy and the pointer give) and the device-independent units a window
    /// draws in. A window's scale is its monitor's setting: 1.25 at 125 %. The overlay works in pixels and maps back.
    /// </summary>
    public static class GrabMap
    {
        /// <summary>A screen pixel to a position inside a window whose top-left is at <paramref name="originPx"/>.</summary>
        public static double ToDip(int px, int originPx, double scale)
        {
            if (scale <= 0) scale = 1;
            return (px - originPx) / scale;
        }

        /// <summary>A position inside the window back to the screen pixel it covers.</summary>
        public static int ToPx(double dip, int originPx, double scale)
        {
            if (scale <= 0) scale = 1;
            return originPx + (int)Math.Floor(dip * scale + 1e-6);
        }
    }

    /// <summary>Colours as the owner copies them: "#RRGGBB".</summary>
    public static class GrabColour
    {
        public static string Hex(byte r, byte g, byte b)
        {
            return "#" + r.ToString("X2", CultureInfo.InvariantCulture) + g.ToString("X2", CultureInfo.InvariantCulture) + b.ToString("X2", CultureInfo.InvariantCulture);
        }

        /// <summary>Reads "#RRGGBB" or "RRGGBB" (any case). False for anything else.</summary>
        public static bool TryParse(string hex, out byte r, out byte g, out byte b)
        {
            r = g = b = 0;
            if (hex == null) return false;
            string s = hex.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length != 6) return false;
            int v;
            if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return false;
            r = (byte)((v >> 16) & 0xFF);
            g = (byte)((v >> 8) & 0xFF);
            b = (byte)(v & 0xFF);
            return true;
        }

        /// <summary>The same colour written the one way the app keeps it ("#A7D39F"), or null when it is not one.</summary>
        public static string Normal(string hex)
        {
            byte r, g, b;
            return TryParse(hex, out r, out g, out b) ? Hex(r, g, b) : null;
        }

        /// <summary>True for a light colour: a frame drawn around it must be dark to be seen.</summary>
        public static bool Light(byte r, byte g, byte b)
        {
            return 0.2126 * r + 0.7152 * g + 0.0722 * b >= 140;
        }
    }

    /// <summary>The last colours picked: newest first, each once, at most six.</summary>
    public sealed class GrabSwatches
    {
        public const int Max = 6;
        private readonly List<string> _items = new List<string>();

        public IList<string> Items { get { return _items.AsReadOnly(); } }
        public int Count { get { return _items.Count; } }

        /// <summary>Puts a colour in front (moved there when it was already in the list). False for a non-colour.</summary>
        public bool Add(string hex)
        {
            string h = GrabColour.Normal(hex);
            if (h == null) return false;
            _items.Remove(h);
            _items.Insert(0, h);
            while (_items.Count > Max) _items.RemoveAt(_items.Count - 1);
            return true;
        }

        public void Clear() { _items.Clear(); }
    }

    /// <summary>The round magnifier of the colour picker: 9 x 9 screen pixels around the pointer.</summary>
    public static class GrabLoupe
    {
        public const int Cells = 9;

        /// <summary>
        /// The picture pixel shown in cell (cx, cy) while the pointer is on pixel (px, py) of a w x h picture. The
        /// middle cell is the pointer's own pixel. False when that pixel lies outside the picture (drawn empty).
        /// </summary>
        public static bool Cell(int px, int py, int cx, int cy, int w, int h, out int sx, out int sy)
        {
            sx = px + cx - Cells / 2;
            sy = py + cy - Cells / 2;
            return sx >= 0 && sy >= 0 && sx < w && sy < h;
        }

        /// <summary>
        /// Where the magnifier goes: below and to the right of the pointer, flipped to the other side near the right or
        /// bottom edge of the area it is drawn in, so it is always whole on screen.
        /// </summary>
        public static void Place(double px, double py, double w, double h, double areaW, double areaH, double gap, out double x, out double y)
        {
            x = px + gap;
            y = py + gap;
            if (x + w > areaW) x = px - gap - w;
            if (y + h > areaH) y = py - gap - h;
            if (x < 0) x = 0;
            if (y < 0) y = 0;
        }
    }

    /// <summary>File names of saved screenshots: "Screenshot 2026-12-05 145812.png", never overwriting one.</summary>
    public static class GrabFiles
    {
        public const string Folder = "Screenshots";

        public static string Name(DateTime local)
        {
            return "Screenshot " + local.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture) + ".png";
        }

        /// <summary>The name itself when it is free, else "name (2).png", "name (3).png" ... (the first free one).</summary>
        public static string Unique(string name, Func<string, bool> exists)
        {
            if (exists == null || !exists(name)) return name;
            string stem = name, ext = "";
            int dot = name.LastIndexOf('.');
            if (dot > 0) { stem = name.Substring(0, dot); ext = name.Substring(dot); }
            for (int i = 2; i < 10000; i++)
            {
                string n = stem + " (" + i.ToString(CultureInfo.InvariantCulture) + ")" + ext;
                if (!exists(n)) return n;
            }
            return stem + " " + Guid.NewGuid().ToString("N").Substring(0, 8) + ext;
        }
    }

    public enum MarkKind { Pen, Highlighter, Arrow, Box }

    /// <summary>One stroke of the markup editor, in pixels of the picture.</summary>
    public sealed class GrabMark
    {
        public MarkKind Kind;
        public string Colour = "#A7D39F";
        public double Width = 4;
        public readonly List<GrabPoint> Points = new List<GrabPoint>();

        /// <summary>A mark that would draw nothing (a click without a drag) is not kept.</summary>
        public bool Visible
        {
            get
            {
                if (Points.Count == 0) return false;
                if (Kind == MarkKind.Pen || Kind == MarkKind.Highlighter) return true;
                GrabPoint a = Points[0], b = Points[Points.Count - 1];
                double dx = b.X - a.X, dy = b.Y - a.Y;
                if (Kind == MarkKind.Box) return Math.Abs(dx) >= 2 && Math.Abs(dy) >= 2;
                return Math.Sqrt(dx * dx + dy * dy) >= 4;
            }
        }
    }

    /// <summary>The editor's marks in the order they were drawn; Undo takes the last one away.</summary>
    public sealed class GrabMarks
    {
        public const int Max = 500;
        private readonly List<GrabMark> _items = new List<GrabMark>();

        public IList<GrabMark> Items { get { return _items.AsReadOnly(); } }
        public int Count { get { return _items.Count; } }
        public bool CanUndo { get { return _items.Count > 0; } }

        /// <summary>Keeps a finished mark. False (and nothing kept) for an empty one or past the limit.</summary>
        public bool Add(GrabMark m)
        {
            if (m == null || !m.Visible || _items.Count >= Max) return false;
            _items.Add(m);
            return true;
        }

        public bool Undo()
        {
            if (_items.Count == 0) return false;
            _items.RemoveAt(_items.Count - 1);
            return true;
        }
    }

    /// <summary>The head of an arrow: a filled triangle at the end the drag went to.</summary>
    public static class GrabArrow
    {
        /// <summary>
        /// For a line from (x1, y1) to (x2, y2) drawn <paramref name="width"/> wide: the two back corners of the head
        /// and the point where the line meets it. The head grows with the line's width but never takes more than
        /// half of a short arrow.
        /// </summary>
        public static void Head(double x1, double y1, double x2, double y2, double width, out GrabPoint left, out GrabPoint right, out GrabPoint neck)
        {
            double dx = x2 - x1, dy = y2 - y1;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-6) { left = right = neck = new GrabPoint(x2, y2); return; }
            double ux = dx / len, uy = dy / len;
            double head = Math.Min(Math.Max(width * 4.2, 12), len * 0.5);
            double half = head * 0.55;
            double bx = x2 - ux * head, by = y2 - uy * head;
            left = new GrabPoint(bx - uy * half, by + ux * half);
            right = new GrabPoint(bx + uy * half, by - ux * half);
            // the line stops a little inside the head, so its round end never shows past the point
            neck = new GrabPoint(x2 - ux * head * 0.6, y2 - uy * head * 0.6);
        }

        public static double HeadLength(double width, double len)
        {
            return Math.Min(Math.Max(width * 4.2, 12), len * 0.5);
        }
    }

    /// <summary>How big the picture is shown in the editor, and the size of its marks.</summary>
    public static class GrabFit
    {
        /// <summary>
        /// The factor that shows a w x h picture within <paramref name="share"/> of a monitor's width and height
        /// (0.8 = 80 %); never above 1, so a small picture is shown pixel for pixel.
        /// </summary>
        public static double Scale(int w, int h, int monitorW, int monitorH, double share)
        {
            if (w <= 0 || h <= 0 || monitorW <= 0 || monitorH <= 0) return 1;
            double s = Math.Min(monitorW * share / w, monitorH * share / h);
            return Math.Min(1, s);
        }

        /// <summary>
        /// The width of a mark in pixels of the picture: what the owner sees on screen, made bigger when the picture is
        /// shown smaller than it is, so a stroke looks the same on screen as in the saved file at its own size.
        /// </summary>
        public static double MarkWidth(MarkKind kind, double shownScale)
        {
            double onScreen = kind == MarkKind.Highlighter ? 16 : (kind == MarkKind.Pen ? 3.5 : 4);
            if (shownScale <= 0) shownScale = 1;
            return Math.Round(onScreen / shownScale * 2) / 2;
        }
    }

    /// <summary>The four markup colours: the app's accent first, then a red, a yellow and white.</summary>
    public static class GrabInk
    {
        public static readonly string[] Others = { "#F26D6D", "#F5C84C", "#FFFFFF" };
        public static readonly string[] Names = { "Accent", "Red", "Yellow", "White" };

        public static string[] Colours(string accentHex)
        {
            string a = GrabColour.Normal(accentHex) ?? "#A7D39F";
            return new[] { a, Others[0], Others[1], Others[2] };
        }

        /// <summary>How much of the highlighter's colour covers the picture (it stays see-through).</summary>
        public const double HighlighterAlpha = 0.42;
    }

    /// <summary>Text read from the screen.</summary>
    public static class GrabText
    {
        /// <summary>The recognised lines as one text: each line trimmed, empty ones left out, Windows line breaks.</summary>
        public static string Join(IEnumerable<string> lines)
        {
            var sb = new StringBuilder();
            if (lines == null) return "";
            foreach (string l in lines)
            {
                string t = (l ?? "").Trim();
                if (t.Length == 0) continue;
                if (sb.Length > 0) sb.Append("\r\n");
                sb.Append(t);
            }
            return sb.ToString();
        }

        /// <summary>The first line, cut with "…" when longer than <paramref name="max"/> letters (for the card).</summary>
        public static string FirstLine(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string l = text.Replace("\r\n", "\n").Split('\n')[0].Trim();
            if (max < 2) max = 2;
            return l.Length <= max ? l : l.Substring(0, max - 1).TrimEnd() + "…";
        }

        /// <summary>
        /// How much to enlarge (or shrink) an area before reading it: screen text is small, and Windows reads it better
        /// twice as big; never past the reader's largest side.
        /// </summary>
        public static double ReadScale(int w, int h, int maxSide)
        {
            if (w <= 0 || h <= 0 || maxSide <= 0) return 1;
            int side = Math.Max(w, h);
            if (side > maxSide) return (double)maxSide / side;
            if (side * 2 <= maxSide && side <= 1200) return 2;
            return 1;
        }

        /// <summary>The card after reading: its title and line.</summary>
        public static void Card(GrabReadResult r, string text, out string title, out string line)
        {
            if (r == GrabReadResult.NoLanguage)
            {
                title = "Text reading is not set up";
                line = "Add a language in Settings > Time & language > Language";
            }
            else if (r == GrabReadResult.Failed)
            {
                title = "Could not read the text";
                line = "Try a bigger area";
            }
            else if (string.IsNullOrEmpty(text))
            {
                title = "No text found there";
                line = "Try a bigger area, or one with clearer text";
            }
            else
            {
                title = "Text copied";
                line = FirstLine(text, 44);
            }
        }
    }

    public enum GrabReadResult { Read, NoLanguage, Failed }

    /// <summary>
    /// When the screen may be read. One rule for every capture: never in a test run (its "screen" is a picture of
    /// its own), never while a game is open or a full screen program is in front.
    /// </summary>
    public static class GrabGate
    {
        public const string GameWords = "Not while a game is open";

        /// <summary>Null when the buttons may work; otherwise what their tooltip says.</summary>
        public static string Blocked(bool gameOpen, bool exclusive)
        {
            return gameOpen || exclusive ? GameWords : null;
        }

        /// <summary>The real screen is read only outside a test run and only when nothing blocks it.</summary>
        public static bool MayReadScreen(bool testRun, bool gameOpen, bool exclusive)
        {
            return !testRun && Blocked(gameOpen, exclusive) == null;
        }
    }
}
