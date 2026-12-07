using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: AssemblyTitle("Forest Focus")]
[assembly: AssemblyProduct("Forest Focus")]
[assembly: AssemblyDescription("A cozy 20-20-20 eye-care timer and study stopwatch")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]

namespace ForestFocus.App
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            // Test-only switches (used by the automated UI checks; normal launches never pass them):
            //   --data-dir=PATH  --work-seconds=N  --break-seconds=N  --autostart
            //   --spotify-ws=HOST:PORT   talk to a stand-in for Spotify's player instead of starting the real one
            //   --tab=N                  open the dashboard on tab N (0-8)
            //   --snapshot=DIR           keep every window off the screen, save a picture of each tab into DIR, exit
            string snapshot = Arg(args, "--snapshot=");
            string dataDir = Arg(args, "--data-dir=");
            if (snapshot != null && dataDir == null) dataDir = Path.Combine(snapshot, "data"); // never the real settings
            _logDir = dataDir;
            if (snapshot != null)
            {
                // an off-screen picture run is never urgent: it must not take frames from a game in front
                try { using (var me = System.Diagnostics.Process.GetCurrentProcess()) me.PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal; }
                catch (Exception) { }
            }
            TestArgs.Init(args, dataDir != null); // extra --name=value switches for test runs; ignored in a normal launch
            string suffix = ForestFocus.Core.CommandLine.Suffix(dataDir); // "" for the real app; a test run's names always differ
            bool created;
            using (var mutex = new Mutex(true, @"Local\ForestFocus.SingleInstance.v1" + suffix, out created))
            using (var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ForestFocus.Show.v1" + suffix))
            using (var exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ForestFocus.Exit.v1" + suffix))
            using (var commandSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ForestFocus.Core.CommandLine.EventName(suffix)))
            {
                if (!created)
                {
                    // Already running: open its dashboard (or ask it to exit gracefully with --exit), then quit quietly.
                    // A command (--timer=25 "Report", --focus=..., --remind=..., --tab=N, --mute-mic=...) is handed over
                    // as one small file; a command switch that does not parse does nothing at all.
                    ForestFocus.Core.StartStep step = ForestFocus.Core.CommandLine.SecondStart(args);
                    if (step == ForestFocus.Core.StartStep.SignalExit) exitSignal.Set();
                    else if (step == ForestFocus.Core.StartStep.SendCommand) Remote.Hand(dataDir, suffix, args, commandSignal);
                    else if (step == ForestFocus.Core.StartStep.SignalShow) showSignal.Set();
                    return 0;
                }
                if (args.Contains("--exit")) return 0; // nothing running

                // Software rendering: this tiny UI never needs the GPU, so the app never creates a Direct3D device
                // and cannot affect GPU/display power states (important on hybrid-graphics laptops).
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
                Timeline.DesiredFrameRateProperty.OverrideMetadata(typeof(Timeline), new FrameworkPropertyMetadata(60));

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Controller c = null;
                int errors = 0;
                app.DispatcherUnhandledException += (s, e) =>
                {
                    Log(e.Exception);
                    if (c != null) c.EmergencySave();
                    e.Handled = ++errors < 20;
                };
                AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                {
                    Log(e.ExceptionObject as Exception);
                    if (c != null) c.EmergencySave();
                };
                app.SessionEnding += (s, e) => { if (c != null) c.EmergencySave(); };

                c = new Controller(dataDir, Seconds(Arg(args, "--work-seconds=")), Seconds(Arg(args, "--break-seconds=")), Arg(args, "--spotify-ws="));
                c.Offscreen = snapshot != null;
                if (snapshot != null) { AudioMixer.Trace = new System.Collections.Generic.List<string>(); }
                RegisteredWaitHandle wait = ThreadPool.RegisterWaitForSingleObject(showSignal, (st, timedOut) =>
                    app.Dispatcher.BeginInvoke(new Action(() => { if (c.Manager != null) { IslandWindow w = c.Manager.Nearest(); if (w != null) w.OpenDash(); } })), null, -1, false);
                RegisteredWaitHandle waitExit = ThreadPool.RegisterWaitForSingleObject(exitSignal, (st, timedOut) =>
                    app.Dispatcher.BeginInvoke(new Action(() => c.Exit())), null, -1, true);
                RegisteredWaitHandle waitCommand = ThreadPool.RegisterWaitForSingleObject(commandSignal, (st, timedOut) =>
                    app.Dispatcher.BeginInvoke(new Action(Remote.Receive)), null, -1, false);
                c.Run(args.Contains("--startup"), args.Contains("--autostart"));
                ComebackWatch.Start(c, args.Contains("--restarted"));
                if (snapshot != null) Snapshots.Run(c, snapshot, Arg(args, "--scenes="));
                else
                {
                    double tab = Seconds(Arg(args, "--tab=")) ?? -1;
                    if (Arg(args, "--tab=") == "0") tab = 0;
                    if (tab >= 0) app.Dispatcher.BeginInvoke(new Action(() => { IslandWindow w = c.Manager.Nearest(); if (w != null) w.ShowTab((int)tab); }));
                }
                Remote.Start(c, args, suffix); // this start's own command, and any left in the commands folder
                app.Run();
                wait.Unregister(null);
                waitExit.Unregister(null);
                waitCommand.Unregister(null);
                GC.KeepAlive(mutex);
            }
            return 0;
        }

        private static string Arg(string[] args, string prefix)
        {
            string a = args.FirstOrDefault(x => x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            return a == null ? null : a.Substring(prefix.Length).Trim('"');
        }

        private static double? Seconds(string s)
        {
            double d;
            if (s != null && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) && d > 0) return d;
            return null;
        }

        private static string _logDir;

        private static void Log(Exception ex)
        {
            try
            {
                string dir = _logDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForestFocus");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "error.log");
                if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Delete(path);
                File.AppendAllText(path, DateTime.Now.ToString("s") + "  " + ex + Environment.NewLine + Environment.NewLine);
            }
            catch { }
        }
    }
}
