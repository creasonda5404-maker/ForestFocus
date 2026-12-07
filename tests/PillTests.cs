using System;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        private static PillMoment Moment(string look, bool playing, double paused, bool cover, bool session, bool attention)
        {
            return new PillMoment { Look = look, HasSong = true, Playing = playing, PausedSeconds = paused, HasCover = cover, InSession = session, Attention = attention };
        }

        /// <summary>Unit tests of: the small island's music looks.</summary>
        private static void PillTests()
        {
            Run("pill music: the choice", () =>
            {
                Eq(PillMusic.Clean(null), PillMusic.Sprout, "no choice = the sprout");
                Eq(PillMusic.Clean(""), PillMusic.Sprout, "empty choice = the sprout");
                Eq(PillMusic.Clean("Banana"), PillMusic.Sprout, "unknown choice = the sprout");
                Eq(PillMusic.Clean("cover"), PillMusic.Sprout, "the choice is exact (lower case is unknown)");
                Eq(PillMusic.Clean(PillMusic.Cover), PillMusic.Cover, "Cover is kept");
                Eq(PillMusic.Clean(PillMusic.CoverTitle), PillMusic.CoverTitle, "Cover and title is kept");
                Eq(PillMusic.Looks.Length, PillMusic.Labels.Length, "one label per look");
                Eq(PillMusic.Looks[0], PillMusic.Sprout, "the sprout comes first");
                Eq(PillMusic.Labels[2], "Cover and title", "the wide look's words");
                var st = new AppSettings();
                Eq(st.PillMusicLook, PillMusic.Sprout, "a new settings file starts with the sprout");
                st.PillMusicLook = "nonsense";
                st.Normalize();
                Eq(st.PillMusicLook, PillMusic.Sprout, "a broken choice in the settings file becomes the sprout");
                st.PillMusicLook = PillMusic.CoverTitle;
                st.Normalize();
                Eq(st.PillMusicLook, PillMusic.CoverTitle, "a valid choice survives Normalize");
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FFPill_" + Guid.NewGuid().ToString("N"));
                System.IO.Directory.CreateDirectory(dir);
                try
                {
                    string f = System.IO.Path.Combine(dir, "settings.json");
                    System.IO.File.WriteAllText(f, "{\"WorkMinutes\":25,\"SproutDances\":true}");
                    AppSettings old = JsonStore.Load<AppSettings>(f);
                    Eq(old == null ? null : old.PillMusicLook, PillMusic.Sprout, "an older settings file without the field keeps the sprout");
                    old.PillMusicLook = PillMusic.Cover;
                    JsonStore.Save(f, old);
                    AppSettings back = JsonStore.Load<AppSettings>(f);
                    Eq(back == null ? null : back.PillMusicLook, PillMusic.Cover, "the choice is saved and read back");
                }
                finally { try { System.IO.Directory.Delete(dir, true); } catch (Exception) { } }
            });

            Run("pill music: the sprout look never changes the island", () =>
            {
                foreach (bool playing in new[] { true, false })
                    foreach (bool cover in new[] { true, false })
                        foreach (bool session in new[] { true, false })
                        {
                            PillShow s = PillMusic.Decide(Moment(PillMusic.Sprout, playing, playing ? 0 : 2, cover, session, false));
                            Check(!s.Wide && !s.Cover, "sprout look: narrow, no cover (playing " + playing + ", cover " + cover + ", session " + session + ")");
                        }
                PillShow none = PillMusic.Decide(new PillMoment { Look = PillMusic.CoverTitle });
                Check(!none.Wide && !none.Cover && !none.Music, "no song: today's pill in every look");
                PillShow unknown = PillMusic.Decide(Moment("Other", true, 0, true, false, false));
                Check(!unknown.Wide && !unknown.Cover, "an unknown choice behaves as the sprout");
            });

            Run("pill music: cover look", () =>
            {
                PillShow s = PillMusic.Decide(Moment(PillMusic.Cover, true, 0, true, false, false));
                Check(s.Cover && !s.Wide && s.Music, "playing with a cover: the cover, narrow");
                s = PillMusic.Decide(Moment(PillMusic.Cover, true, 0, false, false, false));
                Check(!s.Cover && !s.Wide, "no cover (a radio, a browser): the leaf");
                s = PillMusic.Decide(Moment(PillMusic.Cover, true, 0, true, true, false));
                Check(s.Cover && !s.Wide, "in a session the cover still takes the leaf's place");
                s = PillMusic.Decide(Moment(PillMusic.Cover, true, 0, true, false, true));
                Check(!s.Cover, "a gold leaf (something waits) wins over the cover");
                s = PillMusic.Decide(Moment(PillMusic.Cover, false, 3, true, false, false));
                Check(s.Cover, "paused 3 s: the cover stays");
                s = PillMusic.Decide(Moment(PillMusic.Cover, false, 9.9, true, false, false));
                Check(s.Cover, "paused 9.9 s: the cover stays");
                s = PillMusic.Decide(Moment(PillMusic.Cover, false, 10, true, false, false));
                Check(!s.Cover && !s.Music, "paused 10 s: the leaf comes back");
                s = PillMusic.Decide(Moment(PillMusic.Cover, false, 600, true, false, false));
                Check(!s.Cover, "paused long ago: the leaf");
                s = PillMusic.Decide(Moment(PillMusic.Cover, false, -1, true, false, false));
                Check(!s.Cover, "an unknown pause time counts as stopped");
                var stopped = Moment(PillMusic.Cover, false, 0, true, false, false);
                stopped.HasSong = false;
                Check(!PillMusic.Decide(stopped).Cover, "the player closed: the leaf at once");
            });

            Run("pill music: cover and title look", () =>
            {
                PillShow s = PillMusic.Decide(Moment(PillMusic.CoverTitle, true, 0, true, false, false));
                Check(s.Wide && s.Cover && s.Music, "playing: wide with the cover");
                s = PillMusic.Decide(Moment(PillMusic.CoverTitle, true, 0, false, false, false));
                Check(s.Wide && !s.Cover, "no cover: wide with the leaf in its place");
                s = PillMusic.Decide(Moment(PillMusic.CoverTitle, true, 0, true, true, false));
                Check(!s.Wide && s.Cover, "a session runs: the countdown pill with the cover, no title");
                s = PillMusic.Decide(Moment(PillMusic.CoverTitle, true, 0, false, true, false));
                Check(!s.Wide && !s.Cover, "a session runs and no cover: exactly today's pill");
                s = PillMusic.Decide(Moment(PillMusic.CoverTitle, false, 4, true, false, false));
                Check(s.Wide && s.Cover, "paused a moment: still wide (no jump on a short pause)");
                s = PillMusic.Decide(Moment(PillMusic.CoverTitle, false, 12, true, false, false));
                Check(!s.Wide && !s.Cover, "paused 12 s: back to the sprout");
                s = PillMusic.Decide(Moment(PillMusic.CoverTitle, true, 0, true, false, true));
                Check(s.Wide && !s.Cover, "a gold leaf shows in the cover's place; the width stays");
                s = PillMusic.Decide(Moment(PillMusic.CoverTitle, true, 0, true, true, true));
                Check(!s.Wide && !s.Cover, "session and attention: today's gold leaf");
                Check(PillMusic.Decide(Moment(PillMusic.CoverTitle, true, 0, true, false, false)).Same(PillMusic.Decide(Moment(PillMusic.CoverTitle, true, 0, true, false, false))), "the same moment gives the same look");
                Check(!PillMusic.Decide(Moment(PillMusic.CoverTitle, true, 0, true, false, false)).Same(PillMusic.Decide(Moment(PillMusic.Cover, true, 0, true, false, false))), "another look is not the same");
            });

            Run("pill music: widths", () =>
            {
                foreach (double scale in new[] { 1.0, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0 })
                {
                    Eq(PillMusic.WidthPx(false, scale), CompactIsland.WidthPx(scale), "narrow = today's capsule at " + scale);
                    int w = PillMusic.WidthPx(true, scale);
                    Check(w >= 180 && w <= 240, "wide stays between 180 and 240 px at " + scale + " (" + w + ")");
                    Check(w > CompactIsland.WidthPx(scale) * 4, "wide is clearly wider at " + scale);
                    Check(Math.Abs(PillMusic.WidthDip(true, scale) * scale - w) < 1e-9, "the DIP width converts back to the pixels at " + scale);
                }
                Eq(PillMusic.WidthPx(true, 1.0), 187, "wide at 100 %");
                Eq(PillMusic.WidthPx(true, 1.5), 196, "wide at 150 %");
                Eq(PillMusic.WidthPx(false, 1.0), 35, "narrow at 100 %");
                Check(PillMusic.WidthDip(true, 0) > 0, "a missing scale counts as 100 %");
            });

            Run("pill music: words for screen readers", () =>
            {
                Eq(PillMusic.Words("Dreams", "Fleetwood Mac"), "Dreams · Fleetwood Mac", "title and artist");
                Eq(PillMusic.Words("Dreams", ""), "Dreams", "no artist");
                Eq(PillMusic.Words(" Dreams ", null), "Dreams", "spaces trimmed, null artist");
                Eq(PillMusic.Words("", "Queen"), "", "no title, no words");
            });

            Run("pill music: loudness", () =>
            {
                Eq(PillMotion.LevelOf(0), 0.0, "silence");
                Eq(PillMotion.LevelOf(0.005), 0.0, "below the silence gate");
                Eq(PillMotion.LevelOf(-0.3), 0.0, "a negative reading is silence");
                Eq(PillMotion.LevelOf(double.NaN), 0.0, "a broken reading is silence");
                Eq(PillMotion.LevelOf(double.PositiveInfinity), 0.0, "an endless reading is silence");
                Eq(PillMotion.LevelOf(1), 1.0, "full scale is full");
                Eq(PillMotion.LevelOf(1.7), 1.0, "clipping stays full");
                Check(PillMotion.LevelOf(0.6) == 1.0, "-4.4 dB is already full");
                Check(Math.Abs(PillMotion.LevelOf(0.5) - 1.0) < 0.02, "-6 dB is about full");
                double mid = PillMotion.LevelOf(0.1);
                Check(mid > 0.5 && mid < 0.65, "-20 dB is a little over half (" + mid + ")");
                Check(PillMotion.LevelOf(0.02) < PillMotion.LevelOf(0.05) && PillMotion.LevelOf(0.05) < PillMotion.LevelOf(0.2), "louder is more");
            });

            Run("pill music: bars", () =>
            {
                var m = new PillMotion();
                for (int i = 0; i < 3; i++) Eq(m.Bar(i), 0.0, "a new motion rests (bar " + i + ")");
                m.Step(1, 0.067, true);
                Check(m.Bar(1) > 0.5, "a loud beat lifts the middle bar quickly (" + m.Bar(1) + ")");
                for (int k = 0; k < 60; k++) m.Step(1, 0.067, true);
                Check(Math.Abs(m.Bar(1) - 1) < 0.001, "steady full loudness: the middle bar is full");
                Check(Math.Abs(m.Bar(0) - PillMotion.BarGain[0]) < 0.001 && Math.Abs(m.Bar(2) - PillMotion.BarGain[2]) < 0.001, "the outer bars settle lower");
                Check(m.Bar(0) != m.Bar(2), "the three bars differ");
                double before = m.Bar(1);
                m.Step(0, 0.067, true);
                Check(m.Bar(1) < before && m.Bar(1) > 0.5, "silence: the bars fall back slowly, not at once");
                for (int k = 0; k < 120; k++) m.Step(0, 0.067, true);
                for (int i = 0; i < 3; i++) Eq(m.Bar(i), 0.0, "long silence: bar " + i + " rests");
                m.Step(5, 1.0, true);
                Check(m.Bar(1) <= 1, "a loudness over 1 is clipped");
                m.Step(double.NaN, 0.067, true);
                Check(!double.IsNaN(m.Bar(1)), "a broken loudness never breaks the bars");
                var n = new PillMotion();
                n.Step(1, 10, true);
                var o = new PillMotion();
                o.Step(1, 0.25, true);
                Eq(n.Bar(1), o.Bar(1), "a long gap between readings counts as a quarter second");
                var q = new PillMotion();
                q.Step(1, -3, true);
                Eq(q.Bar(1), 0.0, "time going backwards moves nothing");
                Eq(PillMotion.BarHeight(0, 3, 11), 3.0, "a resting bar has its resting height");
                Eq(PillMotion.BarHeight(1, 3, 11), 11.0, "a full bar has its full height");
                Eq(PillMotion.BarHeight(0.5, 3, 11), 7.0, "half way");
                Eq(PillMotion.BarHeight(2, 3, 11), 11.0, "never taller than full");
                Eq(PillMotion.BarHeight(-1, 3, 11), 3.0, "never shorter than resting");
                m.Rest();
                for (int i = 0; i < 3; i++) Eq(m.Bar(i), 0.0, "Rest puts bar " + i + " down");
            });

            Run("pill music: sway", () =>
            {
                var m = new PillMotion();
                Eq(m.Angle, 0.0, "a new sprout stands upright");
                for (int k = 0; k < 100; k++) m.Step(0, 0.067, true);
                Eq(m.SwayAmount, 0.0, "silence: the sprout stays still");
                Eq(m.Angle, 0.0, "silence: angle 0");
                for (int k = 0; k < 100; k++) m.Step(1, 0.067, true);
                Check(m.SwayAmount > 0.99, "loud: the full sway");
                m.Phase = 0.25;
                Check(Math.Abs(m.Angle - PillMotion.MaxSway * m.SwayAmount) < 1e-9, "a quarter swing leans right");
                m.Phase = 0.75;
                Check(m.Angle < -8.9, "three quarters lean left");
                Check(Math.Abs(m.Angle) <= PillMotion.MaxSway + 1e-9, "never wider than the maximum");
                var quiet = new PillMotion();
                for (int k = 0; k < 100; k++) quiet.Step(0.15, 0.067, true);
                quiet.Phase = 0.25;
                Check(quiet.Angle > 0 && quiet.Angle < 1.5, "quiet music: nearly still (" + quiet.Angle + ")");
                var loud = new PillMotion();
                for (int k = 0; k < 100; k++) loud.Step(0.8, 0.067, true);
                loud.Phase = 0.25;
                Check(loud.Angle > quiet.Angle * 4, "loud music sways much wider than quiet music");
                var calm = new PillMotion();
                for (int k = 0; k < 100; k++) calm.Step(1, 0.067, true);
                calm.Step(0, 0.067, true);
                Check(calm.SwayAmount > 0.9, "the sway calms down gently, not in one step");
                var p = new PillMotion();
                p.Step(0.5, 0.8, true);
                Check(Math.Abs(p.Phase - 0.25 / PillMotion.SwayPeriod) < 1e-9, "the swing moves on with time (a long gap counts as 0.25 s)");
                p.Phase = 0.4;
                p.Step(0.5, 0.067, false);
                Eq(p.Phase, 0.4, "a held phase stays (test pictures)");
                p.Phase = 1.25;
                Check(Math.Abs(p.Phase - 0.25) < 1e-9, "the phase wraps around");
                p.Phase = double.NaN;
                Eq(p.Phase, 0.0, "a broken phase starts over");
                p.Rest();
                Eq(p.Angle, 0.0, "Rest stands the sprout upright");
            });

            Run("pill music: the pause clock", () =>
            {
                var c = new PillSongClock();
                DateTime t0 = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
                Eq(c.PausedSeconds(true, false, t0), -1.0, "a song left paused before the island saw music is no music");
                Eq(c.PausedSeconds(true, false, t0.AddSeconds(30)), -1.0, "it stays no music while it never plays");
                Eq(c.PausedSeconds(true, true, t0.AddSeconds(31)), 0.0, "playing: no pause");
                Eq(c.PausedSeconds(true, false, t0.AddSeconds(32)), 0.0, "the first paused moment starts the pause");
                Eq(c.PausedSeconds(true, false, t0.AddSeconds(35)), 3.0, "paused 3 s");
                // a skip or a browser loading the next video: the new song arrives paused, the pause time goes on
                Eq(c.PausedSeconds(true, false, t0.AddSeconds(36)), 4.0, "a new song that arrives paused keeps the pause time (no shrink and grow)");
                Check(PillMusic.Decide(new PillMoment { Look = PillMusic.CoverTitle, HasSong = true, PausedSeconds = c.PausedSeconds(true, false, t0.AddSeconds(36.5)), HasCover = true }).Wide,
                    "so the wide island stays wide between two songs");
                Eq(c.PausedSeconds(true, true, t0.AddSeconds(37)), 0.0, "the next song plays");
                Eq(c.PausedSeconds(true, false, t0.AddSeconds(40)), 0.0, "a new pause starts from 0");
                Check(c.PausedSeconds(true, false, t0.AddSeconds(50)) >= PillMusic.PauseGraceSeconds, "after 10 s the pause is long enough for the leaf");
                Eq(c.PausedSeconds(false, false, t0.AddSeconds(51)), -1.0, "the player closed: no music at once");
                Eq(c.PausedSeconds(true, false, t0.AddSeconds(52)), -1.0, "a player that comes back paused is no music");
                c.PausedSeconds(true, true, t0.AddSeconds(60));
                c.PausedSeconds(true, false, t0.AddSeconds(61));
                Eq(c.PausedSeconds(true, false, t0.AddSeconds(59)), 0.0, "the clock going back never gives a negative pause");
            });

            Run("pill music: the wide island on the display", () =>
            {
                foreach (double scale in new[] { 1.0, 1.25, 1.5 })
                {
                    var d = new DisplayInfo { Name = "A", Bounds = new PxRect(0, 0, 1920, 1080), Work = new PxRect(0, 0, 1920, 1040), Scale = scale };
                    double wide = PillMusic.WidthDip(true, scale), narrow = CompactIsland.WidthDip(scale), h = CompactIsland.HeightDip(scale);
                    string at = " at " + scale;
                    // dragged to the right edge while narrow, then the music starts: the wide island stays on the display
                    Anchor right = IslandLayout.ClampAnchor(d, new Anchor(1915, 6, Align.Center), narrow, h);
                    PxRect r = IslandLayout.ShellRect(d, right, wide, h, null);
                    Check(d.Work.Contains(r), "right edge: the wide island stays inside" + at + " " + r);
                    Eq(r.W, PillMusic.WidthPx(true, scale), "right edge: full width, not squeezed" + at);
                    Eq(r.R, 1920, "right edge: it grows to the left from the edge" + at);
                    PxRect back = IslandLayout.ShellRect(d, right, narrow, h, null);
                    Eq(back.R, 1920, "right edge: the narrow island is back at the edge" + at);
                    Anchor left = IslandLayout.ClampAnchor(d, new Anchor(3, 6, Align.Center), narrow, h);
                    PxRect l = IslandLayout.ShellRect(d, left, wide, h, null);
                    Check(d.Work.Contains(l) && l.L == 0, "left edge: the wide island stays inside" + at + " " + l);
                    // a drag of the wide island that ends at an edge: its anchor keeps all of it on the display
                    Anchor dropped = IslandLayout.ClampAnchor(d, new Anchor(1910, 6, Align.Center), wide, h);
                    Check(d.Work.Contains(IslandLayout.ShellRect(d, dropped, wide, h, null)), "a wide drop at the edge stays inside" + at);
                    Check(d.Work.Contains(IslandLayout.ShellRect(d, dropped, narrow, h, null)), "and so does the narrow island there" + at);
                    // beside HeyClicky (left anchor): grows to the right and never covers it
                    var hey = new PxRect(800, 0, 1000, 30);
                    Anchor beside = IslandLayout.DefaultAnchor(d, hey, h);
                    PxRect b = IslandLayout.ShellRect(d, beside, wide, h, hey);
                    Check(!b.Intersects(hey) && b.L > hey.R, "beside HeyClicky: grows to the right, clear of it" + at);
                    Eq(b.L, IslandLayout.ShellRect(d, beside, narrow, h, hey).L, "beside HeyClicky: the left end does not move" + at);
                    // edge peek: the sliver is as wide as the island it hides
                    PxRect peek = CompactIsland.PeekRect(d, r);
                    Check(peek.L == r.L && peek.R == r.R && peek.T == 0 && peek.H <= 3, "edge peek of the wide island" + at);
                }
                // a second display left of the main one, at another scale
                var two = new DisplayInfo { Name = "B", Bounds = new PxRect(-2560, 0, 0, 1440), Work = new PxRect(-2560, 0, 0, 1400), Scale = 1.5 };
                double w2 = PillMusic.WidthDip(true, 1.5), h2 = CompactIsland.HeightDip(1.5);
                PxRect s2 = IslandLayout.ShellRect(two, new Anchor(-5, 9, Align.Center), w2, h2, null);
                Check(two.Work.Contains(s2) && s2.R == 0, "second display: stays on its own display " + s2);
                Eq(s2.W, 196, "second display at 150 %: 196 px wide");
            });

            Run("pill music: when the loudness is read", () =>
            {
                var n = new PillNeeds { Playing = true, Visible = true, Bars = true, Sway = false };
                Check(n.Sample, "wide look playing on screen: read");
                n.Bars = false; n.Sway = true;
                Check(n.Sample, "the sprout sways: read");
                n.Sway = false;
                Check(!n.Sample, "nothing moves with it (cover look, sway off): never read");
                n.Sway = true; n.Playing = false;
                Check(!n.Sample, "paused: never read");
                n.Playing = true; n.Visible = false;
                Check(!n.Sample, "dashboard open, card up, tucked away or hidden: never read");
                n.Visible = true; n.Game = true;
                Check(!n.Sample, "a game is open: never read, nothing moves");
                n.Game = false; n.Reduced = true;
                Check(!n.Sample, "reduced motion: never read");
                n.Reduced = false;
                Check(n.Sample, "all clear again: read");
                Check(PillMotion.MaxRate <= 15 && 1000.0 / PillMotion.SampleMs <= 15, "at most 15 readings a second");
            });
        }
    }
}
