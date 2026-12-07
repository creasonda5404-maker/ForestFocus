using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// "Back after a crash": asks Windows (RegisterApplicationRestart) to start Forest Focus again with
    /// "--startup --restarted" after a crash or a hang. Never after an update or a restart of Windows (flags), never
    /// after a normal exit, --exit or a shutdown (the registration is taken back), never twice in ten minutes (a start
    /// that Windows made registers only ten minutes later), and never in a test run.
    /// </summary>
    internal static class ComebackWatch
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegisterApplicationRestart(string pwzCommandline, int dwFlags);

        [DllImport("kernel32.dll")]
        private static extern int UnregisterApplicationRestart();

        private static DispatcherTimer _later;
        private static bool _over;

        /// <summary>Called once, right after the app started.</summary>
        public static void Start(Controller c, bool restarted)
        {
            if (TestArgs.Active || c == null || Application.Current == null) return; // a test run never registers
            string path = Path.Combine(c.DataDir, Comeback.FileName);
            DateTime now = DateTime.UtcNow;
            string stored = null;
            try { if (File.Exists(path)) stored = File.ReadAllText(path); } catch (Exception) { }
            TimeSpan wait = Comeback.Wait(now, stored, restarted);
            if (restarted)
            {
                try { File.WriteAllText(path, Comeback.Stamp(now)); } catch (Exception) { }
                Note(c.DataDir, "Started again by Windows after a crash or a hang.");
            }
            Application.Current.Exit += (s, e) => Stop();
            Application.Current.SessionEnding += (s, e) => Stop(); // Windows signs out or shuts down: no restart afterwards
            if (wait <= TimeSpan.Zero) { Register(); return; }
            _later = new DispatcherTimer { Interval = wait };
            _later.Tick += (s, e) => { _later.Stop(); Register(); };
            _later.Start();
        }

        private static void Register()
        {
            if (_over || !Comeback.Fits(Comeback.CommandLine)) return;
            try { RegisterApplicationRestart(Comeback.CommandLine, Comeback.Flags); } catch (Exception) { }
        }

        /// <summary>A normal end: take the registration back.</summary>
        private static void Stop()
        {
            if (_over) return;
            _over = true;
            if (_later != null) _later.Stop();
            try { UnregisterApplicationRestart(); } catch (Exception) { }
        }

        private static void Note(string dir, string line)
        {
            try { File.AppendAllText(Path.Combine(dir, "error.log"), DateTime.Now.ToString("s", CultureInfo.InvariantCulture) + "  " + line + Environment.NewLine + Environment.NewLine); }
            catch (Exception) { }
        }
    }
}
