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
        private static Reminder Once(string text, string at)
        {
            return new Reminder { Text = text, On = true, Days = 0, At = at };
        }

        private static Reminder Weekly(string text, int days, string at)
        {
            return new Reminder { Text = text, On = true, Days = days, At = at };
        }

        private static bool About(double a, double b) { return Math.Abs(a - b) < 1e-9; }

        /// <summary>Unit tests of: timer, stopwatch and reminders.</summary>
        private static void TimeTests()
        {
            DateTime t0 = new DateTime(2026, 12, 4, 20, 0, 0, DateTimeKind.Utc);
            CultureInfo inv = CultureInfo.InvariantCulture, us = CultureInfo.GetCultureInfo("en-US"), gb = CultureInfo.GetCultureInfo("en-GB"), de = CultureInfo.GetCultureInfo("de-DE");
            TimeZoneInfo zone = RuleZone();     // UTC-8, clocks forward on the second Sunday of March, back on the first of November
            TimeSpan min = TimeSpan.FromMinutes(1);

            // ------------------------------------------------------------------ the free timer

            Run("timer: at rest, started, up, again, reset", () =>
            {
                var t = new FreeTimer();
                Eq(t.State, FreeTimerState.Idle, "a new timer is at rest");
                Eq(t.Minutes, 25, "25 minutes to begin with");
                Eq(t.Left(t0), TimeSpan.FromMinutes(25), "at rest it shows the chosen length");
                Check(About(t.Fraction(t0), 1), "and a full ring");
                Check(!t.IsActive && !t.Reset(), "nothing to reset");
                Check(t.SetMinutes(10) && t.Start(t0, false), "a length is chosen and it starts");
                Eq(t.State, FreeTimerState.Running, "running");
                Eq(t.EndUtc, t0.AddMinutes(10), "the end is a moment");
                Check(!t.Start(t0, false) && !t.SetMinutes(5) && t.Minutes == 10, "while it runs it cannot be started again or given another length");
                Eq(t.Left(t0.AddMinutes(4)), TimeSpan.FromMinutes(6), "six minutes left after four");
                Check(About(t.Fraction(t0.AddMinutes(4)), 0.6), "the ring is at six tenths");
                Check(!t.Tick(t0.AddMinutes(10).AddSeconds(-1)), "not up one second before the end");
                Eq(t.State, FreeTimerState.Running, "still running");
                Check(t.Tick(t0.AddMinutes(10)), "up at the end");
                Eq(t.State, FreeTimerState.Done, "the time is up");
                Check(!t.Tick(t0.AddMinutes(11)), "it says so once");
                Eq(t.Left(t0.AddMinutes(11)), TimeSpan.Zero, "nothing left");
                Check(About(t.Fraction(t0.AddMinutes(11)), 0), "an empty ring");
                Eq(t.EndUtc, t0.AddMinutes(10), "it remembers when it ended");
                Check(t.Start(t0.AddMinutes(12), false), "Again");
                Eq(t.EndUtc, t0.AddMinutes(22), "the same length once more");
                Check(t.Reset(), "Reset");
                Eq(t.State, FreeTimerState.Idle, "at rest again");
                Eq(t.Left(t0), TimeSpan.FromMinutes(10), "with the chosen length");
            });

            Run("timer: pause and resume", () =>
            {
                var t = new FreeTimer();
                t.SetMinutes(10);
                Check(!t.Pause(t0) && !t.Resume(t0), "nothing to pause or resume at rest");
                t.Start(t0, false);
                Check(t.Pause(t0.AddMinutes(3)), "paused after three minutes");
                Eq(t.State, FreeTimerState.Paused, "paused");
                Check(t.IsActive, "a paused timer is still a timer");
                Check(!t.Pause(t0.AddMinutes(4)), "not twice");
                Eq(t.Left(t0.AddHours(5)), TimeSpan.FromMinutes(7), "what is left does not change while it is paused");
                Check(!t.Tick(t0.AddHours(5)), "and it does not end");
                Check(t.Resume(t0.AddMinutes(20)), "resumed");
                Eq(t.EndUtc, t0.AddMinutes(27), "the end moved by the pause");
                Check(!t.Resume(t0.AddMinutes(21)), "not twice");
                Check(!t.Tick(t0.AddMinutes(26)) && t.Tick(t0.AddMinutes(27)), "up seven minutes after the resume");
                Eq(t.Total, TimeSpan.FromMinutes(10), "ten minutes in all");
            });

            Run("timer: one more minute", () =>
            {
                var t = new FreeTimer();
                t.SetMinutes(10);
                Check(!t.AddMinute(t0), "not at rest");
                t.Start(t0, false);
                Check(t.AddMinute(t0.AddMinutes(2)), "while it runs");
                Eq(t.EndUtc, t0.AddMinutes(11), "the end is a minute later");
                Eq(t.Total, TimeSpan.FromMinutes(11), "eleven minutes in all");
                Eq(t.Minutes, 10, "the chosen length stays");
                t.Pause(t0.AddMinutes(3));
                Check(t.AddMinute(t0.AddMinutes(4)), "while it is paused");
                Eq(t.Left(t0.AddMinutes(4)), TimeSpan.FromMinutes(9), "a minute more is left");
                Eq(t.Total, TimeSpan.FromMinutes(12), "twelve in all");
                t.Reset();
                t.Start(t0, false);
                Eq(t.Total, TimeSpan.FromMinutes(10), "a new run has the chosen length again");
                Check(t.AddMinute(t0.AddMinutes(10).AddSeconds(5)), "pressed in the last moment, just after the end, before the tick");
                Eq(t.EndUtc, t0.AddMinutes(11).AddSeconds(5), "it gives a whole minute from now");
                var longest = new FreeTimer();
                longest.SetMinutes(FreeTimer.MaxMinutes);
                longest.Start(t0, false);
                Check(!longest.AddMinute(t0), "never more than twelve hours in all");
                Eq(longest.Left(t0.AddHours(-1)), TimeSpan.FromHours(12), "a clock that is set back never shows more than the whole");
            });

            Run("timer: lengths, labels and the stepper", () =>
            {
                Eq(FreeTimer.ClampMinutes(0), 1, "at least a minute");
                Eq(FreeTimer.ClampMinutes(-5), 1, "also for nonsense");
                Eq(FreeTimer.ClampMinutes(721), 720, "at most twelve hours");
                Eq(string.Join(",", FreeTimer.Presets.Select(p => p.ToString(inv)).ToArray()), "5,10,15,25", "the one-tap lengths");
                var t = new FreeTimer();
                t.SetMinutes(100000);
                Eq(t.Minutes, 720, "a length is brought into range");
                t.SetLabel("  Report\r\n ");
                Eq(t.Label, "Report", "a label is one clean line");
                Eq(FreeTimer.CleanLabel(null), "", "no label");
                Eq(FreeTimer.CleanLabel(new string('x', 50)).Length, 30, "thirty letters at most");
                Eq(FreeTimer.CleanLabel("a\tb"), "a b", "a tab becomes a space");
                Eq(FreeTimer.Step(5, 1), 6, "by one below ten");
                Eq(FreeTimer.Step(10, -1), 9, "and down");
                Eq(FreeTimer.Step(10, 1), 15, "by five from ten");
                Eq(FreeTimer.Step(12, 1), 15, "an odd length goes to the next five");
                Eq(FreeTimer.Step(12, -1), 10, "or the five below");
                Eq(FreeTimer.Step(15, -1), 10, "five down");
                Eq(FreeTimer.Step(59, 1), 60, "up to the hour");
                Eq(FreeTimer.Step(60, 1), 75, "by fifteen after an hour");
                Eq(FreeTimer.Step(64, 1), 75, "an odd length goes to the next quarter");
                Eq(FreeTimer.Step(75, -1), 60, "a quarter down");
                Eq(FreeTimer.Step(61, -1), 60, "down to the hour");
                Eq(FreeTimer.Step(1, -1), 1, "not below a minute");
                Eq(FreeTimer.Step(720, 1), 720, "not above twelve hours");
                Eq(FreeTimer.Step(30, 0), 30, "no step, no change");
            });

            Run("timer: still right after the app was closed", () =>
            {
                var t = new FreeTimer();
                t.SetMinutes(10);
                t.SetLabel("Report");
                t.Start(t0, false);
                t.AddMinute(t0);
                FreeTimerData d = t.ToData();
                Eq(d.State, "Running", "the state is kept by its name");
                Eq(d.EndUtcTicks, t0.AddMinutes(11).Ticks, "and the end as a moment, not a count");
                bool tell;
                FreeTimer back = FreeTimer.FromData(d, t0.AddMinutes(3), out tell);
                Eq(back.State, FreeTimerState.Running, "started again three minutes later: it still runs");
                Check(!tell, "nothing to tell");
                Eq(back.Left(t0.AddMinutes(3)), TimeSpan.FromMinutes(8), "with the right time left");
                Eq(back.Total, TimeSpan.FromMinutes(11), "the minute that was added is kept");
                Eq(back.Minutes, 10, "and the chosen length");
                Eq(back.Label, "Report", "and the label");
                Check(back.Tick(t0.AddMinutes(11)), "it ends when it should");

                FreeTimer ended = FreeTimer.FromData(d, t0.AddHours(2), out tell);
                Eq(ended.State, FreeTimerState.Done, "it ended while the app was closed");
                Check(tell, "and says so");
                Eq(ended.EndUtc, t0.AddMinutes(11), "it knows when");
                Check(!ended.Tick(t0.AddHours(2)), "the tick does not say it a second time");
                FreeTimer unanswered = FreeTimer.FromData(ended.ToData(), t0.AddHours(3), out tell);
                Check(unanswered.State == FreeTimerState.Done && tell, "a card that was never answered comes back");
                FreeTimer old = FreeTimer.FromData(d, t0.AddMinutes(11).AddHours(24), out tell);
                Check(old.State == FreeTimerState.Idle && !tell, "an end that is a day old is forgotten silently");
                Check(old.Minutes == 10 && old.Label == "Report", "the length and label stay");
                FreeTimer almost = FreeTimer.FromData(d, t0.AddMinutes(11).AddHours(24).AddSeconds(-1), out tell);
                Check(almost.State == FreeTimerState.Done && tell, "one second less than a day is still told");

                t.Pause(t0.AddMinutes(5));
                FreeTimer paused = FreeTimer.FromData(t.ToData(), t0.AddDays(3), out tell);
                Eq(paused.State, FreeTimerState.Paused, "a paused timer is still paused days later");
                Eq(paused.Left(t0.AddDays(3)), TimeSpan.FromMinutes(6), "with what was left");
                Check(!tell && paused.Resume(t0.AddDays(3)) && paused.EndUtc == t0.AddDays(3).AddMinutes(6), "and can go on");

                var rule = new FreeTimer();
                rule.Start(t0, true);
                Check(FreeTimer.FromData(rule.ToData(), t0, out tell).FromRule, "that an automation started it is kept");
                rule.Reset();
                Check(!rule.FromRule, "and forgotten with the run");
            });

            Run("timer: stored nonsense becomes a timer at rest", () =>
            {
                bool tell;
                FreeTimer t = FreeTimer.FromData(null, t0, out tell);
                Check(t.State == FreeTimerState.Idle && t.Minutes == 25 && !tell, "no file");
                foreach (string state in new[] { null, "", "Bogus", "3", "running", "Idle" })
                    Eq(FreeTimer.FromData(new FreeTimerData { State = state, Minutes = 10, EndUtcTicks = t0.AddMinutes(5).Ticks }, t0, out tell).State, FreeTimerState.Idle, "state \"" + state + "\"");
                Eq(FreeTimer.FromData(new FreeTimerData { State = "Idle", Minutes = 0 }, t0, out tell).Minutes, 25, "no length");
                Eq(FreeTimer.FromData(new FreeTimerData { State = "Idle", Minutes = 99999 }, t0, out tell).Minutes, 720, "a length out of range");
                Eq(FreeTimer.FromData(new FreeTimerData { State = "Running", Minutes = 10, EndUtcTicks = 0 }, t0, out tell).State, FreeTimerState.Idle, "running without an end");
                Eq(FreeTimer.FromData(new FreeTimerData { State = "Running", Minutes = 10, EndUtcTicks = -5 }, t0, out tell).State, FreeTimerState.Idle, "an end before time began");
                Eq(FreeTimer.FromData(new FreeTimerData { State = "Running", Minutes = 10, EndUtcTicks = long.MaxValue }, t0, out tell).State, FreeTimerState.Idle, "an end after time ends");
                FreeTimer far = FreeTimer.FromData(new FreeTimerData { State = "Running", Minutes = 10, TotalSeconds = 600, EndUtcTicks = t0.AddDays(2).Ticks }, t0, out tell);
                Check(far.State == FreeTimerState.Running && far.EndUtc == t0.AddMinutes(10), "the clock was set back: it never runs longer than its whole length");
                Eq(FreeTimer.FromData(new FreeTimerData { State = "Done", Minutes = 10, EndUtcTicks = t0.AddMinutes(5).Ticks }, t0, out tell).State, FreeTimerState.Idle, "ended in the future");
                Check(!tell, "nothing is told then");
                Eq(FreeTimer.FromData(new FreeTimerData { State = "Paused", Minutes = 10, LeftSeconds = 0 }, t0, out tell).State, FreeTimerState.Idle, "paused with nothing left");
                Eq(FreeTimer.FromData(new FreeTimerData { State = "Paused", Minutes = 10, LeftSeconds = 5000 }, t0, out tell).State, FreeTimerState.Idle, "paused with more left than its length");
                Eq(FreeTimer.FromData(new FreeTimerData { State = "Paused", Minutes = 10, LeftSeconds = double.NaN }, t0, out tell).State, FreeTimerState.Idle, "paused with no number");
                FreeTimer odd = FreeTimer.FromData(new FreeTimerData { State = "Running", Minutes = 10, TotalSeconds = 5, EndUtcTicks = t0.AddMinutes(5).Ticks }, t0, out tell);
                Eq(odd.Total, TimeSpan.FromMinutes(10), "a whole length that is shorter than the chosen one is not believed");
            });

            Run("timer: the file form survives a round trip", () =>
            {
                string dir = Path.Combine(Path.GetTempPath(), "ff-time-test-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    var t = new FreeTimer();
                    t.SetMinutes(45);
                    t.SetLabel("Laundry über");
                    t.Start(t0, false);
                    string path = Path.Combine(dir, "timer.json");
                    JsonStore.Save(path, t.ToData());
                    bool tell;
                    FreeTimer back = FreeTimer.FromData(JsonStore.Load<FreeTimerData>(path), t0.AddMinutes(1), out tell);
                    Check(back.State == FreeTimerState.Running && back.EndUtc == t0.AddMinutes(45) && back.Label == "Laundry über", "the timer comes back from the file as it was");
                    var list = new List<Reminder> { Once("Call the dentist", "2026-12-05T16:30"), Weekly("Stretch", ReminderPlan.Weekdays, "09:00") };
                    list[0].HandledUtc = t0.Ticks;
                    list[1].SnoozeUtc = t0.AddMinutes(10).Ticks;
                    string rpath = Path.Combine(dir, "reminders.json");
                    JsonStore.Save(rpath, list);
                    List<Reminder> again = JsonStore.Load<List<Reminder>>(rpath);
                    Check(again != null && again.Count == 2 && again[0].SameAs(list[0]) && again[1].SameAs(list[1]), "the reminders come back as they were");
                    Check(again[0].HandledUtc == t0.Ticks && again[1].SnoozeUtc == t0.AddMinutes(10).Ticks, "with their bookkeeping");
                    Check(!File.Exists(path + ".tmp"), "no half-written file is left");
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
            });

            // ------------------------------------------------------------------ the stopwatch

            Run("stopwatch: start, laps, pause, reset", () =>
            {
                var w = new LapWatch();
                Check(!w.Running && !w.Started && w.Laps.Count == 0, "new: nothing");
                Eq(w.Elapsed(t0), TimeSpan.Zero, "zero");
                Check(!w.Lap(t0), "no lap at zero");
                Check(!w.Pause(t0), "nothing to pause");
                Check(w.Start(t0) && w.Running && w.Started, "started");
                Check(!w.Start(t0.AddSeconds(1)), "not twice");
                Eq(w.Elapsed(t0.AddSeconds(5)), TimeSpan.FromSeconds(5), "five seconds");
                Eq(w.Elapsed(t0.AddSeconds(-5)), TimeSpan.Zero, "a clock that is set back never gives a time below zero");
                Check(w.Lap(t0.AddSeconds(5)), "first lap");
                Check(w.Lap(t0.AddSeconds(12)), "second lap");
                Check(!w.Lap(t0.AddSeconds(12)), "not twice at the same moment");
                Eq(w.Laps.Count, 2, "two laps");
                Eq(w.Laps[0].Number, 2, "the newest is on top");
                Eq(w.Laps[0].Time, TimeSpan.FromSeconds(7), "its own time");
                Eq(w.Laps[0].Total, TimeSpan.FromSeconds(12), "and the total");
                Eq(w.Laps[1].Number, 1, "the first below");
                Eq(w.Laps[1].Time, TimeSpan.FromSeconds(5), "the first lap's time is its total");
                Check(w.Pause(t0.AddSeconds(20)) && !w.Running, "paused");
                Eq(w.Elapsed(t0.AddHours(1)), TimeSpan.FromSeconds(20), "it stands still");
                Check(w.Start(t0.AddHours(1)), "on again");
                Eq(w.Elapsed(t0.AddHours(1).AddSeconds(5)), TimeSpan.FromSeconds(25), "it goes on from where it stood");
                Check(w.Lap(t0.AddHours(1).AddSeconds(5)), "third lap");
                Eq(w.Laps[0].Time, TimeSpan.FromSeconds(13), "a lap does not count the pause");
                w.Reset();
                Check(!w.Running && !w.Started && w.Laps.Count == 0 && w.Elapsed(t0.AddHours(2)) == TimeSpan.Zero, "reset: everything is gone");
            });

            Run("stopwatch: 99 laps at most", () =>
            {
                var w = new LapWatch();
                w.Start(t0);
                for (int i = 1; i <= LapWatch.MaxLaps; i++) Check(w.Lap(t0.AddSeconds(i)), "lap " + i);
                Check(w.Full, "full");
                Check(!w.Lap(t0.AddSeconds(500)), "no hundredth lap");
                Eq(w.Laps.Count, 99, "99 kept");
                Eq(w.Laps[0].Number, 99, "the newest on top");
                Eq(w.Laps[98].Number, 1, "the first at the bottom");
                Eq(w.Laps.Sum(l => l.Time.TotalSeconds), 99.0, "the laps add up to the total");
            });

            // ------------------------------------------------------------------ the chime's plan

            Run("alarm: a few chimes, further apart each time, over within a minute", () =>
            {
                double[] at = AlarmPlan.Offsets(true);
                Eq(at[0], 0.0, "the first at once");
                Check(at.Length >= 3 && at.Length <= 6, "a few times");
                for (int i = 2; i < at.Length; i++) Check(at[i] - at[i - 1] > at[i - 1] - at[i - 2], "gap " + i + " is longer than the one before");
                Check(at[at.Length - 1] <= 60, "the last within a minute");
                Eq(AlarmPlan.Offsets(false).Length, 1, "without repeat: once");
                at[0] = 99;
                Eq(AlarmPlan.Offsets(true)[0], 0.0, "the plan cannot be changed from outside");

                int played = 0;
                Check(!AlarmPlan.Due(-0.2, true, ref played), "not before the card is there");
                Check(AlarmPlan.Due(0, true, ref played) && played == 1, "the first chime");
                Check(!AlarmPlan.Due(3, true, ref played), "silence between");
                Check(AlarmPlan.Due(6.2, true, ref played) && played == 2, "the second");
                Check(!AlarmPlan.Over(true, played), "not over yet");
                Check(AlarmPlan.Due(50, true, ref played), "after a gap (it had to stay quiet)");
                Eq(played, 5, "missed chimes are not made up for: one sounds, not three");
                Check(AlarmPlan.Over(true, played), "over");
                Check(!AlarmPlan.Due(500, true, ref played), "it stops by itself");

                played = 0;
                Check(AlarmPlan.Due(0.1, false, ref played), "without repeat: one chime");
                Check(AlarmPlan.Over(false, played) && !AlarmPlan.Due(30, false, ref played), "and no more");
            });

            // ------------------------------------------------------------------ words

            Run("words: the timer's lines in 12- and 24-hour form", () =>
            {
                var end = new DateTime(2026, 12, 4, 16, 13, 0);
                TimeSpan total = TimeSpan.FromMinutes(25);
                Eq(TimeWords.Until(end, total, us), "until 4:13 PM · 25 min in all", "12-hour");
                Eq(TimeWords.Until(end, total, de), "until 16:13 · 25 min in all", "24-hour");
                Eq(TimeWords.Until(end, total, gb), "until 16:13 · 25 min in all", "24-hour, another country");
                Eq(TimeWords.Until(end, total, null), "until 16:13 · 25 min in all", "no culture given");
                Eq(TimeWords.Until(new DateTime(2026, 12, 4, 9, 5, 0), TimeSpan.FromMinutes(90), us), "until 9:05 AM · 1 h 30 min in all", "in the morning, a longer one");
                Eq(TimeWords.Until(new DateTime(2026, 12, 5, 0, 5, 0), TimeSpan.FromMinutes(26), us), "until 12:05 AM · 26 min in all", "past midnight, with the added minute");
                Eq(TimeWords.PausedLine(total), "paused · 25 min in all", "paused");
                Eq(TimeWords.EndedLine(end, total, us), "ended at 4:13 PM · 25 min in all", "ended");
                Eq(TimeWords.EndedLine(end, total, de), "ended at 16:13 · 25 min in all", "ended, 24-hour");
                Eq(TimeWords.Length(5), "5 min", "minutes");
                Eq(TimeWords.Length(60), "1 h", "an hour");
                Eq(TimeWords.Length(90), "1 h 30 min", "an hour and a half");
                Eq(TimeWords.Length(720), "12 h", "twelve hours");
                Eq(TimeWords.Length(TimeSpan.FromSeconds(20)), "1 min", "never less than a minute");
            });

            Run("words: the card, the stopwatch", () =>
            {
                var end = new DateTime(2026, 12, 4, 16, 13, 0);
                TimeSpan total = TimeSpan.FromMinutes(25);
                Eq(TimeWords.UpTitle, "Time is up", "the title");
                Eq(TimeWords.Again + "/" + TimeWords.Done, "Again/Done", "the buttons");
                Eq(TimeWords.CardLine("Report", total, end, false, us), "Report · 25 min", "with a label");
                Eq(TimeWords.CardLine("", total, end, false, us), "25 min timer", "without");
                Eq(TimeWords.CardLine(null, total, end, false, us), "25 min timer", "no label at all");
                Eq(TimeWords.CardLine("Report", total, end, true, us), "Report · ended at 4:13 PM", "told late");
                Eq(TimeWords.CardLine("", total, end, true, gb), "Ended at 16:13", "told late, no label, 24-hour");
                Eq(TimeWords.CardShort(""), "Timer is up", "the combined card");
                Eq(TimeWords.CardShort("Report"), "Timer: Report", "with the label");
                Check(TimeWords.CardShort(new string('x', 30)).Length <= 26, "cut to fit");
                Eq(TimeWords.Watch(TimeSpan.Zero), "00:00.0", "zero");
                Eq(TimeWords.Watch(TimeSpan.FromSeconds(83.49)), "01:23.4", "tenths");
                Eq(TimeWords.Lap(TimeSpan.FromSeconds(83.49)), "01:23.49", "a lap has hundredths");
                Eq(TimeWords.Watch(TimeSpan.FromSeconds(59.99)), "00:59.9", "cut, never rounded up");
                Eq(TimeWords.Watch(TimeSpan.FromSeconds(3661.05)), "1:01:01.0", "from an hour on");
                Eq(TimeWords.Watch(TimeSpan.FromSeconds(-3)), "00:00.0", "never below zero");
                Eq(TimeWords.Lap(TimeSpan.FromMinutes(12)), "12:00.00", "twelve minutes");
            });

            // ------------------------------------------------------------------ the automation

            Run("timer rule: the stored value, the sentences, the states", () =>
            {
                int m; string l;
                Eq(TimeWords.JoinRule(25, "Report"), "25|Report", "minutes, a bar, the label");
                Eq(TimeWords.JoinRule(9999, null), "720|", "brought into range");
                Check(TimeWords.TryRule("25|Report", out m, out l) && m == 25 && l == "Report", "read back");
                Check(TimeWords.TryRule("25", out m, out l) && m == 25 && l == "", "no bar");
                Check(TimeWords.TryRule("5|", out m, out l) && m == 5 && l == "", "no label");
                Check(TimeWords.TryRule("5|a|b", out m, out l) && l == "a|b", "a bar in the label belongs to the label");
                foreach (string bad in new[] { null, "", "|", "0|x", "721", "abc", "12a|x", "-5", "1000", " 25", "2.5" })
                    Check(!TimeWords.TryRule(bad, out m, out l), "not a length: \"" + bad + "\"");
                TriggerKind tk; ActionKind ak;
                Check(RuleCheck.TryTrigger("TimerEnd", out tk) && tk == TriggerKind.TimerEnd, "the trigger's stored name");
                Check(RuleCheck.TryAction("TimerStart", out ak) && ak == ActionKind.TimerStart, "the action's stored name");
                Eq(RuleText.When("TimerEnd", "", us), "When a timer ends", "the trigger's sentence");
                Eq(RuleText.Does("Lock", "TimerStart", "25|Report"), "Start a 25 min timer \"Report\"", "the action's sentence");
                Eq(RuleText.Does("Lock", "TimerStart", "90|"), "Start a 1 h 30 min timer", "without a label");
                Eq(RuleText.Does("Lock", "TimerStart", ""), "Start a " + RuleText.Missing + " timer", "not complete yet");
                Eq(RuleCheck.ActionState("Lock", "TimerStart", "25|Report"), RuleState.Ready, "ready");
                Eq(RuleCheck.ActionState("Lock", "TimerStart", ""), RuleState.NotComplete, "no length: not complete");
                Eq(RuleCheck.ActionState("Lock", "TimerStart", "0|x"), RuleState.NotComplete, "a length out of range: not complete");
                Eq(RuleCheck.TriggerState("TimerEnd", ""), RuleState.Ready, "the trigger needs nothing");
                Eq(RuleCheck.State(NewRule("a", "TimerEnd", "", "TimerStart", "5|")), RuleState.Ready, "the two together are a rule");
                var list = new List<Rule> { NewRule("a", "TimerEnd", "left over", "TimerStart", "25|  Report "), NewRule("b", "Lock", "", "TimerStart", "soon") };
                RuleCheck.Clean(list);
                Eq(list[0].WhenArg, "", "the trigger keeps no value");
                Eq(list[0].DoArg, "25|Report", "the value is tidied");
                Eq(list[1].DoArg, "", "a value that cannot be read is emptied");
                var hands = new RecordingHands();
                Check(RuleRunner.Run(hands, ActionKind.TimerStart, "25|Report", null, p => true) == null && hands.Calls.Count == 1 && hands.Calls[0] == "TimerStart 25 Report", "the runner hands over minutes and label");
                Eq(RuleRunner.Run(hands, ActionKind.TimerStart, "x", null, p => true), RuleText.NotComplete, "and refuses what it cannot read");
                Eq(hands.Calls.Count, 1, "without calling anything");
            });

            Run("timer rule: \"when a timer ends, start a timer\" cannot run for ever", () =>
            {
                RuleEngine e = EngineWith(NewRule("loop", "TimerEnd", "", "TimerStart", "1|"));
                e.Signal(TriggerKind.TimerEnd, "", t0);
                Eq(Ids(e.Drain(t0)), "loop", "the owner's timer ends: the rule runs");
                // the rule starts a timer; that timer is marked, and its end is not signalled at all
                var started = new FreeTimer();
                started.SetMinutes(1);
                started.Start(t0, true);
                Check(started.Tick(t0.AddMinutes(1)) && started.FromRule, "the timer the rule started ends, and knows who started it");
                started.Start(t0.AddMinutes(2), false);
                Check(!started.FromRule, "started by hand (Again), it counts as the owner's again");
                // and should signals come anyway, the engine's own guards hold: nothing inside an action, twelve runs a minute at most
                e.BeginAction();
                e.Signal(TriggerKind.TimerEnd, "", t0.AddSeconds(20));
                e.EndAction(ActionKind.TimerStart, t0.AddSeconds(20));
                Check(!e.Pending, "a signal from inside the action is the action's own doing");
                e.Signal(TriggerKind.TimerEnd, "", t0.AddSeconds(21));
                e.Signal(TriggerKind.TimerEnd, "", t0.AddSeconds(22));
                Eq(e.Drain(t0.AddSeconds(22)).Count, 1, "the same rule not twice within ten seconds");
            });

            // ------------------------------------------------------------------ reminders: when

            Run("reminders: the stored forms", () =>
            {
                Eq(ReminderPlan.OnceText(new DateTime(2026, 12, 5, 16, 30, 59)), "2026-12-05T16:30", "one time: date and time to the minute");
                DateTime at;
                Check(ReminderPlan.TryOnce("2026-12-05T16:30", out at) && at == new DateTime(2026, 12, 5, 16, 30, 0), "read back");
                Check(!ReminderPlan.TryOnce("2026-12-05 16:30", out at) && !ReminderPlan.TryOnce("16:30", out at) && !ReminderPlan.TryOnce(null, out at), "nothing else is a date and time");
                Check(!ReminderPlan.TryOnce("2027-02-29T08:00", out at), "a day that does not exist");
                Eq(ReminderPlan.DailyText(16 * 60 + 30), "16:30", "weekdays: a time of day");
                int minute;
                Check(ReminderPlan.TryDaily("16:30", out minute) && minute == 990, "read back");
                Check(!ReminderPlan.TryDaily("25:00", out minute) && !ReminderPlan.TryDaily("", out minute), "not a time");
                Check(ReminderPlan.Valid(Once("a", "2026-12-05T16:30")) && ReminderPlan.Valid(Weekly("a", 2, "16:30")), "complete");
                Check(!ReminderPlan.Valid(null) && !ReminderPlan.Valid(Once("  ", "2026-12-05T16:30")), "no text");
                Check(!ReminderPlan.Valid(Once("a", "16:30")) && !ReminderPlan.Valid(Weekly("a", 2, "2026-12-05T16:30")), "the wrong form for its kind");
                Check(!ReminderPlan.Valid(Weekly("a", 128, "16:30")) && !ReminderPlan.Valid(Weekly("a", -1, "16:30")), "days that do not exist");
                Check(ReminderPlan.HasDay(ReminderPlan.Weekdays, DayOfWeek.Monday) && ReminderPlan.HasDay(ReminderPlan.Weekdays, DayOfWeek.Friday), "weekdays");
                Check(!ReminderPlan.HasDay(ReminderPlan.Weekdays, DayOfWeek.Sunday) && !ReminderPlan.HasDay(ReminderPlan.Weekdays, DayOfWeek.Saturday), "are not the weekend");
                Check(ReminderPlan.HasDay(ReminderPlan.Weekend, DayOfWeek.Sunday) && ReminderPlan.HasDay(ReminderPlan.Weekend, DayOfWeek.Saturday), "the weekend");
                Eq(ReminderPlan.CleanText(new string('x', 100)).Length, 80, "eighty letters at most");
                Eq(ReminderPlan.CleanText(" Call\nthe dentist "), "Call the dentist", "one clean line");
                Eq(ReminderPlan.CleanText(null), "", "nothing");
            });

            Run("reminders: a one-time reminder is due once", () =>
            {
                Reminder r = Once("Call the dentist", "2026-12-05T16:30");
                DateTime at = RuleUtc(zone, 2026, 12, 5, 16, 30, 0);
                Eq(at, new DateTime(2026, 12, 6, 0, 30, 0, DateTimeKind.Utc), "the PC's own time, as a moment");
                Eq(ReminderPlan.Next(r, at.AddDays(-30), zone), at, "next: its time");
                Eq(ReminderPlan.Next(r, at.AddSeconds(-1), zone), at, "up to the last second");
                Eq(ReminderPlan.Next(r, at, zone), DateTime.MaxValue, "then never again");
                Eq(ReminderPlan.Last(r, at.AddSeconds(-1), zone), DateTime.MinValue, "last: not before its time");
                Eq(ReminderPlan.Last(r, at, zone), at, "from its time on");
                Eq(ReminderPlan.Last(r, at.AddYears(1), zone), at, "also much later");
                Eq(ReminderPlan.Next(Once("x", "nonsense"), at, zone), DateTime.MaxValue, "one that cannot be read never comes");
            });

            Run("reminders: weekdays, across midnight and the weekend", () =>
            {
                Reminder work = Weekly("Stand-up", ReminderPlan.Weekdays, "09:00");
                Eq(ReminderPlan.Next(work, RuleUtc(zone, 2026, 12, 4, 8, 59, 0), zone), RuleUtc(zone, 2026, 12, 4, 9, 0, 0), "Friday before nine: today");
                Eq(ReminderPlan.Next(work, RuleUtc(zone, 2026, 12, 4, 9, 0, 0), zone), RuleUtc(zone, 2026, 12, 7, 9, 0, 0), "at nine: the next is Monday");
                Eq(ReminderPlan.Next(work, RuleUtc(zone, 2026, 12, 5, 12, 0, 0), zone), RuleUtc(zone, 2026, 12, 7, 9, 0, 0), "Saturday: Monday");
                Eq(ReminderPlan.Last(work, RuleUtc(zone, 2026, 12, 6, 23, 0, 0), zone), RuleUtc(zone, 2026, 12, 4, 9, 0, 0), "Sunday night: the last was Friday");
                Reminder late = Weekly("Go to bed", ReminderPlan.EveryDay, "23:55");
                Eq(ReminderPlan.Next(late, RuleUtc(zone, 2026, 12, 4, 23, 56, 0), zone), RuleUtc(zone, 2026, 12, 5, 23, 55, 0), "just missed: tomorrow night");
                Eq(ReminderPlan.Last(late, RuleUtc(zone, 2026, 12, 5, 0, 1, 0), zone), RuleUtc(zone, 2026, 12, 4, 23, 55, 0), "after midnight the last one was yesterday's");
                Reminder early = Weekly("Night medicine", ReminderPlan.EveryDay, "00:05");
                Eq(ReminderPlan.Next(early, RuleUtc(zone, 2026, 12, 4, 23, 59, 0), zone), RuleUtc(zone, 2026, 12, 5, 0, 5, 0), "across midnight");
                Reminder monday = Weekly("Bins", 1 << (int)DayOfWeek.Monday, "07:30");
                Eq(ReminderPlan.Next(monday, RuleUtc(zone, 2026, 11, 30, 8, 0, 0), zone), RuleUtc(zone, 2026, 12, 7, 7, 30, 0), "one weekday: a week later, in the next month");
                Eq(ReminderPlan.Last(monday, RuleUtc(zone, 2026, 12, 6, 8, 0, 0), zone), RuleUtc(zone, 2026, 11, 30, 7, 30, 0), "and the last one six days back");
                Reminder saturdayNight = Weekly("Late show", 1 << (int)DayOfWeek.Saturday, "23:30");
                Eq(ReminderPlan.Next(saturdayNight, RuleUtc(zone, 2026, 12, 6, 0, 10, 0), zone), RuleUtc(zone, 2026, 12, 12, 23, 30, 0), "Sunday just after midnight is not Saturday any more");
            });

            Run("reminders: month ends, the year's end, a leap day", () =>
            {
                Reminder daily = Weekly("Vitamins", ReminderPlan.EveryDay, "08:00");
                Eq(ReminderPlan.Next(daily, RuleUtc(zone, 2027, 1, 31, 9, 0, 0), zone), RuleUtc(zone, 2027, 2, 1, 8, 0, 0), "January 31 to February 1");
                Eq(ReminderPlan.Next(daily, RuleUtc(zone, 2027, 2, 28, 9, 0, 0), zone), RuleUtc(zone, 2027, 3, 1, 8, 0, 0), "February 28 to March 1 in a common year");
                Eq(ReminderPlan.Next(daily, RuleUtc(zone, 2028, 2, 28, 9, 0, 0), zone), RuleUtc(zone, 2028, 2, 29, 8, 0, 0), "February 28 to 29 in a leap year");
                Eq(ReminderPlan.Next(daily, RuleUtc(zone, 2026, 12, 31, 9, 0, 0), zone), RuleUtc(zone, 2027, 1, 1, 8, 0, 0), "New Year's Eve to New Year's Day");
                Eq(ReminderPlan.Last(daily, RuleUtc(zone, 2027, 1, 1, 7, 0, 0), zone), RuleUtc(zone, 2026, 12, 31, 8, 0, 0), "and back");
                Eq(ReminderPlan.Next(daily, RuleUtc(zone, 2026, 4, 30, 9, 0, 0), zone), RuleUtc(zone, 2026, 5, 1, 8, 0, 0), "a month of thirty days");
                Reminder leap = Once("Leap day", "2028-02-29T08:00");
                Eq(ReminderPlan.Next(leap, RuleUtc(zone, 2028, 1, 1, 0, 0, 0), zone), RuleUtc(zone, 2028, 2, 29, 8, 0, 0), "a one-time reminder on the leap day");
                Check(!ReminderPlan.Valid(Once("No such day", "2026-11-31T08:00")), "November has no 31st");
            });

            Run("reminders: the day the clocks go forward", () =>
            {
                // 8 March 2026: 02:00 becomes 03:00, so 02:30 does not exist
                Reminder gap = Weekly("In the gap", ReminderPlan.EveryDay, "02:30");
                DateTime first = ReminderPlan.Next(gap, RuleUtc(zone, 2026, 3, 7, 12, 0, 0), zone);
                Eq(first, new DateTime(2026, 3, 8, 10, 0, 0, DateTimeKind.Utc), "it comes at the first minute that exists (03:00)");
                DateTime second = ReminderPlan.Next(gap, first, zone);
                Eq(second, RuleUtc(zone, 2026, 3, 9, 2, 30, 0), "and the next day at 02:30 again");
                Eq((second - first).TotalHours, 23.5, "which is 23 and a half hours later");
                Eq(ReminderPlan.Last(gap, RuleUtc(zone, 2026, 3, 8, 12, 0, 0), zone), first, "looking back gives the same moment");
                Reminder nine = Weekly("Nine", ReminderPlan.EveryDay, "09:00");
                DateTime before = ReminderPlan.Next(nine, RuleUtc(zone, 2026, 3, 7, 8, 0, 0), zone), after = ReminderPlan.Next(nine, before, zone);
                Eq((after - before).TotalHours, 23.0, "nine o'clock stays nine o'clock: that day has 23 hours");
                Eq(after, new DateTime(2026, 3, 8, 16, 0, 0, DateTimeKind.Utc), "09:00 summer time");
                Reminder once = Once("Once in the gap", "2026-03-08T02:30");
                Eq(ReminderPlan.Next(once, RuleUtc(zone, 2026, 3, 1, 0, 0, 0), zone), new DateTime(2026, 3, 8, 10, 0, 0, DateTimeKind.Utc), "a one-time reminder in the gap comes at 03:00 too");
                Eq(ReminderPlan.ToUtc(new DateTime(2026, 3, 8, 2, 0, 0), zone), new DateTime(2026, 3, 8, 10, 0, 0, DateTimeKind.Utc), "the first missing minute");
                Eq(ReminderPlan.ToUtc(new DateTime(2026, 3, 8, 1, 59, 0), zone), new DateTime(2026, 3, 8, 9, 59, 0, DateTimeKind.Utc), "the minute before is ordinary");
            });

            Run("reminders: the day an hour exists twice", () =>
            {
                // 1 November 2026: 02:00 summer time becomes 01:00, so 01:30 comes twice
                Reminder twice = Weekly("In the double hour", ReminderPlan.EveryDay, "01:30");
                DateTime first = ReminderPlan.Next(twice, RuleUtc(zone, 2026, 10, 31, 12, 0, 0), zone);
                Eq(first, new DateTime(2026, 11, 1, 8, 30, 0, DateTimeKind.Utc), "it comes at the first 01:30");
                DateTime next = ReminderPlan.Next(twice, first, zone);
                Eq(next, new DateTime(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc), "and not again at the second: the next is tomorrow");
                Eq((next - first).TotalHours, 25.0, "25 hours later");
                Eq(ReminderPlan.Last(twice, new DateTime(2026, 11, 1, 9, 45, 0, DateTimeKind.Utc), zone), first, "during the second 01:45 the last one is still the first 01:30");
                Reminder nine = Weekly("Nine", ReminderPlan.EveryDay, "09:00");
                DateTime before = ReminderPlan.Next(nine, RuleUtc(zone, 2026, 10, 31, 8, 0, 0), zone), after = ReminderPlan.Next(nine, before, zone);
                Eq((after - before).TotalHours, 25.0, "nine o'clock stays nine o'clock: that day has 25 hours");
                Reminder once = Once("Once in the double hour", "2026-11-01T01:30");
                Eq(ReminderPlan.Next(once, RuleUtc(zone, 2026, 10, 1, 0, 0, 0), zone), first, "a one-time reminder takes the first of the two as well");
                var book = new ReminderBook(null, zone);
                book.Add(Weekly("In the double hour", ReminderPlan.EveryDay, "01:30"), RuleUtc(zone, 2026, 10, 31, 12, 0, 0));
                bool changed;
                Eq(book.TakeDue(first, out changed).Count, 1, "shown at the first 01:30");
                book.Done(book.Items[0].Id, first.AddMinutes(1));
                Eq(book.TakeDue(first.AddHours(1), out changed).Count, 0, "not shown again an hour later, at the second 01:30");
            });

            // ------------------------------------------------------------------ reminders: due, answered, missed

            Run("reminders: due once, snoozed, done", () =>
            {
                var book = new ReminderBook(null, zone);
                DateTime now = RuleUtc(zone, 2026, 12, 4, 15, 0, 0), at = RuleUtc(zone, 2026, 12, 4, 16, 30, 0);
                Reminder r = Once("Call the dentist", "2026-12-04T16:30");
                bool changed;
                Check(book.Add(r, now), "added");
                Check(r.Id.Length == 12, "it got an id of its own");
                Eq(book.TakeDue(now, out changed).Count, 0, "not due yet");
                Check(!changed && !book.AnyWaiting, "nothing happened");
                Eq(book.NextUtc(now), at, "the next look is at its time");
                Eq(book.TakeDue(at.AddSeconds(-1), out changed).Count, 0, "not one second early");
                List<Reminder> due = book.TakeDue(at, out changed);
                Check(due.Count == 1 && due[0] == r, "due at its time");
                Check(book.AnyWaiting && book.IsWaiting(r.Id), "it waits for an answer");
                Eq(book.TakeDue(at.AddMinutes(1), out changed).Count, 0, "it is shown once, not on every look");
                Eq(book.NextUtc(at.AddMinutes(1)), DateTime.MaxValue, "nothing else is coming");
                bool attention;
                Eq(ReminderWords.Status(r, true, at.AddMinutes(1), zone, us, out attention), "Waiting for your answer", "its row says so");
                Check(attention, "in gold");

                Check(book.Snooze(r.Id, at.AddMinutes(2)), "+10 min");
                Check(!book.AnyWaiting && r.On, "it does not wait any more, and is still on");
                Eq(book.NextUtc(at.AddMinutes(3)), at.AddMinutes(12), "it comes again ten minutes after the answer");
                Eq(ReminderWords.Status(r, false, at.AddMinutes(3), zone, us, out attention), "Again at 4:42 PM", "its row says when");
                Eq(book.TakeDue(at.AddMinutes(11), out changed).Count, 0, "not before");
                Eq(book.TakeDue(at.AddMinutes(12), out changed).Count, 1, "there it is again");
                Eq(ReminderPlan.DueAt(r, at.AddMinutes(12), zone), at.AddMinutes(12), "due since the snooze ended");
                Check(book.Snooze(r.Id, at.AddMinutes(13)) && book.TakeDue(at.AddMinutes(23), out changed).Count == 1, "it can be snoozed again and again");

                Check(book.Done(r.Id, at.AddMinutes(24)), "Done");
                Check(!r.On && !book.AnyWaiting, "a one-time reminder is over");
                Eq(book.TakeDue(at.AddMinutes(40), out changed).Count, 0, "it does not come back");
                Eq(book.NextUtc(at.AddMinutes(40)), DateTime.MaxValue, "nothing to wait for");
                Check(ReminderPlan.Past(r, at.AddMinutes(40), zone), "it is past");
                Eq(ReminderWords.Status(r, false, at.AddMinutes(40), zone, us, out attention), "Over · Today · 4:30 PM", "its row says so");
                Check(!book.SetOn(r.Id, true, at.AddMinutes(40)), "it cannot be switched on without a new time");
                Check(!book.Done("nobody", now) && !book.Snooze("nobody", now), "an unknown id is nothing");
            });

            Run("reminders: a weekday reminder goes on after its answer", () =>
            {
                var book = new ReminderBook(null, zone);
                Reminder r = Weekly("Stand-up", ReminderPlan.Weekdays, "09:00");
                book.Add(r, RuleUtc(zone, 2026, 12, 3, 10, 0, 0));        // Thursday after nine
                bool changed;
                Eq(book.TakeDue(RuleUtc(zone, 2026, 12, 3, 23, 0, 0), out changed).Count, 0, "what passed before it was made does not count");
                DateTime friday = RuleUtc(zone, 2026, 12, 4, 9, 0, 0), monday = RuleUtc(zone, 2026, 12, 7, 9, 0, 0);
                Eq(book.TakeDue(friday, out changed).Count, 1, "Friday at nine");
                book.Snooze(r.Id, friday.AddMinutes(1));
                Eq(book.TakeDue(friday.AddMinutes(11), out changed).Count, 1, "snoozed, it comes again");
                book.Done(r.Id, friday.AddMinutes(12));
                Check(r.On, "Done leaves a repeating reminder on");
                Eq(book.NextUtc(friday.AddMinutes(13)), monday, "the next is Monday");
                Eq(book.TakeDue(RuleUtc(zone, 2026, 12, 5, 9, 0, 0), out changed).Count, 0, "nothing on Saturday");
                Eq(book.TakeDue(monday, out changed).Count, 1, "Monday at nine");
                Check(!ReminderPlan.Past(r, monday.AddDays(40), zone), "it is never past");
            });

            Run("reminders: came due while the app was closed", () =>
            {
                bool changed;
                DateTime made = RuleUtc(zone, 2026, 12, 4, 15, 0, 0), at = RuleUtc(zone, 2026, 12, 4, 16, 30, 0);
                var book = new ReminderBook(null, zone);
                Reminder r = Once("Call the dentist", "2026-12-04T16:30");
                book.Add(r, made);
                List<Reminder> due = book.TakeDue(at.AddHours(5), out changed);
                Eq(due.Count, 1, "five hours late: it shows at the next start");
                Eq(ReminderPlan.DueAt(r, at.AddHours(5), zone), at, "and knows when it was due");
                Eq(book.TakeDue(at.AddHours(6), out changed).Count, 0, "once");

                book = new ReminderBook(null, zone);
                r = Once("Call the dentist", "2026-12-04T16:30");
                book.Add(r, made);
                Eq(book.TakeDue(at.AddHours(24).AddSeconds(-1), out changed).Count, 1, "one second less than a day: still shown");

                book = new ReminderBook(null, zone);
                r = Once("Call the dentist", "2026-12-04T16:30");
                book.Add(r, made);
                Eq(book.TakeDue(at.AddHours(24), out changed).Count, 0, "a day old: dropped");
                Check(changed, "the list wants to be saved");
                Check(!r.On && !book.AnyWaiting, "silently: it is over and waits for nothing");
                Eq(book.TakeDue(at.AddHours(25), out changed).Count, 0, "and stays so");
                Check(!changed, "nothing more to save");

                book = new ReminderBook(null, zone);
                Reminder daily = Weekly("Vitamins", ReminderPlan.EveryDay, "09:00");
                book.Add(daily, RuleUtc(zone, 2026, 12, 1, 10, 0, 0));
                due = book.TakeDue(RuleUtc(zone, 2026, 12, 6, 9, 30, 0), out changed);
                Eq(due.Count, 1, "missed on five days: it shows once, not five times");
                Eq(ReminderPlan.DueAt(daily, RuleUtc(zone, 2026, 12, 6, 9, 30, 0), zone), RuleUtc(zone, 2026, 12, 6, 9, 0, 0), "for the latest time");
                book.Done(daily.Id, RuleUtc(zone, 2026, 12, 6, 9, 31, 0));
                Eq(book.TakeDue(RuleUtc(zone, 2026, 12, 6, 12, 0, 0), out changed).Count, 0, "answered: nothing left over from the other days");
                Eq(book.NextUtc(RuleUtc(zone, 2026, 12, 6, 12, 0, 0)), RuleUtc(zone, 2026, 12, 7, 9, 0, 0), "tomorrow again");

                book = new ReminderBook(null, zone);
                Reminder weekly = Weekly("Bins", 1 << (int)DayOfWeek.Monday, "09:00");
                book.Add(weekly, RuleUtc(zone, 2026, 11, 30, 10, 0, 0));
                Eq(book.TakeDue(RuleUtc(zone, 2026, 12, 9, 8, 0, 0), out changed).Count, 0, "Monday's reminder on Wednesday: two days old, dropped");
                Check(changed && weekly.On, "silently, and it stays on");
                Eq(book.NextUtc(RuleUtc(zone, 2026, 12, 9, 8, 0, 0)), RuleUtc(zone, 2026, 12, 14, 9, 0, 0), "it comes next Monday");

                book = new ReminderBook(null, zone);
                Reminder snoozed = Once("Call the dentist", "2026-12-04T16:30");
                book.Add(snoozed, made);
                book.TakeDue(at, out changed);
                book.Snooze(snoozed.Id, at.AddMinutes(1));
                var reopened = new ReminderBook(book.Items, zone);       // the app is closed and started again
                Eq(reopened.TakeDue(at.AddHours(2), out changed).Count, 1, "a snoozed reminder whose time passed while closed shows at the next start");
                reopened = new ReminderBook(book.Items, zone);
                Eq(reopened.TakeDue(at.AddDays(3), out changed).Count, 0, "but not days later");
                Check(!snoozed.On, "then it is over");

                book = new ReminderBook(null, zone);
                Reminder shown = Once("Call the dentist", "2026-12-04T16:30");
                book.Add(shown, made);
                book.TakeDue(at, out changed);                            // on screen, never answered, the app is closed
                reopened = new ReminderBook(book.Items, zone);
                Eq(reopened.TakeDue(at.AddHours(1), out changed).Count, 1, "a card that was never answered comes back at the next start");
            });

            Run("reminders: switched off, changed, removed, the clock set back", () =>
            {
                bool changed;
                DateTime made = RuleUtc(zone, 2026, 12, 4, 8, 0, 0);
                var book = new ReminderBook(null, zone);
                Reminder r = Weekly("Vitamins", ReminderPlan.EveryDay, "09:00");
                book.Add(r, made);
                Check(book.SetOn(r.Id, false, made.AddMinutes(1)), "switched off");
                Check(!book.SetOn(r.Id, false, made.AddMinutes(2)), "not twice");
                Eq(book.TakeDue(RuleUtc(zone, 2026, 12, 4, 9, 0, 0), out changed).Count, 0, "off: never due");
                Eq(book.NextUtc(made.AddMinutes(2)), DateTime.MaxValue, "and nothing to wait for");
                Check(book.SetOn(r.Id, true, RuleUtc(zone, 2026, 12, 4, 12, 0, 0)), "on again at noon");
                Eq(book.TakeDue(RuleUtc(zone, 2026, 12, 4, 12, 0, 1), out changed).Count, 0, "it does not ring for what passed while it was off");
                Eq(book.TakeDue(RuleUtc(zone, 2026, 12, 5, 9, 0, 0), out changed).Count, 1, "tomorrow it does");
                Check(book.SetOn(r.Id, false, RuleUtc(zone, 2026, 12, 5, 9, 1, 0)) && !book.AnyWaiting, "switching it off also answers its card");
                Check(!book.SetOn("nobody", true, made), "an unknown id");

                book = new ReminderBook(null, zone);
                r = Once("Call the dentist", "2026-12-04T16:30");
                book.Add(r, made);
                book.TakeDue(RuleUtc(zone, 2026, 12, 4, 16, 30, 0), out changed);
                Reminder edit = r.Copy();
                edit.Text = "Call the doctor";
                edit.At = "2026-12-04T18:00";
                Check(book.Replace(edit, RuleUtc(zone, 2026, 12, 4, 16, 31, 0)), "changed");
                Check(!book.AnyWaiting && book.Items.Count == 1 && book.Items[0].Text == "Call the doctor", "the new one is in its place, and the old card is answered");
                Eq(book.NextUtc(RuleUtc(zone, 2026, 12, 4, 16, 32, 0)), RuleUtc(zone, 2026, 12, 4, 18, 0, 0), "it comes at the new time");
                Reminder stranger = Once("x", "2026-12-04T18:00");
                stranger.Id = "nobody";
                Check(!book.Replace(stranger, made) && !book.Replace(null, made), "an unknown reminder replaces nothing");
                edit = book.Items[0].Copy();
                edit.Text = " ";
                Check(!book.Replace(edit, made), "a reminder without a text is not taken");
                Check(book.Remove(book.Items[0].Id) && book.Items.Count == 0, "removed");
                Check(!book.Remove("nobody"), "an unknown id removes nothing");

                book = new ReminderBook(null, zone);
                r = Weekly("Vitamins", ReminderPlan.EveryDay, "09:00");
                book.Add(r, RuleUtc(zone, 2026, 12, 10, 12, 0, 0));
                Eq(book.TakeDue(RuleUtc(zone, 2026, 12, 4, 12, 0, 0), out changed).Count, 0, "the clock was set back a week: nothing is due");
                Check(changed && r.HandledUtc == RuleUtc(zone, 2026, 12, 4, 12, 0, 0).Ticks, "and it does not stay silent until the old date comes round again");
                Eq(book.TakeDue(RuleUtc(zone, 2026, 12, 5, 9, 0, 0), out changed).Count, 1, "the next morning it rings");
                book.Forget(r.Id);
                Eq(book.TakeDue(RuleUtc(zone, 2026, 12, 5, 9, 1, 0), out changed).Count, 1, "a card that was taken back before it was seen comes again");
            });

            Run("reminders: the list is kept tidy", () =>
            {
                DateTime now = RuleUtc(zone, 2026, 12, 4, 15, 0, 0);
                var book = new ReminderBook(null, zone);
                for (int i = 0; i < ReminderBook.Max; i++) Check(book.Add(Weekly("Reminder " + i, ReminderPlan.EveryDay, "09:00"), now), "reminder " + (i + 1) + " of 50");
                Check(book.Full, "full");
                Check(!book.Add(Weekly("One too many", ReminderPlan.EveryDay, "09:00"), now), "no 51st");
                Eq(book.Items.Select(r => r.Id).Distinct().Count(), 50, "every one has an id of its own");
                Check(!new ReminderBook(null, zone).Add(Once("", "2026-12-05T16:30"), now) && !new ReminderBook(null, zone).Add(null, now), "an incomplete reminder is not added");

                var stored = new List<Reminder>
                {
                    null,
                    new Reminder { Id = "a", Text = "Keep me", On = true, Days = 2, At = "09:00" },
                    new Reminder { Id = "a", Text = "Same id", On = true, Days = 2, At = "10:00" },
                    new Reminder { Id = "", Text = "No id", On = true, Days = 2, At = "11:00" },
                    new Reminder { Id = "bad", Text = "Cannot be read", On = true, Days = 0, At = "tomorrow" },
                    new Reminder { Id = "long", Text = new string('y', 200), On = true, Days = 2, At = "12:00" },
                    new Reminder { Id = "old", Text = "Long over", On = false, Days = 0, At = "2026-11-20T09:00", HandledUtc = RuleUtc(zone, 2026, 11, 20, 9, 5, 0).Ticks },
                    new Reminder { Id = "recent", Text = "Over since Tuesday", On = false, Days = 0, At = "2026-12-01T09:00", HandledUtc = RuleUtc(zone, 2026, 12, 1, 9, 5, 0).Ticks },
                    new Reminder { Id = "odd", Text = "Odd bookkeeping", On = true, Days = 2, At = "13:00", HandledUtc = -4, SnoozeUtc = long.MaxValue },
                };
                book = new ReminderBook(stored, zone);
                Check(book.Clean(now), "something was tidied");
                Eq(string.Join(",", book.Items.Select(r => r.Text.Length > 20 ? "long" : r.Text).ToArray()), "Keep me,Same id,No id,long,Over since Tuesday,Odd bookkeeping", "gaps, the unreadable and the long-over one are gone");
                Eq(book.Items.Select(r => r.Id).Distinct().Count(), book.Items.Count, "ids are unique");
                Check(book.Items.All(r => r.Id.Length > 0), "and never empty");
                Eq(book.Items[0].Id, "a", "the first keeps its id");
                Eq(book.Find("long").Text.Length, 80, "a text is capped");
                Reminder odd = book.Find("odd");
                Check(odd.HandledUtc == now.Ticks && odd.SnoozeUtc == 0, "bookkeeping that cannot be is reset");
                Check(!book.Clean(now), "a tidy list is left alone");
                var many = new List<Reminder>();
                for (int i = 0; i < 60; i++) many.Add(new Reminder { Id = "r" + i, Text = "R" + i, On = true, Days = 2, At = "09:00" });
                book = new ReminderBook(many, zone);
                book.Clean(now);
                Eq(book.Items.Count, 50, "a longer list is cut to fifty");
                Check(book.Find("r49") != null && book.Find("r50") == null && book.Find(null) == null, "the first fifty stay");
            });

            Run("reminders: the list of a day", () =>
            {
                var now = new DateTime(2026, 12, 4, 15, 30, 0);     // a Friday, the PC's own time
                var items = new List<Reminder>
                {
                    new Reminder { Id = "a", Text = "Stretch", On = true, Days = ReminderPlan.EveryDay, At = "16:00" },
                    new Reminder { Id = "b", Text = "Call the dentist", On = true, Days = 0, At = "2026-12-04T17:30" },
                    new Reminder { Id = "c", Text = "Library", On = true, Days = 0, At = "2026-12-05T09:00" },
                    new Reminder { Id = "d", Text = "Plan the week", On = false, Days = 1, At = "18:00" },
                    new Reminder { Id = "e", Text = "Morning call", On = false, Days = 0, At = "2026-12-04T08:00" },
                    new Reminder { Id = "f", Text = "Switched off before its time", On = false, Days = 0, At = "2026-12-04T20:00" },
                    new Reminder { Id = "g", Text = "Cannot be read", On = true, Days = 0, At = "soon" },
                    new Reminder { Id = "h", Text = "Mondays only", On = true, Days = 2, At = "07:00" },
                };
                List<ReminderOnDay> today = ReminderPlan.OnDay(items, now.Date, now);
                Eq(string.Join(",", today.Select(d => d.Reminder.Id).ToArray()), "e,a,b", "today: by time, also the one that is over, not the switched-off ones");
                Check(today[0].Over && !today[1].Over && !today[2].Over, "only the morning one is over");
                Eq(today[1].At, new DateTime(2026, 12, 4, 16, 0, 0), "a repeating one has today's date");
                Eq(string.Join(",", ReminderPlan.OnDay(items, now.Date.AddDays(1), now).Select(d => d.Reminder.Id).ToArray()), "c,a", "tomorrow");
                Eq(string.Join(",", ReminderPlan.OnDay(items, now.Date.AddDays(3), now).Select(d => d.Reminder.Id).ToArray()), "h,a", "Monday: the Monday one too");
                Eq(ReminderPlan.OnDay(items, now.Date.AddDays(-1), now).Count, 0, "a day that is over shows none");
                Eq(ReminderPlan.OnDay(null, now.Date, now).Count, 0, "no list");
                Eq(ReminderPlan.OnDay(new List<Reminder>(), now.Date, now).Count, 0, "an empty list");
            });

            Run("reminders: words in 12- and 24-hour form", () =>
            {
                var now = new DateTime(2026, 12, 4, 15, 30, 0);     // a Friday
                Eq(ReminderWords.Snooze + "/" + ReminderWords.Done, "+10 min/Done", "the buttons");
                Eq(ReminderWords.Days(ReminderPlan.EveryDay, us), "Every day", "every day");
                Eq(ReminderWords.Days(ReminderPlan.Weekdays, us), "Weekdays", "weekdays");
                Eq(ReminderWords.Days(ReminderPlan.Weekend, us), "Weekends", "weekends");
                Eq(ReminderWords.Days(2 | 8 | 32, us), "Mon, Wed, Fri", "single days");
                Eq(ReminderWords.Days(1 | 2, us), "Sun, Mon", "in the week's order where it starts on Sunday");
                Eq(ReminderWords.Days(1 | 2, gb), "Mon, Sun", "and where it starts on Monday");
                Eq(ReminderWords.Day(now, now, us), "Today", "today");
                Eq(ReminderWords.Day(now.AddDays(1), now, us), "Tomorrow", "tomorrow");
                Eq(ReminderWords.Day(now.AddDays(-1), now, us), "Yesterday", "yesterday");
                Eq(ReminderWords.Day(new DateTime(2026, 12, 12), now, us), CalendarWords.ShortDate(new DateTime(2026, 12, 12), us), "another day of this year");
                Eq(ReminderWords.Day(new DateTime(2027, 1, 9), now, us), CalendarWords.ShortDate(new DateTime(2027, 1, 9), us) + " 2027", "a day of another year");
                Eq(ReminderWords.When(Once("a", "2026-12-04T16:30"), now, us), "Today · 4:30 PM", "one time, 12-hour");
                Eq(ReminderWords.When(Once("a", "2026-12-04T16:30"), now, gb), "Today · 16:30", "one time, 24-hour");
                Eq(ReminderWords.When(Weekly("a", ReminderPlan.Weekdays, "09:00"), now, us), "Weekdays · 9:00 AM", "repeating, 12-hour");
                Eq(ReminderWords.When(Weekly("a", ReminderPlan.Weekdays, "09:00"), now, de), "Weekdays · 09:00", "repeating, 24-hour");
                Eq(ReminderWords.When(Once("a", "nonsense"), now, us), "", "not complete");
                var due = new DateTime(2026, 12, 4, 16, 30, 0);
                Eq(ReminderWords.CardLine(due, due.AddSeconds(20), us), "Reminder · 4:30 PM", "the card, on time");
                Eq(ReminderWords.CardLine(due, due.AddSeconds(20), de), "Reminder · 16:30", "24-hour");
                Eq(ReminderWords.CardLine(due, due.AddHours(2), us), "Was due at 4:30 PM", "shown late");
                Eq(ReminderWords.CardLine(due, due.AddHours(16), us), "Was due yesterday at 4:30 PM", "shown the next day");
                Eq(ReminderWords.CardLine(due, due.AddHours(16), gb), "Was due yesterday at 16:30", "the next day, 24-hour");
                Eq(ReminderWords.Sentence(Once("a", "2026-12-04T16:30"), now, us), "Comes today at 4:30 PM", "the form: today");
                Eq(ReminderWords.Sentence(Once("a", "2026-12-05T09:00"), now, us), "Comes tomorrow at 9:00 AM", "tomorrow");
                Eq(ReminderWords.Sentence(Once("a", "2026-12-12T09:00"), now, gb), "Comes on " + CalendarWords.ShortDate(new DateTime(2026, 12, 12), gb) + " at 09:00", "a later day");
                Eq(ReminderWords.Sentence(Weekly("a", ReminderPlan.Weekdays, "09:00"), now, us), "Comes on weekdays at 9:00 AM", "weekdays");
                Eq(ReminderWords.Sentence(Weekly("a", ReminderPlan.EveryDay, "21:15"), now, us), "Comes every day at 9:15 PM", "every day");
                Eq(ReminderWords.Sentence(Weekly("a", ReminderPlan.Weekend, "10:00"), now, us), "Comes on weekends at 10:00 AM", "weekends");
                Eq(ReminderWords.Sentence(Weekly("a", 2 | 8, "10:00"), now, us), "Comes every Mon, Wed at 10:00 AM", "single days");
                Eq(ReminderWords.Sentence(Weekly("", 2, "10:00"), now, us), "", "not complete: no sentence");
                Check(ReminderWords.CardShort(new string('z', 60)).Length <= 26, "the combined card gets a short form");
            });

            // ------------------------------------------------------------------ cards with buttons, cards that stay

            Run("notes: a plain note is what it always was", () =>
            {
                var n = new IslandNote { Title = "Mouse battery is low" };
                Check(!n.Sticky && n.Action1 == "" && n.Action2 == "" && n.Answer == null && n.Shown == null, "no buttons, does not stay, by default");
                Check(!n.HasActions && !n.Alone, "so it is shown, timed and combined as before");
                var q = new NoteQueue();
                q.Add(n, t0);
                Eq(n.UntilUtc, t0.AddHours(2), "worth showing for two hours");
                IslandNote shown = q.Next(t0, true);
                Check(ReferenceEquals(shown, n), "shown as it is");
                q.Add(NoteOf("Second", ""), t0.AddSeconds(1));
                Check(q.Next(t0.AddSeconds(3), true) == null, "the next one waits until the first has had its seconds");
                Check(q.Next(t0.AddSeconds(6), true) != null, "then it shows");
            });

            Run("notes: a note that stays, and a note with buttons", () =>
            {
                var q = new NoteQueue();
                var sticky = new IslandNote { Title = "Time is up", Sticky = true, Action1 = "Again", Action2 = "Done", Seconds = 20 };
                Check(sticky.HasActions && sticky.Alone, "buttons and stays");
                Check(new IslandNote { Title = "x", Action2 = "Open" }.Alone && new IslandNote { Title = "x", Sticky = true }.Alone, "either one makes it a card of its own");
                q.Add(NoteOf("Mouse battery is low", "Mouse 12%"), t0);
                q.Add(sticky, t0);
                q.Add(NoteOf("Calculus II", "Calculus II at 10:00"), t0);
                Eq(sticky.UntilUtc, DateTime.MaxValue, "it never gets too old to show");
                Check(q.Next(t0.AddHours(3), false) == null, "it waits like every note while the way is not free");
                IslandNote first = q.Next(t0.AddHours(3), true);
                Check(ReferenceEquals(first, sticky), "it is shown as it is, never folded into the combined card");
                Eq(q.Count, 0, "the plain ones were two hours old by then and are gone");

                q = new NoteQueue();
                q.Add(NoteOf("Mouse battery is low", "Mouse 12%"), t0);
                q.Add(sticky, t0);
                q.Add(NoteOf("Calculus II", "Calculus II at 10:00"), t0);
                Check(ReferenceEquals(q.Next(t0.AddMinutes(1), true), sticky), "with others waiting, it comes first and alone");
                Eq(q.Count, 2, "the others keep waiting for their turn");
                IslandNote rest = q.Next(t0.AddMinutes(1).AddSeconds(1), true);
                Check(rest != null && rest.Title == NoteQueue.ManyTitle, "answered a second later, the others follow at once, combined as before");
                Check(!rest.Alone, "the combined card has no buttons");

                q = new NoteQueue();
                var a = new IslandNote { Title = "Take the pizza out", Sticky = true, Action1 = "+10 min", Action2 = "Done", Key = "rem:a" };
                var b = new IslandNote { Title = "Call the dentist", Sticky = true, Action1 = "+10 min", Action2 = "Done", Key = "rem:b" };
                q.Add(a, t0);
                q.Add(b, t0);
                Check(ReferenceEquals(q.Next(t0, true), a), "two that stay: the first");
                Check(ReferenceEquals(q.Next(t0.AddSeconds(1), true), b), "then the second, each by itself");
                Eq(q.Count, 0, "nothing left");

                q = new NoteQueue();
                var asks = new IslandNote { Title = "Download finished", Action1 = "Open", Seconds = 8 };
                q.Add(asks, t0);
                q.Add(NoteOf("Later", ""), t0);
                Check(ReferenceEquals(q.Next(t0, true), asks), "buttons without staying: shown by itself");
                Check(q.Next(t0.AddSeconds(5), true) == null, "it has its seconds like a plain note");
                Check(q.Next(t0.AddSeconds(9), true) != null, "then the next comes");
                Eq(asks.UntilUtc, t0.AddHours(2), "and it is worth showing for two hours only");
            });

            Run("notes: a note that stays in a full line, replaced, or no longer true", () =>
            {
                var q = new NoteQueue();
                var sticky = new IslandNote { Title = "Time is up", Sticky = true, Key = "timer" };
                q.Add(sticky, t0);
                for (int i = 0; i < NoteQueue.Max + 2; i++) q.Add(NoteOf("Note " + i, ""), t0);
                Eq(q.Count, NoteQueue.Max, "the line is never longer than six");
                Check(ReferenceEquals(q.Next(t0, true), sticky), "the one that stays was not pushed out by the others");

                q = new NoteQueue();
                q.Add(sticky, t0);
                var newer = new IslandNote { Title = "Time is up", Line = "Report", Sticky = true, Key = "timer" };
                q.Add(newer, t0.AddSeconds(5));
                Eq(q.Count, 1, "a newer one with the same key takes its place");
                Check(ReferenceEquals(q.Next(t0.AddSeconds(5), true), newer), "and is the one shown");

                q = new NoteQueue();
                bool still = true;
                var asked = new IslandNote { Title = "Time is up", Sticky = true, StillTrue = n => still };
                q.Add(asked, t0);
                still = false;
                Check(q.Next(t0.AddMinutes(5), true) == null && q.Count == 0, "one that is no longer true is dropped, also when it would stay");
                q.Add(sticky, t0);
                q.Drop("timer");
                Eq(q.Count, 0, "and it can be taken back by its key");
            });

            Run("reminders: their places in a day's list of events", () =>
            {
                // today at 15:30: a whole-day event, two still to come (17:00, 19:00), three over (7:00, 9:00, 11:00) at the end
                DateTime day = new DateTime(2026, 12, 4);
                Func<string, int, bool, bool, AgendaRow> ev = (title, hour, whole, over) =>
                    new AgendaRow { Event = new CalendarEvent { Title = title, Key = title }, Start = day.AddHours(hour), End = day.AddHours(hour + 1), WholeDay = whole, Over = over };
                var rows = new List<AgendaRow> { ev("Holiday", 0, true, false), ev("A", 17, false, false), ev("B", 19, false, false), ev("C", 7, false, true), ev("D", 9, false, true), ev("E", 11, false, true) };
                Func<string, int, int, bool, ReminderOnDay> rem = (text, hour, minute, over) =>
                    new ReminderOnDay { Reminder = Once(text, ""), At = day.AddHours(hour).AddMinutes(minute), Over = over };
                var rems = new List<ReminderOnDay> { rem("ten", 10, 0, true), rem("six", 18, 0, false), rem("four", 16, 0, false), rem("late", 21, 0, false), rem("early", 6, 0, true) };
                var list = rows.Select(r => r.Event.Title).ToList();
                foreach (KeyValuePair<int, ReminderOnDay> p in ReminderPlan.Places(rows, rems)) list.Insert(p.Key, p.Value.Reminder.Text);
                Eq(string.Join(" ", list), "Holiday four A six B late early C D ten E", "coming ones between the coming events, the ones that are over between the events that are over");
                list = new List<string>();
                foreach (KeyValuePair<int, ReminderOnDay> p in ReminderPlan.Places(new List<AgendaRow>(), rems)) list.Insert(p.Key, p.Value.Reminder.Text);
                Eq(string.Join(" ", list), "four six late early ten", "without events: coming first, then what is over");
            });

            Run("timer and stopwatch: the PC's clock is set back while they run", () =>
            {
                var t = new FreeTimer();
                t.SetMinutes(25);
                t.Start(t0, false);
                // ten minutes later the clock is set back an hour: 15 minutes were left, 15 minutes are left
                DateTime before = t0.AddMinutes(10), after = before.AddHours(-1);
                Check(t.ClockMoved(after - before), "a running timer follows the clock");
                Eq(t.Left(after), TimeSpan.FromMinutes(15), "it keeps what it had left");
                Check(!t.Tick(after.AddMinutes(14)), "not up a minute early");
                Check(t.Tick(after.AddMinutes(15)), "up when its time is over by the new clock");
                var paused = new FreeTimer();
                paused.Start(t0, false);
                paused.Pause(t0.AddMinutes(5));
                Check(!paused.ClockMoved(TimeSpan.FromHours(-1)), "a paused timer has no end to move");
                Eq(paused.Left(t0), TimeSpan.FromMinutes(20), "and keeps what is left");

                var w = new LapWatch();
                w.Start(t0);
                w.ClockMoved(TimeSpan.FromHours(-1));
                Eq(w.Elapsed(t0.AddSeconds(30).AddHours(-1)), TimeSpan.FromSeconds(30), "a running stopwatch keeps counting from where it was");
                w.Pause(t0.AddSeconds(40).AddHours(-1));
                w.ClockMoved(TimeSpan.FromHours(-1));
                Eq(w.Elapsed(t0), TimeSpan.FromSeconds(40), "a paused one does not change");
            });
        }
    }
}
