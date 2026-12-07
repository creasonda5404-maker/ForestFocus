#if !UNINSTALLER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

// What "Forest Focus Setup.exe" does (SETUP brief, section 4).
namespace ForestFocus.Setup
{
    internal sealed class InstallFlow : IFlow
    {
        private readonly Machine _m;
        private readonly Options _o;
        private InstallPlan _plan;
        private Row _autostart, _terminal, _topLeaf;
        private Row[] _rows = new Row[0];
        private int _exit = ExitCodes.Cancelled;

        public InstallFlow(Machine m, Options o) { _m = m; _o = o; }

        public string Title { get { return Words.SetupTitle; } }
        public Row[] Rows { get { return _rows; } }
        public Page Working { get { return Words.InstallWorking(_plan.Update); } }
        public int ExitCode { get { return _exit; } }

        public Page First()
        {
            try
            {
                Requirement missing = Machine.Meets();
                if (missing != Requirement.Met) return Stop(Words.NotSupported(missing));
                _plan = Planner.Install(_o, _m.Look(Embedded.Has(FileList.CarriedTopLeaf)), _m.Places.DefaultInstallDir);
            }
            catch (Exception ex) { return Stop(Failed(ex, true)); }

            var rows = new List<Row>();
            rows.Add(_autostart = new Row(Words.AutostartTitle, Words.AutostartLine, _plan.Autostart));
            if (_plan.TerminalOffered) rows.Add(_terminal = new Row(Words.TerminalTitle, Words.TerminalLine, _plan.Terminal));
            if (_plan.TopLeafOffered) rows.Add(_topLeaf = new Row(Words.TopLeafTitle, Words.TopLeafLine, _plan.TopLeaf));
            _rows = rows.ToArray();
            _m.Log.Line((_plan.Update ? "Update in " : "Install into ") + _plan.Dir);
            return Words.InstallForm(_plan.Update);
        }

        public Page Run(Action<Step, double> progress)
        {
            _plan.Autostart = _autostart.On;
            if (_terminal != null) _plan.Terminal = _terminal.On;
            if (_topLeaf != null) _plan.TopLeaf = _topLeaf.On;

            var installer = new Installer(_m, _plan, progress);
            Page page;
            try
            {
                page = Words.InstallDone(installer.Run());
                _exit = ExitCodes.Done;
            }
            catch (Exception ex)
            {
                page = Failed(ex, installer.NothingChanged);
                _exit = ExitCodes.Failed;
            }
            _m.Log.Line(Words.OneLine(page));
            return page;
        }

        private Page Stop(Page page)
        {
            _exit = ExitCodes.Failed;
            _m.Log.Line(Words.OneLine(page));
            return page;
        }

        /// <summary>The window gets a sentence for a person; the technical text goes to the log only.</summary>
        private Page Failed(Exception ex, bool nothingChanged)
        {
            _m.Log.Error("Error", ex);
            var known = ex as SetupException;
            return Words.InstallFailed(known != null ? known.Message : Words.Reason(Problem.Unexpected, null), nothingChanged);
        }

        /// <summary>The pages of the window, for /snapshot: nothing here looks at the PC.</summary>
        public static Scene[] Scenes()
        {
            Page fresh = Words.InstallForm(false), update = Words.InstallForm(true);
            Func<bool, Row> autostart = on => new Row(Words.AutostartTitle, Words.AutostartLine, on);
            Func<bool, Row> terminal = on => new Row(Words.TerminalTitle, Words.TerminalLine, on);
            Func<bool, Row> topLeaf = on => new Row(Words.TopLeafTitle, Words.TopLeafLine, on);
            Step[] steps = Steps.ForInstall(true, new InstallPlan { Autostart = true, Launch = true });
            const string All = "setup-01-fresh-all-options", One = "setup-02-fresh", Update = "setup-03-update";
            return new[]
            {
                new Scene { Name = All, Page = fresh, Rows = new[] { autostart(true), terminal(false), topLeaf(false) } },
                new Scene { Name = One, Page = fresh, Rows = new[] { autostart(true) } },
                new Scene { Name = Update, Page = update, Rows = new[] { autostart(true), terminal(true) } },
                new Scene { Name = "setup-04-working", Page = Words.InstallWorking(false), Progress = Steps.Fraction(steps, Step.Copying), Status = Words.Status(Step.Copying), FrameOf = One },
                new Scene { Name = "setup-05-done", Page = Words.InstallDone(new InstallOutcome { Launched = true }), FrameOf = One },
                new Scene { Name = "setup-06-done-update", Page = Words.InstallDone(new InstallOutcome { Update = true, Launched = true }), FrameOf = Update },
                new Scene { Name = "setup-07-done-topleaf-not-added", Page = Words.InstallDone(new InstallOutcome { Launched = true, TopLeafFailed = true }), FrameOf = All },
                new Scene { Name = "setup-08-failed", Page = Words.InstallFailed(Words.Reason(Problem.FileInUse, "Microsoft.Web.WebView2.Core.dll"), true), FrameOf = One },
                new Scene { Name = "setup-09-not-supported", Page = Words.NotSupported(Requirement.Windows) },
                new Scene { Name = "setup-10-not-supported-net", Page = Words.NotSupported(Requirement.DotNet) },
                new Scene { Name = "setup-11-done-old-copy-runs", Page = Words.InstallDone(new InstallOutcome { Update = true, OldCopyRuns = true }), FrameOf = Update },
                new Scene { Name = "setup-12-done-every-extra-line", Page = Words.InstallDone(new InstallOutcome { OldCopyRuns = true, TopLeafFailed = true, TerminalFailed = true }), FrameOf = All },
                new Scene { Name = "setup-13-working-update", Page = Words.InstallWorking(true), Progress = Steps.Fraction(steps, Step.Closing), Status = Words.Status(Step.Closing), FrameOf = Update },
                new Scene { Name = "setup-14-switches-on", Page = fresh, Rows = new[] { autostart(false), terminal(true), topLeaf(true) } },
                new Scene { Name = "setup-15-focus-on-button", Page = fresh, Rows = new[] { autostart(true), terminal(false), topLeaf(false) }, Focus = fresh.Main },
                new Scene { Name = "setup-16-focus-on-switch", Page = fresh, Rows = new[] { autostart(true), terminal(false), topLeaf(false) }, Focus = Words.TerminalTitle },
                new Scene { Name = "setup-17-focus-on-close", Page = Words.InstallDone(new InstallOutcome { Launched = true }), FrameOf = One, Focus = Words.Close },
            };
        }
    }

    /// <summary>
    /// The install itself. The files, the Start menu shortcut, the Installed apps entry and the start-with-Windows
    /// value are one piece of work: all of it happens, or everything is put back as it was. The Windows Terminal
    /// colours, TopLeaf and starting the app come after that and cannot make the install fail.
    /// </summary>
    internal sealed class Installer
    {
        private readonly Machine _m;
        private readonly InstallPlan _plan;
        private readonly Action<Step, double> _progress;
        private readonly List<Action> _undo = new List<Action>();
        private Step[] _steps = new Step[0];

        public Installer(Machine m, InstallPlan plan, Action<Step, double> progress)
        {
            _m = m; _plan = plan; _progress = progress;
            NothingChanged = true;
        }

        /// <summary>After a failure: is everything as it was before? (A Forest Focus that was running has been closed either way.)</summary>
        public bool NothingChanged { get; private set; }

        public InstallOutcome Run()
        {
            string dir = _plan.Dir;
            if (!Paths.IsInstallDir(dir)) throw new SetupException(Problem.BadFolder, dir);
            _m.Check(dir);
            if (_m.Places.MixesWithData(dir)) throw new SetupException(Problem.BadFolder, dir);
            dir = Paths.Normalize(dir);
            string exe = Path.Combine(dir, FileList.AppExe);
            var outcome = new InstallOutcome { Update = _plan.Update };

            bool runs = AppCloser.IsRunning(_m.Places, exe), ranFromHere = false;
            _steps = Steps.ForInstall(runs, _plan);
            if (runs)
            {
                At(Step.Closing);
                outcome.OldCopyRuns = !AppCloser.Close(_m, exe, out ranFromHere);
            }

            try
            {
                At(Step.Copying);
                long bytes = CopyFiles(dir);
                At(Step.StartMenu);
                AddShortcut(exe);
                WriteEntry(dir, exe, bytes);
                SetRunValue(exe);
            }
            catch (Exception)
            {
                PutEverythingBack();
                if (ranFromHere && _plan.Launch && File.Exists(exe))
                {
                    _m.Log.Line("Starting the version that was there before");
                    _m.StartProgram(exe);
                }
                throw;
            }

            Tidy(dir);
            TerminalColours(outcome);
            TopLeaf(outcome);
            if (_plan.Launch && !outcome.OldCopyRuns)
            {
                At(Step.Starting);
                outcome.Launched = _m.StartProgram(exe);
            }
            return outcome;
        }

        private void At(Step step)
        {
            _m.Log.Line(Words.Status(step));
            if (_progress != null) _progress(step, Steps.Fraction(_steps, step));
        }

        private void PutEverythingBack()
        {
            _m.Log.Line("Putting everything back");
            for (int i = _undo.Count - 1; i >= 0; i--)
            {
                try { _undo[i](); }
                catch (Exception ex)
                {
                    NothingChanged = false;
                    _m.Log.Error("Could not put back", ex);
                }
            }
            _undo.Clear();
        }

        /// <summary>
        /// Every file is first written under a temporary name next to its place. Only when all of them are there
        /// do they take their places, and the files of the version before wait under a second temporary name
        /// until the install is through.
        /// </summary>
        private long CopyFiles(string dir)
        {
            var made = new List<string>();   // folders that are new, the deepest first: a failed fresh install takes them away again
            for (string d = dir; d != null && !Directory.Exists(d); d = Path.GetDirectoryName(d)) made.Add(d);
            _undo.Add(() => { foreach (string d in made) _m.RemoveIfEmpty(d); });
            _m.CreateDirectory(dir);

            string[] files = FileList.Payload;
            long bytes = 0;
            foreach (string name in files)
            {
                string fresh = Path.Combine(dir, name + FileList.NewEnding);
                _undo.Add(() => _m.Delete(fresh));
                using (Stream content = Embedded.Open(FileList.ResourceName(name))) bytes += _m.Write(fresh, content);
            }
            foreach (string name in files)
            {
                string place = Path.Combine(dir, name), fresh = place + FileList.NewEnding, old = place + FileList.OldEnding;
                if (File.Exists(place))
                {
                    _m.Delete(old);   // left over from an earlier try
                    _m.Move(place, old);
                    _undo.Add(() => _m.Move(old, place));
                }
                _m.Move(fresh, place);
                _undo.Add(() => _m.Delete(place));
            }
            return bytes;
        }

        /// <summary>The install is through: the files of the version before go, and so do files the new version no longer has.</summary>
        private void Tidy(string dir)
        {
            foreach (string name in FileList.Payload) _m.TryDelete(Path.Combine(dir, name + FileList.OldEnding));
            foreach (string name in FileList.Obsolete(_plan.OldFiles, FileList.Payload))
            {
                _m.TryDelete(Path.Combine(dir, name));
                foreach (string temporary in FileList.TempNames(name)) _m.TryDelete(Path.Combine(dir, temporary));
            }
        }

        private void AddShortcut(string exe)
        {
            string link = _m.Places.ShortcutFile, folder = Path.GetDirectoryName(link);
            byte[] was = File.Exists(link) ? File.ReadAllBytes(link) : null;
            bool folderWasThere = Directory.Exists(folder);
            _undo.Add(() =>
            {
                if (was != null) { _m.Write(link, was); return; }
                _m.Delete(link);
                if (!folderWasThere) _m.RemoveIfEmpty(folder);
            });
            _m.CreateShortcut(link, exe, Words.AppName);
        }

        private void WriteEntry(string dir, string exe, long bytes)
        {
            string key = _m.Places.UninstallKey;
            KeptValue[] was = _m.KeepEntry();
            _undo.Add(() => _m.PutEntryBack(was));
            Text(key, "DisplayName", Entry.DisplayName);
            Text(key, "DisplayVersion", FileVersionInfo.GetVersionInfo(exe).FileVersion ?? "");
            Text(key, "Publisher", Entry.Publisher);
            Text(key, "DisplayIcon", Entry.DisplayIcon(dir));
            Text(key, "InstallLocation", dir);
            Text(key, "InstallDate", Entry.InstallDate(DateTime.Now));
            Text(key, "UninstallString", Entry.UninstallString(dir));
            Text(key, "QuietUninstallString", Entry.QuietUninstallString(dir));
            Number(key, "NoModify", 1);
            Number(key, "NoRepair", 1);
            Number(key, "EstimatedSize", Entry.EstimatedSizeKb(bytes));
            _m.Write(key, "Files", FileList.Payload, RegistryValueKind.MultiString);
            Number(key, "TerminalLook", _plan.HadTerminalLook ? 1 : 0);
            Number(key, "TopLeafBySetup", _plan.HadTopLeafBySetup ? 1 : 0);
        }

        private void Text(string key, string name, string value) { _m.Write(key, name, value, RegistryValueKind.String); }
        private void Number(string key, string name, int value) { _m.Write(key, name, value, RegistryValueKind.DWord); }

        /// <summary>The value has the name and the form of the app's own switch "Launch at Windows sign-in" (src\Core\Startup.cs).</summary>
        private void SetRunValue(string exe)
        {
            Change change = _plan.RunValue;
            if (change == Change.Keep) return;
            string run = _m.Places.RunKey, approved = _m.Places.StartupApprovedKey;
            KeptValue runWas = _m.Keep(run, Entry.RunName), approvedWas = _m.Keep(approved, Entry.RunName);
            _undo.Add(() => { _m.PutBack(run, runWas); _m.PutBack(approved, approvedWas); });
            if (change == Change.Remove) { _m.DeleteValue(run, Entry.RunName); return; }
            At(Step.Autostart);
            _m.Write(run, Entry.RunName, Entry.RunCommand(exe), RegistryValueKind.String);
            _m.DeleteValue(approved, Entry.RunName);   // Task Manager keeps "disabled" there: a fresh "on" must really be on
        }

        /// <summary>The "JSON fragment" of Windows Terminal: one file of our own. The Terminal's settings file is never opened.</summary>
        private void TerminalColours(InstallOutcome outcome)
        {
            Change change = _plan.TerminalFile;
            if (change == Change.Keep) return;
            string file = _m.Places.FragmentFile, folder = _m.Places.FragmentDir;
            try
            {
                if (change == Change.Write)
                {
                    At(Step.Terminal);
                    _m.CreateDirectory(folder);
                    _m.Write(file, new UTF8Encoding(false).GetBytes(TerminalFragment.Text()));
                }
                else
                {
                    _m.Delete(file);
                    _m.RemoveIfEmpty(folder);
                }
                Number(_m.Places.UninstallKey, "TerminalLook", change == Change.Write ? 1 : 0);
            }
            catch (Exception ex)
            {
                _m.Log.Error("Windows Terminal colours", ex);
                outcome.TerminalFailed = change == Change.Write;
            }
        }

        /// <summary>TopLeaf's own setup does the work; here it is only unpacked, run and cleared away. An installed TopLeaf is never touched.</summary>
        private void TopLeaf(InstallOutcome outcome)
        {
            if (!_plan.TopLeaf) return;
            At(Step.TopLeaf);
            string folder = Path.Combine(_m.Places.Temp, "ForestFocus-setup-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string file = Path.Combine(folder, "TopLeaf-Setup.exe");
            bool added = false;
            try
            {
                _m.CreateDirectory(folder);
                using (Stream content = Embedded.Open(FileList.CarriedTopLeaf)) _m.Write(file, content);
                added = _m.RunTopLeafSetup(file, Entry.TopLeafSetupArguments(_plan.Autostart)) && _m.KeyExists(_m.Places.TopLeafKey);
                if (added)
                {
                    Number(_m.Places.UninstallKey, "TopLeafBySetup", 1);
                    string home = _m.Read(_m.Places.TopLeafKey, "InstallLocation") as string;
                    if (_plan.Launch && Paths.IsFull(home)) _m.StartProgram(Path.Combine(home, "TopLeaf.exe"));
                }
            }
            catch (Exception ex) { _m.Log.Error("TopLeaf", ex); }
            _m.TryDelete(file);
            _m.RemoveIfEmpty(folder);
            outcome.TopLeafFailed = !added;
        }
    }
}
#endif
