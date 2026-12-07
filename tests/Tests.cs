using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using ForestFocus.Audio;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        private static int _pass, _fail;
        private static readonly List<string> Failures = new List<string>();

        private static void Check(bool cond, string what)
        {
            if (cond) _pass++;
            else { _fail++; Failures.Add(what); Console.WriteLine("    FAIL: " + what); }
        }

        private static void Near(TimeSpan actual, TimeSpan expected, TimeSpan tol, string what)
        {
            bool ok = Math.Abs((actual - expected).TotalMilliseconds) <= tol.TotalMilliseconds;
            Check(ok, what + " (expected " + expected + ", got " + actual + ")");
        }

        private static void Eq<T>(T actual, T expected, string what)
        {
            Check(EqualityComparer<T>.Default.Equals(actual, expected), what + " (expected " + expected + ", got " + actual + ")");
        }

        private static void Run(string name, Action a)
        {
            Console.WriteLine("  " + name);
            try { a(); }
            catch (Exception ex) { _fail++; Failures.Add(name + " threw " + ex); Console.WriteLine("    EXCEPTION: " + ex); }
        }

        // ====================================================================== multi-display (SIMULATED monitors)

        private struct Size { public double W, H; public Size(double w, double h) { W = w; H = h; } }

        private sealed class FakeSound : ISoundSink
        {
            public readonly List<SoundEvent> Played = new List<SoundEvent>();
            public bool Play(SoundEvent e, bool preview) { Played.Add(e); return true; }
            public int Count(SoundEvent e) { return Played.Count(x => x == e); }
        }

        private sealed class FakeView : IIslandView
        {
            private readonly IslandState _state = new IslandState();
            private readonly TimerEngine _engine;
            public FakeView(string key, TimerEngine e) { DisplayKey = key; _engine = e; }
            public string DisplayKey { get; private set; }
            public IslandState State { get { return _state; } }
            public int Breaks, Messages, Ends, Refreshes;
            public bool LastSawPaused;
            public CardKind LastMessage;
            public void ShowBreak() { Breaks++; _state.ShowBreak(); }
            public void ShowMessage(CardKind kind, string t, string s, double secs) { Messages++; LastMessage = kind; _state.ShowMessage(kind, DateTime.UtcNow.AddSeconds(secs)); }
            public void EndBreakCard() { Ends++; if (_state.CardIsBreak) _state.EndCard(); }
            public void Refresh() { Refreshes++; LastSawPaused = _engine.IsPaused; }
        }

        private static DisplayInfo Disp(string name, int l, int t, int r, int b, double scale, int taskbar, bool primary)
        {
            return new DisplayInfo { Name = name, Key = "key-" + name, Bounds = new PxRect(l, t, r, b), Work = new PxRect(l, t, r, b - (int)(taskbar * scale)), Scale = scale, Primary = primary };
        }

        /// <summary>A copy of the real layout measured on this PC (3 displays, 250% / 100% / 225%).</summary>
        private static List<DisplayInfo> RealLayout()
        {
            return new List<DisplayInfo>
            {
                Disp("DISPLAY1", 0, 0, 3840, 2400, 2.5, 48, true),
                Disp("DISPLAY6", 3840, 2124, 5760, 3204, 1.0, 48, false),
                Disp("DISPLAY10", 3624, 3204, 5984, 4844, 2.25, 48, false),
            };
        }

        // ====================================================================== compact island (SIMULATED monitors)

        private static void CompactIslandTests()
        {
            // The real layout and HeyClicky island measured on this PC (physical px), used as a simulation.
            var laptop = Disp("DISPLAY1", -3840, -2124, 0, 276, 2.5, 48, false);
            var samsung = Disp("DISPLAY6", 0, 0, 1920, 1080, 1.0, 48, true);
            var tablet = Disp("DISPLAY10", -216, 1080, 2144, 2720, 2.25, 0, false);
            var hcTablet = new PxRect(897, 1090, 1030, 1106);   // 133 x 16 px, measured on screen
            var hcSamsung = new PxRect(886, 11, 1034, 29);     // 148 x 18 px (size measured earlier at 100 %), centred on this 1920 px display
            var notchTablet = new PxRect(41, 1080, 1886, 2540);

            Run("SIM compact island: 32-42 x 22-28 physical px at every scaling", () =>
            {
                foreach (double s in new[] { 1.0, 1.25, 1.5, 1.75, 2.0, 2.25, 2.5, 3.0, 3.5 })
                {
                    int w = CompactIsland.WidthPx(s), h = CompactIsland.HeightPx(s);
                    Check(w >= 32 && w <= 42, "width " + w + " px at " + s * 100 + "%");
                    Check(h >= 22 && h <= 28, "height " + h + " px at " + s * 100 + "%");
                    Check(w > h, "wider than tall at " + s * 100 + "%");
                    var d = Disp("S", 0, 0, (int)(1600 * s), (int)(900 * s), s, 48, true);
                    PxRect shell = IslandLayout.ShellRect(d, CompactIsland.Centre(d), CompactIsland.WidthDip(s), CompactIsland.HeightDip(s), null);
                    Eq(shell.W, w, "DIP size maps back to exactly " + w + " px wide at " + s * 100 + "%");
                    Eq(shell.H, h, "DIP size maps back to exactly " + h + " px tall at " + s * 100 + "%");
                }
                Eq(CompactIsland.WidthPx(1.0) + "x" + CompactIsland.HeightPx(1.0), "35x22", "Samsung 100% size");
                Eq(CompactIsland.WidthPx(2.5) + "x" + CompactIsland.HeightPx(2.5), "40x25", "laptop 250% size");
                Check(CompactIsland.WidthPx(2.25) <= hcTablet.W / 3, "much smaller than HeyClicky's island (no second giant widget)");
            });

            Run("SIM hit region: collapsed window == visible capsule (no invisible margin)", () =>
            {
                foreach (DisplayInfo d in new[] { laptop, samsung, tablet })
                {
                    PxRect shell = IslandLayout.ShellRect(d, CompactIsland.Centre(d), CompactIsland.WidthDip(d.Scale), CompactIsland.HeightDip(d.Scale), null);
                    PxRect win = IslandLayout.WindowRect(shell, 0, d.Scale);
                    Check(win.L == shell.L && win.T == shell.T && win.R == shell.R && win.B == shell.B, d.Name + ": window rect equals capsule");
                    Check(win.W * win.H <= 42 * 28, d.Name + ": input-blocking area <= 42x28 px (" + win.W + "x" + win.H + ")");
                    double cy = shell.CenterY, cx = shell.CenterX;
                    Check(!win.Contains(shell.L - 1, cy) && !win.Contains(shell.R, cy) && !win.Contains(cx, shell.B) && !win.Contains(cx, shell.T - 1),
                          d.Name + ": 1 px outside the capsule is not ours (browser tabs stay clickable)");
                }
            });

            Run("SIM placement beside HeyClicky: 8-12 px gap, tops aligned, no overlap (225% and 100%)", () =>
            {
                foreach (var pair in new[] { Tuple.Create(tablet, hcTablet), Tuple.Create(samsung, hcSamsung) })
                {
                    DisplayInfo d = pair.Item1; PxRect isl = pair.Item2;
                    HomeKind k;
                    Anchor a = CompactIsland.Home(d, null, isl, null, out k);
                    Eq(k, HomeKind.BesideHeyClicky, d.Name + ": home is beside HeyClicky");
                    PxRect shell = IslandLayout.ShellRect(d, a, CompactIsland.WidthDip(d.Scale), CompactIsland.HeightDip(d.Scale), isl);
                    int gap = shell.L - isl.R;
                    Check(gap >= 8 && gap <= 12, d.Name + ": gap " + gap + " px");
                    Eq(shell.T, isl.T, d.Name + ": tops aligned");
                    Check(!shell.Intersects(isl), d.Name + ": never overlaps HeyClicky");
                    Check(d.Bounds.Contains(shell), d.Name + ": inside its display");
                }
            });

            Run("SIM home fallbacks: clear of HeyClicky's notch, then top centre; per display only", () =>
            {
                HomeKind k;
                Anchor a = CompactIsland.Home(tablet, null, null, notchTablet, out k);
                Eq(k, HomeKind.ClearOfNotch, "HeyClicky present but island unknown -> clear of notch");
                PxRect shell = IslandLayout.ShellRect(tablet, a, CompactIsland.WidthDip(2.25), CompactIsland.HeightDip(2.25), notchTablet);
                Check(shell.L >= notchTablet.R + 8 && !shell.Intersects(notchTablet), "fallback never covers HeyClicky's reserved notch area");
                a = CompactIsland.Home(laptop, null, hcTablet, notchTablet, out k);
                Eq(k, HomeKind.TopCentre, "laptop (HeyClicky is on another display) -> top centre");
                shell = IslandLayout.ShellRect(laptop, a, CompactIsland.WidthDip(2.5), CompactIsland.HeightDip(2.5), null);
                Check(Math.Abs(shell.CenterX - laptop.Bounds.CenterX) <= 1, "top centre is centred");
                Check(shell.T - laptop.Bounds.T <= 16, "hugs the top edge");
                var p = new DisplayPlacement();
                CompactIsland.SaveHome(tablet, p, new Anchor(1500, 1100, Align.Left));
                a = CompactIsland.Home(tablet, p, hcTablet, notchTablet, out k);
                Eq(k, HomeKind.Saved, "saved home wins over automatic");
                Check(a.X == 1500 && a.Y == 1100, "saved home restored exactly");
                var moved = Disp("DISPLAY10", 784, 1080, 3144, 2720, 2.25, 0, false); // display re-arranged 1000 px right
                a = CompactIsland.Home(moved, p, null, null, out k);
                Check(a.X == 2500 && a.Y == 1100, "saved home is relative to its display (survives re-arranging)");
                Anchor far = new Anchor(-99999, -99999, Align.Left);
                Anchor clamped = IslandLayout.ClampAnchor(tablet, far, CompactIsland.WidthDip(2.25), CompactIsland.HeightDip(2.25));
                PxRect cs = IslandLayout.ShellRect(tablet, clamped, CompactIsland.WidthDip(2.25), CompactIsland.HeightDip(2.25), null);
                Check(tablet.Bounds.Contains(cs), "a stale off-screen home is clamped back onto its display");
            });

            Run("SIM edge peek: only a thin sliver at the very top edge", () =>
            {
                foreach (DisplayInfo d in new[] { laptop, samsung, tablet })
                {
                    PxRect shell = IslandLayout.ShellRect(d, CompactIsland.Centre(d), CompactIsland.WidthDip(d.Scale), CompactIsland.HeightDip(d.Scale), null);
                    PxRect peek = CompactIsland.PeekRect(d, shell);
                    Check(peek.T == d.Bounds.T && peek.H >= 3 && peek.H <= 5, d.Name + ": sliver " + peek.H + " px at the top edge");
                    Check(peek.L == shell.L && peek.R == shell.R, d.Name + ": same width as the capsule");
                }
            });

            Run("Settings: compact-island options default off; old files load; home survives save/load", () =>
            {
                var s = new AppSettings();
                Check(!s.ProgressHint && !s.EdgePeek, "progress hint and edge peek are off by default");
                string dir = Path.Combine(Path.GetTempPath(), "FFCompact_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    string f = Path.Combine(dir, "settings.json");
                    File.WriteAllText(f, "{\"WorkMinutes\":25,\"Displays\":{\"k\":{\"Custom\":true,\"OffsetX\":10,\"OffsetY\":2,\"Align\":\"Left\",\"Expanded\":false}}}");
                    AppSettings old = JsonStore.Load<AppSettings>(f);
                    Check(old != null && old.WorkMinutes == 25 && !old.EdgePeek && !old.ProgressHint, "pre-update settings file loads with new defaults");
                    Check(old.Displays["k"].Custom && !old.Displays["k"].HasHome, "old placement has no home");
                    var p = old.Displays["k"];
                    p.HasHome = true; p.HomeOffsetX = 123; p.HomeOffsetY = 4; p.HomeAlign = "Left";
                    JsonStore.Save(f, old);
                    AppSettings back = JsonStore.Load<AppSettings>(f);
                    Check(back.Displays["k"].HasHome && back.Displays["k"].HomeOffsetX == 123, "home saved and reloaded");
                }
                finally { try { Directory.Delete(dir, true); } catch { } }
            });

            Run("SIM right-click home is per display and never touches the timer", () =>
            {
                var c = new ManualClock(); var e = new TimerEngine(c);
                e.Start(); c.Advance(TimeSpan.FromMinutes(7)); e.Tick();
                TimeSpan before = e.Remaining(); bool paused = e.IsPaused; Phase ph = e.Phase;
                var placements = new Dictionary<string, DisplayPlacement> { { "a", new DisplayPlacement { Custom = true, OffsetX = 50 } }, { "b", new DisplayPlacement { Custom = true, OffsetX = 70 } } };
                HomeKind k;
                CompactIsland.Home(samsung, placements["a"], hcSamsung, null, out k); // what the right-click handler computes
                Check(placements["b"].OffsetX == 70 && placements["a"].OffsetX == 50, "computing a home changes no saved placement");
                Check(e.Remaining() == before && e.IsPaused == paused && e.Phase == ph, "timer untouched");
            });
        }

        private static void MultiDisplayTests()
        {
            Run("SIM multi-display: 3 islands share ONE engine; break blooms everywhere; ONE sound per event", () =>
            {
                var c = new ManualClock(); var e = new TimerEngine(c); var snd = new FakeSound();
                var hub = new IslandHub(e, snd, null, () => new AppSettings());
                var views = new[] { new FakeView("a", e), new FakeView("b", e), new FakeView("c", e) };
                foreach (FakeView v in views) hub.AddView(v);
                e.Start();
                Eq(snd.Count(SoundEvent.SessionStart), 1, "one start chime");
                for (int cycle = 0; cycle < 5; cycle++)
                {
                    c.Advance(TimeSpan.FromMinutes(20)); e.Tick();
                    Check(views.All(v => v.State.Mode == IslandMode.Card && v.State.CardIsBreak), "all islands in break card (cycle " + cycle + ")");
                    c.Advance(TimeSpan.FromSeconds(20)); e.Tick();
                    Check(views.All(v => v.State.Card == CardKind.Done || v.State.Card == CardKind.Milestone), "all islands show the completion card");
                }
                Eq(snd.Count(SoundEvent.IntervalComplete), 5, "5 break chimes for 5 breaks (not 15)");
                Eq(snd.Count(SoundEvent.BreakComplete) + snd.Count(SoundEvent.HourMilestone), 5 + (snd.Count(SoundEvent.HourMilestone) > 0 ? 0 : 0), "one completion sound per break");
                Check(views.All(v => v.Breaks == 5), "each island bloomed exactly 5 times");
                Eq(snd.Played.Count, 1 + 5 + 5, "total sounds = start + 5 + 5");
            });

            Run("SIM multi-display: pause/resume from any island shows on every island immediately", () =>
            {
                var c = new ManualClock(); var e = new TimerEngine(c); var hub = new IslandHub(e, new FakeSound(), null, () => new AppSettings());
                var views = new[] { new FakeView("a", e), new FakeView("b", e), new FakeView("c", e) };
                foreach (FakeView v in views) hub.AddView(v);
                e.Start(); c.Advance(TimeSpan.FromMinutes(3));
                e.Pause(); // pressed on "monitor 2" - every view is a view of the same engine
                Check(views.All(v => v.LastSawPaused), "every island refreshed while paused");
                TimeSpan rem = e.Remaining();
                c.Advance(TimeSpan.FromMinutes(10)); e.Tick();
                Near(e.Remaining(), rem, Zero, "one timer, frozen");
                e.Resume();
                Check(views.All(v => !v.LastSawPaused), "every island refreshed after resume");
            });

            Run("SIM multi-display: dashboards expand independently; break card returns each to its own state", () =>
            {
                var c = new ManualClock(); var e = new TimerEngine(c); var hub = new IslandHub(e, new FakeSound(), null, () => new AppSettings());
                var a = new FakeView("a", e); var b = new FakeView("b", e);
                hub.AddView(a); hub.AddView(b);
                e.Start();
                a.State.OpenDash();
                Eq(a.State.Mode, IslandMode.Dash, "a open"); Eq(b.State.Mode, IslandMode.Pill, "b untouched");
                c.Advance(TimeSpan.FromMinutes(20)); e.Tick();
                Check(a.State.Mode == IslandMode.Card && b.State.Mode == IslandMode.Card, "both bloom for the break");
                c.Advance(TimeSpan.FromSeconds(20)); e.Tick();
                DateTime later = DateTime.UtcNow.AddSeconds(10);
                a.State.Tick(later, false, false, false, 12, DateTime.MaxValue);
                b.State.Tick(later, false, false, false, 12, DateTime.MaxValue);
                Eq(a.State.Mode, IslandMode.Dash, "a back to its dashboard");
                Eq(b.State.Mode, IslandMode.Pill, "b back to its pill");
                Check(a.State.Tick(DateTime.UtcNow.AddSeconds(30), false, false, true, 12, DateTime.UtcNow), "auto-collapse only after the mouse left a");
                Eq(a.State.Mode, IslandMode.Pill, "a collapsed");
            });

            Run("SIM display connect / disconnect / mirrored outputs", () =>
            {
                List<DisplayInfo> one = IslandLayout.Normalize(new[] { Disp("D1", 0, 0, 1920, 1080, 1, 48, true) });
                List<DisplayInfo> three = IslandLayout.Normalize(RealLayout());
                List<DisplayInfo> add, keep; List<string> remove;
                IslandLayout.Reconcile(one.Select(d => d.Key), three, out add, out remove, out keep);
                Eq(add.Count, 3, "docking: 3 new (key of D1 differs from DISPLAY1)");
                IslandLayout.Reconcile(three.Select(d => d.Key), three.Take(1).ToList(), out add, out remove, out keep);
                Check(add.Count == 0 && remove.Count == 2 && keep.Count == 1, "undocking removes exactly the two external islands");
                var mirrored = IslandLayout.Normalize(new[] { Disp("A", 0, 0, 1920, 1080, 1, 48, true), Disp("B", 0, 0, 1920, 1080, 1, 48, false) });
                Eq(mirrored.Count, 1, "mirrored outputs = one logical desktop = one island");
                var dupKeys = IslandLayout.Normalize(new[] { new DisplayInfo { Name = "X", Key = "same", Bounds = new PxRect(0, 0, 100, 100), Work = new PxRect(0, 0, 100, 100) },
                                                           new DisplayInfo { Name = "Y", Key = "same", Bounds = new PxRect(100, 0, 200, 100), Work = new PxRect(100, 0, 200, 100) } });
                Check(dupKeys[0].Key != dupKeys[1].Key, "keys made unique");
            });

            Run("SIM DPI + coordinates: mixed scaling, negative coordinates, everything inside the usable area", () =>
            {
                var layouts = new List<DisplayInfo>(RealLayout());
                layouts.Add(Disp("NEG", -2560, -400, 0, 1040, 1.25, 48, false));   // left of and above the primary
                layouts.Add(Disp("PORTRAIT", -1080, 1040, 0, 2960, 1.5, 48, false));
                foreach (DisplayInfo d in layouts)
                {
                    Anchor a = IslandLayout.DefaultAnchor(d, null, 30);
                    PxRect pill = IslandLayout.ShellRect(d, a, 124, 30, null);
                    Eq(pill.W, (int)Math.Round(124 * d.Scale), d.Name + " pill width in px follows DPI");
                    Check(d.Work.Contains(pill), d.Name + " pill inside work area " + pill);
                    Check(Math.Abs(pill.CenterX - d.Bounds.CenterX) <= 1, d.Name + " standalone island is top-centre");
                    Check(pill.T - d.Bounds.T <= (int)Math.Ceiling(6 * d.Scale), d.Name + " at the top edge");
                    foreach (Size sz in new[] { new Size(300, 300), new Size(372, 512) })
                    {
                        PxRect big = IslandLayout.ShellRect(d, a, sz.W, sz.H, null);
                        Check(d.Work.Contains(big), d.Name + " expansion " + sz.W + "x" + sz.H + " stays inside usable bounds " + big);
                        PxRect win = IslandLayout.WindowRect(big, 6, d.Scale);
                        Check(win.W * (double)win.H < 0.3 * d.Bounds.W * d.Bounds.H, d.Name + " window is never a fullscreen layer");
                    }
                    // relative placement survives the display moving (re-arranged desktop)
                    DisplayPlacement p = IslandLayout.ToPlacement(d, new Anchor(a.X + 40, a.Y + 7, Align.Center), true);
                    var moved = Disp(d.Name, d.Bounds.L + 500, d.Bounds.T - 300, d.Bounds.R + 500, d.Bounds.B - 300, d.Scale, 48, false);
                    Anchor back = IslandLayout.FromPlacement(moved, p);
                    Check(Math.Abs(back.X - (a.X + 40 + 500)) < 0.01 && Math.Abs(back.Y - (a.Y + 7 - 300)) < 0.01, d.Name + " per-display position follows the display");
                }
                Check(IslandLayout.DisplayAt(layouts, -100, -100).Name == "NEG", "point lookup with negative coordinates");
                Check(IslandLayout.DisplayAt(layouts, 99999, 99999) != null, "far-away point maps to nearest display");
            });

            Run("SIM beside HeyClicky: right of its island, 8-12 px gap, tops aligned, never overlapping", () =>
            {
                DisplayInfo d = RealLayout()[0];
                var island = new PxRect(1846, 11, 1994, 29); // measured on this PC
                Anchor a = IslandLayout.DefaultAnchor(d, island, 30);
                Eq(a.Align, Align.Left, "grows to the right, away from HeyClicky");
                PxRect pill = IslandLayout.ShellRect(d, a, 124, 30, island);
                int gap = pill.L - island.R;
                Check(gap >= 8 && gap <= 12, "gap " + gap + " px");
                Eq(pill.T, island.T, "tops aligned");
                foreach (Size sz in new[] { new Size(60, 28), new Size(124, 30), new Size(186, 30), new Size(300, 320), new Size(372, 512) })
                {
                    PxRect s = IslandLayout.ShellRect(d, a, sz.W, sz.H, island);
                    Check(!s.Intersects(island), "size " + sz.W + "x" + sz.H + " never overlaps HeyClicky");
                    Eq(s.L, pill.L, "left edge stays put while it grows (no drift)");
                }
                Eq(IslandLayout.GapPx(1.0), 8, "gap @100%"); Eq(IslandLayout.GapPx(2.25), 10, "gap @225%"); Eq(IslandLayout.GapPx(3.5), 12, "gap @350%");
                // a dragged island overlapping HeyClicky is pushed clear of it
                PxRect pushed = IslandLayout.ShellRect(d, new Anchor(1920, 5, Align.Center), 124, 30, island);
                Check(!pushed.Intersects(island), "dragged onto HeyClicky -> pushed beside it " + pushed);
            });

            Run("SIM fallback placement without HeyClicky / undetectable island", () =>
            {
                List<DisplayInfo> ds = RealLayout();
                var island = new PxRect(1846, 11, 1994, 29);
                Anchor other = IslandLayout.DefaultAnchor(ds[1], island, 30); // HeyClicky lives on DISPLAY1, not here
                Eq(other.Align, Align.Center, "other display: standalone top-centre island");
                Anchor clear = IslandLayout.ClearOfNotchAnchor(ds[0], new PxRect(895, 0, 2945, 2200));
                PxRect s = IslandLayout.ShellRect(ds[0], clear, 124, 30, new PxRect(895, 0, 2945, 2200));
                Check(s.L > 2945, "unknown island: stays right of HeyClicky's whole notch area " + s);
                // stale saved position from a bigger monitor is clamped back on-screen (no orphans)
                var p = new DisplayPlacement { Custom = true, OffsetX = 9000, OffsetY = 5000, Align = "Center" };
                Anchor clamped = IslandLayout.ClampAnchor(ds[1], IslandLayout.FromPlacement(ds[1], p), 124, 30);
                Check(ds[1].Work.Contains(IslandLayout.ShellRect(ds[1], clamped, 124, 30, null)), "orphaned position clamped inside the display");
            });

            Run("SIM HeyClicky island detection (synthetic screen strips)", () =>
            {
                int w = 400, h = 70;
                Func<byte, byte[]> bg = v => Enumerable.Repeat(v, w * h).ToArray();
                Action<byte[], int, int, int, int, byte> fill = (img, l, t, r, b, v) => { for (int y = t; y < b; y++) for (int x = l; x < r; x++) img[y * w + x] = v; };
                byte[] s1 = bg(25); fill(s1, 0, 0, w, 10, 117); fill(s1, 165, 10, 235, 29, 0); // like the real capture: dark title bar (25), black island
                PxRect f;
                Check(IslandLayout.FindDarkCapsule(s1, w, h, out f) && f.L == 165 && f.R == 235 && f.T == 10 && f.B == 29, "found on dark title bar " + f);
                byte[] s2 = bg(0);
                Check(!IslandLayout.FindDarkCapsule(s2, w, h, out f), "black wallpaper -> refuses to guess");
                byte[] s3 = bg(200); fill(s3, 60, 5, 340, 60, 0);
                Check(!IslandLayout.FindDarkCapsule(s3, w, h, out f), "huge dark area (expanded panel) -> refuses");
                byte[] s4 = bg(120); fill(s4, 170, 8, 230, 24, 0); fill(s4, 240, 8, 300, 30, 255 /* our own pill, masked */);
                Check(IslandLayout.FindDarkCapsule(s4, w, h, out f) && f.R == 230, "our masked pill is never mistaken for HeyClicky");
                byte[] s5 = bg(150);
                Check(!IslandLayout.FindDarkCapsule(s5, w, h, out f), "nothing there -> not found");
            });
        }

        private static TimerEngine NewEngine(ManualClock c, List<EngineEventKind> log)
        {
            var e = new TimerEngine(c);
            e.Event += k => log.Add(k);
            return e;
        }

        private static int Count(List<EngineEventKind> log, EngineEventKind k) { return log.Count(x => x == k); }

        private static readonly TimeSpan Zero = TimeSpan.Zero;
        private static readonly TimeSpan Ms1 = TimeSpan.FromMilliseconds(1);

        private static int Main(string[] args)
        {
            bool audio = args.Contains("--audio");
            string tmp = Path.Combine(Path.GetTempPath(), "ForestFocusTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            Console.WriteLine("Forest Focus automated tests");

            Run("start: countdown at full length, stopwatch at zero", () =>
            {
                var c = new ManualClock(); var log = new List<EngineEventKind>(); var e = NewEngine(c, log);
                Check(e.Start(), "start returns true");
                Check(!e.Start(), "second start ignored (no duplicate session)");
                Eq(e.Phase, Phase.Work, "phase");
                Near(e.Remaining(), TimeSpan.FromMinutes(20), Zero, "remaining");
                Near(e.StudyTime(), Zero, Zero, "study");
                Eq(Count(log, EngineEventKind.SessionStarted), 1, "one SessionStarted");
            });

            Run("pause preserves exact remaining time; resume continues", () =>
            {
                var c = new ManualClock(); var log = new List<EngineEventKind>(); var e = NewEngine(c, log);
                e.Start();
                c.Advance(TimeSpan.FromSeconds(630.25)); e.Tick();
                e.Pause();
                c.Advance(TimeSpan.FromHours(3)); e.Tick(); e.Tick();
                Near(e.Remaining(), TimeSpan.FromSeconds(1200 - 630.25), Zero, "remaining frozen while paused");
                Near(e.StudyTime(), TimeSpan.FromSeconds(630.25), Zero, "study frozen while paused");
                Check(!e.Pause(), "double pause ignored");
                e.Resume();
                c.Advance(TimeSpan.FromSeconds(100)); e.Tick();
                Near(e.Remaining(), TimeSpan.FromSeconds(1200 - 730.25), Zero, "remaining after resume");
                Near(e.StudyTime(), TimeSpan.FromSeconds(730.25), Zero, "study after resume");
                Eq(Count(log, EngineEventKind.Paused), 1, "one Paused event");
            });

            Run("20 min -> 20 s -> 20 min transition with exact boundaries", () =>
            {
                var c = new ManualClock(); var log = new List<EngineEventKind>(); var e = NewEngine(c, log);
                e.Start();
                c.Advance(TimeSpan.FromMinutes(20) - Ms1); e.Tick();
                Eq(e.Phase, Phase.Work, "still work 1 ms before boundary");
                c.Advance(TimeSpan.FromMilliseconds(400)); e.Tick();
                Eq(e.Phase, Phase.Break, "break after boundary");
                Eq(Count(log, EngineEventKind.WorkCompleted), 1, "WorkCompleted once");
                Eq(Count(log, EngineEventKind.BreakStarted), 1, "BreakStarted once");
                Near(e.StudyTime(), TimeSpan.FromMinutes(20), Zero, "study exactly 20:00 (break not counted as study)");
                Near(e.Remaining(), TimeSpan.FromSeconds(20) - TimeSpan.FromMilliseconds(399), Zero, "break started at boundary (no drift)");
                for (int i = 0; i < 50; i++) e.Tick();
                Eq(Count(log, EngineEventKind.BreakStarted), 1, "repeated ticks never duplicate the reminder");
                c.Advance(TimeSpan.FromSeconds(20)); e.Tick();
                Eq(e.Phase, Phase.Work, "auto-started next work interval");
                Eq(e.BreaksCompleted, 1, "break counted");
                Eq(Count(log, EngineEventKind.BreakCompleted), 1, "BreakCompleted once");
                Near(e.Remaining(), TimeSpan.FromMinutes(20) - TimeSpan.FromMilliseconds(399), Zero, "next interval anchored to break end");
                Near(e.BreakTime(), TimeSpan.FromSeconds(20), Zero, "break time kept separately");
            });

            Run("100 accelerated cycles (2 s work / 1 s break, 250 ms ticks): no drift, no duplicates", () =>
            {
                var c = new ManualClock(); var log = new List<EngineEventKind>(); var e = NewEngine(c, log);
                e.WorkDuration = TimeSpan.FromSeconds(2); e.BreakDuration = TimeSpan.FromSeconds(1);
                e.Grace = TimeSpan.FromMilliseconds(500); e.MilestoneInterval = TimeSpan.FromSeconds(20);
                e.Start();
                var rnd = new Random(7);
                for (int i = 0; i < 1200; i++) // 300 s
                {
                    c.Advance(TimeSpan.FromMilliseconds(250 + rnd.Next(-30, 30)));
                    e.Tick();
                    if (c.Now >= TimeSpan.FromHours(1) + TimeSpan.FromSeconds(300)) break;
                }
                int cycles = e.BreaksCompleted;
                Check(cycles >= 98 && cycles <= 100, "about 100 cycles in 300 s, got " + cycles);
                Eq(Count(log, EngineEventKind.WorkCompleted), e.IntervalsCompleted, "WorkCompleted events == intervals");
                Eq(Count(log, EngineEventKind.BreakStarted), e.IntervalsCompleted, "one break per interval");
                Eq(Count(log, EngineEventKind.BreakCompleted), cycles, "BreakCompleted events == breaks");
                TimeSpan elapsed = c.Now - TimeSpan.FromHours(1);
                Near(e.StudyTime() + e.BreakTime(), elapsed, TimeSpan.FromMilliseconds(1), "study + break == wall time (no gaps/overlaps)");
                Near(e.BreakTime(), TimeSpan.FromSeconds(cycles) + (e.Phase == Phase.Break ? e.PhaseElapsed() : Zero), TimeSpan.FromMilliseconds(1), "break time exact");
                Eq(Count(log, EngineEventKind.MilestoneReached), (int)(e.StudyTime().Ticks / e.MilestoneInterval.Ticks), "one milestone per 20 s of study");
            });

            Run("frozen app / long gap: one transition only, no reminder backlog", () =>
            {
                var c = new ManualClock(); var log = new List<EngineEventKind>(); var e = NewEngine(c, log);
                e.Start();
                c.Advance(TimeSpan.FromMinutes(95)); // nearly 4 intervals' worth
                e.Tick(); e.Tick(); e.Tick();
                Eq(Count(log, EngineEventKind.BreakStarted), 1, "only one break triggered");
                Eq(e.Phase, Phase.Break, "in break");
                Near(e.Remaining(), TimeSpan.FromSeconds(20), Zero, "late break starts now with full length");
            });

            Run("pause during break freezes the 20 s countdown", () =>
            {
                var c = new ManualClock(); var log = new List<EngineEventKind>(); var e = NewEngine(c, log);
                e.Start(); c.Advance(TimeSpan.FromMinutes(20)); e.Tick();
                c.Advance(TimeSpan.FromSeconds(7)); e.Tick();
                e.Pause(); c.Advance(TimeSpan.FromMinutes(5)); e.Tick();
                Near(e.Remaining(), TimeSpan.FromSeconds(13), Zero, "13 s left");
                Eq(e.Phase, Phase.Break, "still break");
                e.Resume(); c.Advance(TimeSpan.FromSeconds(13)); e.Tick();
                Eq(e.Phase, Phase.Work, "break done after resume");
                Near(e.StudyTime(), TimeSpan.FromMinutes(20), Zero, "paused time not counted");
            });

            Run("reset: predictable full interval, study kept, break cancelled", () =>
            {
                var c = new ManualClock(); var log = new List<EngineEventKind>(); var e = NewEngine(c, log);
                e.Start(); c.Advance(TimeSpan.FromMinutes(12)); e.Tick();
                e.ResetInterval();
                Near(e.Remaining(), TimeSpan.FromMinutes(20), Zero, "full interval after reset");
                Near(e.StudyTime(), TimeSpan.FromMinutes(12), Zero, "study kept");
                e.Pause(); e.ResetInterval();
                Check(e.IsPaused, "reset keeps paused state");
                e.Resume();
                c.Advance(TimeSpan.FromMinutes(20)); e.Tick();
                Eq(e.Phase, Phase.Break, "break");
                e.ResetInterval();
                Eq(e.Phase, Phase.Work, "reset during break returns to work");
                Eq(e.BreaksCompleted, 0, "cancelled break not counted");
            });

            Run("break now / skip break", () =>
            {
                var c = new ManualClock(); var log = new List<EngineEventKind>(); var e = NewEngine(c, log);
                e.Start(); c.Advance(TimeSpan.FromMinutes(5)); e.Pause();
                Check(e.BreakNow(), "break now from paused");
                Check(!e.IsPaused && e.Phase == Phase.Break, "running break");
                Check(e.LastBreakWasManual, "manual flag");
                Eq(e.IntervalsCompleted, 0, "partial interval not counted");
                Check(!e.BreakNow(), "break now during break ignored");
                c.Advance(TimeSpan.FromSeconds(4));
                Check(e.SkipBreak(), "skip");
                Eq(e.BreaksCompleted, 0, "skipped break not counted");
                Eq(e.BreaksSkipped, 1, "skip counted separately");
                Near(e.Remaining(), TimeSpan.FromMinutes(20), Zero, "fresh interval after skip");
                Check(!e.SkipBreak(), "skip with no break ignored");
            });

            Run("end session stops everything; start again resets session counters", () =>
            {
                var c = new ManualClock(); var log = new List<EngineEventKind>(); var e = NewEngine(c, log);
                e.Start(); c.Advance(TimeSpan.FromMinutes(30)); e.Tick(); e.Tick();
                e.EndSession();
                Eq(e.Phase, Phase.Idle, "idle");
                TimeSpan s = e.StudyTime();
                c.Advance(TimeSpan.FromHours(2)); e.Tick();
                Near(e.StudyTime(), s, Zero, "no counting after end");
                e.Start();
                Near(e.StudyTime(), Zero, Zero, "new session from zero");
                Eq(Count(log, EngineEventKind.SessionEnded), 1, "SessionEnded once");
            });

            Run("fullscreen gate defers the break without duplicates", () =>
            {
                var c = new ManualClock(); var log = new List<EngineEventKind>(); var e = NewEngine(c, log);
                bool allow = false; e.BreakGate = () => allow;
                e.Start(); c.Advance(TimeSpan.FromMinutes(20)); e.Tick();
                Check(e.BreakPending && e.Phase == Phase.Work, "pending");
                for (int i = 0; i < 30; i++) { c.Advance(TimeSpan.FromSeconds(10)); e.Tick(); }
                Eq(Count(log, EngineEventKind.BreakDeferred), 1, "deferred once");
                Eq(e.IntervalsCompleted, 1, "interval counted once");
                allow = true; e.Tick();
                Eq(e.Phase, Phase.Break, "break starts when fullscreen ends");
                Near(e.Remaining(), TimeSpan.FromSeconds(20), Zero, "full break");
                Eq(Count(log, EngineEventKind.WorkCompleted), 1, "WorkCompleted once");
                Near(e.StudyTime(), TimeSpan.FromMinutes(25), Zero, "study continued while deferred");
            });

            Run("milestone at 60 min fires exactly once", () =>
            {
                var c = new ManualClock(); var log = new List<EngineEventKind>(); var e = NewEngine(c, log);
                e.Start();
                for (int i = 0; i < 4 * 60 * 21; i++) { c.Advance(TimeSpan.FromSeconds(1)); e.Tick(); }
                Eq(Count(log, EngineEventKind.MilestoneReached), 1, "one milestone in ~80 min of study");
                Eq(e.MilestonesReached, 1, "counter");
            });

            Run("idle auto-pause rewinds to last input", () =>
            {
                var c = new ManualClock(); var log = new List<EngineEventKind>(); var e = NewEngine(c, log);
                e.Start(); c.Advance(TimeSpan.FromMinutes(15)); e.Tick();
                e.Pause(PauseReason.Idle, c.Now - TimeSpan.FromMinutes(5));
                Near(e.StudyTime(), TimeSpan.FromMinutes(10), Zero, "idle minutes removed");
                Eq(e.PauseReason, PauseReason.Idle, "reason");
                e.Resume(); c.Advance(TimeSpan.FromMinutes(1)); e.Tick();
                Near(e.StudyTime(), TimeSpan.FromMinutes(11), Zero, "counts again after input");
            });

            Run("system pause on sleep/lock then resume (simulated events)", () =>
            {
                var c = new ManualClock(); var log = new List<EngineEventKind>(); var e = NewEngine(c, log);
                e.Start(); c.Advance(TimeSpan.FromMinutes(8)); e.Tick();
                e.Pause(PauseReason.System, null);
                c.Advance(TimeSpan.FromMinutes(45)); e.Tick(); // lock screen time
                Near(e.StudyTime(), TimeSpan.FromMinutes(8), Zero, "locked time not counted");
                e.Resume(); c.Advance(TimeSpan.FromMinutes(12)); e.Tick();
                Eq(e.Phase, Phase.Break, "interval completes on real active time only");
                Eq(Count(log, EngineEventKind.BreakStarted), 1, "single reminder after wake");
            });

            Run("shrinking the work interval mid-way triggers one break now", () =>
            {
                var c = new ManualClock(); var log = new List<EngineEventKind>(); var e = NewEngine(c, log);
                e.Start(); c.Advance(TimeSpan.FromMinutes(15)); e.Tick();
                e.WorkDuration = TimeSpan.FromMinutes(10); e.Tick(); e.Tick();
                Eq(Count(log, EngineEventKind.BreakStarted), 1, "one break");
                Near(e.Remaining(), TimeSpan.FromSeconds(20), Zero, "full break");
            });

            Run("UnbiasedClock is monotonic and tracks real time", () =>
            {
                var clk = new UnbiasedClock();
                TimeSpan a = clk.Now; var sw = Stopwatch.StartNew();
                TimeSpan prev = a; bool mono = true;
                while (sw.ElapsedMilliseconds < 1500) { TimeSpan n = clk.Now; if (n < prev) mono = false; prev = n; Thread.Sleep(5); }
                TimeSpan d = clk.Now - a;
                Check(mono, "never goes backwards");
                Check(Math.Abs(d.TotalMilliseconds - sw.ElapsedMilliseconds) < 60, "matches Stopwatch within 60 ms (" + d.TotalMilliseconds + " vs " + sw.ElapsedMilliseconds + ")");
            });

            Run("real-time accelerated run (1.5 s work / 0.5 s break) with 50 ms UI-like ticks", () =>
            {
                var log = new List<EngineEventKind>();
                var e = new TimerEngine(new UnbiasedClock());
                e.Event += k => log.Add(k);
                e.WorkDuration = TimeSpan.FromSeconds(1.5); e.BreakDuration = TimeSpan.FromSeconds(0.5);
                e.Grace = TimeSpan.FromMilliseconds(300);
                e.Start();
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 8100) { e.Tick(); Thread.Sleep(50); }
                Check(e.BreaksCompleted == 4, "4 complete cycles in 8.1 s (got " + e.BreaksCompleted + ")");
                Eq(Count(log, EngineEventKind.BreakStarted), e.IntervalsCompleted, "no duplicate breaks");
                Near(e.StudyTime() + e.BreakTime(), sw.Elapsed, TimeSpan.FromMilliseconds(80), "accounting matches wall time");
            });

            // ------------------------------------------------------------ statistics
            DateTime fakeNow = new DateTime(2026, 11, 14, 9, 0, 0);
            Func<DateTime> now = () => fakeNow;
            string statsPath = Path.Combine(tmp, "stats.json");

            Run("stats: delta flushing never double-counts", () =>
            {
                var s = new StatsStore(statsPath, now); s.Load();
                s.BeginSession();
                s.Flush(new SessionTotals { Study = 600, Intervals = 0 }, true);
                s.Flush(new SessionTotals { Study = 600, Intervals = 0 }, true);
                s.Flush(new SessionTotals { Study = 1500, Intervals = 1, Breaks = 1, BreakSecs = 20 }, true);
                Eq(s.StudyOn(fakeNow, 0), 1500.0, "today = 1500 s");
                Eq(s.DayOrEmpty(fakeNow).Breaks, 1, "breaks");
                s.Flush(new SessionTotals { Study = 1200, Intervals = 1, Breaks = 1, BreakSecs = 20 }, true); // idle rewind
                Eq(s.StudyOn(fakeNow, 0), 1200.0, "negative delta applied");
                Eq(s.AllTime(0), 1200.0, "all-time follows");
            });

            Run("stats: crash recovery keeps flushed time exactly once", () =>
            {
                var s2 = new StatsStore(statsPath, now); // simulates relaunch after crash (session still open on disk)
                int rec = s2.Load();
                Eq(rec, 1, "one open session recovered");
                Eq(s2.StudyOn(fakeNow, 0), 1200.0, "no time lost or doubled");
                Check(s2.Data.Sessions.All(x => !x.Open), "session closed");
                s2.BeginSession();
                s2.Flush(new SessionTotals { Study = 300 }, true);
                s2.EndSession(new SessionTotals { Study = 360 });
                var s3 = new StatsStore(statsPath, now); Eq(s3.Load(), 0, "nothing to recover after clean end");
                Eq(s3.StudyOn(fakeNow, 0), 1560.0, "1200 + 360");
                Eq(s3.Data.LongestSession, 1200.0, "longest session");
                Eq(s3.Data.Sessions.Count, 2, "two sessions");
            });

            Run("stats: midnight split, week and month totals", () =>
            {
                string p = Path.Combine(tmp, "stats2.json");
                DateTime t = new DateTime(2026, 11, 15, 23, 50, 0); // Sunday
                var s = new StatsStore(p, () => t); s.Load(); s.BeginSession();
                s.Flush(new SessionTotals { Study = 600 }, true);
                t = new DateTime(2026, 11, 16, 0, 10, 0); // Monday (new week)
                s.Flush(new SessionTotals { Study = 1800 }, true);
                Eq(s.StudyOn(new DateTime(2026, 11, 15), 0), 600.0, "sunday");
                Eq(s.StudyOn(new DateTime(2026, 11, 16), 0), 1200.0, "monday");
                Eq(s.WeekStudy(60), 1260.0, "week starts Monday + pending");
                Eq(s.MonthStudy(0), 1800.0, "month");
                Eq(s.AllTime(0), 1800.0, "all time");
                double[] last = s.LastDays(7, 0);
                Eq(last[6], 1200.0, "chart today"); Eq(last[5], 600.0, "chart yesterday");
            });

            Run("stats: corrupt file falls back to backup", () =>
            {
                File.WriteAllText(statsPath, "{ this is not json");
                var s = new StatsStore(statsPath, now); s.Load();
                Check(s.AllTime(0) > 0, "loaded from .bak");
            });

            Run("settings: round trip, defaults for missing fields, NaN placement", () =>
            {
                string p = Path.Combine(tmp, "settings.json");
                var a = new AppSettings { WorkMinutes = 25, Volume = 0.3, SoundTheme = "SoftMarimba" };
                JsonStore.Save(p, a);
                var b = JsonStore.Load<AppSettings>(p);
                Eq(b.WorkMinutes, 25, "work"); Eq(b.SoundTheme, "SoftMarimba", "theme");
                Check(double.IsNaN(b.AnchorX), "NaN anchor survives");
                File.WriteAllText(p, "{\"WorkMinutes\":30}");
                var c2 = JsonStore.Load<AppSettings>(p);
                Eq(c2.WorkMinutes, 30, "explicit value"); Eq(c2.BreakSeconds, 20, "missing -> default 20 s");
                Check(c2.SoundEnabled && c2.LaunchAtStartup == false, "sound on, startup off by default");
                c2.WorkMinutes = 0; c2.Volume = 4; c2.Normalize();
                Eq(c2.WorkMinutes, 1, "clamped"); Eq(c2.Volume, 1.0, "volume clamped");
            });

            // ------------------------------------------------------------ audio
            Run("audio: every theme x event renders soft, unclipped, short", () =>
            {
                foreach (SoundTheme th in Enum.GetValues(typeof(SoundTheme)))
                    foreach (SoundEvent ev in Enum.GetValues(typeof(SoundEvent)))
                    {
                        float[] s = SoundSynth.Render(th, ev);
                        string id = th + "/" + ev;
                        Check(s.All(x => !float.IsNaN(x) && !float.IsInfinity(x)), id + " finite");
                        double peak = SoundSynth.PeakOf(s);
                        Check(peak <= SoundSynth.TargetPeak + 1e-4 && peak > 0.3, id + " peak normalized (" + peak.ToString("0.000") + ")");
                        double secs = s.Length / (double)SoundSynth.SampleRate;
                        Check(secs > 0.4 && secs < 6.5, id + " length " + secs.ToString("0.00") + " s");
                        double early = 0; for (int i = 0; i < 44; i++) early = Math.Max(early, Math.Abs(s[i]));
                        Check(early < 0.12, id + " soft attack (first 1 ms peak " + early.ToString("0.000") + ")");
                        double tail = 0; for (int i = s.Length - 200; i < s.Length; i++) tail = Math.Max(tail, Math.Abs(s[i]));
                        Check(tail < 0.01, id + " clean release");
                        byte[] wav = SoundSynth.ToWav(s, 1.0);
                        Check(wav.Length == 44 + s.Length * 2 && wav[0] == 'R' && wav[8] == 'W', id + " wav");
                    }
            });

            Run("audio: no spam, mute, quiet hours", () =>
            {
                var svc = new SoundService { Volume = 0.0001 }; // effectively silent: nothing audible during tests
                svc.Enabled = false;
                Check(!svc.Play(SoundEvent.BreakComplete, false), "muted -> not played");
                svc.Enabled = true; svc.ShouldStayQuiet = () => true;
                Check(!svc.Play(SoundEvent.BreakComplete, false), "quiet hours -> not played");
                Eq(svc.SuppressedCount, 2, "suppressed count");
            });

            MultiDisplayTests();
            CompactIslandTests();

            MusicTests();

            NotesTests();

            CalendarTests();

            BatteryTests();

            RulesTests();

            LooksTests();

            TimeTests();

            SoundTests();

            ClipTests();

            PcTests();

            KeysTests();

            PillTests();

            DownloadsTests();

            ComfortsTests();

            BackdropTests();

            MotionTests();

            AgendaTests();

            ControlTests();

            GrabTests();

            ShelfTests();

            TextToolsTests();

            GameTests();

            if (audio)
            {
                Run("audio: real playback through the default output device (low volume)", () =>
                {
                    var svc = new SoundService { Volume = 0.45, Theme = SoundTheme.ForestChimes };
                    Check(svc.Play(SoundEvent.BreakComplete, false), "played");
                    Check(!svc.Play(SoundEvent.BreakComplete, false), "immediate repeat suppressed (no spam)");
                    Thread.Sleep(1800);
                    svc.Theme = SoundTheme.SoftMarimba;
                    Check(svc.Play(SoundEvent.SessionStart, false), "second sound plays (replaces, never overlaps)");
                    Thread.Sleep(1500);
                    svc.Dispose();
                });
            }

            try { Directory.Delete(tmp, true); } catch { }
            Console.WriteLine();
            Console.WriteLine("Passed checks: " + _pass + "   Failed checks: " + _fail);
            foreach (string f in Failures) Console.WriteLine("  - " + f);
            return _fail == 0 ? 0 : 1;
        }
    }
}
