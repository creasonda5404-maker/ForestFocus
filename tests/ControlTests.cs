using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        /// <summary>A stand-in for the real switches and buttons: writes down every call, changes nothing.</summary>
        private sealed class FakeControlHands : IControlHands
        {
            public readonly List<string> Calls = new List<string>();
            public ControlFail Answer = ControlFail.None;

            public Task<ControlFail> SetSwitch(SwitchKind kind, bool on)
            {
                Calls.Add("set " + ControlGate.Word(kind) + (on ? " on" : " off"));
                return Task.FromResult(Answer);
            }

            public Task<ControlFail> Power(PowerKind kind)
            {
                Calls.Add("power " + ControlGate.Word(kind));
                return Task.FromResult(Answer);
            }
        }

        private static NetAdapter Adapter(string name, string description, int type, bool up)
        {
            return new NetAdapter { Name = name, Description = description, Type = type, Up = up };
        }

        private static string Vpn(params NetAdapter[] list)
        {
            string tip;
            return VpnSign.Pick(list, out tip);
        }

        /// <summary>Unit tests of: quick switches and power buttons (Tools > PC).</summary>
        private static void ControlTests()
        {
            Run("control: the gate", () =>
            {
                Eq(ControlGate.ForSwitch(true), ControlVerdict.Dry, "a test run only writes a switch down");
                Eq(ControlGate.ForSwitch(false), ControlVerdict.Act, "the real app switches");
                Eq(ControlGate.ForPower(true, false), ControlVerdict.Dry, "a test run only writes a power button down");
                Eq(ControlGate.ForPower(false, false), ControlVerdict.Act, "the real app acts");
                Eq(ControlGate.ForPower(false, true), ControlVerdict.Refuse, "never while a game is open");
                Eq(ControlGate.ForPower(true, true), ControlVerdict.Refuse, "a test run with a game open refuses too");
                Eq(ControlGate.DryLine(SwitchKind.Wifi, false), "control dry wifi off", "dry line of a switch");
                Eq(ControlGate.DryLine(SwitchKind.Bluetooth, true), "control dry bt on", "dry line of Bluetooth");
                Eq(ControlGate.DryLine(SwitchKind.Dark, true), "control dry dark on", "dry line of dark mode");
                Eq(ControlGate.DryLine(PowerKind.ShutDown), "control dry shutdown", "dry line of a power button");
                Eq(ControlGate.RefusedLine(PowerKind.Restart), "control refused restart (game open)", "refused line");
            });

            Run("control: a test run never reaches the real hands", () =>
            {
                var hands = new FakeControlHands();
                var log = new List<string>();
                var desk = new ControlDesk(true, hands, log, ControlDemo.Parse("wifi:on,bt:off,dark:off").State);
                Eq(desk.Set(SwitchKind.Wifi, false).Result, ControlFail.None, "switch written down");
                Eq(desk.Set(SwitchKind.Bluetooth, true).Result, ControlFail.None, "Bluetooth written down");
                Eq(desk.Set(SwitchKind.Dark, true).Result, ControlFail.None, "dark mode written down");
                Eq(desk.Power(PowerKind.Lock, false).Result, ControlFail.None, "lock written down");
                Eq(desk.Power(PowerKind.Sleep, false).Result, ControlFail.None, "sleep written down");
                Eq(desk.Power(PowerKind.Restart, false).Result, ControlFail.None, "restart written down");
                Eq(desk.Power(PowerKind.ShutDown, false).Result, ControlFail.None, "shut down written down");
                Eq(desk.Power(PowerKind.Restart, true).Result, ControlFail.GameOpen, "refused with a game open");
                Eq(hands.Calls.Count, 0, "the hands were never called");
                Eq(string.Join(";", log.ToArray()), "control dry wifi off;control dry bt on;control dry dark on;control dry lock;control dry sleep;control dry restart;control dry shutdown;control refused restart (game open)", "every press is one dry line");
                Check(!desk.State.Wifi && desk.State.Bluetooth && desk.State.Dark, "the demo state follows the presses");
            });

            Run("control: the real app uses the hands, but never during a game", () =>
            {
                var hands = new FakeControlHands();
                var log = new List<string>();
                var desk = new ControlDesk(false, hands, log, new ControlState { HasWifi = true, Wifi = true });
                Eq(desk.Set(SwitchKind.Wifi, false).Result, ControlFail.None, "switched");
                Eq(desk.Power(PowerKind.Restart, true).Result, ControlFail.GameOpen, "refused with a game open");
                Eq(desk.Power(PowerKind.Lock, true).Result, ControlFail.GameOpen, "lock refused with a game open");
                Eq(desk.Power(PowerKind.Sleep, false).Result, ControlFail.None, "sleep acted");
                Eq(string.Join(";", hands.Calls.ToArray()), "set wifi off;power sleep", "exactly the allowed calls");
                Eq(log.Count, 0, "no dry lines outside a test run");
                Eq(desk.Set(SwitchKind.Bluetooth, true).Result, ControlFail.Missing, "a radio this PC lacks is not asked");
                Eq(hands.Calls.Count, 2, "still two calls");
                hands.Answer = ControlFail.HardwareOff;
                Eq(desk.Set(SwitchKind.Wifi, true).Result, ControlFail.HardwareOff, "the hands' failure comes back");
                Eq(new ControlDesk(false, null, null, null).Power(PowerKind.Lock, false).Result, ControlFail.Failed, "no hands: nothing happens");
            });

            Run("control: demo failures in a test run", () =>
            {
                var hands = new FakeControlHands();
                ControlDemo d = ControlDemo.Parse("fail:wifi/airplane,fail:bt/system,fail:dark");
                var desk = new ControlDesk(true, hands, new List<string>(), d.State);
                foreach (KeyValuePair<SwitchKind, ControlFail> f in d.Fails) desk.DemoFails[f.Key] = f.Value;
                Eq(desk.Set(SwitchKind.Wifi, false).Result, ControlFail.HardwareOff, "Wi-Fi fails as asked");
                Eq(desk.Set(SwitchKind.Bluetooth, false).Result, ControlFail.NotNow, "Bluetooth fails as asked");
                Eq(desk.Set(SwitchKind.Dark, false).Result, ControlFail.NotAllowed, "dark mode: denied when no reason is named");
                Check(desk.State.Wifi && desk.State.Bluetooth && desk.State.Dark, "a failed switch keeps its state");
                Eq(hands.Calls.Count, 0, "the hands were never called");
            });

            Run("control: the second press", () =>
            {
                var c = new PowerConfirm();
                Eq(c.Press(PowerKind.Lock, 0), PressResult.Act, "lock acts at once");
                Eq(c.Press(PowerKind.Restart, 1000), PressResult.Armed, "first press arms");
                Check(c.IsArmed(PowerKind.Restart, 1000), "restart waits");
                Check(!c.IsArmed(PowerKind.Sleep, 1000), "sleep does not");
                Eq(c.MsLeft(2000), 2000L, "two seconds left after one");
                Eq(c.Press(PowerKind.Restart, 1100), PressResult.Ignored, "a double-click does not act");
                Check(c.IsArmed(PowerKind.Restart, 1100), "and the first press still waits");
                Eq(c.Press(PowerKind.Restart, 2500), PressResult.Act, "second press inside 3 s acts");
                Check(!c.AnyArmed(2500), "nothing waits after acting");
                Eq(c.Press(PowerKind.ShutDown, 10000), PressResult.Armed, "arms again");
                Eq(c.Press(PowerKind.ShutDown, 13000), PressResult.Armed, "exactly 3 s later is too late: arms anew");
                Eq(c.Press(PowerKind.ShutDown, 13500), PressResult.Act, "then acts");
                Eq(c.Press(PowerKind.Sleep, 20000), PressResult.Armed, "sleep arms");
                Eq(c.Press(PowerKind.Restart, 20800), PressResult.Armed, "another button starts over with that one");
                Check(!c.IsArmed(PowerKind.Sleep, 20800), "sleep no longer waits");
                Eq(c.Press(PowerKind.Sleep, 21500), PressResult.Armed, "sleep must be pressed twice again");
                Eq(c.Press(PowerKind.Lock, 21900), PressResult.Act, "lock acts and clears the waiting one");
                Check(!c.AnyArmed(21900), "nothing waits after lock");
                Eq(c.Press(PowerKind.Sleep, 30000), PressResult.Armed, "arms");
                c.Reset();
                Eq(c.Press(PowerKind.Sleep, 30500), PressResult.Armed, "after a reset the next press only arms");
                Eq(c.MsLeft(40000), 0L, "nothing left after the window");
                Check(!c.AnyArmed(29000), "a clock before the press never counts as armed");
                Check(PowerConfirm.AsksTwice(PowerKind.Sleep) && PowerConfirm.AsksTwice(PowerKind.Restart) && PowerConfirm.AsksTwice(PowerKind.ShutDown) && !PowerConfirm.AsksTwice(PowerKind.Lock), "which buttons ask twice");
            });

            Run("control: a double-click is never a second press", () =>
            {
                Eq(new PowerConfirm().MinGap, 500L, "the usual double-click time");
                Eq(new PowerConfirm(200).MinGap, 500L, "never shorter than 500 ms, whatever Windows says");
                Eq(new PowerConfirm(700).MinGap, 700L, "a slower double-click set in Windows is followed");
                Eq(new PowerConfirm(5000).MinGap, 1000L, "at most 1 s, so a second press inside 3 s stays easy");
                var c = new PowerConfirm();
                Eq(c.Press(PowerKind.Restart, 0), PressResult.Armed, "first click arms");
                Eq(c.Press(PowerKind.Restart, 420), PressResult.Ignored, "a slow double-click (420 ms) does not restart");
                Eq(c.Press(PowerKind.Restart, 499), PressResult.Ignored, "nor a third click inside 500 ms");
                Check(c.IsArmed(PowerKind.Restart, 499), "the first click still waits");
                Eq(c.Press(PowerKind.Restart, 500), PressResult.Act, "a real second press acts");
                for (long t = 10000; t < 10480; t += 33) Check(c.Press(PowerKind.ShutDown, t) != PressResult.Act, "a key held down (every 33 ms) never shuts down: " + t);
                var slow = new PowerConfirm(700);
                Eq(slow.Press(PowerKind.Sleep, 0), PressResult.Armed, "arms");
                Eq(slow.Press(PowerKind.Sleep, 650), PressResult.Ignored, "inside this PC's double-click time");
                Eq(slow.Press(PowerKind.Sleep, 700), PressResult.Act, "then acts");
            });

            Run("control: Bluetooth off asks twice, on does not", () =>
            {
                Check(PowerConfirm.AsksTwice(SwitchKind.Bluetooth, false), "Bluetooth off asks twice");
                Check(!PowerConfirm.AsksTwice(SwitchKind.Bluetooth, true), "Bluetooth on is one press");
                Check(!PowerConfirm.AsksTwice(SwitchKind.Wifi, false) && !PowerConfirm.AsksTwice(SwitchKind.Wifi, true), "Wi-Fi is one press");
                Check(!PowerConfirm.AsksTwice(SwitchKind.Dark, false) && !PowerConfirm.AsksTwice(SwitchKind.Dark, true), "dark mode is one press");
                var c = new PowerConfirm();
                Eq(c.Press(SwitchKind.Bluetooth, false, 1000), PressResult.Armed, "first press only arms");
                Check(c.IsArmed(SwitchKind.Bluetooth, 1000) && !c.IsArmed(PowerKind.Restart, 1000), "Bluetooth waits, nothing else");
                Eq(c.Press(SwitchKind.Bluetooth, false, 1200), PressResult.Ignored, "a double-click does not turn it off");
                Eq(c.Press(SwitchKind.Bluetooth, false, 2000), PressResult.Act, "a second press inside 3 s does");
                Check(!c.AnyArmed(2000), "nothing waits afterwards");
                Eq(c.Press(SwitchKind.Bluetooth, true, 3000), PressResult.Act, "turning it on is one press");
                Eq(c.Press(SwitchKind.Bluetooth, false, 5000), PressResult.Armed, "arms");
                Eq(c.Press(SwitchKind.Bluetooth, false, 8000), PressResult.Armed, "3 s later it starts over");
                Eq(c.Press(SwitchKind.Wifi, false, 8600), PressResult.Act, "Wi-Fi acts at once");
                Check(!c.IsArmed(SwitchKind.Bluetooth, 8600), "and lets the waiting Bluetooth go");
                Eq(c.Press(SwitchKind.Bluetooth, false, 9000), PressResult.Armed, "arms");
                Eq(c.Press(SwitchKind.Bluetooth, true, 9600), PressResult.Act, "turned off elsewhere meanwhile: the press turns it on at once");
                Check(!c.AnyArmed(9600), "nothing waits");
                Eq(c.Press(PowerKind.Restart, 20000), PressResult.Armed, "restart waits");
                Eq(c.Press(SwitchKind.Bluetooth, false, 20800), PressResult.Armed, "Bluetooth off arms instead");
                Check(!c.IsArmed(PowerKind.Restart, 20800), "restart no longer waits");
                Eq(c.Press(PowerKind.Restart, 21500), PressResult.Armed, "restart must be pressed twice again");
                Eq(c.Press(SwitchKind.Bluetooth, false, 22100), PressResult.Armed, "and Bluetooth too");

                // the view's press, end to end in a test run: the first press writes nothing, the second one line
                var hands = new FakeControlHands();
                var log = new List<string>();
                var desk = new ControlDesk(true, hands, log, ControlDemo.Parse("bt:on").State);
                var v = new PowerConfirm();
                Func<SwitchKind, long, PressResult> press = (k, t) =>
                {
                    PressResult r = v.Press(k, !desk.State.On(k), t);
                    if (r == PressResult.Act) desk.Set(k, !desk.State.On(k)).Wait();
                    return r;
                };
                press(SwitchKind.Bluetooth, 0);
                Eq(log.Count, 0, "one press: Bluetooth stays on, nothing written");
                Check(desk.State.Bluetooth, "still on");
                press(SwitchKind.Bluetooth, 1000);
                Eq(string.Join(";", log.ToArray()), "control dry bt off", "second press: one dry line");
                press(SwitchKind.Bluetooth, 1600);
                Eq(string.Join(";", log.ToArray()), "control dry bt off;control dry bt on", "on again with one press");
                Eq(hands.Calls.Count, 0, "the real hands were never called");
            });

            Run("control: which adapter is a VPN", () =>
            {
                Check(VpnSign.IsVpn(Adapter("Work VPN", "WAN Miniport (IKEv2)", VpnSign.TypePpp, true)), "Windows' own VPN connection (Ppp)");
                Check(!VpnSign.IsVpn(Adapter("Work VPN", "WAN Miniport (IKEv2)", VpnSign.TypePpp, false)), "not while it is down");
                Check(VpnSign.IsVpn(Adapter("hide.me", "hide.me VPN", 53, true)), "hide.me by its name");
                Check(VpnSign.IsVpn(Adapter("Ethernet 3", "TAP-Windows Adapter V9", VpnSign.TypeEthernet, true)), "an OpenVPN TAP adapter");
                Check(VpnSign.IsVpn(Adapter("wg0", "WireGuard Tunnel", 53, true)), "a WireGuard tunnel");
                Check(VpnSign.IsVpn(Adapter("Proton", "Some tunnel", VpnSign.TypeTunnel, true)), "an unnamed tunnel");
                Check(!VpnSign.IsVpn(Adapter("Loopback Pseudo-Interface 1", "Software Loopback Interface 1", VpnSign.TypeLoopback, true)), "loopback is not");
                Check(!VpnSign.IsVpn(Adapter("vEthernet (Default Switch)", "Hyper-V Virtual Ethernet Adapter", VpnSign.TypeEthernet, true)), "a Hyper-V virtual switch is not");
                Check(!VpnSign.IsVpn(Adapter("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter #2", VpnSign.TypeEthernet, true)), "WSL is not");
                Check(!VpnSign.IsVpn(Adapter("Teredo Tunneling Pseudo-Interface", "Microsoft Teredo Tunneling Adapter", VpnSign.TypeTunnel, true)), "Teredo is not");
                Check(!VpnSign.IsVpn(Adapter("isatap.home", "Microsoft ISATAP Adapter", VpnSign.TypeTunnel, true)), "ISATAP is not");
                Check(!VpnSign.IsVpn(Adapter("Tailscale", "Tailscale Tunnel", 53, true)), "an always-on home network is not");
                Check(!VpnSign.IsVpn(Adapter("Radmin VPN", "Famatech Radmin VPN Ethernet Adapter", VpnSign.TypeEthernet, true)), "a game LAN is not, though it says VPN");
                Check(!VpnSign.IsVpn(Adapter("Ethernet 2", "Realtek PCIe 2.5GbE Family Controller", VpnSign.TypeEthernet, true)), "a real network card is not");
                Check(!VpnSign.IsVpn(Adapter("Wi-Fi", "Intel(R) Wi-Fi 6E AX211", VpnSign.TypeWireless, true)), "Wi-Fi is not");
                Check(!VpnSign.IsVpn(Adapter("Bluetooth Network Connection", "Bluetooth Device (Personal Area Network)", VpnSign.TypeEthernet, true)), "Bluetooth is not");
                Check(!VpnSign.IsVpn(Adapter("VirtualBox Host-Only Network", "VirtualBox Host-Only Ethernet Adapter", VpnSign.TypeEthernet, true)), "a virtual machine's network is not");
                Check(!VpnSign.IsVpn(null), "nothing is not");
            });

            Run("control: the word on the VPN sign", () =>
            {
                Eq(VpnSign.Label(Adapter("hide.me", "", 53, true)), "hide.me", "hide.me as it is");
                Eq(VpnSign.Label(Adapter("hide.me VPN", "", 53, true)), "hide.me", "one word");
                Eq(VpnSign.Label(Adapter("WireGuard Tunnel", "", 53, true)), "WireGuard", "WireGuard");
                Eq(VpnSign.Label(Adapter("Ethernet 3", "TAP-Windows Adapter V9", 6, true)), "VPN", "a generic name says VPN");
                Eq(VpnSign.Label(Adapter("Local Area Connection* 12", "hide.me VPN adapter", 6, true)), "hide.me", "a generic name with a known maker");
                Eq(VpnSign.Label(Adapter("Ethernet 4", "NordLynx Tunnel", 53, true)), "NordVPN", "NordLynx is NordVPN");
                Eq(VpnSign.Label(Adapter("ProtonVPN", "", 53, true)), "ProtonVPN", "one word stays");
                Eq(VpnSign.Label(Adapter("Supercalifragilistic VPN", "", 23, true)), "Supercalifr…", "a long word is cut to 12");
                Eq(VpnSign.Label(Adapter("OpenVPN_Data", "", 6, true)), "OpenVPN", "cut at an underscore");
                Eq(VpnSign.Label(Adapter("  ", "", 23, true)), "VPN", "an empty name says VPN");
                Check(VpnSign.Generic("Ethernet 3") && VpnSign.Generic("Local Area Connection* 12") && VpnSign.Generic("Wi-Fi 2") && !VpnSign.Generic("hide.me"), "generic names");
            });

            Run("control: picking the VPN to show", () =>
            {
                Eq(Vpn(), null, "no adapters: no sign");
                Eq(Vpn(Adapter("Ethernet 2", "Realtek", 6, true), Adapter("Tailscale", "Tailscale Tunnel", 53, true)), null, "this PC's adapters today: no sign");
                Eq(Vpn(Adapter("Ethernet 2", "Realtek", 6, true), Adapter("hide.me", "hide.me VPN", 53, true)), "hide.me", "hide.me connected");
                Eq(Vpn(Adapter("hide.me", "hide.me VPN", 53, false)), null, "hide.me installed but not connected");
                string tip;
                Eq(VpnSign.Pick(new List<NetAdapter> { Adapter("hide.me", "", 53, true), Adapter("Work VPN", "WAN Miniport", 23, true) }, out tip), "hide.me", "several VPNs: the first one");
                Eq(tip, "VPN connected: hide.me, Work", "the tooltip names all of them");
                VpnSign.Pick(new List<NetAdapter> { Adapter("hide.me", "", 53, true), Adapter("hide.me 2", "", 53, true) }, out tip);
                Eq(tip, "VPN connected: hide.me", "the same word once");
                VpnSign.Pick(null, out tip);
                Eq(tip, null, "no tooltip without a VPN");
            });

            Run("control: dark mode and the registry numbers", () =>
            {
                Eq(ThemeValues.From(0, 0), WindowsLook.Dark, "0 and 0 is dark");
                Eq(ThemeValues.From(1, 1), WindowsLook.Light, "1 and 1 is light");
                Eq(ThemeValues.From(1, 0), WindowsLook.Mixed, "light apps on dark Windows is mixed");
                Eq(ThemeValues.From(0, 1), WindowsLook.Mixed, "dark apps on light Windows is mixed");
                Eq(ThemeValues.From(null, null), WindowsLook.Light, "missing values are Windows' default: light");
                Eq(ThemeValues.From(0, null), WindowsLook.Mixed, "one missing value counts as light");
                Eq(ThemeValues.From(0L, "0"), WindowsLook.Dark, "a QWORD or a text number reads too");
                Eq(ThemeValues.Light("x"), (bool?)null, "text that is not a number");
                Eq(ThemeValues.Light(new byte[] { 0 }), (bool?)false, "a binary 0");
                Eq(ThemeValues.Light(new byte[] { 1, 0, 0, 0 }), (bool?)true, "a binary 1");
                Eq(ThemeValues.Light(new byte[0]), (bool?)null, "an empty binary value");
                Eq(ThemeValues.Light(new[] { "0" }), (bool?)null, "a list of texts is not a number");
                Eq(ThemeValues.Light(" 0 "), (bool?)false, "a text number with spaces");
                Eq(ThemeValues.Light(""), (bool?)null, "an empty text");
                Eq(ThemeValues.Light(-1), (bool?)true, "any number but 0 is light, as in Windows");
                Eq(ThemeValues.From(new[] { "0" }, 0), WindowsLook.Mixed, "an odd value counts as light");
                Eq(ThemeValues.ValueFor(true), 0, "dark mode on writes 0");
                Eq(ThemeValues.ValueFor(false), 1, "dark mode off writes 1");
                Eq(ThemeValues.AppsName + "," + ThemeValues.SystemName, "AppsUseLightTheme,SystemUsesLightTheme", "the two values");
                Eq(ThemeValues.Key, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "the key under HKCU");
                var st = new ControlState();
                ThemeValues.Apply(st, WindowsLook.Mixed);
                Check(!st.Dark && st.Mixed, "mixed shows as off");
                st.Set(SwitchKind.Dark, true);
                Check(st.Dark && !st.Mixed, "switching on makes it plainly dark");
            });

            Run("control: which radios are shown", () =>
            {
                var st = new ControlState();
                RadioRows.Apply(st, new List<KeyValuePair<SwitchKind, RadioMode>> { new KeyValuePair<SwitchKind, RadioMode>(SwitchKind.Wifi, RadioMode.On) });
                Check(st.HasWifi && st.Wifi && !st.HasBluetooth, "Wi-Fi only: no Bluetooth switch");
                RadioRows.Apply(st, new List<KeyValuePair<SwitchKind, RadioMode>>
                {
                    new KeyValuePair<SwitchKind, RadioMode>(SwitchKind.Wifi, RadioMode.Off),
                    new KeyValuePair<SwitchKind, RadioMode>(SwitchKind.Bluetooth, RadioMode.Blocked),
                });
                Check(st.HasWifi && !st.Wifi && !st.WifiBlocked, "Wi-Fi off");
                Check(st.HasBluetooth && !st.Bluetooth && st.BluetoothBlocked, "Bluetooth blocked by airplane mode");
                RadioRows.Apply(st, new List<KeyValuePair<SwitchKind, RadioMode>>
                {
                    new KeyValuePair<SwitchKind, RadioMode>(SwitchKind.Wifi, RadioMode.Off),
                    new KeyValuePair<SwitchKind, RadioMode>(SwitchKind.Wifi, RadioMode.On),
                });
                Check(st.Wifi && !st.WifiBlocked && !st.HasBluetooth, "two Wi-Fi cards: on when one is on");
                RadioRows.Apply(st, null);
                Check(!st.HasWifi && !st.HasBluetooth && !st.WifiBlocked, "no radios: neither is shown");
                Check(st.Has(SwitchKind.Dark), "dark mode is always there");
            });

            Run("control: the demo switch", () =>
            {
                ControlDemo d = ControlDemo.Parse(null);
                Check(d.State.HasWifi && d.State.Wifi && d.State.HasBluetooth && d.State.Bluetooth && d.State.Dark && d.State.Vpn == null && !d.Game, "without the switch: Wi-Fi, Bluetooth and dark mode on, no VPN");
                d = ControlDemo.Parse("wifi:on,bt:off,dark:on,vpn:hide.me");
                Check(d.State.Wifi && d.State.HasBluetooth && !d.State.Bluetooth && d.State.Dark, "the example of the brief");
                Eq(d.State.Vpn, "hide.me", "the VPN word");
                Eq(d.State.VpnTip, "VPN connected: hide.me", "the VPN tooltip");
                d = ControlDemo.Parse("bt:none, wifi:blocked ,dark:mixed,game:on");
                Check(!d.State.HasBluetooth, "no Bluetooth radio");
                Check(d.State.HasWifi && !d.State.Wifi && d.State.WifiBlocked, "Wi-Fi blocked");
                Check(!d.State.Dark && d.State.Mixed, "mixed");
                Check(d.Game, "a game is open");
                d = ControlDemo.Parse("vpn:WireGuard Tunnel,fail:wifi/airplane,fail:bt/error,fail:nonsense,junk,:x");
                Eq(d.State.Vpn, "WireGuard", "a long name becomes one word");
                Eq(d.Fails.Count, 2, "two failures, the unknown one ignored");
                Eq(d.Fails[SwitchKind.Wifi], ControlFail.HardwareOff, "airplane");
                Eq(d.Fails[SwitchKind.Bluetooth], ControlFail.Failed, "error");
                d = ControlDemo.Parse("WIFI:OFF,vpn:none");
                Check(d.State.HasWifi && !d.State.Wifi && d.State.Vpn == null, "case does not matter; none is no VPN");
            });

            Run("control: words", () =>
            {
                Eq(ControlWords.Label(SwitchKind.Wifi) + "|" + ControlWords.Label(SwitchKind.Bluetooth) + "|" + ControlWords.Label(SwitchKind.Dark), "Wi-Fi|Bluetooth|Dark mode", "switch labels");
                Eq(ControlWords.Label(PowerKind.Lock) + "|" + ControlWords.Label(PowerKind.Sleep) + "|" + ControlWords.Label(PowerKind.Restart) + "|" + ControlWords.Label(PowerKind.ShutDown), "Lock|Sleep|Restart|Shut down", "power labels");
                Eq(ControlWords.Failed(SwitchKind.Wifi, ControlFail.HardwareOff), "Wi-Fi is off by airplane mode or a switch on the PC", "airplane mode");
                Eq(ControlWords.Failed(SwitchKind.Bluetooth, ControlFail.NotAllowed), "Windows did not let Forest Focus switch Bluetooth", "denied");
                Eq(ControlWords.Failed(SwitchKind.Dark, ControlFail.Failed), "Dark mode did not change. Try again", "dark mode failed");
                Eq(ControlWords.PowerFailed(PowerKind.Restart, ControlFail.GameOpen), "Not while a game is open", "game open");
                Eq(ControlWords.PowerFailed(PowerKind.Sleep, ControlFail.Failed), "The PC did not go to sleep", "sleep failed");
                Eq(ControlWords.FromShutdownCode(0), ControlFail.None, "ERROR_SUCCESS");
                Eq(ControlWords.FromShutdownCode(5), ControlFail.NotAllowed, "ERROR_ACCESS_DENIED");
                Eq(ControlWords.FromShutdownCode(1191), ControlFail.OtherUser, "ERROR_SHUTDOWN_USERS_LOGGED_ON");
                Eq(ControlWords.FromShutdownCode(1115), ControlFail.NotNow, "ERROR_SHUTDOWN_IN_PROGRESS");
                Eq(ControlWords.FromShutdownCode(87), ControlFail.Failed, "anything else");
                var st = new ControlState { HasWifi = true, Wifi = true };
                Eq(ControlWords.Tip(SwitchKind.Wifi, st), "Wi-Fi is on. Click to turn it off.", "tooltip on");
                var bt = new ControlState { HasBluetooth = true, Bluetooth = true };
                Eq(ControlWords.Tip(SwitchKind.Bluetooth, bt), "Bluetooth is on. Press twice to turn it off.", "Bluetooth on says it asks twice");
                bt.Bluetooth = false;
                Eq(ControlWords.Tip(SwitchKind.Bluetooth, bt), "Bluetooth is off. Click to turn it on.", "Bluetooth off: one click");
                Eq(ControlWords.ArmedTip(SwitchKind.Bluetooth), "Press again within 3 seconds: Bluetooth off", "Bluetooth waiting");
                st.Mixed = true;
                Eq(ControlWords.Tip(SwitchKind.Dark, st), "Windows is partly dark. Click for dark mode everywhere.", "tooltip mixed");
                foreach (string s in new[] { ControlWords.PressAgain, ControlWords.GameOpen, ControlWords.Failed(SwitchKind.Wifi, ControlFail.NotNow), ControlWords.PowerFailed(PowerKind.ShutDown, ControlFail.OtherUser) })
                    Check(s.Length <= 52 && !s.Contains("!"), "short and calm: " + s);
            });

            Run("control: what the row shows, as one signature", () =>
            {
                ControlState a = ControlDemo.Parse("wifi:on,bt:off,vpn:hide.me").State;
                ControlState b = a.Copy();
                Eq(a.Signature(), b.Signature(), "a copy looks the same");
                b.Set(SwitchKind.Bluetooth, true);
                Check(a.Signature() != b.Signature(), "a change shows");
                Check(!a.Bluetooth, "the copy is its own");
            });
        }
    }
}
