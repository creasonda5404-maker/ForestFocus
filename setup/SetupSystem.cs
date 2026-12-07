using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Text;
using System.Threading;
using Microsoft.Win32;

// The PC as Setup and Uninstall reach it: files, the registry, the Start menu, other programs. Every write,
// delete and program start goes through Machine, and Machine asks Places first. A run with /testroot therefore
// cannot leave its test root, whatever the code above it asks for.
namespace ForestFocus.Setup
{
    /// <summary>The file of /log=FILE: one line per step and the full text of an error. Nothing else is written to it.</summary>
    internal sealed class Log
    {
        private readonly string _file;

        public Log(string file) { _file = file; }

        public void Line(string text)
        {
            if (_file == null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file));
                File.AppendAllText(_file, DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + text + "\r\n", new UTF8Encoding(false));
            }
            catch (Exception) { }   // a log that cannot be written never stops the work
        }

        public void Error(string during, Exception ex) { Line(during + ": " + ex); }
    }

    /// <summary>What the build put inside this program.</summary>
    internal static class Embedded
    {
        private static readonly Assembly Me = Assembly.GetExecutingAssembly();

        public static Stream Open(string name)
        {
            Stream s = Me.GetManifestResourceStream(name);
            if (s == null) throw new SetupException(Problem.Damaged, name);
            return s;
        }

#if !UNINSTALLER
        public static bool Has(string name) { return Me.GetManifestResourceInfo(name) != null; }
#endif
    }

#if !UNINSTALLER
    /// <summary>A registry value as it was, so it can be put back.</summary>
    internal sealed class KeptValue
    {
        public string Name;
        public object Value;                // null = there was none
        public RegistryValueKind Kind;
    }
#endif

    internal sealed class Machine
    {
        private const int PatienceMs = 3000;          // how long a file that is in use is tried again
        private const int TopLeafWaitMs = 90000;

        public readonly Places Places;
        public readonly Log Log;

        public Machine(Places places, Log log) { Places = places; Log = log; }

        // ------------------------------------------------------------------ what is on this PC

#if !UNINSTALLER
        /// <summary>64-bit Windows 10 (1903) or later with .NET Framework 4.8 or later? Only reads.</summary>
        public static Requirement Meets()
        {
            int release = 0;
            try
            {
                using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey net = machine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                {
                    object value = net == null ? null : net.GetValue("Release");
                    if (value is int) release = (int)value;
                }
            }
            catch (Exception) { }   // unreadable counts as missing
            Version windows = Environment.OSVersion.Version;
            return Requirements.Check(Environment.Is64BitOperatingSystem, windows.Major, windows.Build, release);
        }
#endif

        public Found Look(bool topLeafCarried)
        {
            var f = new Found();
            string key = Places.UninstallKey;
            f.EntryExists = KeyExists(key);
            string dir = Read(key, "InstallLocation") as string;
            if (dir != null && Paths.IsInstallDir(dir) && Places.Allows(dir)) f.InstallDir = Paths.Normalize(dir);
            f.Installed = f.InstallDir != null && File.Exists(Path.Combine(f.InstallDir, FileList.AppExe));
            f.Files = Read(key, "Files") as string[];
            f.TerminalLook = IsOne(Read(key, "TerminalLook")) && File.Exists(Places.FragmentFile);
            f.TopLeafBySetup = IsOne(Read(key, "TopLeafBySetup"));
            f.StartupOn = Entry.StartupIsOn(Read(Places.RunKey, Entry.RunName) as string, Read(Places.StartupApprovedKey, Entry.RunName) as byte[]);
            f.TerminalThere = File.Exists(Places.TerminalExe);
            f.TopLeafInstalled = KeyExists(Places.TopLeafKey);
            f.TopLeafCarried = topLeafCarried;
            return f;
        }

        private static bool IsOne(object value) { return value is int && (int)value == 1; }

        // ------------------------------------------------------------------ files

        /// <summary>Stops anything that would leave the test root. In a real run every path passes.</summary>
        public void Check(string path)
        {
            if (!Places.Allows(path)) throw new SetupException(Problem.OutsideTestRoot, path);
        }

        /// <summary>
        /// File work with a little patience (a virus scanner may hold a new file for a moment), and with the error
        /// turned into a sentence for a person. The technical text travels along for the log.
        /// </summary>
        private void Work(string path, Action action)
        {
            Check(path);
            Stopwatch clock = Stopwatch.StartNew();
            while (true)
            {
                try { action(); return; }
                catch (Exception ex)
                {
                    if (!(ex is IOException) && !(ex is UnauthorizedAccessException)) throw;
                    Problem problem = ex is UnauthorizedAccessException ? Problem.NoAccess : Problems.FromError(ex.HResult);
                    if (problem == Problem.FileInUse && clock.ElapsedMilliseconds < PatienceMs) { Thread.Sleep(150); continue; }
                    throw new SetupException(problem, problem == Problem.NoAccess ? Path.GetDirectoryName(path) : Path.GetFileName(path), ex);
                }
            }
        }

        public void CreateDirectory(string dir)
        {
            try { Work(dir, () => Directory.CreateDirectory(dir)); }
            catch (SetupException ex)
            {
                if (ex.Problem != Problem.Unexpected) throw;
                throw new SetupException(Problem.BadFolder, dir, ex);   // a drive that is not there, a file of that name: this folder cannot be made
            }
        }

        /// <summary>Writes a file (replacing one of that name) and returns its length.</summary>
        public long Write(string path, Stream content)
        {
            long length = 0;
            Work(path, () =>
            {
                content.Position = 0;
                using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    content.CopyTo(file);
                    length = file.Length;
                }
            });
            return length;
        }

#if !UNINSTALLER
        public void Write(string path, byte[] content)
        {
            using (var stream = new MemoryStream(content, false)) Write(path, stream);
        }

        public void Move(string from, string to)
        {
            Check(to);
            Work(from, () => File.Move(from, to));
        }
#endif

        /// <summary>Deletes one file. A file that is not there is fine.</summary>
        public void Delete(string path)
        {
            Work(path, () =>
            {
                if (!File.Exists(path)) return;
                FileAttributes attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                File.Delete(path);
            });
        }

        /// <summary>Deletes one file when that is possible; a file that stays is only noted in the log.</summary>
        public bool TryDelete(string path)
        {
            try { Delete(path); return true; }
            catch (SetupException ex) { Log.Error("Could not delete " + path, ex); return false; }
        }

        /// <summary>Removes a folder when it is empty. A folder that holds anything stays.</summary>
        public void RemoveIfEmpty(string dir)
        {
            Check(dir);
            try
            {
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir, false);
            }
            catch (IOException ex) { Log.Error("Could not remove the folder " + dir, ex); }
            catch (UnauthorizedAccessException ex) { Log.Error("Could not remove the folder " + dir, ex); }
        }

        // ------------------------------------------------------------------ registry (the user's own part only)

        private void CheckKey(string key)
        {
            if (!Places.AllowsKey(key)) throw new SetupException(Problem.OutsideTestRoot, @"HKCU\" + key);
        }

        public bool KeyExists(string key)
        {
            CheckKey(key);
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key, false)) return k != null;
        }

        /// <summary>A value as it is stored, or null when the key or the value is not there.</summary>
        public object Read(string key, string name)
        {
            CheckKey(key);
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key, false))
                return k == null ? null : k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }

        public void DeleteValue(string key, string name)
        {
            CheckKey(key);
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key, true))
                if (k != null) k.DeleteValue(name, false);
        }

        /// <summary>Removes the Installed apps entry of Forest Focus. This is the only key these programs ever delete.</summary>
        public void DeleteEntry()
        {
            string key = Places.UninstallKey;
            CheckKey(key);
            Registry.CurrentUser.DeleteSubKeyTree(key, false);
        }

#if !UNINSTALLER
        public void Write(string key, string name, object value, RegistryValueKind kind)
        {
            CheckKey(key);
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(key)) k.SetValue(name, value, kind);
        }

        public KeptValue Keep(string key, string name)
        {
            CheckKey(key);
            var kept = new KeptValue { Name = name };
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key, false))
            {
                if (k == null) return kept;
                kept.Value = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (kept.Value != null) kept.Kind = k.GetValueKind(name);
            }
            return kept;
        }

        public void PutBack(string key, KeptValue kept)
        {
            if (kept.Value == null) DeleteValue(key, kept.Name);
            else Write(key, kept.Name, kept.Value, kept.Kind);
        }

        /// <summary>Every value of the Installed apps entry as it is now; null when there is no entry.</summary>
        public KeptValue[] KeepEntry()
        {
            string key = Places.UninstallKey;
            CheckKey(key);
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key, false))
            {
                if (k == null) return null;
                var list = new List<KeptValue>();
                foreach (string name in k.GetValueNames())
                    list.Add(new KeptValue { Name = name, Value = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames), Kind = k.GetValueKind(name) });
                return list.ToArray();
            }
        }

        public void PutEntryBack(KeptValue[] kept)
        {
            DeleteEntry();
            if (kept == null) return;
            foreach (KeptValue v in kept) Write(Places.UninstallKey, v.Name, v.Value, v.Kind);
        }

        // ------------------------------------------------------------------ the Start menu

        public void CreateShortcut(string link, string target, string description)
        {
            CreateDirectory(Path.GetDirectoryName(link));
            Check(link);
            Shortcut.Create(link, target, description);
        }

        // ------------------------------------------------------------------ other programs

        /// <summary>
        /// Starts Forest Focus (or TopLeaf) once it is installed. In a test root nothing is started: the command
        /// line is written down in launch-calls.txt.
        /// It is started through the shell, as a double-click does it. Started directly, the app would take along
        /// the output of whoever started Setup, and a script that reads what a silent run says would wait for as
        /// long as the app runs.
        /// </summary>
        public bool StartProgram(string exe)
        {
            if (Places.IsTest) { WriteDown(Places.LaunchCallsFile, "\"" + exe + "\""); return true; }
            try
            {
                Process p = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true });
                if (p != null) p.Dispose();
                return true;
            }
            catch (Exception ex) { Log.Error("Could not start " + exe, ex); return false; }
        }

        /// <summary>
        /// Runs TopLeaf's own setup file and waits for it, 90 seconds at most. In a test root the file is never
        /// run: its command line is written down in topleaf-calls.txt and the redirected TopLeaf key is made the
        /// way the real setup makes the real one (while the marker topleaf-fails.txt exists, it "fails" instead).
        /// </summary>
        public bool RunTopLeafSetup(string file, string arguments)
        {
            if (!Places.IsTest) return RunAndWait(file, arguments, Stopwatch.StartNew());
            WriteDown(Places.TopLeafCallsFile, "\"" + file + "\" " + arguments);
            if (File.Exists(Places.TopLeafFailsMarker)) return false;
            string dir = Path.Combine(Places.LocalAppData, @"Programs\TopLeaf");
            Write(Places.TopLeafKey, "DisplayName", "TopLeaf", RegistryValueKind.String);
            Write(Places.TopLeafKey, "InstallLocation", dir, RegistryValueKind.String);
            Write(Places.TopLeafKey, "QuietUninstallString", "\"" + Path.Combine(dir, "Uninstall TopLeaf.exe") + "\" /uninstall /silent", RegistryValueKind.String);
            return true;
        }
#else
        // ------------------------------------------------------------------ other programs

        /// <summary>
        /// Runs TopLeaf's own uninstaller and waits until TopLeaf's key is gone, 90 seconds at most. In a test root
        /// the command line is only written down and the redirected key is removed (unless the marker says "fail").
        /// </summary>
        public bool RunTopLeafUninstall(string file, string arguments)
        {
            string key = Places.TopLeafKey;
            if (Places.IsTest)
            {
                WriteDown(Places.TopLeafCallsFile, "\"" + file + "\" " + arguments);
                CheckKey(key);
                if (!File.Exists(Places.TopLeafFailsMarker)) Registry.CurrentUser.DeleteSubKeyTree(key, false);
                return !KeyExists(key);
            }
            Stopwatch clock = Stopwatch.StartNew();
            if (!RunAndWait(file, arguments, clock)) return false;
            // TopLeaf's uninstaller finishes from a copy of itself, so its key goes a moment after it has returned
            while (KeyExists(key) && clock.ElapsedMilliseconds < TopLeafWaitMs) Thread.Sleep(200);
            return !KeyExists(key);
        }

        /// <summary>Starts the uninstaller's copy in the temporary folder. It is one of our own files, so it also starts in a test root (it lies inside it).</summary>
        public bool StartCopy(string copy, string arguments)
        {
            Check(copy);
            try
            {
                Process p = Process.Start(new ProcessStartInfo(copy, arguments) { WorkingDirectory = Path.GetDirectoryName(copy), UseShellExecute = false });
                if (p != null) p.Dispose();
                return true;
            }
            catch (Exception ex) { Log.Error("Could not start the copy " + copy, ex); return false; }
        }

        /// <summary>
        /// Lets a hidden cmd.exe delete this one file a moment after this program has ended. The command line is
        /// the fixed one of TempCopy.DeleteArguments: wait, delete that file, nothing else.
        /// </summary>
        public void DeleteLater(string file)
        {
            Check(file);
            string arguments = TempCopy.DeleteArguments(file);
            if (arguments == null) { Log.Line("The copy stays where it is: " + file); return; }
            try
            {
                string system = Environment.SystemDirectory;
                Process p = Process.Start(new ProcessStartInfo(Path.Combine(system, "cmd.exe"), arguments)
                    { WorkingDirectory = system, UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
                if (p != null) p.Dispose();
            }
            catch (Exception ex) { Log.Error("Could not remove the copy " + file, ex); }
        }
#endif

        private bool RunAndWait(string file, string arguments, Stopwatch clock)
        {
            try
            {
                if (!Paths.IsFull(file) || !File.Exists(file)) { Log.Line("Not found: " + file); return false; }
                using (Process p = Process.Start(new ProcessStartInfo(file, arguments) { WorkingDirectory = Path.GetDirectoryName(file), UseShellExecute = false }))
                {
                    // its exit code is not judged: afterwards TopLeaf's own key says whether it worked
                    return p != null && p.WaitForExit((int)Math.Max(1, TopLeafWaitMs - clock.ElapsedMilliseconds));
                }
            }
            catch (Exception ex) { Log.Error("Could not run " + file, ex); return false; }
        }

        private void WriteDown(string file, string line)
        {
            Check(file);
            File.AppendAllText(file, line + "\r\n", new UTF8Encoding(false));
        }
    }

    /// <summary>The app's own two signals (src\App\Program.cs): its one-copy mark and its "please close" event.</summary>
    internal static class Signals
    {
        public static bool MarkExists(string name)
        {
            try
            {
                Mutex mark;
                if (!Mutex.TryOpenExisting(name, MutexRights.Synchronize, out mark)) return false;
                mark.Dispose();   // at once: a mark that is held open here would keep a new copy of the app from starting
                return true;
            }
            catch (UnauthorizedAccessException) { return true; }   // it is there, and not ours to open
        }

        /// <summary>Sets the event when a running copy has made it. It is never created here.</summary>
        public static void AskToClose(string name)
        {
            try
            {
                EventWaitHandle signal;
                if (!EventWaitHandle.TryOpenExisting(name, EventWaitHandleRights.Modify, out signal)) return;
                using (signal) signal.Set();
            }
            catch (UnauthorizedAccessException) { }   // then it cannot be asked; the wait below decides
        }
    }

    /// <summary>
    /// Running copies of the app. Only processes named like the app are looked at, only with the "limited
    /// information" right, and a process is only ever ended when its program file is exactly the given one.
    /// </summary>
    internal static class Processes
    {
        private const int Terminate = 0x0001, QueryLimitedInformation = 0x1000, Synchronize = 0x00100000;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(int access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint id);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TerminateProcess(IntPtr process, uint exitCode);

        [DllImport("kernel32.dll")]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);

        /// <summary>The ids of the running copies whose program file is exactly <paramref name="appExe"/>.</summary>
        public static List<int> RunningFrom(string appExe)
        {
            var ids = new List<int>();
            if (!string.Equals(Path.GetFileName(appExe), FileList.AppExe, StringComparison.OrdinalIgnoreCase)) return ids;
            foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(FileList.AppExe)))
            {
                using (p)
                {
                    IntPtr handle = OpenProcess(QueryLimitedInformation, false, (uint)p.Id);
                    if (handle == IntPtr.Zero) continue;
                    try { if (Paths.Same(FileOf(handle), appExe)) ids.Add(p.Id); }
                    finally { CloseHandle(handle); }
                }
            }
            return ids;
        }

        /// <summary>Ends one process, but only if its program file is (still) exactly <paramref name="appExe"/>.</summary>
        public static bool End(int id, string appExe)
        {
            IntPtr handle = OpenProcess(Terminate | Synchronize | QueryLimitedInformation, false, (uint)id);
            if (handle == IntPtr.Zero) return false;
            try
            {
                if (!Paths.Same(FileOf(handle), appExe)) return false;   // the id belongs to another program by now
                if (!TerminateProcess(handle, 1)) return false;
                WaitForSingleObject(handle, 5000);
                return true;
            }
            finally { CloseHandle(handle); }
        }

        private static string FileOf(IntPtr process)
        {
            var path = new StringBuilder(1024);
            int size = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref size) && size > 0 ? path.ToString(0, size) : null;
        }
    }

    /// <summary>Closes a running Forest Focus the way the app itself offers (ForestFocus.exe --exit does the same).</summary>
    internal static class AppCloser
    {
        private const int WaitMs = 10000;

        public static bool IsRunning(Places places, string targetExe)
        {
            return Signals.MarkExists(places.AppMutexName) || Processes.RunningFrom(targetExe).Count > 0;
        }

        /// <summary>
        /// Asks the running copy to close, wherever it runs from, and waits up to 10 seconds. After that only a copy
        /// whose file is <paramref name="targetExe"/> is ended by force. False when a copy from another folder is
        /// still running afterwards.
        /// </summary>
        public static bool Close(Machine m, string targetExe, out bool ranFromTarget)
        {
            string mark = m.Places.AppMutexName;
            ranFromTarget = Processes.RunningFrom(targetExe).Count > 0;
            Signals.AskToClose(m.Places.ExitEventName);
            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < WaitMs)
            {
                if (!Signals.MarkExists(mark) && Processes.RunningFrom(targetExe).Count == 0) return true;
                Thread.Sleep(100);
            }
            bool ended = false;
            foreach (int id in Processes.RunningFrom(targetExe))
            {
                bool gone = Processes.End(id, targetExe);
                ended |= gone;
                m.Log.Line(gone ? "It did not close by itself and was ended" : "It did not close and could not be ended");
            }
            for (int i = 0; ended && i < 30 && Signals.MarkExists(mark); i++) Thread.Sleep(100);   // the mark of an ended copy goes with it
            bool free = !Signals.MarkExists(mark);
            if (!free) m.Log.Line("A copy from another folder is still running; it is left alone");
            return free;
        }
    }

    /// <summary>Start menu shortcuts through the shell's own, documented interface (IShellLink).</summary>
    internal static class Shortcut
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr findData, int flags);
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int size);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int show);
            void SetShowCmd(int show);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, int reserved);
            void Resolve(IntPtr window, int flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0000010b-0000-0000-C000-000000000046")]
        private interface IPersistFile
        {
            void GetClassID(out Guid id);
            [PreserveSig] int IsDirty();
            void Load([MarshalAs(UnmanagedType.LPWStr)] string file, int mode);
            void Save([MarshalAs(UnmanagedType.LPWStr)] string file, [MarshalAs(UnmanagedType.Bool)] bool remember);
        }

#if !UNINSTALLER
        public static void Create(string link, string target, string description)
        {
            var shell = (IShellLinkW)new ShellLink();
            try
            {
                shell.SetPath(target);
                shell.SetWorkingDirectory(Path.GetDirectoryName(target));
                shell.SetDescription(description);
                shell.SetIconLocation(target, 0);
                ((IPersistFile)shell).Save(link, true);
            }
            finally { Marshal.ReleaseComObject(shell); }
        }
#else
        /// <summary>The program a shortcut points at, as it is stored in the file (nothing is searched or repaired); null when it cannot be read.</summary>
        public static string TargetOf(string link)
        {
            try
            {
                var shell = (IShellLinkW)new ShellLink();
                try
                {
                    ((IPersistFile)shell).Load(link, 0);
                    var target = new StringBuilder(1024);
                    shell.GetPath(target, target.Capacity, IntPtr.Zero, 0);
                    return target.Length == 0 ? null : target.ToString();
                }
                finally { Marshal.ReleaseComObject(shell); }
            }
            catch (Exception) { return null; }
        }
#endif
    }
}
