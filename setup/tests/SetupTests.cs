using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using ForestFocus.Core;

// Unit tests of setup\SetupCore.cs (compiled together with it and with src\Core\Startup.cs by build-setup.ps1 -RunTests).
namespace ForestFocus.Setup.Tests
{
    internal static class Program
    {
        private static int _pass, _fail;
        private static readonly List<string> Failures = new List<string>();

        private static void Check(bool cond, string what)
        {
            if (cond) _pass++;
            else { _fail++; Failures.Add(what); Console.WriteLine("    FAIL: " + what); }
        }

        private static void Eq<T>(T actual, T expected, string what)
        {
            Check(EqualityComparer<T>.Default.Equals(actual, expected), what + " (expected " + expected + ", got " + actual + ")");
        }

        private static void Run(string name, Action a)
        {
            Console.WriteLine("  " + name);
            try { a(); }
            catch (Exception ex) { _fail++; Failures.Add(name + " threw " + ex); Console.WriteLine("    EXCEPTION: " + ex); }
        }

        private static bool Throws(Action a)
        {
            try { a(); return false; }
            catch (SetupException) { return true; }
        }

        [DllImport("shell32.dll", SetLastError = true)]
        private static extern IntPtr CommandLineToArgvW([MarshalAs(UnmanagedType.LPWStr)] string commandLine, out int count);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr memory);

        /// <summary>The arguments of a command line as Windows itself takes them apart.</summary>
        private static string[] SplitLikeWindows(string arguments)
        {
            int count;
            IntPtr list = CommandLineToArgvW("x.exe " + arguments, out count);
            if (list == IntPtr.Zero) return new string[0];
            try
            {
                var result = new string[count - 1];
                for (int i = 1; i < count; i++) result[i - 1] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(list, i * IntPtr.Size));
                return result;
            }
            finally { LocalFree(list); }
        }

        private static Options Setup(params string[] args) { return CommandLine.Parse(args, false); }
        private static Options Uninstall(params string[] args) { return CommandLine.Parse(args, true); }

        private const string Root = @"C:\Sandbox\ff test root";
        private const string RealExit = @"Local\ForestFocus.Exit.v1";
        private const string RealMutex = @"Local\ForestFocus.SingleInstance.v1";

        private static int Main(string[] args)
        {
            string terminalLook = null;
            foreach (string a in args) if (a.StartsWith("--terminal-look=", StringComparison.Ordinal)) terminalLook = a.Substring(16);
            Console.WriteLine("Forest Focus Setup: unit tests");

            PlacesTests();
            CommandLineTests();
            PlanTests();
            PathTests();
            FileTests();
            RegistryTextTests();
            FragmentTests(terminalLook);
            WordTests();

            Console.WriteLine();
            Console.WriteLine("Passed checks: " + _pass + "   Failed checks: " + _fail);
            foreach (string f in Failures) Console.WriteLine("  - " + f);
            return _fail == 0 ? 0 : 1;
        }

        // ====================================================================== real or test root

        private static void PlacesTests()
        {
            Run("places: the real ones", () =>
            {
                Places p = Places.Real();
                Check(!p.IsTest && p.TestRoot == null, "not a test");
                Eq(p.Suffix, "", "no suffix");
                Eq(p.ExitEventName, RealExit, "the app's own exit signal");
                Eq(p.AppMutexName, RealMutex, "the app's own one-copy mark");
                Eq(p.RunKey, @"Software\Microsoft\Windows\CurrentVersion\Run", "Run key");
                Eq(p.StartupApprovedKey, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", "StartupApproved key");
                Eq(p.UninstallKey, @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ForestFocus", "Installed apps key");
                Eq(p.TopLeafKey, @"Software\Microsoft\Windows\CurrentVersion\Uninstall\TopLeaf", "TopLeaf's key");
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                Eq(p.LocalAppData, local, "local app data");
                Eq(p.DefaultInstallDir, Path.Combine(local, @"Programs\ForestFocus"), "install folder");
                Eq(p.DataDir, Path.Combine(local, "ForestFocus"), "data folder");
                Eq(p.FragmentFile, Path.Combine(local, @"Microsoft\Windows Terminal\Fragments\ForestFocus\forest-focus.json"), "Terminal fragment");
                Eq(p.TerminalExe, Path.Combine(local, @"Microsoft\WindowsApps\wt.exe"), "where Windows Terminal is looked for");
                Eq(p.ShortcutFile, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Forest Focus.lnk"), "shortcut");
                Check(p.TopLeafCallsFile == null && p.LaunchCallsFile == null && p.TopLeafFailsMarker == null, "no test files in a real run");
                Check(p.Allows(@"C:\anything\at all") && p.AllowsKey(p.RunKey), "nothing is held back");
            });

            Run("places: a test root moves every place into the root", () =>
            {
                Places p = Places.Test(Root, null);
                string name = Places.TestName(Root);
                Check(p.IsTest, "is a test");
                Eq(p.TestRoot, Root, "root");
                Eq(name.Length, 16, "the name made from the folder has 16 characters");
                Check(Regex.IsMatch(name, "^[0-9A-F]{16}$"), "... all of them hex digits");
                Eq(p.LocalAppData, Root + @"\LocalAppData", "local app data");
                Eq(p.StartMenu, Root + @"\StartMenu", "Start menu");
                Eq(p.Temp, Root + @"\Temp", "temporary folder");
                Eq(p.DefaultInstallDir, Root + @"\LocalAppData\Programs\ForestFocus", "install folder");
                Eq(p.DataDir, Root + @"\LocalAppData\ForestFocus", "data folder");
                Eq(p.FragmentFile, Root + @"\LocalAppData\Microsoft\Windows Terminal\Fragments\ForestFocus\forest-focus.json", "Terminal fragment");
                Eq(p.TerminalExe, Root + @"\LocalAppData\Microsoft\WindowsApps\wt.exe", "the marker for Windows Terminal");
                Eq(p.ShortcutFile, Root + @"\StartMenu\Forest Focus.lnk", "shortcut");
                Eq(p.RegBase, @"Software\ForestFocusSetupTest\" + name, "registry branch");
                Eq(p.RunKey, @"Software\ForestFocusSetupTest\" + name + @"\Run", "Run key");
                Eq(p.StartupApprovedKey, @"Software\ForestFocusSetupTest\" + name + @"\Explorer\StartupApproved\Run", "StartupApproved key");
                Eq(p.UninstallKey, @"Software\ForestFocusSetupTest\" + name + @"\Uninstall\ForestFocus", "Installed apps key");
                Eq(p.TopLeafKey, @"Software\ForestFocusSetupTest\" + name + @"\Uninstall\TopLeaf", "TopLeaf's key");
                Eq(p.TopLeafCallsFile, Root + @"\topleaf-calls.txt", "where TopLeaf calls are written down");
                Eq(p.LaunchCallsFile, Root + @"\launch-calls.txt", "where starts of the app are written down");
                foreach (string key in new[] { p.RunKey, p.StartupApprovedKey, p.UninstallKey, p.TopLeafKey })
                    Check(key.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) < 0 && p.AllowsKey(key), "no real key: " + key);
                foreach (string path in new[] { p.LocalAppData, p.StartMenu, p.Temp, p.DefaultInstallDir, p.DataDir, p.FragmentFile, p.TerminalExe, p.ShortcutFile, p.TopLeafCallsFile, p.LaunchCallsFile, p.TopLeafFailsMarker })
                    Check(Paths.IsInside(Root, path) && p.Allows(path), "inside the root: " + path);
            });

            Run("places: the signal names (real, test root, test root with /instance)", () =>
            {
                Places real = Places.Real();
                Eq(real.ExitEventName, RealExit, "real: exit signal");
                Eq(real.AppMutexName, RealMutex, "real: one-copy mark");
                Eq(real.SetupMutexName, @"Local\ForestFocus.Setup.v1", "real: one Setup at a time");

                Places test = Places.Test(Root, null);
                string made = "." + Places.TestName(Root);
                Eq(test.Suffix, made, "test root: the suffix is made from the folder");
                Eq(test.ExitEventName, RealExit + made, "test root: exit signal");
                Eq(test.AppMutexName, RealMutex + made, "test root: one-copy mark");
                Eq(test.SetupMutexName, @"Local\ForestFocus.Setup.v1" + made, "test root: one Setup at a time");

                Places inst = Places.Test(Root, ".standin-7");
                Eq(inst.ExitEventName, RealExit + ".standin-7", "with /instance: exit signal");
                Eq(inst.AppMutexName, RealMutex + ".standin-7", "with /instance: one-copy mark");

                foreach (string bad in new[] { "", null, @"x\y", "a b", "with/slash", "semi;colon", new string('a', 65) })
                {
                    Places q = Places.Test(Root, bad);
                    Eq(q.Suffix, made, "an unusable /instance falls back to the folder's suffix: [" + bad + "]");
                }
                foreach (Places q in new[] { test, inst, Places.Test(@"D:\other", null), Places.Test(Root, "x") })
                {
                    Check(q.Suffix.Length > 0, "a test root always has a suffix");
                    Check(q.ExitEventName != RealExit && q.AppMutexName != RealMutex, "a test root can never name the real signals");
                    Check(q.ExitEventName.StartsWith(RealExit, StringComparison.Ordinal) && q.ExitEventName.Length > RealExit.Length, "exit signal = the real name plus the suffix");
                }
            });

            Run("places: one decision, from the command line", () =>
            {
                Check(!Places.For(Setup("/silent")).IsTest, "no /testroot: the real places");
                Check(Places.For(Setup("/silent", "/testroot=" + Root)).IsTest, "/testroot: the test root");
                Places ignored = Places.For(Setup("/silent", "/instance=.abc"));
                Check(!ignored.IsTest && ignored.ExitEventName == RealExit && ignored.AppMutexName == RealMutex, "/instance without /testroot is not honoured");
                Places both = Places.For(Uninstall("/silent", "/testroot=" + Root, "/instance=.abc"));
                Eq(both.ExitEventName, RealExit + ".abc", "/instance with /testroot is used");
            });

            Run("places: the name made from the folder", () =>
            {
                string n = Places.TestName(Root);
                Eq(Places.TestName(Root + "\\"), n, "a trailing backslash changes nothing");
                Eq(Places.TestName(Root.ToUpperInvariant()), n, "other casing changes nothing");
                Eq(Places.TestName(Root + @"\sub\.."), n, "\"..\" is resolved");
                Check(Places.TestName(Root + "2") != n, "another folder, another name");
                Check(Places.Test(Root + "\\", null).RegBase == Places.Test(Root, null).RegBase, "the same branch for the same folder");
                Check(Throws(() => Places.Test("relative\\folder", null)), "a relative test root is refused");
                Check(Throws(() => Places.Test("", null)), "an empty test root is refused");
                Check(Throws(() => Places.Test(@"C:\", null)), "a whole drive as test root is refused");
            });

            Run("places: a test root holds back everything outside it", () =>
            {
                Places p = Places.Test(Root, null);
                Check(p.Allows(Root), "the root itself");
                Check(p.Allows(Root + @"\LocalAppData\Programs\ForestFocus\ForestFocus.exe"), "a file inside");
                Check(p.Allows(Root.ToUpperInvariant() + @"\x"), "inside, other casing");
                Check(!p.Allows(Root + "2\\x"), "a sibling folder with the same beginning");
                Check(!p.Allows(Root + @"\..\x"), "out through \"..\"");
                Check(!p.Allows(@"C:\Users\someone\AppData\Local\ForestFocus\settings.json"), "a real data file");
                Check(!p.Allows(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)), "the real local app data");
                Check(!p.Allows("relative.txt"), "a relative path");
                Check(!p.AllowsKey(@"Software\Microsoft\Windows\CurrentVersion\Run"), "the real Run key");
                Check(!p.AllowsKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\ForestFocus"), "the real Installed apps key");
                Check(!p.AllowsKey(@"Software\ForestFocusSetupTest"), "the test branch's own root");
                Check(!p.AllowsKey(null), "no key");
                Check(p.AllowsKey(p.UninstallKey) && p.AllowsKey(p.RunKey), "its own keys");
            });

            Run("places: the program is never mixed with the data", () =>
            {
                Places p = Places.Test(Root, null);
                string data = p.DataDir;
                Check(p.MixesWithData(data), "the data folder itself");
                Check(p.MixesWithData(data.ToUpperInvariant() + "\\"), "... in another spelling");
                Check(p.MixesWithData(data + @"\app"), "a folder inside the data folder");
                Check(p.MixesWithData(p.LocalAppData), "a folder that holds the data folder");
                Check(!p.MixesWithData(p.DefaultInstallDir), "the usual install folder");
                Check(!p.MixesWithData(data + "2"), "a sibling with the same beginning");
                Check(!p.MixesWithData(Root + @"\Apps\Forest Focus"), "any other folder");
                Places real = Places.Real();
                Check(real.MixesWithData(real.DataDir) && !real.MixesWithData(real.DefaultInstallDir), "the same on the real places");
            });

            Run("the test build's lock", () =>
            {
                Eq(Gate.Check(true, Setup()), Gate.NeedsTestRoot, "test build, no switch: refused");
                Eq(Gate.Check(true, Setup("/silent", "/nolaunch")), Gate.NeedsTestRoot, "test build, silent without /testroot: refused");
                Eq(Gate.Check(true, Setup("/silent", "/instance=.x", "/dir=C:\\x")), Gate.NeedsTestRoot, "test build, /instance and /dir are no test root: refused");
                Eq(Gate.Check(true, Uninstall("/silent", "/deletedata")), Gate.NeedsTestRoot, "test build, uninstall without /testroot: refused");
                Eq(Gate.Check(true, Setup("/testroot=" + Root)), Gate.NeverShows, "test build with /testroot but a window: refused");
                Eq(Gate.Check(true, Uninstall("/testroot=" + Root, "/deletedata")), Gate.NeverShows, "test build, uninstall window: refused");
                Check(Gate.Check(true, Setup("/silent", "/testroot=" + Root)) == null, "test build, silent in a test root: allowed");
                Check(Gate.Check(true, Uninstall("/silent", "/testroot=" + Root)) == null, "test build, silent uninstall in a test root: allowed");
                Check(Gate.Check(true, Setup("/snapshot=" + Root)) == null, "test build, /snapshot alone: allowed (it only draws)");
                Check(Gate.Check(true, Uninstall("/snapshot=" + Root, "/silent")) == null, "test build, /snapshot of the uninstaller: allowed");
                Eq(Gate.Check(true, Setup("/snapshot=" + Root, "/drive")), Gate.NeedsTestRoot, "test build, /snapshot with /drive (which works for real) without /testroot: refused");
                Eq(Gate.Check(true, Uninstall("/snapshot=" + Root, "/drive=Also remove TopLeaf", "/silent")), Gate.NeedsTestRoot, "test build, the same for the uninstaller: refused");
                Check(Gate.Check(true, Setup("/snapshot=" + Root, "/testroot=" + Root, "/drive")) == null, "test build, off-screen run in a test root: allowed");
                foreach (Options o in new[] { Setup(), Setup("/silent"), Setup("/testroot=" + Root), Uninstall(), Uninstall("/silent", "/deletedata") })
                    Check(Gate.Check(false, o) == null, "a normal build is not held back");
                Check(Gate.NeedsTestRoot.IndexOf('\n') < 0 && Gate.NeverShows.IndexOf('\n') < 0, "the reason is one line");
            });
        }

        // ====================================================================== command line

        private static void CommandLineTests()
        {
            Run("command line: Setup, every combination", () =>
            {
                int n = 0;
                foreach (bool silent in new[] { false, true })
                foreach (bool nolaunch in new[] { false, true })
                foreach (Choice auto in new[] { Choice.Default, Choice.On, Choice.Off })
                foreach (Choice term in new[] { Choice.Default, Choice.On, Choice.Off })
                foreach (bool topleaf in new[] { false, true })
                foreach (string dir in new[] { null, @"C:\Apps\Forest Focus" })
                foreach (string log in new[] { null, @"C:\Logs\setup.log" })
                {
                    var a = new List<string>();
                    if (log != null) a.Add("/log=" + log);
                    if (term == Choice.On) a.Add("/terminal");
                    if (term == Choice.Off) a.Add("/noterminal");
                    if (silent) a.Add("/silent");
                    if (dir != null) a.Add("/dir=" + dir);
                    if (auto == Choice.On) a.Add("/autostart");
                    if (auto == Choice.Off) a.Add("/noautostart");
                    if (topleaf) a.Add("/topleaf");
                    if (nolaunch) a.Add("/nolaunch");
                    Options o = Setup(a.ToArray());
                    n++;
                    Check(o.Error == null && o.Silent == silent && o.NoLaunch == nolaunch && o.Autostart == auto && o.Terminal == term
                        && o.TopLeaf == topleaf && o.Dir == dir && o.Log == log
                        && !o.DeleteData && !o.KeepTopLeaf && !o.Stage2 && !o.Drive && o.TestRoot == null && o.Instance == null && o.Snapshot == null,
                        "Setup " + string.Join(" ", a.ToArray()));
                }
                Eq(n, 288, "all 288 combinations were tried");
            });

            Run("command line: Uninstall, every combination", () =>
            {
                int n = 0;
                foreach (bool silent in new[] { false, true })
                foreach (bool data in new[] { false, true })
                foreach (bool keep in new[] { false, true })
                foreach (string dir in new[] { null, @"D:\Übung\Forest Focus" })
                foreach (string log in new[] { null, @"C:\Logs\un.log" })
                {
                    var a = new List<string>();
                    if (keep) a.Add("/keeptopleaf");
                    if (dir != null) a.Add("/dir=" + dir);
                    if (silent) a.Add("/silent");
                    if (log != null) a.Add("/log=" + log);
                    if (data) a.Add("/deletedata");
                    Options o = Uninstall(a.ToArray());
                    n++;
                    Check(o.Error == null && o.Silent == silent && o.DeleteData == data && o.KeepTopLeaf == keep && o.Dir == dir && o.Log == log
                        && !o.NoLaunch && !o.TopLeaf && o.Autostart == Choice.Default && o.Terminal == Choice.Default && !o.Stage2,
                        "Uninstall " + string.Join(" ", a.ToArray()));
                }
                Eq(n, 32, "all 32 combinations were tried");
            });

            Run("command line: spelling", () =>
            {
                Options o = Setup("/SILENT", "/NoLaunch", "/DIR=C:\\X y", "/Log=\"C:\\l og.txt\"", " /topleaf ");
                Check(o.Error == null && o.Silent && o.NoLaunch && o.TopLeaf, "switches in any casing, with spaces around them");
                Eq(o.Dir, @"C:\X y", "a folder with a space");
                Eq(o.Log, @"C:\l og.txt", "quotes around a value are taken off");
                Eq(Setup("/dir=\"C:\\Apps\\FF\" ").Dir, @"C:\Apps\FF", "quotes and a space after the value");
                Check(Setup().Error == null && !Setup().Silent && Setup().Dir == null, "no switch at all is fine");
                Check(Setup(null, "", "  ").Error == null, "empty arguments are skipped");
                Check(CommandLine.Parse(null, false).Error == null, "no argument list is fine");
                Eq(Setup("/dir=C:\\a=b").Dir, @"C:\a=b", "only the first = splits");
            });

            Run("command line: the test switches", () =>
            {
                Options o = Setup("/testroot=" + Root, "/instance=.t1", "/snapshot=C:\\pics", "/scale=2", "/drive");
                Check(o.Error == null, "all together");
                Eq(o.TestRoot, Root, "/testroot");
                Eq(o.Instance, ".t1", "/instance");
                Eq(o.Snapshot, @"C:\pics", "/snapshot");
                Eq(o.Scale, 2.0, "/scale");
                Check(o.Drive, "/drive");
                Eq(Setup().Scale, 1.0, "pictures are life-size unless asked");
                Check(Setup("/scale=0.5").Error != null && Setup("/scale=9").Error != null && Setup("/scale=big").Error != null, "/scale outside 1..4 is refused");
                Check(Setup("/drive").Error != null, "/drive alone is refused");
                Check(Setup("/drive", "/snapshot=C:\\p").Error != null, "/drive without /testroot is refused");
                Check(Setup("/drive", "/testroot=" + Root).Error != null, "/drive without /snapshot is refused");
                Options d = Setup("/drive=Start with Windows|Add TopLeaf", @"/snapshot=C:\p", "/testroot=" + Root);
                Check(d.Error == null && d.Drive, "/drive with the names of the switches to flip first");
                Eq(d.DriveClicks, "Start with Windows|Add TopLeaf", "... the names");
                Check(o.DriveClicks == null, "plain /drive flips nothing first");
                Check(Setup("/drive=Add TopLeaf").Error != null, "/drive with names is refused alone, too");
                Check(Setup("/drive=", @"/snapshot=C:\p", "/testroot=" + Root).Error != null, "/drive= without a name is a mistake");
                Options u = Uninstall("/stage2", "/testroot=" + Root, "/silent");
                Check(u.Error == null && u.Stage2, "the uninstaller's own /stage2");
            });

            Run("command line: mistakes", () =>
            {
                Eq(Setup("/silent", "/noautostrat").Error, "Unknown switch: /noautostrat", "a misspelled switch is named");
                Check(Setup("silent").Error != null, "a word without / is unknown");
                Check(Setup("/silent=1").Error != null, "a plain switch with a value is unknown");
                Check(Setup("/deletedata").Error != null && Setup("/keeptopleaf").Error != null && Setup("/stage2").Error != null, "Uninstall's switches are unknown to Setup");
                foreach (string s in new[] { "/nolaunch", "/autostart", "/noautostart", "/terminal", "/noterminal", "/topleaf" })
                    Check(Uninstall(s).Error != null, "Setup's switch is unknown to Uninstall: " + s);
                Check(Setup("/autostart", "/noautostart").Error != null, "/autostart with /noautostart");
                Check(Setup("/noterminal", "/terminal").Error != null, "/terminal with /noterminal");
                Eq(Setup("/dir=").Error, "/dir needs a value: /dir=...", "/dir= without a folder");
                Check(Setup("/dir").Error != null && Setup("/log").Error != null && Setup("/testroot=").Error != null && Setup("/instance=\"\"").Error != null, "a value switch without its value");
                Eq(Setup("/bogus", "/dir=", "/alsobad").Error, "Unknown switch: /bogus", "the first mistake is the one reported");
                Check(Setup("/silent", "/bogus").Silent, "what was understood is still read");
                foreach (string s in new[] { @"/dir=Programs\FF", "/log=setup.log", "/testroot=sandbox", "/snapshot=pics", "/dir=C:FF", @"/dir=\FF" })
                    Check(Setup(s).Error != null && Setup(s).Error.IndexOf("full path", StringComparison.Ordinal) > 0, "a path that is not full is refused: " + s);
                Eq(Setup(@"/dir=Programs\FF").Error, @"/dir needs a full path that starts with a drive: Programs\FF", "... and the sentence names it");
                Check(Setup(@"/dir=\\server\share\FF").Error == null, "a folder on a share is a full path");
                Check(Uninstall("/dir=FF").Error != null && Uninstall("/log=un.log").Error != null, "Uninstall refuses a path that is not full, too");
            });

            Run("command line: what the uninstaller's copy is started with", () =>
            {
                Options o = Uninstall("/silent", "/deletedata", "/keeptopleaf", @"/log=C:\My Logs\un.log", "/testroot=" + Root, "/instance=.t1");
                string line = CommandLine.ForStage2(o, @"C:\Program Files\Forest Focus");
                Eq(line, "/stage2 \"/dir=C:\\Program Files\\Forest Focus\" /silent /deletedata /keeptopleaf \"/log=C:\\My Logs\\un.log\" \"/testroot=" + Root + "\" \"/instance=.t1\"", "the line");
                Options back = Uninstall(SplitLikeWindows(line));
                Check(back.Error == null && back.Stage2 && back.Silent && back.DeleteData && back.KeepTopLeaf, "read back: the switches");
                Eq(back.Dir, @"C:\Program Files\Forest Focus", "read back: the folder");
                Eq(back.Log, @"C:\My Logs\un.log", "read back: the log");
                Eq(back.TestRoot, Root, "read back: the test root");
                Eq(back.Instance, ".t1", "read back: the instance");

                Options plain = Uninstall();
                Eq(CommandLine.ForStage2(plain, @"D:\FF"), "/stage2 \"/dir=D:\\FF\"", "nothing asked: only the folder");
                back = Uninstall(SplitLikeWindows(CommandLine.ForStage2(plain, @"D:\FF")));
                Check(back.Error == null && back.Stage2 && !back.Silent && !back.DeleteData && !back.KeepTopLeaf && back.Log == null && back.TestRoot == null && !back.Drive, "read back: nothing was added");

                Options drive = Uninstall("/testroot=" + Root, "/snapshot=" + Root + @"\pics", "/drive=Also delete my settings, statistics and notes", "/scale=2");
                back = Uninstall(SplitLikeWindows(CommandLine.ForStage2(drive, @"D:\FF")));
                Check(back.Error == null && back.Drive && back.DriveClicks == "Also delete my settings, statistics and notes" && back.Scale == 2 && back.Snapshot == Root + @"\pics", "read back: the test switches");
                back = Uninstall(SplitLikeWindows(CommandLine.ForStage2(Uninstall("/testroot=" + Root, "/snapshot=" + Root, "/drive"), @"D:\FF")));
                Check(back.Error == null && back.Drive && back.DriveClicks == null, "read back: plain /drive");

                foreach (string hard in new[] { @"C:\ends with a backslash\", "C:\\has \"quotes\" inside", @"C:\Tom & Jerry's (100%)\^x", @"D:\Übung äöü\FF", @"C:\two  spaces\\double", "C:\\a\\\\\"b", "" })
                {
                    string[] parts = SplitLikeWindows(CommandLine.Quote("/dir=" + hard));
                    Check(parts.Length == 1 && parts[0] == "/dir=" + hard, "Windows gives back exactly what was quoted: [" + hard + "]");
                }
                Eq(CommandLine.Quote(@"C:\a b\"), "\"C:\\a b\\\\\"", "a backslash at the end is doubled, so it cannot swallow the closing quote");
                Eq(CommandLine.Quote(null), "\"\"", "nothing is an empty argument");
            });
        }

        // ====================================================================== defaults

        private static Found Fresh()
        {
            return new Found { TerminalThere = true, TopLeafCarried = true };
        }

        private static Found Existing(bool startup, bool look, bool topLeafBySetup)
        {
            return new Found
            {
                EntryExists = true, Installed = true, InstallDir = @"D:\Apps\FF", Files = new[] { "ForestFocus.exe", "Old.dll" },
                StartupOn = startup, TerminalLook = look, TopLeafBySetup = topLeafBySetup, TerminalThere = true, TopLeafCarried = true, TopLeafInstalled = topLeafBySetup,
            };
        }

        private static void PlanTests()
        {
            const string Default = @"C:\Users\x\AppData\Local\Programs\ForestFocus";

            Run("defaults: a fresh install", () =>
            {
                InstallPlan p = Planner.Install(Setup(), Fresh(), Default);
                Check(!p.Update, "fresh");
                Eq(p.Dir, Default, "the usual folder");
                Check(p.Autostart, "start with Windows is on");
                Check(!p.Terminal, "Terminal colours are off");
                Check(!p.TopLeaf, "TopLeaf is off");
                Check(p.Launch, "the app is started");
                Check(p.TerminalOffered && p.TopLeafOffered, "both extra rows are offered");
                Eq(p.OldFiles.Length, 0, "no old files");
                Check(!p.HadTerminalLook && !p.HadTopLeafBySetup, "nothing from before");

                p = Planner.Install(Setup("/noautostart", "/terminal", "/topleaf", "/nolaunch", @"/dir=E:\My Apps\FF"), Fresh(), Default);
                Check(!p.Autostart && p.Terminal && p.TopLeaf && !p.Launch, "every switch is followed");
                Eq(p.Dir, @"E:\My Apps\FF", "/dir is used");

                Found bare = new Found();
                p = Planner.Install(Setup("/terminal", "/topleaf"), bare, Default);
                Check(!p.TerminalOffered && !p.Terminal, "no Windows Terminal: no colours, even when asked");
                Check(!p.TopLeafOffered && !p.TopLeaf, "no TopLeaf inside this Setup: no TopLeaf, even when asked");

                Found has = Fresh(); has.TopLeafInstalled = true;
                p = Planner.Install(Setup("/topleaf"), has, Default);
                Check(!p.TopLeafOffered && !p.TopLeaf, "TopLeaf is already installed: it is left alone");

                Found leftover = Fresh(); leftover.StartupOn = false; leftover.TerminalLook = true; leftover.TopLeafBySetup = true;
                leftover.EntryExists = true; leftover.InstallDir = @"D:\Gone"; leftover.Files = new[] { "x.dll" };
                p = Planner.Install(Setup(), leftover, Default);
                Check(!p.Update && p.Autostart && !p.Terminal && p.Dir == Default && p.OldFiles.Length == 0 && !p.HadTerminalLook && !p.HadTopLeafBySetup,
                    "an entry whose folder lost the app counts as a fresh install");
            });

            Run("defaults: an update keeps what is there", () =>
            {
                InstallPlan p = Planner.Install(Setup(), Existing(true, true, true), Default);
                Check(p.Update, "update");
                Eq(p.Dir, @"D:\Apps\FF", "the same folder");
                Check(p.Autostart, "start with Windows stays on");
                Check(p.Terminal, "Terminal colours stay on");
                Check(p.HadTerminalLook && p.HadTopLeafBySetup, "what Setup did before is remembered");
                Eq(p.OldFiles.Length, 2, "the old list of files");

                p = Planner.Install(Setup(), Existing(false, false, false), Default);
                Check(!p.Autostart && !p.Terminal, "both stay off");

                p = Planner.Install(Setup("/autostart", "/terminal"), Existing(false, false, false), Default);
                Check(p.Autostart && p.Terminal, "switches turn them on");

                p = Planner.Install(Setup("/noautostart", "/noterminal"), Existing(true, true, false), Default);
                Check(!p.Autostart && !p.Terminal, "switches turn them off");
                Check(p.HadTerminalLook, "... and the look that was on is remembered, so its file can go");

                p = Planner.Install(Setup(@"/dir=E:\Elsewhere"), Existing(true, false, false), Default);
                Eq(p.Dir, @"D:\Apps\FF", "an update stays in its folder, whatever /dir says");

                Found noTerminal = Existing(true, true, false); noTerminal.TerminalThere = false;
                p = Planner.Install(Setup(), noTerminal, Default);
                Check(p.Terminal && !p.TerminalOffered, "colours that are on stay on although Windows Terminal is gone");
                p = Planner.Install(Setup("/topleaf"), Existing(true, false, true), Default);
                Check(!p.TopLeaf, "a TopLeaf that is installed is never touched");
            });

            Run("what happens to the start-with-Windows value and to the Terminal file", () =>
            {
                InstallPlan p = Planner.Install(Setup(), Fresh(), Default);
                Eq(p.RunValue, Change.Write, "fresh: the value is written");
                Eq(p.TerminalFile, Change.Keep, "fresh: no Terminal file");
                p = Planner.Install(Setup("/noautostart", "/terminal"), Fresh(), Default);
                Eq(p.RunValue, Change.Remove, "fresh with /noautostart: a value of that name goes");
                Eq(p.TerminalFile, Change.Write, "fresh with /terminal: the file is written");

                p = Planner.Install(Setup(), Existing(true, true, false), Default);
                Check(p.HadAutostart && p.HadTerminalLook && !p.AutostartAskedOff, "update: what was on is remembered");
                Eq(p.RunValue, Change.Write, "update, it was on: written again");
                Eq(p.TerminalFile, Change.Write, "update, the colours were on: written again");
                p = Planner.Install(Setup(), Existing(false, false, false), Default);
                Eq(p.RunValue, Change.Keep, "update, it was off and nothing was asked: left exactly as it is");
                Eq(p.TerminalFile, Change.Keep, "update, no colours and nothing asked: nothing");
                p = Planner.Install(Setup("/noautostart", "/noterminal"), Existing(false, false, false), Default);
                Check(p.AutostartAskedOff, "/noautostart is remembered");
                Eq(p.RunValue, Change.Remove, "update, it was off, /noautostart: the value goes");
                Eq(p.TerminalFile, Change.Keep, "update, no colours, /noterminal: nothing to remove");
                p = Planner.Install(Setup("/noautostart", "/noterminal"), Existing(true, true, false), Default);
                Eq(p.RunValue, Change.Remove, "update, it was on, /noautostart: the value goes");
                Eq(p.TerminalFile, Change.Remove, "update, the colours were on, /noterminal: the file goes");

                // the window's switches change the plan after it was made
                p = Planner.Install(Setup(), Existing(true, true, false), Default);
                p.Autostart = false; p.Terminal = false;
                Check(p.RunValue == Change.Remove && p.TerminalFile == Change.Remove, "update, both switched off in the window: both go");
                p = Planner.Install(Setup(), Existing(false, false, false), Default);
                p.Autostart = true; p.Terminal = true;
                Check(p.RunValue == Change.Write && p.TerminalFile == Change.Write, "update, both switched on in the window: both are written");
                p = Planner.Install(Setup(), Fresh(), Default);
                p.Autostart = false;
                Eq(p.RunValue, Change.Remove, "fresh, switched off in the window: a value of that name goes");
            });

            Run("uninstall: what is removed", () =>
            {
                Func<string, bool> none = d => false;
                Func<string, bool> all = d => true;
                Check(Planner.Remove(Uninstall(), new Found(), null, none) == null, "nothing installed: nothing to do");
                Check(Planner.Remove(Uninstall(), new Found(), @"C:\Downloads", none) == null, "started from a folder without the app: nothing to do");

                RemovePlan p = Planner.Remove(Uninstall(), Existing(true, true, true), @"C:\Downloads", none);
                Eq(p.Dir, @"D:\Apps\FF", "the folder of the Installed apps entry");
                Check(p.EntryIsOurs && p.TerminalLook, "the entry and the Terminal file belong to it");
                Check(p.TopLeafOffered && p.RemoveTopLeaf, "TopLeaf that Setup added goes too, unless kept");
                Check(!p.DeleteData, "the data stays");
                Eq(string.Join("|", p.Files), "ForestFocus.exe|Old.dll|Uninstall Forest Focus.exe", "the stored list plus the uninstaller");

                p = Planner.Remove(Uninstall("/keeptopleaf", "/deletedata"), Existing(true, true, true), null, none);
                Check(p.TopLeafOffered && !p.RemoveTopLeaf && p.DeleteData, "/keeptopleaf and /deletedata");

                Found gone = Existing(true, false, true); gone.TopLeafInstalled = false;
                p = Planner.Remove(Uninstall(), gone, null, none);
                Check(!p.TopLeafOffered && !p.RemoveTopLeaf, "TopLeaf was removed by hand meanwhile: not asked");
                p = Planner.Remove(Uninstall(), Existing(true, false, false), null, none);
                Check(!p.TopLeafOffered, "TopLeaf was not added by Setup: not asked");

                p = Planner.Remove(Uninstall(@"/dir=E:\Other\FF\"), Existing(true, true, true), null, all);
                Eq(p.Dir, @"E:\Other\FF", "/dir names another folder");
                Check(!p.EntryIsOurs && !p.TerminalLook && !p.TopLeafOffered, "then the entry, the Terminal file and TopLeaf are not its own");
                Eq(p.Files.Length, FileList.Payload.Length, "and the files are this version's list");
                Check(Planner.Remove(Uninstall(@"/dir=E:\Other\FF"), Existing(true, true, true), null, none) == null, "/dir names a folder without the app: nothing to do");

                p = Planner.Remove(Uninstall(@"/dir=d:\apps\ff\"), Existing(false, false, false), null, none);
                Check(p != null && p.EntryIsOurs, "/dir names the installed folder in another spelling");

                p = Planner.Remove(Uninstall(), new Found(), @"C:\Portable\FF", all);
                Check(p != null && p.Dir == @"C:\Portable\FF" && !p.EntryIsOurs, "no entry, but the uninstaller lies next to the app: that folder");
                Check(Planner.Remove(Uninstall("/dir=relative"), new Found(), null, all) == null, "a relative /dir is nothing to remove");
                Check(Planner.Remove(Uninstall(@"/dir=C:\"), new Found(), null, all) == null, "a whole drive is nothing to remove");
            });

            Run("steps of the progress line", () =>
            {
                InstallPlan all = Planner.Install(Setup("/terminal", "/topleaf"), Fresh(), Default);
                Step[] s = Steps.ForInstall(true, all);
                Eq(string.Join(",", Array.ConvertAll(s, x => x.ToString())), "Closing,Copying,StartMenu,Autostart,Terminal,TopLeaf,Starting", "everything");
                InstallPlan few = Planner.Install(Setup("/noautostart", "/nolaunch"), Fresh(), Default);
                s = Steps.ForInstall(false, few);
                Eq(string.Join(",", Array.ConvertAll(s, x => x.ToString())), "Copying,StartMenu", "the least");
                Check(Steps.Fraction(s, Step.Copying) > 0 && Steps.Fraction(s, Step.StartMenu) > Steps.Fraction(s, Step.Copying) && Steps.Fraction(s, Step.StartMenu) < 1, "the line grows and is never full before the end");
                Eq(Steps.Fraction(s, Step.TopLeaf), -1.0, "a step that was not planned moves nothing");
                RemovePlan r = Planner.Remove(Uninstall("/deletedata"), Existing(true, true, true), null, d => false);
                Eq(string.Join(",", Array.ConvertAll(Steps.ForRemove(true, r), x => x.ToString())), "Closing,Removing,RemovingTopLeaf,DeletingData", "uninstall, everything");
                r = Planner.Remove(Uninstall("/keeptopleaf"), Existing(true, true, true), null, d => false);
                Eq(string.Join(",", Array.ConvertAll(Steps.ForRemove(false, r), x => x.ToString())), "Removing", "uninstall, the least");
            });

            Run("requirements", () =>
            {
                Eq(Requirements.Check(true, 10, 26100, 533320), Requirement.Met, "Windows 11");
                Eq(Requirements.Check(true, 10, 18362, 528040), Requirement.Met, "exactly the oldest that works");
                Eq(Requirements.Check(false, 10, 19045, 528040), Requirement.Windows, "32-bit Windows");
                Eq(Requirements.Check(true, 6, 9600, 528040), Requirement.Windows, "Windows 8.1");
                Eq(Requirements.Check(true, 10, 18361, 528040), Requirement.NewerWindows, "a Windows 10 that is too old");
                Eq(Requirements.Check(true, 10, 19045, 528039), Requirement.DotNet, ".NET Framework 4.7.2");
                Eq(Requirements.Check(true, 10, 19045, 0), Requirement.DotNet, "no .NET release number");
                Eq(Requirements.Check(false, 6, 7601, 0), Requirement.Windows, "everything is missing: Windows is named");
            });
        }

        // ====================================================================== paths

        private static void PathTests()
        {
            Run("paths: is inside this folder", () =>
            {
                const string F = @"C:\Users\x\AppData\Local\Programs\ForestFocus";
                Check(Paths.IsInside(F, F + @"\ForestFocus.exe"), "a file in it");
                Check(Paths.IsInside(F, F + @"\sub\deep\file.txt"), "a file deeper in it");
                Check(Paths.IsInside(F.ToUpperInvariant(), F.ToLowerInvariant() + @"\forestfocus.EXE"), "different casing");
                Check(Paths.IsInside(F + "\\", F + @"\ForestFocus.exe"), "the folder with a trailing backslash");
                Check(Paths.IsInside(F + "\\\\", F + @"\ForestFocus.exe"), "the folder with two trailing backslashes");
                Check(Paths.IsInside(F, F + @"\sub\..\ForestFocus.exe"), "\"..\" that stays inside");
                Check(Paths.IsInside(F + @"\sub\..", F + @"\ForestFocus.exe"), "\"..\" in the folder");
                Check(Paths.IsInside(F, F.Replace('\\', '/') + "/ForestFocus.exe"), "forward slashes");
                Check(!Paths.IsInside(F, F), "the folder itself is not inside itself");
                Check(!Paths.IsInside(F, F + "\\"), "... also not with a trailing backslash");
                Check(!Paths.IsInside(F, F + @"2\ForestFocus.exe"), "a sibling with the same beginning (ForestFocus2)");
                Check(!Paths.IsInside(F, F + @" Backup\ForestFocus.exe"), "a sibling with the same beginning and a space");
                Check(!Paths.IsInside(F, F + @"\..\ForestFocus2\ForestFocus.exe"), "\"..\" that leaves the folder");
                Check(!Paths.IsInside(F, F + @"\..\ForestFocus.exe"), "\"..\" to the parent");
                Check(!Paths.IsInside(F, @"C:\Users\x\AppData\Local\Programs"), "the parent");
                Check(!Paths.IsInside(F, @"D:\Users\x\AppData\Local\Programs\ForestFocus\ForestFocus.exe"), "the same path on another drive");
                Check(!Paths.IsInside(F, "ForestFocus.exe"), "a relative path");
                Check(!Paths.IsInside("Programs", F + @"\ForestFocus.exe"), "a relative folder");
                Check(!Paths.IsInside(F, null) && !Paths.IsInside(null, F) && !Paths.IsInside("", "") && !Paths.IsInside(F, ""), "nothing");
                Check(!Paths.IsInside(F, "C:\\bad<name>|?\\x"), "a path that is none");
                Check(Paths.IsInside(@"C:\", @"C:\x"), "a drive holds its folders");
            });

            Run("paths: the same folder", () =>
            {
                Check(Paths.Same(@"C:\A\B", @"c:\a\b\"), "casing and a trailing backslash");
                Check(Paths.Same(@"C:\A\B\..\B", @"C:\A\B"), "\"..\"");
                Check(!Paths.Same(@"C:\A\B", @"C:\A\B2"), "a longer name");
                Check(!Paths.Same(@"C:\A\B", null) && !Paths.Same("", "") && !Paths.Same("B", "B"), "nothing and relative paths");
                Eq(Paths.Normalize(@"C:\A\B\\"), @"C:\A\B", "trailing backslashes go");
                Eq(Paths.Normalize(@"C:\"), @"C:\", "a drive keeps its backslash");
            });

            Run("paths: plain file names", () =>
            {
                foreach (string ok in new[] { "ForestFocus.exe", "Uninstall Forest Focus.exe", "THIRD-PARTY-NOTICES.txt", "Microsoft.Web.WebView2.Core.dll", "a" })
                    Check(Paths.IsSimpleFileName(ok), "plain: " + ok);
                foreach (string bad in new[] { null, "", ".", "..", @"..\x.dll", @"sub\x.dll", "sub/x.dll", @"C:\x.dll", "C:x.dll", "x.dll:stream", "*.dll", "x?.dll", "x\".dll", "a<b", "a|b", " x.dll", "x.dll ", "x.", new string('a', 121) })
                    Check(!Paths.IsSimpleFileName(bad), "not plain: [" + bad + "]");
                // the names Windows keeps for devices lead out of any folder: a stored list must never bring one to a file call
                foreach (string device in new[] { "NUL", "nul", "CON", "PRN", "AUX", "COM1", "com9", "COM0", "LPT1", "lpt3", "NUL.txt", "con.dll", "COM1.exe.ffold", "aux .txt", "CONIN$", "CONOUT$", "CLOCK$", "COM\u00B9", "LPT\u00B3.x" })
                    Check(!Paths.IsSimpleFileName(device) && Paths.IsDeviceName(device), "a device name is not a file name: [" + device + "]");
                foreach (string fine in new[] { "NULL.dll", "CONSOLE.exe", "COM.dll", "COM10.dll", "COMA.dll", "LPT.txt", "x.NUL", "My CON.txt", "AUXILIARY", "Null Device.txt" })
                    Check(Paths.IsSimpleFileName(fine) && !Paths.IsDeviceName(fine), "an ordinary name that only looks alike: [" + fine + "]");
                Check(!Paths.IsDeviceName(null) && !Paths.IsDeviceName(""), "nothing is no device name");
                Eq(string.Join("|", FileList.Clean(new[] { "ForestFocus.exe", "NUL", "COM1", "con.txt", "Old.dll" })), "ForestFocus.exe|Old.dll", "a stored list loses its device names");
                Eq(string.Join("|", FileList.ToRemove(new[] { "NUL", "AUX.dll" })), string.Join("|", FileList.Payload), "uninstall with a list of device names only: this version's files");
            });

            Run("paths: folders to install into", () =>
            {
                Check(Paths.IsInstallDir(@"C:\Users\x\AppData\Local\Programs\ForestFocus"), "the usual folder");
                Check(Paths.IsInstallDir(@"D:\Meine Programme\Wald Fokus äöü"), "spaces and non-English letters");
                Check(Paths.IsInstallDir(@"\\server\share\ForestFocus"), "a folder on a share");
                Check(!Paths.IsInstallDir(@"C:\"), "a whole drive");
                Check(!Paths.IsInstallDir("ForestFocus"), "a relative folder");
                Check(!Paths.IsInstallDir(null) && !Paths.IsInstallDir(""), "nothing");
                Check(!Paths.IsInstallDir(@"C:\a*b") && !Paths.IsInstallDir("C:\\a\"b") && !Paths.IsInstallDir(@"C:\a|b"), "characters a folder cannot have");
                Check(!Paths.IsInstallDir(@"C:\" + new string('x', 210)), "a path that leaves no room for the files");
            });

            Run("paths: the program of a command line", () =>
            {
                Eq(Paths.ProgramOf("\"C:\\Program Files\\FF\\ForestFocus.exe\" --startup"), @"C:\Program Files\FF\ForestFocus.exe", "quoted, with a switch");
                Eq(Paths.ProgramOf("\"C:\\FF\\ForestFocus.exe\""), @"C:\FF\ForestFocus.exe", "quoted, alone");
                Eq(Paths.ProgramOf(@"C:\FF\ForestFocus.exe --startup"), @"C:\FF\ForestFocus.exe", "not quoted");
                Eq(Paths.ProgramOf(@"  C:\FF\ForestFocus.exe  "), @"C:\FF\ForestFocus.exe", "spaces around it");
                Eq(Paths.ProgramOf(@"C:\Program Files\FF\ForestFocus.exe --startup"), @"C:\Program", "not quoted with a space: only up to the space (so it is never taken for ours)");
                Check(Paths.ProgramOf(null) == null && Paths.ProgramOf("") == null && Paths.ProgramOf("   ") == null, "nothing");
                Check(Paths.ProgramOf("\"unclosed") == null && Paths.ProgramOf("\"\" x") == null, "broken quotes");
                string file, rest;
                Check(Paths.Split("\"C:\\T L\\Uninstall TopLeaf.exe\" /uninstall /silent", out file, out rest), "TopLeaf's quiet uninstall line splits");
                Eq(file, @"C:\T L\Uninstall TopLeaf.exe", "... its program");
                Eq(rest, "/uninstall /silent", "... its switches");
            });
        }

        // ====================================================================== files

        private static void FileTests()
        {
            Run("files: what is installed", () =>
            {
                Eq(string.Join("|", FileList.Payload),
                    "ForestFocus.exe|ForestFocus.exe.config|Microsoft.Web.WebView2.Core.dll|Microsoft.Web.WebView2.Wpf.dll|WebView2Loader.dll|Uninstall Forest Focus.exe|THIRD-PARTY-NOTICES.txt",
                    "exactly these seven, in this order");
                foreach (string f in FileList.Payload) Check(Paths.IsSimpleFileName(f), "a plain name: " + f);
                string[] copy = FileList.Payload; copy[0] = "changed";
                Eq(FileList.Payload[0], "ForestFocus.exe", "the list cannot be changed from outside");
                Eq(FileList.ResourceName("ForestFocus.exe"), "payload.ForestFocus.exe", "name inside Setup");
                Eq(FileList.ResourceName("Uninstall Forest Focus.exe"), "payload.Uninstall_Forest_Focus.exe", "name inside Setup, without spaces");
                foreach (string f in FileList.Payload) Check(f.IndexOf("Soloist", StringComparison.OrdinalIgnoreCase) < 0 && f.IndexOf("spotify", StringComparison.OrdinalIgnoreCase) < 0, "not Spotify's player: " + f);
            });

            Run("files: a stored list", () =>
            {
                string[] stored = { "ForestFocus.exe", "forestfocus.EXE", @"..\evil.dll", @"C:\Windows\x.dll", "", null, "Old Helper.dll", "sub\\x.txt", "*.dll" };
                Eq(string.Join("|", FileList.Clean(stored)), "ForestFocus.exe|Old Helper.dll", "only plain names, each once");
                Eq(FileList.Clean(null).Length, 0, "no list");
                Eq(string.Join("|", FileList.Obsolete(new[] { "ForestFocus.exe", "Old.dll", "OLDER.dll", @"..\x.dll", "webview2loader.dll" }, FileList.Payload)), "Old.dll|OLDER.dll", "old files the new version no longer has");
                Eq(FileList.Obsolete(FileList.Payload, FileList.Payload).Length, 0, "the same version: nothing is obsolete");
                Eq(FileList.Obsolete(null, FileList.Payload).Length, 0, "no old list: nothing is obsolete");
                Eq(string.Join("|", FileList.ToRemove(new[] { "ForestFocus.exe", "Old.dll" })), "ForestFocus.exe|Old.dll|Uninstall Forest Focus.exe", "uninstall: the stored list plus the uninstaller");
                Eq(string.Join("|", FileList.ToRemove(new[] { "uninstall forest focus.exe" })), "uninstall forest focus.exe", "the uninstaller is not listed twice");
                Eq(string.Join("|", FileList.ToRemove(null)), string.Join("|", FileList.Payload), "uninstall without a list: this version's files");
                Eq(string.Join("|", FileList.ToRemove(new[] { @"..\..\x", "a\\b" })), string.Join("|", FileList.Payload), "uninstall with a useless list: this version's files");
                Eq(string.Join("|", FileList.TempNames("ForestFocus.exe")), "ForestFocus.exe.ffnew|ForestFocus.exe.ffold", "the temporary names of a file");
            });

            Run("files: the uninstaller's copy in the temporary folder", () =>
            {
                const string T = @"C:\Users\x\AppData\Local\Temp";
                string name = TempCopy.FileName("0a1b2c3d");
                Eq(name, "ForestFocus-uninstall-0a1b2c3d.exe", "its name");
                Check(TempCopy.IsOne(T + "\\" + name, T), "recognised in the temporary folder");
                Check(TempCopy.IsOne(T.ToUpperInvariant() + "\\" + name.ToUpperInvariant(), T + "\\"), "... in any casing");
                Check(!TempCopy.IsOne(T + @"\sub\" + name, T), "not in a folder below it");
                Check(!TempCopy.IsOne(@"C:\Users\x\Desktop\" + name, T), "not anywhere else");
                Check(!TempCopy.IsOne(T + @"\Forest Focus Uninstall.exe", T), "not the shared file");
                Check(!TempCopy.IsOne(T + @"\ForestFocus-uninstall-0a1b2c3.exe", T) && !TempCopy.IsOne(T + @"\ForestFocus-uninstall-0a1b2c3z.exe", T), "not with another kind of name");
                Check(!TempCopy.IsOne(null, T) && !TempCopy.IsOne("", T), "nothing");

                string cmd = TempCopy.DeleteArguments(T + "\\" + name);
                Eq(cmd, "/d /v:off /c ping 127.0.0.1 -n 3 > nul & del /f /q \"" + T + "\\" + name + "\"", "wait a moment, delete that one file, nothing else");
                Check(TempCopy.DeleteArguments(@"C:\Tom & Jerry\Temp\" + name) != null, "a folder with & is fine inside quotes");
                Check(TempCopy.DeleteArguments(@"C:\100%\" + name) == null, "a path with % is not passed to cmd");
                Check(TempCopy.DeleteArguments("C:\\a\"b\\" + name) == null, "a path with a quote is not passed to cmd");
                Check(TempCopy.DeleteArguments("C:\\a\nb\\" + name) == null, "a path with a line break is not passed to cmd");
                Check(TempCopy.DeleteArguments(name) == null && TempCopy.DeleteArguments(null) == null, "a relative path or none is not passed to cmd");
            });

            Run("problems in plain words", () =>
            {
                Eq(Problems.FromError(unchecked((int)0x80070020)), Problem.FileInUse, "sharing violation");
                Eq(Problems.FromError(unchecked((int)0x80070021)), Problem.FileInUse, "lock violation");
                Eq(Problems.FromError(unchecked((int)0x80070070)), Problem.DiskFull, "disk full");
                Eq(Problems.FromError(unchecked((int)0x80070027)), Problem.DiskFull, "disk full while writing");
                Eq(Problems.FromError(unchecked((int)0x80070005)), Problem.NoAccess, "access denied");
                Eq(Problems.FromError(unchecked((int)0x80131620)), Problem.Unexpected, "anything else");
                Eq(Words.Reason(Problem.FileInUse, "ForestFocus.exe"), "A file is in use by another program: ForestFocus.exe", "file in use");
                Eq(Words.Reason(Problem.DiskFull, null), "There is not enough free space on the disk.", "disk full");
                Eq(new SetupException(Problem.FileInUse, "x.dll").Message, "A file is in use by another program: x.dll", "the sentence travels with the problem");
                foreach (Problem p in (Problem[])Enum.GetValues(typeof(Problem)))
                {
                    string s = Words.Reason(p, "NAME");
                    Check(s.Length > 10 && s.IndexOf("Exception", StringComparison.Ordinal) < 0 && s.IndexOf("0x", StringComparison.Ordinal) < 0 && s.IndexOf('!') < 0, "a sentence for a person: " + p);
                }
            });
        }

        // ====================================================================== registry texts

        private static void RegistryTextTests()
        {
            Run("start with Windows: the same text as the app's own switch", () =>
            {
                Eq(Entry.RunName, StartupEntry.Name, "the name of the value");
                foreach (string exe in new[] { @"C:\Users\x\AppData\Local\Programs\ForestFocus\ForestFocus.exe", @"D:\Meine Programme\Wald äöü\ForestFocus.exe", @"C:\a b\c d\ForestFocus.exe", "" })
                    Eq(Entry.RunCommand(exe), StartupEntry.Command(exe), "the command for " + exe);
                Eq(Entry.RunCommand(@"C:\FF\ForestFocus.exe"), "\"C:\\FF\\ForestFocus.exe\" --startup", "its form");
                Eq(Paths.ProgramOf(Entry.RunCommand(@"C:\F F\ForestFocus.exe")), @"C:\F F\ForestFocus.exe", "the program can be read back from it");
                var runs = new[] { null, "", "   ", "\"C:\\FF\\ForestFocus.exe\" --startup" };
                var marks = new[] { null, new byte[0], new byte[] { 2, 0, 0, 0 }, new byte[] { 3, 0, 0, 0 }, new byte[] { 6 }, new byte[] { 7, 1, 2 }, new byte[12] };
                foreach (string run in runs)
                    foreach (byte[] mark in marks)
                        Eq(Entry.StartupIsOn(run, mark), StartupEntry.IsOn(run, mark), "on or off, as the app sees it: [" + run + "] / " + (mark == null ? "no mark" : BitConverter.ToString(mark)));
            });

            Run("Installed apps: the texts", () =>
            {
                const string D = @"C:\Users\x\AppData\Local\Programs\ForestFocus";
                Eq(Entry.DisplayName, "Forest Focus", "name");
                Eq(Entry.Publisher, "Forest Focus", "publisher");
                Eq(Entry.UninstallString(D), "\"" + D + "\\Uninstall Forest Focus.exe\"", "uninstall line (quoted)");
                Eq(Entry.QuietUninstallString(D), "\"" + D + "\\Uninstall Forest Focus.exe\" /silent", "quiet uninstall line");
                Eq(Paths.ProgramOf(Entry.QuietUninstallString(D)), D + @"\Uninstall Forest Focus.exe", "its program can be read back");
                Eq(Entry.DisplayIcon(D), D + @"\ForestFocus.exe,0", "icon");
                Eq(Entry.InstallDate(new DateTime(2026, 12, 5)), "20261205", "date");
                Eq(Entry.EstimatedSizeKb(0), 1, "size: never zero");
                Eq(Entry.EstimatedSizeKb(1024), 1, "size: 1 KB");
                Eq(Entry.EstimatedSizeKb(1025), 2, "size: rounded up");
                Eq(Entry.EstimatedSizeKb(1500000), 1465, "size: about 1.5 MB");
                Eq(Entry.TopLeafSetupArguments(false), "/silent /nolaunch", "TopLeaf's setup, plain");
                Eq(Entry.TopLeafSetupArguments(true), "/silent /nolaunch /startup", "TopLeaf's setup, starting with Windows");
                // TopLeaf's quiet uninstall deletes TopLeaf's settings unless it is told to keep them
                Eq(Entry.TopLeafUninstallArguments("/uninstall /silent", true), "/uninstall /silent /keepsettings", "TopLeaf's uninstaller: its settings are kept unless the data was asked for");
                Eq(Entry.TopLeafUninstallArguments("/uninstall /silent", false), "/uninstall /silent", "TopLeaf's uninstaller, when the data goes too: its own line, unchanged");
                Eq(Entry.TopLeafUninstallArguments(" /uninstall  /silent /KeepSettings ", true), "/uninstall  /silent /KeepSettings", "not said twice");
                Eq(Entry.TopLeafUninstallArguments("", true), "/keepsettings", "no switches stored");
                Eq(Entry.TopLeafUninstallArguments(null, false), "", "nothing stored, nothing added");
            });
        }

        // ====================================================================== Windows Terminal

        private static void FragmentTests(string terminalLook)
        {
            Run("Windows Terminal: the fragment's text", () =>
            {
                string text = TerminalFragment.Text();
                Check(text.StartsWith("{", StringComparison.Ordinal), "starts with the object, no byte-order mark in the text");
                Check(text.IndexOf("//", StringComparison.Ordinal) < 0, "no comments: plain JSON");
                foreach (char c in text) if (c > 126) { Check(false, "only ASCII"); break; }
                var json = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(text);
                Eq(json.Count, 2, "two lists: profiles and schemes");
                var profiles = (object[])json["profiles"];
                Eq(profiles.Length, 4, "four profile updates");
                string[] ids = { "{61c54bbd-c2c6-5271-96e7-009a87ff44bf}", "{0caa0dad-35be-5f56-a8ff-afceeeaa6101}", "{574e775e-4f2a-5b96-ac1e-a2962a402336}", "{b453ae62-4e3d-5e58-b989-0a998ec441b8}" };
                for (int i = 0; i < profiles.Length; i++)
                {
                    var p = (Dictionary<string, object>)profiles[i];
                    Eq((string)p["updates"], ids[i], "profile " + i + " updates the right one");
                    Eq((string)p["colorScheme"], "Forest Focus", "profile " + i + ": colour scheme");
                    Eq(p["useAcrylic"], (object)true, "profile " + i + ": acrylic");
                    Eq(p["opacity"], (object)86, "profile " + i + ": opacity");
                    Eq(p["padding"], (object)"14", "profile " + i + ": padding (a text)");
                    Eq(p.Count, 5, "profile " + i + ": nothing else is changed");
                    Check(!p.ContainsKey("name") && !p.ContainsKey("guid") && !p.ContainsKey("commandline"), "profile " + i + ": no new profile is made");
                }
                var schemes = (object[])json["schemes"];
                Eq(schemes.Length, 1, "one scheme");
                var scheme = (Dictionary<string, object>)schemes[0];
                Eq((string)scheme["name"], "Forest Focus", "its name");
                string[] table = { "black", "red", "green", "yellow", "blue", "purple", "cyan", "white",
                    "brightBlack", "brightRed", "brightGreen", "brightYellow", "brightBlue", "brightPurple", "brightCyan", "brightWhite" };
                foreach (string colour in table) Check(scheme.ContainsKey(colour), "the colour table is complete: " + colour);
                foreach (string colour in new[] { "background", "foreground", "cursorColor", "selectionBackground" }) Check(scheme.ContainsKey(colour), "and it has " + colour);
                Eq(scheme.Count, 21, "name + 20 colours");
                foreach (KeyValuePair<string, object> kv in scheme)
                    if (kv.Key != "name") Check(Regex.IsMatch((string)kv.Value, "^#[0-9A-F]{6}$"), "a colour in the form #RRGGBB: " + kv.Key);
                Eq((string)scheme["background"], "#0A100C", "background");
                Eq((string)scheme["green"], "#A7D39F", "green is the app's sage");
                Eq(TerminalFragment.Colours.Length, 20, "the table the text is made from");
            });

            if (terminalLook == null) return;
            Run("Windows Terminal: the colours are the ones of tools\\terminal-look.py", () =>
            {
                string py = File.ReadAllText(terminalLook);
                int start = py.IndexOf("SCHEME = {", StringComparison.Ordinal);
                int end = start < 0 ? -1 : py.IndexOf('}', start);
                Check(start >= 0 && end > start, "the SCHEME table was found");
                if (start < 0 || end < 0) return;
                var theirs = new Dictionary<string, string>();
                foreach (Match m in Regex.Matches(py.Substring(start, end - start), "\"(\\w+)\":\\s*\"([^\"]+)\"")) theirs[m.Groups[1].Value] = m.Groups[2].Value;
                Eq(theirs["name"], TerminalFragment.SchemeName, "the scheme's name");
                Eq(theirs.Count, TerminalFragment.Colours.Length + 1, "the same number of colours");
                foreach (KeyValuePair<string, string> c in TerminalFragment.Colours)
                    Check(theirs.ContainsKey(c.Key) && theirs[c.Key] == c.Value, "the same colour: " + c.Key);
            });
        }

        // ====================================================================== words

        private static void Plain(Page p, string what)
        {
            var all = new List<string> { p.Title, p.Body, p.Main, p.Other };
            all.AddRange(p.Extra);
            all.AddRange(p.Facts);
            foreach (string s in all)
            {
                if (s == null) continue;
                Check(s.Length > 0 && s.IndexOf('!') < 0 && s == s.Trim() && s.IndexOf("  ", StringComparison.Ordinal) < 0, what + ": plain text [" + s + "]");
                Check(char.IsUpper(s[0]) || char.IsDigit(s[0]) || s[0] == '/', what + ": starts with a capital [" + s + "]");
                foreach (char c in s) if (c > 126) Check(false, what + ": no special characters or emoji [" + s + "]");
            }
        }

        private static void WordTests()
        {
            Run("words: install and update", () =>
            {
                Page p = Words.InstallForm(false);
                Eq(p.Kind, Page.Form, "a form");
                Eq(p.Title, "Install Forest Focus", "title");
                Eq(p.Body, "A small island at the top of your screen: eye breaks, a focus timer, music, a calendar and tools.", "what it is");
                Eq(p.Facts.Length, 3, "three lines in the card");
                Eq(p.Facts[0], "It goes into your own user folder. No admin rights needed.", "line 1");
                Eq(p.Facts[1], "Nothing is downloaded and nothing else is installed.", "line 2");
                Eq(p.Facts[2], "Remove it any time with Forest Focus Uninstall or in Windows Settings.", "line 3");
                Check(p.Main == "Install" && p.Other == "Cancel", "buttons");
                Plain(p, "install");

                p = Words.InstallForm(true);
                Eq(p.Title, "Update Forest Focus", "update: title");
                Eq(p.Body, "A newer version replaces the one you have. Your settings and statistics stay.", "update: the line under it");
                Check(p.Main == "Update" && p.Other == "Cancel", "update: buttons");
                Plain(p, "update");

                Eq(Words.AutostartTitle + "|" + Words.AutostartLine, "Start with Windows|It is there when you sign in", "row 1");
                Eq(Words.TerminalTitle + "|" + Words.TerminalLine, "Forest colours in Windows Terminal|PowerShell and Command Prompt get this look", "row 2");
                Eq(Words.TopLeafTitle + "|" + Words.TopLeafLine, "Add TopLeaf|A slim status bar at the top of the screen", "row 3");
                Eq(Words.SetupTitle, "Forest Focus Setup", "window title");

                Eq(Words.InstallWorking(false).Title, "Installing", "working");
                Eq(Words.InstallWorking(true).Title, "Updating", "working on an update");
                Check(Words.InstallWorking(false).Main == null && Words.InstallWorking(false).Other == null, "no buttons while it works");
                Eq(Words.Status(Step.Closing), "Closing the running Forest Focus", "status 1");
                Eq(Words.Status(Step.Copying), "Copying files", "status 2");
                Eq(Words.Status(Step.StartMenu), "Adding it to the Start menu", "status 3");
                Eq(Words.Status(Step.Autostart), "Turning on start with Windows", "status 4");
                Eq(Words.Status(Step.Terminal), "Adding the colours to Windows Terminal", "status 5");
                Eq(Words.Status(Step.TopLeaf), "Adding TopLeaf", "status 6");
                Eq(Words.Status(Step.Starting), "Starting Forest Focus", "status 7");
            });

            Run("words: every result of Setup", () =>
            {
                Page p = Words.InstallDone(new InstallOutcome { Launched = true });
                Eq(p.Kind, Page.Done, "done");
                Eq(p.Title, "Forest Focus is installed", "fresh: title");
                Eq(p.Body, "Look at the top of your screen: the small sprout is Forest Focus. Click it to open.", "where to look");
                Check(p.Main == "Done" && p.Other == null && p.Extra.Length == 0, "one button, no extra line");
                Plain(p, "done");

                p = Words.InstallDone(new InstallOutcome { Update = true, Launched = true });
                Eq(p.Title, "Forest Focus is up to date", "update: title");
                Eq(p.Body, "Look at the top of your screen: the small sprout is Forest Focus. Click it to open.", "update: where to look");

                p = Words.InstallDone(new InstallOutcome { Launched = true, TopLeafFailed = true });
                Eq(string.Join("|", p.Extra), "TopLeaf could not be added. You can install it later.", "TopLeaf could not be added");
                Eq(p.Title, "Forest Focus is installed", "... and Forest Focus is still installed");

                p = Words.InstallDone(new InstallOutcome { Update = true, OldCopyRuns = true });
                Eq(string.Join("|", p.Extra), "Close the old Forest Focus first: it is still running from another folder.", "an old copy still runs");
                Eq(p.Body, "Open it any time from the Start menu.", "not started: where to find it");

                p = Words.InstallDone(new InstallOutcome());
                Eq(p.Body, "Open it any time from the Start menu.", "installed with /nolaunch: no sprout is promised");

                p = Words.InstallDone(new InstallOutcome { Launched = true, OldCopyRuns = true, TopLeafFailed = true, TerminalFailed = true });
                Eq(p.Extra.Length, 3, "every extra line at once");
                Plain(p, "done with extras");

                p = Words.InstallFailed(Words.Reason(Problem.FileInUse, "ForestFocus.exe"), true);
                Eq(p.Kind, Page.Warn, "failed");
                Eq(p.Title, "Setup could not finish", "failed: title");
                Eq(p.Body, "A file is in use by another program: ForestFocus.exe", "failed: the reason");
                Eq(string.Join("|", p.Extra), "Nothing was changed.", "failed: nothing was changed");
                Eq(p.Main, "Close", "failed: button");
                Eq(Words.InstallFailed("x", false).Extra.Length, 0, "failed and not all put back: no such promise");
                Plain(p, "failed");

                foreach (Requirement r in new[] { Requirement.Windows, Requirement.NewerWindows, Requirement.DotNet })
                {
                    p = Words.NotSupported(r);
                    Eq(p.Title, "This PC cannot run Forest Focus", "not supported: title (" + r + ")");
                    Check(p.Main == "Close" && p.Kind == Page.Warn, "not supported: button (" + r + ")");
                    Plain(p, "not supported");
                }
                Eq(Words.NotSupported(Requirement.Windows).Body, "It needs Windows 10 or 11, 64-bit.", "old or 32-bit Windows");
                Eq(Words.NotSupported(Requirement.DotNet).Body, "It needs .NET Framework 4.8. Windows Update installs it.", "no .NET Framework 4.8");
                Eq(Words.NotSupported(Requirement.NewerWindows).Body, "It needs Windows 10 version 1903 or later, or Windows 11.", "a Windows 10 that is too old");
            });

            Run("words: every result of Uninstall", () =>
            {
                Page p = Words.RemoveForm();
                Eq(p.Title, "Remove Forest Focus?", "question");
                Eq(p.Body, "This closes Forest Focus and removes the program, its Start menu entry and its start with Windows.", "what it does");
                Check(p.Main == "Remove" && p.Other == "Cancel", "buttons");
                Plain(p, "remove");
                Eq(Words.DeleteDataTitle + "|" + Words.DeleteDataLine, "Also delete my settings, statistics and notes|They are kept unless you turn this on", "row 1");
                Eq(Words.RemoveTopLeafTitle + "|" + Words.RemoveTopLeafLine, "Also remove TopLeaf|The status bar that Setup added", "row 2");
                Eq(Words.UninstallTitle, "Forest Focus Uninstall", "window title");
                Eq(Words.RemoveWorking().Title, "Removing", "working");
                Eq(Words.Status(Step.Removing), "Removing the program", "status");
                Eq(Words.Status(Step.RemovingTopLeaf), "Removing TopLeaf", "status with TopLeaf");
                Eq(Words.Status(Step.DeletingData), "Deleting your settings, statistics and notes", "status with the data");

                p = Words.RemoveDone(new RemoveOutcome());
                Eq(p.Title, "Forest Focus was removed", "done: title");
                Eq(p.Body, "Your settings and statistics are kept in case you install it again.", "done: data kept");
                Check(p.Main == "Close" && p.Kind == Page.Done && p.Extra.Length == 0, "done: button");
                Plain(p, "removed");
                p = Words.RemoveDone(new RemoveOutcome { DataDeleted = true });
                Eq(p.Body, "Your settings and statistics were deleted too.", "done: data deleted");
                p = Words.RemoveDone(new RemoveOutcome { DataLeft = 2 });
                Eq(p.Body, "Some of your settings and statistics could not be deleted: another program is using them.", "done: some data is left");
                Plain(p, "removed, data left");
                p = Words.RemoveDone(new RemoveOutcome { TopLeafFailed = true });
                Eq(string.Join("|", p.Extra), "TopLeaf could not be removed. You can remove it in Windows Settings.", "done: TopLeaf is still there");
                Plain(p, "removed, TopLeaf left");

                p = Words.NotInstalled();
                Eq(p.Title, "Forest Focus is not installed", "not installed: title");
                Eq(p.Body, "There is nothing to remove on this PC.", "not installed: line");
                Check(p.Main == "Close" && p.Kind == Page.Info, "not installed: button");
                Plain(p, "not installed");

                p = Words.RemoveFailed(Words.Reason(Problem.FileInUse, "ForestFocus.exe"), true);
                Eq(p.Title, "Uninstall could not finish", "failed: title");
                Eq(string.Join("|", p.Extra), "Nothing was changed.", "failed: nothing was changed");
                Check(p.Main == "Close" && p.Kind == Page.Warn, "failed: button");
                Plain(p, "uninstall failed");
            });

            Run("words: a page as one line", () =>
            {
                Eq(Words.OneLine(Words.InstallDone(new InstallOutcome())), "Forest Focus is installed | Open it any time from the Start menu.", "done");
                Eq(Words.OneLine(Words.InstallFailed("A file is in use by another program: x.dll", true)), "Setup could not finish | A file is in use by another program: x.dll | Nothing was changed.", "failed");
                Eq(Words.OneLine(Words.InstallDone(new InstallOutcome { Launched = true, TopLeafFailed = true })),
                    "Forest Focus is installed | Look at the top of your screen: the small sprout is Forest Focus. Click it to open. | TopLeaf could not be added. You can install it later.", "done with an extra line");
                Eq(Words.OneLine(Words.NotInstalled()), "Forest Focus is not installed | There is nothing to remove on this PC.", "not installed");
                Eq(Words.OneLine(Words.InstallWorking(false)), "Installing", "a page with a title only");
                Check(Words.OneLine(Words.RemoveDone(new RemoveOutcome { DataDeleted = true, TopLeafFailed = true })).IndexOf('\n') < 0, "always one line");
            });

            Run("words: how a centred text is broken into lines", () =>
            {
                Func<string, double> wide = s => s.Length;   // every letter one unit wide
                Eq(string.Join("|", Lines.Balance("Open it any time from the Start menu.", 60, wide)), "Open it any time from the Start menu.", "a text that fits stays one line");
                Eq(string.Join("|", Lines.Balance(Words.TerminalNotAdded, 40, wide)), "The colours for Windows|Terminal could not be added.",
                    "one long sentence: two lines of about the same length, not one word alone in the last line");
                Eq(string.Join("|", Lines.Balance(Words.TopLeafNotRemoved, 60, wide)), "TopLeaf could not be removed.|You can remove it in Windows Settings.", "two sentences, two lines: broken between them");
                Eq(string.Join("|", Lines.Balance(Words.OldCopyRuns, 66, wide)), "Close the old Forest Focus first:|it is still running from another folder.", "one sentence with a colon, two lines: broken after the colon");
                Eq(string.Join("|", Lines.Balance(Words.RemoveDone(new RemoveOutcome { DataLeft = 1 }).Body, 60, wide)), "Some of your settings and statistics could not be deleted:|another program is using them.",
                    "... also when the two lines are not of the same length");
                string look = Words.InstallDone(new InstallOutcome { Launched = true }).Body;
                Eq(string.Join("|", Lines.Balance(look, 70, wide)), "Look at the top of your screen: the small sprout is Forest Focus.|Click it to open.", "sentences come first: a colon inside one of them is no break while the sentences fill the lines");
                Eq(string.Join("|", Lines.Balance(look, 40, wide)), "Look at the top of your screen:|the small sprout is Forest Focus.|Click it to open.", "three lines: after the colon and between the sentences");
                Eq(string.Join("|", Lines.Balance(@"Windows does not allow writing to this folder: C:\Program Files\App", 50, wide)), @"Windows does not allow writing to this folder:|C:\Program Files\App",
                    "the colon of a drive is no break");
                Eq(string.Join("|", Lines.Balance(Words.Needs(Requirement.DotNet), 40, wide)), "It needs .NET Framework 4.8.|Windows Update installs it.", "a point inside a word or a number ends no sentence");
                Eq(string.Join("|", Lines.Balance("One. Two. Three is a much longer sentence than the others are.", 40, wide)), "One. Two. Three is a much longer|sentence than the others are.",
                    "more sentences than lines: lines of about the same length");
                Eq(string.Join("|", Lines.Balance(Words.Reason(Problem.FileInUse, "Microsoft.Web.WebView2.Core.dll"), 50, wide)), "A file is in use by another program:|Microsoft.Web.WebView2.Core.dll", "a file name goes to the second line whole");
                string[] path = Lines.Balance(@"Windows does not allow writing to this folder: C:\A\Very\Long\Folder\Name\That\Fits\On\No\Line", 30, wide);
                Eq(string.Join("|", path), @"Windows does not allow|writing to this folder:|C:\A\Very\Long\Folder\Name\That\Fits\On\No\Line", "a word that is wider than a line gets a line of its own, and the lines before it are in balance");
                Eq(string.Join("|", Lines.Balance("a  b ", 10, wide)), "a b", "spaces are tidied");
                Eq(string.Join("|", Lines.Balance(null, 10, wide)), "", "nothing gives one empty line");
                Eq(string.Join("|", Lines.Balance("", 10, wide)), "", "an empty text gives one empty line");

                var all = new List<string>();
                foreach (Page p in new[]
                {
                    Words.InstallDone(new InstallOutcome { Launched = true, OldCopyRuns = true, TopLeafFailed = true, TerminalFailed = true }), Words.InstallDone(new InstallOutcome()),
                    Words.InstallFailed(Words.Reason(Problem.DiskFull, null), true), Words.NotSupported(Requirement.Windows), Words.NotSupported(Requirement.NewerWindows), Words.NotSupported(Requirement.DotNet),
                    Words.RemoveDone(new RemoveOutcome()), Words.RemoveDone(new RemoveOutcome { DataDeleted = true, TopLeafFailed = true }), Words.RemoveDone(new RemoveOutcome { DataLeft = 1 }), Words.NotInstalled(),
                })
                {
                    all.Add(p.Title); all.Add(p.Body); all.AddRange(p.Extra);
                }
                foreach (string text in all)
                    for (int width = 12; width <= 90; width++)
                    {
                        string[] lines = Lines.Balance(text, width, wide);
                        bool whole = string.Join(" ", lines) == text, fits = true, noLoneWord = true;
                        foreach (string line in lines) if (line.Length > width && line.IndexOf(' ') >= 0) fits = false;
                        string last = lines[lines.Length - 1];
                        if (lines.Length == 2 && last.IndexOf(' ') < 0 && last.Length * 3 < lines[0].Length) noLoneWord = false;
                        Check(whole && fits && noLoneWord, "every result text at every width: whole, inside the width, no lone short word [" + text + "] at " + width);
                    }
            });

            Run("words: exit codes", () =>
            {
                Check(ExitCodes.Done == 0 && ExitCodes.Failed == 1 && ExitCodes.Cancelled == 2 && ExitCodes.Refused == 3, "0 done, 1 failed, 2 cancelled, 3 refused by a test build");
            });
        }
    }
}
