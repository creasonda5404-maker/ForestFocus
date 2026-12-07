#if UNINSTALLER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

// What "Forest Focus Uninstall.exe" does, and "Uninstall Forest Focus.exe" in the install folder, which is the
// same program (SETUP brief, section 5).
namespace ForestFocus.Setup
{
    internal sealed class RemoveFlow : IFlow
    {
        private readonly Machine _m;
        private readonly Options _o;
        private RemovePlan _plan;
        private bool _looked;
        private Row _data, _topLeaf;
        private Row[] _rows = new Row[0];
        private int _exit = ExitCodes.Cancelled;

        public RemoveFlow(Machine m, Options o) { _m = m; _o = o; }

        public string Title { get { return Words.UninstallTitle; } }
        public Row[] Rows { get { return _rows; } }
        public Page Working { get { return Words.RemoveWorking(); } }
        public int ExitCode { get { return _exit; } }

        /// <summary>Finds the install: the folder of the Installed apps entry, or the one /dir names.</summary>
        private RemovePlan Plan()
        {
            if (_looked) return _plan;
            // Only "Uninstall Forest Focus.exe", the file Setup puts next to the app, takes its own folder for the
            // install when there is no entry. The file that is passed around never does: it may lie anywhere.
            bool placedBySetup = string.Equals(Path.GetFileName(Program.Self), FileList.Uninstaller, StringComparison.OrdinalIgnoreCase);
            _plan = Planner.Remove(_o, _m.Look(false), placedBySetup ? Path.GetDirectoryName(Program.Self) : null,
                dir => _m.Places.Allows(dir) && File.Exists(Path.Combine(dir, FileList.AppExe)));
            if (_plan != null) _m.Check(_plan.Dir);
            _looked = true;
            return _plan;
        }

        /// <summary>
        /// A program cannot delete the folder it runs from. When this one lies in the folder that is to go, it
        /// copies itself into the temporary folder, starts that copy with everything it was asked, and ends. True
        /// when the copy has taken over. (When the copy cannot be made or started, the work is done from here and
        /// only this file and its folder stay behind.)
        /// </summary>
        public bool HandOver()
        {
            try
            {
                RemovePlan plan = Plan();
                if (plan == null || !Paths.IsInside(plan.Dir, Program.Self)) return false;
                string copy = Path.Combine(_m.Places.Temp, TempCopy.FileName(Guid.NewGuid().ToString("N").Substring(0, 8)));
                _m.CreateDirectory(_m.Places.Temp);
                using (var me = new FileStream(Program.Self, FileMode.Open, FileAccess.Read, FileShare.Read)) _m.Write(copy, me);
                if (_m.StartCopy(copy, CommandLine.ForStage2(_o, plan.Dir)))
                {
                    _m.Log.Line("A copy in the temporary folder goes on from here");
                    return true;
                }
                _m.TryDelete(copy);
            }
            catch (Exception ex) { _m.Log.Error("The copy in the temporary folder could not be made", ex); }
            return false;
        }

        public Page First()
        {
            try
            {
                if (Plan() == null) return Stop(Words.NotInstalled(), ExitCodes.Done);
            }
            catch (Exception ex) { return Stop(Failed(ex, true), ExitCodes.Failed); }

            var rows = new List<Row>();
            rows.Add(_data = new Row(Words.DeleteDataTitle, Words.DeleteDataLine, _plan.DeleteData));
            if (_plan.TopLeafOffered) rows.Add(_topLeaf = new Row(Words.RemoveTopLeafTitle, Words.RemoveTopLeafLine, _plan.RemoveTopLeaf));
            _rows = rows.ToArray();
            _m.Log.Line("Remove from " + _plan.Dir);
            return Words.RemoveForm();
        }

        public Page Run(Action<Step, double> progress)
        {
            _plan.DeleteData = _data.On;
            if (_topLeaf != null) _plan.RemoveTopLeaf = _topLeaf.On;

            var remover = new Remover(_m, _plan, progress);
            Page page;
            try
            {
                RemoveOutcome outcome = remover.Run();
                page = Words.RemoveDone(outcome);
                _exit = outcome.DataLeft > 0 ? ExitCodes.Failed : ExitCodes.Done;
            }
            catch (Exception ex)
            {
                page = Failed(ex, remover.NothingChanged);
                _exit = ExitCodes.Failed;
            }
            _m.Log.Line(Words.OneLine(page));
            return page;
        }

        private Page Stop(Page page, int exit)
        {
            _exit = exit;
            _m.Log.Line(Words.OneLine(page));
            return page;
        }

        /// <summary>The window gets a sentence for a person; the technical text goes to the log only.</summary>
        private Page Failed(Exception ex, bool nothingChanged)
        {
            _m.Log.Error("Error", ex);
            var known = ex as SetupException;
            return Words.RemoveFailed(known != null ? known.Message : Words.Reason(Problem.Unexpected, null), nothingChanged);
        }

        /// <summary>The pages of the window, for /snapshot: nothing here looks at the PC.</summary>
        public static Scene[] Scenes()
        {
            Page question = Words.RemoveForm();
            Func<bool, Row> data = on => new Row(Words.DeleteDataTitle, Words.DeleteDataLine, on);
            Func<bool, Row> topLeaf = on => new Row(Words.RemoveTopLeafTitle, Words.RemoveTopLeafLine, on);
            Step[] steps = Steps.ForRemove(true, new RemovePlan { DeleteData = true });
            const string Plain = "uninstall-01-question", WithTopLeaf = "uninstall-02-question-topleaf";
            return new[]
            {
                new Scene { Name = Plain, Page = question, Rows = new[] { data(false) } },
                new Scene { Name = WithTopLeaf, Page = question, Rows = new[] { data(false), topLeaf(true) } },
                new Scene { Name = "uninstall-03-working", Page = Words.RemoveWorking(), Progress = Steps.Fraction(steps, Step.Removing), Status = Words.Status(Step.Removing), FrameOf = Plain },
                new Scene { Name = "uninstall-04-done-data-kept", Page = Words.RemoveDone(new RemoveOutcome()), FrameOf = Plain },
                new Scene { Name = "uninstall-05-done-data-deleted", Page = Words.RemoveDone(new RemoveOutcome { DataDeleted = true }), FrameOf = Plain },
                new Scene { Name = "uninstall-06-not-installed", Page = Words.NotInstalled() },
                new Scene { Name = "uninstall-07-failed", Page = Words.RemoveFailed(Words.Reason(Problem.FileInUse, "ForestFocus.exe"), true), FrameOf = Plain },
                new Scene { Name = "uninstall-08-done-data-left", Page = Words.RemoveDone(new RemoveOutcome { DataLeft = 3 }), FrameOf = Plain },
                new Scene { Name = "uninstall-09-done-topleaf-not-removed", Page = Words.RemoveDone(new RemoveOutcome { DataDeleted = true, TopLeafFailed = true }), FrameOf = WithTopLeaf },
                new Scene { Name = "uninstall-10-switches-on", Page = question, Rows = new[] { data(true), topLeaf(false) } },
                new Scene { Name = "uninstall-11-focus-on-button", Page = question, Rows = new[] { data(false), topLeaf(true) }, Focus = question.Main },
                new Scene { Name = "uninstall-12-focus-on-switch", Page = question, Rows = new[] { data(false), topLeaf(true) }, Focus = Words.DeleteDataTitle },
            };
        }
    }

    /// <summary>
    /// The removal itself. Only what belongs to this install goes: its files by their list, one by one; the
    /// start-with-Windows value and the Start menu shortcut only when they point into this folder; the Installed
    /// apps entry last, so that a removal that was interrupted can simply be run again.
    /// </summary>
    internal sealed class Remover
    {
        private const int PatienceMs = 5000;   // how long a file that is still in use is waited for

        private readonly Machine _m;
        private readonly RemovePlan _plan;
        private readonly Action<Step, double> _progress;
        private Step[] _steps = new Step[0];

        public Remover(Machine m, RemovePlan plan, Action<Step, double> progress)
        {
            _m = m; _plan = plan; _progress = progress;
            NothingChanged = true;
        }

        /// <summary>After a failure: is everything still there? (A Forest Focus that was running has been closed either way.)</summary>
        public bool NothingChanged { get; private set; }

        public RemoveOutcome Run()
        {
            string dir = _plan.Dir;
            _m.Check(dir);
            string exe = Path.Combine(dir, FileList.AppExe);
            var outcome = new RemoveOutcome();
            Directory.SetCurrentDirectory(Environment.SystemDirectory);   // a folder that is somebody's working folder cannot be removed

            bool runs = AppCloser.IsRunning(_m.Places, exe), ranFromHere;
            _steps = Steps.ForRemove(runs, _plan);
            if (runs)
            {
                At(Step.Closing);
                AppCloser.Close(_m, exe, out ranFromHere);
            }

            At(Step.Removing);
            MakeSureNothingIsInUse(dir);
            NothingChanged = false;
            RemoveRunValue(dir);
            RemoveShortcut(dir);
            RemoveTerminalColours();
            RemoveFiles(dir);
            if (_plan.EntryIsOurs) _m.DeleteEntry();

            if (_plan.RemoveTopLeaf)
            {
                At(Step.RemovingTopLeaf);
                outcome.TopLeafFailed = !RemoveTopLeaf();
            }
            if (_plan.DeleteData)
            {
                At(Step.DeletingData);
                outcome.DataLeft = DataFolder.Delete(_m);
                outcome.DataDeleted = outcome.DataLeft == 0;
            }
            return outcome;
        }

        private void At(Step step)
        {
            _m.Log.Line(Words.Status(step));
            if (_progress != null) _progress(step, Steps.Fraction(_steps, step));
        }

        /// <summary>Before anything is taken away: can every file go? A file that another program holds would leave half an app behind.</summary>
        private void MakeSureNothingIsInUse(string dir)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (true)
            {
                string held = FirstFileInUse(dir);
                if (held == null) return;
                if (clock.ElapsedMilliseconds > PatienceMs) throw new SetupException(Problem.FileInUse, held);
                Thread.Sleep(200);
            }
        }

        private string FirstFileInUse(string dir)
        {
            foreach (string name in _plan.Files)
            {
                string path = Path.Combine(dir, name);
                if (Paths.Same(path, Program.Self) || !File.Exists(path)) continue;
                try
                {
                    using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                }
                catch (IOException ex)
                {
                    if (Problems.FromError(ex.HResult) == Problem.FileInUse) return name;
                }
                catch (UnauthorizedAccessException) { }   // write-protected: deleting takes the protection off first
            }
            return null;
        }

        /// <summary>The start-with-Windows value goes only when it starts the app of this folder, and Task Manager's mark for it with it.</summary>
        private void RemoveRunValue(string dir)
        {
            string program = Paths.ProgramOf(_m.Read(_m.Places.RunKey, Entry.RunName) as string);
            if (program == null || !Paths.IsInside(dir, program)) return;
            _m.DeleteValue(_m.Places.RunKey, Entry.RunName);
            _m.DeleteValue(_m.Places.StartupApprovedKey, Entry.RunName);
        }

        private void RemoveShortcut(string dir)
        {
            string link = _m.Places.ShortcutFile;
            if (!File.Exists(link)) return;
            string target = Shortcut.TargetOf(link);
            if (target != null && Paths.IsInside(dir, target)) _m.Delete(link);
        }

        private void RemoveTerminalColours()
        {
            if (!_plan.TerminalLook) return;
            _m.Delete(_m.Places.FragmentFile);
            _m.RemoveIfEmpty(_m.Places.FragmentDir);
        }

        /// <summary>The files of the list, one by one, and what an interrupted Setup may have left next to them. Anything else in the folder stays, and then so does the folder.</summary>
        private void RemoveFiles(string dir)
        {
            foreach (string name in _plan.Files)
            {
                string path = Path.Combine(dir, name);
                if (Paths.Same(path, Program.Self))
                {
                    _m.Log.Line("This program cannot delete itself; it stays in " + dir);
                    continue;
                }
                _m.Delete(path);
                foreach (string temporary in FileList.TempNames(name)) _m.TryDelete(Path.Combine(dir, temporary));
            }
            _m.RemoveIfEmpty(dir);
        }

        /// <summary>TopLeaf removes itself: its own key says how. Its settings stay, like ours, unless the person asked for the data to be deleted.</summary>
        private bool RemoveTopLeaf()
        {
            try
            {
                string file, switches;
                if (!Paths.Split(_m.Read(_m.Places.TopLeafKey, "QuietUninstallString") as string, out file, out switches)) return false;
                return _m.RunTopLeafUninstall(file, Entry.TopLeafUninstallArguments(switches, !_plan.DeleteData));
            }
            catch (Exception ex)
            {
                _m.Log.Error("TopLeaf", ex);
                return false;
            }
        }
    }

    /// <summary>
    /// Deletes the data folder (settings, statistics, notes, lyrics, Spotify's player, the Claude tab's browser
    /// profile) when the user asked for it: that exact folder and nothing else. A junction or a symbolic link in
    /// it, or the folder itself being one, is removed as a link; what lies behind it is never entered.
    /// </summary>
    internal static class DataFolder
    {
        private const int PatienceMs = 5000;   // files that are still in use are tried again for this long

        /// <summary>How many files and folders could not be deleted (0 = the folder is gone).</summary>
        public static int Delete(Machine m)
        {
            string dir = m.Places.DataDir;
            m.Check(dir);
            Stopwatch clock = Stopwatch.StartNew();
            while (true)
            {
                var left = new List<string>();
                Sweep(m, new DirectoryInfo(dir), left);
                if (left.Count == 0 || clock.ElapsedMilliseconds > PatienceMs)
                {
                    for (int i = 0; i < left.Count && i < 20; i++) m.Log.Line("Could not delete " + left[i]);
                    return left.Count;
                }
                Thread.Sleep(300);
            }
        }

        private static void Sweep(Machine m, DirectoryInfo folder, List<string> left)
        {
            try
            {
                folder.Refresh();
                if (!folder.Exists) return;
                int before = left.Count;
                if ((folder.Attributes & FileAttributes.ReparsePoint) == 0)
                {
                    foreach (FileSystemInfo entry in folder.GetFileSystemInfos())
                    {
                        var inner = entry as DirectoryInfo;
                        if (inner != null) Sweep(m, inner, left);
                        else if (!Remove(m, entry)) left.Add(entry.FullName);
                    }
                }
                if (left.Count == before && !Remove(m, folder)) left.Add(folder.FullName);
            }
            catch (IOException) { left.Add(folder.FullName); }
            catch (UnauthorizedAccessException) { left.Add(folder.FullName); }
        }

        /// <summary>Removes one file, one empty folder or one link.</summary>
        private static bool Remove(Machine m, FileSystemInfo entry)
        {
            try
            {
                m.Check(entry.FullName);
                bool link = (entry.Attributes & FileAttributes.ReparsePoint) != 0;
                if (!link && (entry.Attributes & FileAttributes.ReadOnly) != 0) entry.Attributes &= ~FileAttributes.ReadOnly;
                if (entry is DirectoryInfo) Directory.Delete(entry.FullName, false);
                else File.Delete(entry.FullName);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
#endif
