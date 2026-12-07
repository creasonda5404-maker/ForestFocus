using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>The default microphone as the mixer shows it.</summary>
    internal sealed class MicState
    {
        public bool Present, Muted;
        public string Name = "";
        public List<string> Users = new List<string>(); // the programs that are recording right now
    }

    /// <summary>
    /// The volume of each program: the same numbers Windows' own volume mixer shows and changes. Everything is read
    /// fresh on each call and released again on the calling thread; nothing is hooked, nothing stays open, and no
    /// sound is listened to. A program is only ever asked for its file name (the lightest question Windows allows,
    /// the one Task Manager asks); its memory is never opened, so game protection has nothing to object to.
    /// The same goes for the list of outputs and for the microphone (its mute, and which programs are recording).
    /// Every change (a program's volume, the PC's volume, the output all sound goes to, the microphone's mute) passes
    /// ONE gate first, Held: in a test run it only writes down what would have been done.
    /// </summary>
    internal static class AudioMixer
    {
        public const string SystemKey = AppSound.SystemKey;
        public const string MasterKey = SoundLog.MasterKey;

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, int flags, out IntPtr control);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, int flags, out IntPtr volume);
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator list);
            [PreserveSig] int RegisterSessionNotification(IntPtr notify);
            [PreserveSig] int UnregisterSessionNotification(IntPtr notify);
            [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr notify);
            [PreserveSig] int UnregisterDuckNotification(IntPtr notify);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
        }

        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            [PreserveSig] int GetState(out int state); // 0 quiet, 1 playing, 2 gone
            [PreserveSig] int GetDisplayName(out IntPtr name);
            [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
            [PreserveSig] int GetIconPath(out IntPtr path);
            [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
            [PreserveSig] int GetGroupingParam(out Guid group);
            [PreserveSig] int SetGroupingParam(ref Guid group, ref Guid context);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr notify);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr notify);
            [PreserveSig] int GetSessionIdentifier(out IntPtr id);
            [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
            [PreserveSig] int GetProcessId(out uint pid);
            [PreserveSig] int IsSystemSoundsSession(); // 0 = yes, 1 = no
            [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
        }

        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISimpleAudioVolume
        {
            [PreserveSig] int SetMasterVolume(float level, ref Guid context);
            [PreserveSig] int GetMasterVolume(out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        private const int QueryLimitedInformation = 0x1000;
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(int access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);
        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);

        private delegate void Visit(string key, string name, string file, bool active, ISimpleAudioVolume volume);

        // both are shared with the check for the small island's microphone dot, which runs off the UI thread: lock ByPid
        private static readonly Dictionary<uint, string[]> ByPid = new Dictionary<uint, string[]>();      // process id -> { key, name, file }
        private static readonly Dictionary<string, string> ByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // file -> name
        private static readonly uint Self = (uint)Process.GetCurrentProcess().Id;

        /// <summary>
        /// Test runs only. When Trace is set every change is written to it and none is made: an automated check must
        /// never turn the owner's sound up or down.
        /// </summary>
        public static List<string> Trace;

        private static SoundDemo _demo;
        private static bool _demoRead;

        /// <summary>
        /// Test runs only (null in the real app): the made-up outputs, microphone and programs of --sound-demo. A test
        /// run shows these and never reads the real PC's sound, so its pictures say nothing about what the owner runs.
        /// </summary>
        internal static SoundDemo Demo
        {
            get
            {
                if (!_demoRead)
                {
                    _demoRead = true;
                    if (TestArgs.Active) _demo = SoundDemo.Parse(TestArgs.Get("sound-demo"));
                }
                return _demo;
            }
        }

        /// <summary>
        /// THE gate: every change this app makes to the PC's sound asks here first, with the line that describes it.
        /// True = hold, the change must not reach Windows (any test run: it is only written to Trace as "dry ...").
        /// </summary>
        internal static bool Held(string what)
        {
            if (Trace == null && TestArgs.Active) Trace = new List<string>();
            return SoundGate.Hold(Trace, what);
        }

        /// <summary>Which program has which process id is remembered; forget it now and then (ids get reused).</summary>
        public static void Forget() { lock (ByPid) ByPid.Clear(); }

        private static string PathOf(uint pid)
        {
            IntPtr h = OpenProcess(QueryLimitedInformation, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int n = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref n) && n > 0 ? sb.ToString(0, n) : null;
            }
            finally { CloseHandle(h); }
        }

        private static bool Describe(uint pid, out string key, out string name, out string file)
        {
            lock (ByPid) return DescribeLocked(pid, out key, out name, out file);
        }

        private static bool DescribeLocked(uint pid, out string key, out string name, out string file)
        {
            string[] k;
            if (ByPid.TryGetValue(pid, out k)) { key = k[0]; name = k[1]; file = k[2]; return key.Length > 0; }
            key = ""; name = ""; file = "";
            try
            {
                string path = PathOf(pid);
                if (path != null)
                {
                    file = path;
                    key = MixerName.Key(path);
                    if (!ByPath.TryGetValue(path, out name))
                    {
                        string about = null;
                        try { about = FileVersionInfo.GetVersionInfo(path).FileDescription; } catch (Exception) { }
                        name = MixerName.For(path, about);
                        if (ByPath.Count > 200) ByPath.Clear();
                        ByPath[path] = name;
                    }
                }
                else
                {
                    // Windows would not say where the program lives (it belongs to the system or to another user)
                    using (Process p = Process.GetProcessById((int)pid))
                    {
                        key = MixerName.Key(p.ProcessName);
                        name = MixerName.For(p.ProcessName, null);
                    }
                }
            }
            catch (Exception) { key = ""; }
            if (ByPid.Count > 300) ByPid.Clear();
            ByPid[pid] = new[] { key, name ?? "", file };
            return key.Length > 0;
        }

        /// <summary>
        /// Visits every program's sound session on every output (or, for CoreAudio.Capture, every microphone) that is
        /// switched on. False when there is no such device. A microphone's sessions are only looked at, so they come
        /// without a volume.
        /// </summary>
        private static bool Each(int flow, Visit visit)
        {
            List<object> outputs = CoreAudio.ActivateAll(typeof(IAudioSessionManager2).GUID, flow);
            bool any = false;
            foreach (object o in outputs)
            {
                IAudioSessionEnumerator list = null;
                try
                {
                    var mgr = o as IAudioSessionManager2;
                    int n;
                    if (mgr == null || mgr.GetSessionEnumerator(out list) != 0 || list == null || list.GetCount(out n) != 0) continue;
                    any = true;
                    for (int i = 0; i < n && i < 96; i++)
                    {
                        IAudioSessionControl2 c = null;
                        try
                        {
                            if (list.GetSession(i, out c) != 0 || c == null) continue;
                            int state;
                            if (c.GetState(out state) != 0 || state == 2) continue; // the program has gone
                            string key, name, file = "";
                            if (c.IsSystemSoundsSession() == 0) { key = SystemKey; name = "System sounds"; }
                            else
                            {
                                uint pid;
                                if (c.GetProcessId(out pid) < 0 || pid == 0 || pid == Self) continue;
                                if (!Describe(pid, out key, out name, out file)) continue;
                            }
                            if (flow == CoreAudio.Capture) { visit(key, name, file, state == 1, null); continue; }
                            var vol = c as ISimpleAudioVolume; // the same object, asked for its volume side
                            if (vol != null) visit(key, name, file, state == 1, vol);
                        }
                        catch (Exception) { }
                        finally { if (c != null) Marshal.ReleaseComObject(c); }
                    }
                }
                catch (Exception) { }
                finally
                {
                    if (list != null) Marshal.ReleaseComObject(list);
                    try { Marshal.ReleaseComObject(o); } catch (Exception) { }
                }
            }
            return any;
        }

        /// <summary>
        /// The programs that have a sound output open, one line per program (a browser's many helpers count as one),
        /// by name with Windows' own sounds last: the order never changes under your mouse just because something
        /// started or stopped playing. Null when the PC has no sound output.
        /// </summary>
        public static List<AppSound> Apps()
        {
            SoundDemo demo = Demo;
            return demo != null ? demo.AppsNow() : RealApps();
        }

        /// <summary>The same list read from Windows, whatever kind of run this is. Only reads.</summary>
        internal static List<AppSound> RealApps()
        {
            var list = new List<AppSound>();
            bool ok = Each(CoreAudio.Render, (key, name, file, active, vol) =>
            {
                float level;
                bool muted;
                if (vol.GetMasterVolume(out level) != 0) return;
                if (vol.GetMute(out muted) != 0) muted = false;
                // several helpers of one program: show the loudest, call it muted only when all of them are
                MixerList.Add(list, key, name, file, level, muted, active);
            });
            if (!ok) return null;
            MixerList.Finish(list);
            return list;
        }

        /// <summary>Sets one program's volume (0..1) and/or mute, all of its helpers together. False when it is not there any more.</summary>
        public static bool Set(string key, double? level, bool? mute)
        {
            if (string.IsNullOrEmpty(key) || key == MasterKey) return false;
            if (level.HasValue && double.IsNaN(level.Value)) return false;
            if (Held(SoundLog.Level(key, level, mute))) return Demo == null || Demo.SetApp(key, level, mute);
            bool any = false;
            Guid context = Guid.Empty;
            Each(CoreAudio.Render, (k, name, file, active, vol) =>
            {
                if (k != key) return;
                if (level.HasValue) vol.SetMasterVolume((float)Math.Max(0, Math.Min(1, level.Value)), ref context);
                if (mute.HasValue) vol.SetMute(mute.Value, ref context);
                any = true;
            });
            return any;
        }

        /// <summary>Sets the PC's own volume (0..1) and/or mute: the default speakers, like the keyboard's volume keys.</summary>
        public static bool SetMaster(SystemVolume speakers, double? level, bool? mute)
        {
            if (speakers == null || (level.HasValue && double.IsNaN(level.Value))) return false;
            if (Held(SoundLog.Level(MasterKey, level, mute))) return Demo == null || Demo.SetMaster(level, mute);
            return speakers.Set(level, mute);
        }

        // ---------------------------------------------------------------- where the sound goes

        /// <summary>Every output that is switched on, as Windows names it, with a mark on the one all sound goes to.</summary>
        public static List<SoundDevice> Outputs()
        {
            SoundDemo demo = Demo;
            return demo != null ? demo.OutputsNow() : CoreAudio.Devices(CoreAudio.Render);
        }

        /// <summary>False on a Windows that does not offer the change: the picker then only shows the device.</summary>
        public static bool CanSetOutput()
        {
            SoundDemo demo = Demo;
            return demo != null ? !demo.ReadOnly : CoreAudio.CanSetDefaultOutput();
        }

        /// <summary>Sends all sound to this output. Only ever called for a click on it. False = Windows did not allow the change.</summary>
        public static bool SetOutput(SoundDevice device)
        {
            if (device == null || string.IsNullOrEmpty(device.Id)) return false;
            if (Held(SoundLog.Output(device.Name))) return Demo != null && Demo.SetOutput(device.Id);
            return CoreAudio.SetDefaultOutput(device.Id);
        }

        // ---------------------------------------------------------------- the microphone

        /// <summary>
        /// The default microphone: its name, its mute and the programs that are recording from any microphone right
        /// now. Read fresh and released on the calling thread (the UI thread, or the dot's own check).
        /// </summary>
        public static MicState Mic()
        {
            SoundDemo demo = Demo;
            if (demo != null) return new MicState { Present = demo.HasMic, Name = demo.HasMic ? demo.MicName : "", Muted = demo.MicMuted, Users = MicText.Names(demo.MicUsers) };
            return RealMic();
        }

        /// <summary>The same read from Windows, whatever kind of run this is. Only reads.</summary>
        internal static MicState RealMic()
        {
            var m = new MicState();
            SoundDevice d = CoreAudio.DefaultDevice(CoreAudio.Capture);
            if (d == null) return m;
            m.Present = true;
            m.Name = DeviceNames.Clean(d.Name);
            using (CoreAudio.Endpoint e = CoreAudio.Endpoint.OpenMic())
            {
                double level;
                bool muted;
                if (e != null && e.Get(out level, out muted)) m.Muted = muted;
            }
            var names = new List<string>();
            Each(CoreAudio.Capture, (key, name, file, active, vol) => { if (active && key != SystemKey) names.Add(name); });
            m.Users = MicText.Names(names);
            return m;
        }

        /// <summary>Mutes or un-mutes the default microphone. Only ever called for a click on its button.</summary>
        public static bool SetMicMute(bool mute)
        {
            if (Held(SoundLog.Mic(mute))) return Demo != null && Demo.SetMicMute(mute);
            using (CoreAudio.Endpoint e = CoreAudio.Endpoint.OpenMic()) return e != null && e.Mute(mute);
        }
    }

    /// <summary>
    /// The microphone's level for the bar in the mixer, as Windows measures it (0..1). It is opened when first asked
    /// and closed with the view. This app records nothing, so the level only moves while a program uses the microphone.
    /// </summary>
    internal sealed class MicMeter : IDisposable
    {
        private CoreAudio.Meter _meter;
        private DateTime _triedUtc = DateTime.MinValue;

        public double Peak()
        {
            SoundDemo demo = AudioMixer.Demo;
            if (demo != null) return demo.HasMic && demo.MicUsers.Count > 0 ? demo.MicPeak : 0;
            if (_meter == null)
            {
                if ((DateTime.UtcNow - _triedUtc).TotalSeconds < 2) return 0; // no microphone: look again now and then, not at every tick
                _triedUtc = DateTime.UtcNow;
                _meter = CoreAudio.Meter.OpenMic();
                if (_meter == null) return 0;
            }
            double p = _meter.Peak();
            if (p >= 0) return p;
            Reset();
            return 0;
        }

        /// <summary>The default microphone changed: open the new one at the next question.</summary>
        public void Reset()
        {
            if (_meter != null) { _meter.Dispose(); _meter = null; }
        }

        public void Dispose() { Reset(); }
    }
}
