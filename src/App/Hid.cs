using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using ForestFocus.Core;
using Microsoft.Win32.SafeHandles;

namespace ForestFocus.App
{
    /// <summary>
    /// The few Windows HID calls the battery reading needs. Signatures follow Microsoft's documentation of hidsdi.h,
    /// hidpi.h, cfgmgr32.h and fileapi.h (64-bit: HIDD_ATTRIBUTES is 12 bytes, HIDP_CAPS is 64 bytes, BOOLEAN is one byte).
    /// A device is always opened shared (never exclusively), and Send is the only place in the app that writes to one.
    /// </summary>
    internal static class Hid
    {
        private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
        private const uint ShareReadWrite = 0x00000003, OpenExisting = 3, FlagOverlapped = 0x40000000;
        private const int CapsSuccess = 0x00110000; // HIDP_STATUS_SUCCESS

        [StructLayout(LayoutKind.Sequential)]
        private struct Attributes { public int Size; public ushort VendorId, ProductId, Version; }

        [StructLayout(LayoutKind.Sequential)]
        private struct Caps
        {
            public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort Nodes, InButtons, InValues, InIndices, OutButtons, OutValues, OutIndices, FeatureButtons, FeatureValues, FeatureIndices;
        }

        [DllImport("hid.dll")]
        private static extern void HidD_GetHidGuid(out Guid guid);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetAttributes(SafeFileHandle device, ref Attributes attributes);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr data);

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_FreePreparsedData(IntPtr data);

        [DllImport("hid.dll")]
        private static extern int HidP_GetCaps(IntPtr data, out Caps caps);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_SetOutputReport(SafeFileHandle device, byte[] report, int length);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Device_Interface_List_SizeW(out uint length, ref Guid interfaceClass, IntPtr deviceId, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Device_Interface_ListW(ref Guid interfaceClass, IntPtr deviceId, [Out] char[] buffer, uint length, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CancelIoEx(SafeFileHandle handle, IntPtr overlapped);

        /// <summary>The vendor and product number in a device path ("...vid_046d&amp;pid_c52b..."), false when it has none.</summary>
        public static bool IdsOf(string path, out int vendor, out int product)
        {
            vendor = product = 0;
            if (path == null) return false;
            int v = path.IndexOf("vid_", StringComparison.OrdinalIgnoreCase), p = path.IndexOf("pid_", StringComparison.OrdinalIgnoreCase);
            if (v < 0 || p < 0 || v + 8 > path.Length || p + 8 > path.Length) return false;
            return int.TryParse(path.Substring(v + 4, 4), System.Globalization.NumberStyles.HexNumber, null, out vendor)
                && int.TryParse(path.Substring(p + 4, 4), System.Globalization.NumberStyles.HexNumber, null, out product);
        }

        /// <summary>
        /// The paths of the HID collections that are plugged in now (only names: nothing is opened). Null when Windows
        /// could not tell this time (the list changed while it was read), which is not the same as "nothing is plugged in".
        /// </summary>
        public static List<string> Paths()
        {
            var list = new List<string>();
            Guid hid;
            HidD_GetHidGuid(out hid);
            uint length;
            if (CM_Get_Device_Interface_List_SizeW(out length, ref hid, IntPtr.Zero, 0) != 0 || length > 1024 * 1024) return null;
            if (length < 2) return list;
            var buffer = new char[length];
            if (CM_Get_Device_Interface_ListW(ref hid, IntPtr.Zero, buffer, length, 0) != 0) return null;
            foreach (string s in new string(buffer).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries)) list.Add(s);
            return list;
        }

        /// <summary>
        /// What Windows knows about a collection: usage and report lengths. The device is opened without any access
        /// right (no reading, no writing), which is all these questions need. Null when Windows does not tell.
        /// </summary>
        public static HidTarget Describe(string path)
        {
            try
            {
                using (SafeFileHandle h = CreateFileW(path, 0, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) return null;
                    var a = new Attributes();
                    a.Size = Marshal.SizeOf(typeof(Attributes));
                    if (!HidD_GetAttributes(h, ref a)) return null;
                    IntPtr data;
                    if (!HidD_GetPreparsedData(h, out data)) return null;
                    try
                    {
                        Caps c;
                        if (HidP_GetCaps(data, out c) != CapsSuccess) return null;
                        return new HidTarget { Vendor = a.VendorId, Product = a.ProductId, UsagePage = c.UsagePage, Usage = c.Usage, InputLength = c.InputLength, OutputLength = c.OutputLength };
                    }
                    finally { HidD_FreePreparsedData(data); }
                }
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// Opens a collection for listening (and, with <paramref name="write"/>, for the allowed questions): shared with
        /// every other program, never exclusive. Null when Windows refuses; <paramref name="error"/> is its error code.
        /// </summary>
        public static HidChannel Open(string path, HidTarget target, bool write, out int error)
        {
            error = 0;
            SafeFileHandle h = CreateFileW(path, write ? GenericRead | GenericWrite : GenericRead, ShareReadWrite, IntPtr.Zero, OpenExisting, FlagOverlapped, IntPtr.Zero);
            if (h.IsInvalid) { error = Marshal.GetLastWin32Error(); h.Dispose(); return null; }
            try { return new HidChannel(path, target, h, write); }
            catch (Exception) { h.Dispose(); error = -1; return null; }
        }

        /// <summary>
        /// THE one function through which anything goes to a device. The message must pass SendGate (the allow-list of
        /// documented read-only questions); everything else is refused here and never reaches Windows. It is sent as an
        /// output report with SET_REPORT, the way the Linux kernel drivers send it (hid_hw_raw_request with
        /// HID_OUTPUT_REPORT and HID_REQ_SET_REPORT in hid-corsair-void.c and hid-logitech-hidpp.c).
        /// </summary>
        public static bool Send(HidChannel channel, byte[] message, HidppFeatures features, out string refused)
        {
            refused = channel == null ? "no device" : !channel.CanWrite ? "opened for listening only" : SendGate.Refusal(channel.Target, message, features);
            if (refused != null) return false;
            try
            {
                if (HidD_SetOutputReport(channel.Handle, message, message.Length)) return true;
                refused = "Windows error " + Marshal.GetLastWin32Error();
            }
            catch (ObjectDisposedException) { refused = "the device is closed"; }
            return false;
        }

        internal static void CancelPending(SafeFileHandle handle) { CancelIoEx(handle, IntPtr.Zero); }
    }

    /// <summary>
    /// Xbox controllers: what Windows' XInput tells about their battery (Microsoft's documentation of
    /// XInputGetBatteryInformation in xinput1_4.dll: four controllers, a battery type and one of four levels).
    /// </summary>
    internal static class Pad
    {
        public const int Slots = 4; // XUSER_MAX_COUNT

        [StructLayout(LayoutKind.Sequential)]
        private struct BatteryInformation { public byte Type, Level; }

        [DllImport("xinput1_4.dll")]
        private static extern uint XInputGetBatteryInformation(uint userIndex, byte deviceType, out BatteryInformation information);

        /// <summary>Battery type * 256 + level of a controller, -1 when none is connected there.</summary>
        public static int Battery(int slot)
        {
            BatteryInformation b;
            if (XInputGetBatteryInformation((uint)slot, 0, out b) != 0) return -1; // 0 = BATTERY_DEVTYPE_GAMEPAD; an error = not connected
            return b.Type * 256 + b.Level;
        }
    }

    /// <summary>One open HID collection: a pending read that hands every report on, and the handle for Hid.Send.</summary>
    internal sealed class HidChannel : IDisposable
    {
        public readonly string Path;
        public readonly HidTarget Target;
        public readonly bool CanWrite;

        /// <summary>A report came in (a copy of its bytes). Raised on a thread-pool thread.</summary>
        public Action<HidChannel, byte[]> Report;

        /// <summary>Reading ended because the device is gone. Raised once, on a thread-pool thread.</summary>
        public Action<HidChannel> Gone;

        private readonly SafeFileHandle _handle;
        private readonly FileStream _stream;
        private readonly byte[] _buffer;
        private volatile bool _closed;

        internal HidChannel(string path, HidTarget target, SafeFileHandle handle, bool write)
        {
            Path = path;
            Target = target;
            CanWrite = write;
            _handle = handle;
            _buffer = new byte[Math.Max(1, target.InputLength)];
            // reads ask for a whole report, so the stream never keeps bytes of its own
            _stream = new FileStream(handle, FileAccess.Read, _buffer.Length, true);
        }

        /// <summary>Starts the one pending read. It costs nothing while the device says nothing.</summary>
        public void Listen() { Next(); }

        private void Next()
        {
            if (_closed) return;
            try { _stream.BeginRead(_buffer, 0, _buffer.Length, OnRead, null); }
            catch (Exception) { End(); }
        }

        private void OnRead(IAsyncResult result)
        {
            int n;
            try { n = _stream.EndRead(result); }
            catch (Exception) { End(); return; }
            if (_closed) return;
            if (n <= 0) { End(); return; }
            var copy = new byte[n];
            Array.Copy(_buffer, copy, n);
            Action<HidChannel, byte[]> h = Report;
            if (h != null) { try { h(this, copy); } catch (Exception) { } }
            Next();
        }

        private void End()
        {
            if (_closed) return;
            _closed = true;
            Action<HidChannel> h = Gone;
            if (h != null) { try { h(this); } catch (Exception) { } }
        }

        internal SafeFileHandle Handle { get { return _handle; } }

        /// <summary>Ends the pending read (cancel, then close). Never waits for the device.</summary>
        public void Dispose()
        {
            if (_closed && _handle.IsClosed) return;
            _closed = true;
            Report = null;
            Gone = null;
            try { if (!_handle.IsClosed) Hid.CancelPending(_handle); } catch (Exception) { }
            try { _stream.Dispose(); } catch (Exception) { }
            try { _handle.Dispose(); } catch (Exception) { }
        }
    }
}
