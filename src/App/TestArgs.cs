using System;
using System.Collections.Generic;

namespace ForestFocus.App
{
    /// <summary>
    /// Test runs only: extra switches of the form --name=value (or just --name), readable from anywhere. They are
    /// ignored in a normal launch, so nothing here can change how the real app behaves.
    /// </summary>
    internal static class TestArgs
    {
        private static readonly Dictionary<string, string> Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>True in a test run (--snapshot or --data-dir).</summary>
        public static bool Active { get; private set; }

        private static TimeSpan _nowShift;
        private static bool _nowRead;

        /// <summary>
        /// The moment a test run believes it is. --now=2026-12-04T15:30 (local date and time) is what the clock shows
        /// when the run starts, and it runs on from there. Without the switch, and always in a normal launch, this is
        /// the real time. The calendar and the automations take their "now" from here, so one switch moves both.
        /// </summary>
        public static DateTime UtcNow
        {
            get
            {
                if (!_nowRead)
                {
                    _nowRead = true;
                    string v = Get("now");
                    DateTime local;
                    if (v != null && DateTime.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out local))
                        _nowShift = local.ToUniversalTime() - DateTime.UtcNow;
                }
                return _nowShift == TimeSpan.Zero ? DateTime.UtcNow : DateTime.UtcNow + _nowShift;
            }
        }

        /// <summary>The same moment as local date and time.</summary>
        public static DateTime LocalNow { get { return UtcNow.ToLocalTime(); } }

        public static void Init(string[] args, bool testRun)
        {
            Active = testRun;
            _nowRead = false;
            _nowShift = TimeSpan.Zero;
            Map.Clear();
            if (!testRun || args == null) return;
            foreach (string a in args)
            {
                if (a == null || !a.StartsWith("--", StringComparison.Ordinal) || a.Length < 3) continue;
                int eq = a.IndexOf('=');
                if (eq < 0) Map[a.Substring(2)] = "";
                else if (eq > 2) Map[a.Substring(2, eq - 2)] = a.Substring(eq + 1).Trim('"');
            }
        }

        /// <summary>The value of --name=value, "" for a bare --name, null when it was not given (or this is not a test run).</summary>
        public static string Get(string name)
        {
            string v;
            return Map.TryGetValue(name, out v) ? v : null;
        }

        public static bool Has(string name) { return Map.ContainsKey(name); }
    }
}
