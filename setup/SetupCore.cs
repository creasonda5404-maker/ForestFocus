using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

// Everything Setup and Uninstall decide without a window, a registry or a running program: the command line,
// which places are used (the real ones or a test root), the path rules, the list of files, the text of the
// Windows Terminal fragment and every word the two windows show. Covered by setup\tests\SetupTests.cs.
namespace ForestFocus.Setup
{
    /// <summary>The answer of a pair of switches such as /autostart and /noautostart.</summary>
    public enum Choice { Default, On, Off }

    public static class ExitCodes
    {
        public const int Done = 0, Failed = 1, Cancelled = 2, Refused = 3;
    }

    /// <summary>What the command line asked for. Both programs read it the same way.</summary>
    public sealed class Options
    {
        public bool Silent;
        public bool NoLaunch, TopLeaf;                 // Setup only
        public Choice Autostart, Terminal;             // Setup only
        public bool DeleteData, KeepTopLeaf, Stage2;   // Uninstall only (Stage2: this is the copy in the temporary folder)
        public string Dir, Log;
        public string TestRoot, Instance, Snapshot;    // test switches
        public bool Drive;                             // test switch: with /snapshot and /testroot, press the main button off-screen
        public string DriveClicks;                     // ... after these controls (their names, separated by |)
        public double Scale = 1;                       // test switch: size of the /snapshot pictures
        public string Error;                           // the first thing that was wrong, as a sentence; null = fine
    }

    public static class CommandLine
    {
        public static Options Parse(string[] args, bool uninstaller)
        {
            var o = new Options();
            bool autoOn = false, autoOff = false, termOn = false, termOff = false;
            foreach (string raw in args ?? new string[0])
            {
                string a = (raw ?? "").Trim();
                if (a.Length == 0) continue;
                int eq = a.IndexOf('=');
                string name = (eq >= 0 ? a.Substring(0, eq) : a).ToLowerInvariant();
                string value = eq >= 0 ? a.Substring(eq + 1).Trim().Trim('"').Trim() : null;
                if (name == "/drive" && !string.IsNullOrEmpty(value)) { o.Drive = true; o.DriveClicks = value; continue; }
                bool takesValue = name == "/dir" || name == "/log" || name == "/testroot" || name == "/instance" || name == "/snapshot" || name == "/scale";
                if (takesValue)
                {
                    if (string.IsNullOrEmpty(value)) { Wrong(o, name + " needs a value: " + name + "=..."); continue; }
                    if (name == "/dir") o.Dir = value;
                    else if (name == "/log") o.Log = value;
                    else if (name == "/testroot") o.TestRoot = value;
                    else if (name == "/instance") o.Instance = value;
                    else if (name == "/snapshot") o.Snapshot = value;
                    else
                    {
                        double s;
                        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out s) && s >= 1 && s <= 4) o.Scale = s;
                        else Wrong(o, "/scale needs a number from 1 to 4");
                    }
                    continue;
                }
                bool known = value == null;   // a plain switch has no "=..."
                if (known)
                {
                    if (name == "/silent") o.Silent = true;
                    else if (name == "/drive") o.Drive = true;
                    else if (uninstaller && name == "/deletedata") o.DeleteData = true;
                    else if (uninstaller && name == "/keeptopleaf") o.KeepTopLeaf = true;
                    else if (uninstaller && name == "/stage2") o.Stage2 = true;
                    else if (!uninstaller && name == "/nolaunch") o.NoLaunch = true;
                    else if (!uninstaller && name == "/topleaf") o.TopLeaf = true;
                    else if (!uninstaller && name == "/autostart") autoOn = true;
                    else if (!uninstaller && name == "/noautostart") autoOff = true;
                    else if (!uninstaller && name == "/terminal") termOn = true;
                    else if (!uninstaller && name == "/noterminal") termOff = true;
                    else known = false;
                }
                if (!known) Wrong(o, "Unknown switch: " + a);
            }
            if (autoOn && autoOff) Wrong(o, "/autostart and /noautostart cannot be used together");
            if (termOn && termOff) Wrong(o, "/terminal and /noterminal cannot be used together");
            o.Autostart = autoOn ? Choice.On : (autoOff ? Choice.Off : Choice.Default);
            o.Terminal = termOn ? Choice.On : (termOff ? Choice.Off : Choice.Default);
            if (o.Drive && (o.Snapshot == null || o.TestRoot == null)) Wrong(o, "/drive only works together with /snapshot and /testroot");
            NeedsFullPath(o, "/dir", o.Dir);
            NeedsFullPath(o, "/log", o.Log);
            NeedsFullPath(o, "/testroot", o.TestRoot);
            NeedsFullPath(o, "/snapshot", o.Snapshot);
            return o;
        }

        private static void NeedsFullPath(Options o, string name, string value)
        {
            if (value != null && !Paths.IsFull(value)) Wrong(o, name + " needs a full path that starts with a drive: " + value);
        }

        private static void Wrong(Options o, string sentence)
        {
            if (o.Error == null) o.Error = sentence;
        }

        /// <summary>
        /// What the uninstaller's copy in the temporary folder is started with: everything that was asked for, the
        /// folder that was found, and /stage2.
        /// </summary>
        public static string ForStage2(Options o, string dir)
        {
            var parts = new List<string> { "/stage2", Quote("/dir=" + dir) };
            if (o.Silent) parts.Add("/silent");
            if (o.DeleteData) parts.Add("/deletedata");
            if (o.KeepTopLeaf) parts.Add("/keeptopleaf");
            if (o.Log != null) parts.Add(Quote("/log=" + o.Log));
            if (o.TestRoot != null) parts.Add(Quote("/testroot=" + o.TestRoot));
            if (o.Instance != null) parts.Add(Quote("/instance=" + o.Instance));
            if (o.Snapshot != null) parts.Add(Quote("/snapshot=" + o.Snapshot));
            if (o.Drive) parts.Add(o.DriveClicks == null ? "/drive" : Quote("/drive=" + o.DriveClicks));
            if (o.Scale != 1) parts.Add("/scale=" + o.Scale.ToString(CultureInfo.InvariantCulture));
            return string.Join(" ", parts.ToArray());
        }

        /// <summary>One argument in quotes, by the rule of Windows' own argument reader (a backslash only counts before a quote).</summary>
        public static string Quote(string argument)
        {
            var sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in argument ?? "")
            {
                if (c == '\\') { slashes++; continue; }
                sb.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
                slashes = 0;
                sb.Append(c);
            }
            return sb.Append('\\', slashes * 2).Append('"').ToString();
        }
    }

    /// <summary>
    /// The second lock. A test build (compiled with TESTONLY) does nothing at all without a test root, and it
    /// never puts a window on the screen. Only drawing pictures with /snapshot needs no test root.
    /// </summary>
    public static class Gate
    {
        public const string NeedsTestRoot = "This is a test build: it only works with /testroot=FOLDER. Nothing was done.";
        public const string NeverShows = "This is a test build: it never shows a window. Add /silent or /snapshot=FOLDER. Nothing was done.";

        /// <summary>Null when the run may go on, otherwise the one line that says why not.</summary>
        public static string Check(bool testOnlyBuild, Options o)
        {
            if (!testOnlyBuild) return null;
            bool onlyDraws = o.Snapshot != null && !o.Drive;
            if (o.TestRoot == null && !onlyDraws) return NeedsTestRoot;
            if (!o.Silent && o.Snapshot == null) return NeverShows;
            return null;
        }
    }

    /// <summary>
    /// THE one decision "real or test root". Every folder, registry key and signal name the two programs use is
    /// asked from here, so a run with /testroot has no way to reach a real place.
    /// </summary>
    public sealed class Places
    {
        public const string RealRegBase = @"Software\Microsoft\Windows\CurrentVersion";
        public const string TestRegRoot = @"Software\ForestFocusSetupTest";
        private const string ExitEventBase = @"Local\ForestFocus.Exit.v1";
        private const string AppMutexBase = @"Local\ForestFocus.SingleInstance.v1";
        private const string SetupMutexBase = @"Local\ForestFocus.Setup.v1";

        public readonly bool IsTest;
        public readonly string TestRoot;       // null for the real places
        public readonly string LocalAppData;   // %LOCALAPPDATA%, or <root>\LocalAppData
        public readonly string StartMenu;      // the Start menu's Programs folder, or <root>\StartMenu
        public readonly string Temp;           // the temporary folder, or <root>\Temp
        public readonly string RegBase;        // under HKCU: ...\CurrentVersion, or Software\ForestFocusSetupTest\<name>
        public readonly string Suffix;         // appended to the signal names; never empty in a test root

        private Places(bool test, string root, string local, string startMenu, string temp, string regBase, string suffix)
        {
            IsTest = test; TestRoot = root; LocalAppData = local; StartMenu = startMenu; Temp = temp; RegBase = regBase; Suffix = suffix;
        }

        public static Places For(Options o)
        {
            return o.TestRoot != null ? Test(o.TestRoot, o.Instance) : Real();
        }

        public static Places Real()
        {
            return new Places(false, null,
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                Paths.Normalize(Path.GetTempPath()), RealRegBase, "");
        }

        public static Places Test(string root, string instance)
        {
            if (!Paths.IsFull(root)) throw new SetupException(Problem.BadTestRoot, root);
            string full = Paths.Normalize(root);
            if (full.Length <= Path.GetPathRoot(full).Length) throw new SetupException(Problem.BadTestRoot, root);
            string name = TestName(full);
            string suffix = SafeInstance(instance) ?? "." + name;
            return new Places(true, full, Path.Combine(full, "LocalAppData"), Path.Combine(full, "StartMenu"), Path.Combine(full, "Temp"),
                TestRegRoot + "\\" + name, suffix);
        }

        /// <summary>The name made from a test root's folder: the same folder always gives the same name.</summary>
        public static string TestName(string root)
        {
            string full = Paths.Normalize(root).ToLowerInvariant();
            using (var sha = new SHA256CryptoServiceProvider())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(full));
                var sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("X2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        /// <summary>A usable /instance value, or null (then the suffix is made from the test root).</summary>
        public static string SafeInstance(string instance)
        {
            if (string.IsNullOrEmpty(instance) || instance.Length > 64) return null;
            foreach (char c in instance)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '_';
                if (!ok) return null;
            }
            return instance;
        }

        public string ExitEventName { get { return ExitEventBase + Suffix; } }
        public string AppMutexName { get { return AppMutexBase + Suffix; } }
        public string SetupMutexName { get { return SetupMutexBase + Suffix; } }

        public string RunKey { get { return RegBase + @"\Run"; } }
        public string StartupApprovedKey { get { return RegBase + @"\Explorer\StartupApproved\Run"; } }
        public string UninstallKey { get { return RegBase + @"\Uninstall\ForestFocus"; } }
        public string TopLeafKey { get { return RegBase + @"\Uninstall\TopLeaf"; } }

        public string DefaultInstallDir { get { return Path.Combine(LocalAppData, @"Programs\ForestFocus"); } }
        public string DataDir { get { return Path.Combine(LocalAppData, "ForestFocus"); } }
        public string TerminalExe { get { return Path.Combine(LocalAppData, @"Microsoft\WindowsApps\wt.exe"); } }
        public string FragmentDir { get { return Path.Combine(LocalAppData, @"Microsoft\Windows Terminal\Fragments\ForestFocus"); } }
        public string FragmentFile { get { return Path.Combine(FragmentDir, "forest-focus.json"); } }
        public string ShortcutFile { get { return Path.Combine(StartMenu, "Forest Focus.lnk"); } }

        // Test root only: what a real run would have started is written down here instead.
        public string TopLeafCallsFile { get { return IsTest ? Path.Combine(TestRoot, "topleaf-calls.txt") : null; } }
        public string LaunchCallsFile { get { return IsTest ? Path.Combine(TestRoot, "launch-calls.txt") : null; } }
        /// <summary>Test root only: while this file exists, the stand-in for TopLeaf's setup "fails".</summary>
        public string TopLeafFailsMarker { get { return IsTest ? Path.Combine(TestRoot, "topleaf-fails.txt") : null; } }

        /// <summary>May this path be written, deleted or started? In a test root: only what is inside the root.</summary>
        public bool Allows(string path)
        {
            if (!IsTest) return true;
            return Paths.Same(TestRoot, path) || Paths.IsInside(TestRoot, path);
        }

        /// <summary>May this key under HKCU be used? In a test root: only the test branch.</summary>
        public bool AllowsKey(string key)
        {
            if (!IsTest) return true;
            return key != null && key.StartsWith(TestRegRoot + "\\", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Would the program get mixed up with the settings and statistics in this folder? True for the data folder
        /// itself, a folder inside it and a folder around it: Uninstall may delete the whole data folder.
        /// </summary>
        public bool MixesWithData(string dir)
        {
            return Paths.Same(dir, DataDir) || Paths.IsInside(DataDir, dir) || Paths.IsInside(dir, DataDir);
        }
    }

    public static class Paths
    {
        /// <summary>A path that says everything itself: it starts with a drive (C:\...) or a share (\\pc\share\...).</summary>
        public static bool IsFull(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path)) return false;
                string root = Path.GetPathRoot(path) ?? "";
                return root.Length >= 3;
            }
            catch (Exception) { return false; }
        }

        /// <summary>The full path without a trailing separator ("C:\" keeps its own). Throws for a path that is none.</summary>
        public static string Normalize(string path)
        {
            string full = Path.GetFullPath(path);
            string root = Path.GetPathRoot(full) ?? "";
            if (full.Length > root.Length) full = full.TrimEnd('\\', '/');
            return full;
        }

        public static bool Same(string a, string b)
        {
            try
            {
                if (!IsFull(a) || !IsFull(b)) return false;
                return string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        /// <summary>Is <paramref name="path"/> somewhere below <paramref name="folder"/> (not the folder itself)?</summary>
        public static bool IsInside(string folder, string path)
        {
            try
            {
                if (!IsFull(folder) || !IsFull(path)) return false;
                string f = Normalize(folder), p = Normalize(path);
                string prefix = f.EndsWith("\\", StringComparison.Ordinal) ? f : f + "\\";
                return p.Length > prefix.Length && p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        /// <summary>A plain file name: nothing that could point out of the folder it is used in.</summary>
        public static bool IsSimpleFileName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 120 || name != name.Trim() || name.EndsWith(".", StringComparison.Ordinal)) return false;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;   // these include \ / : * ? " < > |
            return !IsDeviceName(name);
        }

        /// <summary>
        /// Is this one of the names Windows keeps for devices (NUL, CON, COM1, LPT1 ...)? In any folder, and with
        /// any ending ("NUL.txt"), such a name is not a file: it leads out of the folder, to the device.
        /// </summary>
        public static bool IsDeviceName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            int dot = name.IndexOf('.');
            string stem = (dot < 0 ? name : name.Substring(0, dot)).TrimEnd(' ').ToUpperInvariant();
            if (stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" || stem == "CONIN$" || stem == "CONOUT$" || stem == "CLOCK$") return true;
            if (stem.Length != 4 || !(stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))) return false;
            char last = stem[3];
            return (last >= '0' && last <= '9') || last == '\u00B9' || last == '\u00B2' || last == '\u00B3';   // also the small raised 1, 2, 3: Windows counts them as digits here
        }

        /// <summary>Can Forest Focus be installed into this folder? It has to be a full path of sensible length below a drive.</summary>
        public static bool IsInstallDir(string dir)
        {
            try
            {
                if (!IsFull(dir)) return false;
                if (dir.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || dir.IndexOfAny(new[] { '*', '?', '"', '<', '>', '|' }) >= 0) return false;
                string full = Normalize(dir);
                string root = Path.GetPathRoot(full) ?? "";
                return full.Length > root.Length && full.Length <= 200;
            }
            catch (Exception) { return false; }
        }

        /// <summary>The program file of a command line such as <c>"C:\x\ForestFocus.exe" --startup</c>; null when there is none.</summary>
        public static string ProgramOf(string commandLine)
        {
            string file, rest;
            return Split(commandLine, out file, out rest) ? file : null;
        }

        /// <summary>Splits a command line into its program file and the rest. A file name with spaces has to be quoted.</summary>
        public static bool Split(string commandLine, out string file, out string rest)
        {
            file = null; rest = "";
            string s = (commandLine ?? "").Trim();
            if (s.Length == 0) return false;
            if (s[0] == '"')
            {
                int end = s.IndexOf('"', 1);
                if (end <= 1) return false;
                file = s.Substring(1, end - 1);
                rest = s.Substring(end + 1).Trim();
            }
            else
            {
                int space = s.IndexOf(' ');
                file = space < 0 ? s : s.Substring(0, space);
                rest = space < 0 ? "" : s.Substring(space + 1).Trim();
            }
            return file.Length > 0;
        }
    }

    /// <summary>The files Setup puts into the install folder, and how the list of an older version is used.</summary>
    public static class FileList
    {
        public const string AppExe = "ForestFocus.exe";
        public const string Uninstaller = "Uninstall Forest Focus.exe";
        public const string Notices = "THIRD-PARTY-NOTICES.txt";
        public const string NewEnding = ".ffnew", OldEnding = ".ffold";
        public const string CarriedTopLeaf = "carried.TopLeaf-Setup.exe";

        private static readonly string[] PayloadNames =
        {
            AppExe, "ForestFocus.exe.config", "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.Wpf.dll", "WebView2Loader.dll",
            Uninstaller, Notices,
        };

        /// <summary>Exactly what is installed, in the order it is written.</summary>
        public static string[] Payload { get { return (string[])PayloadNames.Clone(); } }

        /// <summary>The name of a payload file inside the Setup program.</summary>
        public static string ResourceName(string fileName) { return "payload." + fileName.Replace(' ', '_'); }

        /// <summary>A stored list as it may be used: plain file names only, each once.</summary>
        public static string[] Clean(string[] stored)
        {
            var result = new List<string>();
            if (stored == null) return result.ToArray();
            foreach (string s in stored)
            {
                if (!Paths.IsSimpleFileName(s)) continue;
                if (!Has(result, s)) result.Add(s);
            }
            return result.ToArray();
        }

        /// <summary>Files of the old version that the new one no longer has: these are removed after an update.</summary>
        public static string[] Obsolete(string[] oldList, string[] newList)
        {
            var result = new List<string>();
            var now = new List<string>(newList ?? new string[0]);
            foreach (string s in Clean(oldList)) if (!Has(now, s)) result.Add(s);
            return result.ToArray();
        }

        /// <summary>What Uninstall removes from the folder: the stored list (or, without one, this version's), always with the uninstaller.</summary>
        public static string[] ToRemove(string[] stored)
        {
            var result = new List<string>(Clean(stored));
            if (result.Count == 0) result.AddRange(PayloadNames);
            if (!Has(result, Uninstaller)) result.Add(Uninstaller);
            return result.ToArray();
        }

        /// <summary>The temporary names a file can leave behind next to its place.</summary>
        public static string[] TempNames(string fileName) { return new[] { fileName + NewEnding, fileName + OldEnding }; }

        private static bool Has(List<string> list, string name)
        {
            foreach (string s in list) if (string.Equals(s, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    /// <summary>The texts written to the registry. The start-with-Windows value is the app's own (src\Core\Startup.cs).</summary>
    public static class Entry
    {
        public const string RunName = "ForestFocus";
        public const string DisplayName = "Forest Focus";
        public const string Publisher = "Forest Focus";

        public static string RunCommand(string exePath) { return "\"" + exePath + "\" --startup"; }

        /// <summary>The same rule as the app: a Run value that Task Manager did not switch off.</summary>
        public static bool StartupIsOn(string runValue, byte[] approved)
        {
            if (runValue == null || runValue.Trim().Length == 0) return false;
            return approved == null || approved.Length == 0 || (approved[0] & 1) == 0;
        }

        public static string UninstallString(string dir) { return "\"" + Path.Combine(dir, FileList.Uninstaller) + "\""; }
        public static string QuietUninstallString(string dir) { return UninstallString(dir) + " /silent"; }
        public static string DisplayIcon(string dir) { return Path.Combine(dir, FileList.AppExe) + ",0"; }
        public static string InstallDate(DateTime localDay) { return localDay.ToString("yyyyMMdd", CultureInfo.InvariantCulture); }
        public static int EstimatedSizeKb(long bytes) { return (int)Math.Max(1, Math.Min(int.MaxValue, (bytes + 1023) / 1024)); }

        /// <summary>The switches TopLeaf's own setup is run with.</summary>
        public static string TopLeafSetupArguments(bool startWithWindows) { return "/silent /nolaunch" + (startWithWindows ? " /startup" : ""); }

        /// <summary>
        /// The switches TopLeaf's own uninstaller is run with: the ones of its QuietUninstallString, and
        /// /keepsettings unless the person asked for their settings to be deleted. Left to itself, TopLeaf's quiet
        /// uninstall deletes TopLeaf's settings folder; here nothing of the person's goes unless they turned that on.
        /// </summary>
        public static string TopLeafUninstallArguments(string stored, bool keepSettings)
        {
            const string Keep = "/keepsettings";
            string s = (stored ?? "").Trim();
            if (!keepSettings) return s;
            foreach (string part in s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (string.Equals(part, Keep, StringComparison.OrdinalIgnoreCase)) return s;
            return s.Length == 0 ? Keep : s + " " + Keep;
        }
    }

    /// <summary>The copy of the uninstaller that finishes the job from the temporary folder.</summary>
    public static class TempCopy
    {
        private const string Start = "ForestFocus-uninstall-", End = ".exe";

        public static string FileName(string eightHexDigits) { return Start + eightHexDigits + End; }

        /// <summary>Is this program file such a copy, lying directly in the temporary folder?</summary>
        public static bool IsOne(string path, string tempFolder)
        {
            try
            {
                string name = Path.GetFileName(path) ?? "";
                if (!name.StartsWith(Start, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(End, StringComparison.OrdinalIgnoreCase)) return false;
                string middle = name.Substring(Start.Length, name.Length - Start.Length - End.Length);
                if (middle.Length != 8) return false;
                foreach (char c in middle) if (!Uri.IsHexDigit(c)) return false;
                return Paths.Same(Path.GetDirectoryName(Paths.Normalize(path)), tempFolder);
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// What a hidden cmd.exe is given to delete that one file a moment later: wait about two seconds (the usual
        /// "ping myself" pause), then delete, nothing else. /d = no autorun commands, /v:off = "!" stays a plain letter.
        /// Null when the path could not be passed safely (then the file is left where it is).
        /// </summary>
        public static string DeleteArguments(string path)
        {
            if (!Paths.IsFull(path)) return null;
            foreach (char c in path) if (c == '"' || c == '%' || c < ' ') return null;
            return "/d /v:off /c ping 127.0.0.1 -n 3 > nul & del /f /q \"" + path + "\"";
        }
    }

    /// <summary>The "JSON fragment" that gives Windows Terminal the Forest colours (colours: tools\terminal-look.py).</summary>
    public static class TerminalFragment
    {
        public const string SchemeName = "Forest Focus";

        public static readonly string[] ProfileIds =
        {
            "{61c54bbd-c2c6-5271-96e7-009a87ff44bf}", // Windows PowerShell
            "{0caa0dad-35be-5f56-a8ff-afceeeaa6101}", // Command Prompt
            "{574e775e-4f2a-5b96-ac1e-a2962a402336}", // PowerShell 7
            "{b453ae62-4e3d-5e58-b989-0a998ec441b8}", // Azure Cloud Shell
        };

        private static readonly string[] ColourTable =
        {
            "background", "#0A100C", "foreground", "#E4ECDD", "cursorColor", "#A7D39F", "selectionBackground", "#2A4D3E",
            "black", "#121A15", "red", "#E08A7A", "green", "#A7D39F", "yellow", "#E3C98B",
            "blue", "#86B6D6", "purple", "#B9A3D9", "cyan", "#84CDBE", "white", "#CBD8CB",
            "brightBlack", "#748C7B", "brightRed", "#F2A796", "brightGreen", "#C8E6BA", "brightYellow", "#F0DCA8",
            "brightBlue", "#A9CCE6", "brightPurple", "#D0BEEA", "brightCyan", "#A8E0D3", "brightWhite", "#F3F7E9",
        };

        /// <summary>Name and value of every colour of the scheme, in the order they are written.</summary>
        public static KeyValuePair<string, string>[] Colours
        {
            get
            {
                var list = new KeyValuePair<string, string>[ColourTable.Length / 2];
                for (int i = 0; i < list.Length; i++) list[i] = new KeyValuePair<string, string>(ColourTable[i * 2], ColourTable[i * 2 + 1]);
                return list;
            }
        }

        public static string Text()
        {
            var sb = new StringBuilder();
            sb.Append("{\r\n  \"profiles\": [\r\n");
            for (int i = 0; i < ProfileIds.Length; i++)
            {
                sb.Append("    { \"updates\": \"").Append(ProfileIds[i]).Append("\", \"colorScheme\": \"").Append(SchemeName)
                  .Append("\", \"useAcrylic\": true, \"opacity\": 86, \"padding\": \"14\" }");
                sb.Append(i < ProfileIds.Length - 1 ? ",\r\n" : "\r\n");
            }
            sb.Append("  ],\r\n  \"schemes\": [\r\n    {\r\n      \"name\": \"").Append(SchemeName).Append("\"");
            foreach (KeyValuePair<string, string> c in Colours)
                sb.Append(",\r\n      \"").Append(c.Key).Append("\": \"").Append(c.Value).Append("\"");
            sb.Append("\r\n    }\r\n  ]\r\n}\r\n");
            return sb.ToString();
        }
    }

    public enum Requirement { Met, Windows, NewerWindows, DotNet }

    public static class Requirements
    {
        public const int MinWindowsBuild = 18362;   // Windows 10 version 1903
        public const int MinNetRelease = 528040;    // .NET Framework 4.8

        public static Requirement Check(bool windows64, int major, int build, int netRelease)
        {
            if (!windows64 || major < 10) return Requirement.Windows;
            if (build < MinWindowsBuild) return Requirement.NewerWindows;
            if (netRelease < MinNetRelease) return Requirement.DotNet;
            return Requirement.Met;
        }
    }

    /// <summary>What is on this PC right now, as Setup and Uninstall found it.</summary>
    public sealed class Found
    {
        public bool EntryExists;          // the Installed apps entry is there
        public string InstallDir;         // its InstallLocation (null when there is none)
        public bool Installed;            // ... and that folder still holds ForestFocus.exe
        public string[] Files;            // its list of installed files
        public bool TerminalLook;         // Setup wrote the Terminal fragment, and it is still there
        public bool TopLeafBySetup;       // Setup installed TopLeaf
        public bool StartupOn;            // Windows starts Forest Focus at sign-in
        public bool TerminalThere;        // Windows Terminal is installed
        public bool TopLeafInstalled;
        public bool TopLeafCarried;       // this Setup has TopLeaf's setup inside
    }

    /// <summary>What happens to something an option stands for.</summary>
    public enum Change { Keep, Write, Remove }

    public sealed class InstallPlan
    {
        public bool Update;
        public string Dir;
        public bool Autostart, Terminal, TopLeaf, Launch;   // the options as they are wanted (the window's switches set the first three)
        public bool TerminalOffered, TopLeafOffered;        // the rows the window shows
        public string[] OldFiles;
        public bool HadAutostart, HadTerminalLook, HadTopLeafBySetup;
        public bool AutostartAskedOff;                      // /noautostart was given

        /// <summary>
        /// The start-with-Windows value: written when it is wanted, removed when it is not. Only an update that was
        /// not asked to switch it off leaves a value that is off already alone (it may be Task Manager's "disabled"
        /// entry, which then stays in that list).
        /// </summary>
        public Change RunValue
        {
            get
            {
                if (Autostart) return Change.Write;
                return !Update || HadAutostart || AutostartAskedOff ? Change.Remove : Change.Keep;
            }
        }

        /// <summary>The Windows Terminal file: written when wanted, removed when Setup had written it and it is no longer wanted.</summary>
        public Change TerminalFile
        {
            get { return Terminal ? Change.Write : (HadTerminalLook ? Change.Remove : Change.Keep); }
        }
    }

    public sealed class RemovePlan
    {
        public string Dir;
        public bool EntryIsOurs;          // the Installed apps entry belongs to this folder
        public string[] Files;
        public bool TerminalLook;
        public bool TopLeafOffered, RemoveTopLeaf, DeleteData;
    }

    public static class Planner
    {
        /// <summary>Fresh install or update, and what each option is when no switch says otherwise.</summary>
        public static InstallPlan Install(Options o, Found f, string defaultDir)
        {
            var p = new InstallPlan();
            p.Update = f.Installed;
            p.Dir = f.Installed ? f.InstallDir : (o.Dir ?? defaultDir);
            p.Autostart = Pick(o.Autostart, f.Installed ? f.StartupOn : true);
            bool lookNow = f.Installed && f.TerminalLook;
            p.TerminalOffered = f.TerminalThere;
            p.Terminal = o.Terminal == Choice.Default ? lookNow : (o.Terminal == Choice.On && (f.TerminalThere || lookNow));
            p.TopLeafOffered = f.TopLeafCarried && !f.TopLeafInstalled;
            p.TopLeaf = o.TopLeaf && p.TopLeafOffered;
            p.Launch = !o.NoLaunch;
            p.OldFiles = f.Installed ? FileList.Clean(f.Files) : new string[0];
            p.HadAutostart = f.Installed && f.StartupOn;
            p.AutostartAskedOff = o.Autostart == Choice.Off;
            p.HadTerminalLook = lookNow;
            p.HadTopLeafBySetup = f.Installed && f.TopLeafBySetup;
            return p;
        }

        /// <summary>
        /// What Uninstall works on, or null when Forest Focus is not installed. <paramref name="ownFolder"/> is the
        /// folder the uninstaller itself lies in; <paramref name="holdsApp"/> says whether a folder holds the app.
        /// </summary>
        public static RemovePlan Remove(Options o, Found f, string ownFolder, Func<string, bool> holdsApp)
        {
            string dir = o.Dir;
            if (dir == null && f.EntryExists && !string.IsNullOrEmpty(f.InstallDir)) dir = f.InstallDir;
            if (dir == null && ownFolder != null && holdsApp(ownFolder)) dir = ownFolder;
            if (dir == null || !Paths.IsInstallDir(dir)) return null;
            var p = new RemovePlan();
            p.Dir = Paths.Normalize(dir);
            p.EntryIsOurs = f.EntryExists && Paths.Same(f.InstallDir, p.Dir);
            if (!p.EntryIsOurs && !holdsApp(p.Dir)) return null;
            p.Files = FileList.ToRemove(p.EntryIsOurs ? f.Files : null);
            p.TerminalLook = p.EntryIsOurs && f.TerminalLook;
            p.TopLeafOffered = p.EntryIsOurs && f.TopLeafBySetup && f.TopLeafInstalled;
            p.RemoveTopLeaf = p.TopLeafOffered && !o.KeepTopLeaf;
            p.DeleteData = o.DeleteData;
            return p;
        }

        private static bool Pick(Choice c, bool otherwise) { return c == Choice.Default ? otherwise : c == Choice.On; }
    }

    public enum Step { Closing, Copying, StartMenu, Autostart, Terminal, TopLeaf, Starting, Removing, RemovingTopLeaf, DeletingData }

    public static class Steps
    {
        public static Step[] ForInstall(bool appRuns, InstallPlan p)
        {
            var list = new List<Step>();
            if (appRuns) list.Add(Step.Closing);
            list.Add(Step.Copying);
            list.Add(Step.StartMenu);
            if (p.Autostart) list.Add(Step.Autostart);
            if (p.Terminal) list.Add(Step.Terminal);
            if (p.TopLeaf) list.Add(Step.TopLeaf);
            if (p.Launch) list.Add(Step.Starting);
            return list.ToArray();
        }

        public static Step[] ForRemove(bool appRuns, RemovePlan p)
        {
            var list = new List<Step>();
            if (appRuns) list.Add(Step.Closing);
            list.Add(Step.Removing);
            if (p.RemoveTopLeaf) list.Add(Step.RemovingTopLeaf);
            if (p.DeleteData) list.Add(Step.DeletingData);
            return list.ToArray();
        }

        /// <summary>How far the progress line is when this step begins (0..1), or -1 for a step that was not planned.</summary>
        public static double Fraction(Step[] plan, Step now)
        {
            int i = Array.IndexOf(plan, now);
            return i < 0 ? -1 : (i + 0.5) / plan.Length;
        }
    }

    public enum Problem { FileInUse, DiskFull, NoAccess, BadFolder, Damaged, Unexpected, BadTestRoot, OutsideTestRoot }

    /// <summary>Something went wrong in a way that has a plain sentence: that sentence is its message.</summary>
    public sealed class SetupException : Exception
    {
        public readonly Problem Problem;

        /// <param name="name">The file or folder the sentence names, when it names one.</param>
        public SetupException(Problem problem, string name) : this(problem, name, null) { }

        public SetupException(Problem problem, string name, Exception inner) : base(Words.Reason(problem, name), inner)
        {
            Problem = problem;
        }
    }

    public static class Problems
    {
        /// <summary>What a Windows error number means for a person.</summary>
        public static Problem FromError(int hresult)
        {
            if ((hresult & unchecked((int)0xFFFF0000)) != unchecked((int)0x80070000)) return Problem.Unexpected;   // not a Windows error number
            switch (hresult & 0xFFFF)
            {
                case 32: case 33: return Problem.FileInUse;    // sharing violation, lock violation
                case 39: case 112: return Problem.DiskFull;    // handle disk full, disk full
                case 5: return Problem.NoAccess;               // access denied
                default: return Problem.Unexpected;
            }
        }
    }

    public sealed class InstallOutcome
    {
        public bool Update, Launched, OldCopyRuns, TopLeafFailed, TerminalFailed;
    }

    public sealed class RemoveOutcome
    {
        public bool DataDeleted;     // the data folder was asked for and is gone
        public int DataLeft;         // how many of its files could not be deleted
        public bool TopLeafFailed;
    }

    /// <summary>One page of a window: what kind it is and its words.</summary>
    public sealed class Page
    {
        public const string Form = "form", Working = "working", Done = "done", Warn = "warn", Info = "info";

        public string Kind;
        public string Title, Body;
        public string[] Extra = new string[0];   // lines that want a look
        public string[] Facts = new string[0];   // the lines of the card
        public string Main, Other;               // the buttons (null = none)
    }

    /// <summary>
    /// How a centred text of a result page is set. One line when it fits. Otherwise it is broken where a reader
    /// pauses, when that takes no more lines: between its sentences, or else also after a colon. And else into
    /// lines of about the same length, so that no line is left with a single word.
    /// </summary>
    public static class Lines
    {
        /// <param name="measure">The width of a piece of text, in the unit of <paramref name="width"/>.</param>
        public static string[] Balance(string text, double width, Func<string, double> measure)
        {
            string[] words = (text ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            List<string> greedy = Break(words, width, measure);
            if (greedy.Count < 2) return greedy.ToArray();

            foreach (bool alsoAfterColons in new[] { false, true })
            {
                List<string> parts = Parts(string.Join(" ", words), alsoAfterColons);
                if (parts.Count == greedy.Count && parts.TrueForAll(s => measure(s) <= width)) return parts.ToArray();
            }

            double tooNarrow = 0, enough = width;   // the narrowest lines that are not more lines
            for (int i = 0; i < 14; i++)
            {
                double middle = (tooNarrow + enough) / 2;
                if (Break(words, middle, measure).Count <= greedy.Count) enough = middle; else tooNarrow = middle;
            }
            return Break(words, enough, measure).ToArray();
        }

        /// <summary>Fills each line as far as the width allows. A word that is wider than a line gets one of its own.</summary>
        private static List<string> Break(string[] words, double width, Func<string, double> measure)
        {
            var lines = new List<string>();
            string line = "";
            foreach (string word in words)
            {
                string longer = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && measure(longer) > width) { lines.Add(line); line = word; }
                else line = longer;
            }
            lines.Add(line);
            return lines;
        }

        /// <summary>The sentences of a text; with <paramref name="alsoAfterColons"/> a colon ends a part as well.</summary>
        private static List<string> Parts(string text, bool alsoAfterColons)
        {
            var list = new List<string>();
            int start = 0;
            for (int i = 0; i < text.Length - 1; i++)
            {
                char c = text[i];
                bool ends = (c == '.' || c == '?' || c == '!' || (alsoAfterColons && c == ':')) && text[i + 1] == ' ';
                if (!ends) continue;
                list.Add(text.Substring(start, i + 1 - start));
                start = i + 2;
            }
            list.Add(text.Substring(start));
            return list;
        }
    }

    /// <summary>Every word the two windows and the log's result lines use.</summary>
    public static class Words
    {
        public const string AppName = "Forest Focus";
        public const string SetupTitle = "Forest Focus Setup";
        public const string UninstallTitle = "Forest Focus Uninstall";
        public const string Close = "Close", Cancel = "Cancel", Done = "Done";
        public const string NothingChanged = "Nothing was changed.";

        public const string AutostartTitle = "Start with Windows", AutostartLine = "It is there when you sign in";
        public const string TerminalTitle = "Forest colours in Windows Terminal", TerminalLine = "PowerShell and Command Prompt get this look";
        public const string TopLeafTitle = "Add TopLeaf", TopLeafLine = "A slim status bar at the top of the screen";
        public const string DeleteDataTitle = "Also delete my settings, statistics and notes", DeleteDataLine = "They are kept unless you turn this on";
        public const string RemoveTopLeafTitle = "Also remove TopLeaf", RemoveTopLeafLine = "The status bar that Setup added";

        public const string TopLeafNotAdded = "TopLeaf could not be added. You can install it later.";
        public const string OldCopyRuns = "Close the old Forest Focus first: it is still running from another folder.";
        public const string TerminalNotAdded = "The colours for Windows Terminal could not be added.";
        public const string TopLeafNotRemoved = "TopLeaf could not be removed. You can remove it in Windows Settings.";
        public const string AnotherRuns = "Setup or Uninstall is already running.";

        public static Page InstallForm(bool update)
        {
            var p = new Page { Kind = Page.Form, Other = Cancel };
            p.Title = update ? "Update Forest Focus" : "Install Forest Focus";
            p.Body = update
                ? "A newer version replaces the one you have. Your settings and statistics stay."
                : "A small island at the top of your screen: eye breaks, a focus timer, music, a calendar and tools.";
            p.Facts = new[]
            {
                "It goes into your own user folder. No admin rights needed.",
                "Nothing is downloaded and nothing else is installed.",
                "Remove it any time with Forest Focus Uninstall or in Windows Settings.",
            };
            p.Main = update ? "Update" : "Install";
            return p;
        }

        public static Page InstallWorking(bool update)
        {
            return new Page { Kind = Page.Working, Title = update ? "Updating" : "Installing" };
        }

        public static Page InstallDone(InstallOutcome o)
        {
            var p = new Page { Kind = Page.Done, Main = Done };
            p.Title = o.Update ? "Forest Focus is up to date" : "Forest Focus is installed";
            p.Body = o.Launched
                ? "Look at the top of your screen: the small sprout is Forest Focus. Click it to open."
                : "Open it any time from the Start menu.";
            var extra = new List<string>();
            if (o.OldCopyRuns) extra.Add(OldCopyRuns);
            if (o.TopLeafFailed) extra.Add(TopLeafNotAdded);
            if (o.TerminalFailed) extra.Add(TerminalNotAdded);
            p.Extra = extra.ToArray();
            return p;
        }

        public static Page InstallFailed(string reason, bool nothingChanged)
        {
            return Failed("Setup could not finish", reason, nothingChanged);
        }

        public static Page NotSupported(Requirement missing)
        {
            var p = new Page { Kind = Page.Warn, Title = "This PC cannot run Forest Focus", Main = Close };
            p.Body = Needs(missing);
            return p;
        }

        /// <summary>The one thing that is missing.</summary>
        public static string Needs(Requirement missing)
        {
            if (missing == Requirement.DotNet) return "It needs .NET Framework 4.8. Windows Update installs it.";
            if (missing == Requirement.NewerWindows) return "It needs Windows 10 version 1903 or later, or Windows 11.";
            return "It needs Windows 10 or 11, 64-bit.";
        }

        public static Page RemoveForm()
        {
            return new Page
            {
                Kind = Page.Form, Title = "Remove Forest Focus?", Main = "Remove", Other = Cancel,
                Body = "This closes Forest Focus and removes the program, its Start menu entry and its start with Windows.",
            };
        }

        public static Page RemoveWorking()
        {
            return new Page { Kind = Page.Working, Title = "Removing" };
        }

        public static Page RemoveDone(RemoveOutcome o)
        {
            var p = new Page { Kind = Page.Done, Title = "Forest Focus was removed", Main = Close };
            if (o.DataLeft > 0) p.Body = "Some of your settings and statistics could not be deleted: another program is using them.";
            else if (o.DataDeleted) p.Body = "Your settings and statistics were deleted too.";
            else p.Body = "Your settings and statistics are kept in case you install it again.";
            if (o.TopLeafFailed) p.Extra = new[] { TopLeafNotRemoved };
            return p;
        }

        public static Page NotInstalled()
        {
            return new Page { Kind = Page.Info, Title = "Forest Focus is not installed", Body = "There is nothing to remove on this PC.", Main = Close };
        }

        public static Page RemoveFailed(string reason, bool nothingChanged)
        {
            return Failed("Uninstall could not finish", reason, nothingChanged);
        }

        private static Page Failed(string title, string reason, bool nothingChanged)
        {
            var p = new Page { Kind = Page.Warn, Title = title, Body = reason, Main = Close };
            if (nothingChanged) p.Extra = new[] { NothingChanged };
            return p;
        }

        /// <summary>A page as one line: the answer of a silent run, and the last line of the log.</summary>
        public static string OneLine(Page p)
        {
            var parts = new List<string> { p.Title };
            if (!string.IsNullOrEmpty(p.Body)) parts.Add(p.Body);
            parts.AddRange(p.Extra);
            return string.Join(" | ", parts.ToArray());
        }

        /// <summary>The line under the progress line.</summary>
        public static string Status(Step s)
        {
            switch (s)
            {
                case Step.Closing: return "Closing the running Forest Focus";
                case Step.Copying: return "Copying files";
                case Step.StartMenu: return "Adding it to the Start menu";
                case Step.Autostart: return "Turning on start with Windows";
                case Step.Terminal: return "Adding the colours to Windows Terminal";
                case Step.TopLeaf: return "Adding TopLeaf";
                case Step.Starting: return "Starting Forest Focus";
                case Step.Removing: return "Removing the program";
                case Step.RemovingTopLeaf: return "Removing TopLeaf";
                default: return "Deleting your settings, statistics and notes";
            }
        }

        /// <summary>A problem as a sentence for a person. The technical text goes to the log only.</summary>
        public static string Reason(Problem problem, string name)
        {
            string n = string.IsNullOrEmpty(name) ? "" : name;
            switch (problem)
            {
                case Problem.FileInUse: return "A file is in use by another program: " + n;
                case Problem.DiskFull: return "There is not enough free space on the disk.";
                case Problem.NoAccess: return "Windows does not allow writing to this folder: " + n;
                case Problem.BadFolder: return "This folder cannot be used: " + n;
                case Problem.Damaged: return "This Setup file is damaged. Get a new copy of it.";
                case Problem.BadTestRoot: return "/testroot needs the full path of a folder: " + n;
                case Problem.OutsideTestRoot: return "With /testroot nothing outside the test root is touched: " + n;
                default: return "Something unexpected went wrong. Try it again.";
            }
        }
    }
}
