using System;
using System.Collections.Generic;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        private static List<AppSound> SampleApps()
        {
            var list = new List<AppSound>();
            MixerList.Add(list, "spotify", "Spotify", "", 0.8, false, true);
            MixerList.Add(list, "chrome", "Google Chrome", "", 0.55, false, false);
            MixerList.Add(list, "discord", "Discord", "", 1, false, false);
            MixerList.Add(list, AppSound.SystemKey, "System sounds", "", 1, false, false);
            MixerList.Finish(list);
            return list;
        }

        private static string MatchKey(string sourceId, bool light, List<AppSound> apps)
        {
            AppSound a = PlayerSound.Match(sourceId, light, apps);
            return a == null ? null : a.Key;
        }

        /// <summary>Unit tests of: player volume, output device, microphone.</summary>
        private static void SoundTests()
        {
            Run("Sound: a test run changes nothing, it only writes down what it would do", () =>
            {
                Check(!SoundGate.Hold(null, "spotify level=0.400"), "the real app passes the gate");
                Check(!SoundGate.Hold(null, "output Speakers"), "the real app passes the gate for a device too");

                var trace = new List<string>();
                Check(SoundGate.Hold(trace, SoundLog.Level("spotify", 0.4, null)), "a test run holds a program's volume");
                Eq(trace[0], "dry spotify level=0.400", "and writes it down");
                Check(SoundGate.Hold(trace, SoundLog.Level(SoundLog.MasterKey, null, true)), "a test run holds the PC's own mute");
                Eq(trace[1], "dry master mute=True", "master line");
                Check(SoundGate.Hold(trace, SoundLog.Output("Headphones (Wireless Headset)")), "a test run holds the output device");
                Eq(trace[2], "dry output Headphones (Wireless Headset)", "device line");
                Check(SoundGate.Hold(trace, SoundLog.Mic(true)), "a test run holds the microphone");
                Eq(trace[3], "dry microphone mute=True", "microphone line");
                Check(SoundGate.Hold(trace, SoundLog.Mic(false)), "and its un-mute");
                Eq(trace[4], "dry microphone mute=False", "un-mute line");
                Check(SoundGate.Hold(trace, SoundLog.Level("testtone", 0.25, false)), "no program is ever let through, whatever it is called");
                Eq(trace[5], "dry testtone level=0.250 mute=False", "level and mute in one line");
                Check(SoundGate.Hold(trace, null), "a change without words is held as well");
                Eq(trace[6], "dry ", "and still leaves its line");
                Eq(trace.Count, 7, "one line per change");
                foreach (string line in trace) Check(line.StartsWith("dry ", StringComparison.Ordinal), "every line of a test run says dry: " + line);

                Eq(SoundLog.Level(AppSound.SystemKey, 1, false), "system level=1.000 mute=False", "Windows' own sounds are called system");
                Eq(SoundLog.Level("chrome", null, true), "chrome mute=True", "mute alone");
                Eq(SoundLog.Level("chrome", 0.3333, null), "chrome level=0.333", "level alone, three places, with a point");
                Eq(SoundLog.Output("  Speakers \t(Desk\r\nAudio) "), "output Speakers (Desk Audio)", "a device name is one line in the log");
                Eq(SoundLog.Output(null), "output Unnamed device", "a device without a name");
            });

            Run("Sound: which program the Music tab's slider belongs to", () =>
            {
                List<AppSound> apps = SampleApps();
                Eq(MatchKey("win:Spotify.exe", false, apps), "spotify", "Spotify's own program, by file name");
                Eq(MatchKey("win:chrome.exe", false, apps), "chrome", "a browser by file name");
                Eq(MatchKey("win:Chrome", false, apps), "chrome", "a browser that names itself without .exe");
                Eq(MatchKey("win:SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", false, apps), "spotify", "the Store version of Spotify");
                Eq(MatchKey("win:Spotify.exe#1", false, apps), "spotify", "the second session of one program");
                Eq(MatchKey("win:C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe", false, apps), "chrome", "a full path");
                Eq(MatchKey("win:vlc.exe", false, apps), null, "a player without a sound session: no slider");
                Eq(MatchKey("win:Spotify.exe", true, apps), null, "Spotify's light player has its own volume: never two");
                Eq(MatchKey(MediaHubSpotifyId, true, apps), null, "the light player's own id");
                Eq(MatchKey(MediaHubSpotifyId, false, apps), null, "not a Windows player");
                Eq(MatchKey(null, false, apps), null, "nothing playing");
                Eq(MatchKey("", false, apps), null, "no id");
                Eq(MatchKey("win:", false, apps), null, "an empty id");
                Eq(MatchKey("win:Spotify.exe", false, new List<AppSound>()), null, "no sessions at all");
                Eq(MatchKey("win:Spotify.exe", false, null), null, "no list");

                var more = new List<AppSound>();
                MixerList.Add(more, "firefox", "Firefox", "", 0.5, false, true);
                MixerList.Add(more, "msedge", "Microsoft Edge", "", 0.5, false, false);
                MixerList.Add(more, "microsoft.media.player", "Media Player", "", 0.5, false, false);
                MixerList.Add(more, AppSound.SystemKey, "System sounds", "", 1, false, false);
                Eq(MatchKey("win:308046B0AF4A39CB", false, more), "firefox", "Firefox names itself with a number: found by its name");
                Eq(MatchKey("win:MSEdge", false, more), "msedge", "Edge");
                Eq(MatchKey("win:Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", false, more), "microsoft.media.player", "Media Player, by the name the Music tab gives it");
                Eq(MatchKey("win:System", false, more), null, "Windows' own sounds are never a player");
                Eq(MatchKey("win:ab", false, more), null, "a two-letter name matches nothing by chance");

                Eq(PlayerSound.AppId("win:Spotify.exe#12"), "Spotify.exe", "the session number is not part of the program");
                Eq(PlayerSound.AppId("win:C#Player.exe"), "C#Player.exe", "a # inside a name stays");
                Eq(PlayerSound.AppId("win:Tune#x"), "Tune#x", "only digits after # are a session number");
                Eq(PlayerSound.AppId("spotify-light"), null, "not a Windows player");
            });

            Run("Sound: several sessions of one program are one line", () =>
            {
                var list = new List<AppSound>();
                MixerList.Add(list, "chrome", "Google Chrome", "", 0.3, true, false);
                MixerList.Add(list, "chrome", "Google Chrome", "C:\\x\\chrome.exe", 0.7, false, true);
                MixerList.Add(list, "chrome", "Google Chrome", "", 0.5, true, false);
                Eq(list.Count, 1, "three helpers, one line");
                Eq(list[0].Level, 0.7, "the loudest counts");
                Check(!list[0].Muted, "muted only when all of them are");
                Check(list[0].Active, "playing when one of them is");
                Eq(list[0].Path, "C:\\x\\chrome.exe", "the file is taken from the helper that has one");
                MixerList.Add(list, "", "Nameless", "", 1, false, false);
                MixerList.Add(list, null, "Nameless", "", 1, false, false);
                Eq(list.Count, 1, "a session without a program is not listed");

                MixerList.Add(list, AppSound.SystemKey, "System sounds", "", 1, false, false);
                MixerList.Add(list, "zeta", "zeta", "", 1, false, false);
                MixerList.Add(list, "alpha", "Alpha", "", 1, false, false);
                MixerList.Finish(list);
                Eq(list[0].Key, "alpha", "by name");
                Eq(list[list.Count - 1].Key, AppSound.SystemKey, "Windows' own sounds last");
                for (int i = 0; i < 30; i++) MixerList.Add(list, "p" + i, "Program " + i, "", 1, false, false);
                MixerList.Finish(list);
                Eq(list.Count, MixerList.MaxLines, "never more lines than fit");

                AppSound two = PlayerSound.Match("win:chrome.exe", false, list);
                Check(two != null && two.Level == 0.7, "the slider follows the merged line");
            });

            Run("Sound: the slider's numbers", () =>
            {
                Eq(PlayerSound.ToSlider(0.8), 80.0, "80%");
                Eq(PlayerSound.ToSlider(0.004), 0.0, "rounds down");
                Eq(PlayerSound.ToSlider(0.996), 100.0, "rounds up");
                Eq(PlayerSound.ToSlider(1.7), 100.0, "never above 100");
                Eq(PlayerSound.ToSlider(-0.2), 0.0, "never below 0");
                Eq(PlayerSound.ToSlider(double.NaN), 0.0, "not a number");
                Eq(PlayerSound.ToLevel(40), 0.4, "40 is 0.4");
                Eq(PlayerSound.ToLevel(250), 1.0, "clamped high");
                Eq(PlayerSound.ToLevel(-3), 0.0, "clamped low");
                Eq(PlayerSound.ToLevel(double.NaN), 0.0, "not a number");
                for (int v = 0; v <= 100; v += 5) Eq(PlayerSound.ToSlider(PlayerSound.ToLevel(v)), (double)v, "there and back " + v);
                Check(PlayerSound.Unmutes(true, 20, 30), "turning a muted program up un-mutes it");
                Check(!PlayerSound.Unmutes(true, 30, 20), "turning it down does not");
                Check(!PlayerSound.Unmutes(false, 20, 30), "nothing to un-mute");
                Eq(PlayerSound.Tip("Spotify", 0.8, false), "Volume of Spotify only, not the whole PC \u00B7 80%", "the tooltip names the program");
                Eq(PlayerSound.Tip("Chrome", 0.8, true), "Volume of Chrome only, not the whole PC \u00B7 muted", "and says when it is muted");
                Eq(PlayerSound.Tip("", 0.5, false), "Volume of the player only, not the whole PC \u00B7 50%", "a player without a name");
            });

            Run("Sound: device names", () =>
            {
                Eq(DeviceNames.Clean("Speakers (Realtek(R) Audio)"), "Speakers (Realtek(R) Audio)", "a name stays as Windows gives it");
                Eq(DeviceNames.Clean("  Line \t one\r\n two "), "Line one two", "one line, single spaces");
                Eq(DeviceNames.Clean(""), DeviceNames.Unnamed, "empty");
                Eq(DeviceNames.Clean(null), DeviceNames.Unnamed, "null");
                Eq(DeviceNames.Clean(" \t "), DeviceNames.Unnamed, "only spaces");
                string longName = DeviceNames.Clean(new string('x', 400));
                Check(longName.Length == DeviceNames.MaxLength && longName.EndsWith("\u2026"), "an absurdly long name is cut (" + longName.Length + ")");
                string ok = "Headphones (2- Very Long Wireless Gaming Headset Name With Dongle, Stereo)";
                Eq(DeviceNames.Clean(ok), ok, "a long real name is kept whole (the row shortens it and the tooltip has it all)");

                var list = new List<SoundDevice>
                {
                    new SoundDevice { Id = "a", Name = "Speakers" }, new SoundDevice { Id = "b", Name = "Speakers" },
                    new SoundDevice { Id = "c", Name = "speakers" }, new SoundDevice { Id = "d", Name = "" },
                    new SoundDevice { Id = "e", Name = null }, new SoundDevice { Id = "f", Name = "Speakers (2)" },
                };
                DeviceNames.MakeUnique(list);
                Eq(list[0].Name, "Speakers", "the first keeps its name");
                Eq(list[1].Name, "Speakers (2)", "the second gets (2)");
                Eq(list[2].Name, "speakers (3)", "the third gets (3), whatever its capitals");
                Eq(list[3].Name, DeviceNames.Unnamed, "a device without a name is still listed");
                Eq(list[4].Name, DeviceNames.Unnamed + " (2)", "two without a name");
                Eq(list[5].Name, "Speakers (2) (2)", "a real name that looks like a number is not confused with one");
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (SoundDevice d in list) Check(seen.Add(d.Name), "every name is different: " + d.Name);
                DeviceNames.MakeUnique(null);
            });

            Run("Sound: the device picker's states", () =>
            {
                DateTime t = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
                var p = new DevicePicker();
                Eq(p.Mode, PickerMode.NoOutput, "no devices");
                Eq(p.Value(t), DevicePicker.NoOutput, "it says so");
                Check(!p.CanOpen && !p.Toggle(), "nothing to unfold");
                Check(p.Tip(t).Length > 0, "a tooltip in every state");

                p.SetDevices(new[] { new SoundDevice { Id = "a", Name = "Speakers", IsDefault = true } });
                Eq(p.Mode, PickerMode.Single, "one device");
                Eq(p.Value(t), "Speakers", "its name");
                Check(!p.Toggle(), "one device: nothing to choose, no list");
                Check(p.Tip(t).Contains("only output"), "the tooltip says why");

                var two = new[] { new SoundDevice { Id = "a", Name = "Speakers", IsDefault = true }, new SoundDevice { Id = "b", Name = "Headphones" } };
                p.SetDevices(two);
                Eq(p.Mode, PickerMode.Closed, "two devices: closed");
                Check(p.Toggle(), "a click unfolds the list");
                Eq(p.Mode, PickerMode.Open, "open");
                Check(!p.Toggle(), "a second click folds it");
                p.Toggle();
                Eq(p.Choose("a"), null, "a click on the device that is already chosen does nothing");
                Eq(p.Mode, PickerMode.Closed, "but folds the list");
                p.Toggle();
                SoundDevice want = p.Choose("b");
                Check(want != null && want.Id == "b" && want.Name == "Headphones", "a click on another device asks for it");
                Eq(p.Mode, PickerMode.Closed, "and folds the list");
                Eq(p.Value(t), "Speakers", "nothing changes before Windows answered");
                p.Result("b", true, t);
                Eq(p.Value(t), "Headphones", "Windows agreed: the row shows the new device");
                Check(p.Current != null && p.Current.Id == "b", "and it is the marked one");
                Eq(p.Choose("gone"), null, "a device that is not there any more");
                Eq(p.Choose(null), null, "no id");

                p.Toggle();
                want = p.Choose("a");
                p.Result(want.Id, false, t);
                Eq(p.Value(t), DevicePicker.Refused, "Windows refused: the row says so");
                Eq(DevicePicker.Refused, "Windows did not allow the change", "in these words");
                Check(p.ShowsRefusal(t.AddSeconds(5)), "for a few seconds");
                Check(!p.ShowsRefusal(t.AddSeconds(DevicePicker.RefusedSeconds + 0.1)), "then no more");
                Eq(p.Value(t.AddSeconds(7)), "Headphones", "and the device that still plays is shown again");
                Check(p.Current.Id == "b", "nothing else happened");
                Check(p.Tip(t).Contains("Headphones"), "the tooltip still names the device");

                p.Toggle();
                p.SetDevices(new[] { new SoundDevice { Id = "b", Name = "Headphones", IsDefault = true } });
                Eq(p.Mode, PickerMode.Single, "the other device was unplugged while the list was open: it folds");
                p.SetDevices(two);
                Eq(p.Mode, PickerMode.Closed, "and stays folded when it comes back");

                p.SetDevices(new[] { new SoundDevice { Id = "a", Name = "Speakers" }, new SoundDevice { Id = "b", Name = "Speakers" }, new SoundDevice { Id = "", Name = "broken" }, null });
                Eq(p.Devices.Count, 2, "a device without an id is not offered");
                Eq(p.Devices[1].Name, "Speakers (2)", "twins are told apart");
                Eq(p.Value(t.AddSeconds(10)), "Speakers", "no marked device: the first is shown");
                Eq(p.Name, "Speakers", "the name by itself");

                var ro = new DevicePicker { ReadOnly = true };
                ro.SetDevices(two);
                Eq(ro.Mode, PickerMode.Single, "read-only: the device is shown");
                Check(!ro.Toggle(), "the click is not offered");
                Eq(ro.Choose("b"), null, "and nothing can be chosen");
                Eq(ro.Value(t), "Speakers", "the name is still there");

                var many = new List<SoundDevice>();
                for (int i = 0; i < 7; i++) many.Add(new SoundDevice { Id = "d" + i, Name = "Output " + i, IsDefault = i == 3 });
                p.SetDevices(many);
                Eq(p.Devices.Count, 7, "seven devices, none hidden");
                Eq(p.Value(t.AddSeconds(10)), "Output 3", "the chosen one");
                p.Toggle();
                p.Close();
                Eq(p.Mode, PickerMode.Closed, "closing from outside (the view was left)");
            });

            Run("Sound: the microphone row's words", () =>
            {
                int room = MicText.RowLetters;
                Eq(MicText.InUse(new string[0], room), "", "nobody");
                Eq(MicText.InUse(null, room), "", "no list");
                Eq(MicText.InUse(new[] { "Discord" }, room), "In use by Discord", "one program");
                Eq(MicText.InUse(new[] { "Zoom", "OBS" }, room), "In use by OBS and Zoom", "two short names, in a fixed order");
                Eq(MicText.InUse(new[] { "OBS Studio", "Discord" }, room), "In use by 2 programs", "two names that do not fit the row: their number");
                Eq(MicText.InUse(new[] { "OBS Studio", "Discord" }, 80), "In use by Discord and OBS Studio", "with room, both names");
                Eq(MicText.InUse(new[] { "Voicemod", "OBS Studio", "Discord" }, room), "In use by 3 programs", "three programs");
                Eq(MicText.InUse(new[] { "c", "b", "a" }, room), "In use by a and 2 more", "three short names");
                Eq(MicText.InUse(new[] { "a", "b", "c", "d", "e", "f" }, room), "In use by a and 5 more", "many programs");
                Eq(MicText.InUse(new[] { "Discord", "discord", " ", null, "Discord " }, room), "In use by Discord", "doubles and empty names do not count");
                Eq(MicText.InUse(new[] { "A Program With A Very Long Name" }, room), "In use by A Program With A Very Long Name", "one long name is not replaced by a number");
                foreach (string[] users in new[] { new[] { "Discord", "OBS Studio" }, new[] { "Discord", "OBS Studio", "Voicemod" }, new[] { "Zoom", "OBS" }, new[] { "Ab", "Cd", "Ef", "Gh" } })
                {
                    Check(MicText.Status(true, false, users).Length <= room, "two or more programs always fit the row: " + MicText.Status(true, false, users));
                    Check(MicText.Status(true, true, users).Length <= room + 2, "also while muted: " + MicText.Status(true, true, users));
                }
                Eq(MicText.InUseAll(new[] { "Voicemod", "OBS Studio", "Discord" }), "In use by Discord, OBS Studio and Voicemod", "the tooltip names all of them");
                Eq(MicText.InUseAll(new[] { "Discord" }), "In use by Discord", "one, in the tooltip");

                Eq(MicText.Status(true, false, null), "Not in use", "idle");
                Eq(MicText.Status(true, false, new[] { "Discord" }), "In use by Discord", "live");
                Eq(MicText.Status(true, true, null), "Muted", "muted");
                Eq(MicText.Status(true, true, new[] { "Discord" }), "Muted \u00B7 in use by Discord", "muted while a program listens");
                Eq(MicText.Status(true, true, new[] { "Discord", "OBS Studio", "Voicemod" }), "Muted \u00B7 in use", "muted, three programs: short, the tooltip has the names");
                Eq(MicText.Status(true, true, new[] { "a", "b" }), "Muted \u00B7 in use by a and b", "muted, two short names");
                Eq(MicText.Status(true, false, new[] { "Discord", "OBS Studio", "Voicemod" }), "In use by 3 programs", "live, three programs");
                Eq(MicText.Status(false, true, new[] { "Discord" }), "Not connected", "no microphone at all");
                Eq(MicText.StatusAll(false, false, null), "No microphone is switched on", "no microphone, tooltip");
                Eq(MicText.StatusAll(true, true, new[] { "B", "A", "C" }), "Muted \u00B7 in use by A, B and C", "tooltip, muted");

                Eq(MicText.Dot(false, null), "", "no dot without a program");
                Eq(MicText.Dot(false, new[] { "Discord" }), "Microphone in use by Discord", "the dot's words, live");
                Eq(MicText.Dot(true, new[] { "Discord", "OBS Studio" }), "Microphone is muted \u00B7 in use by Discord and OBS Studio", "the dot's words, muted");
                Eq(MicText.MuteTip(false), "Mute the microphone", "the button, live");
                Eq(MicText.MuteTip(true), "Unmute the microphone", "the button, muted");

                Eq(MicLevel.Bar(0), 0.0, "silence");
                Eq(MicLevel.Bar(1), 1.0, "full");
                Eq(MicLevel.Bar(0.25), 0.5, "quiet speech is still visible");
                Eq(MicLevel.Bar(double.NaN), 0.0, "not a number");
                Eq(MicLevel.Bar(-1), 0.0, "the device went away");
                Eq(MicLevel.Bar(7), 1.0, "never over the end");
                Eq(MicLevel.Next(0.2, 0.81, 0.08), 0.9, "the bar jumps up with the voice");
                Check(Math.Abs(MicLevel.Next(0.9, 0, 0.1) - (0.9 - MicLevel.FallPerSecond * 0.1)) < 1e-9, "and falls back calmly");
                Eq(MicLevel.Next(0.05, 0, 1), 0.0, "down to nothing, never below");
                Eq(MicLevel.Next(0.5, 0.16, 5), 0.4, "never below what is heard now");
                Eq(MicLevel.Next(double.NaN, 0, 0.1), 0.0, "a broken value heals");
                Eq(MicLevel.Next(0.5, 0, 0), 0.5, "no time passed, nothing falls");
            });

            Run("Sound: the sample data of a test run", () =>
            {
                SoundDemo d = SoundDemo.Parse(null);
                Check(d.HasOutput && d.Outputs.Count == 2 && d.Outputs[0].IsDefault && !d.Outputs[1].IsDefault, "without the switch: two sample outputs, the first chosen");
                Check(d.HasMic && !d.MicMuted && d.MicUsers.Count == 0, "a sample microphone that nobody uses");
                Eq(d.Apps.Count, 4, "four sample programs");
                Eq(d.Apps[d.Apps.Count - 1].Key, AppSound.SystemKey, "Windows' own sounds among them, last");
                Eq(d.Player, "", "no made-up song unless asked for");
                Check(!d.RefuseSwitch && !d.ReadOnly, "the device can be changed");

                d = SoundDemo.Parse("out=Speakers|Headphones*|Monitor;mic=Desk microphone;level=45;muted;use=Discord|OBS Studio;apps=Spotify/spotify:80:playing|Google Chrome/chrome:55:muted|Notes:30:@C:\\Windows\\notepad.exe;master=40;mastermuted;play=Spotify.exe;fail");
                Eq(d.Outputs.Count, 3, "three outputs");
                Check(!d.Outputs[0].IsDefault && d.Outputs[1].IsDefault && d.Outputs[1].Name == "Headphones", "the starred one is where sound goes");
                Eq(d.MicName, "Desk microphone", "microphone name");
                Check(d.MicMuted && Math.Abs(d.MicPeak - 0.45) < 1e-9, "muted, level 45");
                Eq(string.Join(",", d.MicUsers), "Discord,OBS Studio", "two programs record");
                Eq(d.Apps.Count, 3, "three programs");
                AppSound chrome = d.Apps[0], notes = d.Apps[1], spotify = d.Apps[2];
                Check(chrome.Key == "chrome" && chrome.Name == "Google Chrome" && chrome.Muted && Math.Abs(chrome.Level - 0.55) < 1e-9, "name/key:level:muted");
                Check(notes.Key == "notes" && notes.Path == "C:\\Windows\\notepad.exe" && Math.Abs(notes.Level - 0.3) < 1e-9, "a key from the name, an icon file with a colon in it");
                Check(spotify.Active && !spotify.Muted, "playing");
                Check(Math.Abs(d.Master - 0.4) < 1e-9 && d.MasterMuted, "the PC's volume");
                Eq(d.Player, "Spotify.exe", "the player of the made-up song");
                Check(d.RefuseSwitch, "Windows refuses the change");

                // a run believes its own (dry) changes
                Check(d.SetApp("spotify", 0.25, true) && Math.Abs(d.AppsNow()[2].Level - 0.25) < 1e-9 && d.AppsNow()[2].Muted, "a program's volume");
                Check(!d.SetApp("nothere", 0.5, null), "a program that is not there");
                Check(d.SetMaster(0.9, false) && d.Master == 0.9 && !d.MasterMuted, "the PC's volume");
                Check(d.SetMicMute(false) && !d.MicMuted, "the microphone");
                Check(!d.SetOutput("demo-out-0") && d.Outputs[1].IsDefault, "a refused device change changes nothing");
                d.RefuseSwitch = false;
                Check(d.SetOutput("demo-out-0") && d.OutputsNow()[0].IsDefault && !d.OutputsNow()[1].IsDefault, "an allowed one moves the mark");
                Check(!d.SetOutput("nothere"), "a device that is not there");
                d.AppsNow()[0].Level = 0;
                Check(d.Apps[0].Level > 0, "the view gets copies, not the sample itself");

                d = SoundDemo.Parse("out=;mic=");
                Check(!d.HasOutput && d.Outputs.Count == 0 && d.AppsNow() == null, "no output: no programs either");
                Check(!d.HasMic && !d.SetMicMute(true) && !d.SetMaster(0.5, null), "no microphone, nothing to mute");

                d = SoundDemo.Parse("out=A*|B*|?| ;apps=System sounds/system:100|:50;level=abc;readonly;unknown=1;;");
                Check(d.Outputs.Count == 3 && d.Outputs[0].IsDefault && !d.Outputs[1].IsDefault, "two stars: the first counts");
                Eq(d.Outputs[2].Name, "", "? stands for a device without a name");
                Check(d.Apps.Count == 1 && d.Apps[0].Key == AppSound.SystemKey, "a program without a name is dropped");
                Check(d.MicPeak == 0 && d.ReadOnly && !d.SetOutput("demo-out-1"), "a broken number is 0; read-only refuses");
            });
        }

        private const string MediaHubSpotifyId = "spotify-light"; // MediaHub.SpotifyId (the app's own constant; the tests build without the app)
    }
}
