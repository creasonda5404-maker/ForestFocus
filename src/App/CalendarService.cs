using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>How one connected calendar is doing.</summary>
    internal enum CalendarHealth
    {
        Waiting,    // not read yet
        Fine,
        Stale,      // the last update did not work; what was read before is still shown
        Gone,       // the server refuses the address: it must be connected again
        Locked,     // the stored address cannot be read on this PC / by this user: it must be connected again
    }

    /// <summary>One connected calendar, as the view shows it. The address is never part of it.</summary>
    internal sealed class CalendarInfo
    {
        public string Name;
        public CalendarHealth Health;
        public bool Read;           // its events are in memory
        public bool Busy;           // being fetched right now
        public int Coming;          // events that have not ended yet
        public DateTime ReadUtc;    // the last time it was read
        public bool Hidden;         // still connected, its events are not shown
    }

    /// <summary>
    /// Your calendars: fetches the connected addresses, keeps their events in memory only, and tells the islands
    /// when something changed. Nothing runs until it is needed: no calendar means no timer and no network, and with
    /// calendars but no open view (and no automation waiting for an event) the network is not touched either.
    /// The address of a calendar is a secret: it is stored protected by Windows for this user, and it is never
    /// written to a log, a message or the screen.
    /// </summary>
    internal sealed class CalendarService : IDisposable
    {
        private const int MaxBytes = 8 * 1024 * 1024, TimeoutMs = 15000;
        private const double ViewMinutes = 15, QuietMinutes = 30, FirstQuietSeconds = 20;
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ForestFocus.Calendar.v1");

        /// <summary>Events or the list of calendars changed. Always raised on the UI thread.</summary>
        public event Action Changed;

        /// <summary>The events of one calendar for one stretch of time, oldest first.</summary>
        private sealed class Slice
        {
            public DateTime From, To;
            public CalendarEvent[] Events;
            public long[] Start, End;   // UTC ticks, beside Events
        }

        private sealed class Feed
        {
            public CalendarFeed Stored;
            public string Address;      // null = cannot be read on this PC; "" = a test run's file
            public IcalFile File;
            public Slice Main, Extra;
            public CalendarHealth Health;
            public bool Fetching;
            public int Fails;
            public DateTime ReadUtc, NextTryUtc;
        }

        private readonly Dispatcher _ui;
        private readonly string _dataDir;
        private readonly Func<AppSettings> _settings;
        private readonly List<Feed> _feeds = new List<Feed>();
        private readonly HashSet<object> _viewers = new HashSet<object>();
        private readonly DateTime _startedUtc = TestArgs.UtcNow;
        private DispatcherTimer _timer;
        private bool _keepFresh, _adding, _disposed;
        private DateTime _from, _to;                    // the stretch that is always kept: two months back, thirteen ahead
        private DateTime _windowDay = DateTime.MinValue;
        private DateTime _extraFrom, _extraTo;          // one more stretch, for a month a view asked for outside of it

        public CalendarService(Dispatcher ui, string dataDir, Func<AppSettings> settings)
        {
            _ui = ui;
            _dataDir = dataDir;
            _settings = settings;
            AppSettings st = settings();
            if (st != null && st.Calendars != null)
            {
                foreach (CalendarFeed c in st.Calendars)
                {
                    if (c == null || _feeds.Count >= CalendarAddress.MaxCalendars) continue;
                    string address = Unprotect(c.Secret);
                    _feeds.Add(new Feed { Stored = c, Address = address, Health = address == null ? CalendarHealth.Locked : CalendarHealth.Waiting });
                }
            }
            if (TestArgs.Active) LoadTestCalendars();
        }

        // ------------------------------------------------------------ what the rest of the app asks

        /// <summary>
        /// The events that overlap [fromUtc, toUtc), oldest first, from what is in memory. Cheap and safe to call
        /// from the UI thread at any time; never touches the network.
        /// </summary>
        public List<CalendarEvent> Between(DateTime fromUtc, DateTime toUtc)
        {
            var hits = new List<KeyValuePair<long, CalendarEvent>>();
            long from = fromUtc.Ticks, to = toUtc.Ticks;
            foreach (Feed f in _feeds)
            {
                if (CalendarShow.Hides(f.Stored)) continue;
                Slice s = f.Main;
                if (f.Extra != null && (s == null || fromUtc < s.From || toUtc > s.To) && fromUtc >= f.Extra.From && toUtc <= f.Extra.To) s = f.Extra;
                if (s == null) continue;
                for (int i = 0; i < s.Events.Length; i++)
                {
                    long a = s.Start[i], b = s.End[i];
                    if (a >= to) break;
                    if (b > from || (b == a && a >= from)) hits.Add(new KeyValuePair<long, CalendarEvent>(a, s.Events[i]));
                }
            }
            if (_feeds.Count > 1)
                hits.Sort((x, y) =>
                {
                    int c = x.Key.CompareTo(y.Key);
                    if (c == 0) c = string.CompareOrdinal(x.Value.Title, y.Value.Title);
                    return c != 0 ? c : string.CompareOrdinal(x.Value.Key, y.Value.Key);
                });
            var list = new List<CalendarEvent>(hits.Count);
            foreach (KeyValuePair<long, CalendarEvent> h in hits) list.Add(h.Value);
            return list;
        }

        /// <summary>The first event that starts at or after a moment, or null. From memory, like Between.</summary>
        public CalendarEvent NextFrom(DateTime utc)
        {
            CalendarEvent best = null;
            long bestStart = long.MaxValue;
            foreach (Feed f in _feeds)
            {
                if (CalendarShow.Hides(f.Stored)) continue;
                Slice s = f.Main;
                if (s == null) continue;
                int at = Array.BinarySearch(s.Start, utc.Ticks);
                if (at < 0) at = ~at;
                while (at > 0 && s.Start[at - 1] == utc.Ticks) at--;
                if (at < s.Events.Length && s.Start[at] < bestStart) { best = s.Events[at]; bestStart = s.Start[at]; }
            }
            return best;
        }

        /// <summary>A Calendar view came on screen / left it (one call per island).</summary>
        public void Viewing(object view, bool on)
        {
            if (_disposed || view == null) return;
            bool was = _viewers.Count > 0;
            if (on) _viewers.Add(view); else _viewers.Remove(view);
            if (on && !was)
            {
                DateTime now = TestArgs.UtcNow;
                bool moved = Window(); // a new month began since the last look: every calendar gets the new stretch
                foreach (Feed f in _feeds.ToArray())
                {
                    if (f.Address == null || f.Fetching) continue;
                    // opening the view is a reason to try again, also for an address the server refused before
                    if (f.File == null || f.Health == CalendarHealth.Gone || (now - f.ReadUtc).TotalMinutes >= ViewMinutes) Fetch(f);
                    else if (moved) Rebuild(f);
                }
            }
            Arm();
        }

        /// <summary>Something outside the view needs fresh events (an automation that waits for an event).</summary>
        public void KeepFresh(bool on)
        {
            if (_disposed || _keepFresh == on) return;
            _keepFresh = on;
            Arm();
        }

        /// <summary>A view shows a stretch of time (a month): if it is outside what is kept, it is worked out now.</summary>
        public void Want(DateTime fromUtc, DateTime toUtc)
        {
            if (_disposed || _feeds.Count == 0) return;
            bool moved = Window(); // a new month began while the view was open: the kept stretch moves on
            bool known = (fromUtc >= _from && toUtc <= _to) || (fromUtc >= _extraFrom && toUtc <= _extraTo); // kept, or asked for already
            if (known && !moved) return;
            if (!known)
            {
                _extraFrom = Shift(fromUtc, -45);
                _extraTo = Shift(toUtc, 45);
            }
            foreach (Feed f in _feeds)
            {
                if (!known) f.Extra = null;
                if (f.File != null) Rebuild(f);
            }
        }

        /// <summary>The connected calendars, in the order they were connected.</summary>
        public List<CalendarInfo> Calendars()
        {
            var list = new List<CalendarInfo>(_feeds.Count);
            long now = TestArgs.UtcNow.Ticks;
            foreach (Feed f in _feeds)
            {
                int coming = 0;
                if (f.Main != null) foreach (long end in f.Main.End) if (end > now) coming++;
                list.Add(new CalendarInfo { Name = f.Stored.Name ?? "", Health = f.Health, Read = f.File != null, Busy = f.Fetching, Coming = coming, ReadUtc = f.ReadUtc, Hidden = CalendarShow.Hides(f.Stored) });
            }
            return list;
        }

        public int Count { get { return _feeds.Count; } }

        /// <summary>Fetches every calendar now (the "Update now" and "Try again" buttons).</summary>
        public void UpdateNow()
        {
            if (_disposed) return;
            Log("update");
            foreach (Feed f in _feeds.ToArray())
            {
                if (f.Address == null || f.Fetching) continue;
                Fetch(f);
            }
            Arm();
            RaiseChanged();
        }

        /// <summary>
        /// Connects a calendar: checks the address, fetches it once and reads it. Only when that worked is the address
        /// protected and put into the settings (the caller saves them). <paramref name="done"/> is called on the UI
        /// thread with the result, the calendar's name and how many of its events are still to come.
        /// </summary>
        public void Add(string address, string fallbackName, Action<CalendarAddResult, string, int> done)
        {
            if (_disposed) return;
            string clean = CalendarAddress.Clean(address);
            CalendarAddResult early = CalendarAddResult.Ok;
            if (_feeds.Count >= CalendarAddress.MaxCalendars) early = CalendarAddResult.Full;
            else if (clean == null) early = CalendarAddResult.NotAnAddress;
            else if (_adding) early = CalendarAddResult.NoAnswer;
            else foreach (Feed f in _feeds) if (!string.IsNullOrEmpty(f.Address) && CalendarAddress.Same(f.Address, clean)) early = CalendarAddResult.AlreadyConnected;
            if (early != CalendarAddResult.Ok) { Log("connect: " + early); done(early, null, 0); return; }
            _adding = true;
            var taken = new List<string>();
            foreach (Feed f in _feeds) taken.Add(f.Stored.Name ?? "");
            Window();
            DateTime from = _from, to = _to;
            Task.Run(() =>
            {
                CalendarAddResult result = CalendarAddResult.NoAnswer;
                IcalFile file = null;
                Slice main = null;
                string name = null;
                try
                {
                    int status;
                    byte[] bytes = Download(clean, true, out status);
                    result = CalendarAddress.Outcome(status, bytes != null);
                    if (result == CalendarAddResult.Ok)
                    {
                        file = IcalReader.Read(Encoding.UTF8.GetString(bytes), IanaToWindows);
                        if (!file.IsCalendar) result = CalendarAddResult.NotACalendar;
                        else
                        {
                            name = CalendarWords.PickName(file.Name, fallbackName, taken);
                            main = Build(file, name, from, to);
                        }
                    }
                }
                catch (Exception) { result = CalendarAddResult.NoAnswer; } // never the exception's text: it can hold the address
                Post(() =>
                {
                    _adding = false;
                    string secret = result == CalendarAddResult.Ok ? Protect(clean) : null;
                    if (result == CalendarAddResult.Ok && secret == null) result = CalendarAddResult.NoAnswer;
                    if (result == CalendarAddResult.Ok && _feeds.Count >= CalendarAddress.MaxCalendars) result = CalendarAddResult.Full;
                    if (result != CalendarAddResult.Ok) { Log("connect: " + result); done(result, null, 0); return; }
                    var feed = new Feed { Stored = new CalendarFeed { Name = name, Secret = secret }, Address = clean, File = file, Main = main, Health = CalendarHealth.Fine, ReadUtc = TestArgs.UtcNow };
                    AppSettings st = _settings();
                    if (st.Calendars == null) st.Calendars = new List<CalendarFeed>();
                    st.Calendars.Add(feed.Stored);
                    _feeds.Add(feed);
                    int coming = 0;
                    long now = TestArgs.UtcNow.Ticks;
                    foreach (long end in main.End) if (end > now) coming++;
                    Log("connect: Ok, " + main.Events.Length + " events");
                    Arm();
                    done(CalendarAddResult.Ok, name, coming);
                    RaiseChanged();
                });
            });
        }

        /// <summary>Forgets a calendar: its address and its events, at once. The caller saves the settings.</summary>
        public void Remove(string name)
        {
            if (_disposed) return;
            Feed f = _feeds.Find(x => x.Stored.Name == name);
            if (f == null) return;
            _feeds.Remove(f);
            AppSettings st = _settings();
            if (st.Calendars != null) st.Calendars.Remove(f.Stored);
            f.Address = null;
            f.File = null;
            f.Main = f.Extra = null;
            Log("remove");
            Arm();
            RaiseChanged();
        }

        /// <summary>Shows or hides a calendar's events; it stays connected. The caller saves the settings.</summary>
        public void SetHidden(string name, bool hidden)
        {
            if (_disposed) return;
            Feed f = _feeds.Find(x => x.Stored.Name == name);
            if (f == null || f.Stored.Hidden == hidden) return;
            f.Stored.Hidden = hidden;
            RaiseChanged();
        }

        /// <summary>Test runs only: one line in calendar.log of the run's own data folder (never an address).</summary>
        public void Log(string line)
        {
            if (!TestArgs.Active || string.IsNullOrEmpty(_dataDir)) return;
            try { File.AppendAllText(Path.Combine(_dataDir, "calendar.log"), line + Environment.NewLine); } catch (Exception) { }
        }

        public void Dispose()
        {
            _disposed = true;
            Changed = null;
            if (_timer != null) _timer.Stop();
            _viewers.Clear();
        }

        // ------------------------------------------------------------ timing

        private void RaiseChanged() { Action h = Changed; if (h != null && !_disposed) h(); }

        /// <summary>
        /// Runs something on the UI thread, unless the service was closed in the meantime. Whatever goes wrong in it
        /// stays here: a calendar must never take the app down.
        /// </summary>
        private void Post(Action a)
        {
            try
            {
                _ui.BeginInvoke(new Action(() =>
                {
                    try { if (!_disposed) a(); } catch (Exception) { }
                }));
            }
            catch (Exception) { }
        }

        private static DateTime Shift(DateTime t, double days)
        {
            try { return t.AddDays(days); } catch (ArgumentOutOfRangeException) { return days < 0 ? DateTime.MinValue : DateTime.MaxValue; }
        }

        /// <summary>Moves the kept stretch along with the calendar. True when it changed.</summary>
        private bool Window()
        {
            DateTime today = TestArgs.LocalNow.Date;
            if (today == _windowDay) return false;
            _windowDay = today;
            var month = new DateTime(today.Year, today.Month, 1);
            DateTime from = month.AddMonths(-2).ToUniversalTime(), to = month.AddMonths(14).ToUniversalTime();
            if (from == _from && to == _to) return false;
            _from = from;
            _to = to;
            return true;
        }

        /// <summary>When a calendar is due: its next retry after a failure, else a quarter / half hour after the last read.</summary>
        private DateTime Due(Feed f, DateTime now)
        {
            bool viewing = _viewers.Count > 0;
            DateTime due;
            if (f.Fails > 0) due = f.NextTryUtc;
            else if (f.File == null) due = now;
            else due = f.ReadUtc.AddMinutes(viewing ? ViewMinutes : QuietMinutes);
            DateTime first = _startedUtc.AddSeconds(FirstQuietSeconds); // without a view nothing is fetched right after the start
            return !viewing && due < first ? first : due;
        }

        /// <summary>One timer, set to the moment the next calendar is due. It does not run when nobody needs events.</summary>
        private void Arm()
        {
            if (_timer != null) _timer.Stop();
            if (_disposed || TestArgs.Active || _feeds.Count == 0 || (_viewers.Count == 0 && !_keepFresh)) return;
            DateTime now = TestArgs.UtcNow, next = DateTime.MaxValue;
            foreach (Feed f in _feeds)
            {
                if (f.Address == null || f.Fetching || f.Health == CalendarHealth.Gone) continue;
                DateTime due = Due(f, now);
                if (due < next) next = due;
            }
            if (next == DateTime.MaxValue) return;
            if (_timer == null)
            {
                _timer = new DispatcherTimer(DispatcherPriority.Background, _ui);
                _timer.Tick += (s, e) => OnTimer();
            }
            _timer.Interval = TimeSpan.FromSeconds(Math.Max(1, Math.Min(QuietMinutes * 60, (next - now).TotalSeconds)));
            _timer.Start();
        }

        private void OnTimer()
        {
            _timer.Stop();
            if (_disposed) return;
            DateTime now = TestArgs.UtcNow;
            foreach (Feed f in _feeds.ToArray())
                if (f.Address != null && !f.Fetching && f.Health != CalendarHealth.Gone && Due(f, now) <= now) Fetch(f);
            Arm();
        }

        // ------------------------------------------------------------ fetching and reading (background)

        private void Fetch(Feed f)
        {
            if (_disposed || TestArgs.Active || f.Fetching || string.IsNullOrEmpty(f.Address)) return;
            f.Fetching = true;
            Window();
            string address = f.Address, name = f.Stored.Name ?? "";
            DateTime from = _from, to = _to, extraFrom = _extraFrom, extraTo = _extraTo;
            Task.Run(() =>
            {
                int status = 0;
                bool got = false;
                IcalFile file = null;
                Slice main = null, extra = null;
                try
                {
                    byte[] bytes = Download(address, false, out status);
                    got = bytes != null;
                    if (got)
                    {
                        file = IcalReader.Read(Encoding.UTF8.GetString(bytes), IanaToWindows);
                        if (!file.IsCalendar) file = null;
                        else
                        {
                            main = Build(file, name, from, to);
                            if (extraTo > extraFrom) extra = Build(file, name, extraFrom, extraTo);
                        }
                    }
                }
                catch (Exception) { file = null; } // never the exception's text: it can hold the address
                Post(() =>
                {
                    if (!_feeds.Contains(f)) return;
                    f.Fetching = false;
                    DateTime now = TestArgs.UtcNow;
                    if (file != null)
                    {
                        f.File = file;
                        f.Main = main;
                        f.Extra = extra != null && extraFrom == _extraFrom && extraTo == _extraTo ? extra : null;
                        f.Health = CalendarHealth.Fine;
                        f.Fails = 0;
                        f.ReadUtc = now;
                        if (f.Extra == null && _extraTo > _extraFrom) Rebuild(f);
                    }
                    else if (CalendarAddress.Outcome(status, got) == CalendarAddResult.Refused) f.Health = CalendarHealth.Gone; // no more tries until the view opens again
                    else
                    {
                        f.Fails++;
                        f.Health = CalendarHealth.Stale;
                        f.NextTryUtc = now.AddMinutes(CalendarAddress.RetryMinutes(f.Fails));
                    }
                    Arm();
                    RaiseChanged();
                });
            });
        }

        /// <summary>Works the kept stretches out again from the file in memory (the month moved on, or a view asked for another one).</summary>
        private void Rebuild(Feed f)
        {
            IcalFile file = f.File;
            if (file == null || _disposed) return;
            string name = f.Stored.Name ?? "";
            DateTime from = _from, to = _to, extraFrom = _extraFrom, extraTo = _extraTo;
            Task.Run(() =>
            {
                Slice main = null, extra = null;
                try
                {
                    main = Build(file, name, from, to);
                    if (extraTo > extraFrom) extra = Build(file, name, extraFrom, extraTo);
                }
                catch (Exception) { return; }
                Post(() =>
                {
                    if (!_feeds.Contains(f) || f.File != file) return;
                    f.Main = main;
                    if (extraFrom == _extraFrom && extraTo == _extraTo) f.Extra = extra;
                    RaiseChanged();
                });
            });
        }

        private static Slice Build(IcalFile file, string name, DateTime fromUtc, DateTime toUtc)
        {
            TimeZoneInfo local = TimeZoneInfo.Local;
            List<CalendarEvent> list = CalendarExpander.Expand(file, name, fromUtc, toUtc, local);
            var s = new Slice { From = fromUtc, To = toUtc, Events = list.ToArray(), Start = new long[list.Count], End = new long[list.Count] };
            for (int i = 0; i < s.Events.Length; i++)
            {
                DateTime a, b;
                CalendarSpan.Utc(s.Events[i], local, out a, out b);
                s.Start[i] = a.Ticks;
                s.End[i] = b.Ticks;
            }
            return s;
        }

        /// <summary>
        /// The one request this service makes: a plain GET of the calendar's address. A test run never uses the
        /// network: connecting "fetches" the file named by --calendar-add (no such switch: no answer), after
        /// --calendar-delay=MS when a slow server is wanted.
        /// </summary>
        private static byte[] Download(string address, bool connecting, out int status)
        {
            status = 0;
            if (!TestArgs.Active) return Http.GetBytes(address, TimeoutMs, MaxBytes, out status);
            string path = connecting ? TestArgs.Get("calendar-add") : null;
            int wait;
            if (int.TryParse(TestArgs.Get("calendar-delay") ?? "", out wait)) System.Threading.Thread.Sleep(Math.Max(0, Math.Min(wait, 10000))); // a slow server
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            status = 200;
            return new FileInfo(path).Length > MaxBytes ? null : File.ReadAllBytes(path);
        }

        // ------------------------------------------------------------ the secret address

        /// <summary>The address, protected by Windows for this user on this PC (Base64). Null when that fails.</summary>
        private static string Protect(string address)
        {
            try { return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(address), Entropy, DataProtectionScope.CurrentUser)); }
            catch (Exception) { return null; }
        }

        /// <summary>Null when the value was stored on another PC or by another user (or is damaged).</summary>
        private static string Unprotect(string secret)
        {
            if (string.IsNullOrEmpty(secret)) return null;
            try { return CalendarAddress.Clean(Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(secret), Entropy, DataProtectionScope.CurrentUser))); }
            catch (Exception) { return null; }
        }

        // ------------------------------------------------------------ zone names

        // Windows' own table of zone names (icu.dll, Windows 10 1903 and later):
        // int32_t ucal_getWindowsTimeZoneID(const UChar* id, int32_t len, UChar* winid, int32_t winidCapacity, UErrorCode* status)
        [DllImport("icu.dll", CharSet = CharSet.Unicode, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ucal_getWindowsTimeZoneID(string id, int len, [Out] char[] winid, int winidCapacity, ref int status);

        private static volatile bool _noIcu;

        /// <summary>"Europe/Vaduz" -> "W. Europe Standard Time". Null when Windows does not know, or cannot be asked.</summary>
        private static string IanaToWindows(string iana)
        {
            if (_noIcu || string.IsNullOrEmpty(iana) || iana.Length > 100) return null;
            try
            {
                var buffer = new char[128];
                int status = 0;
                int n = ucal_getWindowsTimeZoneID(iana, iana.Length, buffer, buffer.Length, ref status);
                return status > 0 || n <= 0 || n > buffer.Length ? null : new string(buffer, 0, n);
            }
            catch (DllNotFoundException) { _noIcu = true; }
            catch (EntryPointNotFoundException) { _noIcu = true; }
            catch (Exception) { _noIcu = true; }
            return null;
        }

        // ------------------------------------------------------------ test runs

        /// <summary>
        /// --calendar-file=PATH[;PATH2] loads files as if they were connected calendars; --calendar-state=
        /// loading | failed | gone | locked puts the last calendar (or, without a file, a calendar that has no
        /// events yet) into that state.
        /// </summary>
        private void LoadTestCalendars()
        {
            Window();
            DateTime now = TestArgs.UtcNow;
            var taken = new List<string>();
            foreach (string path in (TestArgs.Get("calendar-file") ?? "").Split(';'))
            {
                if (path.Trim().Length == 0 || _feeds.Count >= CalendarAddress.MaxCalendars) continue;
                try
                {
                    IcalFile file = IcalReader.Read(File.ReadAllText(path.Trim(), Encoding.UTF8), IanaToWindows);
                    string name = CalendarWords.PickName(file.Name, "Calendar", taken);
                    taken.Add(name);
                    _feeds.Add(new Feed { Stored = new CalendarFeed { Name = name, Secret = "" }, Address = "", File = file, Main = Build(file, name, _from, _to), Health = CalendarHealth.Fine, ReadUtc = now.AddMinutes(-5) });
                }
                catch (Exception) { Log("calendar-file: could not be read"); }
            }
            string state = TestArgs.Get("calendar-state");
            if (string.IsNullOrEmpty(state)) return;
            if (_feeds.Count == 0) _feeds.Add(new Feed { Stored = new CalendarFeed { Name = "School", Secret = "" }, Address = "" });
            Feed f = _feeds[_feeds.Count - 1];
            if (state == "loading") f.Fetching = true;
            else if (state == "failed") { f.Health = CalendarHealth.Stale; f.Fails = 1; f.ReadUtc = now.AddMinutes(-85); }
            else if (state == "gone") f.Health = CalendarHealth.Gone;
            else if (state == "locked") { f.Health = CalendarHealth.Locked; f.Address = null; f.File = null; f.Main = null; }
        }
    }
}
