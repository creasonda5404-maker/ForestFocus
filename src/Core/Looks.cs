using System;
using System.Globalization;

namespace ForestFocus.Core
{
    /// <summary>
    /// Every colour of one style of the dashboard, as plain text ("#203D31", or "#2EA7D39F" with an alpha in front).
    /// The small island and the cards that pop out of it have colours of their own and are not part of this.
    /// </summary>
    public sealed class StylePalette
    {
        public string Style;          // one of Looks.Styles
        public string Accent;         // the tint in use: one of Looks.Accents (the style's own one unless another was chosen)
        public bool Light;
        public string ShellTop, ShellBottom;         // the dashboard's background, top to bottom
        public string Surface, SurfaceHover;
        public string Sage, Mint;                    // the accent and its lighter partner
        public string Cream, Muted, Gold;
        public string Hairline, Track;               // translucent
        public string OnAccent;
        public string ShadowLayer;
        public string RingStart, RingEnd;
        public string GoldRingStart, GoldRingEnd;

        public StylePalette Copy() { return (StylePalette)MemberwiseClone(); }
    }

    /// <summary>The styles the dashboard can wear. "Forest" is the original look and stays the default.</summary>
    public static class Looks
    {
        /// <summary>Stored names, and the order in which the styles are listed everywhere. Never rename one.</summary>
        public static readonly string[] Styles = { "Forest", "Meadow", "Night", "Crystal", "Aurora", "Rose" };

        /// <summary>
        /// Stored names of the accent tints. None is yellow, orange or red (gold stays the only warm colour), and none
        /// is a grey (accent words and icons would look like plain text).
        /// </summary>
        public static readonly string[] Accents = { "Green", "Teal", "Ice", "Blue", "Violet", "Purple", "Pink" };

        public static bool IsStyle(string s) { return s != null && Array.IndexOf(Styles, s) >= 0; }

        /// <summary>"" means "the style's own accent".</summary>
        public static bool IsAccent(string s) { return s != null && (s.Length == 0 || Array.IndexOf(Accents, s) >= 0); }

        // Each tint in a dark style and in a light one (the same order as Accents).
        private static readonly string[] TintDark = { "#A7D39F", "#8FE6CF", "#A0DCEA", "#AFC1F2", "#C3B5F2", "#DDB0E8", "#EFAEC1" };
        private static readonly string[] TintLight = { "#5E9A63", "#2F8F7F", "#2E86A0", "#4A74B8", "#6E5FB8", "#96579F", "#B5566F" };

        // What every style says about itself (the same order as Styles).
        private static readonly string[] OwnAccents = { "Green", "Green", "Blue", "Ice", "Teal", "Pink" };
        private static readonly string[] Feels = { "the original", "light", "graphite", "cool and clear", "violet sky and mint light", "warm dusk" };

        private static readonly StylePalette[] Table =
        {
            // Forest and Meadow: the two original looks. Not one value may change (the tests pin them).
            new StylePalette
            {
                Style = "Forest", Accent = "Green", Light = false,
                ShellTop = "#070A08", ShellBottom = "#16301F", Surface = "#203D31", SurfaceHover = "#2A4D3E",
                Sage = "#A7D39F", Mint = "#C8E6BA", Cream = "#F3F7E9", Muted = "#B0CAB5", Gold = "#E3C98B",
                Hairline = "#2EA7D39F", Track = "#24C8E6BA", OnAccent = "#142820", ShadowLayer = "#0A000000",
                RingStart = "#A7D39F", RingEnd = "#D9EFC9", GoldRingStart = "#E3C98B", GoldRingEnd = "#C8E6BA",
            },
            new StylePalette
            {
                Style = "Meadow", Accent = "Green", Light = true,
                ShellTop = "#F8FBF1", ShellBottom = "#EAF2DF", Surface = "#E1EBD5", SurfaceHover = "#D3E3C4",
                Sage = "#5E9A63", Mint = "#76B279", Cream = "#1E3A2C", Muted = "#5D7867", Gold = "#A87B22",
                Hairline = "#385E9A63", Track = "#2E5E9A63", OnAccent = "#F8FBF1", ShadowLayer = "#06243A2C",
                RingStart = "#5E9A63", RingEnd = "#8CC48A", GoldRingStart = "#C29A3A", GoldRingEnd = "#8CC48A",
            },
            // The four newer ones follow Forest's recipe: near-black at the top, one hue deepening below.
            new StylePalette
            {
                Style = "Night", Accent = "Blue", Light = false,
                ShellTop = "#060709", ShellBottom = "#14181E", Surface = "#20262F", SurfaceHover = "#2D3642",
                Sage = "#AFC1F2", Mint = "#CDD9F7", Cream = "#EEF1F4", Muted = "#A6B0BC", Gold = "#E3C98B",
                Hairline = "#2EAFC1F2", Track = "#24CDD9F7", OnAccent = "#141A2A", ShadowLayer = "#0A000000",
                RingStart = "#AFC1F2", RingEnd = "#DBE3F9", GoldRingStart = "#E3C98B", GoldRingEnd = "#CDD9F7",
            },
            new StylePalette
            {
                Style = "Crystal", Accent = "Ice", Light = false,
                ShellTop = "#080C10", ShellBottom = "#172A36", Surface = "#213A49", SurfaceHover = "#2B4A5C",
                Sage = "#A0DCEA", Mint = "#C4E9F2", Cream = "#F1F7FA", Muted = "#AEC6D2", Gold = "#E3C98B",
                Hairline = "#3DA0DCEA", Track = "#24C4E9F2", OnAccent = "#10262E", ShadowLayer = "#0A000000",
                RingStart = "#A0DCEA", RingEnd = "#D4EFF6", GoldRingStart = "#E3C98B", GoldRingEnd = "#C4E9F2",
            },
            new StylePalette
            {
                Style = "Aurora", Accent = "Teal", Light = false,
                ShellTop = "#07070D", ShellBottom = "#1D1A3C", Surface = "#2B2755", SurfaceHover = "#3A356F",
                Sage = "#8FE6CF", Mint = "#BAF0E1", Cream = "#F2F4FB", Muted = "#B4B8DC", Gold = "#E3C98B",
                Hairline = "#2E8FE6CF", Track = "#24BAF0E1", OnAccent = "#0F2A26", ShadowLayer = "#0A000000",
                RingStart = "#8FE6CF", RingEnd = "#CDF4E9", GoldRingStart = "#E3C98B", GoldRingEnd = "#BAF0E1",
            },
            new StylePalette
            {
                Style = "Rose", Accent = "Pink", Light = false,
                ShellTop = "#0B0709", ShellBottom = "#2E1924", Surface = "#402635", SurfaceHover = "#553546",
                Sage = "#EFAEC1", Mint = "#F5CDD9", Cream = "#F9EFF1", Muted = "#D2B6C1", Gold = "#E3C98B",
                Hairline = "#2EEFAEC1", Track = "#24F5CDD9", OnAccent = "#2E1420", ShadowLayer = "#0A000000",
                RingStart = "#EFAEC1", RingEnd = "#F8DBE3", GoldRingStart = "#E3C98B", GoldRingEnd = "#F5CDD9",
            },
        };

        private static int StyleIndex(string style)
        {
            int i = style == null ? -1 : Array.IndexOf(Styles, style);
            return i < 0 ? 0 : i; // anything unknown is the original look
        }

        /// <summary>The tint a style wears when no other was chosen ("Green" for Forest and Meadow).</summary>
        public static string OwnAccent(string style) { return OwnAccents[StyleIndex(style)]; }

        /// <summary>The tint that is really on screen: the chosen one, or the style's own.</summary>
        public static string AccentInUse(string style, string accent)
        {
            return !string.IsNullOrEmpty(accent) && Array.IndexOf(Accents, accent) >= 0 ? accent : OwnAccent(style);
        }

        /// <summary>A tint's colour: one value for every dark style, one for every light style.</summary>
        public static string Tint(string accent, bool light)
        {
            int i = accent == null ? -1 : Array.IndexOf(Accents, accent);
            if (i < 0) i = 0;
            return light ? TintLight[i] : TintDark[i];
        }

        /// <summary>
        /// The glow behind the eye-break countdown. That card keeps the island's dark body in every style, so this is
        /// always the tint's dark-style colour (Forest and Meadow: the original green).
        /// </summary>
        public static string HaloColour(string style, string accent) { return Tint(AccentInUse(style, accent), false); }

        /// <summary>A style's tooltip: "Night: graphite".</summary>
        public static string StyleTip(string style)
        {
            int i = StyleIndex(style);
            return Styles[i] + ": " + Feels[i];
        }

        /// <summary>The line under "Choose the accent colour".</summary>
        public static string AccentLine(string accent)
        {
            return !string.IsNullOrEmpty(accent) && Array.IndexOf(Accents, accent) >= 0 ? accent + ", in every theme" : "Off: each theme uses its own colour";
        }

        /// <summary>
        /// The colours of a style ("" or null accent = the style's own). With another tint the style keeps everything
        /// but its accent family: Sage, Mint, Hairline, Track and the rings. Text on the accent stays the style's own,
        /// and gold never follows the accent.
        /// </summary>
        public static StylePalette PaletteOf(string style, string accent)
        {
            StylePalette p = Table[StyleIndex(style)].Copy();
            string tint = AccentInUse(p.Style, accent);
            if (tint == p.Accent) return p; // the style's own tint is the style itself, untouched
            string t = Tint(tint, p.Light);
            p.Accent = tint;
            p.Sage = t;
            p.Mint = Mix(t, p.Light ? 16 : 38);
            p.Track = WithAlphaOf(p.Light ? t : p.Mint, p.Track);
            p.Hairline = WithAlphaOf(t, p.Hairline);
            p.RingStart = t;
            p.RingEnd = Mix(t, p.Light ? 30 : 55);
            p.GoldRingEnd = p.Light ? p.RingEnd : p.Mint;
            return p;
        }

        // ---- colour maths (no window needed)

        /// <summary>"#RRGGBB" or "#AARRGGBB" as alpha, red, green, blue (0..255). Anything else is opaque black.</summary>
        public static int[] Parse(string hex)
        {
            var c = new[] { 255, 0, 0, 0 };
            if (hex == null) return c;
            string h = hex.StartsWith("#", StringComparison.Ordinal) ? hex.Substring(1) : hex;
            if (h.Length != 6 && h.Length != 8) return c;
            int from = h.Length == 8 ? 0 : 1;
            for (int i = from; i < 4; i++)
            {
                int v;
                if (!int.TryParse(h.Substring((i - from) * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out v)) return new[] { 255, 0, 0, 0 };
                c[i] = v;
            }
            return c;
        }

        private static string Hex(int r, int g, int b)
        {
            return "#" + r.ToString("X2", CultureInfo.InvariantCulture) + g.ToString("X2", CultureInfo.InvariantCulture) + b.ToString("X2", CultureInfo.InvariantCulture);
        }

        /// <summary>The colour moved towards white by a share of 0..100 percent. The result is opaque.</summary>
        public static string Mix(string hex, int percentToWhite)
        {
            int[] c = Parse(hex);
            int p = percentToWhite < 0 ? 0 : (percentToWhite > 100 ? 100 : percentToWhite);
            return Hex(c[1] + ((255 - c[1]) * p + 50) / 100, c[2] + ((255 - c[2]) * p + 50) / 100, c[3] + ((255 - c[3]) * p + 50) / 100);
        }

        /// <summary>The first colour with the alpha of the second ("#A0DCEA" and "#3D......" give "#3DA0DCEA").</summary>
        public static string WithAlphaOf(string hex, string alphaFrom)
        {
            int[] c = Parse(hex);
            return "#" + Parse(alphaFrom)[0].ToString("X2", CultureInfo.InvariantCulture) + Hex(c[1], c[2], c[3]).Substring(1);
        }

        /// <summary>What a (possibly translucent) colour looks like on an opaque background.</summary>
        public static string Blend(string over, string background)
        {
            int[] f = Parse(over), b = Parse(background);
            int a = f[0];
            return Hex((f[1] * a + b[1] * (255 - a) + 127) / 255, (f[2] * a + b[2] * (255 - a) + 127) / 255, (f[3] * a + b[3] * (255 - a) + 127) / 255);
        }

        /// <summary>Relative luminance (WCAG 2), 0 = black, 1 = white. Alpha is ignored.</summary>
        public static double Luminance(string hex)
        {
            int[] c = Parse(hex);
            return 0.2126 * Channel(c[1]) + 0.7152 * Channel(c[2]) + 0.0722 * Channel(c[3]);
        }

        private static double Channel(int v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        /// <summary>
        /// The WCAG contrast ratio (1..21) of a colour on a background. A translucent colour is first blended over
        /// the background, so a hairline is judged as it is seen.
        /// </summary>
        public static double Contrast(string colour, string background)
        {
            double a = Luminance(Blend(colour, background)), b = Luminance(background);
            return a >= b ? (a + 0.05) / (b + 0.05) : (b + 0.05) / (a + 0.05);
        }
    }
}
