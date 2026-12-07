using System;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        /// <summary>
        /// The calendar moved to a tab of its own (2026-12-05): it is no longer a view of Music or of Tools, and the
        /// settings that pointed there are moved on.
        /// </summary>
        private static void AgendaTests()
        {
            Run("Calendar tab: Music is lyrics only, Tools has no calendar view, the player never starts", () =>
            {
                var s = new AppSettings();
                Eq(s.MusicView, "Lyrics", "a new install opens Music on the lyrics");
                Check(!s.SpotifyAutoStart, "a new install never starts the Spotify player");
                Check(Array.IndexOf(AppSettings.ToolViewIds, "Calendar") < 0, "Tools lists no Calendar view");
                foreach (string old in new[] { "Spotify", "Queue", "Calendar", "Nonsense", null })
                {
                    s.MusicView = old;
                    s.SpotifyAutoStart = true;
                    s.Normalize();
                    Eq(s.MusicView, "Lyrics", "a stored Music view '" + old + "' becomes Lyrics");
                    Check(!s.SpotifyAutoStart, "a stored 'start the player' is switched off");
                }
                s.ToolsView = "Calendar"; s.Normalize();
                Eq(s.ToolsView, "PC", "a stored Tools > Calendar opens Tools on PC (the calendar is a tab now)");
                s.ToolsView = "Notes"; s.Normalize();
                Eq(s.ToolsView, "Notes", "another Tools view stays");
            });

            Run("Calendar tab: its gear opens the reminders, and --tab=8 is the last tab", () =>
            {
                Eq(GearTarget.Section("Calendar", null), "TIMER & REMINDERS", "the Calendar tab's gear");
                Eq(GearTarget.Section("Calendar", "PC"), "TIMER & REMINDERS", "whatever Tools shows");
                Eq(CommandLine.FromArgs(new[] { "--tab=8" }).Number, 8, "nine tabs: 0 to 8");
                Check(CommandLine.FromArgs(new[] { "--tab=9" }) == null, "no tab 9");
            });
        }
    }
}
