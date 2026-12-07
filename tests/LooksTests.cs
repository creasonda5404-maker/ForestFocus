using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        /// <summary>Every colour of a palette in a fixed order, for comparing two palettes value by value.</summary>
        private static string[] LookValues(StylePalette p)
        {
            return new[]
            {
                p.ShellTop, p.ShellBottom, p.Surface, p.SurfaceHover, p.Sage, p.Mint, p.Cream, p.Muted, p.Gold, p.Hairline, p.Track,
                p.OnAccent, p.ShadowLayer, p.RingStart, p.RingEnd, p.GoldRingStart, p.GoldRingEnd, p.Light ? "light" : "dark",
            };
        }

        private static readonly string[] LookKeys =
        {
            "ShellTop", "ShellBottom", "Surface", "SurfaceHover", "Sage", "Mint", "Cream", "Muted", "Gold", "Hairline", "Track",
            "OnAccent", "ShadowLayer", "RingStart", "RingEnd", "GoldRingStart", "GoldRingEnd", "light or dark",
        };

        private static void LookIs(StylePalette p, string what, params string[] expected)
        {
            string[] got = LookValues(p);
            Eq(got.Length, expected.Length, what + ": number of values");
            for (int i = 0; i < got.Length && i < expected.Length; i++) Eq(got[i], expected[i], what + " " + LookKeys[i]);
        }

        /// <summary>Hue in degrees (0 = red, 40 = gold, 120 = green, 240 = blue).</summary>
        private static double LookHue(string hex)
        {
            int[] c = Looks.Parse(hex);
            double r = c[1] / 255.0, g = c[2] / 255.0, b = c[3] / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            if (d <= 0) return 0;
            double h = max == r ? ((g - b) / d) % 6 : (max == g ? (b - r) / d + 2 : (r - g) / d + 4);
            h *= 60;
            return h < 0 ? h + 360 : h;
        }

        private static void LooksTests()
        {
            Console.WriteLine("looks");

            Run("looks: Forest and Meadow keep every colour they had", () =>
            {
                // These literals are the ones Theme.Apply held before the styles became data (dark column, then light).
                LookIs(Looks.PaletteOf("Forest", ""), "Forest",
                    "#070A08", "#16301F", "#203D31", "#2A4D3E", "#A7D39F", "#C8E6BA", "#F3F7E9", "#B0CAB5", "#E3C98B", "#2EA7D39F", "#24C8E6BA",
                    "#142820", "#0A000000", "#A7D39F", "#D9EFC9", "#E3C98B", "#C8E6BA", "dark");
                LookIs(Looks.PaletteOf("Meadow", ""), "Meadow",
                    "#F8FBF1", "#EAF2DF", "#E1EBD5", "#D3E3C4", "#5E9A63", "#76B279", "#1E3A2C", "#5D7867", "#A87B22", "#385E9A63", "#2E5E9A63",
                    "#F8FBF1", "#06243A2C", "#5E9A63", "#8CC48A", "#C29A3A", "#8CC48A", "light");
                // the same through every door that means "the style's own accent"
                foreach (string own in new[] { null, "", "Green", "no such tint" })
                {
                    Check(LookValues(Looks.PaletteOf("Forest", own)).SequenceEqual(LookValues(Looks.PaletteOf("Forest", ""))), "Forest with accent '" + own + "' is Forest");
                    Check(LookValues(Looks.PaletteOf("Meadow", own)).SequenceEqual(LookValues(Looks.PaletteOf("Meadow", ""))), "Meadow with accent '" + own + "' is Meadow");
                }
                Check(LookValues(Looks.PaletteOf("no such style", "")).SequenceEqual(LookValues(Looks.PaletteOf("Forest", ""))), "an unknown style is Forest");
                Check(LookValues(Looks.PaletteOf(null, null)).SequenceEqual(LookValues(Looks.PaletteOf("Forest", ""))), "no style is Forest");
            });

            Run("looks: stored names and their order", () =>
            {
                Eq(string.Join(",", Looks.Styles), "Forest,Meadow,Night,Crystal,Aurora,Rose", "styles");
                Eq(string.Join(",", Looks.Accents), "Green,Teal,Ice,Blue,Violet,Purple,Pink", "accents");
                foreach (string s in Looks.Styles) Check(Looks.IsStyle(s), s + " is a style");
                foreach (string a in Looks.Accents) Check(Looks.IsAccent(a), a + " is an accent");
                Check(Looks.IsAccent(""), "the empty accent means the style's own");
                Check(!Looks.IsStyle(null) && !Looks.IsStyle("") && !Looks.IsStyle("forest") && !Looks.IsStyle("Meadow (light)"), "not styles");
                Check(!Looks.IsAccent(null) && !Looks.IsAccent("green") && !Looks.IsAccent("Gold") && !Looks.IsAccent("Orange") && !Looks.IsAccent("Silver"), "not accents");
                Eq(string.Join(",", Looks.Styles.Select(Looks.OwnAccent)), "Green,Green,Blue,Ice,Teal,Pink", "every style's own tint");
                Eq(Looks.OwnAccent("no such style"), "Green", "an unknown style has Forest's tint");
                Eq(Looks.AccentInUse("Night", ""), "Blue", "Night's own");
                Eq(Looks.AccentInUse("Night", null), "Blue", "Night's own (null)");
                Eq(Looks.AccentInUse("Night", "Pink"), "Pink", "a chosen tint");
                Eq(Looks.AccentInUse("Night", "Orange"), "Blue", "an unknown tint is the style's own");
                foreach (string s in Looks.Styles)
                {
                    StylePalette p = Looks.PaletteOf(s, "");
                    Eq(p.Style, s, s + " knows its name");
                    Eq(p.Accent, Looks.OwnAccent(s), s + " knows its tint");
                    Eq(p.Light, s == "Meadow", s + " light or dark");
                    Eq(p.Sage, Looks.Tint(p.Accent, p.Light), s + ": its accent is its own tint's colour");
                }
                Looks.PaletteOf("Forest", "").Sage = "#000000";
                Eq(Looks.PaletteOf("Forest", "").Sage, "#A7D39F", "a caller cannot change the table");
            });

            Run("looks: the four new styles", () =>
            {
                LookIs(Looks.PaletteOf("Night", ""), "Night",
                    "#060709", "#14181E", "#20262F", "#2D3642", "#AFC1F2", "#CDD9F7", "#EEF1F4", "#A6B0BC", "#E3C98B", "#2EAFC1F2", "#24CDD9F7",
                    "#141A2A", "#0A000000", "#AFC1F2", "#DBE3F9", "#E3C98B", "#CDD9F7", "dark");
                LookIs(Looks.PaletteOf("Crystal", ""), "Crystal",
                    "#080C10", "#172A36", "#213A49", "#2B4A5C", "#A0DCEA", "#C4E9F2", "#F1F7FA", "#AEC6D2", "#E3C98B", "#3DA0DCEA", "#24C4E9F2",
                    "#10262E", "#0A000000", "#A0DCEA", "#D4EFF6", "#E3C98B", "#C4E9F2", "dark");
                LookIs(Looks.PaletteOf("Aurora", ""), "Aurora",
                    "#07070D", "#1D1A3C", "#2B2755", "#3A356F", "#8FE6CF", "#BAF0E1", "#F2F4FB", "#B4B8DC", "#E3C98B", "#2E8FE6CF", "#24BAF0E1",
                    "#0F2A26", "#0A000000", "#8FE6CF", "#CDF4E9", "#E3C98B", "#BAF0E1", "dark");
                LookIs(Looks.PaletteOf("Rose", ""), "Rose",
                    "#0B0709", "#2E1924", "#402635", "#553546", "#EFAEC1", "#F5CDD9", "#F9EFF1", "#D2B6C1", "#E3C98B", "#2EEFAEC1", "#24F5CDD9",
                    "#2E1420", "#0A000000", "#EFAEC1", "#F8DBE3", "#E3C98B", "#F5CDD9", "dark");
                StylePalette forest = Looks.PaletteOf("Forest", "");
                foreach (string s in new[] { "Night", "Crystal", "Aurora", "Rose" })
                {
                    StylePalette p = Looks.PaletteOf(s, "");
                    Eq(p.Gold, forest.Gold, s + " uses Forest's gold");
                    Eq(p.ShadowLayer, forest.ShadowLayer, s + " uses Forest's shadow");
                    // their accent family is the rule for a chosen tint, applied to their own tint
                    Eq(p.Mint, Looks.Mix(p.Sage, 38), s + ": Mint is the accent, 38 % towards white");
                    Eq(p.RingEnd, Looks.Mix(p.Sage, 55), s + ": the ring ends 55 % towards white");
                    Eq(p.RingStart, p.Sage, s + ": the ring starts in the accent");
                    Eq(p.Hairline.Substring(3), p.Sage.Substring(1), s + ": the hairline is the accent");
                    Eq(p.Track, "#24" + p.Mint.Substring(1), s + ": the track is Mint");
                    Eq(p.GoldRingEnd, p.Mint, s + ": the gold ring ends in Mint");
                    Check(LookValues(Looks.PaletteOf(s, p.Accent)).SequenceEqual(LookValues(p)), s + " with its own tint chosen is itself");
                }
                Eq(Looks.PaletteOf("Crystal", "").Hairline.Substring(0, 3), "#3D", "Crystal's hairline is a little brighter");
            });

            Run("looks: another tint replaces the accent family and nothing else", () =>
            {
                LookIs(Looks.PaletteOf("Night", "Green"), "Night + Green",
                    "#060709", "#14181E", "#20262F", "#2D3642", "#A7D39F", "#C8E4C3", "#EEF1F4", "#A6B0BC", "#E3C98B", "#2EA7D39F", "#24C8E4C3",
                    "#141A2A", "#0A000000", "#A7D39F", "#D7EBD4", "#E3C98B", "#C8E4C3", "dark");
                LookIs(Looks.PaletteOf("Crystal", "Pink"), "Crystal + Pink",
                    "#080C10", "#172A36", "#213A49", "#2B4A5C", "#EFAEC1", "#F5CDD9", "#F1F7FA", "#AEC6D2", "#E3C98B", "#3DEFAEC1", "#24F5CDD9",
                    "#10262E", "#0A000000", "#EFAEC1", "#F8DBE3", "#E3C98B", "#F5CDD9", "dark");
                LookIs(Looks.PaletteOf("Meadow", "Blue"), "Meadow + Blue",
                    "#F8FBF1", "#EAF2DF", "#E1EBD5", "#D3E3C4", "#4A74B8", "#678AC3", "#1E3A2C", "#5D7867", "#A87B22", "#384A74B8", "#2E4A74B8",
                    "#F8FBF1", "#06243A2C", "#4A74B8", "#809ECD", "#C29A3A", "#809ECD", "light");
                int[] family = { 4, 5, 9, 10, 13, 14, 16 }; // Sage, Mint, Hairline, Track, RingStart, RingEnd, GoldRingEnd
                foreach (string s in Looks.Styles)
                {
                    string[] own = LookValues(Looks.PaletteOf(s, ""));
                    foreach (string a in Looks.Accents)
                    {
                        StylePalette p = Looks.PaletteOf(s, a);
                        string[] got = LookValues(p);
                        string what = s + " + " + a;
                        Eq(p.Style, s, what + ": style"); Eq(p.Accent, a, what + ": tint in use");
                        for (int i = 0; i < got.Length; i++)
                            if (Array.IndexOf(family, i) < 0) Eq(got[i], own[i], what + " keeps " + LookKeys[i]);
                        if (a == Looks.OwnAccent(s)) { Check(got.SequenceEqual(own), what + " is the style itself"); continue; }
                        Eq(p.Sage, Looks.Tint(a, p.Light), what + ": Sage is the tint");
                        Eq(p.RingStart, p.Sage, what + ": the ring starts in the tint");
                        Eq(p.Hairline, own[9].Substring(0, 3) + p.Sage.Substring(1), what + ": the hairline keeps the style's alpha");
                        Eq(p.Track.Substring(0, 3), own[10].Substring(0, 3), what + ": the track keeps the style's alpha");
                        Check(Looks.Luminance(p.Mint) > Looks.Luminance(p.Sage), what + ": Mint is the lighter partner");
                        Check(Looks.Luminance(p.RingEnd) > Looks.Luminance(p.Mint), what + ": the ring ends lighter than Mint");
                    }
                }
            });

            Run("looks: every tint has the colour of the design, and every colour can be painted", () =>
            {
                Eq(string.Join(",", Looks.Accents.Select(a => Looks.Tint(a, false))), "#A7D39F,#8FE6CF,#A0DCEA,#AFC1F2,#C3B5F2,#DDB0E8,#EFAEC1", "tints in a dark style");
                Eq(string.Join(",", Looks.Accents.Select(a => Looks.Tint(a, true))), "#5E9A63,#2F8F7F,#2E86A0,#4A74B8,#6E5FB8,#96579F,#B5566F", "tints in a light style");
                Eq(Looks.Tint("no such tint", false), "#A7D39F", "an unknown tint is Green");
                Eq(Looks.Tint(null, true), "#5E9A63", "no tint is Green");
                // a value that is not "#" and six or eight hex digits would stop the app when the style is applied
                foreach (string s in Looks.Styles.Concat(new[] { "no such style", null }))
                    foreach (string a in new[] { "", null, "no such tint" }.Concat(Looks.Accents))
                    {
                        string[] v = LookValues(Looks.PaletteOf(s, a));
                        for (int i = 0; i < v.Length - 1; i++)
                        {
                            bool translucent = LookKeys[i] == "Hairline" || LookKeys[i] == "Track" || LookKeys[i] == "ShadowLayer";
                            bool ok = v[i] != null && v[i].Length == (translucent ? 9 : 7) && v[i][0] == '#'
                                && v[i].Substring(1).All(ch => (ch >= '0' && ch <= '9') || (ch >= 'A' && ch <= 'F'));
                            Check(ok, s + " + " + a + " " + LookKeys[i] + " is well formed: " + v[i]);
                        }
                    }
            });

            Run("looks: colour maths", () =>
            {
                Eq(string.Join(",", Looks.Parse("#203D31")), "255,32,61,49", "six digits");
                Eq(string.Join(",", Looks.Parse("#2EA7D39F")), "46,167,211,159", "eight digits");
                Eq(string.Join(",", Looks.Parse("nonsense")), "255,0,0,0", "nonsense is black");
                Eq(string.Join(",", Looks.Parse(null)), "255,0,0,0", "nothing is black");
                Eq(string.Join(",", Looks.Parse("#GGGGGG")), "255,0,0,0", "bad digits are black");
                Eq(Looks.Mix("#000000", 0), "#000000", "0 % is the colour");
                Eq(Looks.Mix("#000000", 100), "#FFFFFF", "100 % is white");
                Eq(Looks.Mix("#000000", 50), "#808080", "half way, rounded");
                Eq(Looks.Mix("#8FE6CF", 38), "#BAF0E1", "a half is rounded up (230 + 9.5)");
                Eq(Looks.Mix("#2E8FE6CF", 38), "#BAF0E1", "the result is opaque");
                Eq(Looks.WithAlphaOf("#A0DCEA", "#3D000000"), "#3DA0DCEA", "alpha from another colour");
                Eq(Looks.WithAlphaOf("#A0DCEA", "#112233"), "#FFA0DCEA", "an opaque giver");
                Eq(Looks.Blend("#80FFFFFF", "#000000"), "#808080", "half white on black");
                Eq(Looks.Blend("#123456", "#FFFFFF"), "#123456", "opaque stays");
                Eq(Looks.Blend("#00123456", "#ABCDEF"), "#ABCDEF", "invisible shows the background");
                Check(Math.Abs(Looks.Contrast("#FFFFFF", "#000000") - 21) < 0.001, "white on black is 21");
                Check(Math.Abs(Looks.Contrast("#000000", "#FFFFFF") - 21) < 0.001, "black on white is 21");
                Check(Math.Abs(Looks.Contrast("#777777", "#777777") - 1) < 0.001, "a colour on itself is 1");
                Check(Math.Abs(Looks.Contrast("#767676", "#FFFFFF") - 4.54) < 0.01, "the well-known grey on white is 4.54");
                Check(Math.Abs(Looks.Contrast("#00FFFFFF", "#203D31") - 1) < 0.001, "an invisible colour has no contrast");
                Check(Math.Abs(Looks.Contrast("#2EA7D39F", "#203D31") - Looks.Contrast(Looks.Blend("#2EA7D39F", "#203D31"), "#203D31")) < 0.0001, "a translucent colour is blended first");
            });

            Run("looks: contrast of every style with every tint", () =>
            {
                foreach (string s in Looks.Styles)
                    foreach (string a in new[] { "" }.Concat(Looks.Accents))
                    {
                        StylePalette p = Looks.PaletteOf(s, a);
                        string what = s + (a.Length == 0 ? "" : " + " + a) + ": ";
                        // Meadow as it has always been is below some of the numbers. Meadow is not changed: for a light style
                        // the bar is what the original Meadow scores (measured: Muted 3.57, Gold 2.81, Sage 2.47, Mint 1.84,
                        // text on Sage 3.19, text on Mint 2.38, card against the background 1.07). Dark styles get the full bar.
                        double muted = p.Light ? 3.57 : 4.5, gold = p.Light ? 2.81 : 4.5, sage = p.Light ? 2.47 : 4.5, mint = p.Light ? 1.84 : 4.5;
                        double onSage = p.Light ? 3.19 : 4.5, onMint = p.Light ? 2.38 : 4.5, card = p.Light ? 1.07 : 1.08;
                        string[] backs = { p.ShellTop, p.ShellBottom, p.Surface, p.SurfaceHover };
                        string[] names = { "the top", "the bottom", "a card", "a card under the mouse" };
                        for (int i = 0; i < backs.Length; i++)
                        {
                            Check(Looks.Contrast(p.Cream, backs[i]) >= 7, what + "text on " + names[i] + " " + Looks.Contrast(p.Cream, backs[i]).ToString("0.00"));
                            Check(Looks.Contrast(p.Muted, backs[i]) >= muted, what + "second text on " + names[i] + " " + Looks.Contrast(p.Muted, backs[i]).ToString("0.00"));
                            Check(Looks.Contrast(p.Gold, backs[i]) >= gold, what + "gold on " + names[i] + " " + Looks.Contrast(p.Gold, backs[i]).ToString("0.00"));
                            Check(Looks.Contrast(p.Sage, backs[i]) >= sage, what + "accent on " + names[i] + " " + Looks.Contrast(p.Sage, backs[i]).ToString("0.00"));
                            Check(Looks.Contrast(p.Mint, backs[i]) >= mint, what + "light accent on " + names[i] + " " + Looks.Contrast(p.Mint, backs[i]).ToString("0.00"));
                        }
                        Check(Looks.Contrast(p.OnAccent, p.Sage) >= onSage, what + "text on the accent " + Looks.Contrast(p.OnAccent, p.Sage).ToString("0.00"));
                        Check(Looks.Contrast(p.OnAccent, p.Mint) >= onMint, what + "text on the light accent " + Looks.Contrast(p.OnAccent, p.Mint).ToString("0.00"));
                        for (int i = 0; i < 3; i++)
                        {
                            double h = Looks.Contrast(p.Hairline, backs[i]);
                            Check(h >= 1.15 && h <= 3, what + "hairline on " + names[i] + " is visible but quiet " + h.ToString("0.00"));
                        }
                        Check(Looks.Contrast(p.Surface, p.ShellTop) >= card, what + "a card against the top " + Looks.Contrast(p.Surface, p.ShellTop).ToString("0.00"));
                        Check(Looks.Contrast(p.Surface, p.ShellBottom) >= card, what + "a card against the bottom " + Looks.Contrast(p.Surface, p.ShellBottom).ToString("0.00"));
                        Check(Looks.Contrast(p.SurfaceHover, p.Surface) >= 1.08, what + "a card under the mouse against a card " + Looks.Contrast(p.SurfaceHover, p.Surface).ToString("0.00"));
                        // the track of a switch, a slider or a gauge is seen, and the accent on it stands out
                        Check(Looks.Contrast(p.Track, p.Surface) >= 1.15, what + "track on a card " + Looks.Contrast(p.Track, p.Surface).ToString("0.00"));
                        Check(Looks.Contrast(p.Sage, Looks.Blend(p.Track, p.Surface)) >= (p.Light ? 2.0 : 3.0), what + "accent on its track " + Looks.Contrast(p.Sage, Looks.Blend(p.Track, p.Surface)).ToString("0.00"));
                    }
                // the original Meadow really scores what the comment above says (so the lowered bar is not a guess)
                StylePalette m = Looks.PaletteOf("Meadow", "");
                Eq(Looks.Contrast(m.Muted, m.SurfaceHover).ToString("0.00"), "3.58", "Meadow: second text on a card under the mouse");
                Eq(Looks.Contrast(m.Gold, m.SurfaceHover).ToString("0.00"), "2.82", "Meadow: gold");
                Eq(Looks.Contrast(m.Sage, m.SurfaceHover).ToString("0.00"), "2.48", "Meadow: accent");
                Eq(Looks.Contrast(m.Mint, m.SurfaceHover).ToString("0.00"), "1.85", "Meadow: light accent");
                Eq(Looks.Contrast(m.OnAccent, m.Sage).ToString("0.00"), "3.20", "Meadow: text on the accent");
                Eq(Looks.Contrast(m.OnAccent, m.Mint).ToString("0.00"), "2.38", "Meadow: text on the light accent");
                Eq(Looks.Contrast(m.Surface, m.ShellBottom).ToString("0.00"), "1.07", "Meadow: a card against the bottom");
            });

            Run("looks: gold is never mistaken for the accent", () =>
            {
                foreach (string s in Looks.Styles)
                    foreach (string a in Looks.Accents)
                    {
                        StylePalette p = Looks.PaletteOf(s, a);
                        Eq(p.Gold, Looks.PaletteOf(s, "").Gold, s + " + " + a + ": gold does not follow the accent");
                        Eq(p.GoldRingStart, Looks.PaletteOf(s, "").GoldRingStart, s + " + " + a + ": the gold ring starts in gold");
                        double d = Math.Abs(LookHue(p.Sage) - LookHue(p.Gold));
                        if (d > 180) d = 360 - d;
                        Check(d >= 45, s + " + " + a + ": the accent's hue is " + d.ToString("0") + " degrees from gold's (no yellow, orange or red tint)");
                    }
                // an accent must also be tellable from plain text: every tint is a colour, none is a grey
                foreach (string a in Looks.Accents)
                    foreach (bool light in new[] { false, true })
                    {
                        int[] c = Looks.Parse(Looks.Tint(a, light));
                        Check(Math.Max(c[1], Math.Max(c[2], c[3])) - Math.Min(c[1], Math.Min(c[2], c[3])) >= 40, a + (light ? " (light)" : " (dark)") + " is a colour and not a grey");
                    }
            });

            Run("looks: words, and the glow of the eye-break card", () =>
            {
                Eq(string.Join(" | ", Looks.Styles.Select(Looks.StyleTip)),
                    "Forest: the original | Meadow: light | Night: graphite | Crystal: cool and clear | Aurora: violet sky and mint light | Rose: warm dusk", "tooltips");
                Eq(Looks.AccentLine(""), "Off: each theme uses its own colour", "accent off");
                Eq(Looks.AccentLine(null), "Off: each theme uses its own colour", "accent off (null)");
                Eq(Looks.AccentLine("Blue"), "Blue, in every theme", "accent on");
                Eq(Looks.AccentLine("Orange"), "Off: each theme uses its own colour", "an unknown tint is off");
                // names go into step lists that are split at commas
                foreach (string s in Looks.Styles) Check(!s.Contains(",") && !Looks.StyleTip(s).Contains(","), s + ": no comma in the name or the tooltip");
                foreach (string a in Looks.Accents) Check(!a.Contains(","), a + ": no comma");
                Eq(Looks.HaloColour("Forest", ""), "#A7D39F", "Forest's glow is the original green");
                Eq(Looks.HaloColour("Meadow", ""), "#A7D39F", "Meadow's glow is the original green (the card is dark)");
                Eq(Looks.HaloColour("Night", ""), "#AFC1F2", "Night's glow is blue");
                Eq(Looks.HaloColour("Crystal", ""), "#A0DCEA", "Crystal's glow is ice");
                Eq(Looks.HaloColour("Aurora", ""), "#8FE6CF", "Aurora's glow is teal");
                Eq(Looks.HaloColour("Rose", ""), "#EFAEC1", "Rose's glow is pink");
                Eq(Looks.HaloColour("Meadow", "Blue"), "#AFC1F2", "a chosen tint glows in its dark-style colour, also in the light style");
                Eq(Looks.HaloColour("Forest", "Violet"), "#C3B5F2", "a chosen tint");
                Eq(Looks.HaloColour("Forest", "Green"), "#A7D39F", "Green chosen in Forest is the original");
            });

            Run("looks: the choice is stored, cleaned and reset", () =>
            {
                var fresh = new AppSettings();
                Eq(fresh.Theme, "Forest", "the default style"); Eq(fresh.Accent, "", "the default accent is the style's own");
                Check(!fresh.Glass, "transparency is off by default");
                string dir = Path.Combine(Path.GetTempPath(), "ff-looks-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    string file = Path.Combine(dir, "settings.json");
                    JsonStore.Save(file, new AppSettings { Theme = "Night", Accent = "Violet" });
                    AppSettings back = JsonStore.Load<AppSettings>(file);
                    back.Normalize();
                    Eq(back.Theme, "Night", "the style survives a restart"); Eq(back.Accent, "Violet", "the accent survives a restart");
                    File.WriteAllText(file, "{\"Theme\":\"Meadow\"}");
                    back = JsonStore.Load<AppSettings>(file);
                    back.Normalize();
                    Eq(back.Theme, "Meadow", "a settings file from before the accent existed"); Eq(back.Accent, "", "... has the style's own accent");
                    File.WriteAllText(file, "{\"Theme\":\"Neon\",\"Accent\":\"Orange\"}");
                    back = JsonStore.Load<AppSettings>(file);
                    back.Normalize();
                    Eq(back.Theme, "Forest", "an unknown style becomes Forest"); Eq(back.Accent, "", "an unknown accent becomes the style's own");
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
                var s = new AppSettings { Theme = "Rose", Accent = "Teal", Glass = true };
                AppSettings reset = s.DefaultsKeepingPlacement();
                Eq(reset.Theme, "Forest", "reset: Forest"); Eq(reset.Accent, "", "reset: the style's own accent"); Check(!reset.Glass, "reset: no transparency");
                var n = new AppSettings { Theme = null, Accent = null };
                n.Normalize();
                Eq(n.Theme, "Forest", "no style becomes Forest"); Eq(n.Accent, "", "no accent becomes the style's own");
            });
        }
    }
}
