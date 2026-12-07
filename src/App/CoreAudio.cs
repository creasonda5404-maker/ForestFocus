using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Minimal Windows Core Audio interop: the default speakers' volume and their output level meter, the list of
    /// outputs and which one all sound goes to, and the microphone's mute and level. No audio is captured or
    /// recorded. Nothing here changes anything by itself: every change is asked for through AudioMixer, whose gate
    /// (AudioMixer.Held) keeps a test run from reaching Windows, and the setters below refuse in a test run as well.
    /// </summary>
    internal static class CoreAudio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
        }

        [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMNotificationClient
        {
            [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
            [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnDefaultDeviceChanged(int dataFlow, int role, [MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PropertyKey key);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey { public Guid Id; public uint Pid; }

        /// <summary>A value of a device's properties as Windows hands it over (only text is read from it).</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct PropVariant { public ushort Type; public ushort R1, R2, R3; public IntPtr Value; public IntPtr More; }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int GetAt(uint index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
            // (the two methods after these write properties; this app never does, so they are not declared)
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant value);

        // ---- which device all sound goes to
        // Windows has no documented way to choose the default sound device. Every tool that offers it uses the
        // interface Windows' own sound panel uses, IPolicyConfig. Because a wrong order of its methods would call a
        // DIFFERENT method, the declaration below was compared line by line with three public projects (Dec 2026):
        //   EarTrumpet    github.com/File-New-Project/EarTrumpet  EarTrumpet/Interop/MMDeviceAPI/IPolicyConfig.cs, PolicyConfigClient.cs
        //   SoundSwitch   github.com/Belphemur/SoundSwitch  SoundSwitch.Audio.Manager/Interop/Interface/Policy/IPolicyConfig.cs, Interop/Interface/ComGuid.cs
        //   AudioSwitcher github.com/xenolightning/AudioSwitcher  AudioSwitcher.AudioApi.CoreAudio/Internal/Interfaces/IPolicyConfig.cs, ComInterfaceIds.cs
        // All three agree on everything that is used here:
        //   class id      870AF99C-171D-4F9E-AF0D-E63DF40C2BC9
        //   interface id  F8679F50-850A-41CF-9C72-430F290290C8 (EarTrumpet notes: Windows 7 and 8, Windows 10 1607 to present)
        //   order         GetMixFormat, GetDeviceFormat, ResetDeviceFormat, SetDeviceFormat, GetProcessingPeriod,
        //                 SetProcessingPeriod, GetShareMode, SetShareMode, GetPropertyValue, SetPropertyValue,
        //                 then SetDefaultEndpoint as the 11th method (EarTrumpet calls the first eight Unused1-8)
        //   the call      SetDefaultEndpoint(device id as a wide string, role as a 32-bit number)
        // They differ only in what is not used here: EarTrumpet lets a failure throw where the other two return the
        // result ([PreserveSig], as below); the parameters of Get/SetPropertyValue (EarTrumpet has three, the others
        // four) and of SetEndpointVisibility; and which newer, Windows-build-specific interfaces they try first
        // (SoundSwitch 8F9FB2AA-..., AudioSwitcher four others). Only the interface all three share is used here.
        // Windows is asked for it by its id: when a Windows version does not offer it the cast fails, nothing is
        // called, and the row says that Windows did not allow the change.
        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        private class PolicyConfigClientCom { }

        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            // the ten methods before the one that is used: never called, declared only so that the 11th is the 11th
            [PreserveSig] int Slot01(); // GetMixFormat
            [PreserveSig] int Slot02(); // GetDeviceFormat
            [PreserveSig] int Slot03(); // ResetDeviceFormat
            [PreserveSig] int Slot04(); // SetDeviceFormat
            [PreserveSig] int Slot05(); // GetProcessingPeriod
            [PreserveSig] int Slot06(); // SetProcessingPeriod
            [PreserveSig] int Slot07(); // GetShareMode
            [PreserveSig] int Slot08(); // SetShareMode
            [PreserveSig] int Slot09(); // GetPropertyValue
            [PreserveSig] int Slot10(); // SetPropertyValue
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int Item(uint index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out int state);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid context);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
            [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid context);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
            [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float peak);
        }

        /// <summary>Speakers and headphones.</summary>
        internal const int Render = 0;
        /// <summary>Microphones.</summary>
        internal const int Capture = 1;
        private const int EConsole = 0, EMultimedia = 1, ECommunications = 2, ClsCtxAll = 23, StateActive = 1, ReadOnly = 0, TextValue = 31;

        // "the device's name as the sound panel shows it" (PKEY_Device_FriendlyName)
        private static PropertyKey FriendlyName = new PropertyKey { Id = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Pid = 14 };

        /// <summary>The role that decides what "the default" is: for speakers the one music uses, for microphones Windows' own default.</summary>
        private static int RoleOf(int flow) { return flow == Render ? EMultimedia : EConsole; }

        internal static object Activate(Guid iid) { return Activate(iid, Render); }

        /// <summary>The interface on the default speakers (Render) or the default microphone (Capture). Null when there is none.</summary>
        internal static object Activate(Guid iid, int flow)
        {
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                if (en.GetDefaultAudioEndpoint(flow, RoleOf(flow), out dev) != 0 || dev == null) return null;
                object o;
                if (dev.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out o) != 0) return null;
                return o;
            }
            catch (Exception) { return null; }
            finally
            {
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (en != null) Marshal.ReleaseComObject(en);
            }
        }

        /// <summary>
        /// The same interface on every sound output that is switched on (speakers, a headset, a monitor): a program
        /// can play on any of them. The caller releases each object. Empty when there is no output at all.
        /// </summary>
        internal static List<object> ActivateAll(Guid iid) { return ActivateAll(iid, Render); }

        /// <summary>The same for every output (Render) or every microphone (Capture) that is switched on.</summary>
        internal static List<object> ActivateAll(Guid iid, int flow)
        {
            var list = new List<object>();
            IMMDeviceEnumerator en = null;
            IMMDeviceCollection all = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                uint n;
                if (en.EnumAudioEndpoints(flow, StateActive, out all) != 0 || all == null || all.GetCount(out n) != 0) return list;
                for (uint i = 0; i < n && i < 16; i++)
                {
                    IMMDevice dev = null;
                    try
                    {
                        object o;
                        if (all.Item(i, out dev) == 0 && dev != null && dev.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out o) == 0 && o != null) list.Add(o);
                    }
                    catch (Exception) { }
                    finally { if (dev != null) Marshal.ReleaseComObject(dev); }
                }
            }
            catch (Exception) { }
            finally
            {
                if (all != null) Marshal.ReleaseComObject(all);
                if (en != null) Marshal.ReleaseComObject(en);
            }
            return list;
        }

        private static string NameOf(IMMDevice dev)
        {
            IPropertyStore store = null;
            try
            {
                if (dev.OpenPropertyStore(ReadOnly, out store) != 0 || store == null) return "";
                PropVariant v;
                if (store.GetValue(ref FriendlyName, out v) != 0) return "";
                try { return v.Type == TextValue && v.Value != IntPtr.Zero ? Marshal.PtrToStringUni(v.Value) ?? "" : ""; }
                finally { PropVariantClear(ref v); }
            }
            catch (Exception) { return ""; }
            finally { if (store != null) Marshal.ReleaseComObject(store); }
        }

        /// <summary>
        /// Every output (Render) or microphone (Capture) that is switched on, with the name Windows gives it and a
        /// mark on the default one. Read fresh and released again on the calling thread; nothing is changed.
        /// </summary>
        internal static List<SoundDevice> Devices(int flow)
        {
            var list = new List<SoundDevice>();
            IMMDeviceEnumerator en = null;
            IMMDeviceCollection all = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                SoundDevice chosen = DefaultOf(en, flow, false);
                uint n;
                if (en.EnumAudioEndpoints(flow, StateActive, out all) != 0 || all == null || all.GetCount(out n) != 0) return list;
                for (uint i = 0; i < n && i < 32; i++)
                {
                    IMMDevice dev = null;
                    try
                    {
                        string id;
                        if (all.Item(i, out dev) != 0 || dev == null || dev.GetId(out id) != 0 || string.IsNullOrEmpty(id)) continue;
                        list.Add(new SoundDevice { Id = id, Name = NameOf(dev), IsDefault = chosen != null && chosen.Id == id });
                    }
                    catch (Exception) { }
                    finally { if (dev != null) Marshal.ReleaseComObject(dev); }
                }
            }
            catch (Exception) { }
            finally
            {
                if (all != null) Marshal.ReleaseComObject(all);
                if (en != null) Marshal.ReleaseComObject(en);
            }
            return list;
        }

        /// <summary>The default output or the default microphone with its name. Null when there is none.</summary>
        internal static SoundDevice DefaultDevice(int flow)
        {
            IMMDeviceEnumerator en = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                return DefaultOf(en, flow, true);
            }
            catch (Exception) { return null; }
            finally { if (en != null) Marshal.ReleaseComObject(en); }
        }

        private static SoundDevice DefaultOf(IMMDeviceEnumerator en, int flow, bool named)
        {
            IMMDevice dev = null;
            try
            {
                string id;
                if (en.GetDefaultAudioEndpoint(flow, RoleOf(flow), out dev) != 0 || dev == null || dev.GetId(out id) != 0 || string.IsNullOrEmpty(id)) return null;
                return new SoundDevice { Id = id, Name = named ? NameOf(dev) : "", IsDefault = true };
            }
            catch (Exception) { return null; }
            finally { if (dev != null) Marshal.ReleaseComObject(dev); }
        }

        /// <summary>Does this Windows offer the way to choose where all sound goes? Asking changes nothing.</summary>
        internal static bool CanSetDefaultOutput()
        {
            object o = null;
            try
            {
                o = new PolicyConfigClientCom();
                return o is IPolicyConfig;
            }
            catch (Exception) { return false; }
            finally { if (o != null) { try { Marshal.ReleaseComObject(o); } catch (Exception) { } } }
        }

        /// <summary>
        /// Sends all sound to this output: it becomes Windows' default for everything (console, music, calls).
        /// Called only from AudioMixer.SetOutput, after its gate; a test run is refused here once more. False = Windows
        /// did not allow it (nothing is retried and nothing else is touched).
        /// </summary>
        internal static bool SetDefaultOutput(string id)
        {
            if (TestArgs.Active || string.IsNullOrEmpty(id)) return false;
            object o = null;
            try
            {
                o = new PolicyConfigClientCom();
                var policy = o as IPolicyConfig;
                if (policy == null) return false;
                foreach (int role in new[] { EConsole, EMultimedia, ECommunications })
                    if (policy.SetDefaultEndpoint(id, role) < 0) return false;
                return true;
            }
            catch (Exception) { return false; }
            finally { if (o != null) { try { Marshal.ReleaseComObject(o); } catch (Exception) { } } }
        }

        /// <summary>
        /// Windows' own notice that a sound device came, went or became the default one. Windows calls from a thread
        /// of its own: the handler given here must only post (never wait for the UI thread), and that is also why
        /// taking the notice back cannot hang: Windows waits for a running call to return, and a call never waits.
        /// </summary>
        public sealed class DeviceNotice : IMMNotificationClient, IDisposable
        {
            private IMMDeviceEnumerator _en;
            private readonly Action _changed;

            private DeviceNotice(Action changedOnAnyThread) { _changed = changedOnAnyThread; }

            /// <summary>Null when Windows would not register it (the list then only refreshes when the view opens).</summary>
            public static DeviceNotice Start(Action changedOnAnyThread)
            {
                var n = new DeviceNotice(changedOnAnyThread);
                IMMDeviceEnumerator en = null;
                try
                {
                    en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                    if (en.RegisterEndpointNotificationCallback(n) != 0) { Marshal.ReleaseComObject(en); return null; }
                    n._en = en;
                    return n;
                }
                catch (Exception)
                {
                    if (en != null) { try { Marshal.ReleaseComObject(en); } catch (Exception) { } }
                    return null;
                }
            }

            private int Raise()
            {
                try { if (_en != null) _changed(); } catch (Exception) { }
                return 0;
            }

            int IMMNotificationClient.OnDeviceStateChanged(string id, int state) { return Raise(); }
            int IMMNotificationClient.OnDeviceAdded(string id) { return Raise(); }
            int IMMNotificationClient.OnDeviceRemoved(string id) { return Raise(); }
            int IMMNotificationClient.OnDefaultDeviceChanged(int dataFlow, int role, string id) { return Raise(); }
            int IMMNotificationClient.OnPropertyValueChanged(string id, PropertyKey key) { return 0; } // levels and formats: far too chatty, and not a change of the list

            public void Dispose()
            {
                IMMDeviceEnumerator en = _en;
                _en = null;
                if (en == null) return;
                try { en.UnregisterEndpointNotificationCallback(this); } catch (Exception) { }
                try { Marshal.ReleaseComObject(en); } catch (Exception) { }
            }
        }

        /// <summary>The default speakers' (or the default microphone's) master volume. Create and use on one thread; re-create after a device change.</summary>
        public sealed class Endpoint : IDisposable
        {
            private IAudioEndpointVolume _vol;
            private Endpoint(IAudioEndpointVolume v) { _vol = v; }

            public static Endpoint Open()
            {
                var v = Activate(typeof(IAudioEndpointVolume).GUID) as IAudioEndpointVolume;
                return v == null ? null : new Endpoint(v);
            }

            /// <summary>The default microphone: only its mute is ever read or set, never its level.</summary>
            public static Endpoint OpenMic()
            {
                var v = Activate(typeof(IAudioEndpointVolume).GUID, Capture) as IAudioEndpointVolume;
                return v == null ? null : new Endpoint(v);
            }

            public bool Get(out double level, out bool muted)
            {
                level = 0; muted = false;
                try
                {
                    float f;
                    if (_vol == null || _vol.GetMasterVolumeLevelScalar(out f) != 0) return false;
                    bool m;
                    _vol.GetMute(out m);
                    level = f; muted = m;
                    return true;
                }
                catch (Exception) { return false; }
            }

            public bool Set(double level, bool? mute)
            {
                try
                {
                    if (_vol == null || TestArgs.Active) return false; // a test run never reaches Windows here, whoever calls
                    Guid ctx = Guid.Empty;
                    float f = (float)Math.Max(0, Math.Min(1, level));
                    if (_vol.SetMasterVolumeLevelScalar(f, ref ctx) != 0) return false;
                    if (mute.HasValue) _vol.SetMute(mute.Value, ref ctx);
                    return true;
                }
                catch (Exception) { return false; }
            }

            /// <summary>Mutes or un-mutes without touching the level.</summary>
            public bool Mute(bool mute)
            {
                try
                {
                    if (_vol == null || TestArgs.Active) return false;
                    Guid ctx = Guid.Empty;
                    return _vol.SetMute(mute, ref ctx) >= 0; // 1 = it already was
                }
                catch (Exception) { return false; }
            }

            public void Dispose()
            {
                if (_vol != null) { try { Marshal.ReleaseComObject(_vol); } catch (Exception) { } _vol = null; }
            }
        }

        /// <summary>How loud the default speakers are right now (0..1 peak). Create and use on one thread.</summary>
        public sealed class Meter : IDisposable
        {
            private IAudioMeterInformation _meter;
            private Meter(IAudioMeterInformation m) { _meter = m; }

            public static Meter Open()
            {
                var m = Activate(typeof(IAudioMeterInformation).GUID) as IAudioMeterInformation;
                return m == null ? null : new Meter(m);
            }

            /// <summary>
            /// The default microphone's level as Windows itself measures it. Nothing is recorded or listened to by this
            /// app, so the level only moves while some program is using the microphone.
            /// </summary>
            public static Meter OpenMic()
            {
                var m = Activate(typeof(IAudioMeterInformation).GUID, Capture) as IAudioMeterInformation;
                return m == null ? null : new Meter(m);
            }

            /// <summary>Returns -1 when the device went away (unplugged / default changed): open a new meter.</summary>
            public double Peak()
            {
                try
                {
                    float p;
                    if (_meter == null || _meter.GetPeakValue(out p) != 0) return -1;
                    return p;
                }
                catch (Exception) { return -1; }
            }

            public void Dispose()
            {
                if (_meter != null) { try { Marshal.ReleaseComObject(_meter); } catch (Exception) { } _meter = null; }
            }
        }
    }

    /// <summary>Master volume of the PC's default speakers, for the scroll wheel on the small island (UI thread only).</summary>
    internal sealed class SystemVolume : IDisposable
    {
        private CoreAudio.Endpoint _ep;
        private DateTime _openedUtc = DateTime.MinValue;
        private double _wheel;

        private CoreAudio.Endpoint Ep()
        {
            // re-open now and then so a change of the default device (headphones, HDMI) is followed
            if (_ep == null || (DateTime.UtcNow - _openedUtc).TotalSeconds > 5)
            {
                if (_ep != null) _ep.Dispose();
                _ep = CoreAudio.Endpoint.Open();
                _openedUtc = DateTime.UtcNow;
            }
            return _ep;
        }

        public bool Get(out double level, out bool muted)
        {
            level = 0; muted = false;
            SoundDemo demo = AudioMixer.Demo;
            if (demo != null) { level = demo.Master; muted = demo.MasterMuted; return demo.HasOutput; } // a test run never reads the real volume
            CoreAudio.Endpoint e = Ep();
            return e != null && e.Get(out level, out muted);
        }

        /// <summary>All sound goes to another device now: look at that one from the next call on.</summary>
        public void Reopen() { _openedUtc = DateTime.MinValue; }

        /// <summary>
        /// One mouse-wheel movement: 2 % per notch, like the keyboard's volume keys. Turning it up also un-mutes.
        /// Returns the new level (0..1), or -1 when there is no output device.
        /// </summary>
        public double Nudge(int wheelDelta, out bool muted)
        {
            muted = false;
            SoundDemo demo = AudioMixer.Demo;
            CoreAudio.Endpoint e = demo != null ? null : Ep();
            double level;
            if (demo != null ? !Get(out level, out muted) : (e == null || !e.Get(out level, out muted))) { _ep = null; return -1; }
            _wheel += wheelDelta;
            int notches = (int)(_wheel / 120.0);
            if (notches == 0) { if (Math.Abs(wheelDelta) >= 120) notches = Math.Sign(wheelDelta); else return level; }
            _wheel -= notches * 120.0;
            double want = Math.Round((level + notches * 0.02) * 100) / 100.0;
            want = Math.Max(0, Math.Min(1, want));
            bool unmute = notches > 0 && muted;
            if (AudioMixer.Held(SoundLog.Level(AudioMixer.MasterKey, want, unmute ? (bool?)false : null)))
            {
                if (demo != null) demo.SetMaster(want, unmute ? (bool?)false : null);
            }
            else if (e == null || !e.Set(want, unmute ? (bool?)false : null)) { _ep = null; return -1; }
            if (unmute) muted = false;
            return want;
        }

        /// <summary>Sets the level (0..1) and/or the mute of the PC's default speakers. False when there is no output device.</summary>
        public bool Set(double? level, bool? mute)
        {
            CoreAudio.Endpoint e = Ep();
            if (e == null) return false;
            bool ok = true;
            if (level.HasValue) ok = e.Set(level.Value, null);
            if (ok && mute.HasValue) ok = e.Mute(mute.Value);
            if (!ok) _ep = null;
            return ok;
        }

        public void Dispose()
        {
            if (_ep != null) { _ep.Dispose(); _ep = null; }
        }
    }
}
