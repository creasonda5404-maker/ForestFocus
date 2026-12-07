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
                Eq(c.Count, 5, "Default + three stretched + Laptop res");
                Eq(c[0].Name, "Default", "Default first");
                Check(c[0].Same(1920, 1080), "Default is the screen's own size");
                Check(c[1].Same(1680, 1050) && c[2].Same(1440, 1080) && c[3].Same(1280, 1024), "1680x1050, 1440x1080, 1280x1024");
                Check(c[4].Same(2560, 1600) && c[4].Name == "Laptop res", "Laptop res 2560x1600 last");
                Eq(c[0].WiderPercent(1920, 1080), 0, "Default is not stretched");
                Eq(c[1].WiderPercent(1920, 1080), 11, "1680x1050: 11% wider");
                Eq(c[2].WiderPercent(1920, 1080), 33, "1440x1080: 33% wider");
                Eq(c[3].WiderPercent(1920, 1080), 42, "1280x1024: 42% wider");
                Eq(c[2].Size, "1440 × 1080", "the size as words");
            });

            Run("game: only sizes the screen can show are offered", () =>
            {
                List<ResChoice> c = GameRes.Choices(1920, 1080, new List<string> { "1920x1080", "1440x1080" });
                Eq(c.Count, 3, "Default + the one supported size + Laptop res (always offered)");
                Check(c[1].Same(1440, 1080), "1440x1080");
                Eq(GameRes.Choices(1920, 1080, null).Count, 5, "null = every size");
                Eq(GameRes.Choices(1280, 1024, null).Count, 2, "a 5:4 screen: nothing narrower to stretch to, Laptop res still offered");
                Eq(GameRes.Choices(1680, 1050, null).Count, 3, "a 1680x1050 screen: Default + 1280x1024 (1680x1050 is its own size, 1440x1080 is taller)");
                Eq(GameRes.Choices(0, 0, null).Count, 0, "no screen, no choices");
                Check(GameRes.Find(GameRes.Choices(2560, 1600, null), 2560, 1600).Name == "Default", "on a 2560x1600 screen Laptop res is just Default (no twin row)");
                Check(GameRes.Find(GameRes.Choices(1920, 1080, new List<string>()), 2560, 1600) != null, "Laptop res even when the screen lists no such mode");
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
        }

        private static int CountOf(string s, string part)
        {
            int n = 0, i = 0;
            while ((i = s.IndexOf(part, i, StringComparison.Ordinal)) >= 0) { n++; i += part.Length; }
            return n;
        }
    }
}
