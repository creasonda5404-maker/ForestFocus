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
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace ForestFocus.App
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            // Test-only switches (used by the automated UI checks; normal launches never pass them):
            //   --data-dir=PATH  --work-seconds=N  --break-seconds=N  --autostart
            string dataDir = Arg(args, "--data-dir=");
            _logDir = dataDir;
            string suffix = dataDir == null ? "" : "." + (dataDir.ToLowerInvariant().GetHashCode() & 0x7fffffff);
            bool created;
            using (var mutex = new Mutex(true, @"Local\ForestFocus.SingleInstance.v1" + suffix, out created))
            using (var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ForestFocus.Show.v1" + suffix))
            using (var exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ForestFocus.Exit.v1" + suffix))
            {
                if (!created)
                {
                    // Already running: open its dashboard (or ask it to exit gracefully with --exit), then quit quietly.
                    if (args.Contains("--exit")) exitSignal.Set(); else showSignal.Set();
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

                c = new Controller(dataDir, Seconds(Arg(args, "--work-seconds=")), Seconds(Arg(args, "--break-seconds=")));
                RegisteredWaitHandle wait = ThreadPool.RegisterWaitForSingleObject(showSignal, (st, timedOut) =>
                    app.Dispatcher.BeginInvoke(new Action(() => { if (c.Manager != null) { IslandWindow w = c.Manager.Nearest(); if (w != null) w.OpenDash(); } })), null, -1, false);
                RegisteredWaitHandle waitExit = ThreadPool.RegisterWaitForSingleObject(exitSignal, (st, timedOut) =>
                    app.Dispatcher.BeginInvoke(new Action(() => c.Exit())), null, -1, true);
                c.Run(args.Contains("--startup"), args.Contains("--autostart"));
                app.Run();
                wait.Unregister(null);
                waitExit.Unregister(null);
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
