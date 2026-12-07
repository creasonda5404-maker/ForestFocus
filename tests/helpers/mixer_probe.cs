using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using ForestFocus.Core;

namespace ForestFocus.App
{
    // Reads the per-program volumes exactly the way the app does. "list" changes nothing.
    // "set KEY LEVEL" / "mute KEY 0|1" change one program and are only ever used on the silent test player.
    internal static class MixerProbe
    {
        private static void Print()
        {
            List<AppSound> apps = AudioMixer.Apps();
            if (apps == null) { Console.WriteLine("no sound output"); return; }
            Console.WriteLine(apps.Count + " programs");
            foreach (AppSound a in apps)
                Console.WriteLine("  key=" + (a.Key == AudioMixer.SystemKey ? "<system>" : a.Key) + " | name=" + a.Name + " | level=" + a.Level.ToString("0.000", CultureInfo.InvariantCulture)
                    + " | muted=" + a.Muted + " | playing=" + a.Active);
        }

        [STAThread]
        private static int Main(string[] args)
        {
            string mode = args.Length > 0 ? args[0] : "list";
            if (mode == "list")
            {
                Print();
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < 50; i++) AudioMixer.Apps();
                Console.WriteLine("read: " + (sw.Elapsed.TotalMilliseconds / 50).ToString("0.00", CultureInfo.InvariantCulture) + " ms each (names remembered)");
                AudioMixer.Forget();
                sw.Restart();
                AudioMixer.Apps();
                Console.WriteLine("read with names looked up again: " + sw.Elapsed.TotalMilliseconds.ToString("0.00", CultureInfo.InvariantCulture) + " ms");
                using (var v = new SystemVolume())
                {
                    double level; bool muted;
                    Console.WriteLine("this PC: ok=" + v.Get(out level, out muted) + " level=" + level.ToString("0.000", CultureInfo.InvariantCulture) + " muted=" + muted);
                }
                return 0;
            }
            if (mode == "master-same")
            {
                // writes the PC's volume and mute exactly as they already are: proves the write path without changing anything
                using (var v = new SystemVolume())
                {
                    double level; bool muted;
                    if (!v.Get(out level, out muted)) { Console.WriteLine("no output"); return 1; }
                    Console.WriteLine("before: level=" + level.ToString("0.0000", CultureInfo.InvariantCulture) + " muted=" + muted);
                    Console.WriteLine("write same level -> " + AudioMixer.SetMaster(v, level, null));
                    Console.WriteLine("write same mute  -> " + AudioMixer.SetMaster(v, null, muted));
                    Console.WriteLine("write both       -> " + AudioMixer.SetMaster(v, level, muted));
                    double l2; bool m2;
                    v.Get(out l2, out m2);
                    Console.WriteLine("after:  level=" + l2.ToString("0.0000", CultureInfo.InvariantCulture) + " muted=" + m2 + " unchanged=" + (Math.Abs(l2 - level) < 0.0005 && m2 == muted));
                }
                return 0;
            }
            if (args.Length < 3) { Console.WriteLine("usage: list | master-same | set KEY LEVEL | mute KEY 0|1"); return 2; }
            string key = args[1].ToLowerInvariant();
            if (key != "powershell") { Console.WriteLine("refused: this probe only ever changes the silent test player"); return 3; }
            bool ok = mode == "set" ? AudioMixer.Set(key, double.Parse(args[2], CultureInfo.InvariantCulture), null)
                : AudioMixer.Set(key, null, args[2] == "1");
            Console.WriteLine(mode + " " + key + " " + args[2] + " -> " + ok);
            Print();
            return ok ? 0 : 1;
        }
    }
}
