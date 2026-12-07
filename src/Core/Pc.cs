using System;
using System.Collections.Generic;
using System.Globalization;

namespace ForestFocus.Core
{
    /// <summary>A size as short text: "640 MB", "9.5 GB", "412 GB", "1.8 TB". One decimal under 10, none from 10 up.</summary>
    public static class SizeText
    {
        private static readonly string[] Units = { "MB", "GB", "TB" };

        public static string Of(long bytes)
        {
            if (bytes <= 0) return "0 MB";
            double v = bytes / (1024.0 * 1024.0);
            int unit = 0;
            // four digits never show: 1000 MB reads "1.0 GB"
            while (unit < Units.Length - 1 && Math.Round(v, MidpointRounding.AwayFromZero) >= 1000) { v /= 1024.0; unit++; }
            double tenth = Math.Round(v * 10, MidpointRounding.AwayFromZero) / 10;
            string number = tenth < 10
                ? Math.Max(0.1, tenth).ToString("0.0", CultureInfo.InvariantCulture)
                : Math.Round(v, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);
            return number + " " + Units[unit];
        }
    }

    /// <summary>One fixed drive.</summary>
    public sealed class DiskInfo
    {
        public string Name = "";        // "C:\"
        public long FreeBytes, TotalBytes;
    }

    /// <summary>The words and the rules of a disk's row.</summary>
    public static class DiskText
    {
        public const int MaxRows = 12;

        /// <summary>"C:" from "C:\" (or from "c").</summary>
        public static string Letter(string name)
        {
            string s = (name ?? "").Trim();
            if (s.Length == 0 || !char.IsLetter(s[0])) return "?";
            return char.ToUpperInvariant(s[0]) + ":";
        }

        /// <summary>Low = less than a tenth of the disk is free.</summary>
        public static bool IsLow(DiskInfo d)
        {
            return d != null && d.TotalBytes > 0 && d.FreeBytes * 10.0 < d.TotalBytes;
        }

        /// <summary>How full the disk is, 0..1 (the bar).</summary>
        public static double Used(DiskInfo d)
        {
            if (d == null || d.TotalBytes <= 0) return 0;
            return Math.Max(0, Math.Min(1, 1.0 - (double)d.FreeBytes / d.TotalBytes));
        }

        /// <summary>"412 GB free of 931 GB"; a low disk says so in words: "Only 18 GB free of 465 GB".</summary>
        public static string Line(DiskInfo d)
        {
            if (d == null) return "";
            return (IsLow(d) ? "Only " : "") + SizeText.Of(d.FreeBytes) + " free of " + SizeText.Of(d.TotalBytes);
        }

        /// <summary>The row's tooltip: "C: is 56% full" or "E: is almost full (96%)".</summary>
        public static string Tip(DiskInfo d)
        {
            if (d == null) return "";
            int full = (int)Math.Round(Used(d) * 100, MidpointRounding.AwayFromZero);
            return IsLow(d) ? Letter(d.Name) + " is almost full (" + full + "%)" : Letter(d.Name) + " is " + full + "% full";
        }

        /// <summary>The rows to show: disks with a size, free never more than the size, by letter, twelve at most.</summary>
        public static List<DiskInfo> Rows(IEnumerable<DiskInfo> disks)
        {
            var list = new List<DiskInfo>();
            if (disks == null) return list;
            foreach (DiskInfo d in disks)
            {
                if (d == null || d.TotalBytes <= 0 || Letter(d.Name) == "?") continue;
                list.Add(new DiskInfo { Name = d.Name, TotalBytes = d.TotalBytes, FreeBytes = Math.Max(0, Math.Min(d.TotalBytes, d.FreeBytes)) });
            }
            list.Sort((a, b) => string.CompareOrdinal(Letter(a.Name), Letter(b.Name)));
            if (list.Count > MaxRows) list.RemoveRange(MaxRows, list.Count - MaxRows);
            return list;
        }
    }

    /// <summary>One program in the list of the biggest memory users: all its processes added up.</summary>
    public sealed class ProgramUse
    {
        public string Name = "";
        public long Bytes;
        public int Processes;
    }

    /// <summary>
    /// Turns Windows' list of processes (a name and the memory in use, nothing else) into "the five programs that
    /// use the most memory": processes of one program are added up, Windows' own bookkeeping rows are left out.
    /// </summary>
    public static class TopPrograms
    {
        public const int Count = 5;

        // rows of the process list that are not programs (lower case, no ".exe")
        private static readonly string[] SystemRows = { "idle", "system", "system idle process", "registry", "memory compression", "secure system", "memcompression" };

        // file names (lower case, no ".exe") that say little, and what the program is called
        private static readonly string[][] Known =
        {
            new[] { "svchost", "Windows services" }, new[] { "dwm", "Desktop Window Manager" }, new[] { "explorer", "File Explorer" },
            new[] { "msmpeng", "Microsoft Defender" }, new[] { "searchhost", "Windows Search" }, new[] { "searchindexer", "Windows Search" },
            new[] { "msedge", "Microsoft Edge" }, new[] { "msedgewebview2", "Edge WebView" }, new[] { "code", "VS Code" },
            new[] { "vmmem", "Virtual machine" }, new[] { "vmmemwsl", "Virtual machine" }, new[] { "steam", "Steam" },
            new[] { "robloxstudiobeta", "Roblox Studio" }, new[] { "windowsterminal", "Terminal" }, new[] { "taskmgr", "Task Manager" },
        };

        /// <summary>A row that is Windows' own bookkeeping, or has no name at all (then .NET hands out the process number).</summary>
        public static bool IsSystemRow(string processName)
        {
            string key = MixerName.Key(processName);
            if (key.Length == 0) return true;
            bool digits = true;
            foreach (char c in key) if (c < '0' || c > '9') { digits = false; break; }
            return digits || Array.IndexOf(SystemRows, key) >= 0;
        }

        /// <summary>The name a process is listed by: "chrome.exe" and "chrome" are both "Chrome".</summary>
        public static string NameOf(string processName)
        {
            string key = MixerName.Key(processName);
            foreach (string[] k in Known) if (k[0] == key) return k[1];
            return MixerName.For(processName, null);
        }

        /// <summary>
        /// The biggest users first. Equal sizes are listed by name, so the list never flickers between two orders.
        /// </summary>
        public static List<ProgramUse> Top(IEnumerable<KeyValuePair<string, long>> processes, int max)
        {
            var byName = new Dictionary<string, ProgramUse>(StringComparer.OrdinalIgnoreCase);
            if (processes != null)
            {
                foreach (KeyValuePair<string, long> p in processes)
                {
                    if (IsSystemRow(p.Key)) continue;
                    string name = NameOf(p.Key);
                    ProgramUse u;
                    if (!byName.TryGetValue(name, out u)) byName[name] = u = new ProgramUse { Name = name };
                    else if (string.CompareOrdinal(name, u.Name) > 0) u.Name = name; // "Chrome" rather than "CHROME", whichever comes first
                    u.Bytes += Math.Max(0, p.Value);
                    u.Processes++;
                }
            }
            var list = new List<ProgramUse>(byName.Values);
            list.Sort((a, b) => a.Bytes != b.Bytes ? b.Bytes.CompareTo(a.Bytes) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            if (max >= 0 && list.Count > max) list.RemoveRange(max, list.Count - max);
            return list;
        }

        /// <summary>The row's tooltip: "Chrome uses 2.1 GB in 23 processes".</summary>
        public static string Tip(ProgramUse p)
        {
            if (p == null) return "";
            return p.Name + " uses " + SizeText.Of(p.Bytes) + (p.Processes > 1 ? " in " + p.Processes + " processes" : "");
        }
    }

    /// <summary>One monitor's answer to "how bright are you": its own scale (often 0..100, not always) and where it stands.</summary>
    public sealed class MonitorLevel
    {
        public string Id = "";      // stays the same while the monitor is plugged in
        public string Name = "";
        public bool Ok;             // false = it did not answer
        public int Min, Max, Current;
    }

    /// <summary>
    /// The hands that reach the monitors. The app has two sets: the real ones (never used in a test run) and a
    /// stand-in with sample monitors that only writes down what it was asked to do.
    /// </summary>
    public interface IMonitorControl
    {
        /// <summary>Asks every monitor once, except the ones in <paramref name="skip"/> (ids). Those that do not answer come back with Ok = false.</summary>
        List<MonitorLevel> Read(ICollection<string> skip);

        /// <summary>Sets one monitor to a value on its own scale. False = it did not take it.</summary>
        bool Set(string id, int raw);
    }

    /// <summary>Brightness in percent and on a monitor's own scale, and the words around it.</summary>
    public static class Brightness
    {
        public const int MaxName = 40;

        public static bool Usable(int min, int max) { return min >= 0 && max > min; }

        /// <summary>Where the monitor stands, 0..100. -1 when its scale makes no sense.</summary>
        public static int ToPercent(int min, int max, int current)
        {
            if (!Usable(min, max)) return -1;
            double f = (Math.Max(min, Math.Min(max, current)) - min) / (double)(max - min);
            return (int)Math.Round(f * 100, MidpointRounding.AwayFromZero);
        }

        /// <summary>The value on the monitor's own scale for a percent. Never outside min..max.</summary>
        public static int FromPercent(int min, int max, int percent)
        {
            if (!Usable(min, max)) return Math.Max(0, min);
            double f = Math.Max(0, Math.Min(100, percent)) / 100.0;
            return min + (int)Math.Round(f * (max - min), MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// What a monitor is called: its own name when Windows knows it ("MSI G274"); otherwise the driver's
        /// description unless that is the generic one; otherwise "Monitor 2" (the number Windows gives the display).
        /// </summary>
        public static string Name(string friendly, string description, string device, int index)
        {
            string s = Clean(friendly);
            if (s.Length == 0)
            {
                string d = Clean(description);
                if (d.Length > 0 && d.IndexOf("generic", StringComparison.OrdinalIgnoreCase) < 0 && d.IndexOf("pnp", StringComparison.OrdinalIgnoreCase) < 0) s = d;
            }
            if (s.Length == 0)
            {
                string digits = "";
                string dev = device ?? "";
                for (int i = dev.Length - 1; i >= 0 && dev[i] >= '0' && dev[i] <= '9'; i--) digits = dev[i] + digits;
                s = "Monitor " + (digits.Length > 0 && digits.Length < 4 ? digits : (index + 1).ToString(CultureInfo.InvariantCulture));
            }
            return s.Length <= MaxName ? s : s.Substring(0, MaxName - 1).TrimEnd() + "\u2026";
        }

        private static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (c == '\0') break;
                sb.Append(char.IsControl(c) ? ' ' : c);
            }
            return sb.ToString().Trim();
        }

        /// <summary>The line a test run writes instead of touching a monitor.</summary>
        public static string DryLine(string name, int percent, int raw)
        {
            return "pc dry brightness " + (name ?? "") + " " + percent.ToString(CultureInfo.InvariantCulture) + "% (value " + raw.ToString(CultureInfo.InvariantCulture) + ")";
        }
    }

    /// <summary>
    /// A slider that is being dragged reports hundreds of values; a monitor should hear at most five a second.
    /// The newest value always wins, and the last one is always sent. Times are milliseconds from any steady clock.
    /// </summary>
    public sealed class SendLimiter
    {
        public const int GapMs = 200;

        private long _sentMs = long.MinValue / 2;
        private int _waiting = -1, _last = -1;
        private bool _busy;

        /// <summary>A new value from the slider. True = send <paramref name="send"/> now; false = it waits (ask Due later).</summary>
        public bool Offer(int value, long nowMs, out int send)
        {
            _waiting = Math.Max(0, value);
            return Due(nowMs, out send);
        }

        /// <summary>Is a waiting value due. True = send it now (it is then on its way: call Completed when the monitor has answered).</summary>
        public bool Due(long nowMs, out int send)
        {
            send = -1;
            if (_waiting < 0) return false;
            if (_waiting == _last) { _waiting = -1; return false; } // the monitor has (or is getting) exactly this value
            if (_busy || nowMs - _sentMs < GapMs) return false;
            send = _last = _waiting;
            _waiting = -1;
            _sentMs = nowMs;
            _busy = true;
            return true;
        }

        /// <summary>The monitor answered the last value that was sent.</summary>
        public void Completed() { _busy = false; }

        /// <summary>
        /// The monitor's level may have changed without this slider (a rule set it, its own buttons were used, it was
        /// read again): the next value is sent even when it is the one that was sent last.
        /// </summary>
        public void Forget() { _last = -1; }

        /// <summary>A value is waiting for its turn.</summary>
        public bool Waiting { get { return _waiting >= 0; } }
    }

    /// <summary>
    /// What is known about the monitors' brightness right now, and which monitors are left alone. Monitors are
    /// asked when the PC view opens; one that did not answer, or did not take a value, is not asked again until the
    /// view is opened the next time.
    /// </summary>
    public sealed class BrightnessBoard
    {
        public sealed class Row
        {
            public string Id = "", Name = "";
            public int Min, Max, Percent;
        }

        private readonly List<Row> _rows = new List<Row>();
        private readonly HashSet<string> _failed = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The monitors that answered, in the order Windows lists them.</summary>
        public IList<Row> Rows { get { return _rows; } }

        /// <summary>The monitors have been asked since the view was opened (or since a rule last needed them).</summary>
        public bool Asked { get; private set; }

        /// <summary>The ids that must not be asked.</summary>
        public List<string> Skip() { return new List<string>(_failed); }

        public bool IsFailed(string id) { return id != null && _failed.Contains(id); }

        /// <summary>The PC view opened: everything may be asked once more. What was shown stays until the new answer is in.</summary>
        public void Opened()
        {
            _failed.Clear();
            Asked = false;
        }

        public Row Find(string id)
        {
            foreach (Row r in _rows) if (r.Id == id) return r;
            return null;
        }

        /// <summary>The answer to an ask (null = nothing came back in time: nothing is listed).</summary>
        public void Apply(IList<MonitorLevel> answers)
        {
            Asked = true;
            _rows.Clear();
            if (answers == null) return;
            foreach (MonitorLevel m in answers)
            {
                if (m == null || string.IsNullOrEmpty(m.Id) || _failed.Contains(m.Id)) continue;
                if (!m.Ok || !Brightness.Usable(m.Min, m.Max)) { _failed.Add(m.Id); continue; }
                if (Find(m.Id) != null) continue;
                _rows.Add(new Row { Id = m.Id, Name = m.Name ?? "", Min = m.Min, Max = m.Max, Percent = Brightness.ToPercent(m.Min, m.Max, m.Current) });
            }
        }

        /// <summary>A monitor did not take a value: its row goes, and it is left alone.</summary>
        public void Failed(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            _failed.Add(id);
            _rows.RemoveAll(r => r.Id == id);
        }

        /// <summary>What one "set every monitor" run did.</summary>
        public sealed class SetAllResult
        {
            public List<MonitorLevel> Answers = new List<MonitorLevel>();
            public List<string> Refused = new List<string>();   // answered, but did not take the value
            public int Done;
        }

        /// <summary>
        /// The rule action: asks the monitors (never the ones in <paramref name="skip"/>) and sets each one that
        /// answers to the percent, on its own scale. Touches nothing but the hands, so it can run on any thread.
        /// </summary>
        public static SetAllResult SetAll(IMonitorControl hands, ICollection<string> skip, int percent)
        {
            var result = new SetAllResult();
            List<MonitorLevel> answers = hands.Read(skip ?? new List<string>());
            if (answers == null) return result;
            result.Answers = answers;
            foreach (MonitorLevel m in answers)
            {
                if (m == null || !m.Ok || !Brightness.Usable(m.Min, m.Max)) continue;
                int raw = Brightness.FromPercent(m.Min, m.Max, percent);
                if (hands.Set(m.Id, raw)) { m.Current = raw; result.Done++; }
                else result.Refused.Add(m.Id);
            }
            return result;
        }

        /// <summary>Takes in what a "set every monitor" run found. Returns how many monitors now have the value.</summary>
        public int Apply(SetAllResult result)
        {
            if (result == null) { Apply((IList<MonitorLevel>)null); return 0; }
            Apply(result.Answers);
            foreach (string id in result.Refused) Failed(id);
            return result.Done;
        }
    }
}
