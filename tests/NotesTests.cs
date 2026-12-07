using System;
using System.Collections.Generic;
using System.Linq;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        private static IslandNote NoteOf(string title, string shortText)
        {
            return new IslandNote { Title = title, Line = "line of " + title, Short = shortText, Seconds = 5 };
        }

        private static void NotesTests()
        {
            DateTime t0 = new DateTime(2026, 12, 4, 20, 0, 0, DateTimeKind.Utc);

            Run("notes: one note shows at once when the way is free", () =>
            {
                var q = new NoteQueue();
                q.Add(NoteOf("Time to sleep", ""), t0);
                IslandNote n = q.Next(t0, true);
                Check(n != null && n.Title == "Time to sleep", "the note itself is shown");
                Eq(q.Count, 0, "nothing is left waiting");
                Check(q.Next(t0.AddSeconds(30), true) == null, "it is shown once only");
            });

            Run("notes: a note waits while a game is in front and shows afterwards", () =>
            {
                var q = new NoteQueue();
                q.Add(NoteOf("Time to sleep", ""), t0);
                Check(q.Next(t0, false) == null, "not shown while the way is not free");
                Check(q.Next(t0.AddMinutes(40), false) == null, "still waiting after 40 minutes");
                IslandNote n = q.Next(t0.AddMinutes(41), true);
                Check(n != null && n.Title == "Time to sleep", "shown when the match is over");
            });

            Run("notes: a note is not worth showing for ever", () =>
            {
                var q = new NoteQueue();
                q.Add(NoteOf("Time to sleep", ""), t0);
                Check(q.Next(t0.AddHours(2).AddSeconds(1), true) == null, "gone after two hours");
                var soon = NoteOf("Calculus II", "");
                soon.UntilUtc = t0.AddMinutes(20);
                q.Add(soon, t0);
                Check(q.Next(t0.AddMinutes(21), true) == null, "a note with its own limit is dropped after it");
                Eq(q.Count, 0, "and forgotten");
            });

            Run("notes: several waiting notes become one card", () =>
            {
                var q = new NoteQueue();
                var low = NoteOf("Mouse battery is low", "Mouse 12%");
                low.Attention = true;
                q.Add(low, t0);
                q.Add(NoteOf("Calculus II", "Calculus II at 10:00"), t0.AddMinutes(5));
                q.Add(NoteOf("Time to sleep", ""), t0.AddMinutes(9));
                IslandNote n = q.Next(t0.AddMinutes(30), true);
                Check(n != null, "one card is shown");
                Eq(n.Title, NoteQueue.ManyTitle, "it has the combined title");
                Check(n.Line.Contains("Mouse 12%") && n.Line.Contains("Calculus II at 10:00"), "the first two are named by their short words");
                Check(n.Line.EndsWith("+1 more", StringComparison.Ordinal), "the rest is counted");
                Check(n.Attention, "gold when one of them asks for attention");
                Eq(q.Count, 0, "nothing is left waiting");
            });

            Run("notes: a second note waits until the first has left the screen", () =>
            {
                var q = new NoteQueue();
                q.Add(NoteOf("First", ""), t0);
                Check(q.Next(t0, true) != null, "the first shows");
                q.Add(NoteOf("Second", ""), t0.AddSeconds(1));
                Check(q.Next(t0.AddSeconds(1), true) == null, "the second waits while the first is on screen");
                Check(q.Next(t0.AddSeconds(5), true) == null, "still on screen after 5 s (5 s and a breath)");
                IslandNote n = q.Next(t0.AddSeconds(6), true);
                Check(n != null && n.Title == "Second", "then the second shows by itself");
            });

            Run("notes: a newer note with the same key replaces the waiting one", () =>
            {
                var q = new NoteQueue();
                var a = NoteOf("Headset battery is low", "Headset 14%"); a.Key = "battery:1";
                var b = NoteOf("Headset battery is low", "Headset 9%"); b.Key = "battery:1"; b.Line = "9% left";
                q.Add(a, t0);
                q.Add(b, t0.AddMinutes(3));
                Eq(q.Count, 1, "one note waits");
                IslandNote n = q.Next(t0.AddMinutes(4), true);
                Check(n != null && n.Line == "9% left", "the newer one is shown");
                var c = NoteOf("Other", ""); var d = NoteOf("Other", "");
                q.Add(c, t0.AddMinutes(10)); q.Add(d, t0.AddMinutes(10));
                Eq(q.Count, 2, "notes without a key never replace each other");
            });

            Run("notes: a note that waited checks itself before it shows", () =>
            {
                var q = new NoteQueue();
                int asked = 0;
                var low = NoteOf("Mouse battery is low", "Mouse 12%");
                low.StillTrue = n => { asked++; n.Line = "8% left"; return true; };
                q.Add(low, t0);
                IslandNote now = q.Next(t0, true);
                Check(now != null && asked == 0 && now.Line != "8% left", "shown at once: nothing to check");

                var low2 = NoteOf("Mouse battery is low", "Mouse 12%");
                low2.StillTrue = n => { asked++; n.Line = "8% left"; return true; };
                q.Add(low2, t0.AddMinutes(1));
                IslandNote late = q.Next(t0.AddMinutes(30), true);
                Check(late != null && asked == 1 && late.Line == "8% left", "shown late: it brings its words up to date");

                var gone = NoteOf("Mouse battery is low", "Mouse 12%");
                gone.StillTrue = n => false;
                q.Add(gone, t0.AddHours(1));
                Check(q.Next(t0.AddHours(1).AddMinutes(20), true) == null, "no longer true: dropped");
                Eq(q.Count, 0, "and forgotten");

                var broken = NoteOf("Broken", "");
                broken.StillTrue = n => { throw new InvalidOperationException("x"); };
                q.Add(broken, t0.AddHours(3));
                Check(q.Next(t0.AddHours(3).AddMinutes(1), true) == null, "a check that fails drops the note instead of breaking the app");
            });

            Run("notes: limits", () =>
            {
                var q = new NoteQueue();
                for (int i = 0; i < 20; i++) q.Add(NoteOf("Note " + i, "n" + i), t0.AddSeconds(i));
                Eq(q.Count, NoteQueue.Max, "only the newest few wait");
                IslandNote n = q.Next(t0.AddMinutes(5), true);
                Check(n != null && n.Line.StartsWith("n14", StringComparison.Ordinal), "the oldest were let go");
                q.Add(new IslandNote { Title = "" }, t0);
                q.Add(null, t0);
                Eq(q.Count, 0, "empty notes are not kept");
                var longOne = NoteOf("Long", "A very long short text that would not fit on one line of the card");
                q.Add(longOne, t0.AddHours(5)); q.Add(NoteOf("Other", "Other"), t0.AddHours(5));
                IslandNote many = q.Next(t0.AddHours(5).AddMinutes(1), true);
                Check(many != null && many.Line.Length <= 60, "the combined line stays short");
                var quick = NoteOf("Quick", ""); quick.Seconds = 0.2;
                q.Add(quick, t0.AddHours(6));
                IslandNote shown = q.Next(t0.AddHours(6), true);
                Check(shown != null && shown.Seconds >= 2, "a note stays at least two seconds");
                q.Add(NoteOf("A", ""), t0.AddHours(7)); q.Drop(""); q.Drop(null);
                Eq(q.Count, 1, "dropping an empty key drops nothing");
                q.Clear();
                Eq(q.Count, 0, "clear forgets everything");
            });

            Run("notes: how long a note has been waiting", () =>
            {
                var q = new NoteQueue();
                Check(!q.WaitedAtLeast(t0, 0), "nothing waits: never");
                q.Add(NoteOf("First", ""), t0);
                q.Add(NoteOf("Second", ""), t0.AddSeconds(20));
                Check(!q.WaitedAtLeast(t0.AddSeconds(29), 30), "29 s is not yet half a minute");
                Check(q.WaitedAtLeast(t0.AddSeconds(30), 30), "the oldest note decides");
                Check(q.Next(t0.AddSeconds(31), true) != null, "then they show");
                Check(!q.WaitedAtLeast(t0.AddHours(1), 30), "and nothing waits any more");
            });

            Run("startup: what Windows will do at sign-in", () =>
            {
                string cmd = StartupEntry.Command(@"C:\Program Folder\ForestFocus.exe");
                Eq(cmd, "\"C:\\Program Folder\\ForestFocus.exe\" --startup", "the path is quoted, the switch follows");
                Check(StartupEntry.IsOn(cmd, null), "an entry with no mark is on");
                Check(StartupEntry.IsOn(cmd, new byte[0]), "an empty mark changes nothing");
                Check(StartupEntry.IsOn(cmd, new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }), "marked enabled (2)");
                Check(StartupEntry.IsOn(cmd, new byte[] { 6, 0, 0, 0 }), "marked enabled (6)");
                Check(!StartupEntry.IsOn(cmd, new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }), "switched off in Task Manager (3)");
                Check(!StartupEntry.IsOn(cmd, new byte[] { 7, 0, 0, 0 }), "switched off (7)");
                Check(!StartupEntry.IsOn(cmd, new byte[] { 1 }), "switched off (1)");
                Check(!StartupEntry.IsOn(null, null), "no entry: off");
                Check(!StartupEntry.IsOn("   ", new byte[] { 2 }), "an empty entry is off whatever the mark says");
                Eq(StartupEntry.Name, "ForestFocus", "the name Setup and the app share");
            });

            Run("battery: the words of the low-battery note", () =>
            {
                var d = new BatteryDevice { Id = "1", Name = "Corsair Void Elite", Kind = "Headset", Percent = 12 };
                Eq(BatteryText.LowTitle(d), "Headset battery is low", "the title names the kind");
                Eq(BatteryText.LowLine(d), "Corsair Void Elite · 12% left", "the line names the device and what is left");
                Eq(BatteryText.LowShort(d), "Headset 12%", "the short form");
                var other = new BatteryDevice { Id = "2", Name = "", Kind = "Other", Percent = 7 };
                Eq(BatteryText.LowTitle(other), "Battery is low", "an unknown kind gets the plain title");
                Eq(BatteryText.LowLine(other), "7% left", "no name: only what is left");
                Eq(BatteryText.LowShort(other), "Battery 7%", "the short form without a kind");
            });

            Run("calendar: what a calendar address looks like", () =>
            {
                Check(CalendarAddress.LooksLikeOne("https://calendar.google.com/calendar/ical/someone%40example.com/private-0123456789abcdef/basic.ics"), "a Google secret address");
                Check(CalendarAddress.LooksLikeOne("  https://outlook.office365.com/owa/calendar/abc/def/reachcalendar.ics \r\n"), "an Outlook link with spaces around it");
                Check(CalendarAddress.LooksLikeOne("webcal://p12-caldav.icloud.com/published/2/AbCdEf"), "an iCloud webcal link");
                Check(CalendarAddress.LooksLikeOne("https://school.instructure.com/feeds/calendars/user_AbCd.ics"), "a Canvas feed");
                Check(CalendarAddress.LooksLikeOne("https://calendar.proton.me/api/calendar/v1/url/abc/calendar.ics?CacheKey=x&PassphraseKey=y"), "an address with a query");
                Check(CalendarAddress.LooksLikeOne("HTTPS://EXAMPLE.COM/A/B.ICS"), "capital letters");
                Check(!CalendarAddress.LooksLikeOne("https://open.spotify.com/track/abc"), "an ordinary link is not one");
                Check(!CalendarAddress.LooksLikeOne("http://example.com/a.ics"), "plain http is not accepted");
                Check(!CalendarAddress.LooksLikeOne("see https://example.com/a.ics for my calendar"), "a sentence that holds a link is not one");
                Check(!CalendarAddress.LooksLikeOne("https://example.com/a.ics\nhttps://example.com/b.ics"), "two lines are not one address");
                Check(!CalendarAddress.LooksLikeOne(""), "empty");
                Check(!CalendarAddress.LooksLikeOne(null), "nothing");
                Check(!CalendarAddress.LooksLikeOne("https://example.com/" + new string('a', 2100) + ".ics"), "far too long");
                Check(!CalendarAddress.LooksLikeOne("basic.ics"), "a file name is not an address");
            });
        }
    }
}
