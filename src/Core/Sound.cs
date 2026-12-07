using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ForestFocus.Core
{
    // The parts of the sound features that need no window and no Windows: which program the Music tab's slider
    // belongs to, what a device is called, what the device picker shows in each state, the words of the microphone
    // row, the line a test run writes instead of changing anything, and the sample data of a test run.

    /// <summary>One program that is (or was just) using a sound output, as the mixer shows it.</summary>
    public sealed class AppSound
    {
        /// <summary>The key of Windows' own sounds (no program file stands behind them).</summary>
        public const string SystemKey = "\nsystem";

        public string Key = "";      // the program's file name in lower case; SystemKey for Windows' own sounds
        public string Name = "";
        public string Path = "";     // the program's file, for its icon ("" = unknown)
        public double Level;         // 0..1, relative to the PC's own volume
        public bool Muted, Active;
    }

    /// <summary>One sound output or microphone, as Windows lists it.</summary>
    public sealed class SoundDevice
    {
        public string Id = "";
        public string Name = "";
        public bool IsDefault;
    }

    /// <summary>The mixer's list: a program's many helpers become one line, in an order that never moves under the mouse.</summary>
    public static class MixerList
    {
        public const int MaxLines = 14;

        /// <summary>Adds one sound session. Several of one program: the loudest level counts, muted only when all are.</summary>
        public static void Add(List<AppSound> list, string key, string name, string path, double level, bool muted, bool active)
        {
            if (list == null || string.IsNullOrEmpty(key)) return;
            foreach (AppSound a in list)
            {
                if (a.Key != key) continue;
                a.Level = Math.Max(a.Level, level);
                a.Muted = a.Muted && muted;
                a.Active = a.Active || active;
                if (a.Path.Length == 0 && !string.IsNullOrEmpty(path)) a.Path = path;
                return;
            }
            list.Add(new AppSound { Key = key, Name = name ?? "", Path = path ?? "", Level = level, Muted = muted, Active = active });
        }

        /// <summary>By name, Windows' own sounds last, and never more lines than fit.</summary>
        public static void Finish(List<AppSound> list)
        {
            if (list == null) return;
            list.Sort((x, y) =>
            {
                bool sx = x.Key == AppSound.SystemKey, sy = y.Key == AppSound.SystemKey;
                if (sx != sy) return sx ? 1 : -1;
                int byName = string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);
                return byName != 0 ? byName : string.CompareOrdinal(x.Key, y.Key);
            });
            if (list.Count > MaxLines) list.RemoveRange(MaxLines, list.Count - MaxLines);
        }
    }

    /// <summary>
    /// The one gate in front of every change to the PC's sound (a program's volume, the PC's volume, the output
    /// device, the microphone). The real app passes. A test run only writes down what it would have done.
    /// </summary>
    public static class SoundGate
    {
        /// <summary>
        /// True = hold: the change must not reach Windows. <paramref name="trace"/> is null in the real app; in a test
        /// run it takes one line per change ("dry ..."), and nothing is ever let through: not a program's volume,
        /// not the PC's, not the output device, not the microphone.
        /// </summary>
        public static bool Hold(List<string> trace, string what)
        {
            if (trace == null) return false;
            trace.Add("dry " + (what ?? ""));
            return true;
        }
    }

    /// <summary>What a change to the PC's sound looks like as one line of a test run's log.</summary>
    public static class SoundLog
    {
        public const string MasterKey = "\nmaster";

        /// <summary>"spotify level=0.400", "master mute=True", "system level=1.000 mute=False".</summary>
        public static string Level(string key, double? level, bool? mute)
        {
            string who = key == MasterKey ? "master" : (key == AppSound.SystemKey ? "system" : (key ?? ""));
            return who
                + (level.HasValue ? " level=" + level.Value.ToString("0.000", CultureInfo.InvariantCulture) : "")
                + (mute.HasValue ? " mute=" + mute.Value : "");
        }

        /// <summary>"output Headphones (Arctis 7)": the device all sound would be sent to.</summary>
        public static string Output(string name) { return "output " + DeviceNames.Clean(name); }

        /// <summary>"microphone mute=True".</summary>
        public static string Mic(bool mute) { return "microphone mute=" + mute; }
    }

    /// <summary>Device names are shown as Windows gives them; this only makes them safe to show and tells twins apart.</summary>
    public static class DeviceNames
    {
        public const string Unnamed = "Unnamed device";
        public const int MaxLength = 120;

        /// <summary>One line, single spaces. A device without a name is called so; an absurdly long one is cut.</summary>
        public static string Clean(string name)
        {
            var sb = new StringBuilder();
            bool space = false;
            foreach (char ch in name ?? "")
            {
                if (char.IsControl(ch) || char.IsWhiteSpace(ch)) { space = sb.Length > 0; continue; }
                if (space) { sb.Append(' '); space = false; }
                sb.Append(ch);
            }
            if (sb.Length == 0) return Unnamed;
            if (sb.Length > MaxLength) return sb.ToString(0, MaxLength - 1).TrimEnd() + "…";
            return sb.ToString();
        }

        /// <summary>Cleans every name; the second device with the same name gets " (2)", the third " (3)".</summary>
        public static void MakeUnique(List<SoundDevice> list)
        {
            if (list == null) return;
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SoundDevice d in list) d.Name = Clean(d.Name);
            foreach (SoundDevice d in list)
            {
                string name = d.Name;
                for (int n = 2; !taken.Add(name); n++) name = d.Name + " (" + n.ToString(CultureInfo.InvariantCulture) + ")";
                d.Name = name;
            }
        }
    }

    public enum PickerMode { NoOutput, Single, Closed, Open }

    /// <summary>
    /// The row "Sound goes to" and its list: which devices there are, whether the list is unfolded, and what the row
    /// says. It decides nothing by itself: a device is only ever chosen by a click.
    /// </summary>
    public sealed class DevicePicker
    {
        public const string NoOutput = "No sound output";
        public const string Refused = "Windows did not allow the change";
        public const double RefusedSeconds = 6;

        private readonly List<SoundDevice> _devices = new List<SoundDevice>();
        private bool _open;
        private DateTime _refusedUntilUtc = DateTime.MinValue;

        /// <summary>Switching is not possible on this PC: the row shows the device and offers no list.</summary>
        public bool ReadOnly;

        public IList<SoundDevice> Devices { get { return _devices; } }

        /// <summary>The outputs Windows lists right now. The list folds when there is nothing left to choose.</summary>
        public void SetDevices(IEnumerable<SoundDevice> now)
        {
            _devices.Clear();
            if (now != null) foreach (SoundDevice d in now) if (d != null && !string.IsNullOrEmpty(d.Id)) _devices.Add(new SoundDevice { Id = d.Id, Name = d.Name, IsDefault = d.IsDefault });
            DeviceNames.MakeUnique(_devices);
            if (!CanOpen) _open = false;
        }

        public SoundDevice Current
        {
            get { foreach (SoundDevice d in _devices) if (d.IsDefault) return d; return null; }
        }

        public bool CanOpen { get { return !ReadOnly && _devices.Count >= 2; } }

        public PickerMode Mode
        {
            get
            {
                if (_devices.Count == 0) return PickerMode.NoOutput;
                if (!CanOpen) return PickerMode.Single;
                return _open ? PickerMode.Open : PickerMode.Closed;
            }
        }

        /// <summary>A change was refused a moment ago, and the row still says so.</summary>
        public bool ShowsRefusal(DateTime utc) { return utc < _refusedUntilUtc; }

        /// <summary>The device all sound goes to, by name.</summary>
        public string Name
        {
            get
            {
                if (_devices.Count == 0) return NoOutput;
                SoundDevice d = Current;
                return d != null ? d.Name : _devices[0].Name;
            }
        }

        /// <summary>What stands after "Sound goes to": the device, or for a moment that Windows refused a change.</summary>
        public string Value(DateTime utc) { return ShowsRefusal(utc) ? Refused : Name; }

        /// <summary>The row's tooltip: the whole name and what a click does.</summary>
        public string Tip(DateTime utc)
        {
            if (_devices.Count == 0) return "No speakers or headphones are switched on";
            string name = Name;
            if (ShowsRefusal(utc)) return Refused + ". Sound still goes to " + name;
            if (ReadOnly) return "Sound goes to " + name + ". Windows does not let this app change it here";
            if (_devices.Count == 1) return "Sound goes to " + name + ", the only output that is switched on";
            return _open ? "Close the list" : "Sound goes to " + name + ". Click to choose another output";
        }

        /// <summary>A click on the row. Returns whether the list is unfolded now.</summary>
        public bool Toggle()
        {
            _open = CanOpen && !_open;
            return _open;
        }

        public void Close() { _open = false; }

        /// <summary>
        /// A click on a device in the list. The list folds. Returns the device all sound should go to now, or null
        /// when there is nothing to do (it already is the one, or it is gone).
        /// </summary>
        public SoundDevice Choose(string id)
        {
            _open = false;
            if (ReadOnly || string.IsNullOrEmpty(id)) return null;
            foreach (SoundDevice d in _devices) if (d.Id == id) return d.IsDefault ? null : d;
            return null;
        }

        /// <summary>What Windows answered to the change.</summary>
        public void Result(string id, bool ok, DateTime utc)
        {
            if (!ok) { _refusedUntilUtc = utc.AddSeconds(RefusedSeconds); return; }
            _refusedUntilUtc = DateTime.MinValue;
            foreach (SoundDevice d in _devices) d.IsDefault = d.Id == id;
        }
    }

    /// <summary>The words of the microphone row and of the dot on the small island.</summary>
    public static class MicText
    {
        public const string Title = "Microphone";
        public const string Missing = "Not connected";
        public const string Idle = "Not in use";
        public const string Muted = "Muted";

        /// <summary>The names as they are shown: no empty ones, no doubles, in an order that does not flip.</summary>
        public static List<string> Names(IEnumerable<string> programs)
        {
            var list = new List<string>();
            if (programs == null) return list;
            foreach (string p in programs)
            {
                string s = (p ?? "").Trim();
                if (s.Length == 0) continue;
                bool have = false;
                foreach (string x in list) if (string.Equals(x, s, StringComparison.OrdinalIgnoreCase)) { have = true; break; }
                if (!have) list.Add(s);
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        /// <summary>The row under the microphone's name has room for about this many letters.</summary>
        public const int RowLetters = 26;

        /// <summary>
        /// "In use by Discord", "In use by Zoom and OBS", "In use by 3 programs": the names while they fit in
        /// <paramref name="room"/> letters, their number when they do not (the tooltip names all of them). "" = nobody.
        /// </summary>
        public static string InUse(IEnumerable<string> programs, int room)
        {
            List<string> n = Names(programs);
            if (n.Count == 0) return "";
            if (n.Count == 1) return "In use by " + n[0];
            string count = "In use by " + n.Count.ToString(CultureInfo.InvariantCulture) + " programs";
            string named = n.Count == 2 ? "In use by " + n[0] + " and " + n[1] : "In use by " + n[0] + " and " + (n.Count - 1).ToString(CultureInfo.InvariantCulture) + " more";
            return named.Length <= room ? named : count;
        }

        /// <summary>Every name, for the tooltip: "In use by Discord, OBS Studio and Voicemod".</summary>
        public static string InUseAll(IEnumerable<string> programs)
        {
            List<string> n = Names(programs);
            if (n.Count == 0) return "";
            var sb = new StringBuilder("In use by ");
            for (int i = 0; i < n.Count; i++) sb.Append(i == 0 ? "" : (i == n.Count - 1 ? " and " : ", ")).Append(n[i]);
            return sb.ToString();
        }

        /// <summary>The small line under the microphone's name.</summary>
        public static string Status(bool present, bool muted, IEnumerable<string> programs)
        {
            if (!present) return Missing;
            if (!muted) return Join(false, InUse(programs, RowLetters));
            // "Muted" comes first and takes room: the names, else their number, else only that it is in use
            string use = InUse(programs, RowLetters - 8);
            if (use.Length > RowLetters - 8 && Names(programs).Count > 1) use = "In use";
            return Join(true, use);
        }

        /// <summary>The same with every name, for the tooltip.</summary>
        public static string StatusAll(bool present, bool muted, IEnumerable<string> programs)
        {
            if (!present) return "No microphone is switched on";
            return Join(muted, InUseAll(programs));
        }

        private static string Join(bool muted, string use)
        {
            if (!muted) return use.Length == 0 ? Idle : use;
            return use.Length == 0 ? Muted : Muted + " · in use" + use.Substring("In use".Length);
        }

        /// <summary>What the dot on the small island says to a screen reader or in a tooltip.</summary>
        public static string Dot(bool muted, IEnumerable<string> programs)
        {
            string use = InUseAll(programs);
            if (use.Length == 0) return "";
            return (muted ? "Microphone is muted · in use" : "Microphone in use") + use.Substring("In use".Length);
        }

        public static string MuteTip(bool muted) { return muted ? "Unmute the microphone" : "Mute the microphone"; }
    }

    /// <summary>The microphone's level bar: jumps up with the voice, falls back calmly.</summary>
    public static class MicLevel
    {
        public const double FallPerSecond = 1.6;

        /// <summary>How full the bar is for a peak (0..1). Quiet speech is still visible.</summary>
        public static double Bar(double peak)
        {
            if (double.IsNaN(peak) || peak <= 0) return 0;
            return peak >= 1 ? 1 : Math.Sqrt(peak);
        }

        public static double Next(double shown, double peak, double dtSeconds)
        {
            double want = Bar(peak);
            if (double.IsNaN(shown) || shown < 0) shown = 0;
            if (want >= shown) return want;
            if (dtSeconds <= 0) return shown;
            return Math.Max(want, shown - FallPerSecond * Math.Min(dtSeconds, 1));
        }
    }

    /// <summary>The Music tab's volume slider: which program it belongs to and how its numbers map.</summary>
    public static class PlayerSound
    {
        public const string SliderName = "Player volume";

        /// <summary>What Windows calls the player behind a source of the media hub ("win:Spotify.exe#1" gives "Spotify.exe"). Null = not a Windows player.</summary>
        public static string AppId(string sourceId)
        {
            if (string.IsNullOrEmpty(sourceId) || !sourceId.StartsWith("win:", StringComparison.Ordinal)) return null;
            string s = sourceId.Substring(4);
            int hash = s.LastIndexOf('#');
            if (hash > 0 && hash < s.Length - 1)
            {
                bool digits = true;
                for (int i = hash + 1; i < s.Length; i++) if (!char.IsDigit(s[i])) { digits = false; break; }
                if (digits) s = s.Substring(0, hash);
            }
            s = s.Trim();
            return s.Length == 0 ? null : s;
        }

        /// <summary>
        /// The mixer line of the program that is playing, or null: then there is no slider. Spotify's light player
        /// has a volume of its own and never gets a second one. A player is found by its program file first, then by
        /// the name the Music tab gives it.
        /// </summary>
        public static AppSound Match(string sourceId, bool spotifyLight, IList<AppSound> apps)
        {
            if (spotifyLight || apps == null || apps.Count == 0) return null;
            string id = AppId(sourceId);
            if (id == null) return null;

            string key = MixerName.Key(id);
            foreach (AppSound a in apps) if (a != null && a.Key == key && key.Length > 0) return a;

            string pretty = MediaApp.Pretty(id);
            if (pretty == "Media") return null;
            foreach (AppSound a in apps)
            {
                if (a == null || string.IsNullOrEmpty(a.Key) || a.Key[0] == '\n') continue;
                if (string.Equals(MediaApp.Pretty(a.Key), pretty, StringComparison.OrdinalIgnoreCase)) return a;
            }
            string want = Plain(pretty);
            if (want.Length < 3) return null;
            foreach (AppSound a in apps)
            {
                if (a == null || string.IsNullOrEmpty(a.Key) || a.Key[0] == '\n') continue;
                string have = Plain(a.Name);
                if (have == want) return a;
                if (want.Length >= 5 && (have.StartsWith(want, StringComparison.Ordinal) || have.EndsWith(want, StringComparison.Ordinal))) return a;
            }
            return null;
        }

        private static string Plain(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in s ?? "") if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            return sb.ToString();
        }

        /// <summary>A level (0..1) as the slider's position (0..100, whole steps).</summary>
        public static double ToSlider(double level)
        {
            if (double.IsNaN(level)) return 0;
            return Math.Round(Math.Max(0, Math.Min(1, level)) * 100);
        }

        /// <summary>The slider's position as a level (0..1).</summary>
        public static double ToLevel(double slider)
        {
            if (double.IsNaN(slider)) return 0;
            return Math.Max(0, Math.Min(1, slider / 100.0));
        }

        /// <summary>Turning a muted program up means you want to hear it.</summary>
        public static bool Unmutes(bool muted, double was, double now) { return muted && now > was; }

        /// <summary>The slider's tooltip names the program it changes.</summary>
        public static string Tip(string program, double level, bool muted)
        {
            string who = string.IsNullOrEmpty(program) ? "the player" : program;
            return "Volume of " + who + " only, not the whole PC · " + (muted ? "muted" : MixerName.Percent(level).ToString(CultureInfo.InvariantCulture) + "%");
        }
    }

    /// <summary>
    /// Test runs only: the made-up sound of a made-up PC, so a picture never shows what the owner really runs and no
    /// test touches the real sound. It is read from one switch:
    ///   --sound-demo=out=Speakers|Headphones*;mic=Desk microphone;level=45;muted;use=Discord|OBS Studio;
    ///                apps=Spotify/spotify:80:playing|Chrome/chrome:55:muted;master=72;play=Spotify.exe;fail
    /// out: the outputs (* = where sound goes; "out=" = none). mic: the microphone ("mic=" = none), level 0-100,
    /// muted, use: the programs recording. apps: Name[/key]:level[:playing][:muted][:@icon file]. master: the PC's
    /// volume, mastermuted. play: the player of a made-up song on the Music tab. fail: Windows refuses the device
    /// change. readonly: the device cannot be changed on this PC. Parts that are left out keep their sample values.
    /// A run believes its own changes: a "dry" volume shows on the slider, a "dry" device becomes the chosen one.
    /// </summary>
    public sealed class SoundDemo
    {
        public readonly List<SoundDevice> Outputs = new List<SoundDevice>();
        public string MicName = "Microphone (Desk USB)";
        public bool HasMic = true, MicMuted;
        public double MicPeak;
        public readonly List<string> MicUsers = new List<string>();
        public readonly List<AppSound> Apps = new List<AppSound>();
        public double Master = 0.72;
        public bool MasterMuted, HasOutput = true, RefuseSwitch, ReadOnly;
        public string Player = "";

        public static SoundDemo Parse(string text)
        {
            var d = new SoundDemo();
            bool outs = false, apps = false;
            foreach (string raw in (text ?? "").Split(';'))
            {
                string part = raw.Trim();
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                string name = (eq < 0 ? part : part.Substring(0, eq)).Trim().ToLowerInvariant();
                string value = eq < 0 ? "" : part.Substring(eq + 1).Trim();
                switch (name)
                {
                    case "out":
                        outs = true;
                        d.Outputs.Clear();
                        foreach (string o in value.Split('|'))
                        {
                            string n = o.Trim();
                            if (n.Length == 0) continue;
                            bool chosen = n.EndsWith("*", StringComparison.Ordinal);
                            if (chosen) n = n.Substring(0, n.Length - 1).Trim();
                            d.Outputs.Add(new SoundDevice { Id = "demo-out-" + d.Outputs.Count.ToString(CultureInfo.InvariantCulture), Name = n == "?" ? "" : n, IsDefault = chosen });
                        }
                        break;
                    case "mic": d.HasMic = value.Length > 0; if (d.HasMic) d.MicName = value; break;
                    case "level": d.MicPeak = Percent(value, 0); break;
                    case "muted": d.MicMuted = true; break;
                    case "use":
                        d.MicUsers.Clear();
                        foreach (string u in value.Split('|')) if (u.Trim().Length > 0) d.MicUsers.Add(u.Trim());
                        break;
                    case "apps":
                        apps = true;
                        d.Apps.Clear();
                        foreach (string a in value.Split('|')) AddApp(d.Apps, a);
                        break;
                    case "master": d.Master = Percent(value, 0.72); break;
                    case "mastermuted": d.MasterMuted = true; break;
                    case "play": d.Player = value; break;
                    case "fail": d.RefuseSwitch = true; break;
                    case "readonly": d.ReadOnly = true; break;
                }
            }
            if (!outs)
            {
                d.Outputs.Add(new SoundDevice { Id = "demo-out-0", Name = "Speakers (Desk Audio)", IsDefault = true });
                d.Outputs.Add(new SoundDevice { Id = "demo-out-1", Name = "Headphones (Wireless Headset)" });
            }
            if (!apps)
            {
                AddApp(d.Apps, "Spotify/spotify:80:playing");
                AddApp(d.Apps, "Chrome/chrome:55");
                AddApp(d.Apps, "Discord/discord:100");
                AddApp(d.Apps, "System sounds/system:100");
            }
            d.HasOutput = d.Outputs.Count > 0;
            if (d.HasOutput)
            {
                bool any = false;
                foreach (SoundDevice o in d.Outputs) { if (any) o.IsDefault = false; else if (o.IsDefault) any = true; }
                if (!any) d.Outputs[0].IsDefault = true;
            }
            MixerList.Finish(d.Apps);
            return d;
        }

        private static double Percent(string s, double fallback)
        {
            double v;
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) || double.IsNaN(v)) return fallback;
            return Math.Max(0, Math.Min(1, v / 100.0));
        }

        private static void AddApp(List<AppSound> list, string text)
        {
            string icon = "";
            int at = text.IndexOf(":@", StringComparison.Ordinal);
            if (at >= 0) { icon = text.Substring(at + 2).Trim(); text = text.Substring(0, at); }
            string[] p = text.Split(':');
            string name = p[0].Trim(), key;
            if (name.Length == 0) return;
            int slash = name.IndexOf('/');
            if (slash > 0) { key = name.Substring(slash + 1).Trim().ToLowerInvariant(); name = name.Substring(0, slash).Trim(); }
            else key = MixerName.Key(name);
            if (key == "system") key = AppSound.SystemKey;
            double level = p.Length > 1 ? Percent(p[1], 1) : 1;
            bool playing = false, muted = false;
            for (int i = 2; i < p.Length; i++)
            {
                string flag = p[i].Trim().ToLowerInvariant();
                if (flag == "playing") playing = true;
                else if (flag == "muted") muted = true;
            }
            MixerList.Add(list, key, name, icon, level, muted, playing);
        }

        public List<AppSound> AppsNow()
        {
            if (!HasOutput) return null;
            var copy = new List<AppSound>();
            foreach (AppSound a in Apps) copy.Add(new AppSound { Key = a.Key, Name = a.Name, Path = a.Path, Level = a.Level, Muted = a.Muted, Active = a.Active });
            return copy;
        }

        public List<SoundDevice> OutputsNow()
        {
            var copy = new List<SoundDevice>();
            foreach (SoundDevice o in Outputs) copy.Add(new SoundDevice { Id = o.Id, Name = o.Name, IsDefault = o.IsDefault });
            return copy;
        }

        public bool SetApp(string key, double? level, bool? mute)
        {
            foreach (AppSound a in Apps)
            {
                if (a.Key != key) continue;
                if (level.HasValue) a.Level = Math.Max(0, Math.Min(1, level.Value));
                if (mute.HasValue) a.Muted = mute.Value;
                return true;
            }
            return false;
        }

        public bool SetMaster(double? level, bool? mute)
        {
            if (!HasOutput) return false;
            if (level.HasValue) Master = Math.Max(0, Math.Min(1, level.Value));
            if (mute.HasValue) MasterMuted = mute.Value;
            return true;
        }

        /// <summary>False = "Windows did not allow the change" (the fail switch), or the device is not there.</summary>
        public bool SetOutput(string id)
        {
            if (RefuseSwitch || ReadOnly) return false;
            bool found = false;
            foreach (SoundDevice o in Outputs) if (o.Id == id) found = true;
            if (!found) return false;
            foreach (SoundDevice o in Outputs) o.IsDefault = o.Id == id;
            return true;
        }

        public bool SetMicMute(bool mute)
        {
            if (!HasMic) return false;
            MicMuted = mute;
            return true;
        }
    }
}
