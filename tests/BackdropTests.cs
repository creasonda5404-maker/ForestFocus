using System;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        /// <summary>Unit tests of "Desktop when tabbed out": which window counts, when the black backdrop is cleared and put back.</summary>
        private static void BackdropTests()
        {
            Run("Backdrop: only the known window of the known game counts", () =>
            {
                Check(GameBackdrop.IsKnown("ForzaFullscreenShadeWindow", "forzahorizon6"), "Forza Horizon 6");
                Check(GameBackdrop.IsKnown("ForzaFullscreenShadeWindow", "ForzaHorizon5"), "Forza Horizon 5, any letter case of the program");
                Check(!GameBackdrop.IsKnown("ForzaFullscreenShadeWindow", "notepad"), "the same class in another program is left alone");
                Check(!GameBackdrop.IsKnown("forzafullscreenshadewindow", "forzahorizon6"), "the class must match exactly");
                Check(!GameBackdrop.IsKnown("App", "forzahorizon6"), "the game's own window is never the backdrop");
                Check(!GameBackdrop.IsKnown(null, "forzahorizon6"), "no class");
                Check(!GameBackdrop.IsKnown("ForzaFullscreenShadeWindow", null), "no program name (it closed): left alone");
                Check(!GameBackdrop.IsKnown("ForzaFullscreenShadeWindow", ""), "empty program name");
            });

            Run("Backdrop: what is in front", () =>
            {
                const uint game = 100, own = 7;
                Eq(GameBackdrop.Classify(0, game, own, null, null, 0, true), BackdropFront.Nothing, "nothing in front");
                Eq(GameBackdrop.Classify(game, game, own, "forzahorizon6", "App", 0, true), BackdropFront.Game, "the game");
                Eq(GameBackdrop.Classify(own, game, own, "ForestFocus", "HwndWrapper", 0, true), BackdropFront.Neutral, "this app");
                Eq(GameBackdrop.Classify(5, game, own, "Discord", "Chrome_WidgetWin_1", 0, true), BackdropFront.Other, "a chat app");
                Eq(GameBackdrop.Classify(5, game, own, "explorer", "Progman", 0, true), BackdropFront.Other, "the desktop");
                Eq(GameBackdrop.Classify(5, game, own, "explorer", "WorkerW", 0, true), BackdropFront.Other, "the desktop (behind a wallpaper)");
                Eq(GameBackdrop.Classify(5, game, own, "explorer", "CabinetWClass", 0, true), BackdropFront.Other, "a folder");
                Eq(GameBackdrop.Classify(5, game, own, "explorer", "XamlExplorerHostIslandWindow", 0, true), BackdropFront.Neutral, "Alt+Tab's switcher");
                Eq(GameBackdrop.Classify(5, game, own, "explorer", "Shell_TrayWnd", 0, true), BackdropFront.Neutral, "the taskbar");
                Eq(GameBackdrop.Classify(5, game, own, "GameBar", "ApplicationFrameWindow", 0, true), BackdropFront.Neutral, "the Game Bar");
                Eq(GameBackdrop.Classify(5, game, own, "NVIDIA Overlay", "CEF-OSC-WIDGET", 0, true), BackdropFront.Neutral, "the NVIDIA overlay");
                Eq(GameBackdrop.Classify(5, game, own, "gameoverlayui64", "x", 0, true), BackdropFront.Neutral, "the Steam overlay, any letter case");
                Eq(GameBackdrop.Classify(5, game, own, "StartMenuExperienceHost", "Windows.UI.Core.CoreWindow", 0, true), BackdropFront.Neutral, "Start");
                Eq(GameBackdrop.Classify(5, game, own, "ShellExperienceHost", "Windows.UI.Core.CoreWindow", 0, true), BackdropFront.Neutral, "a flyout");
                Eq(GameBackdrop.Classify(5, game, own, "app", "x", 0x80, true), BackdropFront.Neutral, "a tool window");
                Eq(GameBackdrop.Classify(5, game, own, "app", "x", 0x08000000, true), BackdropFront.Neutral, "a window that never takes the keyboard");
                Eq(GameBackdrop.Classify(5, game, own, "Discord", "Chrome_WidgetWin_1", 0, false), BackdropFront.Neutral, "a window on the other display never folds the game");
                Eq(GameBackdrop.Classify(5, game, own, null, null, 0, true), BackdropFront.Other, "an unknown program on the game's display");
            });

            Run("Backdrop: cleared after a moment away, back when the game is in front", () =>
            {
                var t = new DateTime(2026, 12, 5, 20, 0, 0, DateTimeKind.Utc);
                var b = new GameBackdrop();
                Eq(b.Next(true, true, BackdropFront.Game, t), BackdropStep.None, "playing: nothing");
                Eq(b.Next(true, true, BackdropFront.Other, t.AddSeconds(1)), BackdropStep.None, "just tabbed out: wait");
                Eq(b.Next(true, true, BackdropFront.Other, t.AddSeconds(2)), BackdropStep.None, "1 s away: still waiting");
                Eq(b.Next(true, true, BackdropFront.Other, t.AddSeconds(2.5)), BackdropStep.Clear, "1.5 s away: clear");
                Check(b.Cleared, "cleared");
                Eq(b.Next(true, true, BackdropFront.Other, t.AddSeconds(3)), BackdropStep.None, "cleared once, not again");
                Eq(b.Next(true, true, BackdropFront.Neutral, t.AddSeconds(4)), BackdropStep.None, "this app or an overlay: stays cleared");
                Check(b.Cleared, "still cleared");
                Eq(b.Next(true, true, BackdropFront.Nothing, t.AddSeconds(5)), BackdropStep.None, "nothing in front: stays cleared");
                Eq(b.Next(true, true, BackdropFront.Game, t.AddSeconds(6)), BackdropStep.Restore, "back in the game: restore");
                Check(!b.Cleared, "restored");
                Eq(b.Next(true, true, BackdropFront.Game, t.AddSeconds(7)), BackdropStep.None, "restored once");
                Eq(b.Next(true, true, BackdropFront.Other, t.AddSeconds(8)), BackdropStep.None, "away again: wait again");
                Eq(b.Next(true, true, BackdropFront.Other, t.AddSeconds(9.6)), BackdropStep.Clear, "and clear again");
            });

            Run("Backdrop: a quick Alt+Tab, overlays and the switcher never fold the game", () =>
            {
                var t = new DateTime(2026, 12, 5, 20, 0, 0, DateTimeKind.Utc);
                var b = new GameBackdrop();
                Eq(b.Next(true, true, BackdropFront.Other, t), BackdropStep.None, "tabbed out");
                Eq(b.Next(true, true, BackdropFront.Game, t.AddSeconds(1)), BackdropStep.None, "straight back");
                Eq(b.Next(true, true, BackdropFront.Other, t.AddSeconds(2)), BackdropStep.None, "out again: the wait starts over");
                Eq(b.Next(true, true, BackdropFront.Other, t.AddSeconds(3)), BackdropStep.None, "1 s: not yet");
                Eq(b.Next(true, true, BackdropFront.Neutral, t.AddSeconds(3.4)), BackdropStep.None, "an overlay in between");
                Eq(b.Next(true, true, BackdropFront.Other, t.AddSeconds(3.8)), BackdropStep.None, "the wait started over after the overlay");
                Eq(b.Next(true, true, BackdropFront.Other, t.AddSeconds(5.3)), BackdropStep.Clear, "1.5 s after the overlay");
                var g = new GameBackdrop();
                for (int i = 0; i < 40; i++)
                    Eq(g.Next(true, true, BackdropFront.Neutral, t.AddSeconds(i)), BackdropStep.None, "the Game Bar open for a long time: nothing (" + i + ")");
                Check(!g.Cleared, "never cleared under an overlay");
            });

            Run("Backdrop: the switch, the game closing, a failed try, the clock", () =>
            {
                var t = new DateTime(2026, 12, 5, 20, 0, 0, DateTimeKind.Utc);
                var b = new GameBackdrop();
                Eq(b.Next(false, true, BackdropFront.Other, t), BackdropStep.None, "off: nothing");
                Eq(b.Next(false, true, BackdropFront.Other, t.AddSeconds(5)), BackdropStep.None, "off: never");
                b.Next(true, true, BackdropFront.Other, t.AddSeconds(6));
                Eq(b.Next(true, true, BackdropFront.Other, t.AddSeconds(8)), BackdropStep.Clear, "on: cleared");
                Eq(b.Next(false, true, BackdropFront.Other, t.AddSeconds(9)), BackdropStep.Restore, "turned off while cleared: put back at once");
                Check(!b.Cleared, "not cleared after turning off");

                var c = new GameBackdrop();
                c.Next(true, true, BackdropFront.Other, t);
                Eq(c.Next(true, true, BackdropFront.Other, t.AddSeconds(2)), BackdropStep.Clear, "cleared");
                Eq(c.Next(true, false, BackdropFront.Nothing, t.AddSeconds(3)), BackdropStep.None, "the game closed: nothing to put back");
                Check(!c.Cleared, "forgotten");

                var f = new GameBackdrop();
                f.Next(true, true, BackdropFront.Other, t);
                Eq(f.Next(true, true, BackdropFront.Other, t.AddSeconds(2)), BackdropStep.Clear, "tries");
                f.ClearFailed();
                Check(f.GaveUp && !f.Cleared, "an administrator game said no");
                Eq(f.Next(true, true, BackdropFront.Other, t.AddSeconds(10)), BackdropStep.None, "no new try");
                Eq(f.Next(true, true, BackdropFront.Game, t.AddSeconds(11)), BackdropStep.None, "nothing to put back");
                Eq(f.Next(true, true, BackdropFront.Other, t.AddSeconds(20)), BackdropStep.None, "still no new try");
                f.Next(true, false, BackdropFront.Nothing, t.AddSeconds(30));
                Check(!f.GaveUp, "the game closed: a new start may try again");
                f.Next(true, true, BackdropFront.Other, t.AddSeconds(40));
                Eq(f.Next(true, true, BackdropFront.Other, t.AddSeconds(42)), BackdropStep.Clear, "tries again after a restart");
                f.Reset();
                Check(!f.Cleared && !f.GaveUp, "a different window: start over");

                var k = new GameBackdrop();
                k.Next(true, true, BackdropFront.Other, t.AddSeconds(100));
                Eq(k.Next(true, true, BackdropFront.Other, t.AddSeconds(50)), BackdropStep.None, "the clock went back: the wait starts over");
                Eq(k.Next(true, true, BackdropFront.Other, t.AddSeconds(51)), BackdropStep.None, "1 s after that: not yet");
                Eq(k.Next(true, true, BackdropFront.Other, t.AddSeconds(51.5)), BackdropStep.Clear, "1.5 s after that: clear");
            });
        }
    }
}
