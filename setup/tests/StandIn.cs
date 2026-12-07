using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

// A stand-in for "the running Forest Focus" in setup\tests\setup-test.ps1. It never makes a window and it ends
// by itself after a minute at most, so a test that fails leaves nothing running.
//
//   StandIn.exe --instance=SUFFIX [--deaf] [--ready=FILE]
//     holds the app's one-copy mark with that suffix and ends when the app's exit signal with that suffix is set
//     (--deaf: it ignores the signal); --ready=FILE gets its process id as soon as the mark is held.
//
// Without --instance it does nothing and ends at once: it can never use the real app's names. That is also how it
// plays "TopLeaf's setup file" inside a test build of Setup (build-setup.ps1 -StandInTopLeaf), which only carries it.
namespace ForestFocus.Setup.Tests
{
    internal static class StandIn
    {
        private const int LifeMs = 60000;

        private static int Main(string[] args)
        {
            string instance = null, ready = null;
            bool deaf = false;
            foreach (string a in args)
            {
                if (a.StartsWith("--instance=", StringComparison.Ordinal)) instance = a.Substring(11);
                else if (a.StartsWith("--ready=", StringComparison.Ordinal)) ready = a.Substring(8);
                else if (a == "--deaf") deaf = true;
            }
            if (string.IsNullOrEmpty(instance)) return 0;

            bool created;
            using (var mark = new Mutex(true, @"Local\ForestFocus.SingleInstance.v1" + instance, out created))
            using (var exit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ForestFocus.Exit.v1" + instance))
            {
                if (!created) return 2;
                if (ready != null)
                {
                    using (Process me = Process.GetCurrentProcess()) File.WriteAllText(ready, me.Id.ToString(CultureInfo.InvariantCulture));
                }
                if (deaf) Thread.Sleep(LifeMs);
                else exit.WaitOne(LifeMs);
                mark.ReleaseMutex();
            }
            return 0;
        }
    }
}
