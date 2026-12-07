using System;
using System.Collections.Generic;
using System.Linq;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        private static string Hex(byte[] b) { return b == null ? "null" : string.Join(" ", b.Select(x => x.ToString("X2"))); }

        private static byte[] Bytes(string hex) { return hex.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => Convert.ToByte(x, 16)).ToArray(); }

        private static byte[] Long(string hex)
        {
            var b = new byte[20];
            byte[] head = Bytes(hex);
            Array.Copy(head, b, head.Length);
            return b;
        }

        private static readonly HidTarget VoidStatus = new HidTarget { Vendor = 0x1B1C, Product = 0x0A55, UsagePage = 0xFFC5, Usage = 1, InputLength = 5, OutputLength = 20 };
        private static readonly HidTarget UnifyingShort = new HidTarget { Vendor = 0x046D, Product = 0xC52B, UsagePage = 0xFF00, Usage = 1, InputLength = 7, OutputLength = 7 };

        private static BatteryReading Void(string hex, out bool ok)
        {
            byte[] b = Bytes(hex);
            BatteryReading r;
            ok = CorsairVoid.Decode(b, b.Length, out r);
            return r;
        }

        private static void BatteryTests()
        {
            Run("battery: Corsair status report", () =>
            {
                bool ok;
                BatteryReading r = Void("64 00 4E B1 01", out ok);
                Check(ok && r.Connected && !r.Charging, "a normal report is read");
                Eq(r.Percent, 78, "its percent");
                r = Void("64 00 CE B1 01", out ok);
                Eq(r.Percent, 78, "the microphone-up bit is not part of the percent");
                r = Void("64 80 0C B1 02", out ok);
                Check(ok && r.Connected && r.Percent == 12, "state 2 (low) keeps the percent");
                r = Void("64 00 03 B1 03", out ok);
                Check(ok && r.Connected && r.Percent == 3, "state 3 (critical) keeps the percent");
                r = Void("64 00 64 B1 05", out ok);
                Check(ok && r.Connected && r.Charging, "charging");
                Eq(r.Percent, -1, "while charging no percent is given (it reads too high)");
                r = Void("64 00 64 B1 04", out ok);
                Check(ok && r.Charging && r.Percent == 100, "fully charged = 100 and plugged in");
                foreach (string c in new[] { "33", "34", "31", "26", "10" })
                {
                    r = Void("64 00 32 " + c + " 01", out ok);
                    Check(ok && !r.Connected && r.Percent == -1, "connection 0x" + c + " = not connected, no percent");
                }
                r = Void("64 00 32 B1 00", out ok);
                Check(ok && !r.Connected && r.Percent == -1, "state 0 = not connected");
                r = Void("64 00 32 B1 09", out ok);
                Check(ok && !r.Connected && r.Percent == -1, "a state nobody documented shows nothing");
                r = Void("64 00 7F B1 01", out ok);
                Eq(r.Percent, 100, "never more than 100");
                Void("64 00 4E B1", out ok);
                Check(!ok, "a report that is too short is not read");
                Void("66 01 02 03 04", out ok);
                Check(!ok, "another report ID (firmware) is not read");
                BatteryReading none;
                Check(!CorsairVoid.Decode(null, 5, out none), "nothing is not read");
                Check(!CorsairVoid.Decode(Bytes("64 00 4E B1 01"), 3, out none), "a short read of a long buffer is not read");
                Eq(CorsairVoid.NameOf(0x0A55), "Corsair Void Elite", "the receiver's product number names the headset");
                Eq(CorsairVoid.NameOf(0x0A14), "Corsair Void Pro", "a Void Pro receiver");
                Check(CorsairVoid.NameOf(0x0A56) == null, "a wired headset is not on the list");
                Check(!CorsairVoid.IsReceiver(0x046D, 0x0A55), "another vendor is not on the list");
            });

            Run("battery: the only message a Corsair receiver may get", () =>
            {
                byte[] ask = CorsairVoid.StatusRequest(20);
                Eq(Hex(ask), "C9 64 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00", "the status request, filled with zeros");
                Check(SendGate.Allows(VoidStatus, ask, null), "the status request is allowed");
                Check(CorsairVoid.StatusRequest(1) == null, "no request for a collection without room for it");
                byte[] m = CorsairVoid.StatusRequest(20); m[1] = 0x66;
                Check(!SendGate.Allows(VoidStatus, m, null), "C9 66 (firmware) is refused");
                m = CorsairVoid.StatusRequest(20); m[0] = 0xCA;
                Check(!SendGate.Allows(VoidStatus, m, null), "CA .. (plays a sound) is refused");
                m = CorsairVoid.StatusRequest(20); m[0] = 0xFF;
                Check(!SendGate.Allows(VoidStatus, m, null), "FF .. (sidetone) is refused");
                m = CorsairVoid.StatusRequest(20); m[0] = 0xC8;
                Check(!SendGate.Allows(VoidStatus, m, null), "C8 .. (lights) is refused");
                m = CorsairVoid.StatusRequest(20); m[2] = 1;
                Check(!SendGate.Allows(VoidStatus, m, null), "a status request with anything after it is refused");
                Check(!SendGate.Allows(VoidStatus, CorsairVoid.StatusRequest(21), null), "a longer message is refused");
                Check(!SendGate.Allows(VoidStatus, Bytes("C9 64"), null), "a shorter message is refused");
                Check(!SendGate.Allows(VoidStatus, new byte[0], null), "an empty message is refused");
                Check(!SendGate.Allows(VoidStatus, null, null), "nothing is refused");
                Check(!SendGate.Allows(null, ask, null), "no device is refused");
                var sidetone = new HidTarget { Vendor = 0x1B1C, Product = 0x0A55, UsagePage = 0xFF00, Usage = 1, InputLength = 64, OutputLength = 64 };
                Check(!SendGate.Allows(sidetone, CorsairVoid.StatusRequest(64), null), "the receiver's other vendor collection gets nothing");
                var media = new HidTarget { Vendor = 0x1B1C, Product = 0x0A55, UsagePage = 0x000C, Usage = 1, InputLength = 3, OutputLength = 0 };
                Check(!SendGate.Allows(media, ask, null), "the media-keys collection gets nothing");
                var wired = new HidTarget { Vendor = 0x1B1C, Product = 0x0A56, UsagePage = 0xFFC5, Usage = 1, InputLength = 5, OutputLength = 20 };
                Check(!SendGate.Allows(wired, ask, null), "a Corsair product that is not on the list gets nothing");
                var dongle = new HidTarget { Vendor = 0x3151, Product = 0x502E, UsagePage = 0xFFC5, Usage = 1, InputLength = 5, OutputLength = 20 };
                Check(!SendGate.Allows(dongle, ask, null), "the unknown dongle 3151:502E gets nothing");
                Check(!SendGate.Allows(dongle, Hidpp.AskConnection(), null), "... also no Logitech question");
                Eq(SendGate.Refusal(dongle, ask, null), "this device is not on the list", "and the reason says so");
            });

            Run("battery: Logitech questions, byte for byte", () =>
            {
                Eq(Hex(Hidpp.AskConnection()), "10 FF 81 02 00 00 00", "how many devices are connected");
                Eq(Hex(Hidpp.AskPairing(1)), "10 FF 83 B5 20 00 00", "what is paired in slot 1");
                Eq(Hex(Hidpp.AskPairing(6)), "10 FF 83 B5 25 00 00", "what is paired in slot 6");
                Eq(Hex(Hidpp.AskName(2)), "10 FF 83 B5 41 00 00", "the name of slot 2");
                Eq(Hex(Hidpp.AskProtocol(1)), "10 01 00 1C 00 00 5A", "which protocol (root feature, function 1, our software ID)");
                Eq(Hex(Hidpp.AskFeature(1, 0x1000)), "10 01 00 0C 10 00 00", "where is feature 0x1000");
                Eq(Hex(Hidpp.AskFeature(3, 0x1004)), "10 03 00 0C 10 04 00", "where is feature 0x1004");
                Eq(Hex(Hidpp.AskBattery(1, 7, 0x1000)), "10 01 07 0C 00 00 00", "feature 0x1000, function 0");
                Eq(Hex(Hidpp.AskBattery(1, 8, 0x1004)), "10 01 08 1C 00 00 00", "feature 0x1004, function 1");
                Eq(Hex(Hidpp.AskOldBattery(2, 0x0D)), "10 02 81 0D 00 00 00", "HID++ 1.0 battery charge register");
                Eq(Hex(Hidpp.AskOldBattery(2, 0x07)), "10 02 81 07 00 00 00", "HID++ 1.0 battery status register");
                Check(Hidpp.AskPairing(0) == null && Hidpp.AskPairing(7) == null && Hidpp.AskName(255) == null, "a slot out of range builds nothing");
                Check(Hidpp.AskProtocol(0) == null && Hidpp.AskProtocol(7) == null && Hidpp.AskProtocol(255) == null, "a device number out of range builds nothing");
                Check(Hidpp.AskFeature(1, 0x0001) == null && Hidpp.AskFeature(1, 0x1B04) == null, "only the battery features are looked up");
                Check(Hidpp.AskBattery(1, 0, 0x1000) == null && Hidpp.AskBattery(1, 0x80, 0x1000) == null, "an index that cannot be a feature builds nothing");
                Check(Hidpp.AskBattery(1, 5, 0x2201) == null, "another feature builds nothing");
                Check(Hidpp.AskOldBattery(1, 0x00) == null && Hidpp.AskOldBattery(1, 0x63) == null, "another register builds nothing");
            });

            Run("battery: the allow-list for a Logitech receiver", () =>
            {
                var f = new HidppFeatures();
                f.Learn(1, 7, 0x1000);
                f.Learn(2, 8, 0x1004);
                foreach (byte[] ok in new[] { Hidpp.AskConnection(), Hidpp.AskPairing(1), Hidpp.AskPairing(6), Hidpp.AskName(1), Hidpp.AskName(6), Hidpp.AskProtocol(1), Hidpp.AskProtocol(6),
                    Hidpp.AskFeature(1, 0x1000), Hidpp.AskFeature(6, 0x1004), Hidpp.AskBattery(1, 7, 0x1000), Hidpp.AskBattery(2, 8, 0x1004), Hidpp.AskOldBattery(3, 0x0D), Hidpp.AskOldBattery(3, 0x07) })
                    Check(SendGate.Allows(UnifyingShort, ok, f), "allowed: " + Hex(ok));
                string[] refused =
                {
                    "10 FF 80 02 00 00 00", // SET short register
                    "10 FF 80 00 00 09 00", // SET the notification flags
                    "10 FF 82 B5 20 00 00", // SET long register
                    "10 FF 80 B2 01 00 00", // open pairing
                    "10 FF 81 00 00 00 00", // a register that is not on the list
                    "10 FF 81 B2 00 00 00", // the pairing register
                    "10 FF 81 02 02 00 00", // the connection register with a parameter
                    "10 FF 83 B5 03 00 00", // receiver information: not needed, so not allowed
                    "10 FF 83 B5 26 00 00", // a slot that does not exist
                    "10 FF 83 B5 30 00 00", // extended pairing information: not needed
                    "10 FF 83 B5 20 01 00", // a pairing question with something after it
                    "10 FF 00 1C 00 00 5A", // a feature call to the receiver
                    "10 01 80 0D 00 00 00", // SET register on a device
                    "10 01 82 0D 00 00 00", // SET long register on a device
                    "10 01 81 63 00 00 00", // another register of a device (mouse DPI)
                    "10 01 81 0D 01 00 00", // a battery register with a parameter
                    "10 01 83 B5 20 00 00", // a long register of a device
                    "10 00 00 1C 00 00 5A", // device number 0
                    "10 07 00 1C 00 00 5A", // device number 7
                    "10 01 00 1B 00 00 5A", // another program's software ID
                    "10 01 00 0C 00 01 00", // looking up a feature that is not a battery
                    "10 01 00 0C 22 01 00", // looking up the DPI feature
                    "10 01 00 0C 10 00 01", // a lookup with something after it
                    "10 01 00 2C 00 00 00", // a root function that does not exist
                    "10 01 00 1C 01 00 5A", // the protocol question with a parameter
                    "10 01 00 0C 10 01 00", // looking up the battery voltage feature: not read, so not asked
                    "10 01 00 0C 00 05 00", // looking up the name feature: the receiver tells the name
                    "10 01 07 1C 00 00 00", // function 1 of feature 0x1000
                    "10 01 07 0C 01 00 00", // the battery question with a parameter
                    "10 02 08 0C 00 00 00", // function 0 of feature 0x1004 is not needed
                    "10 02 08 2C 00 00 00", // function 2 of feature 0x1004
                    "10 01 08 1C 00 00 00", // an index this device never told us
                    "10 02 07 0C 00 00 00", // ... the other device's index
                    "10 01 05 0C 00 00 00", // an unknown index
                    "11 01 07 0C 00 00 00", // the long report ID in a short message
                    "12 01 07 0C 00 00 00", // a report ID that is not HID++
                    "10 01 07 0C 00 00",    // too short
                    "10 01 07 0C 00 00 00 00", // too long
                };
                foreach (string r in refused) Check(!SendGate.Allows(UnifyingShort, Bytes(r), f), "refused: " + r);
                Check(!SendGate.Allows(UnifyingShort, Long("11 01 07 0C"), f), "a long message is refused");
                Check(!SendGate.Allows(UnifyingShort, Hidpp.AskBattery(1, 7, 0x1000), null), "without what the device told us no feature is called");
                var longCol = new HidTarget { Vendor = 0x046D, Product = 0xC52B, UsagePage = 0xFF00, Usage = 2, InputLength = 20, OutputLength = 20 };
                Check(!SendGate.Allows(longCol, Hidpp.AskConnection(), f), "nothing is sent on the long collection");
                var keyboard = new HidTarget { Vendor = 0x046D, Product = 0xC52B, UsagePage = 0x0001, Usage = 6, InputLength = 9, OutputLength = 2 };
                Check(!SendGate.Allows(keyboard, Hidpp.AskConnection(), f), "the keyboard collection gets nothing");
                var bolt = new HidTarget { Vendor = 0x046D, Product = 0xC548, UsagePage = 0xFF00, Usage = 1, InputLength = 7, OutputLength = 7 };
                Check(!SendGate.Allows(bolt, Hidpp.AskConnection(), f), "a receiver that is not on the list gets nothing");
                Check(!SendGate.Allows(VoidStatus, Hidpp.AskConnection(), f), "a Logitech question never goes to the headset");
                Check(!SendGate.Allows(UnifyingShort, CorsairVoid.StatusRequest(7), f), "the headset's request never goes to the receiver");
                f.Forget(1);
                Check(!SendGate.Allows(UnifyingShort, Hidpp.AskBattery(1, 7, 0x1000), f), "a forgotten device's index is not called any more");
                Check(SendGate.Allows(UnifyingShort, Hidpp.AskBattery(2, 8, 0x1004), f), "... the other device's still is");
                f.Learn(1, 0x80, 0x1000);
                Eq(f.At(1, 0x80), 0, "an index that would look like a register command is never learned");
            });

            Run("battery: matching Logitech answers to questions", () =>
            {
                byte[] q = Hidpp.AskBattery(1, 7, 0x1000);
                HidppAnswer a = Hidpp.Match(q, Long("11 01 07 0C 5A 32 00"), 20);
                Check(a.Kind == HidppAnswerKind.Data && a.Data.Length == 16 && a.Data[0] == 0x5A, "the long answer to our question");
                a = Hidpp.Match(q, Bytes("10 01 07 0C 5A 32 00"), 7);
                Check(a.Kind == HidppAnswerKind.Data && a.Data.Length == 3, "a short answer is fine too");
                Eq(Hidpp.Match(q, Long("11 01 07 0B 5A 32 00"), 20).Kind, HidppAnswerKind.None, "an answer for another program's software ID is ignored");
                Eq(Hidpp.Match(q, Long("11 01 07 00 5A 32 00"), 20).Kind, HidppAnswerKind.None, "an event (software ID 0) is not an answer");
                Eq(Hidpp.Match(q, Long("11 02 07 0C 5A 32 00"), 20).Kind, HidppAnswerKind.None, "another device's answer is ignored");
                Eq(Hidpp.Match(q, Long("11 01 08 0C 5A 32 00"), 20).Kind, HidppAnswerKind.None, "another feature's answer is ignored");
                Eq(Hidpp.Match(q, Long("11 01 07 1C 5A 32 00"), 20).Kind, HidppAnswerKind.None, "another function's answer is ignored");
                Eq(Hidpp.Match(q, Long("11 01 07 0C 5A 32 00"), 7).Kind, HidppAnswerKind.None, "a long report that came in short is ignored");
                Eq(Hidpp.Match(q, Bytes("20 01 07 0C 5A 32 00"), 7).Kind, HidppAnswerKind.None, "a report that is not HID++ is ignored");
                Eq(Hidpp.Match(q, null, 0).Kind, HidppAnswerKind.None, "nothing is ignored");
                a = Hidpp.Match(q, Long("11 01 FF 07 0C 05"), 20);
                Check(a.Kind == HidppAnswerKind.Error && a.Error == 5 && !a.OldProtocol, "the HID++ 2.0 error form");
                Eq(Hidpp.Match(q, Long("11 01 FF 07 0B 05"), 20).Kind, HidppAnswerKind.None, "another program's error is ignored");
                a = Hidpp.Match(q, Bytes("10 01 8F 07 0C 09 00"), 7);
                Check(a.Kind == HidppAnswerKind.Error && a.Error == 9 && a.OldProtocol && Hidpp.MeansAsleep(a), "the HID++ 1.0 error form: resource error = asleep");
                Check(!Hidpp.MeansAsleep(Hidpp.Match(q, Long("11 01 FF 07 0C 09"), 20)), "code 9 in the 2.0 form means 'unsupported', not asleep");
                Check(!Hidpp.MeansAsleep(Hidpp.Match(q, Long("11 01 07 0C 5A 32 00"), 20)) && !Hidpp.MeansAsleep(Hidpp.Match(q, null, 0)), "data or no answer is not the 'asleep' error");
                byte[] ping = Hidpp.AskProtocol(2);
                a = Hidpp.Match(ping, Bytes("10 02 8F 00 1C 01 00"), 7);
                Check(Hidpp.MeansOldProtocol(a), "a HID++ 1.0 device answers the ping with 'invalid sub-ID'");
                Check(!Hidpp.MeansAsleep(a), "... which does not mean asleep");
                Check(!Hidpp.MeansOldProtocol(Hidpp.Match(ping, Long("11 02 FF 00 1C 01"), 20)), "code 1 in the 2.0 form is not that answer");
                a = Hidpp.Match(ping, Long("11 02 00 1C 04 05 5A"), 20);
                Check(a.Kind == HidppAnswerKind.Data && Hidpp.ProtocolMajor(a.Data) == 4, "the ping's answer tells the protocol");
                a = Hidpp.Match(ping, Bytes("10 02 8F 00 1C 08 00"), 7);
                Check(Hidpp.MeansAsleep(a) && !Hidpp.MeansOldProtocol(a), "unknown device = asleep or off");
                Check(Hidpp.MeansAsleep(Hidpp.Match(ping, Bytes("10 02 8F 00 1C 04 00"), 7)), "connection request failed = out of reach");
                Check(!Hidpp.MeansAsleep(Hidpp.Match(ping, Bytes("10 02 8F 00 1C 07 00"), 7)), "'busy' is not asleep");
                a = Hidpp.Match(Hidpp.AskFeature(1, 0x1000), Long("11 01 00 0C 07 00 00"), 20);
                Check(a.Kind == HidppAnswerKind.Data && Hidpp.FeatureIndex(a.Data) == 7, "the index of a feature");
                Eq(Hidpp.FeatureIndex(Bytes("00 00 00")), 0, "index 0 = the device does not have it");
                Eq(Hidpp.FeatureIndex(Bytes("80 00 00")), 0, "an index that would look like a register command is not used");
                byte[] reg = Hidpp.AskOldBattery(3, 0x0D);
                a = Hidpp.Match(reg, Bytes("10 03 81 0D 41 00 30"), 7);
                Check(a.Kind == HidppAnswerKind.Data && a.Data[0] == 0x41, "a register's answer");
                Eq(Hidpp.Match(reg, Bytes("10 03 81 07 41 00 30"), 7).Kind, HidppAnswerKind.None, "another register's answer is ignored");
                a = Hidpp.Match(reg, Bytes("10 03 8F 81 0D 02 00"), 7);
                Check(a.Kind == HidppAnswerKind.Error && a.Error == 2, "a register's error");
                Eq(Hidpp.Match(reg, Long("11 03 FF 81 0D 02"), 20).Kind, HidppAnswerKind.None, "a 2.0 error is not the answer to a register question");
            });

            Run("battery: the receiver's answers", () =>
            {
                HidppAnswer a = Hidpp.Match(Hidpp.AskConnection(), Bytes("10 FF 81 02 00 02 00"), 7);
                Check(a.Kind == HidppAnswerKind.Data && Hidpp.ConnectionCount(a.Data) == 2, "the count of connected devices");
                Eq(Hidpp.ConnectionCount(null), -1, "no answer, no count");
                byte[] q = Hidpp.AskPairing(1);
                a = Hidpp.Match(q, Long("11 FF 83 B5 20 08 08 40 82 04 02 02 00 00 00 00 00 00 00 00"), 20);
                int wpid; string kind;
                Check(a.Kind == HidppAnswerKind.Data && Hidpp.Pairing(a.Data, out wpid, out kind) && wpid == 0x4082 && kind == "Mouse", "slot 1: a mouse and its wireless number");
                Eq(Hidpp.Match(q, Long("11 FF 83 B5 21 08 08 40 82 04 02 01"), 20).Kind, HidppAnswerKind.None, "the answer about another slot is ignored");
                a = Hidpp.Match(Hidpp.AskPairing(2), Long("11 FF 83 B5 21 08 14 40 5E 04 02 01"), 20);
                Check(Hidpp.Pairing(a.Data, out wpid, out kind) && kind == "Keyboard" && wpid == 0x405E, "slot 2: a keyboard");
                Check(Hidpp.Pairing(Bytes("20 08 08 40 82 04 02 08"), out wpid, out kind) && kind == "Mouse", "a trackball is shown as a mouse");
                Check(Hidpp.Pairing(Bytes("20 08 08 40 82 04 02 04"), out wpid, out kind) && kind == "Other", "a presenter is 'Other'");
                Check(!Hidpp.Pairing(Bytes("20 08 08"), out wpid, out kind), "a pairing answer that is too short is not read");
                a = Hidpp.Match(Hidpp.AskName(1), Long("11 FF 83 B5 40 0B 4D 58 20 4D 61 73 74 65 72 20 33 00 00 00"), 20);
                Check(a.Kind == HidppAnswerKind.Data, "the name answer matches");
                Eq(Hidpp.DeviceName(a.Data), "MX Master 3", "the name");
                Eq(Hidpp.DeviceName(Bytes("40 30 4D 58")), "MX", "a length that is longer than the answer does not read past it");
                Eq(Hidpp.DeviceName(Bytes("40 03 4D 01 58")), "MX", "letters that cannot be printed are left out");
                Eq(Hidpp.DeviceName(null), "", "no answer, no name");
                a = Hidpp.Match(Hidpp.AskPairing(3), Bytes("10 FF 8F 83 B5 03 00"), 7);
                Check(a.Kind == HidppAnswerKind.Error && a.Error == 3, "an empty slot answers with an error");
                bool up;
                Eq(Hidpp.ConnectionEvent(Bytes("10 02 41 04 A1 5E 40"), 7, out up), 2, "the receiver announces device 2");
                Check(up, "... its link is up");
                Eq(Hidpp.ConnectionEvent(Bytes("10 02 41 04 61 5E 40"), 7, out up), 2, "the receiver announces device 2 again");
                Check(!up, "... its link is down");
                Eq(Hidpp.ConnectionEvent(Bytes("10 FF 41 04 A1 5E 40"), 7, out up), 0, "not a paired device's number");
                Eq(Hidpp.ConnectionEvent(Bytes("10 02 4A 04 A1 5E 40"), 7, out up), 0, "another message");
                Check(Hidpp.IsReceiver(0x046D, 0xC52B) && !Hidpp.IsReceiver(0x046D, 0xC548) && !Hidpp.IsReceiver(0x1B1C, 0xC52B), "only the Unifying receiver is on the list");
                Check(Hidpp.IsShortCollection(UnifyingShort), "the short collection is recognised by what Windows tells");
                Check(Hidpp.IsHidppPath(@"\\?\hid#vid_046d&pid_c52b&mi_02&col01#7&1a2b3c4d&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}"), "the receiver's HID++ interface may be looked at");
                Check(Hidpp.IsHidppPath(@"\\?\HID#VID_046D&PID_C52B&MI_02&Col02#7&1a2b3c4d&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}"), "... however Windows spells it");
                Check(!Hidpp.IsHidppPath(@"\\?\hid#vid_046d&pid_c52b&mi_01&col01#7&2b3c4d5e&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}"), "the receiver's mouse interface is never opened");
                Check(!Hidpp.IsHidppPath(@"\\?\hid#vid_046d&pid_c52b&mi_00#7&3c4d5e6f&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}\kbd"), "... nor its keyboard interface");
                Check(!Hidpp.IsHidppPath(null) && !Hidpp.IsHidppPath(""), "no path, no interface");
                Check(!Hidpp.IsShortCollection(new HidTarget { Vendor = 0x046D, Product = 0xC52B, UsagePage = 0xFF00, Usage = 4, InputLength = 32, OutputLength = 32 }), "the third vendor collection is not used");
            });

            Run("battery: decoding Logitech levels", () =>
            {
                BatteryReading r;
                Check(Hidpp.DecodeBattery(Bytes("5A 32 00"), out r) && r.Percent == 90 && !r.Charging && r.Connected, "0x1000: 90%, in use");
                Check(Hidpp.DecodeBattery(Bytes("32 14 01"), out r) && r.Percent == 50 && r.Charging, "0x1000: recharging");
                Check(Hidpp.DecodeBattery(Bytes("5A 32 03"), out r) && r.Percent == 100 && r.Charging, "0x1000: charge complete = 100 and plugged in");
                Check(Hidpp.DecodeBattery(Bytes("00 00 00"), out r) && r.Percent == -1, "0x1000: level 0 means the device did not tell");
                Check(Hidpp.DecodeBattery(Bytes("32 14 05"), out r) && r.Percent == -1 && !r.Charging, "0x1000: an invalid battery shows no level");
                Check(!Hidpp.DecodeBattery(Bytes("C8 14 00"), out r), "0x1000: more than 100 is not read");
                Check(Hidpp.DecodeBattery(Bytes("32 14 07"), out r) && r.Percent == -1 && !r.Charging, "0x1000: a charging error shows no level and is not charging");
                Check(!Hidpp.DecodeBattery(Bytes("32 14 09"), out r), "0x1000: a status nobody documented is not read");
                Check(!Hidpp.DecodeBattery(Bytes("32 14"), out r), "0x1000: too short is not read");
                Check(Hidpp.DecodeUnified(Bytes("41 04 00 00"), out r) && r.Percent == 65 && !r.Charging, "0x1004: 65%, in use");
                Check(Hidpp.DecodeUnified(Bytes("0C 02 01 01"), out r) && r.Percent == 12 && r.Charging, "0x1004: 12%, charging");
                Check(Hidpp.DecodeUnified(Bytes("00 08 00 00"), out r) && r.Percent == -1 && r.Level == "Full", "0x1004: no percent, level 'full'");
                Check(Hidpp.DecodeUnified(Bytes("00 04 00 00"), out r) && r.Level == "Medium", "0x1004: level 'good'");
                Check(Hidpp.DecodeUnified(Bytes("00 02 00 00"), out r) && r.Level == "Low", "0x1004: level 'low'");
                Check(Hidpp.DecodeUnified(Bytes("00 01 00 00"), out r) && r.Level == "Low", "0x1004: level 'critical'");
                Check(Hidpp.DecodeUnified(Bytes("28 04 02 01"), out r) && r.Percent == 40 && r.Charging, "0x1004: charging slowly is charging");
                Check(Hidpp.DecodeUnified(Bytes("62 08 03 01"), out r) && r.Percent == 100 && r.Charging, "0x1004: charging complete = 100 and plugged in");
                Check(Hidpp.DecodeUnified(Bytes("0C 02 04 01"), out r) && r.Percent == 12 && !r.Charging, "0x1004: a charging error is not charging, so 12% still counts as low");
                Check(!Hidpp.DecodeUnified(Bytes("FF 04 00 00"), out r) && !Hidpp.DecodeUnified(Bytes("41"), out r), "0x1004: nonsense is not read");
                Check(Hidpp.DecodeRegister(0x0D, Bytes("41 00 30"), out r) && r.Percent == 65 && !r.Charging, "register 0x0D: 65%, in use");
                Check(Hidpp.DecodeRegister(0x0D, Bytes("41 00 50"), out r) && r.Percent == 65 && r.Charging, "register 0x0D: recharging");
                Check(Hidpp.DecodeRegister(0x0D, Bytes("5F 00 90"), out r) && r.Percent == 100 && r.Charging, "register 0x0D: full on the charger");
                Check(!Hidpp.DecodeRegister(0x0D, Bytes("F0 00 30"), out r), "register 0x0D: more than 100 is not read");
                Check(Hidpp.DecodeRegister(0x07, Bytes("07 00 00"), out r) && r.Level == "Full" && r.Percent == -1 && !r.Charging, "register 0x07: full");
                Check(Hidpp.DecodeRegister(0x07, Bytes("05 00 00"), out r) && r.Level == "Medium", "register 0x07: good");
                Check(Hidpp.DecodeRegister(0x07, Bytes("03 00 00"), out r) && r.Level == "Low", "register 0x07: low");
                Check(Hidpp.DecodeRegister(0x07, Bytes("01 00 00"), out r) && r.Level == "Low", "register 0x07: critical");
                Check(Hidpp.DecodeRegister(0x07, Bytes("05 21 00"), out r) && r.Charging && r.Level == "Medium", "register 0x07: recharging");
                Check(Hidpp.DecodeRegister(0x07, Bytes("07 22 00"), out r) && r.Charging && r.Percent == 100, "register 0x07: full on the charger");
                Check(!Hidpp.DecodeRegister(0x07, Bytes("09 00 00"), out r), "register 0x07: a level nobody documented is not read");
                Check(!Hidpp.DecodeRegister(0x63, Bytes("05 00 00"), out r), "another register is not read");
                var f = new HidppFeatures();
                f.Learn(1, 7, 0x1000);
                f.Learn(2, 8, 0x1004);
                Eq(Hidpp.BatteryEvent(Long("11 01 07 00 1E 0A 00"), 20, f, out r), 1, "a 0x1000 event from device 1");
                Eq(r.Percent, 30, "... with its level");
                Eq(Hidpp.BatteryEvent(Long("11 02 08 00 0A 02 00 00"), 20, f, out r), 2, "a 0x1004 event from device 2");
                Eq(r.Percent, 10, "... with its level");
                Eq(Hidpp.BatteryEvent(Long("11 01 07 0B 1E 0A 00"), 20, f, out r), 0, "an answer to another program is not an event");
                Eq(Hidpp.BatteryEvent(Long("11 01 09 00 1E 0A 00"), 20, f, out r), 0, "an event of another feature is ignored");
                Eq(Hidpp.BatteryEvent(Long("11 FF 07 00 1E 0A 00"), 20, f, out r), 0, "nothing from the receiver's own number");
                Eq(Hidpp.BatteryEvent(Bytes("10 03 0D 41 00 30 00"), 7, f, out r), 3, "a HID++ 1.0 battery notification");
                Eq(r.Percent, 65, "... with its level");
                Eq(Hidpp.BatteryEvent(Bytes("10 03 41 04 A1 5E 40"), 7, f, out r), 0, "a connection message is not a battery message");
            });

            Run("battery: low, once per drop", () =>
            {
                var m = new LowMemory();
                var d = new BatteryDevice { Id = "a", Kind = "Mouse", Name = "MX Master 3", Percent = 40 };
                Check(!m.Update(d, 15), "40% is not low");
                d.Percent = 16; Check(!m.Update(d, 15), "16% is not low at a limit of 15");
                d.Percent = 15; Check(m.Update(d, 15), "15% crosses the limit: say it");
                d.Percent = 14; Check(!m.Update(d, 15), "not again while it stays low");
                d.Percent = 3; Check(!m.Update(d, 15), "... however low it gets");
                d.Percent = 17; Check(!m.Update(d, 15), "a little above the limit changes nothing");
                d.Percent = 15; Check(!m.Update(d, 15), "... so dropping back is not a new drop");
                d.Percent = 19; m.Update(d, 15);
                d.Percent = 14; Check(!m.Update(d, 15), "4 points above the limit is not enough either");
                d.Percent = 20; Check(!m.Update(d, 15), "5 points above the limit ends the drop");
                d.Percent = 15; Check(m.Update(d, 15), "the next drop is said again");
                d.Charging = true; d.Percent = 14; Check(!m.Update(d, 15), "never while charging");
                d.Charging = false; Check(m.Update(d, 15), "after charging a low level is said again");
                d.Percent = -1; Check(!m.Update(d, 15), "never for an unknown level");
                d.Percent = 14; Check(!m.Update(d, 15), "... and an unknown level in between does not start a new drop");
                d.Connected = false; d.Percent = 10; Check(!m.Update(d, 15), "never for a device that is off");
                var e = new BatteryDevice { Id = "b", Kind = "Headset", Percent = 25 };
                Check(m.Update(e, 30), "the limit setting is respected: 25% is low at a limit of 30");
                Check(!new LowMemory().Update(e, 15), "... and not at 15");
                var first = new BatteryDevice { Id = "c", Kind = "Mouse", Percent = 9 };
                var m2 = new LowMemory();
                Check(m2.Update(first, 15), "a device that is already low when it is first seen is said once");
                Check(!m2.Update(first, 15), "... once");
                m2.Forget("c");
                Check(m2.Update(first, 15), "a device that was unplugged starts fresh");
                var pad = new BatteryDevice { Id = "x", Kind = "Controller", Name = "Xbox controller", Level = "Medium" };
                var m3 = new LowMemory();
                Check(!m3.Update(pad, 15), "a controller at 'Medium' is not low");
                pad.Level = "Low"; Check(m3.Update(pad, 15), "'Low' is");
                pad.Level = "Empty"; Check(!m3.Update(pad, 15), "'Empty' right after is the same drop");
                pad.Level = "Full"; m3.Update(pad, 15);
                pad.Level = "Empty"; Check(m3.Update(pad, 15), "after 'Full' a new drop is said again");
                var reading = new BatteryDevice { Id = "r", Kind = "Mouse", Percent = 5, Reading = true };
                Check(!new LowMemory().Update(reading, 15), "nothing before the first answer");
                Check(!new LowMemory().Update(null, 15) && !new LowMemory().Update(new BatteryDevice { Percent = 5 }, 15), "nothing without a device or an id");
            });

            Run("battery: words, icons and order of the PC view", () =>
            {
                DateTime now = new DateTime(2026, 12, 4, 15, 30, 0, DateTimeKind.Utc);
                var head = new BatteryDevice { Id = "h", Kind = "Headset", Name = "Corsair Void Elite", Percent = 78, ReadUtc = now.AddMinutes(-2) };
                Eq(BatteryText.Value(head), "78%", "the value");
                Eq(BatteryText.State(head, 15), "", "no word at a normal level");
                Eq(BatteryText.Glyph(head), "", "the battery icon for 78%");
                Eq(BatteryText.KindGlyph(head), "", "the headset icon");
                Eq(BatteryText.Tip(head, 15, now), "Corsair Void Elite · headset · 78% · checked 2 min ago", "the tooltip");
                var mouse = new BatteryDevice { Id = "m", Kind = "Mouse", Name = "MX Master 3", Percent = 12, ReadUtc = now };
                Eq(BatteryText.State(mouse, 15), "low", "low");
                Eq(BatteryText.Glyph(mouse), "", "a nearly empty battery");
                Eq(BatteryText.Tip(mouse, 15, now), "MX Master 3 · mouse · 12% · low: charge it soon", "the tooltip of a low device");
                var charging = new BatteryDevice { Id = "c", Kind = "Headset", Name = "Corsair Void Elite", Charging = true };
                Eq(BatteryText.Value(charging), "Charging", "charging without a level");
                Eq(BatteryText.State(charging, 15), "", "... needs no second word");
                Eq(BatteryText.Glyph(charging), "", "... and the empty battery with a bolt");
                Eq(BatteryText.Tip(charging, 15, now), "Corsair Void Elite · headset · charging", "... and its tooltip");
                Check(!BatteryText.IsLow(charging, 15), "a charging device is never low");
                var known = new BatteryDevice { Id = "k", Kind = "Mouse", Name = "MX Master 3", Percent = 64, Charging = true };
                Eq(BatteryText.Value(known) + " " + BatteryText.State(known, 15), "64% charging", "charging with a level");
                Eq(BatteryText.Glyph(known), "", "the charging icon for that level");
                var full = new BatteryDevice { Id = "f", Kind = "Headset", Name = "Corsair Void Elite", Percent = 100, Charging = true };
                Eq(BatteryText.Value(full) + " " + BatteryText.State(full, 15), "100% charged", "full and plugged in");
                Eq(BatteryText.Glyph(full), "", "the full charging icon");
                var asleep = new BatteryDevice { Id = "s", Kind = "Mouse", Name = "MX Master 3", Percent = 82, Connected = false, ReadUtc = now.AddHours(-2) };
                Eq(BatteryText.Value(asleep) + " " + BatteryText.State(asleep, 15), "82% asleep", "an asleep mouse keeps its last level");
                Eq(BatteryText.Tip(asleep, 15, now), "MX Master 3 is asleep or switched off. Last level 82%, 2 h ago.", "... and says how old it is");
                var off = new BatteryDevice { Id = "o", Kind = "Headset", Name = "Corsair Void Elite", Connected = false };
                Eq(BatteryText.Value(off) + " " + BatteryText.State(off, 15), "– off", "a headset that is off, level not known");
                Eq(BatteryText.Glyph(off), "", "the 'not known' battery");
                Eq(BatteryText.Tip(off, 15, now), "Corsair Void Elite is asleep or switched off. Its level shows when it wakes up.", "... and its tooltip");
                var offLow = new BatteryDevice { Id = "ol", Kind = "Mouse", Percent = 5, Connected = false };
                Check(!BatteryText.IsLow(offLow, 15) && BatteryText.State(offLow, 15) == "asleep", "a device that is off is not 'low'");
                var wait = new BatteryDevice { Id = "w", Kind = "Keyboard", Name = "K850", Reading = true };
                Eq(BatteryText.Value(wait) + " " + BatteryText.State(wait, 15), "– reading…", "before the first answer");
                var pad = new BatteryDevice { Id = "p", Kind = "Controller", Name = "Xbox controller", Level = "Low", ReadUtc = now };
                Eq(BatteryText.Value(pad), "Low", "a controller shows its word");
                Eq(BatteryText.State(pad, 15), "", "... and no second word");
                Check(BatteryText.IsLow(pad, 15), "'Low' is low");
                Eq(BatteryText.LowLine(pad), "Xbox controller", "the card's line is just its name");
                Eq(BatteryText.LowShort(pad), "Controller low", "the short form");
                Eq(BatteryText.LowTitle(pad), "Controller battery is low", "the title");
                pad.Level = "Medium";
                Check(!BatteryText.IsLow(pad, 15), "'Medium' is not low");
                Eq(BatteryText.Tip(pad, 15, now), "Xbox controller · controller · Medium · checked just now", "the tooltip of a controller");
                Eq(BatteryText.Glyph(pad), "", "a half-full battery for 'Medium'");
                var longName = new BatteryDevice { Id = "l", Kind = "Mouse", Name = "Logitech G Pro X Superlight 2 Lightspeed", Percent = 9 };
                Eq(BatteryText.LowLine(longName), "Logitech G Pro X Superligh… · 9% left", "a very long name is cut on the card");
                Eq(BatteryText.PadLevel(0x0203), "Full", "a controller on alkaline batteries: full");
                Eq(BatteryText.PadLevel(0x0302), "Medium", "on rechargeable batteries: medium");
                Eq(BatteryText.PadLevel(0x0301), "Low", "low");
                Eq(BatteryText.PadLevel(0x0200), "Empty", "empty");
                Check(BatteryText.PadLevel(0x0103) == null, "a wired controller has no battery to show");
                Check(BatteryText.PadLevel(0x0000) == null && BatteryText.PadLevel(0xFF03) == null && BatteryText.PadLevel(-1) == null, "no controller, an unknown type, not connected");
                Check(BatteryText.PadLevel(0x0207) == null, "a level nobody documented");
                Eq(BatteryText.Ago(now.AddSeconds(-30), now), "just now", "less than a minute");
                Eq(BatteryText.Ago(now.AddMinutes(-59), now), "59 min ago", "minutes");
                Eq(BatteryText.Ago(now.AddMinutes(-200), now), "3 h ago", "hours");
                var kb = new BatteryDevice { Id = "kb", Kind = "Keyboard", Name = "MX Keys", Percent = 55 };
                var list = new List<BatteryDevice> { kb, pad, mouse, head };
                Eq(string.Join(",", BatteryText.Ordered(list, 15).Select(x => x.Id)), "m,h,kb,p", "low devices first, then headset, keyboard, controller");
                mouse.Percent = 50;
                Eq(string.Join(",", BatteryText.Ordered(list, 15).Select(x => x.Id)), "h,m,kb,p", "nothing low: the fixed order by kind");
                var mouse2 = new BatteryDevice { Id = "m2", Kind = "Mouse", Name = "Anywhere 3", Percent = 50 };
                list.Add(mouse2);
                Eq(string.Join(",", BatteryText.Ordered(list, 15).Select(x => x.Id)), "h,m2,m,kb,p", "inside a kind by name");
                Check(BatteryText.Attention(list, 15) == null, "nothing low: no dot");
                mouse.Percent = 12;
                Eq(BatteryText.Attention(list, 15), "Mouse battery is low", "one low device names itself on the chip");
                kb.Percent = 4;
                Eq(BatteryText.Attention(list, 15), "2 batteries are low", "several are counted");
            });

            Run("battery: the demo switch", () =>
            {
                DateTime now = new DateTime(2026, 12, 4, 15, 30, 0, DateTimeKind.Utc);
                Check(BatteryDemo.Parse(null, now) == null, "no switch, no demo");
                Eq(BatteryDemo.Parse("none", now).Count, 0, "'none' = an empty list");
                List<BatteryDevice> l = BatteryDemo.Parse("Headset|Corsair Void Elite|62;Mouse|MX Master 3|9;Controller|Xbox controller|-1|charging;Keyboard|MX Keys|100|off", now);
                Eq(l.Count, 4, "four devices");
                Check(l[0].Kind == "Headset" && l[0].Name == "Corsair Void Elite" && l[0].Percent == 62 && l[0].Connected && !l[0].Charging, "the headset");
                Check(l[1].Kind == "Mouse" && l[1].Percent == 9, "the mouse");
                Check(l[2].Kind == "Controller" && l[2].Percent == -1 && l[2].Charging, "a charging controller without a level");
                Check(l[3].Kind == "Keyboard" && l[3].Percent == 100 && !l[3].Connected, "a keyboard that is off");
                Check(l.Select(x => x.Id).Distinct().Count() == 4 && l.All(x => x.Id.Length > 0), "every device has an id of its own");
                l = BatteryDemo.Parse("controller|Xbox controller|-1|low;Mouse|M720|-1|reading;Toaster|X|50;broken;Earbuds|Buds|300", now);
                Eq(l.Count, 3, "an unknown kind and a broken entry are left out");
                Check(l[0].Kind == "Controller" && l[0].Level == "Low" && l[0].Percent == -1, "a level word");
                Check(l[1].Reading && l[1].Percent == -1, "a device that is still being read");
                Check(l[2].Kind == "Earbuds" && l[2].Percent == -1, "a percent out of range is 'not known'");
            });
        }
    }
}
