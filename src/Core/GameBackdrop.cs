using System;

namespace ForestFocus.Core
{
    /// <summary>What is in front while a game with a black backdrop runs.</summary>
    public enum BackdropFront { Nothing, Game, Other, Neutral }

    /// <summary>What the caller should do now.</summary>
    public enum BackdropStep { None, Clear, Restore }

    /// <summary>
    /// Some games (Forza Horizon) keep a black window over the whole screen while you are tabbed out, so the desktop,
    /// the wallpaper and the widgets stay hidden behind it. This decides when to make that backdrop see-through (and
    /// fold the game away) and when to put it back as it was. Pure: the caller looks at the windows and does what it says.
    /// </summary>
    public sealed class GameBackdrop
    {
        /// <summary>How long another program must stay in front before the game is folded away (an Alt+Tab that
        /// goes straight back, a short click elsewhere: nothing happens).</summary>
        public static readonly TimeSpan Delay = TimeSpan.FromSeconds(1.5);

        /// <summary>The known backdrops: the window's class and the start of its program's name. Both must match;
        /// no other window is ever touched.</summary>
        public static readonly string[][] Known = { new[] { "ForzaFullscreenShadeWindow", "forzahorizon" } };

        /// <summary>Programs that sit on top of a game without leaving it (overlays, the Game Bar, Start, flyouts).</summary>
        private static readonly string[] Overlays =
        {
            "GameBar", "GameBarFTServer", "GameOverlayUI", "GameOverlayUI64", "NVIDIA Overlay", "nvsphelper64",
            "Overwolf", "ShellExperienceHost", "ShellHost", "StartMenuExperienceHost", "SearchHost", "SearchApp",
        };

        /// <summary>Window classes of Windows itself that do not mean "I left the game": the task switcher and the taskbar.</summary>
        private static readonly string[] Passing =
        {
            "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "TaskSwitcherWnd", "ForegroundStaging",
            "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
        };

        private const long ToolWindow = 0x80, NoActivate = 0x08000000;

        private DateTime _awaySince = DateTime.MinValue;
        private bool _gaveUp;

        /// <summary>The backdrop is see-through now (and the game was folded away).</summary>
        public bool Cleared { get; private set; }

        /// <summary>A clear did not work (the game runs as administrator): no more tries until the game restarts.</summary>
        public bool GaveUp { get { return _gaveUp; } }

        public static bool IsKnown(string windowClass, string processName)
        {
            if (string.IsNullOrEmpty(windowClass) || string.IsNullOrEmpty(processName)) return false;
            foreach (string[] k in Known)
                if (string.Equals(windowClass, k[0], StringComparison.Ordinal) && processName.StartsWith(k[1], StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>Sorts the window in front. <paramref name="sameDisplay"/>: it is on the game's display (a window on
        /// another display never folds the game: many people play on one screen and chat on the other).</summary>
        public static BackdropFront Classify(uint frontPid, uint gamePid, uint ownPid, string frontProcess, string frontClass, long frontExStyle, bool sameDisplay)
        {
            if (frontPid == 0) return BackdropFront.Nothing;
            if (frontPid == gamePid) return BackdropFront.Game;
            if (frontPid == ownPid) return BackdropFront.Neutral;
            if ((frontExStyle & ToolWindow) != 0 || (frontExStyle & NoActivate) != 0) return BackdropFront.Neutral;
            if (frontClass != null)
                foreach (string c in Passing) if (string.Equals(frontClass, c, StringComparison.Ordinal)) return BackdropFront.Neutral;
            if (frontProcess != null)
                foreach (string p in Overlays) if (string.Equals(frontProcess, p, StringComparison.OrdinalIgnoreCase)) return BackdropFront.Neutral;
            if (!sameDisplay) return BackdropFront.Neutral;
            return BackdropFront.Other;
        }

        /// <summary>One look. <paramref name="backdropThere"/>: the game's backdrop window exists right now.</summary>
        public BackdropStep Next(bool enabled, bool backdropThere, BackdropFront front, DateTime utc)
        {
            if (!backdropThere)
            {
                // The game closed (or left its window mode): there is nothing left to put back, and a new start may try again.
                Cleared = false; _gaveUp = false; _awaySince = DateTime.MinValue;
                return BackdropStep.None;
            }
            if (!enabled)
            {
                _awaySince = DateTime.MinValue;
                if (!Cleared) return BackdropStep.None;
                Cleared = false;
                return BackdropStep.Restore;
            }
            switch (front)
            {
                case BackdropFront.Game:
                    _awaySince = DateTime.MinValue;
                    if (!Cleared) return BackdropStep.None;
                    Cleared = false;
                    return BackdropStep.Restore;
                case BackdropFront.Other:
                    if (Cleared || _gaveUp) return BackdropStep.None;
                    if (_awaySince == DateTime.MinValue || utc < _awaySince) { _awaySince = utc; return BackdropStep.None; }
                    if (utc - _awaySince < Delay) return BackdropStep.None;
                    Cleared = true;
                    return BackdropStep.Clear;
                default:
                    // An overlay, the task switcher, this app: no change once cleared, and no waiting time builds up before.
                    if (!Cleared) _awaySince = DateTime.MinValue;
                    return BackdropStep.None;
            }
        }

        /// <summary>The clear did not work: nothing is see-through, and no new try until the game starts again.</summary>
        public void ClearFailed() { Cleared = false; _gaveUp = true; _awaySince = DateTime.MinValue; }

        /// <summary>A different backdrop window (the game restarted): start over.</summary>
        public void Reset() { Cleared = false; _gaveUp = false; _awaySince = DateTime.MinValue; }
    }
}
