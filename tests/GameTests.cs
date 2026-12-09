using System;
using System.Collections.Generic;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        /// <summary>Unit tests of: the Game tab's Fortnite resolution switch (the choices, reading and changing GameUserSettings.ini).</summary>
        private static void GameTests()
        {
            Console.WriteLine("Game");
            const string Sample =
                ";METADATA=(Diff=true, UseCommands=true)\r\n" +
                "[/Script/FortniteGame.FortGameUserSettings]\r\n" +
                "bMotionBlur=False\r\n" +
                "ResolutionSizeX=1920\r\n" +
                "ResolutionSizeY=1080\r\n" +
                "LastUserConfirmedResolutionSizeX=1920\r\n" +
                "LastUserConfirmedResolutionSizeY=1080\r\n" +
                "LastConfirmedFullscreenMode=1\r\n" +
                "PreferredFullscreenMode=1\r\n" +
                "FrameRateLimit=240.000000\r\n" +
                "DesiredScreenWidth=1920\r\n" +
                "DesiredScreenHeight=1080\r\n" +
                "LastUserConfirmedDesiredScreenWidth=1920\r\n" +
                "LastUserConfirmedDesiredScreenHeight=1080\r\n" +
                "\r\n" +
                "[ScalabilityGroups]\r\n" +
                "sg.ResolutionQuality=100\r\n" +
                "ResolutionSizeX=5\r\n" +
                "\r\n";
            var all = new List<string> { "1920x1080", "1680x1050", "1600x900", "1440x1080", "1280x1024", "1280x960" };

            Run("game: the choices for a 1080p screen, mildest stretch first", () =>
            {
                List<ResChoice> c = GameRes.Choices(1920, 1080, all);
                Eq(c.Count, 4, "Default + three stretched");
                Eq(c[0].Name, "Default", "Default first");
                Check(c[0].Same(1920, 1080), "Default is the screen's own size");
                Check(c[1].Same(1680, 1050) && c[2].Same(1440, 1080) && c[3].Same(1280, 1024), "1680x1050, 1440x1080, 1280x1024");
                Eq(c[1].Name, "Laptop res", "1680x1050 (the laptop's 16:10 shape) is named Laptop res");
                Eq(c[0].WiderPercent(1920, 1080), 0, "Default is not stretched");
                Eq(c[1].WiderPercent(1920, 1080), 11, "1680x1050: 11% wider");
                Eq(c[2].WiderPercent(1920, 1080), 33, "1440x1080: 33% wider");
                Eq(c[3].WiderPercent(1920, 1080), 42, "1280x1024: 42% wider");
                Eq(c[2].Size, "1440 × 1080", "the size as words");
            });

            Run("game: only sizes the screen can show are offered", () =>
            {
                List<ResChoice> c = GameRes.Choices(1920, 1080, new List<string> { "1920x1080", "1440x1080" });
                Eq(c.Count, 2, "Default + the one supported size");
                Check(c[1].Same(1440, 1080), "1440x1080");
                Eq(GameRes.Choices(1920, 1080, null).Count, 4, "null = every size");
                Eq(GameRes.Choices(1280, 1024, null).Count, 1, "a 5:4 screen: nothing narrower to stretch to");
                Eq(GameRes.Choices(1680, 1050, null).Count, 2, "a 1680x1050 screen: Default + 1280x1024 (1680x1050 is its own size, 1440x1080 is taller)");
                Eq(GameRes.Choices(0, 0, null).Count, 0, "no screen, no choices");
                Check(GameRes.Find(GameRes.Choices(1680, 1050, null), 1680, 1050).Name == "Default", "on a 1680x1050 screen it is just Default");
                Check(GameRes.Find(GameRes.Choices(1920, 1080, null), 1440, 1080) != null, "Find by size");
                Check(GameRes.Find(GameRes.Choices(1920, 1080, null), 1600, 900) == null, "an unknown size is not a choice");
            });

            Run("game: read what Fortnite will start with", () =>
            {
                int w, h, m;
                Check(GameRes.Read(Sample, out w, out h, out m), "read");
                Eq(w, 1920, "width from its own section (not the 5 in another section)");
                Eq(h, 1080, "height");
                Eq(m, GameRes.WindowedFullscreen, "no FullscreenMode line: the preferred one (1)");
                Check(!GameRes.Read("[Other]\r\nResolutionSizeX=1\r\n", out w, out h, out m), "no Fortnite section");
                Check(!GameRes.Read(null, out w, out h, out m), "no file");
                Check(!GameRes.Read("[/Script/FortniteGame.FortGameUserSettings]\r\nbShowFPS=True\r\n", out w, out h, out m), "no size in it");
            });

            Run("game: apply sets all four size pairs and Fullscreen, and nothing else", () =>
            {
                string o = GameRes.Apply(Sample, 1440, 1080);
                Check(o != null, "applied");
                int w, h, m;
                Check(GameRes.Read(o, out w, out h, out m), "reads back");
                Eq(w, 1440, "width");
                Eq(h, 1080, "height");
                Eq(m, GameRes.Fullscreen, "Fullscreen (a stretched picture needs it)");
                foreach (string k in new[] { "ResolutionSizeX=1440", "LastUserConfirmedResolutionSizeX=1440", "DesiredScreenWidth=1440", "LastUserConfirmedDesiredScreenWidth=1440",
                                             "ResolutionSizeY=1080", "LastUserConfirmedResolutionSizeY=1080", "DesiredScreenHeight=1080", "LastUserConfirmedDesiredScreenHeight=1080",
                                             "LastConfirmedFullscreenMode=0", "PreferredFullscreenMode=0", "FullscreenMode=0" })
                    Check(o.Contains("\r\n" + k + "\r\n"), k);
                Check(o.Contains("\r\nbMotionBlur=False\r\n") && o.Contains("\r\nFrameRateLimit=240.000000\r\n"), "other lines kept");
                Check(o.Contains("[ScalabilityGroups]\r\nsg.ResolutionQuality=100\r\nResolutionSizeX=5\r\n"), "another section untouched");
                Check(o.IndexOf("FullscreenMode=0\r\n\r\n[ScalabilityGroups]", StringComparison.Ordinal) > 0, "a missing key goes at the end of its section, before the blank line");
                Check(o.Replace("\r\n", "").IndexOf('\n') < 0 && o.Replace("\r\n", "").IndexOf('\r') < 0, "only CRLF line ends");
                Eq(CountOf(o, "\r\n"), CountOf(Sample, "\r\n") + 1, "one line more (FullscreenMode)");
                Eq(GameRes.Apply(o, 1440, 1080), o, "applying the same size again changes nothing");
                string back = GameRes.Apply(o, 1920, 1080);
                Check(GameRes.Read(back, out w, out h, out m) && w == 1920 && h == 1080 && m == GameRes.Fullscreen, "back to Default (1920x1080, Fullscreen)");
                Check(back.EndsWith("\r\n\r\n", StringComparison.Ordinal), "the file still ends as it did");
            });

            Run("game: apply keeps LF files LF and refuses what is not Fortnite's file", () =>
            {
                string lf = Sample.Replace("\r\n", "\n");
                string o = GameRes.Apply(lf, 1680, 1050);
                Check(o != null && o.IndexOf('\r') < 0, "still LF only");
                Check(o.Contains("\nResolutionSizeX=1680\n"), "changed");
                Check(GameRes.Apply("[Other]\r\nx=1\r\n", 1680, 1050) == null, "no Fortnite section: nothing");
                Check(GameRes.Apply(null, 1680, 1050) == null, "no text");
                Check(GameRes.Apply(Sample, 100, 100) == null, "a silly size is refused");
                Check(GameRes.Apply(Sample, 99999, 1080) == null, "a huge size is refused");
                string bare = GameRes.Apply("[/Script/FortniteGame.FortGameUserSettings]", 1440, 1080);
                int w, h, m;
                Check(bare != null && GameRes.Read(bare, out w, out h, out m) && w == 1440, "a section with nothing in it gets the keys");
            });

            var modes = new List<int[]>
            {
                new[] { 1280, 1024, 60 }, new[] { 1280, 1024, 180 }, new[] { 1920, 1080, 60 }, new[] { 1920, 1080, 180 },
                new[] { 1680, 1050, 180 }, new[] { 1440, 1080, 120 }, new[] { 1920, 1080, 144 }, new[] { 800, 600, 60 }
            };
            Run("game: the screen's own size is the largest mode at its highest refresh rate", () =>
            {
                int w, h, hz;
                Check(GameRes.PickNative(modes, out w, out h, out hz), "found");
                Eq(w, 1920, "width");
                Eq(h, 1080, "height");
                Eq(hz, 180, "the highest refresh rate of that size");
                Check(!GameRes.PickNative(new List<int[]>(), out w, out h, out hz) && w == 0, "nothing in, nothing out");
                Check(!GameRes.PickNative(null, out w, out h, out hz), "null list");
                // the order does not matter, and a desktop that is stretched right now changes nothing
                var back = new List<int[]>(modes);
                back.Reverse();
                Check(GameRes.PickNative(back, out w, out h, out hz) && w == 1920 && hz == 180, "reversed list");
            });

            Run("game: sizes at full refresh rate, and the best rate for a size", () =>
            {
                HashSet<string> s = GameRes.SizesAt(modes, 180);
                Check(s.Contains("1920x1080") && s.Contains("1280x1024") && s.Contains("1680x1050"), "180 Hz sizes");
                Check(!s.Contains("1440x1080") && !s.Contains("800x600"), "slower sizes left out");
                Check(GameRes.SizesAt(modes, 179).Contains("1920x1080"), "179 Hz counts as 180");
                Eq(GameRes.BestHz(modes, 1280, 1024, 180), 180, "1280x1024 at 180");
                Eq(GameRes.BestHz(modes, 1280, 1024, 100), 60, "capped by maxHz");
                Eq(GameRes.BestHz(modes, 1440, 1080, 0), 120, "no cap");
                Eq(GameRes.BestHz(modes, 1366, 768, 180), 0, "not a mode");
            });

            Run("game: the whole PC follows the size Fortnite will use", () =>
            {
                var light = new ResChoice("Light stretch", 1680, 1050);
                Check(GameRes.PcTarget(light, true, 1280, 1024, 1920, 1080).Same(1680, 1050), "a waiting pick wins");
                Check(GameRes.PcTarget(null, true, 1280, 1024, 1920, 1080).Same(1280, 1024), "Fortnite's size");
                Check(GameRes.PcTarget(null, false, 1280, 1024, 1920, 1080).Same(1920, 1080), "unknown = the screen's own size");
                Check(GameRes.PcTarget(null, true, 2560, 1440, 1920, 1080).Same(1920, 1080), "bigger than the screen = its own size");
                Check(GameRes.PcTarget(null, true, 0, 0, 1920, 1080).Same(1920, 1080), "no size = its own size");
            });

            Run("crosshair: pixels of each style", () =>
            {
                Func<CrosshairSpec, int, int, int> at = (sp, dx, dy) => { int h; int[] m = Crosshair.Mask(sp, out h); int n = 2 * h + 1; return m[(h + dy) * n + h + dx]; };
                var cross = new CrosshairSpec { Style = Crosshair.Cross, Length = 5, Thickness = 1, Gap = 2 };
                Check(at(cross, 0, 0) == 0, "cross: the gap leaves the centre empty");
                Check(at(cross, 2, 0) == 0 && at(cross, 3, 0) == 1 && at(cross, 7, 0) == 1 && at(cross, 8, 0) == 0, "cross: arm from gap+1 to gap+length");
                Check(at(cross, -3, 0) == 1 && at(cross, 0, 3) == 1 && at(cross, 0, -3) == 1, "cross: four arms");
                Check(at(cross, 3, 1) == 0, "cross: 1 px thick");
                var tee = new CrosshairSpec { Style = Crosshair.T, Length = 5, Thickness = 1, Gap = 2 };
                Check(at(tee, 0, -3) == 0 && at(tee, 0, 3) == 1, "T: no top arm");
                var dot = new CrosshairSpec { Style = Crosshair.Dot, Dot = 1 };
                int hd; int[] md = Crosshair.Mask(dot, out hd);
                int count = 0; foreach (int v in md) if (v != 0) count++;
                Check(count == 1 && at(dot, 0, 0) == 1, "1 px dot is one pixel");
                var ring = new CrosshairSpec { Style = Crosshair.Circle, Length = 8, Thickness = 1 };
                Check(at(ring, 8, 0) == 1 && at(ring, 0, -8) == 1 && at(ring, 0, 0) == 0 && at(ring, 4, 0) == 0, "circle: a ring of radius 8");
                var ringDot = new CrosshairSpec { Style = Crosshair.CircleDot, Length = 8, Thickness = 1, Dot = 1 };
                Check(at(ringDot, 0, 0) == 1, "circle + dot has the dot");
                var x = new CrosshairSpec { Style = Crosshair.X, Length = 6, Thickness = 1, Gap = 0 };
                Check(at(x, 3, 3) == 1 && at(x, -3, -3) == 1 && at(x, 3, 0) == 0, "X: diagonal arms");
                var chev = new CrosshairSpec { Style = Crosshair.Chevron, Length = 6, Thickness = 1, Gap = 0 };
                Check(at(chev, 0, 0) == 1 && at(chev, 2, 2) == 1 && at(chev, -2, 2) == 1 && at(chev, 0, -2) == 0, "chevron points up from the centre");
                var thick = new CrosshairSpec { Style = Crosshair.Cross, Length = 5, Thickness = 2, Gap = 2 };
                Check(at(thick, 4, 0) == 1 && at(thick, 4, -1) == 1 && at(thick, 4, 1) == 0, "an even thickness leans up");
                var outl = new CrosshairSpec { Style = Crosshair.Cross, Length = 5, Thickness = 1, Gap = 2, Outline = 1 };
                Check(at(outl, 4, 1) == 2 && at(outl, 4, 0) == 1 && at(outl, 4, 2) == 0, "1 px outline around the arm");
                var big = new CrosshairSpec { Style = "Bogus", Length = 999, Thickness = -4, Gap = 99, Opacity = 5, Color = "Purple" };
                Crosshair.Clamp(big);
                Check(big.Style == Crosshair.Cross && big.Color == Crosshair.Invert && big.Length == Crosshair.MaxLength && big.Thickness == 1 && big.Gap == Crosshair.MaxGap && big.Opacity == Crosshair.MinOpacity, "silly values are clamped");
                var st = new AppSettings();
                Check(!st.CrosshairOn && st.CrosshairColor == Crosshair.Invert && st.CrosshairWhen == Crosshair.WhenFortnite, "defaults: off, inverted, Fortnite only");
                int side = 0; foreach (string sty in Crosshair.Styles) { int h; int[] m = Crosshair.Mask(new CrosshairSpec { Style = sty, Length = Crosshair.MaxLength, Thickness = Crosshair.MaxThickness, Gap = Crosshair.MaxGap, Dot = Crosshair.MaxDot, Outline = Crosshair.MaxOutline }, out h);
                    side = Math.Max(side, 2 * h + 1); bool edgeEmpty = true; int n = 2 * h + 1; for (int i = 0; i < n; i++) if (m[i] != 0 || m[(n - 1) * n + i] != 0 || m[i * n] != 0 || m[i * n + n - 1] != 0) edgeEmpty = false;
                    Check(edgeEmpty, sty + ": biggest settings still fit inside the window"); }
                Check(side < 140, "the window stays small (" + side + " px)");
                List<int[]> runs = Crosshair.Runs(Crosshair.Mask(outl, out side), 2 * side + 1, true, false);
                Check(runs.Count > 0 && runs.TrueForAll(r => r[2] > r[1]), "runs are non-empty");
            });
        }

        private static int CountOf(string s, string part)
        {
            int n = 0, i = 0;
            while ((i = s.IndexOf(part, i, StringComparison.Ordinal)) >= 0) { n++; i += part.Length; }
            return n;
        }
    }
}
