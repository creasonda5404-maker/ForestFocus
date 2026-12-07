using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        private static Rule NewRule(string id, string when, string whenArg, string does, string doArg)
        {
            return new Rule { Id = id, On = true, When = when, WhenArg = whenArg, Do = does, DoArg = doArg };
        }

        /// <summary>A zone eight hours behind UTC whose clocks go forward on the second Sunday of March and back on the first of November, at 02:00.</summary>
        private static TimeZoneInfo RuleZone()
        {
            TimeZoneInfo.TransitionTime start = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday);
            TimeZoneInfo.TransitionTime end = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday);
            TimeZoneInfo.AdjustmentRule rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2000, 1, 1), new DateTime(2100, 1, 1), TimeSpan.FromHours(1), start, end);
            return TimeZoneInfo.CreateCustomTimeZone("Rules test", TimeSpan.FromHours(-8), "Rules test", "Rules test (winter)", "Rules test (summer)", new[] { rule });
        }

        private static DateTime RuleUtc(TimeZoneInfo zone, int y, int mo, int d, int h, int mi, int s)
        {
            return TimeZoneInfo.ConvertTimeToUtc(new DateTime(y, mo, d, h, mi, s, DateTimeKind.Unspecified), zone);
        }

        private static RuleEngine EngineWith(params Rule[] rules)
        {
            var e = new RuleEngine(RuleZone(), null);
            e.SetRules(rules);
            return e;
        }

        private static string Ids(List<RuleRun> runs) { return string.Join(",", runs.Select(r => r.Rule.Id).ToArray()); }

        /// <summary>Ticks a daily clock four times a second from one moment to another and collects what fired.</summary>
        private static List<string> RunClock(DailyClock c, DateTime fromUtc, DateTime toUtc)
        {
            var fired = new List<string>();
            for (DateTime t = fromUtc; t <= toUtc; t = t.AddMilliseconds(250))
            {
                List<string> due = c.Tick(t);
                if (due != null) fired.AddRange(due);
            }
            return fired;
        }

        private static CalendarEvent Ev(string key, string title, DateTime startUtc)
        {
            return new CalendarEvent { Key = key, Title = title, StartUtc = startUtc, EndUtc = startUtc.AddHours(1), Calendar = "School" };
        }

        private sealed class RecordingHands : IRuleActions
        {
            public readonly List<string> Calls = new List<string>();
            public string Answer;
            private string Did(string what) { Calls.Add(what); return Answer; }
            public void About(string rule) { }
            public string MusicPause() { return Did("MusicPause"); }
            public string MusicPlay() { return Did("MusicPlay"); }
            public string MusicNext() { return Did("MusicNext"); }
            public string VolumeSet(int percent) { return Did("VolumeSet " + percent); }
            public string VolumeMute(bool mute) { return Did("VolumeMute " + mute); }
            public string AppMute(string key, string name, bool mute) { return Did("AppMute " + key + " " + name + " " + mute); }
            public string FocusStart() { return Did("FocusStart"); }
            public string FocusPause() { return Did("FocusPause"); }
            public string FocusEnd() { return Did("FocusEnd"); }
            public string TimerStart(int minutes, string label) { return Did("TimerStart " + minutes + " " + label); }
            public string Message(IslandNote note) { return Did("Message " + note.Title); }
            public string Open(string target) { return Did("Open " + target); }
            public string Light(bool on) { return Did("Light " + on); }
            public string Lyrics(bool on) { return Did("Lyrics " + on); }
            public string Style(string name) { return Did("Style " + name); }
            public string BrightnessSet(int percent) { return Did("BrightnessSet " + percent); }
        }

        private static void RulesTests()
        {
            DateTime t0 = new DateTime(2026, 12, 4, 20, 0, 0, DateTimeKind.Utc);
            CultureInfo inv = CultureInfo.InvariantCulture, us = CultureInfo.GetCultureInfo("en-US");

            // ------------------------------------------------------------------ names, sentences, cleaning

            Run("rules: stored names are understood exactly, nothing else", () =>
            {
                TriggerKind t; ActionKind a;
                foreach (string n in Enum.GetNames(typeof(TriggerKind))) Check(RuleCheck.TryTrigger(n, out t) && t.ToString() == n, "trigger " + n);
                foreach (string n in Enum.GetNames(typeof(ActionKind))) Check(RuleCheck.TryAction(n, out a) && a.ToString() == n, "action " + n);
                Check(!RuleCheck.TryTrigger("3", out t) && !RuleCheck.TryTrigger("lock", out t) && !RuleCheck.TryTrigger("Lock,Unlock", out t) && !RuleCheck.TryTrigger("", out t) && !RuleCheck.TryTrigger(null, out t), "numbers, other case, lists and nothing are not triggers");
                Check(!RuleCheck.TryAction("2", out a) && !RuleCheck.TryAction("Teleport", out a) && !RuleCheck.TryAction("musicpause", out a), "unknown actions are not actions");
                Eq(Enum.GetNames(typeof(TriggerKind)).Length, 14, "fourteen triggers");
                Eq(Enum.GetNames(typeof(ActionKind)).Length, 20, "twenty actions");
            });

            Run("rules: a sentence for every trigger", () =>
            {
                Eq(RuleText.When("SessionStart", "", inv), "When a focus session starts", "SessionStart");
                Eq(RuleText.When("SessionEnd", "", inv), "When a focus session ends", "SessionEnd");
                Eq(RuleText.When("BreakStart", "", inv), "When an eye break starts", "BreakStart");
                Eq(RuleText.When("BreakEnd", "", inv), "When an eye break ends", "BreakEnd");
                Eq(RuleText.When("GameStart", "", inv), "When a game opens", "GameStart");
                Eq(RuleText.When("GameEnd", "", inv), "When a game closes", "GameEnd");
                Eq(RuleText.When("Lock", "", inv), "When the PC locks", "Lock");
                Eq(RuleText.When("Unlock", "", inv), "When the PC unlocks", "Unlock");
                Eq(RuleText.When("MusicStart", "", inv), "When music starts", "MusicStart");
                Eq(RuleText.When("MusicStop", "", inv), "When music stops", "MusicStop");
                Eq(RuleText.When("BatteryLow", "", inv), "When a device's battery is low", "BatteryLow");
                Eq(RuleText.When("DailyTime", "22:30", inv), "Every day at 22:30", "DailyTime, 24 hours");
                Eq(RuleText.When("DailyTime", "22:30", us), "Every day at 10:30 PM", "DailyTime, the PC's own format");
                Eq(RuleText.When("DailyTime", "", inv), "Every day at \u2026", "DailyTime without a time");
                Eq(RuleText.When("EventSoon", "0", inv), "When a calendar event starts", "EventSoon 0");
                Eq(RuleText.When("EventSoon", "5", inv), "5 min before a calendar event", "EventSoon 5");
                Eq(RuleText.When("EventSoon", "60", inv), "1 hour before a calendar event", "EventSoon 60");
                Eq(RuleText.When("", "", inv), "", "nothing chosen");
                Eq(RuleText.When("Teleport", "", inv), RuleText.UnknownWhen, "an unknown trigger");
                foreach (string n in Enum.GetNames(typeof(TriggerKind))) Check(RuleText.When(n, "", inv) != RuleText.UnknownWhen, n + " has a sentence");
                Eq(RuleText.Hour(22, inv), "22", "the hour alone, 24 hours");
                Eq(RuleText.Hour(22, us), "10 PM", "the hour alone, 12 hours");
                Eq(RuleText.Hour(0, us), "12 AM", "midnight, 12 hours");
            });

            Run("rules: a sentence for every action", () =>
            {
                Eq(RuleText.Does("Lock", "MusicPause", ""), "Pause the music", "MusicPause");
                Eq(RuleText.Does("Lock", "MusicPlay", ""), "Play the music", "MusicPlay");
                Eq(RuleText.Does("Lock", "MusicNext", ""), "Skip to the next track", "MusicNext");
                Eq(RuleText.Does("Lock", "VolumeSet", "30"), "Set the PC volume to 30%", "VolumeSet");
                Eq(RuleText.Does("Lock", "VolumeMute", ""), "Mute the PC", "VolumeMute");
                Eq(RuleText.Does("Lock", "VolumeUnmute", ""), "Unmute the PC", "VolumeUnmute");
                Eq(RuleText.Does("Lock", "AppMute", "discord|Discord"), "Mute Discord", "AppMute");
                Eq(RuleText.Does("Lock", "AppUnmute", "discord|Discord"), "Unmute Discord", "AppUnmute");
                Eq(RuleText.Does("Lock", "AppMute", ""), "Mute \u2026", "AppMute without a program");
                Eq(RuleText.Does("Lock", "FocusStart", ""), "Start a focus session", "FocusStart");
                Eq(RuleText.Does("Lock", "FocusPause", ""), "Pause the focus session", "FocusPause");
                Eq(RuleText.Does("Lock", "FocusEnd", ""), "End the focus session", "FocusEnd");
                Eq(RuleText.Does("DailyTime", "Message", "Time to sleep"), "Show \"Time to sleep\"", "Message");
                Eq(RuleText.Does("DailyTime", "Message", ""), "Show \"\u2026\"", "Message without a text");
                Eq(RuleText.Does("EventSoon", "Message", ""), "Show the event's name", "a calendar reminder");
                Eq(RuleText.Does("Lock", "Open", "https://www.notion.so/page?x=1"), "Open notion.so", "Open a link: its site");
                Eq(RuleText.Does("Lock", "Open", @"C:\Games\Notes\plan.txt"), "Open plan.txt", "Open a file: its name");
                Eq(RuleText.Does("Lock", "Open", ""), "Open \u2026", "Open without a target");
                Eq(RuleText.Does("Lock", "LightOn", ""), "Turn on the light around the screen", "LightOn");
                Eq(RuleText.Does("Lock", "LightOff", ""), "Turn off the light around the screen", "LightOff");
                Eq(RuleText.Does("Lock", "LyricsOn", ""), "Show the lyrics on the desktop", "LyricsOn");
                Eq(RuleText.Does("Lock", "LyricsOff", ""), "Hide the lyrics on the desktop", "LyricsOff");
                Eq(RuleText.Does("Lock", "Style", "Meadow"), "Switch the theme to Meadow", "Style says theme");
                Eq(RuleText.Does("Lock", "Style", ""), "Switch the theme to \u2026", "Style without a name");
                Eq(RuleText.Does("Lock", "", ""), "", "nothing chosen");
                Eq(RuleText.Does("Lock", "Teleport", ""), RuleText.OtherVersion, "an unknown action");
                foreach (string n in Enum.GetNames(typeof(ActionKind))) Check(RuleText.Does("Lock", n, "") != RuleText.OtherVersion, n + " has a sentence");
            });

            Run("rules: which rules can run", () =>
            {
                Eq(RuleCheck.State(NewRule("a", "Lock", "", "MusicPause", "")), RuleState.Ready, "a plain rule");
                Eq(RuleCheck.State(NewRule("a", "DailyTime", "23:00", "Message", "Time to sleep")), RuleState.Ready, "time and message");
                Eq(RuleCheck.State(NewRule("a", "DailyTime", "25:00", "MusicPause", "")), RuleState.NotComplete, "a time that does not exist");
                Eq(RuleCheck.State(NewRule("a", "EventSoon", "10", "Message", "")), RuleState.Ready, "a calendar reminder needs no text");
                Eq(RuleCheck.State(NewRule("a", "EventSoon", "7", "Message", "")), RuleState.NotComplete, "a lead that is not offered");
                Eq(RuleCheck.State(NewRule("a", "Lock", "", "Message", "  ")), RuleState.NotComplete, "a message without text, for any other trigger");
                Eq(RuleCheck.State(NewRule("a", "Lock", "", "VolumeSet", "101")), RuleState.NotComplete, "a volume over 100");
                Eq(RuleCheck.State(NewRule("a", "Lock", "", "AppMute", "|Discord")), RuleState.NotComplete, "a program without its key");
                Eq(RuleCheck.State(NewRule("a", "Lock", "", "Open", "http://example.com")), RuleState.NotComplete, "a link that is not https");
                Eq(RuleCheck.State(NewRule("a", "Lock", "", "Style", "")), RuleState.NotComplete, "no theme chosen");
                Eq(RuleCheck.State(NewRule("a", "Lock", "", "Style", "Forest")), RuleState.Ready, "a theme that exists");
                Eq(RuleCheck.State(NewRule("a", "Lock", "", "Style", "Neon2099")), RuleState.OtherVersion, "a theme this version does not have");
                Eq(RuleCheck.State(NewRule("a", "Teleport", "", "MusicPause", "")), RuleState.OtherVersion, "an unknown trigger");
                Eq(RuleCheck.State(NewRule("a", "Lock", "", "Teleport", "")), RuleState.OtherVersion, "an unknown action");
                Eq(RuleCheck.State(NewRule("a", "", "", "MusicPause", "")), RuleState.NotComplete, "no trigger");
                Eq(RuleCheck.State(NewRule("a", "Lock", "", null, null)), RuleState.NotComplete, "no action");
                Eq(RuleCheck.State(null), RuleState.NotComplete, "nothing at all");
            });

            Run("rules: bad stored rules are cleaned", () =>
            {
                var list = new List<Rule>
                {
                    null,
                    NewRule(null, "Lock", "junk", "MusicPause", "junk"),
                    NewRule("same", "DailyTime", "7:05", "Message", "  " + new string('x', 80) + "  "),
                    NewRule("same", "DailyTime", "24:00", "VolumeSet", "250"),
                    NewRule("", "EventSoon", "10", "Message", "my own words"),
                    NewRule("e", "EventSoon", "12", "VolumeSet", "abc"),
                    NewRule("f", "Lock", "", "Open", "  \"C:\\Games\\a b.txt\"  "),
                    new Rule { Id = "g" },
                    NewRule("h", "FromTheFuture", new string('w', 50), "AlsoNew", new string('d', 3000)),
                };
                RuleCheck.Clean(list);
                Eq(list.Count, 8, "the gap is gone");
                Eq(list.Select(r => r.Id).Distinct().Count(), 8, "every id is its own");
                Check(list.All(r => !string.IsNullOrEmpty(r.Id)), "no id is empty");
                Eq(list[0].WhenArg + "|" + list[0].DoArg, "|", "values nobody needs are emptied");
                Eq(list[1].Id, "same", "the first holder keeps the id");
                Eq(list[1].WhenArg, "07:05", "the time is written HH:mm");
                Eq(list[1].DoArg.Length, 60, "a message is cut to 60");
                Eq(list[2].WhenArg, "", "a time that does not exist is emptied");
                Eq(list[2].DoArg, "100", "a volume is at most 100");
                Eq(list[3].DoArg, "", "a calendar reminder keeps no text");
                Eq(list[4].WhenArg, "", "a lead that is not offered is emptied");
                Eq(list[4].DoArg, "", "a volume that is no number is emptied");
                Eq(list[5].DoArg, @"C:\Games\a b.txt", "spaces and one pair of quotation marks are gone");
                Eq(list[6].When + list[6].WhenArg + list[6].Do + list[6].DoArg, "", "missing texts become empty texts");
                Eq(list[7].When, "FromTheFuture", "what is not understood is kept");
                Eq(list[7].WhenArg.Length, 16, "but capped: the trigger's value");
                Eq(list[7].DoArg.Length, 2100, "but capped: the action's value");
                Eq(RuleCheck.State(list[7]), RuleState.OtherVersion, "and it cannot run");

                var many = new List<Rule>();
                for (int i = 0; i < 55; i++) many.Add(NewRule("r" + i, "Lock", "", "MusicPause", ""));
                RuleCheck.Clean(many);
                Eq(many.Count, 40, "at most 40 rules");
                RuleCheck.Clean(null);
            });

            Run("rules: what the open action accepts", () =>
            {
                Func<string, bool> all = p => true, none = p => false;
                Eq(OpenTarget.Check("https://notion.so/page", none), OpenProblem.None, "an https link (the disk is not asked)");
                Eq(OpenTarget.Check("HTTPS://Example.com", none), OpenProblem.None, "https in capitals");
                Eq(OpenTarget.Check(@"C:\Games\plan.txt", all), OpenProblem.None, "a full path that exists");
                Eq(OpenTarget.Check("  \"C:\\Games\\my plan.txt\"  ", all), OpenProblem.None, "the same in quotation marks, as Copy as path gives it");
                Eq(OpenTarget.Check(@"C:\Games\plan.txt", none), OpenProblem.NotFound, "a full path that does not exist");
                Eq(OpenTarget.Check(@"C:\Games\plan.txt", null), OpenProblem.None, "the form alone, without the disk");
                Eq(OpenTarget.Check("", all), OpenProblem.Empty, "nothing");
                Eq(OpenTarget.Check("  \"\"  ", all), OpenProblem.Empty, "only quotation marks");
                Eq(OpenTarget.Check("http://example.com", all), OpenProblem.NotHttps, "http");
                Eq(OpenTarget.Check("file:///C:/Games/plan.txt", all), OpenProblem.NotHttps, "file:");
                Eq(OpenTarget.Check("ms-settings:display", all), OpenProblem.NotHttps, "ms-settings:");
                Eq(OpenTarget.Check("shell:startup", all), OpenProblem.NotHttps, "shell:");
                Eq(OpenTarget.Check("javascript:alert(1)", all), OpenProblem.NotHttps, "javascript:");
                Eq(OpenTarget.Check("www.example.com", all), OpenProblem.NotHttps, "a site without https://");
                Eq(OpenTarget.Check("https://", all), OpenProblem.NotHttps, "https with nothing after it");
                Eq(OpenTarget.Check("https://example.com/a b", all), OpenProblem.NotHttps, "a link with a space");
                Eq(OpenTarget.Check("https://example.com/" + new string('a', 2000), all), OpenProblem.NotHttps, "a link over 2000 letters");
                Eq(OpenTarget.Check(@"plan.txt", all), OpenProblem.NotHttps, "a bare name");
                Eq(OpenTarget.Check(@"notes\plan.txt", all), OpenProblem.NotFound, "a relative path");
                Eq(OpenTarget.Check(@".\plan.txt", all), OpenProblem.NotFound, "a relative path with a dot");
                Eq(OpenTarget.Check(@"C:plan.txt", all), OpenProblem.NotFound, "a drive without a folder");
                Eq(OpenTarget.Check(@"\\server\share\plan.txt", all), OpenProblem.NotFound, "a network path");
                Eq(OpenTarget.Check(@"\\?\C:\Games\plan.txt", all), OpenProblem.NotFound, "a device path");
                Eq(OpenTarget.Check(@"C:\Games\app.exe --fast", none), OpenProblem.NotFound, "a command line with arguments is just a file that is not there");
                Eq(OpenTarget.Check("C:\\Games\\a\"b.txt", all), OpenProblem.NotFound, "a quotation mark inside");
                Eq(OpenTarget.Check(@"C:\Games\plan.txt:hidden", all), OpenProblem.NotFound, "a second colon");
                Eq(OpenTarget.Check(@"C:\Games\*.txt", all), OpenProblem.NotFound, "a star");
                Eq(OpenTarget.Check("C:\\Games\\a\nb.txt", all), OpenProblem.NotFound, "a line break");
                Eq(OpenTarget.Check(@"C:\" + new string('a', 300), all), OpenProblem.NotFound, "a path that is too long");
                Eq(OpenTarget.Check(@"C:\Games\plan.txt", p => { throw new IOException("no disk"); }), OpenProblem.NotFound, "a disk that cannot be asked");
                Check(OpenTarget.IsLink(" https://a.b ") && !OpenTarget.IsLink(@"C:\a"), "links are told from paths");
                Eq(OpenTarget.Label(@"C:\Games\Folder\"), "Folder", "a folder's name");
                Eq(OpenTarget.Label("https://open.spotify.com/x"), "open.spotify.com", "a site's name");
            });

            Run("rules: the ideas fill what is free of five rows", () =>
            {
                Eq(RuleIdeas.All().Count, 4, "four ideas");
                Check(RuleIdeas.All().All(r => RuleCheck.State(r) == RuleState.Ready && r.On), "every idea is a working rule, switched on");
                Eq(RuleIdeas.For(new List<Rule>()).Count, 4, "no rule: four");
                var have = new List<Rule> { NewRule("a", "Lock", "", "MusicPause", "") };
                List<Rule> left = RuleIdeas.For(have);
                Eq(left.Count, 3, "one rule that is an idea: the other three");
                Check(left.All(r => r.When != "Lock"), "the idea you have is not offered");
                have.Add(NewRule("b", "Unlock", "", "MusicPlay", ""));
                Eq(RuleIdeas.For(have).Count, 3, "two rules: three fit");
                have.Add(NewRule("c", "Unlock", "", "MusicNext", ""));
                have.Add(NewRule("d", "Unlock", "", "FocusStart", ""));
                Eq(RuleIdeas.For(have).Count, 1, "four rules: one fits");
                have.Add(NewRule("e", "Unlock", "", "FocusEnd", ""));
                Eq(RuleIdeas.For(have).Count, 0, "five rules: none");
            });

            // ------------------------------------------------------------------ the engine

            Run("rules: every trigger fires its rules and only them", () =>
            {
                var all = new List<Rule>();
                foreach (string n in Enum.GetNames(typeof(TriggerKind)))
                    all.Add(NewRule(n, n, n == "DailyTime" ? "23:00" : (n == "EventSoon" ? "10" : ""), "MusicPause", ""));
                foreach (TriggerKind k in Enum.GetValues(typeof(TriggerKind)))
                {
                    RuleEngine e = EngineWith(all.ToArray());
                    e.Signal(k, k == TriggerKind.DailyTime ? "23:00" : null, t0);
                    string got = Ids(e.Drain(t0));
                    Eq(got, k == TriggerKind.EventSoon ? "" : k.ToString(), k + " runs its own rule only");
                }
                RuleEngine d = EngineWith(all.ToArray());
                d.Signal(TriggerKind.DailyTime, "22:00", t0);
                Eq(Ids(d.Drain(t0)), "", "another time of day is another trigger");
            });

            Run("rules: nothing runs inside Signal, and rules for the same thing run in list order", () =>
            {
                RuleEngine e = EngineWith(NewRule("b", "Lock", "", "MusicPause", ""), NewRule("x", "Unlock", "", "MusicPlay", ""), NewRule("a", "Lock", "", "FocusPause", ""));
                Check(!e.Pending, "nothing waits at first");
                e.Signal(TriggerKind.Unlock, null, t0);
                e.Signal(TriggerKind.Lock, null, t0);
                Check(e.Pending, "a signal is only written down");
                Check(e.Tick(t0), "the tick says something waits");
                Eq(Ids(e.Drain(t0)), "x,b,a", "signals in the order they came, rules in list order");
                Check(!e.Pending && e.Drain(t0).Count == 0, "then the queue is empty");
                e.Signal(TriggerKind.SessionStart, null, t0);
                Check(!e.Pending, "a signal no rule waits for is not even kept");
            });

            Run("rules: switched-off and broken rules never run", () =>
            {
                Rule off = NewRule("off", "Lock", "", "MusicPause", "");
                off.On = false;
                RuleEngine e = EngineWith(off, NewRule("unfinished", "Lock", "", "Message", ""), NewRule("future", "Lock", "", "Teleport", ""),
                    NewRule("badtime", "DailyTime", "99:99", "MusicPause", ""), NewRule("ok", "Lock", "", "MusicPause", ""), null);
                e.Signal(TriggerKind.Lock, null, t0);
                Eq(Ids(e.Drain(t0)), "ok", "only the complete rule that is on");
                e.RunNow(NewRule("future", "Lock", "", "Teleport", ""), "future");
                e.RunNow(NewRule("unfinished", "Lock", "", "Message", ""), "unfinished");
                Eq(e.Drain(t0).Count, 0, "Run now does nothing for a rule that cannot run");
            });

            Run("rules: one rule at most once in ten seconds", () =>
            {
                RuleEngine e = EngineWith(NewRule("a", "Lock", "", "MusicPause", ""), NewRule("b", "Unlock", "", "MusicPlay", ""));
                e.Signal(TriggerKind.Lock, null, t0);
                Eq(Ids(e.Drain(t0)), "a", "the first time");
                e.Signal(TriggerKind.Lock, null, t0.AddSeconds(9));
                Eq(Ids(e.Drain(t0.AddSeconds(9))), "", "nine seconds later: not again");
                e.Signal(TriggerKind.Unlock, null, t0.AddSeconds(9));
                Eq(Ids(e.Drain(t0.AddSeconds(9))), "b", "another rule is not held back by it");
                e.Signal(TriggerKind.Lock, null, t0.AddSeconds(10));
                Eq(Ids(e.Drain(t0.AddSeconds(10))), "a", "ten seconds later: again");
                e.RunNow(NewRule("a", "Lock", "", "MusicPause", ""), "a");
                List<RuleRun> now = e.Drain(t0.AddSeconds(11));
                Check(now.Count == 1 && now[0].Manual && now[0].Refused == null && now[0].Key == "a", "Run now is not held back by the ten seconds");
            });

            Run("rules: more than twelve runs in a minute switch everything off for ten minutes, once", () =>
            {
                var rules = new List<Rule>();
                for (int i = 0; i < 13; i++) rules.Add(NewRule("r" + i, "Lock", "", "MusicPause", ""));
                rules.Add(NewRule("u", "Unlock", "", "MusicPlay", ""));
                RuleEngine e = EngineWith(rules.ToArray());
                e.Signal(TriggerKind.Lock, null, t0);
                e.Signal(TriggerKind.Unlock, null, t0);
                List<RuleRun> runs = e.Drain(t0);
                Eq(runs.Count, 12, "twelve run, the thirteenth does not, and what waited behind it is dropped");
                Check(e.Paused(t0), "the rules are off");
                Eq(e.PausedUntilUtc, t0.AddMinutes(10), "for ten minutes");
                Check(e.TakeTripped(), "the owner is told");
                Check(!e.TakeTripped(), "once");
                e.Signal(TriggerKind.Unlock, null, t0.AddMinutes(5));
                Check(!e.Pending, "nothing is taken in meanwhile");
                e.RunNow(rules[13], "u");
                List<RuleRun> refused = e.Drain(t0.AddMinutes(5));
                Check(refused.Count == 1 && refused[0].Refused == RuleText.Paused, "Run now says why not");
                Check(!e.Paused(t0.AddMinutes(10)), "after ten minutes they are back");
                e.Signal(TriggerKind.Unlock, null, t0.AddMinutes(10));
                Eq(Ids(e.Drain(t0.AddMinutes(10))), "u", "and run again");
                Check(!e.TakeTripped(), "without telling a second time");

                RuleEngine slow = EngineWith(NewRule("a", "Lock", "", "MusicPause", ""));
                int ran = 0;
                for (int i = 0; i < 30; i++)
                {
                    DateTime t = t0.AddSeconds(i * 10);
                    slow.Signal(TriggerKind.Lock, null, t);
                    ran += slow.Drain(t).Count;
                }
                Eq(ran, 30, "six a minute for five minutes is fine");
                Check(!slow.Paused(t0.AddMinutes(5)), "and switches nothing off");
            });

            Run("rules: what a rule does never sets off a rule (music)", () =>
            {
                RuleEngine e = EngineWith(NewRule("stop", "MusicStop", "", "MusicPlay", ""), NewRule("start", "MusicStart", "", "MusicPause", ""));
                e.Signal(TriggerKind.MusicStop, null, t0);
                List<RuleRun> runs = e.Drain(t0);
                Eq(Ids(runs), "stop", "music stops: play it");
                e.BeginAction();
                e.EndAction(ActionKind.MusicPlay, t0);
                e.Signal(TriggerKind.MusicStart, null, t0.AddSeconds(1.5));   // the player reports what the rule just did
                e.Signal(TriggerKind.MusicStop, null, t0.AddSeconds(3.9));
                Check(!e.Pending, "for four seconds after a music action, music signals are ignored");
                e.Signal(TriggerKind.MusicStart, null, t0.AddSeconds(4));
                Eq(Ids(e.Drain(t0.AddSeconds(4))), "start", "after that the owner's own play counts again");
                e.BeginAction();
                e.EndAction(ActionKind.VolumeSet, t0.AddSeconds(20));
                e.Signal(TriggerKind.MusicStop, null, t0.AddSeconds(21));
                Eq(Ids(e.Drain(t0.AddSeconds(21))), "stop", "an action that is not about music does not make it deaf");
            });

            Run("rules: what a rule does never sets off a rule (focus)", () =>
            {
                RuleEngine e = EngineWith(NewRule("lock", "Lock", "", "FocusEnd", ""), NewRule("end", "SessionEnd", "", "FocusStart", ""), NewRule("begin", "SessionStart", "", "FocusEnd", ""));
                e.Signal(TriggerKind.Lock, null, t0);
                Eq(Ids(e.Drain(t0)), "lock", "locking ends the session");
                e.BeginAction();
                e.Signal(TriggerKind.SessionEnd, null, t0);        // raised inside the action's own call
                e.Signal(TriggerKind.SessionStart, null, t0);
                e.EndAction(ActionKind.FocusEnd, t0);
                Check(!e.Pending, "signals that arrive while an action runs are its own doing");
                e.Signal(TriggerKind.SessionEnd, null, t0.AddSeconds(1));
                Eq(Ids(e.Drain(t0.AddSeconds(1))), "end", "the owner ending a session still counts");
            });

            Run("rules: Run now goes through the queue, also for a rule that is not saved", () =>
            {
                RuleEngine e = EngineWith();
                Rule draft = NewRule("", "", "", "MusicNext", "");
                e.RunNow(draft, "draft");
                Check(e.Pending, "it waits in the queue");
                List<RuleRun> runs = e.Drain(t0);
                Check(runs.Count == 1 && runs[0].Rule == draft && runs[0].Manual && runs[0].Key == "draft", "and comes out as a manual run with its key");
                Rule off = NewRule("off", "Lock", "", "MusicPause", "");
                off.On = false;
                e.RunNow(off, "off");
                Eq(e.Drain(t0).Count, 1, "a rule that is switched off can still be tried");
            });

            // ------------------------------------------------------------------ games

            Run("games: what counts as a game", () =>
            {
                Check(GameWatch.IsGame(false, true, "valorant"), "a program that fills the screen");
                Check(GameWatch.IsGame(false, true, "Valorant.exe"), "with .exe, in any case");
                Check(!GameWatch.IsGame(false, true, "chrome"), "a browser in full screen is not");
                Check(!GameWatch.IsGame(false, true, "CHROME"), "whatever the case");
                foreach (string n in new[] { "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "vlc", "mpv", "mpc-hc", "mpc-hc64", "mpc-be", "potplayer", "potplayermini64", "wmplayer",
                    "spotify", "netflix", "powerpnt", "explorer", "applicationframehost", "video.ui", "microsoft.media.player", "zoom", "teams", "ms-teams", "obs64", "discord", "code", "devenv", "windowsterminal" })
                    Check(!GameWatch.IsGame(false, true, n), n + " is not a game");
                Check(!GameWatch.IsGame(false, false, "valorant"), "a game in a window is not in front as a game");
                Check(!GameWatch.IsGame(false, true, null), "full screen without a name does not count");
                Check(GameWatch.IsGame(true, false, null), "exclusive full screen counts, also without a name");
                Check(GameWatch.IsGame(true, true, "chrome"), "exclusive full screen counts whatever the name");
            });

            Run("games: opened after two looks, closed after thirty seconds away", () =>
            {
                var g = new GameWatch();
                var log = new List<string>();
                Action<TriggerKind, string> raise = (k, n) => log.Add(k + " " + n);
                g.Sample(false, true, "valorant", 10, t0, raise);
                Eq(log.Count, 0, "one look is not enough");
                g.Sample(false, true, "valorant", 10, t0.AddSeconds(2), raise);
                Eq(string.Join(";", log.ToArray()), "GameStart valorant", "two looks in a row: opened");
                for (int s = 4; s <= 60; s += 2) g.Sample(false, true, "valorant", 10, t0.AddSeconds(s), raise);
                Eq(log.Count, 1, "it opens once");

                // a short switch to another window
                for (int s = 62; s <= 80; s += 2) g.Sample(false, false, "discord", 11, t0.AddSeconds(s), raise);
                g.Sample(false, true, "valorant", 10, t0.AddSeconds(82), raise);
                Eq(log.Count, 1, "twenty seconds in another window is not closing");
                Eq(g.Current, "valorant", "the game is still the open one");

                // really gone
                for (int s = 84; s <= 110; s += 2) g.Sample(false, false, null, 0, t0.AddSeconds(s), raise);
                Eq(log.Count, 1, "28 seconds: not yet");
                g.Sample(false, false, null, 0, t0.AddSeconds(112), raise);
                Eq(string.Join(";", log.ToArray()), "GameStart valorant;GameEnd valorant", "30 seconds away: closed");
                g.Sample(false, false, null, 0, t0.AddSeconds(114), raise);
                Eq(log.Count, 2, "it closes once");
            });

            Run("games: a look that breaks the row starts the count again", () =>
            {
                var g = new GameWatch();
                var log = new List<string>();
                Action<TriggerKind, string> raise = (k, n) => log.Add(k + " " + n);
                g.Sample(false, true, "valorant", 10, t0, raise);
                g.Sample(false, false, null, 0, t0.AddSeconds(2), raise);
                g.Sample(false, true, "valorant", 10, t0.AddSeconds(4), raise);
                Eq(log.Count, 0, "not two in a row");
                g.Sample(false, true, "valorant", 10, t0.AddSeconds(6), raise);
                Eq(log.Count, 1, "now it is");
            });

            Run("games: a full-screen video is not a game, exclusive full screen without a name is", () =>
            {
                var g = new GameWatch();
                var log = new List<string>();
                Action<TriggerKind, string> raise = (k, n) => log.Add(k + " " + n);
                for (int s = 0; s <= 20; s += 2) g.Sample(false, true, "chrome", 7, t0.AddSeconds(s), raise);
                Eq(log.Count, 0, "a browser in full screen opens nothing");
                g.Sample(true, false, null, 0, t0.AddSeconds(22), raise);
                g.Sample(true, false, null, 0, t0.AddSeconds(24), raise);
                Eq(log.Count, 1, "exclusive full screen opens a game");
                Check(log[0].StartsWith("GameStart", StringComparison.Ordinal), "as a game that opened");
            });

            Run("games: from one game to another is closed, then opened", () =>
            {
                var g = new GameWatch();
                var log = new List<string>();
                Action<TriggerKind, string> raise = (k, n) => log.Add(k + " " + n);
                g.Sample(false, true, "valorant", 10, t0, raise);
                g.Sample(false, true, "valorant", 10, t0.AddSeconds(2), raise);
                g.Sample(false, true, "osu!", 20, t0.AddSeconds(4), raise);
                Eq(log.Count, 1, "one look at the other game changes nothing");
                g.Sample(false, true, "osu!", 20, t0.AddSeconds(6), raise);
                Eq(string.Join(";", log.ToArray()), "GameStart valorant;GameEnd valorant;GameStart osu!", "closed (old), opened (new)");
                Eq(g.Current, "osu!", "the new game is the open one");
            });

            Run("games: locking the PC closes nothing by itself", () =>
            {
                var g = new GameWatch();
                var log = new List<string>();
                Action<TriggerKind, string> raise = (k, n) => log.Add(k + " " + n);
                g.Sample(false, true, "valorant", 10, t0, raise);
                g.Sample(false, true, "valorant", 10, t0.AddSeconds(2), raise);
                g.Locked(true, t0.AddSeconds(3));
                for (int s = 4; s <= 300; s += 2) g.Sample(false, false, null, 0, t0.AddSeconds(s), raise);
                Eq(log.Count, 1, "five minutes behind the lock screen: still open");
                g.Locked(false, t0.AddSeconds(301));
                g.Sample(false, true, "valorant", 10, t0.AddSeconds(302), raise);
                for (int s = 304; s <= 400; s += 2) g.Sample(false, true, "valorant", 10, t0.AddSeconds(s), raise);
                Eq(log.Count, 1, "back in the game after the unlock: nothing happened");

                g.Locked(true, t0.AddSeconds(401));
                for (int s = 402; s <= 498; s += 2) g.Sample(false, false, null, 0, t0.AddSeconds(s), raise);
                g.Locked(false, t0.AddSeconds(500));
                for (int s = 502; s <= 528; s += 2) g.Sample(false, false, null, 0, t0.AddSeconds(s), raise);
                Eq(log.Count, 1, "after the unlock the thirty seconds count from the unlock");
                g.Sample(false, false, null, 0, t0.AddSeconds(530), raise);
                Eq(log.Count, 2, "and then it is closed");

                // through the engine: the lock signal is what tells the watch
                RuleEngine e = EngineWith(NewRule("end", "GameEnd", "", "MusicPause", ""));
                e.Watch(false, true, "valorant", 10, t0);
                e.Watch(false, true, "valorant", 10, t0.AddSeconds(2));
                Eq(e.Game, "valorant", "the engine knows the game");
                e.Signal(TriggerKind.Lock, null, t0.AddSeconds(3));
                for (int s = 4; s <= 120; s += 2) e.Watch(false, false, null, 0, t0.AddSeconds(s));
                Check(!e.Pending, "locked: no 'closed'");
                e.Signal(TriggerKind.Unlock, null, t0.AddSeconds(121));
                for (int s = 122; s <= 152; s += 2) e.Watch(false, false, null, 0, t0.AddSeconds(s));
                Eq(Ids(e.Drain(t0.AddSeconds(152))), "end", "unlocked and gone for thirty seconds: closed");
            });

            Run("games: a sleep does not count as time away", () =>
            {
                var g = new GameWatch();
                var log = new List<string>();
                Action<TriggerKind, string> raise = (k, n) => log.Add(k + " " + n);
                g.Sample(false, true, "valorant", 10, t0, raise);
                g.Sample(false, true, "valorant", 10, t0.AddSeconds(2), raise);
                g.Sample(false, false, null, 0, t0.AddHours(3), raise);
                Eq(log.Count, 1, "the first look after three hours of sleep closes nothing");
                g.Sample(false, true, "valorant", 10, t0.AddHours(3).AddSeconds(2), raise);
                Eq(log.Count, 1, "and the game is still the open one");
            });

            // ------------------------------------------------------------------ every day at

            TimeZoneInfo zone = RuleZone();

            Run("daily: fires when its minute comes, once", () =>
            {
                var c = new DailyClock(zone);
                c.SetTimes(new[] { "23:00" });
                List<string> fired = RunClock(c, RuleUtc(zone, 2026, 12, 4, 22, 59, 0), RuleUtc(zone, 2026, 12, 4, 23, 1, 0));
                Eq(string.Join(",", fired.ToArray()), "23:00", "at 23:00, once");
                Eq(c.DueUtc, RuleUtc(zone, 2026, 12, 5, 23, 0, 0), "next: tomorrow at 23:00");
                var c2 = new DailyClock(zone);
                c2.SetTimes(new[] { "23:00" });
                c2.Tick(RuleUtc(zone, 2026, 12, 4, 22, 59, 59));
                Check(c2.Tick(RuleUtc(zone, 2026, 12, 4, 22, 59, 59).AddMilliseconds(750)) == null, "not a moment early");
                Check(c2.Tick(RuleUtc(zone, 2026, 12, 4, 23, 0, 0)) != null, "on the minute");
            });

            Run("daily: starting the app after the time does not fire it", () =>
            {
                var c = new DailyClock(zone);
                c.SetTimes(new[] { "23:00" });
                List<string> fired = RunClock(c, RuleUtc(zone, 2026, 12, 4, 23, 2, 0), RuleUtc(zone, 2026, 12, 4, 23, 4, 0));
                Eq(fired.Count, 0, "started at 23:02: nothing today");
                Eq(c.DueUtc, RuleUtc(zone, 2026, 12, 5, 23, 0, 0), "tomorrow it is");
            });

            Run("daily: a sleep across the time, within and beyond five minutes", () =>
            {
                var c = new DailyClock(zone);
                c.SetTimes(new[] { "23:00" });
                c.Tick(RuleUtc(zone, 2026, 12, 4, 22, 50, 0));
                c.Tick(RuleUtc(zone, 2026, 12, 4, 22, 50, 1));
                List<string> due = c.Tick(RuleUtc(zone, 2026, 12, 4, 23, 4, 30));
                Check(due != null && due.Count == 1 && due[0] == "23:00", "woken four and a half minutes late: it still fires");
                Check(c.Tick(RuleUtc(zone, 2026, 12, 4, 23, 4, 31)) == null, "once");

                var late = new DailyClock(zone);
                late.SetTimes(new[] { "23:00" });
                late.Tick(RuleUtc(zone, 2026, 12, 4, 22, 50, 0));
                late.Tick(RuleUtc(zone, 2026, 12, 4, 22, 50, 1));
                Check(late.Tick(RuleUtc(zone, 2026, 12, 4, 23, 6, 0)) == null, "woken six minutes late: skipped for today");
                Eq(late.DueUtc, RuleUtc(zone, 2026, 12, 5, 23, 0, 0), "tomorrow it is");

                var two = new DailyClock(zone);
                two.SetTimes(new[] { "22:50", "23:00" });
                two.Tick(RuleUtc(zone, 2026, 12, 4, 22, 40, 0));
                two.Tick(RuleUtc(zone, 2026, 12, 4, 22, 40, 1));
                List<string> both = two.Tick(RuleUtc(zone, 2026, 12, 4, 23, 3, 0));
                Check(both != null && both.Count == 1 && both[0] == "23:00", "of two times slept over, only the one within five minutes fires");

                var days = new DailyClock(zone);
                days.SetTimes(new[] { "23:00" });
                days.Tick(RuleUtc(zone, 2026, 12, 4, 22, 0, 0));
                days.Tick(RuleUtc(zone, 2026, 12, 4, 22, 0, 1));
                Check(days.Tick(RuleUtc(zone, 2026, 12, 7, 9, 0, 0)) == null, "three days asleep: nothing is made up for");
                Eq(days.DueUtc, RuleUtc(zone, 2026, 12, 7, 23, 0, 0), "tonight it is");
            });

            Run("daily: the clock set backwards", () =>
            {
                var c = new DailyClock(zone);
                c.SetTimes(new[] { "23:00" });
                List<string> fired = RunClock(c, RuleUtc(zone, 2026, 12, 4, 22, 59, 50), RuleUtc(zone, 2026, 12, 4, 23, 0, 10));
                Eq(fired.Count, 1, "fired at 23:00");
                fired = RunClock(c, RuleUtc(zone, 2026, 12, 4, 22, 50, 0), RuleUtc(zone, 2026, 12, 4, 23, 1, 0));
                Eq(fired.Count, 0, "set back ten minutes: the same 23:00 does not fire a second time");
                fired = RunClock(c, RuleUtc(zone, 2026, 12, 5, 22, 59, 50), RuleUtc(zone, 2026, 12, 5, 23, 0, 10));
                Eq(fired.Count, 1, "the next day it fires as usual");

                var before = new DailyClock(zone);
                before.SetTimes(new[] { "23:00" });
                before.Tick(RuleUtc(zone, 2026, 12, 4, 22, 58, 0));
                before.Tick(RuleUtc(zone, 2026, 12, 4, 22, 58, 1));
                Check(before.Tick(RuleUtc(zone, 2026, 12, 4, 22, 30, 0)) == null, "set back before it fired: nothing happens at that moment");
                fired = RunClock(before, RuleUtc(zone, 2026, 12, 4, 22, 30, 1), RuleUtc(zone, 2026, 12, 4, 23, 0, 5));
                Eq(fired.Count, 1, "and it fires once when 23:00 comes");
            });

            Run("daily: the day the clocks go forward", () =>
            {
                // 8 March 2026: 02:00 becomes 03:00, so 02:30 does not exist
                var c = new DailyClock(zone);
                c.SetTimes(new[] { "02:30" });
                DateTime oneFiftyNine = RuleUtc(zone, 2026, 3, 8, 1, 59, 0);
                List<string> fired = RunClock(c, oneFiftyNine, oneFiftyNine.AddMinutes(1).AddSeconds(-1));
                Eq(fired.Count, 0, "nothing before the hour is skipped");
                fired = RunClock(c, oneFiftyNine.AddMinutes(1), oneFiftyNine.AddMinutes(3));
                Eq(string.Join(",", fired.ToArray()), "02:30", "it fires at the next minute that exists (03:00)");
                Eq(c.DueUtc, RuleUtc(zone, 2026, 3, 9, 2, 30, 0), "the next day at 02:30 as usual");

                var both = new DailyClock(zone);
                both.SetTimes(new[] { "02:30", "03:00" });
                both.Tick(oneFiftyNine);
                fired = RunClock(both, oneFiftyNine.AddSeconds(1), oneFiftyNine.AddMinutes(3));
                Eq(string.Join(",", fired.OrderBy(x => x).ToArray()), "02:30,03:00", "a time that lands on the same moment as another: both fire");
            });

            Run("daily: the day an hour exists twice", () =>
            {
                // 1 November 2026: 02:00 becomes 01:00, so 01:30 comes twice
                var c = new DailyClock(zone);
                c.SetTimes(new[] { "01:30" });
                DateTime first = new DateTime(2026, 11, 1, 8, 30, 0, DateTimeKind.Utc);    // 01:30 summer time
                DateTime second = first.AddHours(1);                                         // 01:30 winter time
                List<string> fired = RunClock(c, first.AddMinutes(-1), first.AddMinutes(1));
                Eq(fired.Count, 1, "it fires at the first 01:30");
                fired = RunClock(c, first.AddMinutes(1).AddMilliseconds(250), second.AddMinutes(2));
                Eq(fired.Count, 0, "and not at the second");
                Eq(c.DueUtc, RuleUtc(zone, 2026, 11, 2, 1, 30, 0), "the next day at 01:30");
            });

            Run("daily: two rules at the same minute, midnight, and a rule edited while waiting", () =>
            {
                RuleEngine e = new RuleEngine(zone, null);
                e.SetRules(new[] { NewRule("a", "DailyTime", "23:00", "MusicPause", ""), NewRule("b", "DailyTime", "23:00", "FocusEnd", ""), NewRule("c", "DailyTime", "00:00", "LightOff", "") });
                var ran = new List<string>();
                for (DateTime t = RuleUtc(zone, 2026, 12, 4, 22, 59, 58); t <= RuleUtc(zone, 2026, 12, 5, 0, 0, 2); t = t.AddMilliseconds(250))
                    if (e.Tick(t)) foreach (RuleRun r in e.Drain(t)) ran.Add(r.Rule.Id + "@" + TimeZoneInfo.ConvertTimeFromUtc(t, zone).ToString("HH:mm:ss", CultureInfo.InvariantCulture));
                Eq(string.Join(",", ran.ToArray()), "a@23:00:00,b@23:00:00,c@00:00:00", "both rules at 23:00 in list order, then midnight");

                var c = new DailyClock(zone);
                c.SetTimes(new[] { "23:00" });
                c.Tick(RuleUtc(zone, 2026, 12, 4, 22, 0, 0));
                c.SetTimes(new[] { "22:05" });
                List<string> fired = RunClock(c, RuleUtc(zone, 2026, 12, 4, 22, 0, 1), RuleUtc(zone, 2026, 12, 4, 23, 30, 0));
                Eq(string.Join(",", fired.ToArray()), "22:05", "the new time fires, the old one does not");
                c.SetTimes(new[] { "22:05" });
                Eq(c.DueUtc, RuleUtc(zone, 2026, 12, 5, 22, 5, 0), "saving the same time again changes nothing");
                c.SetTimes(new[] { "22:00" });
                fired = RunClock(c, RuleUtc(zone, 2026, 12, 4, 23, 30, 1), RuleUtc(zone, 2026, 12, 4, 23, 31, 0));
                Eq(fired.Count, 0, "a time edited to one that has passed waits for tomorrow");
                c.SetTimes(new string[0]);
                Check(c.Tick(RuleUtc(zone, 2026, 12, 6, 0, 0, 0)) == null && c.DueUtc == DateTime.MaxValue, "no times: nothing is due");

                Rule off = NewRule("off", "DailyTime", "23:00", "MusicPause", "");
                off.On = false;
                RuleEngine quiet = new RuleEngine(zone, null);
                quiet.SetRules(new[] { off });
                bool any = false;
                for (DateTime t = RuleUtc(zone, 2026, 12, 4, 22, 59, 58); t <= RuleUtc(zone, 2026, 12, 4, 23, 0, 2); t = t.AddMilliseconds(250)) any |= quiet.Tick(t);
                Check(!any, "a daily rule that is switched off does not fire");
            });

            // ------------------------------------------------------------------ calendar reminders

            Run("reminders: each lead fires when it is reached, once per event", () =>
            {
                foreach (int lead in RuleCheck.Leads)
                {
                    DateTime start = t0.AddHours(2);
                    var events = new List<CalendarEvent> { Ev("k1", "Calculus II", start) };
                    var asked = new List<TimeSpan>();
                    var e = new RuleEngine(zone, (a, b) => { asked.Add(b - a); return events.Where(x => x.EndUtc > a && x.StartUtc < b).ToList(); });
                    e.SetRules(new[] { NewRule("r", "EventSoon", lead.ToString(CultureInfo.InvariantCulture), "Message", "") });
                    Check(e.WantsCalendar, "lead " + lead + ": the calendar is asked to stay fresh");
                    var ran = new List<double>();
                    for (DateTime t = start.AddMinutes(-lead - 3); t <= start.AddMinutes(4); t = t.AddSeconds(1))
                        if (e.Tick(t)) foreach (RuleRun r in e.Drain(t)) { ran.Add((start - t).TotalMinutes); Check(r.Event == events[0] && !r.Manual, "lead " + lead + ": the run carries its event"); }
                    Eq(ran.Count, 1, "lead " + lead + ": once");
                    if (ran.Count == 1) Check(ran[0] <= lead && ran[0] > lead - 0.02, "lead " + lead + ": at its moment, not up to a minute late (" + ran[0] + " min before)");
                    Check(asked.Count >= 6 && asked.Count <= lead + 10, "lead " + lead + ": the calendar is asked once a minute, not every tick (" + asked.Count + " times)");
                    Check(asked.All(x => x == TimeSpan.FromMinutes(lead + 2)), "lead " + lead + ": from a minute back to the lead plus a minute");
                }
            });

            Run("reminders: none falls between two looks at the calendar", () =>
            {
                // the app ticks four times a second and looks at the calendar once a minute; wherever those looks fall
                // against the start of an event, "at the start" and "10 min before" must each come, once, at their moment
                foreach (string lead in new[] { "0", "10" })
                    foreach (double phase in new[] { 0.0, 0.1, 0.2, 0.25, 0.3, 29.9, 59.8, 59.9 })
                    {
                        DateTime start = t0.AddHours(2);
                        // an event without a length (start = end), kept by a calendar that answers with what overlaps
                        var events = new List<CalendarEvent> { new CalendarEvent { Key = "k", Title = "Quiz", StartUtc = start, EndUtc = start, Calendar = "School" } };
                        var e = new RuleEngine(zone, (a, b) => events.Where(x => x.EndUtc > a && x.StartUtc < b).ToList());
                        e.SetRules(new[] { NewRule("r", "EventSoon", lead, "Message", "") });
                        var ran = new List<double>();
                        // a tick is never exactly on time: 0.26 s apart, starting at an odd moment
                        for (DateTime t = start.AddMinutes(-15).AddSeconds(-phase); t <= start.AddMinutes(3); t = t.AddSeconds(0.26))
                            if (e.Tick(t)) foreach (RuleRun r in e.Drain(t)) ran.Add((t - start.AddMinutes(-int.Parse(lead, CultureInfo.InvariantCulture))).TotalSeconds);
                        Eq(ran.Count, 1, "lead " + lead + ", phase " + phase + ": once");
                        if (ran.Count == 1) Check(ran[0] >= 0 && ran[0] < 0.3, "lead " + lead + ", phase " + phase + ": on the first tick after its moment (" + ran[0] + " s)");
                    }
            });

            Run("rules: a clock set back does not stretch the ten-minute rest", () =>
            {
                RuleEngine e = EngineWith(NewRule("a", "Lock", "", "MusicPause", ""));
                Rule manual = NewRule("m", "", "", "FocusPause", "");
                DateTime t = t0;
                for (int i = 0; i < 13; i++) { e.RunNow(manual, "k"); e.Tick(t); e.Drain(t); t = t.AddSeconds(1); }
                Check(e.Paused(t), "thirteen runs in a minute: the rules rest");
                DateTime back = t.AddHours(-3);      // the clock is set back three hours
                e.Tick(back);
                Check(e.Paused(back), "still resting right after the clock went back");
                Check(e.PausedUntilUtc <= back.AddMinutes(10), "but for ten minutes from now at the most, not for three hours");
                DateTime later = back.AddMinutes(10).AddSeconds(1);
                e.Tick(later);
                e.Signal(TriggerKind.Lock, null, later);
                Eq(Ids(e.Drain(later)), "a", "and afterwards the rules work again");
            });

            Run("reminders: all-day events, moved events, repeating events", () =>
            {
                DateTime start = t0.AddHours(1);
                var events = new List<CalendarEvent>
                {
                    new CalendarEvent { Key = "allday", Title = "Holiday", StartUtc = start, EndUtc = start.AddDays(1), AllDay = true },
                    Ev("moved", "Lab", start),
                    Ev("weekly#1", "Seminar", start),
                    Ev("", "No key", start),
                };
                var e = new RuleEngine(zone, (a, b) => events.Where(x => x.EndUtc > a && x.StartUtc < b).ToList());
                e.SetRules(new[] { NewRule("r", "EventSoon", "10", "Message", "") });
                var ran = new List<string>();
                Action<DateTime, DateTime> go = (from, to) =>
                {
                    for (DateTime t = from; t <= to; t = t.AddSeconds(5))
                        if (e.Tick(t)) foreach (RuleRun r in e.Drain(t)) ran.Add(r.Event.Title);
                };
                go(start.AddMinutes(-12), start.AddMinutes(-5));
                Eq(string.Join(",", ran.OrderBy(x => x).ToArray()), "Lab,No key,Seminar", "the timed events remind, the all-day one does not; two at the same time both do");

                // the calendar is fetched again: new objects, the same occurrences
                ran.Clear();
                events[1] = Ev("moved", "Lab", start);
                events[2] = Ev("weekly#1", "Seminar", start);
                events[3] = Ev("", "No key", start);
                go(start.AddMinutes(-5).AddSeconds(5), start.AddMinutes(-3));
                Eq(ran.Count, 0, "an unchanged event never reminds twice, also after a fetch");

                // the lab is moved an hour later after its reminder showed
                events[1] = Ev("moved", "Lab", start.AddHours(1));
                go(start.AddMinutes(-3).AddSeconds(5), start.AddMinutes(55));
                Eq(string.Join(",", ran.ToArray()), "Lab", "an event that was moved reminds again for its new time");

                // next week's occurrence of the seminar
                ran.Clear();
                DateTime next = start.AddDays(7);
                events.Clear();
                events.Add(Ev("weekly#2", "Seminar", next));
                go(next.AddMinutes(-12), next.AddMinutes(2));
                Eq(string.Join(",", ran.ToArray()), "Seminar", "a repeating event's next occurrence reminds again");
            });

            Run("reminders: an event that is close when the app starts, other actions, no rule", () =>
            {
                DateTime start = t0.AddMinutes(20);
                var events = new List<CalendarEvent> { Ev("k", "Physics", start) };
                int asked = 0;
                var e = new RuleEngine(zone, (a, b) => { asked++; return events.Where(x => x.EndUtc > a && x.StartUtc < b).ToList(); });
                e.SetRules(new[] { NewRule("msg", "EventSoon", "30", "Message", ""), NewRule("pause", "EventSoon", "30", "MusicPause", "") });
                Check(e.Tick(t0), "started twenty minutes before an event with a thirty-minute lead: it is due at once");
                Eq(Ids(e.Drain(t0)), "msg,pause", "every rule for it runs, in list order");
                for (DateTime t = t0.AddSeconds(1); t < start.AddMinutes(3); t = t.AddSeconds(10)) Check(!e.Tick(t), "and never again");

                asked = 0;
                Rule off = NewRule("off", "EventSoon", "10", "Message", "");
                off.On = false;
                e.SetRules(new[] { off, NewRule("x", "Lock", "", "MusicPause", "") });
                Check(!e.WantsCalendar, "no reminder rule is on: the calendar need not stay fresh");
                for (DateTime t = t0; t < t0.AddMinutes(5); t = t.AddSeconds(1)) e.Tick(t);
                Eq(asked, 0, "and it is never asked");

                var broken = new RuleEngine(zone, (a, b) => { throw new InvalidOperationException("calendar is busy"); });
                broken.SetRules(new[] { NewRule("r", "EventSoon", "10", "Message", "") });
                Check(!broken.Tick(t0), "a calendar that fails breaks nothing");
            });

            Run("reminders: the words on the card", () =>
            {
                DateTime start = t0.AddHours(30);
                Eq(ReminderText.Line(start, start.AddMinutes(-10)), "Starts in 10 min", "ten minutes");
                Eq(ReminderText.Line(start, start.AddSeconds(-9 * 60 - 20)), "Starts in 10 min", "minutes round up");
                Eq(ReminderText.Line(start, start.AddSeconds(-5)), "Starts in 1 min", "at least one");
                Eq(ReminderText.Line(start, start.AddMinutes(-60)), "Starts in 1 hour", "the one-hour lead");
                Eq(ReminderText.Line(start, start.AddMinutes(-59).AddSeconds(-30)), "Starts in 1 hour", "the one-hour lead, looked at half a minute late");
                Eq(ReminderText.Line(start, start.AddMinutes(-115)), "Starts in 1 h 55 min", "under two hours");
                Eq(ReminderText.Line(start, start.AddMinutes(-200)), "Starts in 3 h", "whole hours, rounded down");
                Eq(ReminderText.Line(start, start.AddHours(-23.9)), "Starts in 23 h", "just under a day");
                Eq(ReminderText.Line(start, start.AddHours(-30)), "Starts in 1 day", "one day");
                Eq(ReminderText.Line(start, start.AddHours(-80)), "Starts in 3 days", "whole days, rounded down");
                Eq(ReminderText.Line(start, start), "Starts now", "at the start");
                Eq(ReminderText.Line(start, start.AddSeconds(59)), "Starts now", "within the first minute");
                Eq(ReminderText.Line(start, start.AddSeconds(130)), "Started 2 min ago", "afterwards");

                DateTime ten = new DateTime(2026, 12, 4, 10, 0, 0);
                Eq(ReminderText.Short("Calculus II", ten, us), "10:00 AM Calculus II", "the time first");
                string cut = ReminderText.Short("Introduction to Psychology", ten, us);
                Check(cut.Length <= 26 && cut.StartsWith("10:00 AM Introduction", StringComparison.Ordinal) && cut.EndsWith("\u2026", StringComparison.Ordinal), "only the title is cut, with an ellipsis (" + cut + ")");
                Eq(ReminderText.Short("Introduction to Psychology", ten, inv).Length, 26, "at most 26 letters");
                Eq(ReminderText.Short("", ten, inv), "10:00 No title", "an event without a title");
                Eq(ReminderText.Title("  Calculus II "), "Calculus II", "the title as it is");
                Eq(ReminderText.Title(new string('a', 137)), new string('a', 60) + "\u2026", "cut to 60 letters plus an ellipsis");
                Eq(ReminderText.Title(null), "No title", "no title");
                Eq(RuleText.Cut("Time to sleep", 26), "Time to sleep", "a short text is not cut");
                Eq(RuleText.Cut(new string('m', 40), 26).Length, 26, "a message's short text is cut to 26");

                Eq(ReminderText.Key(Ev("abc", "Lab", start)), "abc", "the calendar's own key");
                Eq(ReminderText.Key(Ev("", "Lab", start)), "School\nLab", "without one: the calendar's name plus the title");
            });

            Run("reminders: the next event for Run now", () =>
            {
                var events = new List<CalendarEvent>
                {
                    Ev("past", "Earlier", t0.AddMinutes(-30)),
                    new CalendarEvent { Key = "allday", Title = "Holiday", StartUtc = t0.AddHours(1), EndUtc = t0.AddHours(25), AllDay = true },
                    Ev("later", "Later", t0.AddDays(3)),
                    Ev("soon", "Soon", t0.AddHours(3)),
                };
                Eq(ReminderText.Next(events, t0).Title, "Soon", "the first timed event that has not started");
                Check(ReminderText.Next(new List<CalendarEvent> { Ev("far", "Far", t0.AddDays(8)) }, t0) == null, "nothing within seven days");
                Check(ReminderText.Next(new List<CalendarEvent>(), t0) == null && ReminderText.Next(null, t0) == null, "no events");
            });

            // ------------------------------------------------------------------ doing

            Run("actions: every stored name reaches its own method", () =>
            {
                var hands = new RecordingHands();
                var note = new IslandNote { Title = "Time to sleep" };
                Func<string, bool> there = p => true;
                Check(RuleRunner.Run(hands, ActionKind.MusicPause, "", null, there) == null, "done is null");
                RuleRunner.Run(hands, ActionKind.MusicPlay, "", null, there);
                RuleRunner.Run(hands, ActionKind.MusicNext, "", null, there);
                RuleRunner.Run(hands, ActionKind.VolumeSet, "30", null, there);
                RuleRunner.Run(hands, ActionKind.VolumeMute, "", null, there);
                RuleRunner.Run(hands, ActionKind.VolumeUnmute, "", null, there);
                RuleRunner.Run(hands, ActionKind.AppMute, "discord|Discord", null, there);
                RuleRunner.Run(hands, ActionKind.AppUnmute, "discord|Discord", null, there);
                RuleRunner.Run(hands, ActionKind.FocusStart, "", null, there);
                RuleRunner.Run(hands, ActionKind.FocusPause, "", null, there);
                RuleRunner.Run(hands, ActionKind.FocusEnd, "", null, there);
                RuleRunner.Run(hands, ActionKind.TimerStart, "25|Report", null, there);
                RuleRunner.Run(hands, ActionKind.Message, "Time to sleep", note, there);
                RuleRunner.Run(hands, ActionKind.Open, " \"C:\\Games\\plan.txt\" ", null, there);
                RuleRunner.Run(hands, ActionKind.LightOn, "", null, there);
                RuleRunner.Run(hands, ActionKind.LightOff, "", null, there);
                RuleRunner.Run(hands, ActionKind.LyricsOn, "", null, there);
                RuleRunner.Run(hands, ActionKind.LyricsOff, "", null, there);
                RuleRunner.Run(hands, ActionKind.Style, "Meadow", null, there);
                Eq(string.Join(";", hands.Calls.ToArray()),
                    "MusicPause;MusicPlay;MusicNext;VolumeSet 30;VolumeMute True;VolumeMute False;AppMute discord Discord True;AppMute discord Discord False;"
                    + "FocusStart;FocusPause;FocusEnd;TimerStart 25 Report;Message Time to sleep;Open C:\\Games\\plan.txt;Light True;Light False;Lyrics True;Lyrics False;Style Meadow",
                    "one call per action, with its value");

                hands.Calls.Clear();
                Eq(RuleRunner.Run(hands, ActionKind.Open, @"C:\Games\gone.txt", null, p => false), RuleText.FileNotFound, "a file that is gone when the rule runs");
                Eq(RuleRunner.Run(hands, ActionKind.Open, "ms-settings:display", null, there), RuleText.CouldNotOpen, "a target that is not allowed");
                Eq(RuleRunner.Run(hands, ActionKind.Style, "Neon2099", null, there), RuleText.OtherVersion, "a theme that does not exist");
                Eq(RuleRunner.Run(hands, ActionKind.VolumeSet, "loud", null, there), RuleText.NotComplete, "a volume that is no number");
                Eq(RuleRunner.Run(hands, ActionKind.AppMute, "", null, there), RuleText.NotComplete, "no program");
                Eq(RuleRunner.Run(hands, ActionKind.Message, "", null, there), RuleText.NotComplete, "no card");
                Eq(hands.Calls.Count, 0, "and none of these reaches the hands");
                hands.Answer = RuleText.NothingPlaying;
                Eq(RuleRunner.Run(hands, ActionKind.MusicPause, "", null, there), RuleText.NothingPlaying, "a reason is handed back as it is");
            });

            Run("actions: the dry runner writes one line per action and touches nothing else", () =>
            {
                string dir = Path.Combine(Path.GetTempPath(), "ff-rules-test-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    string log = Path.Combine(dir, "automations.log");
                    var shown = new List<IslandNote>();
                    var dry = new DryRuleActions(log, () => new DateTime(2026, 12, 4, 15, 30, 2), n => shown.Add(n));
                    Check(!File.Exists(log), "nothing is written before an action");
                    var note = new IslandNote { Title = "Time to sleep" };
                    Func<string, bool> never = p => { throw new InvalidOperationException("the dry runner looked at the disk"); };
                    int done = 0;
                    dry.About("When a game opens");
                    foreach (ActionKind k in Enum.GetValues(typeof(ActionKind)))
                    {
                        string arg = k == ActionKind.TimerStart ? "25|Report" : k == ActionKind.VolumeSet || k == ActionKind.BrightnessSet ? "30" : (k == ActionKind.AppMute || k == ActionKind.AppUnmute ? "discord|Discord" : (k == ActionKind.Style ? "Meadow" : (k == ActionKind.Open ? "https://example.com/a" : "Time to sleep")));
                        Check(RuleRunner.Run(dry, k, arg, note, never) == null, k + " counts as done");
                        done++;
                    }
                    string[] lines = File.ReadAllLines(log);
                    Eq(lines.Length, done, "one line per action");
                    Eq(lines[0], "2026-12-04 15:30:02 dry MusicPause (rule \"When a game opens\")", "the line says when, what and for which rule");
                    string all = string.Join("\n", lines);
                    foreach (string expect in new[] { "dry MusicPlay ", "dry MusicNext ", "dry VolumeSet 30 ", "dry VolumeMute ", "dry VolumeUnmute ", "dry AppMute Discord ", "dry AppUnmute Discord ",
                        "dry FocusStart ", "dry FocusPause ", "dry FocusEnd ", "dry TimerStart 25 Report ", "dry Message \"Time to sleep\" ", "dry Open https://example.com/a ", "dry LightOn ", "dry LightOff ", "dry LyricsOn ", "dry LyricsOff ", "dry Style Meadow " })
                        Check(all.Contains(expect + "(rule \"When a game opens\")"), "a line for: " + expect.Trim());
                    Check(lines.All(l => l.StartsWith("2026-12-04 15:30:02 dry ", StringComparison.Ordinal)), "every line is marked dry");
                    Eq(shown.Count, 1, "only the message is handed on, to be shown as a card");
                    Check(ReferenceEquals(shown[0], note), "and it is the card it was given");
                    Eq(Directory.GetFileSystemEntries(dir).Length, 1, "the log is the only file it made");
                    var silent = new DryRuleActions(Path.Combine(dir, "no-such-folder", "x.log"), () => DateTime.MinValue, null);
                    Check(silent.MusicPause() == null && silent.Message(note) == null, "a log that cannot be written breaks nothing");
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
            });
        }
    }
}
