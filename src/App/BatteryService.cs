using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using ForestFocus.Core;
using Windows.Devices.Enumeration;

namespace ForestFocus.App
{
    /// <summary>
    /// The battery of wireless devices: a Corsair VOID wireless headset and the devices of a Logitech Unifying
    /// receiver (asked directly, with the few documented read-only messages that SendGate allows), Bluetooth devices
    /// whose level Windows knows, and Xbox controllers. All device work happens on one background thread that sleeps
    /// until something is due; with "Show battery levels" off nothing runs and no device is open. In a test run no
    /// device is touched at all: only the invented devices of --battery-demo are shown.
    /// </summary>
    internal sealed class BatteryService : IDisposable
    {
        /// <summary>The list or a level changed. Always raised on the UI thread.</summary>
        public event Action Changed;

        /// <summary>A device just dropped to the "low" level (once per drop, not again until it was charged). UI thread.</summary>
        public event Action<BatteryDevice> Low;

        private static readonly TimeSpan ScanEvery = TimeSpan.FromMinutes(5), ScanViewed = TimeSpan.FromSeconds(60);   // plugged / unplugged receivers
        private static readonly TimeSpan SlowEvery = TimeSpan.FromMinutes(5), SlowViewed = TimeSpan.FromSeconds(60);   // Bluetooth and controllers
        private static readonly TimeSpan VoidListenFirst = TimeSpan.FromSeconds(3), VoidAnswerWithin = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan VoidStale = TimeSpan.FromMinutes(10), VoidStaleViewed = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan LogiEvery = TimeSpan.FromMinutes(10), LogiStaleViewed = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan AskFloor = TimeSpan.FromSeconds(30); // never two questions to one device closer than this
        private const int ReceiverAnswerMs = 500, DeviceAnswerMs = 1500;

        // Windows' own Bluetooth battery percent (the one its Settings page shows), on devices of the Bluetooth class
        private const string BluetoothLevel = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
        private const string BluetoothDevices = "System.Devices.ClassGuid:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\"";

        private sealed class Headset
        {
            public string Path;
            public HidChannel Channel;
            public BatteryDevice Device;
            public DateTime FoundUtc, AskedUtc;
            public long ReportTicks;   // when the last status report came (written by the reading thread)
            public byte[] Last;        // that report (reading thread only)
            public bool Asked, Silent, Shown;
        }

        private sealed class Slot
        {
            public int Number;
            public BatteryDevice Device;
            public int Protocol, Feature, Index, Register;
            public DateTime RoundUtc, AnswerUtc;
            public bool Dead;
        }

        private sealed class Receiver
        {
            public string Key;
            public HidChannel Short, Long;
            public readonly HidppFeatures Features = new HidppFeatures();
            public readonly List<Slot> Slots = new List<Slot>();
            public bool Failed, Unplugged;
        }

        private struct Incoming
        {
            public Headset Headset;
            public Receiver Receiver;
            public HidChannel Gone;
            public byte[] Data;
        }

        private readonly Dispatcher _ui;
        private readonly Func<AppSettings> _settings;
        private readonly object _gate = new object();
        private List<BatteryDevice> _shown = new List<BatteryDevice>();
        private readonly ConcurrentDictionary<string, long> _fresh = new ConcurrentDictionary<string, long>();
        private readonly HashSet<object> _views = new HashSet<object>();
        private volatile bool _viewed, _stop, _poked;
        private int _viewOpened;
        private Thread _thread;
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly ConcurrentQueue<Incoming> _inbox = new ConcurrentQueue<Incoming>();

        // everything below belongs to the background thread
        private readonly List<Headset> _headsets = new List<Headset>();
        private readonly List<Receiver> _receivers = new List<Receiver>();
        private readonly Dictionary<string, HidTarget> _described = new Dictionary<string, HidTarget>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _given = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // not answering as documented: left alone for this run
        private readonly List<BatteryDevice> _slow = new List<BatteryDevice>();
        private readonly LowMemory _low = new LowMemory();
        private DateTime _scanUtc, _slowUtc;
        private bool _rescan, _noPads, _noBluetooth;
        private string _signature = "";

        public BatteryService(Dispatcher ui, Func<AppSettings> settings)
        {
            _ui = ui;
            _settings = settings;
        }

        /// <summary>The latest reading (a copy). Empty when nothing wireless reports a battery.</summary>
        public List<BatteryDevice> Devices()
        {
            var list = new List<BatteryDevice>();
            lock (_gate)
            {
                foreach (BatteryDevice d in _shown)
                {
                    BatteryDevice c = d.Copy();
                    long ticks;
                    if (c.Connected && !c.Reading && _fresh.TryGetValue(c.Id, out ticks)) c.ReadUtc = new DateTime(ticks, DateTimeKind.Utc);
                    list.Add(c);
                }
            }
            return list;
        }

        public void Start()
        {
            if (TestArgs.Active)
            {
                // a test run never opens a device: it shows what the switch invents, or nothing
                List<BatteryDevice> demo = BatteryDemo.Parse(TestArgs.Get("battery-demo"), TestArgs.UtcNow);
                if (demo == null || demo.Count == 0) return;
                lock (_gate) _shown = demo;
                _ui.BeginInvoke(new Action(RaiseChanged));
                return;
            }
            if (_thread != null) return;
            _thread = new Thread(Work) { IsBackground = true, Name = "Forest Focus battery", Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }

        /// <summary>The battery icon that fits a device's level (a line icon from the app's icon font).</summary>
        public static string GlyphFor(BatteryDevice d) { return BatteryText.Glyph(d); }

        /// <summary>A view that shows the batteries came on screen / left it (one call per island).</summary>
        public void Viewing(object view, bool on)
        {
            if (view == null) return;
            bool added = on ? _views.Add(view) : false;
            if (!on) _views.Remove(view);
            _viewed = _views.Count > 0;
            if (added) { Interlocked.Exchange(ref _viewOpened, 1); _poked = true; _wake.Set(); }
        }

        /// <summary>"Show battery levels" was switched: start or stop at once.</summary>
        public void SettingsChanged() { _poked = true; _wake.Set(); }

        private void RaiseChanged() { Action h = Changed; if (h != null) h(); }

        private void RaiseLow(BatteryDevice d) { Action<BatteryDevice> h = Low; if (h != null) h(d); }

        public void Dispose()
        {
            Changed = null;
            Low = null;
            _stop = true;
            _wake.Set();
            // the thread closes every device on its way out; it is a background thread, so a device that is slow to
            // answer cannot hold up the exit
            try { if (_thread != null) _thread.Join(300); } catch (Exception) { }
        }

        // ------------------------------------------------------------ the background thread

        private void Work()
        {
            try
            {
                while (!_stop)
                {
                    TimeSpan wait;
                    _poked = false;
                    try { wait = Step(); }
                    catch (Exception) { wait = TimeSpan.FromMinutes(1); }
                    if (_stop) break;
                    if (_poked) continue; // the switch or a view changed while an answer was waited for: look again now
                    if (wait == Timeout.InfiniteTimeSpan) _wake.WaitOne(); else _wake.WaitOne(wait);
                }
            }
            finally { CloseAll(); }
        }

        /// <summary>Does what is due and says how long to sleep.</summary>
        private TimeSpan Step()
        {
            AppSettings st = _settings();
            if (st == null || !st.BatteryWatch)
            {
                CloseAll();
                _slow.Clear();
                _scanUtc = _slowUtc = DateTime.MinValue;
                Publish(st);
                return Timeout.InfiniteTimeSpan;
            }
            DateTime now = DateTime.UtcNow;
            bool viewed = _viewed, opened = Interlocked.Exchange(ref _viewOpened, 0) == 1;
            Drain(now);
            if (_rescan || now - _scanUtc >= (viewed ? ScanViewed : ScanEvery)) Scan(now);
            foreach (Headset h in _headsets) HeadsetDue(h, now, opened);
            foreach (Receiver r in _receivers.ToArray())
            {
                foreach (Slot s in r.Slots)
                {
                    if (s.Dead || r.Failed || now - s.RoundUtc < AskFloor) continue;
                    if (now - s.RoundUtc >= LogiEvery || (opened && now - s.AnswerUtc >= LogiStaleViewed)) Round(r, s);
                }
                if (r.Failed && !r.Unplugged) GiveUp(r);
            }
            if (now - _slowUtc >= (viewed ? SlowViewed : SlowEvery)) { _slowUtc = now; ReadSlow(now); }
            Publish(st);
            return NextWait(DateTime.UtcNow, viewed);
        }

        private TimeSpan NextWait(DateTime now, bool viewed)
        {
            DateTime due = _scanUtc + (viewed ? ScanViewed : ScanEvery);
            DateTime slow = _slowUtc + (viewed ? SlowViewed : SlowEvery);
            if (slow < due) due = slow;
            foreach (Headset h in _headsets)
            {
                if (h.Silent) continue;
                DateTime last = Last(h), t;
                if (h.Asked && last < h.AskedUtc) t = h.AskedUtc + VoidAnswerWithin;
                else if (last == DateTime.MinValue) t = h.FoundUtc + VoidListenFirst;
                else t = (last > h.AskedUtc ? last : h.AskedUtc) + VoidStale;
                if (t < due) due = t;
            }
            foreach (Receiver r in _receivers)
                foreach (Slot s in r.Slots)
                    if (!s.Dead && s.RoundUtc + LogiEvery < due) due = s.RoundUtc + LogiEvery;
            TimeSpan wait = due - now;
            if (wait < TimeSpan.FromSeconds(1)) wait = TimeSpan.FromSeconds(1);
            return wait;
        }

        private void Drain(DateTime now)
        {
            Incoming m;
            while (_inbox.TryDequeue(out m)) Handle(m, now);
        }

        private void Handle(Incoming m, DateTime now)
        {
            if (m.Gone != null) { Unplugged(m.Gone); return; }
            if (m.Headset != null) HeadsetReport(m.Headset, m.Data, now);
            else if (m.Receiver != null) ReceiverReport(m.Receiver, m.Data, now);
        }

        /// <summary>A read ended: the device was unplugged (or the PC slept). Close it and look again at once.</summary>
        private void Unplugged(HidChannel gone)
        {
            for (int i = _headsets.Count - 1; i >= 0; i--)
                if (_headsets[i].Channel == gone) { gone.Dispose(); _headsets.RemoveAt(i); }
            for (int i = _receivers.Count - 1; i >= 0; i--)
                if (_receivers[i].Short == gone || _receivers[i].Long == gone) { _receivers[i].Unplugged = true; Close(_receivers[i]); _receivers.RemoveAt(i); }
            _rescan = true;
        }

        private static void Close(Receiver r)
        {
            if (r.Short != null) r.Short.Dispose();
            if (r.Long != null) r.Long.Dispose();
        }

        private void CloseAll()
        {
            foreach (Headset h in _headsets) h.Channel.Dispose();
            foreach (Receiver r in _receivers) Close(r);
            _headsets.Clear();
            _receivers.Clear();
            Incoming m;
            while (_inbox.TryDequeue(out m)) { }
        }

        /// <summary>A receiver did not answer as documented: it is left alone for the rest of this run and nothing is shown for it.</summary>
        private void GiveUp(Receiver r)
        {
            Close(r);
            _receivers.Remove(r);
            _given.Add(r.Key);
        }

        // ------------------------------------------------------------ finding devices

        /// <summary>"vid_046d&amp;pid_c52b&amp;mi_02 + 8&amp;144fc490&amp;0": the same for all collections of one interface of one receiver.</summary>
        private static string KeyOf(string path)
        {
            string[] parts = path.Split('#');
            if (parts.Length < 3) return path.ToLowerInvariant();
            string head = parts[1], inst = parts[2];
            int col = head.IndexOf("&col", StringComparison.OrdinalIgnoreCase), last = inst.LastIndexOf('&');
            return ((col < 0 ? head : head.Substring(0, col)) + "#" + (last < 0 ? inst : inst.Substring(0, last))).ToLowerInvariant();
        }

        private void Scan(DateTime now)
        {
            _scanUtc = now;
            _rescan = false;
            List<string> paths = Hid.Paths();
            if (paths == null) return; // Windows could not tell this time: everything stays as it is until the next look
            var present = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
            for (int i = _headsets.Count - 1; i >= 0; i--)
                if (!present.Contains(_headsets[i].Path)) { _headsets[i].Channel.Dispose(); _headsets.RemoveAt(i); }
            for (int i = _receivers.Count - 1; i >= 0; i--)
                if (!present.Contains(_receivers[i].Short.Path) || !present.Contains(_receivers[i].Long.Path)) { Close(_receivers[i]); _receivers.RemoveAt(i); }
            foreach (string gone in new List<string>(_described.Keys)) if (!present.Contains(gone)) _described.Remove(gone);

            var shortOf = new Dictionary<string, string>();
            var longOf = new Dictionary<string, string>();
            foreach (string path in paths)
            {
                int vendor, product;
                if (!Hid.IdsOf(path, out vendor, out product)) continue;
                bool corsair = CorsairVoid.IsReceiver(vendor, product), logitech = Hidpp.IsReceiver(vendor, product);
                if (!corsair && !logitech) continue; // every other device is never even looked at
                if (path.EndsWith("\\kbd", StringComparison.OrdinalIgnoreCase)) continue; // a keyboard: not ours
                if (logitech && !Hidpp.IsHidppPath(path)) continue; // the receiver's keyboard and mouse interfaces: never opened
                HidTarget t;
                if (!_described.TryGetValue(path, out t)) { t = Hid.Describe(path); _described[path] = t; }
                if (t == null) continue;
                string key = KeyOf(path);
                if (_given.Contains(key)) continue;
                if (corsair && CorsairVoid.IsStatusCollection(t)) OpenHeadset(path, key, t, now);
                else if (logitech && Hidpp.IsShortCollection(t)) shortOf[key] = path;
                else if (logitech && Hidpp.IsLongCollection(t)) longOf[key] = path;
            }
            foreach (KeyValuePair<string, string> kv in shortOf)
            {
                string longPath;
                if (longOf.TryGetValue(kv.Key, out longPath)) OpenReceiver(kv.Key, kv.Value, longPath);
            }
        }

        private void OpenHeadset(string path, string key, HidTarget t, DateTime now)
        {
            foreach (Headset known in _headsets) if (string.Equals(known.Path, path, StringComparison.OrdinalIgnoreCase)) return;
            int error;
            HidChannel ch = Hid.Open(path, t, true, out error) ?? Hid.Open(path, t, false, out error); // listening alone is enough while another program asks
            if (ch == null) { _given.Add(key); return; }
            var h = new Headset { Path = path, Channel = ch, FoundUtc = now };
            h.Device = new BatteryDevice { Id = "void:" + key, Name = CorsairVoid.NameOf(t.Product) ?? "", Kind = "Headset", Reading = true };
            ch.Report = (c, data) => OnHeadsetReport(h, data);
            ch.Gone = OnGone;
            _headsets.Add(h);
            ch.Listen();
        }

        private void OpenReceiver(string key, string shortPath, string longPath)
        {
            foreach (Receiver known in _receivers) if (known.Key == key) return;
            int error;
            HidChannel sh = Hid.Open(shortPath, _described[shortPath], true, out error);
            HidChannel lg = sh == null ? null : Hid.Open(longPath, _described[longPath], false, out error);
            if (sh == null || lg == null) { if (sh != null) sh.Dispose(); _given.Add(key); return; }
            var r = new Receiver { Key = key, Short = sh, Long = lg };
            sh.Report = (c, data) => OnReceiverReport(r, data);
            lg.Report = (c, data) => OnReceiverReport(r, data);
            sh.Gone = OnGone;
            lg.Gone = OnGone;
            _receivers.Add(r);
            sh.Listen();
            lg.Listen();
            SetUp(r);
            if (r.Failed && !r.Unplugged) GiveUp(r);
        }

        // reading threads: hand the report to the background thread

        private void OnGone(HidChannel ch)
        {
            _inbox.Enqueue(new Incoming { Gone = ch });
            _wake.Set();
        }

        private void OnReceiverReport(Receiver r, byte[] data)
        {
            _inbox.Enqueue(new Incoming { Receiver = r, Data = data });
            _wake.Set();
        }

        private void OnHeadsetReport(Headset h, byte[] data)
        {
            if (data.Length < CorsairVoid.StatusReportSize || data[0] != CorsairVoid.StatusReportId) return; // e.g. the firmware report another program asked for
            long ticks = DateTime.UtcNow.Ticks;
            Interlocked.Exchange(ref h.ReportTicks, ticks);
            _fresh[h.Device.Id] = ticks;
            byte[] last = h.Last;
            bool same = last != null && last.Length == data.Length;
            for (int i = 0; same && i < data.Length; i++) same = last[i] == data[i];
            if (same) return; // another program asks every second: an unchanged report wakes nobody
            h.Last = data;
            _inbox.Enqueue(new Incoming { Headset = h, Data = data });
            _wake.Set();
        }

        // ------------------------------------------------------------ Corsair headset

        private static DateTime Last(Headset h)
        {
            long ticks = Interlocked.Read(ref h.ReportTicks);
            return ticks == 0 ? DateTime.MinValue : new DateTime(ticks, DateTimeKind.Utc);
        }

        private static void HeadsetReport(Headset h, byte[] data, DateTime now)
        {
            BatteryReading r;
            if (!CorsairVoid.Decode(data, data.Length, out r)) return;
            BatteryDevice d = h.Device;
            h.Shown = true;
            d.Reading = false;
            if (r.Connected)
            {
                d.Connected = true;
                d.Charging = r.Charging;
                d.Percent = r.Percent;
                d.ReadUtc = now;
            }
            else
            {
                if (d.Connected && d.Percent >= 0) d.ReadUtc = now; // the level it had when it was switched off
                d.Connected = false;
                d.Charging = false;
            }
        }

        /// <summary>
        /// Listening comes first. The one status request goes out only when nothing came by itself: 3 s after the
        /// receiver was found, when a PC view opens and the last report is older than a minute, and otherwise at most
        /// every 10 minutes. A request that is not answered within 2 s was the last one of this run.
        /// </summary>
        private static void HeadsetDue(Headset h, DateTime now, bool opened)
        {
            if (h.Silent) return;
            DateTime last = Last(h);
            if (h.Asked && last < h.AskedUtc)
            {
                if (now - h.AskedUtc >= VoidAnswerWithin) { h.Silent = true; h.Shown = false; }
                return;
            }
            bool want = last == DateTime.MinValue ? now - h.FoundUtc >= VoidListenFirst
                : now - last >= VoidStale || (opened && now - last >= VoidStaleViewed);
            if (!want || (h.Asked && now - h.AskedUtc < AskFloor)) return;
            string refused;
            h.Asked = true;
            h.AskedUtc = now;
            if (!Hid.Send(h.Channel, CorsairVoid.StatusRequest(h.Channel.Target.OutputLength), null, out refused)) { h.Silent = true; h.Shown = false; }
        }

        // ------------------------------------------------------------ Logitech Unifying receiver

        /// <summary>
        /// Sends one question and waits for its answer. Whatever else arrives meanwhile is handled as usual. "None" =
        /// no answer in time (or the question could not be sent, which also marks the receiver as failed).
        /// </summary>
        private HidppAnswer Ask(Receiver r, byte[] question, int waitMs)
        {
            var none = new HidppAnswer { Kind = HidppAnswerKind.None };
            string refused;
            if (r.Failed || r.Unplugged || _stop) return none;
            if (!Hid.Send(r.Short, question, r.Features, out refused)) { r.Failed = true; return none; }
            Stopwatch clock = Stopwatch.StartNew();
            for (;;)
            {
                Incoming m;
                while (_inbox.TryDequeue(out m))
                {
                    if (m.Receiver == r && m.Data != null)
                    {
                        HidppAnswer a = Hidpp.Match(question, m.Data, m.Data.Length);
                        if (a.Kind != HidppAnswerKind.None) return a;
                    }
                    Handle(m, DateTime.UtcNow);
                }
                long left = waitMs - clock.ElapsedMilliseconds;
                if (left <= 0 || _stop || r.Failed || r.Unplugged) return none;
                _wake.WaitOne((int)left);
            }
        }

        /// <summary>Asks the receiver itself what is paired (it answers from its own memory; nothing goes over the air).</summary>
        private void SetUp(Receiver r)
        {
            HidppAnswer a = Ask(r, Hidpp.AskConnection(), ReceiverAnswerMs);
            int count = a.Kind == HidppAnswerKind.Data ? Hidpp.ConnectionCount(a.Data) : -1;
            if (count < 0 || count > Hidpp.MaxDevice) { r.Failed = true; return; }
            for (int n = 1; n <= Hidpp.MaxDevice && r.Slots.Count < count; n++)
            {
                a = Ask(r, Hidpp.AskPairing(n), ReceiverAnswerMs);
                if (a.Kind == HidppAnswerKind.Error) break; // an empty slot: the paired ones come first
                int wireless;
                string kind;
                if (a.Kind != HidppAnswerKind.Data || !Hidpp.Pairing(a.Data, out wireless, out kind)) { r.Failed = true; return; }
                a = Ask(r, Hidpp.AskName(n), ReceiverAnswerMs);
                if (a.Kind != HidppAnswerKind.Data) { r.Failed = true; return; }
                string name = Hidpp.DeviceName(a.Data);
                var s = new Slot { Number = n };
                s.Device = new BatteryDevice
                {
                    Id = "unifying:" + r.Key + ":" + n + ":" + wireless.ToString("X4"),
                    Name = name.Length == 0 ? "Logitech " + kind.ToLowerInvariant() : name,
                    Kind = kind,
                    Reading = true
                };
                r.Slots.Add(s);
            }
        }

        private static void Asleep(Slot s)
        {
            s.Device.Reading = false;
            s.Device.Connected = false;
            s.Device.Charging = false;
        }

        private void Apply(Slot s, BatteryReading b, DateTime now)
        {
            BatteryDevice d = s.Device;
            d.Reading = false;
            d.Connected = true;
            d.Charging = b.Charging;
            d.Percent = b.Percent;
            d.Level = b.Percent >= 0 ? "" : (b.Level ?? "");
            d.ReadUtc = now;
            s.AnswerUtc = now;
            _fresh[d.Id] = now.Ticks;
        }

        /// <summary>No answer or "asleep" = it sleeps (true); any other error is not what the documentation says: the slot is left alone.</summary>
        private static bool Sleeps(Slot s, HidppAnswer a)
        {
            if (a.Kind == HidppAnswerKind.Data) return false;
            if (a.Kind == HidppAnswerKind.Error && !Hidpp.MeansAsleep(a)) s.Dead = true;
            else Asleep(s);
            return true;
        }

        /// <summary>
        /// One round of questions to a paired device, without any retry: which protocol (once), where its battery
        /// feature is (once), how full it is. A device that sleeps is answered for by the receiver with an error, and
        /// the round ends there.
        /// </summary>
        private void Round(Receiver r, Slot s)
        {
            int n = s.Number;
            s.RoundUtc = DateTime.UtcNow;
            HidppAnswer a;
            if (s.Protocol == 0)
            {
                a = Ask(r, Hidpp.AskProtocol(n), DeviceAnswerMs);
                if (Hidpp.MeansOldProtocol(a)) s.Protocol = 1;
                else if (Sleeps(s, a)) return;
                else if (Hidpp.ProtocolMajor(a.Data) >= 2) s.Protocol = 2;
                else { s.Dead = true; return; }
            }
            BatteryReading b;
            if (s.Protocol == 1)
            {
                int[] registers = s.Register != 0 ? new[] { s.Register } : new[] { Hidpp.RegBatteryCharge, Hidpp.RegBatteryStatus };
                foreach (int register in registers)
                {
                    a = Ask(r, Hidpp.AskOldBattery(n, register), DeviceAnswerMs);
                    if (a.Kind == HidppAnswerKind.Error && !Hidpp.MeansAsleep(a) && s.Register == 0) continue; // it does not have this register
                    if (Sleeps(s, a)) return;
                    if (!Hidpp.DecodeRegister(register, a.Data, out b)) { s.Dead = true; return; }
                    s.Register = register;
                    Apply(s, b, DateTime.UtcNow);
                    return;
                }
                s.Dead = true; // no battery register
                return;
            }
            if (s.Index == 0)
            {
                foreach (int feature in new[] { Hidpp.FeatUnified, Hidpp.FeatBattery })
                {
                    a = Ask(r, Hidpp.AskFeature(n, feature), DeviceAnswerMs);
                    if (Sleeps(s, a)) return;
                    int index = Hidpp.FeatureIndex(a.Data);
                    if (index == 0) continue;
                    s.Feature = feature;
                    s.Index = index;
                    r.Features.Learn(n, index, feature);
                    break;
                }
                if (s.Index == 0) { s.Dead = true; return; } // a device without a battery feature we read
            }
            a = Ask(r, Hidpp.AskBattery(n, s.Index, s.Feature), DeviceAnswerMs);
            if (Sleeps(s, a)) return;
            bool ok = s.Feature == Hidpp.FeatBattery ? Hidpp.DecodeBattery(a.Data, out b) : Hidpp.DecodeUnified(a.Data, out b);
            if (!ok) { s.Dead = true; return; }
            Apply(s, b, DateTime.UtcNow);
        }

        /// <summary>What a receiver sent by itself: a device woke up or went away, or a device told its battery.</summary>
        private void ReceiverReport(Receiver r, byte[] data, DateTime now)
        {
            if (data == null || data.Length < Hidpp.ShortLength) return;
            Slot s = null;
            foreach (Slot x in r.Slots) if (x.Number == data[1]) s = x;
            if (s == null || s.Dead) return;
            bool up;
            if (Hidpp.ConnectionEvent(data, data.Length, out up) != 0)
            {
                if (!up) { Asleep(s); return; }
                // awake again: the level it told before counts again, and it is asked once if that level is old
                if (!s.Device.Reading && (s.Device.Percent >= 0 || s.Device.Level.Length > 0)) s.Device.Connected = true;
                if (now - s.AnswerUtc >= LogiEvery && now - s.RoundUtc >= AskFloor) s.RoundUtc = DateTime.MinValue;
                return;
            }
            if (data[0] == Hidpp.ShortId && s.Protocol != 1) return; // the short battery messages belong to HID++ 1.0 devices
            BatteryReading b;
            if (Hidpp.BatteryEvent(data, data.Length, r.Features, out b) != 0) Apply(s, b, now);
        }

        // ------------------------------------------------------------ Bluetooth and controllers (what Windows knows)

        private void ReadSlow(DateTime now)
        {
            _slow.Clear();
            if (!_noPads)
            {
                try
                {
                    for (int i = 0; i < Pad.Slots; i++)
                    {
                        string level = BatteryText.PadLevel(Pad.Battery(i));
                        if (level == null) continue;
                        _slow.Add(new BatteryDevice { Id = "pad:" + i, Kind = "Controller", Name = i == 0 ? "Xbox controller" : "Xbox controller " + (i + 1), Level = level, ReadUtc = now });
                    }
                }
                catch (Exception) { _noPads = true; }
            }
            if (!_noBluetooth)
            {
                try { ReadBluetooth(now); }
                catch (Exception) { _noBluetooth = true; }
            }
        }

        private void ReadBluetooth(DateTime now)
        {
            Task<DeviceInformationCollection> find = Rt.AsTask(DeviceInformation.FindAllAsync(BluetoothDevices, new[] { BluetoothLevel }, DeviceInformationKind.Device));
            if (!find.Wait(8000)) { _noBluetooth = true; return; }
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DeviceInformation di in find.Result)
            {
                object value;
                if (di == null || di.Properties == null || !di.Properties.TryGetValue(BluetoothLevel, out value) || value == null) continue;
                int percent = Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
                string name = (di.Name ?? "").Trim();
                if (percent < 0 || percent > 100 || !names.Add(name)) continue; // one device can show up as several entries
                _slow.Add(new BatteryDevice { Id = "bt:" + name, Kind = "Other", Name = name, Percent = percent, ReadUtc = now });
            }
        }

        // ------------------------------------------------------------ telling the app

        private void Publish(AppSettings st)
        {
            var list = new List<BatteryDevice>();
            foreach (Headset h in _headsets) if (h.Shown || (h.Device.Reading && !h.Silent)) list.Add(h.Device.Copy());
            foreach (Receiver r in _receivers) foreach (Slot s in r.Slots) if (!s.Dead) list.Add(s.Device.Copy());
            foreach (BatteryDevice d in _slow) list.Add(d.Copy());

            int limit = st == null ? 15 : st.BatteryLowPercent;
            var sb = new StringBuilder();
            var low = new List<BatteryDevice>();
            foreach (BatteryDevice d in list)
            {
                sb.Append(d.Id).Append('|').Append(d.Name).Append('|').Append(d.Percent).Append('|').Append(d.Level).Append('|')
                  .Append(d.Charging ? 'c' : '-').Append(d.Connected ? 'o' : '-').Append(d.Reading ? 'r' : '-').Append('\n');
                if (_low.Update(d, limit)) low.Add(d.Copy());
            }
            string signature = sb.ToString();
            if (signature == _signature && low.Count == 0) return;
            if (signature != _signature)
            {
                // a device that is gone starts fresh when it comes back
                foreach (string line in _signature.Split('\n'))
                {
                    string id = line.Split('|')[0];
                    if (id.Length > 0 && signature.IndexOf(id + "|", StringComparison.Ordinal) < 0) { _low.Forget(id); long t; _fresh.TryRemove(id, out t); }
                }
            }
            _signature = signature;
            lock (_gate) _shown = list;
            if (_stop) return;
            _ui.BeginInvoke(new Action(() =>
            {
                if (_stop) return;
                RaiseChanged();
                foreach (BatteryDevice d in low) RaiseLow(d);
            }));
        }
    }
}
