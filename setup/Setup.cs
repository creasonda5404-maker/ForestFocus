using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;

[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: AssemblyProduct("Forest Focus")]
#if UNINSTALLER && TESTONLY
[assembly: AssemblyTitle("Forest Focus Uninstall (test build)")]
#elif UNINSTALLER
[assembly: AssemblyTitle("Forest Focus Uninstall")]
#elif TESTONLY
[assembly: AssemblyTitle("Forest Focus Setup (test build)")]
#else
[assembly: AssemblyTitle("Forest Focus Setup")]
#endif

// "Forest Focus Setup.exe" and "Forest Focus Uninstall.exe" are this one source: build-setup.ps1 compiles it twice,
// the second time with the symbol UNINSTALLER. With the symbol TESTONLY the result is a test build, which does
// nothing without /testroot and never shows a window (see Gate in SetupCore.cs).
//
//   SetupCore.cs     everything that is decided without touching the PC (tested by tests\SetupTests.cs)
//   SetupSystem.cs   the PC: files, registry, Start menu, other programs; the one place that asks Places
//   SetupInstall.cs  what Setup does      SetupRemove.cs  what Uninstall does
//   SetupUi.cs       the window, and the off-screen pictures of it
namespace ForestFocus.Setup
{
    /// <summary>A switch under the question, as the window shows it and the work reads it.</summary>
    internal sealed class Row
    {
        public readonly string Title, Line;
        public bool On;

        public Row(string title, string line, bool on) { Title = title; Line = line; On = on; }
    }

    /// <summary>What a window, or a silent run, needs from the program behind it. Setup is one flow, Uninstall the other.</summary>
    internal interface IFlow
    {
        string Title { get; }

        /// <summary>Looks at this PC. Gives the question to ask, or the page that says why there is nothing to do.</summary>
        Page First();

        /// <summary>The switches under the question. The window changes their On.</summary>
        Row[] Rows { get; }

        Page Working { get; }

        /// <summary>Does the work on the calling thread, tells each step as it begins, and gives the last page.</summary>
        Page Run(Action<Step, double> progress);

        /// <summary>The program's exit code once First has stopped the run or Run has returned.</summary>
        int ExitCode { get; }
    }

    internal static class Program
    {
#if UNINSTALLER
        private static readonly bool Uninstaller = true;
#else
        private static readonly bool Uninstaller = false;
#endif
#if TESTONLY
        private static readonly bool TestOnly = true;
#else
        private static readonly bool TestOnly = false;
#endif

        /// <summary>This program's own file.</summary>
        public static readonly string Self = Assembly.GetExecutingAssembly().Location;

        [STAThread]
        private static int Main(string[] args)
        {
            Options o = CommandLine.Parse(args, Uninstaller);
            string refused = Gate.Check(TestOnly, o);
            if (refused != null) { Say(refused); return ExitCodes.Refused; }
            if (o.Error != null) return Mistake(o, o.Error);

            Places places;
            try { places = Places.For(o); }
            catch (SetupException ex) { return Mistake(o, ex.Message); }
            foreach (string named in new[] { o.Log, o.Snapshot })
                if (named != null && !places.Allows(named)) return Mistake(o, Words.Reason(Problem.OutsideTestRoot, named));

            string title = Uninstaller ? Words.UninstallTitle : Words.SetupTitle;
            if (o.Snapshot != null && !o.Drive) return Pictures.DrawAll(o, title, Scenes());

            var m = new Machine(places, new Log(o.Log));
            m.Log.Line(title + " " + Assembly.GetExecutingAssembly().GetName().Version + (TestOnly ? " (test build)" : ""));
            bool mine;
            using (var one = new Mutex(true, places.SetupMutexName, out mine))
            {
                try
                {
#if UNINSTALLER
                    if (!mine && o.Stage2) mine = WaitFor(one);
#endif
                    if (!mine)
                    {
                        // a second Setup or Uninstall while one is at work just closes
                        m.Log.Line(Words.AnotherRuns);
                        if (o.Silent) Say(Words.AnotherRuns);
                        return ExitCodes.Cancelled;
                    }
                    return Run(o, m);
                }
                finally { if (mine) one.ReleaseMutex(); }
            }
        }

        private static int Run(Options o, Machine m)
        {
#if UNINSTALLER
            var flow = new RemoveFlow(m, o);
            if (!o.Stage2 && flow.HandOver()) return ExitCodes.Done;
#else
            var flow = new InstallFlow(m, o);
#endif
            int code = o.Silent ? Quiet(flow) : Ui.Show(flow, o, m.Log);
#if UNINSTALLER
            if (o.Stage2 && TempCopy.IsOne(Self, m.Places.Temp)) m.DeleteLater(Self);
#endif
            return code;
        }

        private static Scene[] Scenes()
        {
#if UNINSTALLER
            return RemoveFlow.Scenes();
#else
            return InstallFlow.Scenes();
#endif
        }

        private static int Quiet(IFlow flow)
        {
            Page page = flow.First();
            if (page.Kind == Page.Form) page = flow.Run(null);
            Say(Words.OneLine(page));
            return flow.ExitCode;
        }

        /// <summary>A command line that cannot be followed: nothing is done. A silent run says why in one line, a normal one in its window.</summary>
        private static int Mistake(Options o, string sentence)
        {
            if (o.Silent || o.Snapshot != null) Say(sentence);
            else Ui.Show(new Refusal(Uninstaller ? Words.UninstallTitle : Words.SetupTitle, Uninstaller ? Words.RemoveFailed(sentence, true) : Words.InstallFailed(sentence, true)), o, new Log(null));
            return ExitCodes.Failed;
        }

#if UNINSTALLER
        /// <summary>The uninstaller's copy starts while the program in the install folder is still closing: give that one a moment.</summary>
        private static bool WaitFor(Mutex one)
        {
            try { return one.WaitOne(8000); }
            catch (AbandonedMutexException) { return true; }   // it ended without letting go: the mark is ours now
        }
#endif

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AttachConsole(int processId);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetStdHandle(int which);

        [DllImport("kernel32.dll")]
        private static extern int GetFileType(IntPtr handle);

        /// <summary>
        /// One line for whoever started this program from a script or a console. A program without a console
        /// window has no other way to say why it did nothing.
        /// </summary>
        private static void Say(string line)
        {
            try
            {
                IntPtr output = GetStdHandle(-11);
                bool redirected = output != IntPtr.Zero && output != new IntPtr(-1) && GetFileType(output) != 0;
                if (!redirected) AttachConsole(-1);   // then the console it was started from, if there is one
                Console.Out.WriteLine(line);
                Console.Out.Flush();
            }
            catch (Exception) { }   // nobody is listening
        }
    }

    /// <summary>The flow of a run that ends before it begins: one page that says why.</summary>
    internal sealed class Refusal : IFlow
    {
        private readonly string _title;
        private readonly Page _page;

        public Refusal(string title, Page page) { _title = title; _page = page; }

        public string Title { get { return _title; } }
        public Row[] Rows { get { return new Row[0]; } }
        public Page Working { get { return _page; } }
        public int ExitCode { get { return ExitCodes.Failed; } }
        public Page First() { return _page; }
        public Page Run(Action<Step, double> progress) { return _page; }
    }
}
