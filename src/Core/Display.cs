using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace ForestFocus.Core
{
    /// <summary>Rectangle in physical (device) pixels of the virtual desktop. Coordinates may be negative.</summary>
    public struct PxRect
    {
        public int L, T, R, B;
        public PxRect(int l, int t, int r, int b) { L = l; T = t; R = r; B = b; }
        public int W { get { return R - L; } }
        public int H { get { return B - T; } }
        public bool IsEmpty { get { return R <= L || B <= T; } }
        public double CenterX { get { return (L + R) / 2.0; } }
        public double CenterY { get { return (T + B) / 2.0; } }
        public bool Intersects(PxRect o) { return L < o.R && R > o.L && T < o.B && B > o.T; }
        public bool Contains(PxRect o) { return o.L >= L && o.R <= R && o.T >= T && o.B <= B; }
        public bool Contains(double x, double y) { return x >= L && x < R && y >= T && y < B; }
        public override string ToString() { return "(" + L + "," + T + "," + R + "," + B + ")"; }
    }

    /// <summary>One logical display (an HMONITOR). Physically mirrored screens appear as a single display.</summary>
    public sealed class DisplayInfo
    {
        public string Key;      // stable identifier (monitor device interface path when available)
        public string Name;     // \\.\DISPLAYn
        public PxRect Bounds;
        public PxRect Work;     // usable area (excludes taskbar)
        public double Scale = 1.0; // DPI / 96
        public bool Primary;
        public override string ToString() { return Name + " " + Bounds + " @" + (int)Math.Round(Scale * 100) + "%"; }
    }

    public enum Align { Center, Left }

    /// <summary>Saved per-display position, stored RELATIVE to the display's top-left so it survives layout changes.</summary>
    [DataContract]
    public sealed class DisplayPlacement
    {
        [DataMember] public bool Custom;     // user dragged it; otherwise automatic placement is recomputed
        [DataMember] public double OffsetX;  // px from display left to the anchor
        [DataMember] public double OffsetY;  // px from display top to the shell top
        [DataMember] public string Align = "Center";
        [DataMember] public bool Expanded;   // dashboard open when last used on this display
        // "Home" the right-click returns to. Unset = automatic home (beside HeyClicky, else clear of it / top centre).
        [DataMember] public bool HasHome;
        [DataMember] public double HomeOffsetX;
        [DataMember] public double HomeOffsetY;
        [DataMember] public string HomeAlign = "Left";
    }

    public enum HomeKind { Saved, BesideHeyClicky, ClearOfNotch, TopCentre }

    /// <summary>
    /// The collapsed island: a tiny near-black capsule with a leaf, sized in PHYSICAL pixels like HeyClicky's own
    /// island (which keeps the same pixel size at every scaling). Its window is exactly the capsule - no margin.
    /// </summary>
    public static class CompactIsland
    {
        /// <summary>22-28 px tall: 22 at 100 %, growing gently with DPI so it stays usable on high-DPI panels.</summary>
        public static int HeightPx(double scale)
        {
            int h = (int)Math.Round(20 + 2 * scale);
            return h < 22 ? 22 : (h > 28 ? 28 : h);
        }

        /// <summary>32-42 px wide (a short capsule, about 1.6 x its height).</summary>
        public static int WidthPx(double scale)
        {
            int w = (int)Math.Round(HeightPx(scale) * 1.6);
            return w < 32 ? 32 : (w > 42 ? 42 : w);
        }

        /// <summary>Size in DIPs for WPF (converts back to exactly WidthPx x HeightPx on that display).</summary>
        public static double WidthDip(double scale) { return WidthPx(scale) / scale; }
        public static double HeightDip(double scale) { return HeightPx(scale) / scale; }

        /// <summary>Edge-peek: only a thin sliver at the very top edge of the display, above the capsule.</summary>
        public static PxRect PeekRect(DisplayInfo d, PxRect shell)
        {
            int h = Math.Max(3, (int)Math.Round(1.6 * d.Scale));
            return new PxRect(shell.L, d.Bounds.T, shell.R, d.Bounds.T + h);
        }

        /// <summary>
        /// Where a right-click sends the island on this display: the saved home if the user set one, otherwise right
        /// beside HeyClicky's island (8-12 px gap, tops aligned), otherwise clear of HeyClicky's notch area, otherwise
        /// top centre. Pure function of this display only, so it can never move another monitor's island.
        /// </summary>
        public static Anchor Home(DisplayInfo d, DisplayPlacement p, PxRect? heyClickyIsland, PxRect? heyClickyNotch, out HomeKind kind)
        {
            if (p != null && p.HasHome)
            {
                kind = HomeKind.Saved;
                return new Anchor(d.Bounds.L + p.HomeOffsetX, d.Bounds.T + p.HomeOffsetY, p.HomeAlign == "Center" ? Align.Center : Align.Left);
            }
            if (heyClickyIsland.HasValue && !heyClickyIsland.Value.IsEmpty && d.Bounds.Contains(heyClickyIsland.Value.CenterX, heyClickyIsland.Value.CenterY))
            {
                kind = HomeKind.BesideHeyClicky;
                return IslandLayout.DefaultAnchor(d, heyClickyIsland, HeightDip(d.Scale));
            }
            if (heyClickyNotch.HasValue && !heyClickyNotch.Value.IsEmpty && d.Bounds.Contains(heyClickyNotch.Value.CenterX, Math.Max(heyClickyNotch.Value.T, d.Bounds.T) + 2))
            {
                kind = HomeKind.ClearOfNotch;
                return IslandLayout.ClearOfNotchAnchor(d, heyClickyNotch.Value);
            }
            kind = HomeKind.TopCentre;
            return IslandLayout.DefaultAnchor(d, null, HeightDip(d.Scale));
        }

        /// <summary>Top centre of this display (the "Center on this monitor" command).</summary>
        public static Anchor Centre(DisplayInfo d)
        {
            return IslandLayout.DefaultAnchor(d, null, HeightDip(d.Scale));
        }

        public static void SaveHome(DisplayInfo d, DisplayPlacement p, Anchor a)
        {
            p.HasHome = true;
            p.HomeOffsetX = a.X - d.Bounds.L;
            p.HomeOffsetY = a.Y - d.Bounds.T;
            p.HomeAlign = a.Align == Align.Center ? "Center" : "Left";
        }
    }

    /// <summary>Where a pill sits: anchor point in px. Center = anchor is the shell's top-centre; Left = top-left.</summary>
    public struct Anchor
    {
        public double X, Y;
        public Align Align;
        public Anchor(double x, double y, Align a) { X = x; Y = y; Align = a; }
    }

    /// <summary>Pure placement / DPI / display math (no Win32, no WPF) so it can be tested with simulated monitors.</summary>
    public static class IslandLayout
    {
        /// <summary>Physical gap between HeyClicky and Forest Focus: 8-12 px, scaled with DPI.</summary>
        public static int GapPx(double scale)
        {
            int g = (int)Math.Round(4.5 * scale);
            return g < 8 ? 8 : (g > 12 ? 12 : g);
        }

        public static int ToPx(double dip, double scale) { return (int)Math.Round(dip * scale); }

        /// <summary>Default anchor: immediately right of HeyClicky's island when it is on this display, else top centre.</summary>
        public static Anchor DefaultAnchor(DisplayInfo d, PxRect? heyClickyIsland, double pillHeightDip)
        {
            if (heyClickyIsland.HasValue && !heyClickyIsland.Value.IsEmpty && d.Bounds.Contains(heyClickyIsland.Value.CenterX, heyClickyIsland.Value.CenterY))
            {
                PxRect i = heyClickyIsland.Value;
                // tops aligned: both islands hang from the same line at the top of the screen
                double top = Math.Max(d.Bounds.T, i.T);
                return new Anchor(i.R + GapPx(d.Scale), top, Align.Left);
            }
            return new Anchor(d.Bounds.CenterX, d.Bounds.T + Math.Round(6 * d.Scale), Align.Center);
        }

        /// <summary>Fallback when HeyClicky is present but its island can't be identified: right of its entire notch window.</summary>
        public static Anchor ClearOfNotchAnchor(DisplayInfo d, PxRect notchWindow)
        {
            return new Anchor(notchWindow.R + GapPx(d.Scale), d.Bounds.T + Math.Round(6 * d.Scale), Align.Left);
        }

        public static Anchor FromPlacement(DisplayInfo d, DisplayPlacement p)
        {
            return new Anchor(d.Bounds.L + p.OffsetX, d.Bounds.T + p.OffsetY, p.Align == "Left" ? Align.Left : Align.Center);
        }

        public static DisplayPlacement ToPlacement(DisplayInfo d, Anchor a, bool custom)
        {
            return new DisplayPlacement { Custom = custom, OffsetX = a.X - d.Bounds.L, OffsetY = a.Y - d.Bounds.T, Align = a.Align == Align.Left ? "Left" : "Center" };
        }

        /// <summary>
        /// The visible shell rectangle (px) for content of the given DIP size. It is kept fully inside the display's
        /// usable area and, if a HeyClicky island is given, never overlaps it (it is pushed to the island's right side).
        /// </summary>
        public static PxRect ShellRect(DisplayInfo d, Anchor a, double wDip, double hDip, PxRect? avoid)
        {
            int w = ToPx(wDip, d.Scale), h = ToPx(hDip, d.Scale);
            double left = a.Align == Align.Left ? a.X : a.X - w / 2.0;
            double top = a.Y;
            if (avoid.HasValue && !avoid.Value.IsEmpty)
            {
                PxRect i = avoid.Value;
                int gap = GapPx(d.Scale);
                var r = new PxRect((int)Math.Round(left), (int)Math.Round(top), (int)Math.Round(left) + w, (int)Math.Round(top) + h);
                var grown = new PxRect(i.L - gap, i.T - gap, i.R + gap, i.B + gap);
                if (r.Intersects(grown))
                {
                    if (a.X >= i.CenterX) left = i.R + gap;
                    else left = i.L - gap - w;
                }
            }
            PxRect wa = d.Work.IsEmpty ? d.Bounds : d.Work;
            if (left + w > wa.R) left = wa.R - w;
            if (left < wa.L) left = wa.L;
            if (top + h > wa.B) top = wa.B - h;
            if (top < d.Bounds.T) top = d.Bounds.T;
            int li = (int)Math.Round(left), ti = (int)Math.Round(top);
            return new PxRect(li, ti, li + w, ti + h);
        }

        /// <summary>Window rectangle = shell plus a small transparent margin (for the hover micro-scale).</summary>
        public static PxRect WindowRect(PxRect shell, double marginDip, double scale)
        {
            int m = ToPx(marginDip, scale);
            return new PxRect(shell.L - m, shell.T - m, shell.R + m, shell.B + m);
        }

        /// <summary>Clamp a (possibly stale) anchor so the pill is visible on its display. Never leaves orphans off-screen.</summary>
        public static Anchor ClampAnchor(DisplayInfo d, Anchor a, double pillWDip, double pillHDip)
        {
            PxRect s = ShellRect(d, a, pillWDip, pillHDip, null);
            double x = a.Align == Align.Left ? s.L : s.L + s.W / 2.0;
            return new Anchor(x, s.T, a.Align);
        }

        /// <summary>Which display a point belongs to (nearest by distance if it is in no display).</summary>
        public static DisplayInfo DisplayAt(IList<DisplayInfo> displays, double x, double y)
        {
            DisplayInfo best = null;
            double bestD = double.MaxValue;
            foreach (DisplayInfo d in displays)
            {
                if (d.Bounds.Contains(x, y)) return d;
                double dx = Math.Max(Math.Max(d.Bounds.L - x, 0), x - d.Bounds.R);
                double dy = Math.Max(Math.Max(d.Bounds.T - y, 0), y - d.Bounds.B);
                double dist = dx * dx + dy * dy;
                if (dist < bestD) { bestD = dist; best = d; }
            }
            return best;
        }

        /// <summary>Remove duplicates (mirrored outputs reported with identical bounds) and give each a unique key.</summary>
        public static List<DisplayInfo> Normalize(IEnumerable<DisplayInfo> raw)
        {
            var result = new List<DisplayInfo>();
            var keys = new HashSet<string>();
            foreach (DisplayInfo d in raw)
            {
                if (d.Bounds.IsEmpty) continue;
                if (result.Any(x => x.Bounds.L == d.Bounds.L && x.Bounds.T == d.Bounds.T && x.Bounds.R == d.Bounds.R && x.Bounds.B == d.Bounds.B)) continue;
                string k = string.IsNullOrEmpty(d.Key) ? d.Name : d.Key;
                if (string.IsNullOrEmpty(k)) k = "display@" + d.Bounds;
                string unique = k;
                int n = 2;
                while (keys.Contains(unique)) unique = k + "#" + n++;
                keys.Add(unique);
                d.Key = unique;
                result.Add(d);
            }
            return result;
        }

        /// <summary>Diff of displays by key: which islands to create, remove, or just re-place.</summary>
        public static void Reconcile(IEnumerable<string> existing, IList<DisplayInfo> current,
                                     out List<DisplayInfo> add, out List<string> remove, out List<DisplayInfo> keep)
        {
            var ex = new HashSet<string>(existing);
            add = current.Where(d => !ex.Contains(d.Key)).ToList();
            keep = current.Where(d => ex.Contains(d.Key)).ToList();
            var cur = new HashSet<string>(current.Select(d => d.Key));
            remove = ex.Where(k => !cur.Contains(k)).ToList();
        }

        /// <summary>
        /// Finds HeyClicky's visible island (a near-black capsule) in a luminance strip captured from the top of its
        /// notch window. Read-only image analysis. Returns false unless the result is unambiguous: a compact dark
        /// shape near the horizontal centre with clearly non-dark surroundings (so a dark wallpaper never fools it).
        /// </summary>
        public static bool FindDarkCapsule(byte[] lum, int w, int h, out PxRect found)
        {
            found = new PxRect();
            if (lum == null || w < 8 || h < 4 || lum.Length < w * h) return false;
            const int dark = 10, light = 18; // HeyClicky's island is true black; even very dark title bars measure ~25
            int cx = w / 2;
            int span = Math.Max(4, w / 8);
            for (int k = 0; k <= span; k++)
            {
                foreach (int x in new[] { cx - k, cx + k })
                {
                    if (x < 0 || x >= w) continue;
                    int y0 = -1;
                    for (int y = 0; y < h; y++) if (lum[y * w + x] < dark) { y0 = y; break; }
                    if (y0 < 0) continue;
                    int y1 = y0;
                    while (y1 + 1 < h && lum[(y1 + 1) * w + x] < dark) y1++;
                    int ym = (y0 + y1) / 2;
                    int l = x, r = x;
                    while (l - 1 >= 0 && lum[ym * w + l - 1] < dark) l--;
                    while (r + 1 < w && lum[ym * w + r + 1] < dark) r++;
                    int cw = r - l + 1, ch = y1 - y0 + 1;
                    // sanity: compact, wider than tall, centred, and surrounded by non-dark pixels
                    if (cw < 16 || ch < 3 || cw > w * 0.5 || ch > h - 2 || cw < ch) continue;
                    if (Math.Abs((l + r) / 2.0 - cx) > w * 0.15) continue;
                    if (l - 3 < 0 || r + 3 >= w || y1 + 3 >= h) continue;
                    if (lum[ym * w + l - 3] < light || lum[ym * w + r + 3] < light) continue;
                    if (lum[(y1 + 3) * w + (l + r) / 2] < light) continue;
                    // the ends must be rounded/thin rows: real top extent across the shape
                    int top = y0, bottom = y1;
                    for (int xx = l; xx <= r; xx += Math.Max(1, cw / 8))
                    {
                        int yy = ym; while (yy - 1 >= 0 && lum[(yy - 1) * w + xx] < dark) yy--; if (yy < top) top = yy;
                        yy = ym; while (yy + 1 < h && lum[(yy + 1) * w + xx] < dark) yy++; if (yy > bottom) bottom = yy;
                    }
                    found = new PxRect(l, top, r + 1, bottom + 1);
                    return true;
                }
            }
            return false;
        }
    }
}
