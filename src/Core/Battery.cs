using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ForestFocus.Core
{
    /// <summary>A wireless device and what is known about its battery.</summary>
    public sealed class BatteryDevice
    {
        public string Id = "";       // stable while the device stays plugged in / paired
        public string Name = "";     // "Corsair Void Elite"
        public string Kind = "";     // Headset | Mouse | Keyboard | Controller | Earbuds | Other
        public int Percent = -1;     // 0..100, -1 = not known (asleep, switched off, or the device does not say)
        public bool Charging;
        public bool Connected = true;
        public string Level = "";    // Full | Medium | Low | Empty for a device that tells a word, not a percent (then Percent stays -1)
        public bool Reading;         // found, but its first answer is not in yet
        public DateTime ReadUtc;     // when the level was last told by the device (DateTime.MinValue = never)

        public BatteryDevice Copy() { return (BatteryDevice)MemberwiseClone(); }
    }

    /// <summary>The words and decisions about batteries that need no window.</summary>
    public static class BatteryText
    {
        public static readonly string[] Kinds = { "Headset", "Mouse", "Keyboard", "Controller", "Earbuds", "Other" };
        public static readonly string[] Levels = { "Full", "Medium", "Low", "Empty" };

        /// <summary>True for a device that tells its level as a word (a controller).</summary>
        public static bool HasWord(BatteryDevice d) { return d != null && d.Percent < 0 && !string.IsNullOrEmpty(d.Level); }

        public static bool IsLow(BatteryDevice d, int lowPercent)
        {
            if (d == null || !d.Connected || d.Charging) return false;
            if (d.Percent >= 0) return d.Percent <= lowPercent;
            return d.Level == "Low" || d.Level == "Empty";
        }

        /// <summary>"Headset", "Mouse", ... or "" when the kind is not one we have a plain word for.</summary>
        public static string KindWord(BatteryDevice d)
        {
            string k = d == null ? "" : (d.Kind ?? "");
            return k == "Headset" || k == "Mouse" || k == "Keyboard" || k == "Controller" || k == "Earbuds" ? k : "";
        }

        /// <summary>The title of the small card that shows when a device gets low: short, so it never wraps.</summary>
        public static string LowTitle(BatteryDevice d)
        {
            string k = KindWord(d);
            return k.Length == 0 ? "Battery is low" : k + " battery is low";
        }

        /// <summary>The line under it: which device, and how much is left. A device that tells only a word: just its name.</summary>
        public static string LowLine(BatteryDevice d)
        {
            string name = ShortName(d.Name, 26);
            if (d.Percent < 0) return name.Length == 0 ? "Charge it soon" : name;
            string left = d.Percent + "% left";
            return name.Length == 0 ? left : name + " · " + left;
        }

        /// <summary>A few words for the card that sums up several notes: "Mouse 12%", "Controller low".</summary>
        public static string LowShort(BatteryDevice d)
        {
            string k = KindWord(d);
            return (k.Length == 0 ? "Battery" : k) + (d.Percent < 0 ? " low" : " " + d.Percent + "%");
        }

        /// <summary>A name cut to <paramref name="max"/> letters plus "…", so one long name cannot wrap a card's line.</summary>
        public static string ShortName(string name, int max)
        {
            string n = (name ?? "").Trim();
            return n.Length <= max ? n : n.Substring(0, max).TrimEnd() + "…";
        }

        /// <summary>The big text of a device in the PC view: "78%", "Medium", "Charging" or a dash.</summary>
        public static string Value(BatteryDevice d)
        {
            if (d == null) return "–";
            if (d.Percent >= 0) return d.Percent + "%";
            if (HasWord(d)) return d.Level;
            return d.Connected && d.Charging && !d.Reading ? "Charging" : "–";
        }

        /// <summary>The small word beside it: low, charging, charged, asleep, off, reading… or nothing.</summary>
        public static string State(BatteryDevice d, int lowPercent)
        {
            if (d == null) return "";
            if (d.Reading) return "reading…";
            if (!d.Connected) return d.Kind == "Mouse" || d.Kind == "Keyboard" ? "asleep" : "off";
            if (d.Charging) return d.Percent >= 100 ? "charged" : d.Percent >= 0 ? "charging" : "";
            return d.Percent >= 0 && IsLow(d, lowPercent) ? "low" : "";
        }

        /// <summary>0..10 for the battery icon, -1 when nothing is known about the level.</summary>
        public static int Step(BatteryDevice d)
        {
            if (d == null) return -1;
            if (d.Percent >= 0) return Math.Max(0, Math.Min(10, (d.Percent + 5) / 10));
            switch (d.Level)
            {
                case "Full": return 10;
                case "Medium": return 5;
                case "Low": return 2;
                case "Empty": return 0;
                default: return -1;
            }
        }

        /// <summary>
        /// The battery icon (Segoe Fluent Icons, the MobBattery family): U+EBA0..U+EBAA by level, U+EBAB..U+EBB5 while
        /// charging (U+EBAB when the level is not known then), U+EC02 when the level is not known.
        /// </summary>
        public static string Glyph(BatteryDevice d)
        {
            int step = Step(d);
            if (d != null && d.Connected && d.Charging && !d.Reading) return ((char)(0xEBAB + Math.Max(0, step))).ToString();
            return step < 0 ? "" : ((char)(0xEBA0 + step)).ToString();
        }

        /// <summary>The icon for the kind of device.</summary>
        public static string KindGlyph(BatteryDevice d)
        {
            switch (d == null ? "" : d.Kind)
            {
                case "Headset": return "";
                case "Earbuds": return "";
                case "Mouse": return "";
                case "Keyboard": return "";
                case "Controller": return "";
                default: return "";
            }
        }

        /// <summary>
        /// The word for what XInput tells about a controller (battery type * 256 + level). Only a wireless controller
        /// on batteries has one (BATTERY_TYPE_ALKALINE 2, BATTERY_TYPE_NIMH 3); a wired one, an unknown type or no
        /// controller gives null. Levels: BATTERY_LEVEL_EMPTY 0, LOW 1, MEDIUM 2, FULL 3.
        /// </summary>
        public static string PadLevel(int typeAndLevel)
        {
            int type = typeAndLevel >> 8, level = typeAndLevel & 0xFF;
            if (typeAndLevel < 0 || (type != 2 && type != 3)) return null;
            return level == 0 ? "Empty" : level == 1 ? "Low" : level == 2 ? "Medium" : level == 3 ? "Full" : null;
        }

        /// <summary>"just now", "2 min ago", "3 h ago".</summary>
        public static string Ago(DateTime thenUtc, DateTime nowUtc)
        {
            double min = (nowUtc - thenUtc).TotalMinutes;
            if (min < 1) return "just now";
            if (min < 60) return ((int)min).ToString(CultureInfo.InvariantCulture) + " min ago";
            return ((int)(min / 60)).ToString(CultureInfo.InvariantCulture) + " h ago";
        }

        /// <summary>The tooltip of a device in the PC view.</summary>
        public static string Tip(BatteryDevice d, int lowPercent, DateTime nowUtc)
        {
            if (d == null) return "";
            string kind = KindWord(d);
            string name = string.IsNullOrEmpty(d.Name) ? (kind.Length == 0 ? "This device" : kind) : d.Name;
            string value = Value(d);
            bool known = d.Percent >= 0 || HasWord(d);
            if (!d.Connected && !d.Reading)
            {
                string asleep = name + " is asleep or switched off. ";
                if (!known) return asleep + "Its level shows when it wakes up.";
                return asleep + "Last level " + value + (d.ReadUtc == DateTime.MinValue ? "." : ", " + Ago(d.ReadUtc, nowUtc) + ".");
            }
            string head = name + (kind.Length == 0 || kind == name ? "" : " · " + kind.ToLowerInvariant());
            if (d.Reading) return head + " · reading the level";
            if (d.Charging) return head + (d.Percent >= 100 ? " · 100% · charged" : d.Percent >= 0 ? " · " + value + " · charging" : " · charging");
            if (!known) return head + " · level not known";
            if (IsLow(d, lowPercent)) return head + " · " + value + " · low: charge it soon";
            return head + " · " + value + (d.ReadUtc == DateTime.MinValue ? "" : " · checked " + Ago(d.ReadUtc, nowUtc));
        }

        /// <summary>The second part of the PC chip's tooltip while its dot is on.</summary>
        public static string Attention(List<BatteryDevice> devices, int lowPercent)
        {
            BatteryDevice first = null;
            int n = 0;
            if (devices != null) foreach (BatteryDevice d in devices) if (IsLow(d, lowPercent)) { if (first == null) first = d; n++; }
            if (n == 0) return null;
            return n == 1 ? LowTitle(first) : n + " batteries are low";
        }

        /// <summary>The order in the PC view: low devices first, then by kind (headset, mouse, keyboard, ...), then by name.</summary>
        public static List<BatteryDevice> Ordered(List<BatteryDevice> devices, int lowPercent)
        {
            var list = new List<BatteryDevice>();
            if (devices != null) foreach (BatteryDevice d in devices) if (d != null) list.Add(d);
            list.Sort((a, b) =>
            {
                int la = IsLow(a, lowPercent) ? 0 : 1, lb = IsLow(b, lowPercent) ? 0 : 1;
                if (la != lb) return la.CompareTo(lb);
                int ka = KindRank(a.Kind), kb = KindRank(b.Kind);
                if (ka != kb) return ka.CompareTo(kb);
                int n = string.Compare(a.Name ?? "", b.Name ?? "", StringComparison.OrdinalIgnoreCase);
                return n != 0 ? n : string.CompareOrdinal(a.Id ?? "", b.Id ?? "");
            });
            return list;
        }

        private static int KindRank(string kind)
        {
            int i = Array.IndexOf(Kinds, kind ?? "");
            return i < 0 ? Kinds.Length : i;
        }
    }

    /// <summary>
    /// Remembers which devices already had their "low" message, so it comes once per drop: again only after the
    /// device was charged or went clearly (5 points) above the limit.
    /// </summary>
    public sealed class LowMemory
    {
        public const int Clear = 5; // points above the limit that end a drop

        private readonly HashSet<string> _told = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Takes the newest reading of a device. True = say "low" now.</summary>
        public bool Update(BatteryDevice d, int lowPercent)
        {
            if (d == null || string.IsNullOrEmpty(d.Id) || d.Reading || !d.Connected) return false;
            if (d.Charging) { _told.Remove(d.Id); return false; }
            if (BatteryText.IsLow(d, lowPercent)) return _told.Add(d.Id);
            bool above = d.Percent >= 0 ? d.Percent >= lowPercent + Clear : d.Level == "Medium" || d.Level == "Full";
            if (above) _told.Remove(d.Id);
            return false;
        }

        /// <summary>A device that was unplugged or unpaired starts fresh when it comes back.</summary>
        public void Forget(string id) { if (id != null) _told.Remove(id); }
    }

    /// <summary>What one answer of a device says about its battery.</summary>
    public struct BatteryReading
    {
        public bool Connected;
        public int Percent;    // -1 = not known
        public bool Charging;
        public string Level;   // "" or a word (see BatteryDevice.Level)
    }

    /// <summary>One HID collection as Windows describes it: who it is and how long its output report is.</summary>
    public sealed class HidTarget
    {
        public int Vendor, Product, UsagePage, Usage, InputLength, OutputLength;
    }

    /// <summary>
    /// The Corsair VOID wireless headsets. Source for everything here: the Linux kernel driver
    /// drivers/hid/hid-corsair-void.c (its header comment, corsair_void_request_status, corsair_void_raw_event and
    /// corsair_void_process_receiver) and HeadsetControl's lib/devices/corsair_void_rich.hpp, which sends the same
    /// two bytes on the collection with usage page 0xFFC5.
    /// </summary>
    public static class CorsairVoid
    {
        public const int Vendor = 0x1B1C;
        public const int UsagePage = 0xFFC5;
        public const int StatusReportId = 0x64;   // CORSAIR_VOID_STATUS_REPORT_ID
        public const int StatusReportSize = 5;    // CORSAIR_VOID_STATUS_REPORT_SIZE
        public const int StatusRequestId = 0xC9;  // CORSAIR_VOID_STATUS_REQUEST_ID
        private const int WirelessConnected = 177; // CORSAIR_VOID_WIRELESS_CONNECTED

        // the kernel driver's wireless receivers (Void, Void Pro, Void Elite)
        private static readonly int[] Void = { 0x0A0C, 0x0A2B, 0x1B23, 0x1B25, 0x1B27 };
        private static readonly int[] VoidPro = { 0x0A14, 0x0A16, 0x0A1A };
        private static readonly int[] VoidElite = { 0x0A51, 0x0A55, 0x0A75 };

        public static bool IsReceiver(int vendor, int product) { return vendor == Vendor && NameOf(product) != null; }

        /// <summary>The headset's name for a receiver's product number, null when it is not one of ours.</summary>
        public static string NameOf(int product)
        {
            if (Array.IndexOf(VoidElite, product) >= 0) return "Corsair Void Elite";
            if (Array.IndexOf(VoidPro, product) >= 0) return "Corsair Void Pro";
            if (Array.IndexOf(Void, product) >= 0) return "Corsair Void";
            return null;
        }

        /// <summary>True for the one collection of a receiver that sends the status report and takes the request for it.</summary>
        public static bool IsStatusCollection(HidTarget t)
        {
            return t != null && IsReceiver(t.Vendor, t.Product) && t.UsagePage == UsagePage && t.InputLength >= StatusReportSize;
        }

        /// <summary>
        /// The one message that may be sent: "send report 0x64 now" (bytes C9 64), filled with zeros to the collection's
        /// output report length. The kernel sends exactly these two bytes as an output report
        /// (corsair_void_request_status: send_buf[0] = 0xC9, send_buf[1] = 0x64).
        /// </summary>
        public static byte[] StatusRequest(int outputLength)
        {
            if (outputLength < 2) return null;
            var m = new byte[outputLength];
            m[0] = StatusRequestId;
            m[1] = StatusReportId;
            return m;
        }

        /// <summary>
        /// Reads status report 0x64: [2] percent in the low 7 bits (the top bit is "microphone is up"), [3] connection
        /// (177 = connected), [4] battery state (0 none, 1 normal, 2 low, 3 critical, 4 fully charged, 5 charging).
        /// While charging the percent reads about 54 too high (the kernel's note), so none is given then.
        /// False: not this report, or too short.
        /// </summary>
        public static bool Decode(byte[] report, int length, out BatteryReading r)
        {
            r = new BatteryReading { Percent = -1, Level = "" };
            if (report == null || length < StatusReportSize || report.Length < StatusReportSize || report[0] != StatusReportId) return false;
            int percent = report[2] & 0x7F, state = report[4];
            if (report[3] != WirelessConnected || state == 0 || state > 5) return true; // off, out of reach, or a state nobody documented
            r.Connected = true;
            if (state == 5) r.Charging = true;
            else if (state == 4) { r.Charging = true; r.Percent = 100; }
            else r.Percent = Math.Min(100, percent);
            return true;
        }
    }

    /// <summary>The feature numbers a paired device told us (device number + feature index to feature), per receiver.</summary>
    public sealed class HidppFeatures
    {
        private readonly Dictionary<int, int> _map = new Dictionary<int, int>();

        public void Learn(int device, int index, int feature) { if (index > 0 && index < 0x40) _map[device * 256 + index] = feature; }

        /// <summary>The feature behind an index of a device, 0 when the device never told us.</summary>
        public int At(int device, int index)
        {
            int f;
            return _map.TryGetValue(device * 256 + index, out f) ? f : 0;
        }

        /// <summary>The index of a feature on a device, 0 when not known.</summary>
        public int IndexOf(int device, int feature)
        {
            foreach (KeyValuePair<int, int> kv in _map) if (kv.Key / 256 == device && kv.Value == feature) return kv.Key % 256;
            return 0;
        }

        public void Forget(int device)
        {
            var gone = new List<int>();
            foreach (int k in _map.Keys) if (k / 256 == device) gone.Add(k);
            foreach (int k in gone) _map.Remove(k);
        }
    }

    public enum HidppAnswerKind { None, Data, Error }

    /// <summary>What a received report is to a question we asked.</summary>
    public struct HidppAnswer
    {
        public HidppAnswerKind Kind;
        public int Error;        // the device's error code when Kind is Error
        public bool OldProtocol; // the error came in the HID++ 1.0 form
        public byte[] Data;      // the bytes after the four header bytes when Kind is Data
    }

    /// <summary>
    /// Logitech's HID++ protocol, as far as reading a battery needs it. Sources: Solaar (github.com/pwr-Solaar/Solaar,
    /// lib/logitech_receiver: base.py, hidpp10.py, hidpp10_constants.py, hidpp20.py, receiver.py, common.py) and the
    /// Linux kernel driver drivers/hid/hid-logitech-hidpp.c. Every message built here is a question that changes
    /// nothing; the messages that set something (sub-IDs 0x80 and 0x82) cannot be built and are refused by SendGate.
    /// </summary>
    public static class Hidpp
    {
        public const int Vendor = 0x046D;
        public const int UsagePage = 0xFF00;
        public const int ShortUsage = 1, LongUsage = 2;
        public const int ShortId = 0x10, LongId = 0x11;      // REPORT_ID_HIDPP_SHORT / _LONG (kernel), 7 and 20 bytes
        public const int ShortLength = 7, LongLength = 20;
        public const int Receiver = 0xFF;                     // the receiver's own device number
        public const int MaxDevice = 6;                       // a Unifying receiver pairs up to six devices
        public const int GetRegister = 0x81;                  // HIDPP_GET_REGISTER (kernel); 0x80 would SET
        public const int GetLongRegister = 0x83;              // HIDPP_GET_LONG_REGISTER (kernel); 0x82 would SET
        public const int RegConnection = 0x02;                // Registers.RECEIVER_CONNECTION (Solaar)
        public const int RegBatteryStatus = 0x07;             // HIDPP_REG_BATTERY_STATUS (kernel)
        public const int RegBatteryCharge = 0x0D;             // HIDPP_REG_BATTERY_MILEAGE (kernel), Registers.BATTERY_CHARGE (Solaar)
        public const int RegReceiverInfo = 0xB5;              // HIDPP_REG_PAIRING_INFORMATION (kernel)
        public const int InfoPairing = 0x20;                  // InfoSubRegisters.PAIRING_INFORMATION (Solaar), + device number - 1
        public const int InfoName = 0x40;                     // HIDPP_DEVICE_NAME (kernel), + device number - 1
        public const int ErrorOld = 0x8F, ErrorNew = 0xFF;    // HIDPP_ERROR / HIDPP20_ERROR (kernel)
        // HID++ 1.0 error codes (Solaar hidpp10_constants.ErrorCode); the codes of the 2.0 form mean other things
        public const int ErrInvalidSubId = 0x01;              // answer of a HID++ 1.0 device to the 2.0 ping
        public const int ErrUnknownDevice = 0x08, ErrResource = 0x09, ErrConnectFailed = 0x04; // asleep, off or out of reach
        public const int NoteConnection = 0x41;               // the receiver announces a device (Solaar: notifications.py)
        public const int FeatBattery = 0x1000;                // HIDPP_PAGE_BATTERY_LEVEL_STATUS, function 0 = get level
        public const int FeatUnified = 0x1004;                // HIDPP_PAGE_UNIFIED_BATTERY, function 1 = get status
        public const int SoftwareId = 0x0C;                   // marks our questions (Solaar uses 0x0B, the kernel 0x01)
        private const int Ping = 0x5A;                        // any byte; the device sends it back

        // The receivers we talk to. One line adds another (Bolt and Lightspeed are not here: nothing to verify against).
        private static readonly int[] Receivers = { 0xC52B };

        public static bool IsReceiver(int vendor, int product) { return vendor == Vendor && Array.IndexOf(Receivers, product) >= 0; }

        public static bool IsShortCollection(HidTarget t)
        {
            return t != null && IsReceiver(t.Vendor, t.Product) && t.UsagePage == UsagePage && t.Usage == ShortUsage
                && t.InputLength == ShortLength && t.OutputLength == ShortLength;
        }

        public static bool IsLongCollection(HidTarget t)
        {
            return t != null && IsReceiver(t.Vendor, t.Product) && t.UsagePage == UsagePage && t.Usage == LongUsage && t.InputLength == LongLength;
        }

        /// <summary>
        /// True for a path on the receiver's HID++ interface, USB interface 2 (Solaar base_usb.py: "usb_interface": 2 for
        /// the Unifying receiver). The receiver's keyboard and mouse interfaces (0 and 1) are never opened, not even to
        /// ask Windows what they are.
        /// </summary>
        public static bool IsHidppPath(string path) { return path != null && path.IndexOf("&mi_02", StringComparison.OrdinalIgnoreCase) >= 0; }

        private static bool IsDevice(int device) { return device >= 1 && device <= MaxDevice; }

        private static byte[] Short(int device, int b2, int b3, int p0, int p1, int p2)
        {
            return new[] { (byte)ShortId, (byte)device, (byte)b2, (byte)b3, (byte)p0, (byte)p1, (byte)p2 };
        }

        /// <summary>"How many devices are connected?" Asked of the receiver itself (Solaar: read_register(RECEIVER_CONNECTION)).</summary>
        public static byte[] AskConnection() { return Short(Receiver, GetRegister, RegConnection, 0, 0, 0); }

        /// <summary>"What is paired in slot n?" (Solaar receiver.py: RECEIVER_INFO, PAIRING_INFORMATION + n - 1). The receiver answers by itself.</summary>
        public static byte[] AskPairing(int device)
        {
            return IsDevice(device) ? Short(Receiver, GetLongRegister, RegReceiverInfo, InfoPairing + device - 1, 0, 0) : null;
        }

        /// <summary>"What is the name of the device in slot n?" (kernel hidpp_unifying_get_name: register 0xB5, 0x40 + n - 1).</summary>
        public static byte[] AskName(int device)
        {
            return IsDevice(device) ? Short(Receiver, GetLongRegister, RegReceiverInfo, InfoName + device - 1, 0, 0) : null;
        }

        /// <summary>HID++ 2.0 "which protocol do you speak?" (root feature, function 1; kernel hidpp_root_get_protocol_version, Solaar base.ping).</summary>
        public static byte[] AskProtocol(int device)
        {
            return IsDevice(device) ? Short(device, 0, 0x10 | SoftwareId, 0, 0, Ping) : null;
        }

        /// <summary>HID++ 2.0 "at which index is feature X?" (root feature, function 0; kernel hidpp_root_get_feature). Battery features only.</summary>
        public static byte[] AskFeature(int device, int feature)
        {
            if (!IsDevice(device) || (feature != FeatBattery && feature != FeatUnified)) return null;
            return Short(device, 0, SoftwareId, feature >> 8, feature & 0xFF, 0);
        }

        /// <summary>
        /// HID++ 2.0 "how full is the battery?": feature 0x1000 function 0 (Solaar get_battery_status) or feature 0x1004
        /// function 1 (Solaar get_battery_unified: feature_request(UNIFIED_BATTERY, 0x10)).
        /// </summary>
        public static byte[] AskBattery(int device, int index, int feature)
        {
            if (!IsDevice(device) || index < 1 || index >= 0x40) return null;
            if (feature == FeatBattery) return Short(device, index, SoftwareId, 0, 0, 0);
            if (feature == FeatUnified) return Short(device, index, 0x10 | SoftwareId, 0, 0, 0);
            return null;
        }

        /// <summary>HID++ 1.0 "how full is the battery?": register 0x0D (percent) or 0x07 (levels), read from the device (Solaar hidpp10.get_battery).</summary>
        public static byte[] AskOldBattery(int device, int register)
        {
            if (!IsDevice(device) || (register != RegBatteryCharge && register != RegBatteryStatus)) return null;
            return Short(device, GetRegister, register, 0, 0, 0);
        }

        /// <summary>True for a question in the register form (sub-ID 0x81 / 0x83), false for a HID++ 2.0 feature call.</summary>
        private static bool IsRegisterForm(byte[] q) { return q[2] == GetRegister || q[2] == GetLongRegister; }

        /// <summary>
        /// Is this report the answer to that question? The same device number and the same two bytes after it (register
        /// call: sub-ID and register; feature call: feature index, function and our software ID), as Solaar's
        /// base.request matches them. Answers meant for another program (another software ID) are "None".
        /// </summary>
        public static HidppAnswer Match(byte[] question, byte[] report, int length)
        {
            var none = new HidppAnswer { Kind = HidppAnswerKind.None };
            if (question == null || question.Length != ShortLength || report == null || length > report.Length) return none;
            int want = report.Length == 0 ? 0 : report[0] == ShortId ? ShortLength : report[0] == LongId ? LongLength : 0;
            if (want == 0 || length < want || report[1] != question[1]) return none;
            // HID++ 1.0 error: 10 dev 8F <sub> <addr> <code> 00
            if (report[0] == ShortId && report[2] == ErrorOld && report[3] == question[2] && report[4] == question[3])
                return new HidppAnswer { Kind = HidppAnswerKind.Error, Error = report[5], OldProtocol = true };
            // HID++ 2.0 error: 11 dev FF <feature index> <function + software ID> <code>
            if (report[0] == LongId && report[2] == ErrorNew && report[3] == question[2] && report[4] == question[3] && !IsRegisterForm(question))
                return new HidppAnswer { Kind = HidppAnswerKind.Error, Error = report[5] };
            if (report[2] != question[2] || report[3] != question[3]) return none;
            // the receiver's pairing and name answers repeat which slot they are about
            if (question[2] == GetLongRegister && report[4] != question[4]) return none;
            var data = new byte[want - 4];
            Array.Copy(report, 4, data, 0, data.Length);
            return new HidppAnswer { Kind = HidppAnswerKind.Data, Data = data };
        }

        /// <summary>The count of the receiver's connection register (Solaar: extract_connection_count, the second byte).</summary>
        public static int ConnectionCount(byte[] data) { return data == null || data.Length < 2 ? -1 : data[1]; }

        /// <summary>
        /// A slot's pairing answer (Solaar receiver.device_pairing_information): the wireless product number in bytes 3..4
        /// and the kind in the low four bits of byte 7. False when the answer is too short.
        /// </summary>
        public static bool Pairing(byte[] data, out int wirelessId, out string kind)
        {
            wirelessId = 0; kind = "Other";
            if (data == null || data.Length < 8) return false;
            wirelessId = (data[3] << 8) | data[4];
            switch (data[7] & 0x0F) // Solaar hidpp10_constants.DEVICE_KIND
            {
                case 0x01: case 0x03: kind = "Keyboard"; break;   // keyboard, numpad
                case 0x02: case 0x08: kind = "Mouse"; break;      // mouse, trackball
                case 0x0B: case 0x0C: kind = "Controller"; break; // gamepad, joystick
                case 0x0D: kind = "Headset"; break;
            }
            return true;
        }

        /// <summary>A slot's name answer: its length in byte 1, then the letters (kernel hidpp_unifying_get_name).</summary>
        public static string DeviceName(byte[] data)
        {
            if (data == null || data.Length < 3) return "";
            int n = Math.Min(data[1], data.Length - 2);
            var sb = new StringBuilder();
            for (int i = 0; i < n; i++) { char c = (char)data[2 + i]; if (c >= ' ' && c < 127) sb.Append(c); }
            return sb.ToString().Trim();
        }

        /// <summary>The protocol's major number from the answer to AskProtocol (2 or more = HID++ 2.0).</summary>
        public static int ProtocolMajor(byte[] data) { return data == null || data.Length < 1 ? 0 : data[0]; }

        /// <summary>The index from the answer to AskFeature, 0 = the device does not have that feature.</summary>
        public static int FeatureIndex(byte[] data) { return data == null || data.Length < 1 || data[0] >= 0x40 ? 0 : data[0]; }

        /// <summary>
        /// Feature 0x1000 (Solaar decipher_battery_status, kernel hidpp20_batterylevel_map_status_capacity): level percent,
        /// next level, status (0 discharging, 1 recharging, 2 almost full, 3 full, 4 slow recharge, 5 invalid battery,
        /// 6 thermal error, 7 other charging error). A level of 0 means "not told".
        /// </summary>
        public static bool DecodeBattery(byte[] data, out BatteryReading r)
        {
            r = new BatteryReading { Percent = -1, Level = "", Connected = true };
            if (data == null || data.Length < 3 || data[0] > 100 || data[2] > 7) return false;
            r.Charging = data[2] >= 1 && data[2] <= 4;
            if (data[2] == 3) r.Percent = 100;
            else if (data[0] > 0 && data[2] <= 4) r.Percent = data[0];
            return true;
        }

        /// <summary>
        /// Feature 0x1004 (Solaar decipher_battery_unified, kernel hidpp20_unifiedbattery_map_status): percent, level bits
        /// (8 full, 4 good, 2 low, 1 critical), status (0 discharging, 1 charging, 2 charging slowly, 3 charging complete,
        /// 4 charging error: then it is not charging). No percent: the level as a word.
        /// </summary>
        public static bool DecodeUnified(byte[] data, out BatteryReading r)
        {
            r = new BatteryReading { Percent = -1, Level = "", Connected = true };
            if (data == null || data.Length < 3 || data[0] > 100 || data[2] > 6) return false;
            r.Charging = data[2] >= 1 && data[2] <= 3;
            if (data[2] == 3) r.Percent = 100;
            else if (data[0] > 0) r.Percent = data[0];
            else if (data[1] == 8) r.Level = "Full";
            else if (data[1] == 4) r.Level = "Medium";
            else if (data[1] == 2 || data[1] == 1) r.Level = "Low";
            return true;
        }

        /// <summary>
        /// HID++ 1.0 (Solaar hidpp10.parse_battery_status). Register 0x0D: percent in byte 0, state in the top four bits
        /// of byte 2 (0x30 discharging, 0x50 recharging, 0x90 full). Register 0x07: level in byte 0 (7 full, 5 good,
        /// 3 low, 1 critical), charging in byte 1 (0 discharging, bits 0x21 recharging, bits 0x22 full).
        /// </summary>
        public static bool DecodeRegister(int register, byte[] data, out BatteryReading r)
        {
            r = new BatteryReading { Percent = -1, Level = "", Connected = true };
            if (data == null || data.Length < 3) return false;
            if (register == RegBatteryCharge)
            {
                if (data[0] > 100) return false;
                int state = data[2] & 0xF0;
                r.Charging = state == 0x50 || state == 0x90;
                r.Percent = state == 0x90 ? 100 : data[0];
                return true;
            }
            if (register != RegBatteryStatus) return false;
            r.Charging = (data[1] & 0x21) == 0x21 || (data[1] & 0x22) == 0x22;
            if ((data[1] & 0x22) == 0x22) { r.Percent = 100; return true; }
            if (data[0] == 7) r.Level = "Full";
            else if (data[0] == 5 || data[0] == 6) r.Level = "Medium";
            else if (data[0] >= 1 && data[0] <= 4) r.Level = "Low";
            else if (data[0] > 7) return false;
            return true;
        }

        /// <summary>
        /// True for an answer that only means "asleep, switched off or out of reach": the receiver answers for the device
        /// with a HID++ 1.0 error "unknown device", "resource error" or "connection request failed" (Solaar base.ping).
        /// </summary>
        public static bool MeansAsleep(HidppAnswer a)
        {
            return a.Kind == HidppAnswerKind.Error && a.OldProtocol && (a.Error == ErrUnknownDevice || a.Error == ErrResource || a.Error == ErrConnectFailed);
        }

        /// <summary>True for the answer of a HID++ 1.0 device to the 2.0 ping: the 1.0 error "invalid sub-ID" (Solaar base.ping).</summary>
        public static bool MeansOldProtocol(HidppAnswer a) { return a.Kind == HidppAnswerKind.Error && a.OldProtocol && a.Error == ErrInvalidSubId; }

        /// <summary>
        /// A message a device sent by itself. Battery: the event of feature 0x1000 / 0x1004 (function 0, software ID 0)
        /// or the HID++ 1.0 notifications 0x07 / 0x0D. Returns the device number (0 = not a battery message).
        /// </summary>
        public static int BatteryEvent(byte[] report, int length, HidppFeatures features, out BatteryReading r)
        {
            r = new BatteryReading { Percent = -1, Level = "" };
            if (report == null || length < ShortLength || report.Length < ShortLength || !IsDevice(report[1])) return 0;
            int dev = report[1];
            if (report[0] == ShortId && (report[2] == RegBatteryStatus || report[2] == RegBatteryCharge))
                return DecodeRegister(report[2], new[] { report[3], report[4], report[5] }, out r) ? dev : 0;
            if (report[0] != LongId || length < LongLength || report.Length < LongLength || report[3] != 0 || features == null) return 0;
            int feature = features.At(dev, report[2]);
            var data = new byte[LongLength - 4];
            Array.Copy(report, 4, data, 0, data.Length);
            if (feature == FeatBattery) return DecodeBattery(data, out r) ? dev : 0;
            if (feature == FeatUnified) return DecodeUnified(data, out r) ? dev : 0;
            return 0;
        }

        /// <summary>
        /// The receiver's "a device connected / went away" message (10 dev 41 ..; Solaar notifications.py: bit 0x40 of
        /// the byte after the protocol byte = the link is NOT up). Returns the device number, 0 when it is another message.
        /// </summary>
        public static int ConnectionEvent(byte[] report, int length, out bool linkUp)
        {
            linkUp = false;
            if (report == null || length < ShortLength || report.Length < ShortLength) return 0;
            if (report[0] != ShortId || report[2] != NoteConnection || !IsDevice(report[1])) return 0;
            linkUp = (report[4] & 0x40) == 0;
            return report[1];
        }
    }

    /// <summary>
    /// The allow-list. Every byte that goes to a device passes Allows first (Hid.Send, the only place in the app that
    /// writes to a device, calls it), and anything that is not exactly one of the documented read-only questions to a
    /// known device is refused.
    /// </summary>
    public static class SendGate
    {
        /// <summary>Null = the message may be sent. Otherwise the reason it is refused.</summary>
        public static string Refusal(HidTarget t, byte[] m, HidppFeatures features)
        {
            if (t == null || m == null || m.Length == 0) return "nothing to send";
            if (CorsairVoid.IsReceiver(t.Vendor, t.Product)) return Corsair(t, m);
            if (Hidpp.IsReceiver(t.Vendor, t.Product)) return Logitech(t, m, features);
            return "this device is not on the list";
        }

        public static bool Allows(HidTarget t, byte[] m, HidppFeatures features) { return Refusal(t, m, features) == null; }

        private static string Corsair(HidTarget t, byte[] m)
        {
            if (!CorsairVoid.IsStatusCollection(t)) return "not the headset's status collection";
            if (t.OutputLength < 2 || m.Length != t.OutputLength) return "wrong length";
            if (m[0] != CorsairVoid.StatusRequestId || m[1] != CorsairVoid.StatusReportId) return "only the status request C9 64 may be sent";
            for (int i = 2; i < m.Length; i++) if (m[i] != 0) return "only the status request C9 64 may be sent";
            return null;
        }

        private static string Logitech(HidTarget t, byte[] m, HidppFeatures features)
        {
            if (!Hidpp.IsShortCollection(t)) return "not the receiver's short HID++ collection";
            if (m.Length != Hidpp.ShortLength || m[0] != Hidpp.ShortId) return "only short HID++ messages are sent";
            int dev = m[1], b2 = m[2], b3 = m[3];
            bool zeros = m[4] == 0 && m[5] == 0 && m[6] == 0;
            if (dev == Hidpp.Receiver)
            {
                if (b2 == Hidpp.GetRegister && b3 == Hidpp.RegConnection && zeros) return null;
                if (b2 == Hidpp.GetLongRegister && b3 == Hidpp.RegReceiverInfo && m[5] == 0 && m[6] == 0
                    && ((m[4] >= Hidpp.InfoPairing && m[4] < Hidpp.InfoPairing + Hidpp.MaxDevice) || (m[4] >= Hidpp.InfoName && m[4] < Hidpp.InfoName + Hidpp.MaxDevice)))
                    return null;
                return "not a question the receiver may be asked";
            }
            if (dev < 1 || dev > Hidpp.MaxDevice) return "device number out of range";
            if (b2 >= 0x80)
            {
                // the HID++ 1.0 sub-IDs: only "get register" for the two battery registers (0x80 and 0x82 would SET)
                if (b2 == Hidpp.GetRegister && (b3 == Hidpp.RegBatteryCharge || b3 == Hidpp.RegBatteryStatus) && zeros) return null;
                return "not a register a device may be asked";
            }
            if ((b3 & 0x0F) != Hidpp.SoftwareId) return "not marked with our software ID";
            int function = b3 >> 4;
            if (b2 == 0)
            {
                if (function == 1 && m[4] == 0 && m[5] == 0) return null; // which protocol
                int feature = (m[4] << 8) | m[5];
                if (function == 0 && m[6] == 0 && (feature == Hidpp.FeatBattery || feature == Hidpp.FeatUnified)) return null; // where is the battery feature
                return "not a question of the root feature that may be asked";
            }
            int known = features == null ? 0 : features.At(dev, b2);
            if (known == Hidpp.FeatBattery && function == 0 && zeros) return null;
            if (known == Hidpp.FeatUnified && function == 1 && zeros) return null;
            return "not a battery question";
        }
    }

    /// <summary>Test runs: the invented devices of --battery-demo=Kind|Name|percent|flags;...</summary>
    public static class BatteryDemo
    {
        /// <summary>Null when the switch is absent; an empty list for "none" (or when nothing in it can be read).</summary>
        public static List<BatteryDevice> Parse(string spec, DateTime nowUtc)
        {
            if (spec == null) return null;
            var list = new List<BatteryDevice>();
            foreach (string item in spec.Split(';'))
            {
                string[] f = item.Split('|');
                if (f.Length < 2) continue;
                string kind = null;
                foreach (string k in BatteryText.Kinds) if (string.Equals(k, f[0].Trim(), StringComparison.OrdinalIgnoreCase)) kind = k;
                if (kind == null) continue;
                var d = new BatteryDevice { Id = "demo:" + list.Count, Kind = kind, Name = f[1].Trim(), ReadUtc = nowUtc.AddMinutes(-2) };
                int p;
                if (f.Length > 2 && int.TryParse(f[2].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out p) && p >= 0 && p <= 100) d.Percent = p;
                for (int i = 3; i < f.Length; i++)
                {
                    string flag = f[i].Trim().ToLowerInvariant();
                    if (flag == "charging") d.Charging = true;
                    else if (flag == "off") d.Connected = false;
                    else if (flag == "reading") { d.Reading = true; d.Percent = -1; d.ReadUtc = DateTime.MinValue; }
                    else foreach (string w in BatteryText.Levels) if (w.ToLowerInvariant() == flag && d.Percent < 0) d.Level = w;
                }
                if (d.Percent < 0 && d.Level.Length == 0 && !d.Charging) d.ReadUtc = DateTime.MinValue;
                list.Add(d);
            }
            return list;
        }
    }
}
