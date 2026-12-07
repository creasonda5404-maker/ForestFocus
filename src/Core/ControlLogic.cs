using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;

namespace ForestFocus.Core
{
    /// <summary>The quick switches of Tools > PC.</summary>
    public enum SwitchKind { Wifi, Bluetooth, Dark }

    /// <summary>The power buttons of Tools > PC.</summary>
    public enum PowerKind { Lock, Sleep, Restart, ShutDown }

    /// <summary>Why a switch or a power button did not do what it was asked.</summary>
    public enum ControlFail { None, NotAllowed, NotNow, HardwareOff, Missing, OtherUser, GameOpen, Failed }

    /// <summary>What a press may lead to: the real thing, only a line in the test log, or nothing at all.</summary>
    public enum ControlVerdict { Act, Dry, Refuse }

    /// <summary>What Windows says about one radio.</summary>
    public enum RadioMode { Unknown, On, Off, Blocked }

    /// <summary>Windows' own colours: light, dark, or apps and Windows apart.</summary>
    public enum WindowsLook { Light, Dark, Mixed }

    /// <summary>What a press of a power button does with the second-press rule.</summary>
    public enum PressResult { Act, Armed, Ignored }

    /// <summary>What the row of quick switches shows.</summary>
    public sealed class ControlState
    {
        public bool HasWifi, Wifi, HasBluetooth, Bluetooth, Dark, Mixed;
        public bool WifiBlocked, BluetoothBlocked;  // off by airplane mode or a switch on the PC
        public string Vpn;                          // the short word on the VPN sign; null = no VPN is up
        public string VpnTip;                       // every VPN that is up, for the tooltip

        public bool Has(SwitchKind k)
        {
            if (k == SwitchKind.Wifi) return HasWifi;
            if (k == SwitchKind.Bluetooth) return HasBluetooth;
            return true; // every Windows has a light and a dark mode
        }

        public bool On(SwitchKind k)
        {
            if (k == SwitchKind.Wifi) return Wifi;
            if (k == SwitchKind.Bluetooth) return Bluetooth;
            return Dark;
        }

        public void Set(SwitchKind k, bool on)
        {
            if (k == SwitchKind.Wifi) Wifi = on;
            else if (k == SwitchKind.Bluetooth) Bluetooth = on;
            else { Dark = on; Mixed = false; }
        }

        public ControlState Copy() { return (ControlState)MemberwiseClone(); }

        /// <summary>Everything that is shown, as one string: equal strings look the same on screen.</summary>
        public string Signature()
        {
            return string.Join("|", new[]
            {
                HasWifi ? (Wifi ? "w1" : "w0") + (WifiBlocked ? "x" : "") : "-",
                HasBluetooth ? (Bluetooth ? "b1" : "b0") + (BluetoothBlocked ? "x" : "") : "-",
                Dark ? "d1" : (Mixed ? "dm" : "d0"),
                Vpn ?? "-", VpnTip ?? "-",
            });
        }
    }

    /// <summary>
    /// The one gate in front of everything real: in a test run a switch or a power button only becomes a line in the
    /// log, and a power button does nothing at all while a game is open (in a test run too).
    /// </summary>
    public static class ControlGate
    {
        public static ControlVerdict ForSwitch(bool testRun) { return testRun ? ControlVerdict.Dry : ControlVerdict.Act; }

        public static ControlVerdict ForPower(bool testRun, bool gameOpen)
        {
            if (gameOpen) return ControlVerdict.Refuse;
            return testRun ? ControlVerdict.Dry : ControlVerdict.Act;
        }

        public static string Word(SwitchKind k) { return k == SwitchKind.Wifi ? "wifi" : (k == SwitchKind.Bluetooth ? "bt" : "dark"); }

        public static string Word(PowerKind k)
        {
            switch (k)
            {
                case PowerKind.Lock: return "lock";
                case PowerKind.Sleep: return "sleep";
                case PowerKind.Restart: return "restart";
                default: return "shutdown";
            }
        }

        public static string DryLine(SwitchKind k, bool on) { return "control dry " + Word(k) + (on ? " on" : " off"); }
        public static string DryLine(PowerKind k) { return "control dry " + Word(k); }
        public static string RefusedLine(PowerKind k) { return "control refused " + Word(k) + " (game open)"; }
    }

    /// <summary>The real switches and buttons. Only ever called when the gate says Act.</summary>
    public interface IControlHands
    {
        Task<ControlFail> SetSwitch(SwitchKind kind, bool on);
        Task<ControlFail> Power(PowerKind kind);
    }

    /// <summary>
    /// The switches and buttons behind the gate. A test run is given no hands at all (and would not use them): every
    /// change becomes a dry line, and the state on screen comes from the demo switch.
    /// </summary>
    public sealed class ControlDesk
    {
        private readonly bool _testRun;
        private readonly IControlHands _hands;
        private readonly List<string> _dry;

        /// <summary>Test runs: a switch that is made to fail, and why.</summary>
        public readonly Dictionary<SwitchKind, ControlFail> DemoFails = new Dictionary<SwitchKind, ControlFail>();

        public ControlState State;

        public ControlDesk(bool testRun, IControlHands hands, List<string> dryLog, ControlState start)
        {
            _testRun = testRun;
            _hands = testRun ? null : hands; // a test run never even holds the real hands
            _dry = dryLog ?? new List<string>();
            State = start ?? new ControlState();
        }

        public bool TestRun { get { return _testRun; } }

        private void Dry(string line)
        {
            lock (_dry) { if (_dry.Count < 200) _dry.Add(line); }
        }

        /// <summary>Turns a switch on or off. None = done (or written down in a test run).</summary>
        public async Task<ControlFail> Set(SwitchKind kind, bool on)
        {
            if (!State.Has(kind)) return ControlFail.Missing;
            if (ControlGate.ForSwitch(_testRun) != ControlVerdict.Act)
            {
                Dry(ControlGate.DryLine(kind, on));
                ControlFail f;
                if (DemoFails.TryGetValue(kind, out f) && f != ControlFail.None) return f;
                State.Set(kind, on);
                return ControlFail.None;
            }
            if (_hands == null) return ControlFail.Failed;
            return await _hands.SetSwitch(kind, on);
        }

        /// <summary>Locks, sleeps, restarts or shuts down at once. None = done (or written down in a test run).</summary>
        public async Task<ControlFail> Power(PowerKind kind, bool gameOpen)
        {
            ControlVerdict v = ControlGate.ForPower(_testRun, gameOpen);
            if (v == ControlVerdict.Refuse)
            {
                if (_testRun) Dry(ControlGate.RefusedLine(kind));
                return ControlFail.GameOpen;
            }
            if (v == ControlVerdict.Dry)
            {
                Dry(ControlGate.DryLine(kind));
                return ControlFail.None;
            }
            if (_hands == null) return ControlFail.Failed;
            return await _hands.Power(kind);
        }
    }

    /// <summary>
    /// The second press: Sleep, Restart and Shut down act only when pressed again within three seconds, and so does
    /// turning Bluetooth off (it drops headphones, controllers and a voice chat at once). A press of another button
    /// starts over with that one; a press that comes too soon after the first (a double-click, a key held down) does
    /// nothing. Lock, and every other switch, act at once.
    /// </summary>
    public sealed class PowerConfirm
    {
        /// <summary>MinGapMs: Windows' own double-click time unless it is set longer (MaxGapMs at most).</summary>
        public const long WindowMs = 3000, MinGapMs = 500, MaxGapMs = 1000;
        private readonly long _minGap;
        private string _armed;      // what waits for its second press ("restart", "switch bt"); null = nothing
        private long _at;

        public PowerConfirm() : this(MinGapMs) { }

        /// <param name="doubleClickMs">Windows' double-click time: two clicks closer than this are a double-click, never a second press.</param>
        public PowerConfirm(long doubleClickMs) { _minGap = Math.Max(MinGapMs, Math.Min(MaxGapMs, doubleClickMs)); }

        /// <summary>A second press sooner than this after the first is ignored.</summary>
        public long MinGap { get { return _minGap; } }

        public static bool AsksTwice(PowerKind k) { return k != PowerKind.Lock; }

        /// <summary>Of the switches only Bluetooth asks twice, and only to turn it off.</summary>
        public static bool AsksTwice(SwitchKind k, bool turningOn) { return k == SwitchKind.Bluetooth && !turningOn; }

        public PressResult Press(PowerKind k, long nowMs) { return Press(KeyOf(k), AsksTwice(k), nowMs); }

        /// <summary>A press of a switch that is about to be turned on (<paramref name="turningOn"/>) or off.</summary>
        public PressResult Press(SwitchKind k, bool turningOn, long nowMs) { return Press(KeyOf(k), AsksTwice(k, turningOn), nowMs); }

        private PressResult Press(string key, bool twice, long nowMs)
        {
            if (!twice) { Reset(); return PressResult.Act; }
            if (Waits(key, nowMs))
            {
                if (nowMs - _at < _minGap) return PressResult.Ignored;
                Reset();
                return PressResult.Act;
            }
            _armed = key;
            _at = nowMs;
            return PressResult.Armed;
        }

        private static string KeyOf(PowerKind k) { return ControlGate.Word(k); }
        private static string KeyOf(SwitchKind k) { return "switch " + ControlGate.Word(k); }

        private bool Waits(string key, long nowMs) { return AnyArmed(nowMs) && _armed == key; }

        public bool IsArmed(PowerKind k, long nowMs) { return Waits(KeyOf(k), nowMs); }

        public bool IsArmed(SwitchKind k, long nowMs) { return Waits(KeyOf(k), nowMs); }

        public bool AnyArmed(long nowMs) { return _armed != null && nowMs >= _at && nowMs - _at < WindowMs; }

        /// <summary>How long the armed button still waits for its second press (0 = none waits).</summary>
        public long MsLeft(long nowMs) { return AnyArmed(nowMs) ? WindowMs - (nowMs - _at) : 0; }

        public void Reset() { _armed = null; }
    }

    /// <summary>One network adapter as Windows lists it.</summary>
    public sealed class NetAdapter
    {
        public string Name, Description;
        public int Type;    // System.Net.NetworkInformation.NetworkInterfaceType as a number
        public bool Up;
    }

    /// <summary>
    /// The VPN sign: which adapters are a VPN that is connected right now, and the one short word on the sign.
    /// Loopback, Hyper-V, WSL, virtual machines, Bluetooth, Windows' own IPv6 tunnels and always-on home networks
    /// (Tailscale, ZeroTier, Hamachi, Radmin) are not.
    /// </summary>
    public static class VpnSign
    {
        public const int TypeEthernet = 6, TypePpp = 23, TypeLoopback = 24, TypeWireless = 71, TypeTunnel = 131;
        public const int MaxWord = 12;

        private static readonly string[] NotVpn =
        {
            "loopback", "pseudo-interface", "teredo", "isatap", "6to4", "ip-https", "hyper-v", "vethernet", "wsl",
            "default switch", "virtualbox", "vmware", "bluetooth", "kernel debug", "wi-fi direct", "npcap",
            "tailscale", "zerotier", "hamachi", "radmin",
        };

        // what a VPN adapter calls itself, and the word on the sign when its own name says nothing
        private static readonly string[][] Brands =
        {
            new[] { "hide.me", "hide.me" }, new[] { "wireguard", "WireGuard" }, new[] { "openvpn", "OpenVPN" },
            new[] { "nordlynx", "NordVPN" }, new[] { "nordvpn", "NordVPN" }, new[] { "mullvad", "Mullvad" },
            new[] { "protonvpn", "ProtonVPN" }, new[] { "proton vpn", "ProtonVPN" }, new[] { "windscribe", "Windscribe" },
            new[] { "cloudflare", "WARP" }, new[] { "expressvpn", "ExpressVPN" }, new[] { "surfshark", "Surfshark" },
            new[] { "private internet access", "PIA" }, new[] { "tunnelbear", "TunnelBear" }, new[] { "ipvanish", "IPVanish" },
            new[] { "cyberghost", "CyberGhost" }, new[] { "anyconnect", "AnyConnect" }, new[] { "globalprotect", "GlobalProtect" },
            new[] { "pangp", "GlobalProtect" }, new[] { "fortinet", "FortiClient" }, new[] { "wintun", "VPN" },
            new[] { "tap-windows", "VPN" }, new[] { "vpn", "VPN" },
        };

        private static string Text(NetAdapter a) { return ((a.Name ?? "") + " " + (a.Description ?? "")).ToLowerInvariant(); }

        public static bool IsVpn(NetAdapter a)
        {
            if (a == null || !a.Up || a.Type == TypeLoopback) return false;
            string t = Text(a);
            foreach (string w in NotVpn) if (t.Contains(w)) return false;
            if (a.Type == TypePpp) return true;        // Windows' own VPN connections, and dial-up style clients
            if (Brand(t) != null) return true;
            return a.Type == TypeTunnel;               // a tunnel that is none of Windows' own (they are left out above)
        }

        private static string Brand(string lowered)
        {
            foreach (string[] b in Brands) if (lowered.Contains(b[0])) return b[1];
            return null;
        }

        /// <summary>A name Windows gives on its own ("Ethernet 3", "Local Area Connection* 12"): it says nothing.</summary>
        public static bool Generic(string name)
        {
            string n = (name ?? "").Trim().ToLowerInvariant().TrimEnd('*', ' ', '#', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9').TrimEnd('*', ' ', '#');
            return n.Length == 0 || n == "ethernet" || n == "local area connection" || n == "wi-fi" || n == "wifi"
                || n == "connection" || n == "network" || n == "unidentified network" || n == "vpn connection";
        }

        /// <summary>The short word on the sign: the adapter's own name ("hide.me VPN" is "hide.me"), else what it is.</summary>
        public static string Label(NetAdapter a)
        {
            string name = a == null ? "" : (a.Name ?? "").Trim();
            string word;
            if (Generic(name)) word = Brand(a == null ? "" : Text(a)) ?? "VPN";
            else word = FirstWord(name);
            if (word.Length == 0) word = "VPN";
            return word.Length > MaxWord ? word.Substring(0, MaxWord - 1) + "…" : word;
        }

        private static string FirstWord(string s)
        {
            int end = 0;
            while (end < s.Length && !char.IsWhiteSpace(s[end]) && s[end] != '(' && s[end] != '_' && s[end] != ',') end++;
            return s.Substring(0, end).Trim('-', '.', ':');
        }

        /// <summary>The word on the sign (null = no VPN is up) and, in <paramref name="tip"/>, every VPN that is up.</summary>
        public static string Pick(IList<NetAdapter> adapters, out string tip)
        {
            tip = null;
            var words = new List<string>();
            if (adapters != null)
                foreach (NetAdapter a in adapters)
                    if (IsVpn(a))
                    {
                        string w = Label(a);
                        if (!words.Contains(w)) words.Add(w);
                    }
            if (words.Count == 0) return null;
            tip = "VPN connected: " + string.Join(", ", words.ToArray());
            return words[0];
        }
    }

    /// <summary>Windows' light and dark mode as the registry keeps them (HKCU, two numbers: 1 = light, 0 = dark).</summary>
    public static class ThemeValues
    {
        public const string Key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        public const string AppsName = "AppsUseLightTheme", SystemName = "SystemUsesLightTheme";

        /// <summary>One value read from the registry: true = light, false = dark, null = missing or not a number.</summary>
        public static bool? Light(object value)
        {
            if (value is int) return (int)value != 0;
            if (value is long) return (long)value != 0;
            if (value is byte[]) { var b = (byte[])value; return b.Length == 0 ? (bool?)null : b[0] != 0; }
            var s = value as string;
            int n;
            if (s != null && int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n != 0;
            return null;
        }

        /// <summary>Both values together. A missing value is Windows' own default: light.</summary>
        public static WindowsLook From(object apps, object system)
        {
            bool a = Light(apps) ?? true, s = Light(system) ?? true;
            if (!a && !s) return WindowsLook.Dark;
            if (a && s) return WindowsLook.Light;
            return WindowsLook.Mixed;
        }

        /// <summary>The number both values get: dark mode on = 0, off = 1.</summary>
        public static int ValueFor(bool dark) { return dark ? 0 : 1; }

        public static void Apply(ControlState st, WindowsLook look)
        {
            st.Dark = look == WindowsLook.Dark;
            st.Mixed = look == WindowsLook.Mixed;
        }
    }

    /// <summary>Which radios the row shows: a kind of radio this PC does not have is left out.</summary>
    public static class RadioRows
    {
        public static void Apply(ControlState st, IList<KeyValuePair<SwitchKind, RadioMode>> radios)
        {
            bool hasW = false, onW = false, blockW = true, hasB = false, onB = false, blockB = true;
            if (radios != null)
                foreach (KeyValuePair<SwitchKind, RadioMode> r in radios)
                {
                    if (r.Key == SwitchKind.Wifi) { hasW = true; onW |= r.Value == RadioMode.On; blockW &= r.Value == RadioMode.Blocked; }
                    else if (r.Key == SwitchKind.Bluetooth) { hasB = true; onB |= r.Value == RadioMode.On; blockB &= r.Value == RadioMode.Blocked; }
                }
            st.HasWifi = hasW;
            st.Wifi = onW;
            st.WifiBlocked = hasW && blockW;
            st.HasBluetooth = hasB;
            st.Bluetooth = onB;
            st.BluetoothBlocked = hasB && blockB;
        }
    }

    /// <summary>
    /// Test runs only: --control-demo=wifi:on,bt:off,dark:on,vpn:hide.me[,fail:wifi/airplane][,game:on].
    /// wifi and bt: on, off, blocked or none (this PC has no such radio). dark: on, off or mixed. vpn: a name or none.
    /// fail: wifi, bt or dark, then /denied, /system, /airplane or /error (denied when left out). game: on = a game is open.
    /// What is not named stays as without the switch: Wi-Fi on, Bluetooth on, dark mode on, no VPN.
    /// </summary>
    public sealed class ControlDemo
    {
        public ControlState State;
        public readonly Dictionary<SwitchKind, ControlFail> Fails = new Dictionary<SwitchKind, ControlFail>();
        public bool Game;

        public static ControlDemo Parse(string spec)
        {
            var d = new ControlDemo { State = new ControlState { HasWifi = true, Wifi = true, HasBluetooth = true, Bluetooth = true, Dark = true } };
            if (string.IsNullOrEmpty(spec)) return d;
            foreach (string raw in spec.Split(','))
            {
                string part = raw.Trim();
                int colon = part.IndexOf(':');
                if (colon <= 0) continue;
                string key = part.Substring(0, colon).Trim().ToLowerInvariant();
                string value = part.Substring(colon + 1).Trim();
                string v = value.ToLowerInvariant();
                if (key == "wifi") Radio(v, out d.State.HasWifi, out d.State.Wifi, out d.State.WifiBlocked);
                else if (key == "bt" || key == "bluetooth") Radio(v, out d.State.HasBluetooth, out d.State.Bluetooth, out d.State.BluetoothBlocked);
                else if (key == "dark")
                {
                    d.State.Dark = v == "on";
                    d.State.Mixed = v == "mixed";
                }
                else if (key == "vpn")
                {
                    if (v.Length == 0 || v == "none" || v == "off") { d.State.Vpn = null; d.State.VpnTip = null; }
                    else
                    {
                        var list = new List<NetAdapter> { new NetAdapter { Name = value, Description = value, Type = VpnSign.TypePpp, Up = true } };
                        string tip;
                        d.State.Vpn = VpnSign.Pick(list, out tip);
                        d.State.VpnTip = tip;
                    }
                }
                else if (key == "fail")
                {
                    string[] w = v.Split('/');
                    SwitchKind k;
                    if (w[0] == "wifi") k = SwitchKind.Wifi;
                    else if (w[0] == "bt" || w[0] == "bluetooth") k = SwitchKind.Bluetooth;
                    else if (w[0] == "dark") k = SwitchKind.Dark;
                    else continue;
                    string why = w.Length > 1 ? w[1] : "denied";
                    d.Fails[k] = why == "system" ? ControlFail.NotNow : why == "airplane" ? ControlFail.HardwareOff : why == "error" ? ControlFail.Failed : ControlFail.NotAllowed;
                }
                else if (key == "game") d.Game = v == "on" || v == "1" || v == "true";
            }
            return d;
        }

        private static void Radio(string v, out bool has, out bool on, out bool blocked)
        {
            has = v != "none";
            on = v == "on";
            blocked = v == "blocked";
        }
    }

    /// <summary>Every word the switches and buttons say: short, plain, sentence case.</summary>
    public static class ControlWords
    {
        public const string PressAgain = "Press again";
        public const string GameOpen = "Not while a game is open";
        public const string PowerCaption = "POWER";

        public static string Label(SwitchKind k) { return k == SwitchKind.Wifi ? "Wi-Fi" : (k == SwitchKind.Bluetooth ? "Bluetooth" : "Dark mode"); }

        public static string Label(PowerKind k)
        {
            switch (k)
            {
                case PowerKind.Lock: return "Lock";
                case PowerKind.Sleep: return "Sleep";
                case PowerKind.Restart: return "Restart";
                default: return "Shut down";
            }
        }

        public static string Tip(SwitchKind k, ControlState st)
        {
            if (k == SwitchKind.Dark)
            {
                if (st.Dark) return "Windows is in dark mode. Click for light mode.";
                return st.Mixed ? "Windows is partly dark. Click for dark mode everywhere." : "Windows is in light mode. Click for dark mode.";
            }
            string name = Label(k);
            bool on = st.On(k);
            bool blocked = k == SwitchKind.Wifi ? st.WifiBlocked : st.BluetoothBlocked;
            if (blocked) return name + " is off by airplane mode or a switch on the PC.";
            if (on && PowerConfirm.AsksTwice(k, false)) return name + " is on. Press twice to turn it off.";
            return on ? name + " is on. Click to turn it off." : name + " is off. Click to turn it on.";
        }

        /// <summary>The tooltip of a switch that waits for its second press.</summary>
        public static string ArmedTip(SwitchKind k) { return "Press again within 3 seconds: " + Label(k) + " off"; }

        public static string Tip(PowerKind k)
        {
            switch (k)
            {
                case PowerKind.Lock: return "Lock the PC";
                case PowerKind.Sleep: return "Put the PC to sleep (press twice)";
                case PowerKind.Restart: return "Restart the PC (press twice)";
                default: return "Shut down the PC (press twice)";
            }
        }

        public static string ArmedTip(PowerKind k) { return "Press again within 3 seconds: " + Label(k).ToLowerInvariant(); }

        /// <summary>The line under the switches when one did not change.</summary>
        public static string Failed(SwitchKind k, ControlFail f)
        {
            string name = Label(k);
            if (k == SwitchKind.Dark)
                return f == ControlFail.NotAllowed ? "Windows did not let Forest Focus change dark mode" : "Dark mode did not change. Try again";
            switch (f)
            {
                case ControlFail.NotAllowed: return "Windows did not let Forest Focus switch " + name;
                case ControlFail.NotNow: return name + " cannot be switched right now";
                case ControlFail.HardwareOff: return name + " is off by airplane mode or a switch on the PC";
                case ControlFail.Missing: return "This PC has no " + name;
                default: return name + " did not change. Try again";
            }
        }

        /// <summary>The line under the power buttons when one did nothing.</summary>
        public static string PowerFailed(PowerKind k, ControlFail f)
        {
            switch (f)
            {
                case ControlFail.GameOpen: return GameOpen;
                case ControlFail.OtherUser: return "Someone else is signed in. Use the Start menu";
                case ControlFail.NotAllowed: return "Windows did not allow it";
                case ControlFail.NotNow: return "Windows is already restarting or shutting down";
            }
            switch (k)
            {
                case PowerKind.Lock: return "The PC did not lock";
                case PowerKind.Sleep: return "The PC did not go to sleep";
                case PowerKind.Restart: return "The PC did not restart";
                default: return "The PC did not shut down";
            }
        }

        /// <summary>InitiateShutdown's answer (a Windows error code) in our terms.</summary>
        public static ControlFail FromShutdownCode(uint code)
        {
            switch (code)
            {
                case 0: return ControlFail.None;                 // ERROR_SUCCESS
                case 5: return ControlFail.NotAllowed;           // ERROR_ACCESS_DENIED
                case 1115: return ControlFail.NotNow;            // ERROR_SHUTDOWN_IN_PROGRESS
                case 1190: return ControlFail.NotNow;            // ERROR_SHUTDOWN_IS_SCHEDULED
                case 1191: return ControlFail.OtherUser;         // ERROR_SHUTDOWN_USERS_LOGGED_ON
                default: return ControlFail.Failed;
            }
        }
    }
}
