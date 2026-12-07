using System;
using System.Globalization;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        /// <summary>Unit tests of: the pin, the time line on cards, the restart rule, the gear, "Remind me", hidden calendars, event links.</summary>
        private static void ComfortsTests()
        {
            Run("Comforts: the pin decides who may fold the dashboard", () =>
            {
                foreach (FoldWhy w in new[] { FoldWhy.OutsideClick, FoldWhy.AutoCollapse, FoldWhy.Game, FoldWhy.EyeBreak, FoldWhy.Owner })
                    Check(DashPin.MayFold(false, w), "not pinned: everything folds as before (" + w + ")");
                Check(!DashPin.MayFold(true, FoldWhy.OutsideClick), "pinned: a click elsewhere does not fold");
                Check(!DashPin.MayFold(true, FoldWhy.AutoCollapse), "pinned: auto-collapse does not fold");
                Check(DashPin.MayFold(true, FoldWhy.Game), "pinned: a game still folds it");
                Check(DashPin.MayFold(true, FoldWhy.EyeBreak), "pinned: the eye break still comes in front");
                Check(DashPin.MayFold(true, FoldWhy.Owner), "pinned: the fold button still folds");
                Check(!DashPin.PinnedAfter(true, FoldWhy.Game), "a game lets go of the pin");
                Check(!DashPin.PinnedAfter(true, FoldWhy.Owner), "folding on purpose lets go of the pin");
                Check(DashPin.PinnedAfter(true, FoldWhy.EyeBreak), "an eye break keeps the pin (the dashboard comes back)");
                Check(DashPin.PinnedAfter(true, FoldWhy.OutsideClick), "a click elsewhere keeps the pin");
                Check(!DashPin.PinnedAfter(false, FoldWhy.EyeBreak), "nothing pins by itself");
                Check(DashPin.GameLetsGo(true, true, true), "a game in front lets go of the pin");
                Check(!DashPin.GameLetsGo(true, true, false), "tabbed out of a game (it still counts as open for half a minute): the pin holds");
                Check(!DashPin.GameLetsGo(true, false, true), "a full-screen video that is no game: the pin holds");
                Check(!DashPin.GameLetsGo(false, true, true), "nothing pinned: nothing to let go");
            });

            Run("Comforts: the card's time line runs out and waits under the mouse", () =>
            {
                var t0 = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);
                var c = new CardClock(t0, 10);
                Check(c.HasLine, "a 10 s card has a line");
                Eq(c.Fraction(t0), 1.0, "full at the start");
                Eq(Math.Round(c.Fraction(t0.AddSeconds(2.5)), 3), 0.75, "a quarter gone after 2.5 s");
                Eq(c.Fraction(t0.AddSeconds(30)), 0.0, "never below 0");
                Eq(c.Fraction(t0.AddSeconds(-5)), 1.0, "a clock set back: never above 1");
                Eq(c.EndUtc, t0.AddSeconds(10), "ends after its time");
                c.Pause(t0.AddSeconds(4));
                Check(c.Paused, "paused under the mouse");
                Eq(Math.Round(c.Fraction(t0.AddSeconds(9)), 3), 0.6, "held while the mouse is on the card");
                Eq(Math.Round(c.Fraction(t0.AddSeconds(60)), 3), 0.6, "held however long");
                c.Pause(t0.AddSeconds(8));
                c.Resume(t0.AddSeconds(9));
                Check(!c.Paused, "runs again when the mouse leaves");
                Eq(c.EndUtc, t0.AddSeconds(15), "the card stays the 5 s the mouse held it longer");
                Eq(Math.Round(c.Fraction(t0.AddSeconds(9)), 3), 0.6, "no jump when it runs on");
                Eq(Math.Round(c.SecondsLeft(t0.AddSeconds(12)), 3), 3.0, "3 s left at 12 s");
                var back = new CardClock(t0, 10);
                back.Pause(t0.AddSeconds(5));
                back.Resume(t0.AddSeconds(1));
                Eq(back.EndUtc, t0.AddSeconds(10), "a clock set back while paused adds nothing");
                Check(!new CardClock(t0, 0).HasLine, "a card that stays (0 s) has no line");
                Check(!new CardClock(t0, double.NaN).HasLine, "no line without a real time");
                Check(!new CardClock(t0, -3).HasLine, "no line for a negative time");
                Eq(new CardClock(t0, 0).Fraction(t0), 0.0, "no line: nothing to draw");
                Check(!CardClock.Shows(double.PositiveInfinity), "no line for a card without end");
            });

            Run("Comforts: back after a crash, never twice in ten minutes", () =>
            {
                var now = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);
                Eq(Comeback.Wait(now, null, false), TimeSpan.Zero, "a normal first start registers at once");
                Eq(Comeback.Wait(now, "", false), TimeSpan.Zero, "empty file: at once");
                Eq(Comeback.Wait(now, "not a time", false), TimeSpan.Zero, "damaged value: at once (a normal start is no loop)");
                Eq(Comeback.Wait(now, "-5", false), TimeSpan.Zero, "negative value is damaged");
                Eq(Comeback.Wait(now, "99999999999999999999", false), TimeSpan.Zero, "too big a value is damaged");
                Eq(Comeback.Wait(now, null, true), Comeback.Gap, "a start that Windows made waits ten minutes");
                Eq(Comeback.Wait(now, "garbage", true), Comeback.Gap, "also with a damaged value");
                Eq(Comeback.Wait(now, Comeback.Stamp(now.AddMinutes(-3)), false), TimeSpan.FromMinutes(7), "restarted 3 min ago: 7 min more");
                Eq(Comeback.Wait(now, Comeback.Stamp(now.AddMinutes(-10)), false), TimeSpan.Zero, "ten minutes over: at once");
                Eq(Comeback.Wait(now, Comeback.Stamp(now.AddHours(-5)), false), TimeSpan.Zero, "long ago: at once");
                Eq(Comeback.Wait(now, Comeback.Stamp(now.AddMinutes(30)), false), Comeback.Gap, "clock set back (stored moment in the future): the full ten minutes");
                Check(Comeback.Read(Comeback.Stamp(now)).HasValue && Comeback.Read(Comeback.Stamp(now)).Value == now, "stamp reads back");
                Check(!Comeback.Read(" 12a ").HasValue, "letters are damaged");
                Eq(Comeback.CommandLine, "--startup --restarted", "the command line");
                Check(Comeback.Fits(Comeback.CommandLine), "within RESTART_MAX_CMD_LINE");
                Check(!Comeback.Fits(new string('x', 1024)), "1024 letters plus the end mark do not fit");
                Check(!Comeback.Fits(""), "an empty command line would remove the registration");
                Eq(Comeback.Flags, 12, "RESTART_NO_PATCH | RESTART_NO_REBOOT");
                Check((Comeback.Flags & 1) == 0 && (Comeback.Flags & 2) == 0, "crash and hang do restart");
            });

            Run("Comforts: which section a gear opens", () =>
            {
                Eq(GearTarget.Section("Music", "PC"), "MUSIC", "Music");
                Eq(GearTarget.Section("Tools", "PC"), "PC", "Tools > PC");
                Eq(GearTarget.Section("Tools", "Mixer"), "MICROPHONE", "Tools > Mixer");
                Eq(GearTarget.Section("Tools", "Clipboard"), "CLIPBOARD & NOTES", "Tools > Clipboard");
                Eq(GearTarget.Section("Tools", "Notes"), "CLIPBOARD & NOTES", "Tools > Notes");
                Eq(GearTarget.Section("Tools", "Calendar"), "TIMER & REMINDERS", "Tools > Calendar");
                Eq(GearTarget.Section("Tools", "Automations"), null, "Automations has no settings: no gear");
                Eq(GearTarget.Section("Focus", "PC"), null, "no gear on other tabs");
                Eq(GearTarget.Section("Tools", null), null, "no view: no gear");
                Eq(GearTarget.Tip("MUSIC"), "Music settings", "tooltip");
                Eq(GearTarget.Tip("CLIPBOARD & NOTES"), "Clipboard & notes settings", "tooltip with two words");
                Eq(GearTarget.Tip("PC"), "PC settings", "PC stays in capitals");
            });

            Run("Comforts: the line under the cursor for Remind me", () =>
            {
                string note = "Things to try\n- 3 focus sessions\n\n* stretch\r\n[ ] buy milk\nlast line";
                Eq(NoteLine.At(note, 0), "Things to try", "first line, cursor at its start");
                Eq(NoteLine.At(note, 13), "Things to try", "cursor at the end of the first line");
                Eq(NoteLine.At(note, 16), "3 focus sessions", "a list mark is left out");
                int empty = note.IndexOf("\n\n", StringComparison.Ordinal) + 1;
                Eq(NoteLine.At(note, empty), "", "an empty line has no words");
                Eq(NoteLine.At(note, note.IndexOf("stretch", StringComparison.Ordinal)), "stretch", "Windows line end is cut off");
                Eq(NoteLine.At(note, note.IndexOf("buy", StringComparison.Ordinal)), "buy milk", "a checkbox mark is left out");
                Eq(NoteLine.At(note, note.Length), "last line", "the last line, cursor at the very end");
                Eq(NoteLine.At(note, note.Length + 50), "last line", "a cursor past the end counts as the end");
                Eq(NoteLine.At(note, -4), "Things to try", "a cursor before the start counts as the start");
                Eq(NoteLine.At("ends\n", 5), "", "after the last line break: an empty line");
                Eq(NoteLine.At(null, 3), "", "no text");
                Eq(NoteLine.At("-", 1), "", "only a mark");
                Eq(NoteLine.At("-5 degrees", 2), "-5 degrees", "a dash that is not a list mark stays");
                string longLine = new string('a', 200);
                Eq(NoteLine.At(longLine, 100).Length, ReminderPlan.MaxText, "a very long line is cut to 80 letters");
                Eq(NoteLine.At("tab\there", 2), "tab here", "control characters become spaces");
            });

            Run("Comforts: a hidden calendar stays connected and is shown by default", () =>
            {
                Check(CalendarShow.Hides(new CalendarFeed { Name = "x", Hidden = true }), "a hidden feed hides");
                Check(!CalendarShow.Hides(new CalendarFeed { Name = "x" }), "a feed is shown by default");
                Check(!CalendarShow.Hides(null), "no feed: nothing hidden");
                var ser = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(CalendarFeed));
                using (var ms = new System.IO.MemoryStream())
                {
                    ser.WriteObject(ms, new CalendarFeed { Name = "Family", Secret = "s", Hidden = true });
                    ms.Position = 0;
                    var back = (CalendarFeed)ser.ReadObject(ms);
                    Check(back.Hidden && back.Name == "Family" && back.Secret == "s", "hidden is stored with the calendar, which stays connected");
                }
                using (var ms = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes("{\"Name\":\"Old\",\"Secret\":\"s\"}")))
                    Check(!((CalendarFeed)ser.ReadObject(ms)).Hidden, "a calendar stored before this round is shown");
            });

            Run("Comforts: an event's link is checked like the Automations action Open", () =>
            {
                Check(EventLink.Check("https://zoom.us/j/123?pwd=abc"), "https");
                Check(EventLink.Check("http://example.edu/class"), "http");
                Check(!EventLink.Check("javascript:alert(1)"), "no script");
                Check(!EventLink.Check("file:///C:/Windows/system32/calc.exe"), "no file link");
                Check(!EventLink.Check("ms-settings:privacy"), "no other kind of link");
                Check(!EventLink.Check("\\\\server\\share\\x.exe"), "no network path");
                Check(!EventLink.Check("https://"), "no host");
                Check(!EventLink.Check("https://user:pw@evil.example/"), "no name or password in front of the host");
                Check(!EventLink.Check("https://good.example/a b"), "no spaces");
                Check(!EventLink.Check("https://good.example/\u202Egnp.exe"), "no direction marks");
                Check(!EventLink.Check("https://good\u200B.example/"), "no invisible letters");
                Check(!EventLink.Check("https://example.com/" + new string('a', 2000)), "not longer than 2000");
                Check(!EventLink.Check(""), "empty");
                Check(!EventLink.Check(null), "none");
                Eq(EventLink.FirstIn("Join: https://meet.example/abc-def.\\nPhone: 555"), "https://meet.example/abc-def", "first link of a description, iCal escapes end it, the dot is left out");
                Eq(EventLink.FirstIn("See (http://a.example/x)"), "http://a.example/x", "the bracket is left out");
                Eq(EventLink.FirstIn("no link here"), "", "no link");
                Eq(EventLink.FirstIn("ftp://x.example https://y.example"), "https://y.example", "ftp is not a link we take");
                Eq(EventLink.FirstIn("Map: https://maps.example/place/a\\,b\\;c here"), "https://maps.example/place/a,b;c", "an escaped comma and semicolon belong to the link");
                Eq(EventLink.FirstIn("https://en.example/wiki/Foo_(bar)."), "https://en.example/wiki/Foo_(bar)", "a bracket with its partner stays");
                Eq(EventLink.FirstIn("Join: https://x.example/" + new string('a', 2100) + " now"), "", "a link longer than 2000 is no link, never a cut one");
                Eq(EventLink.FirstIn("Join: https://x.example/" + new string('a', 1900) + " now"), "https://x.example/" + new string('a', 1900), "a long link that fits is whole");
                Eq(EventLink.Pick("https://u.example", "Room 2", "https://d.example"), "https://u.example", "the URL comes first");
                Eq(EventLink.Pick("javascript:x", "https://zoom.example/j/1", "https://d.example"), "https://zoom.example/j/1", "a bad URL is passed over; a link as the place");
                Eq(EventLink.Pick("", "Room 204", "https://d.example"), "https://d.example", "the description's link last");
                Eq(EventLink.Pick("", "Room 204", ""), "", "no link at all");
                Check(EventLink.Tip("https://u.example/a").EndsWith("https://u.example/a", StringComparison.Ordinal), "the tooltip shows the whole link");
            });

            Run("Comforts: a calendar file brings its event links", () =>
            {
                string longLink = "https://meet.example/l/join/" + new string('x', 230) + "?ctx=1";
                string ics = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:a1\r\nDTSTART:20261207T150000Z\r\nDTEND:20261207T160000Z\r\nSUMMARY:Lab\r\nURL:https://canvas.example/courses/1\r\nEND:VEVENT\r\n"
                    + "BEGIN:VEVENT\r\nUID:a2\r\nDTSTART:20261207T170000Z\r\nDTEND:20261207T180000Z\r\nSUMMARY:Call\r\nDESCRIPTION:Join here: https://meet.example/xyz\\nor dial in\r\nEND:VEVENT\r\n"
                    + "BEGIN:VEVENT\r\nUID:a3\r\nDTSTART:20261207T190000Z\r\nDTEND:20261207T200000Z\r\nSUMMARY:Trap\r\nURL:javascript:alert(1)\r\nEND:VEVENT\r\n"
                    + "BEGIN:VEVENT\r\nUID:a4\r\nDTSTART:20261207T210000Z\r\nDTEND:20261207T220000Z\r\nSUMMARY:Meeting\r\nLOCATION:Online " + longLink + "\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
                IcalFile f = IcalReader.Read(ics, null);
                Eq(f.Events.Count, 4, "four events");
                Eq(f.Events[0].Url, "https://canvas.example/courses/1", "URL read");
                Eq(f.Events[1].DescriptionLink, "https://meet.example/xyz", "link in the description");
                Eq(EventLink.Pick(f.Events[2].Url, f.Events[2].LocationLink, f.Events[2].DescriptionLink), "", "a script link is never an event's link");
                Check(f.Events[3].Location.Length <= 200, "the place's text is cut for the list");
                Eq(EventLink.Pick(f.Events[3].Url, f.Events[3].LocationLink, f.Events[3].DescriptionLink), longLink, "a long link in the place is whole, not cut with the place's text");
            });
        }
    }
}
