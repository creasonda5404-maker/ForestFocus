using System;
using System.Collections.Generic;

namespace ForestFocus.Core
{
    /// <summary>What the crosshair looks like. Sizes are in screen pixels.</summary>
    public sealed class CrosshairSpec
    {
        public string Style = Crosshair.Cross;
        public int Length = 6, Thickness = 2, Gap = 3, Dot = 2, Outline = 0, Opacity = 100;
        public string Color = Crosshair.Invert;

        public CrosshairSpec Clone() { return (CrosshairSpec)MemberwiseClone(); }

        public string Key()
        {
            return Style + "|" + Length + "|" + Thickness + "|" + Gap + "|" + Dot + "|" + Outline + "|" + Opacity + "|" + Color;
        }
    }

    /// <summary>
    /// The Game tab's crosshair: its styles and colours, and the exact pixels each one covers (pure, testable).
    /// Mask values: 0 nothing, 1 the crosshair itself, 2 its outline.
    /// </summary>
    public static class Crosshair
    {
        public const string Cross = "Cross", CrossDot = "CrossDot", Dot = "Dot", T = "T", X = "X", Circle = "Circle", CircleDot = "CircleDot", Chevron = "Chevron";
        public static readonly string[] Styles = { Cross, CrossDot, Dot, T, X, Circle, CircleDot, Chevron };
        public static readonly string[] StyleNames = { "Cross", "Cross + dot", "Dot", "T", "X", "Circle", "Circle + dot", "Chevron" };

        public const string Invert = "Invert";
        public static readonly string[] Colors = { Invert, "Green", "Cyan", "Yellow", "Red", "Pink", "White" };
        public static readonly string[] ColorNames = { "Inverted", "Green", "Cyan", "Yellow", "Red", "Pink", "White" };
        private static readonly uint[] ColorRgb = { 0, 0x00FF66, 0x00FFFF, 0xFFFF00, 0xFF2D3C, 0xFF4DD2, 0xFFFFFF };

        public const string WhenFortnite = "Fortnite", WhenFullscreen = "Fullscreen", WhenAlways = "Always";
        public static readonly string[] Whens = { WhenFortnite, WhenFullscreen, WhenAlways };
        public static readonly string[] WhenNames = { "Fortnite in front", "Any fullscreen game", "Always" };

        public const int MinLength = 1, MaxLength = 30, MinThickness = 1, MaxThickness = 6, MaxGap = 15, MinDot = 1, MaxDot = 8, MaxOutline = 2, MinOpacity = 20;

        public static string CleanStyle(string s) { return Array.IndexOf(Styles, s) >= 0 ? s : Cross; }
        public static string CleanColor(string c) { return Array.IndexOf(Colors, c) >= 0 ? c : Invert; }
        public static string CleanWhen(string w) { return Array.IndexOf(Whens, w) >= 0 ? w : WhenFortnite; }

        /// <summary>The colour as 0xRRGGBB (Inverted: 0, it has none of its own).</summary>
        public static uint Rgb(string color)
        {
            int i = Array.IndexOf(Colors, color);
            return i < 0 ? 0 : ColorRgb[i];
        }

        public static void Clamp(CrosshairSpec s)
        {
            s.Style = CleanStyle(s.Style);
            s.Color = CleanColor(s.Color);
            s.Length = Lim(s.Length, MinLength, MaxLength);
            s.Thickness = Lim(s.Thickness, MinThickness, MaxThickness);
            s.Gap = Lim(s.Gap, 0, MaxGap);
            s.Dot = Lim(s.Dot, MinDot, MaxDot);
            s.Outline = Lim(s.Outline, 0, MaxOutline);
            s.Opacity = Lim(s.Opacity, MinOpacity, 100);
        }

        private static int Lim(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

        /// <summary>Which style parts the steppers change (so the tab only shows the ones that matter).</summary>
        public static bool HasArms(string style) { return style == Cross || style == CrossDot || style == T || style == X || style == Chevron; }
        public static bool HasDot(string style) { return style == Dot || style == CrossDot || style == CircleDot; }
        public static bool HasRing(string style) { return style == Circle || style == CircleDot; }

        /// <summary>
        /// The crosshair's pixels in a square of side 2*half+1; the centre pixel is (half, half).
        /// </summary>
        public static int[] Mask(CrosshairSpec spec, out int half)
        {
            CrosshairSpec s = spec.Clone();
            Clamp(s);
            int reach = Math.Max(s.Gap + s.Length, s.Dot) + s.Thickness + 1;
            if (HasRing(s.Style)) reach = Math.Max(reach, s.Length + s.Thickness + 1);
            half = reach + s.Outline + 1;
            int n = 2 * half + 1;
            var m = new int[n * n];
            int lo = -(s.Thickness / 2), hi = (s.Thickness - 1) / 2;       // an even thickness leans up/left by one pixel
            int a0 = s.Gap == 0 ? 0 : s.Gap + 1, a1 = s.Gap + s.Length;   // arm pixels along its axis
            bool arms = s.Style == Cross || s.Style == CrossDot || s.Style == T;
            for (int y = -half; y <= half; y++)
            {
                for (int x = -half; x <= half; x++)
                {
                    bool ink = false;
                    if (arms)
                    {
                        bool bandY = y >= lo && y <= hi, bandX = x >= lo && x <= hi;
                        if (bandY && Math.Abs(x) >= a0 && Math.Abs(x) <= a1) ink = true;                // left and right
                        if (bandX && y >= a0 && y <= a1) ink = true;                                    // down
                        if (bandX && -y >= a0 && -y <= a1 && s.Style != T) ink = true;                  // up (not on a T)
                    }
                    if (s.Style == X)
                    {
                        double g = s.Gap * 0.7071, e = (s.Gap + s.Length) * 0.7071;
                        ink |= Seg(x, y, g, g, e, e, s.Thickness) || Seg(x, y, -g, g, -e, e, s.Thickness)
                            || Seg(x, y, g, -g, e, -e, s.Thickness) || Seg(x, y, -g, -g, -e, -e, s.Thickness);
                    }
                    if (s.Style == Chevron)
                    {
                        double e = s.Length * 0.7071;
                        ink |= Seg(x, y, 0, s.Gap, -e, s.Gap + e, s.Thickness) || Seg(x, y, 0, s.Gap, e, s.Gap + e, s.Thickness);
                    }
                    if (HasRing(s.Style))
                    {
                        double d = Math.Sqrt(x * x + y * y);
                        if (Math.Abs(d - s.Length) <= s.Thickness / 2.0 + 0.01) ink = true;
                    }
                    if (HasDot(s.Style) && Math.Sqrt(x * x + y * y) <= s.Dot / 2.0 + 0.2) ink = true;
                    if (ink) m[(y + half) * n + (x + half)] = 1;
                }
            }
            if (s.Outline > 0)
            {
                var o = (int[])m.Clone();
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        if (m[y * n + x] != 0) continue;
                        for (int dy = -s.Outline; dy <= s.Outline && o[y * n + x] == 0; dy++)
                            for (int dx = -s.Outline; dx <= s.Outline; dx++)
                            {
                                int yy = y + dy, xx = x + dx;
                                if (yy >= 0 && yy < n && xx >= 0 && xx < n && m[yy * n + xx] == 1) { o[y * n + x] = 2; break; }
                            }
                    }
                m = o;
            }
            return m;
        }

        /// <summary>Distance from the pixel centre to the segment, within half the thickness.</summary>
        private static bool Seg(double px, double py, double ax, double ay, double bx, double by, int thickness)
        {
            double vx = bx - ax, vy = by - ay, len2 = vx * vx + vy * vy;
            double t = len2 <= 0 ? 0 : Math.Max(0, Math.Min(1, ((px - ax) * vx + (py - ay) * vy) / len2));
            double dx = px - (ax + t * vx), dy = py - (ay + t * vy);
            return Math.Sqrt(dx * dx + dy * dy) <= thickness / 2.0 + 0.05;
        }

        /// <summary>The mask as horizontal runs {y, x0, x1 (exclusive)} of the pixels whose value is in <paramref name="values"/>.</summary>
        public static List<int[]> Runs(int[] mask, int side, bool core, bool outline)
        {
            var runs = new List<int[]>();
            for (int y = 0; y < side; y++)
            {
                int start = -1;
                for (int x = 0; x <= side; x++)
                {
                    int v = x < side ? mask[y * side + x] : 0;
                    bool on = (v == 1 && core) || (v == 2 && outline);
                    if (on && start < 0) start = x;
                    else if (!on && start >= 0) { runs.Add(new[] { y, start, x }); start = -1; }
                }
            }
            return runs;
        }
    }
}
