using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Devices.Radios;
using Windows.Foundation;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Quick switches (Wi-Fi, Bluetooth, Windows' dark mode), the VPN sign and the power buttons of Tools > PC.
    ///
    /// Nothing here runs while that view is closed and nothing at start: the radios, the theme and the network
    /// adapters are read when the view opens, and followed only while it is open. Every change goes through one gate
    /// (ControlDesk): in a test run there are no real hands at all, a change only becomes a line in DryLog, and the
    /// state on screen comes from --control-demo. Power buttons do nothing while a game is open.
    /// </summary>
    internal sealed class ControlService : IDisposable
    {
        private const double NoteSeconds = 4;

        /// <summary>Test runs: every change that was only written down ("control dry wifi off").</summary>
        public static readonly List<string> DryLog = new List<string>();

        private readonly Controller _c;
        private readonly Dispatcher _ui;
        private readonly ControlDesk _desk;
        private readonly RealControl _real;     // null in a test run: there is nothing real to touch
        private readonly ControlDemo _demo;     // null outside a test run
        private readonly HashSet<object> _views = new HashSet<object>();
        private readonly HashSet<SwitchKind> _busy = new HashSet<SwitchKind>();
        private bool _reading, _readAgain, _disposed;

        /// <summary>Something that is shown changed. UI thread.</summary>
        public event Action Changed;

        public ControlService(Controller c, Dispatcher ui)
        {
            _c = c;
            _ui = ui;
            if (TestArgs.Active)
            {
                _demo = ControlDemo.Parse(TestArgs.Get("control-demo"));
                RadiosKnown = true;
                _desk = new ControlDesk(true, null, DryLog, _demo.State);
                foreach (KeyValuePair<SwitchKind, ControlFail> f in _demo.Fails) _desk.DemoFails[f.Key] = f.Value;
            }
            else
            {
                _real = new RealControl();
                _desk = new ControlDesk(false, _real, DryLog, new ControlState());
            }
        }

        public ControlState State { get { return _desk.State; } }

        /// <summary>Windows has said which radios this PC has (a test run: always). Until then the row keeps its room, empty.</summary>
        public bool RadiosKnown { get; private set; }

        /// <summary>A switch that did not change, in plain words, while it is still shown (null = nothing to say).</summary>
        public string Note { get { return DateTime.UtcNow < NoteUntilUtc ? _note : null; } }
        public DateTime NoteUntilUtc { get; private set; }
        private string _note;

        /// <summary>A game is open: the power buttons do nothing (test runs: --control-demo=game:on plays one).</summary>
        public bool GameNow { get { return _c.GameOpen || _c.Exclusive || (_demo != null && _demo.Game); } }

        private void Raise()
        {
            Action a = Changed;
            if (a != null && !_disposed) a();
        }

        /// <summary>The PC view of an island came on screen / left it.</summary>
        public void Viewing(object view, bool on)
        {
            if (view == null || _disposed) return;
            bool was = _views.Count > 0;
            if (on) _views.Add(view); else _views.Remove(view);
            bool now = _views.Count > 0;
            if (now == was || _real == null) return;
            if (now)
            {
                _real.Watch(true, () => _ui.BeginInvoke(new Action(ReadAll)));
                ReadAll();
            }
            else _real.Watch(false, null);
        }

        /// <summary>Reads what Windows has now: the theme, the VPN sign and the radios. Real app only, view open only.</summary>
        private async void ReadAll()
        {
            if (_real == null || _disposed || _views.Count == 0) return;
            if (_reading) { _readAgain = true; return; }
            _reading = true;
            try
            {
                do
                {
                    _readAgain = false;
                    await ReadNow();
                    if (_disposed) return;
                    Raise();
                }
                while (_readAgain && _views.Count > 0 && !_disposed);
            }
            catch (Exception)
            {
                // the row is never left waiting, empty, for an answer that will not come
                if (!RadiosKnown && !_disposed) { RadiosKnown = true; try { Raise(); } catch (Exception) { } }
            }
            finally { _reading = false; }
        }

        private async Task ReadNow()
        {
            // never under a switch that is still changing: it shows what was asked until Windows has answered
            if (!_busy.Contains(SwitchKind.Dark)) ThemeValues.Apply(State, _real.ReadLook());
            string tip;
            List<NetAdapter> adapters = await Task.Run(() => RealControl.ReadAdapters());
            State.Vpn = VpnSign.Pick(adapters, out tip);
            State.VpnTip = tip;
            List<KeyValuePair<SwitchKind, RadioMode>> radios = await _real.ReadRadios();
            if (radios != null && !_busy.Contains(SwitchKind.Wifi) && !_busy.Contains(SwitchKind.Bluetooth)) RadioRows.Apply(State, radios);
            RadiosKnown = true;
        }

        // ------------------------------------------------------------ the switches (one plain method each)

        public void ToggleWifi() { Toggle(SwitchKind.Wifi); }
        public void ToggleBluetooth() { Toggle(SwitchKind.Bluetooth); }
        public void ToggleDark() { Toggle(SwitchKind.Dark); }

        /// <summary>
        /// Flips a switch at once. Called while the view is closed (a shortcut, later), it first reads what Windows has
        /// now. The view asks for a second press before it turns Bluetooth off (PowerConfirm); a caller here decides that itself.
        /// </summary>
        public async void Toggle(SwitchKind kind)
        {
            if (_real != null && _views.Count == 0 && !_reading)
            {
                try { await ReadNow(); }
                catch (Exception) { }
            }
            Set(kind, !State.On(kind));
        }

        /// <summary>
        /// Turns a switch on or off. The row shows the new state at once; when Windows says no, a line under the row
        /// says why for a few seconds and the switch goes back to what it really is.
        /// </summary>
        public async void Set(SwitchKind kind, bool on)
        {
            if (_disposed || _busy.Contains(kind) || !State.Has(kind)) return;
            _busy.Add(kind);
            bool was = State.On(kind), mixed = State.Mixed;
            State.Set(kind, on);
            Raise();
            ControlFail f;
            try { f = await _desk.Set(kind, on); }
            catch (Exception) { f = ControlFail.Failed; }
            _busy.Remove(kind);
            if (_disposed) return;
            if (f != ControlFail.None)
            {
                State.Set(kind, was);
                if (kind == SwitchKind.Dark) State.Mixed = mixed;
                ShowNote(ControlWords.Failed(kind, f));
            }
            Raise();
            ReadAll(); // what Windows really has now (real app, view open)
        }

        private void ShowNote(string text)
        {
            _note = text;
            NoteUntilUtc = DateTime.UtcNow.AddSeconds(NoteSeconds);
        }

        // ------------------------------------------------------------ power (one plain method each)

        /// <summary>Null when a power button may act now, else why not ("Not while a game is open"; a test run writes it down).</summary>
        public string GameBlock(PowerKind kind)
        {
            if (!GameNow) return null;
            if (TestArgs.Active) lock (DryLog) { if (DryLog.Count < 200) DryLog.Add(ControlGate.RefusedLine(kind)); }
            return ControlWords.GameOpen;
        }

        /// <summary>
        /// Locks, sleeps, restarts or shuts down AT ONCE (a game open: nothing). Null = done. There is deliberately no
        /// one-call Sleep, Restart or Shut down: whatever calls this for them must first have had PowerConfirm say Act
        /// (a second press within 3 s), as the view does.
        /// </summary>
        public async Task<string> Power(PowerKind kind)
        {
            if (_disposed) return null;
            ControlFail f;
            try { f = await _desk.Power(kind, GameNow); }
            catch (Exception) { f = ControlFail.Failed; }
            return f == ControlFail.None ? null : ControlWords.PowerFailed(kind, f);
        }

        /// <summary>Lock needs no second press (signing in again undoes it).</summary>
        public Task<string> Lock() { return Power(PowerKind.Lock); }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _views.Clear();
            if (_real != null) _real.Watch(false, null);
        }
    }

    /// <summary>
    /// The only code that touches a radio, Windows' theme or the power of this PC. It is created only outside a test
    /// run, and every member checks that again before it does anything.
    /// </summary>
    internal sealed class RealControl : IControlHands
    {
        private const int SettleMs = 4000, ListMs = 4000, SetMs = 10000, AccessMs = 60000;
        private const uint ShutdownRestart = 0x4, ShutdownPowerOff = 0x8;               // never SHUTDOWN_FORCE_OTHERS / _FORCE_SELF
        private const uint ReasonPlannedOther = 0x80000000;                            // SHTDN_REASON_FLAG_PLANNED | MAJOR_OTHER (0) | MINOR_OTHER (0): "Other (Planned)"
        private const uint WmSettingChange = 0x001A, SmtoAbortIfHung = 0x0002, BroadcastTimeoutMs = 1000;
        private static readonly IntPtr HwndBroadcast = new IntPtr(0xffff);

        private readonly List<Radio> _watched = new List<Radio>();
        private TypedEventHandler<Radio, object> _onRadio;
        private NetworkAddressChangedEventHandler _onNet;
        private Action _changed;
        private RadioAccessStatus? _access;     // asked at the first press of a radio switch, once per opening of the view

        // ------------------------------------------------------------ reading

        public WindowsLook ReadLook()
        {
            if (TestArgs.Active) return WindowsLook.Dark; // a second lock on the door: a test run never gets here
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ThemeValues.Key, false))
                    return k == null ? WindowsLook.Light : ThemeValues.From(k.GetValue(ThemeValues.AppsName), k.GetValue(ThemeValues.SystemName));
            }
            catch (Exception) { return WindowsLook.Light; }
        }

        /// <summary>The network adapters as Windows lists them (another thread: it can take a moment).</summary>
        public static List<NetAdapter> ReadAdapters()
        {
            var list = new List<NetAdapter>();
            if (TestArgs.Active) return list;
            try
            {
                foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                    list.Add(new NetAdapter { Name = n.Name, Description = n.Description, Type = (int)n.NetworkInterfaceType, Up = n.OperationalStatus == OperationalStatus.Up });
            }
            catch (Exception) { }
            return list;
        }

        /// <summary>The Wi-Fi and Bluetooth radios and their state. Reading them needs no permission.</summary>
        public async Task<List<KeyValuePair<SwitchKind, RadioMode>>> ReadRadios()
        {
            if (TestArgs.Active) return null;
            IReadOnlyList<Radio> all;
            try { all = await Within(Rt.AsTask(Radio.GetRadiosAsync()), ListMs); }
            catch (Exception) { return null; }
            var answer = new List<KeyValuePair<SwitchKind, RadioMode>>();
            Unwatch();
            foreach (Radio r in all)
            {
                SwitchKind kind;
                if (!KindOf(r, out kind)) continue;
                answer.Add(new KeyValuePair<SwitchKind, RadioMode>(kind, ModeOf(r)));
                if (_changed != null && _onRadio != null)
                {
                    try { r.StateChanged += _onRadio; _watched.Add(r); } catch (Exception) { }
                }
            }
            return answer;
        }

        private static bool KindOf(Radio r, out SwitchKind kind)
        {
            kind = SwitchKind.Wifi;
            if (r.Kind == RadioKind.WiFi) return true;
            kind = SwitchKind.Bluetooth;
            return r.Kind == RadioKind.Bluetooth;
        }

        private static RadioMode ModeOf(Radio r)
        {
            switch (r.State)
            {
                case RadioState.On: return RadioMode.On;
                case RadioState.Off: return RadioMode.Off;
                case RadioState.Disabled: return RadioMode.Blocked;
                default: return RadioMode.Unknown;
            }
        }

        /// <summary>Follows changes made elsewhere (radios, network) while the view is open; off = lets go of everything.</summary>
        public void Watch(bool on, Action changed)
        {
            if (TestArgs.Active) return;
            Unwatch();
            if (_onNet != null) { try { NetworkChange.NetworkAddressChanged -= _onNet; } catch (Exception) { } _onNet = null; }
            _changed = on ? changed : null;
            _onRadio = null;
            if (!on) return;
            _access = null; // a new look at the permission at the next press (it may have been changed in Windows' settings)
            Action call = changed;
            _onRadio = (r, o) => { try { call(); } catch (Exception) { } };
            _onNet = (s, e) => { try { call(); } catch (Exception) { } };
            try { NetworkChange.NetworkAddressChanged += _onNet; } catch (Exception) { }
        }

        private void Unwatch()
        {
            if (_onRadio != null)
                foreach (Radio r in _watched) { try { r.StateChanged -= _onRadio; } catch (Exception) { } }
            _watched.Clear();
        }

        // ------------------------------------------------------------ switching

        public async Task<ControlFail> SetSwitch(SwitchKind kind, bool on)
        {
            if (TestArgs.Active) return ControlFail.Failed;
            if (kind == SwitchKind.Dark) return await Task.Run(() => SetDark(on));
            try
            {
                if (_access == null) _access = await Within(Rt.AsTask(Radio.RequestAccessAsync()), AccessMs); // may ask once; only ever after a press
                if (_access != RadioAccessStatus.Allowed) return _access == RadioAccessStatus.DeniedBySystem ? ControlFail.NotNow : ControlFail.NotAllowed;
                IReadOnlyList<Radio> all = await Within(Rt.AsTask(Radio.GetRadiosAsync()), ListMs);
                var mine = new List<Radio>();
                foreach (Radio r in all) { SwitchKind k; if (KindOf(r, out k) && k == kind) mine.Add(r); }
                if (mine.Count == 0) return ControlFail.Missing;
                bool anyFree = false;
                foreach (Radio r in mine)
                {
                    if (r.State == RadioState.Disabled) continue;
                    anyFree = true;
                    RadioAccessStatus s = await Within(Rt.AsTask(r.SetStateAsync(on ? RadioState.On : RadioState.Off)), SetMs);
                    if (s != RadioAccessStatus.Allowed) return s == RadioAccessStatus.DeniedBySystem ? ControlFail.NotNow : ControlFail.NotAllowed;
                }
                if (!anyFree) return ControlFail.HardwareOff;
                // "Allowed" only means the request was taken: wait (a few seconds at most) until a radio really is there
                RadioState want = on ? RadioState.On : RadioState.Off;
                for (int waited = 0; waited < SettleMs; waited += 200)
                {
                    foreach (Radio r in mine) if (r.State == want) return ControlFail.None;
                    await Task.Delay(200);
                }
                foreach (Radio r in mine) if (r.State == RadioState.Disabled) return ControlFail.HardwareOff;
                return ControlFail.Failed;
            }
            catch (Exception) { return ControlFail.Failed; }
        }

        /// <summary>Windows' answer, or a TimeoutException when it does not come in time: a call that hangs never holds the row or a switch.</summary>
        private static async Task<T> Within<T>(Task<T> work, int ms)
        {
            if (await Task.WhenAny(work, Task.Delay(ms)) == work) return await work;
            Observe(work);
            throw new TimeoutException();
        }

        /// <summary>A late failure of a call we stopped waiting for is looked at, never left unobserved.</summary>
        private static void Observe(Task work) { work.ContinueWith(t => GC.KeepAlive(t.Exception), TaskContinuationOptions.OnlyOnFaulted); }

        /// <summary>Windows' dark mode for apps and for Windows itself, then the message that tells every window.</summary>
        private static ControlFail SetDark(bool dark)
        {
            if (TestArgs.Active) return ControlFail.Failed;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(ThemeValues.Key))
                {
                    if (k == null) return ControlFail.Failed;
                    int v = ThemeValues.ValueFor(dark);
                    k.SetValue(ThemeValues.AppsName, v, RegistryValueKind.DWord);
                    k.SetValue(ThemeValues.SystemName, v, RegistryValueKind.DWord);
                }
                UIntPtr result;
                SendMessageTimeoutW(HwndBroadcast, WmSettingChange, UIntPtr.Zero, "ImmersiveColorSet", SmtoAbortIfHung, BroadcastTimeoutMs, out result);
                return ControlFail.None;
            }
            catch (UnauthorizedAccessException) { return ControlFail.NotAllowed; }
            catch (System.Security.SecurityException) { return ControlFail.NotAllowed; }
            catch (Exception) { return ControlFail.Failed; }
        }

        // ------------------------------------------------------------ power

        public Task<ControlFail> Power(PowerKind kind)
        {
            if (TestArgs.Active) return Task.FromResult(ControlFail.Failed);
            if (kind == PowerKind.Lock) return Task.FromResult(LockWorkStation() ? ControlFail.None : ControlFail.Failed);
            return Task.Run(() => PowerNow(kind)); // sleep returns only after the PC wakes: never on the UI thread
        }

        private static ControlFail PowerNow(PowerKind kind)
        {
            if (TestArgs.Active) return ControlFail.Failed;
            if (!ShutdownPrivilege()) return ControlFail.NotAllowed;
            if (kind == PowerKind.Sleep) return SetSuspendState(false, false, false) ? ControlFail.None : ControlFail.Failed;
            uint flags = kind == PowerKind.Restart ? ShutdownRestart : ShutdownPowerOff;
            return ControlWords.FromShutdownCode(InitiateShutdownW(null, null, 0, flags, ReasonPlannedOther));
        }

        /// <summary>Turns on the shutdown privilege of this process's own token (Windows gives it to every user, switched off).</summary>
        private static bool ShutdownPrivilege()
        {
            IntPtr token;
            if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out token)) return false;
            try
            {
                var tp = new TokenPrivilege { Count = 1, Attributes = SePrivilegeEnabled };
                if (!LookupPrivilegeValueW(null, "SeShutdownPrivilege", out tp.Luid)) return false;
                if (!AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero)) return false;
                return Marshal.GetLastWin32Error() == 0; // ERROR_NOT_ALL_ASSIGNED (1300): the token does not hold it
            }
            finally { CloseHandle(token); }
        }

        private const uint TokenAdjustPrivileges = 0x0020, TokenQuery = 0x0008, SePrivilegeEnabled = 0x00000002;

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct TokenPrivilege
        {
            public uint Count;
            public long Luid;
            public uint Attributes;
        }

        [DllImport("user32.dll", SetLastError = true)] private static extern bool LockWorkStation();
        [DllImport("powrprof.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool SetSuspendState([MarshalAs(UnmanagedType.I1)] bool hibernate, [MarshalAs(UnmanagedType.I1)] bool force, [MarshalAs(UnmanagedType.I1)] bool wakeupEventsDisabled);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern uint InitiateShutdownW(string machine, string message, uint gracePeriod, uint flags, uint reason);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool LookupPrivilegeValueW(string system, string name, out long luid);
        [DllImport("advapi32.dll", SetLastError = true)] private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokenPrivilege newState, uint bufferLength, IntPtr previousState, IntPtr returnLength);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);
    }
}
