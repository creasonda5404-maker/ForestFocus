using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>What the shelf knows about one path right now (looked at off the UI thread).</summary>
    internal sealed class ShelfFacts
    {
        public bool Exists, Folder;
        public long Size = -1;
        public ImageSource Icon;
    }

    /// <summary>
    /// The shelf behind the views: the list (kept in shelf.json), what each path is right now, and the three things
    /// that reach outside the island: Open, Show in folder and a drag out. Those act only on the owner's click; in a
    /// test run they only write a line ("shelf dry open ..."). Nothing on disk is ever copied, moved or deleted here,
    /// and nothing is looked at on the UI thread: a network path that does not answer can never hang the island.
    /// </summary>
    internal sealed class ShelfService
    {
        /// <summary>Test runs: what Open, Show in folder and a drag out would have done (lands in snapshots.txt).</summary>
        public static readonly List<string> DryLog = new List<string>();
        private static ShelfService _one;

        /// <summary>The one shelf of this app (every island shows the same).</summary>
        public static ShelfService Of(Controller c)
        {
            if (_one == null) _one = new ShelfService(c);
            return _one;
        }

        private readonly Controller _c;
        private readonly Dispatcher _ui;
        private readonly string _file;
        private readonly string _testHome;   // test runs: the only folder whose files are ever looked at
        private readonly Dictionary<string, ShelfFacts> _facts = new Dictionary<string, ShelfFacts>(StringComparer.OrdinalIgnoreCase);
        private int _looking;
        private DateTime _lookedUtc = DateTime.MinValue;

        public readonly ShelfList List;
        public event Action Changed;
        public int Version { get; private set; }

        private ShelfService(Controller c)
        {
            _c = c;
            _ui = Dispatcher.CurrentDispatcher;
            _file = Path.Combine(c.DataDir, ShelfList.FileName);
            if (Test) _testHome = Path.GetFullPath(c.DataDir).TrimEnd('\\') + "\\";
            List = Load(_file);
            int n;
            if (int.TryParse(TestArgs.Get("shelf-demo"), out n))
            {
                List.Clear();
                List.Add(DemoPaths(n), DateTime.UtcNow);
                Save();
            }
        }

        private bool Test { get { return TestArgs.Active || _c.Offscreen; } }

        // ------------------------------------------------------------ the list

        /// <summary>Puts dropped paths on the shelf. Returns how many of them are on it now (the newest are on top).</summary>
        public int Add(IList<string> paths)
        {
            int n = List.Add(paths, DateTime.UtcNow);
            if (n > 0) { Save(); Bump(); }
            return n;
        }

        /// <summary>Takes one item off the shelf. The file itself stays where it is.</summary>
        public void Remove(string path)
        {
            if (List.Remove(path)) { Save(); Bump(); }
        }

        /// <summary>Takes everything off the shelf. The files themselves stay where they are.</summary>
        public void Clear()
        {
            if (List.Count == 0) return;
            List.Clear();
            Save();
            Bump();
        }

        private void Bump()
        {
            Version++;
            Action h = Changed;
            if (h != null) h();
        }

        private static ShelfList Load(string file)
        {
            try
            {
                if (!File.Exists(file)) return new ShelfList();
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    // never more than the limit is read, whatever size the file says it has
                    var buf = new byte[ShelfList.MaxFileBytes + 1];
                    int got = 0, n;
                    while (got < buf.Length && (n = fs.Read(buf, got, buf.Length - got)) > 0) got += n;
                    if (got > ShelfList.MaxFileBytes) return new ShelfList();
                    return ShelfList.FromJson(new UTF8Encoding(false).GetString(buf, 0, got));
                }
            }
            catch (Exception) { return new ShelfList(); }
        }

        private void Save()
        {
            try
            {
                string tmp = _file + ".tmp";
                File.WriteAllText(tmp, List.ToJson(), new UTF8Encoding(false));
                if (File.Exists(_file)) File.Replace(tmp, _file, null);
                else File.Move(tmp, _file);
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------ what each path is

        /// <summary>What is known of a path (null = not looked at yet).</summary>
        public ShelfFacts FactsOf(string path)
        {
            ShelfFacts f;
            return path != null && _facts.TryGetValue(path, out f) ? f : null;
        }

        /// <summary>
        /// Looks at every item again when one was never looked at, or the last look is older than this. Asked only
        /// while the shelf is on screen: nothing is looked at while it is closed.
        /// </summary>
        public void LookIfOld(double seconds)
        {
            if (_looking > 0 || List.Count == 0) return;
            bool missing = false;
            foreach (ShelfItem it in List.Items) if (!_facts.ContainsKey(it.Path)) missing = true;
            if (!missing && (DateTime.UtcNow - _lookedUtc).TotalSeconds < seconds) return;
            var paths = new List<string>();
            foreach (ShelfItem it in List.Items) paths.Add(it.Path);
            Look(paths, null);
        }

        /// <summary>Looks at these paths on a thread of its own; <paramref name="done"/> gets what was found, on the UI thread.</summary>
        public void Look(List<string> paths, Action<List<ShelfFacts>> done)
        {
            if (paths == null || paths.Count == 0) { if (done != null) done(new List<ShelfFacts>()); return; }
            var old = new Dictionary<string, ShelfFacts>(StringComparer.OrdinalIgnoreCase);
            foreach (string p in paths) { ShelfFacts f; if (_facts.TryGetValue(p, out f)) old[p] = f; }
            bool test = Test;
            string home = _testHome;
            _looking++;
            var t = new Thread(() =>
            {
                var found = new List<ShelfFacts>();
                try
                {
                    foreach (string p in paths)
                    {
                        ShelfFacts was;
                        old.TryGetValue(p, out was);
                        found.Add(Read(p, was, test, home));
                    }
                }
                catch (Exception) { }
                while (found.Count < paths.Count) found.Add(new ShelfFacts());
                // the icons made here gave this short thread a dispatcher of its own: end it with the thread
                try { Dispatcher d = Dispatcher.FromThread(Thread.CurrentThread); if (d != null) d.InvokeShutdown(); }
                catch (Exception) { }
                _ui.BeginInvoke(new Action(() =>
                {
                    _looking--;
                    _lookedUtc = DateTime.UtcNow;
                    bool news = false;
                    for (int i = 0; i < paths.Count; i++)
                    {
                        ShelfFacts was;
                        ShelfFacts now = found[i];
                        if (!_facts.TryGetValue(paths[i], out was) || was.Exists != now.Exists || was.Folder != now.Folder || was.Size != now.Size || !ReferenceEquals(was.Icon, now.Icon)) news = true;
                        _facts[paths[i]] = now;
                    }
                    if (news) Bump();
                    if (done != null) done(found);
                }));
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Shelf look" };
            t.SetApartmentState(ApartmentState.STA); // the shell's icon code wants a single-threaded apartment
            t.Start();
        }

        private static ShelfFacts Read(string p, ShelfFacts was, bool test, string home)
        {
            var f = new ShelfFacts();
            // a test run looks only at files inside its own data folder, never at the owner's
            bool mayLook = !test || (home != null && p.StartsWith(home, StringComparison.OrdinalIgnoreCase));
            bool away = false;
            if (mayLook)
            {
                try
                {
                    if (Directory.Exists(p)) { f.Exists = true; f.Folder = true; }
                    else
                    {
                        var fi = new FileInfo(p);
                        if (fi.Exists) { f.Exists = true; f.Size = fi.Length; away = ((int)fi.Attributes & NotOnDisk) != 0; }
                    }
                }
                catch (Exception) { }
            }
            bool same = was != null && was.Icon != null && was.Exists == f.Exists && was.Folder == f.Folder;
            // the file's own icon for a local file; the icon of its kind (by name only, the file is not touched) for a
            // network path, a missing file, a file whose content is only in the cloud (reading its icon would download
            // it) and everything in a test run
            f.Icon = same ? was.Icon : ShellIcon.Small(p, f.Folder, test || !f.Exists || away || IsNetwork(p));
            return f;
        }

        // FILE_ATTRIBUTE_OFFLINE, _RECALL_ON_OPEN, _RECALL_ON_DATA_ACCESS: the content is not on this disk (cloud files)
        private const int NotOnDisk = 0x1000 | 0x40000 | 0x400000;

        private static bool IsNetwork(string p)
        {
            if (p.StartsWith("\\\\", StringComparison.Ordinal)) return true;
            try { return new DriveInfo(p.Substring(0, 1)).DriveType == DriveType.Network; }
            catch (Exception) { return true; }
        }

        // ------------------------------------------------------------ the owner's clicks

        /// <summary>Opens the item with its own program (the owner clicked Open). A test run only writes it down.</summary>
        public void Open(string path) { Act(path, false); }

        /// <summary>Opens the item's folder with the item selected (the owner clicked Show in folder).</summary>
        public void ShowInFolder(string path) { Act(path, true); }

        private void Act(string path, bool inFolder)
        {
            if (!ShelfList.IsSafePath(path) || !List.Contains(path)) return;
            if (Test) { Dry("shelf dry " + (inFolder ? "show " : "open ") + Logged(path)); return; }
            var t = new Thread(() =>
            {
                bool there = false;
                try { there = Directory.Exists(path) || File.Exists(path); } catch (Exception) { }
                if (there)
                {
                    try
                    {
                        if (inFolder) Reveal(path);
                        else
                        {
                            var psi = new ProcessStartInfo(path) { UseShellExecute = true };
                            string dir = Path.GetDirectoryName(path);
                            if (!string.IsNullOrEmpty(dir)) psi.WorkingDirectory = dir;
                            using (Process.Start(psi)) { }
                        }
                    }
                    catch (Exception) { }
                }
                // what it found is shown at once (a file that is gone now says "Not found")
                _ui.BeginInvoke(new Action(() => Look(new List<string> { path }, null)));
            }) { IsBackground = true, Name = "Shelf open" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        /// <summary>
        /// A row dragged out of the island: a normal file drag with the real path. Copy or link only, never move: a
        /// drag onto a folder of the same drive cannot take the file away from its place.
        /// </summary>
        public void DragOut(DependencyObject from, string path)
        {
            ShelfFacts f = FactsOf(path);
            if (!ShelfList.IsSafePath(path) || !List.Contains(path) || f == null || !f.Exists) return;
            if (Test || from == null) { Dry("shelf dry drag " + Logged(path)); return; }
            try { DragDrop.DoDragDrop(from, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy | DragDropEffects.Link); }
            catch (Exception) { }
        }

        /// <summary>Test runs: a path inside the run's own data folder is logged from the word "data" on, so no log names a user folder.</summary>
        private string Logged(string path)
        {
            return _testHome != null && path.StartsWith(_testHome, StringComparison.OrdinalIgnoreCase) ? "<data>\\" + path.Substring(_testHome.Length) : path;
        }

        public static void Dry(string line)
        {
            lock (DryLog) { if (DryLog.Count < 200) DryLog.Add(line); }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr ILCreateFromPathW(string path);
        [DllImport("shell32.dll")] private static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr items, uint flags);
        [DllImport("shell32.dll")] private static extern void ILFree(IntPtr pidl);

        /// <summary>The folder of the item, opened in Explorer with the item selected (no command line is built).</summary>
        private static void Reveal(string path)
        {
            IntPtr pidl = ILCreateFromPathW(path);
            if (pidl == IntPtr.Zero) return;
            try { SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0); }
            finally { ILFree(pidl); }
        }

        // ------------------------------------------------------------ test runs: sample files of the run's own

        private static readonly string[] DemoItems =
        {
            "Lecture 12 - Heat and energy.pdf|2516582", "Group project\\", "Lab report draft.docx|88064", "Old timetable.xlsx|gone",
            "Final essay - How the printing press changed the way people learn (second draft).docx|41984", "Screenshots\\",
            "Formula sheet.png|524288", "Study playlist.m3u|1024", "Flashcards chapter 4.txt|3100", "Past exams\\",
        };

        /// <summary>
        /// Test runs: the first <paramref name="count"/> sample items, made as real files and folders inside the run's
        /// own data folder (one of them on purpose never made: it shows as "Not found"). Never anything else.
        /// </summary>
        public List<string> DemoPaths(int count)
        {
            var all = new List<string>(DemoItems);
            for (int i = 1; all.Count < ShelfList.Max; i++) all.Add("Week " + i + " notes.txt|" + (900 + 431 * i));
            var paths = new List<string>();
            for (int i = 0; i < Math.Min(Math.Max(count, 0), all.Count); i++) paths.Add(Demo(all[i]));
            paths.RemoveAll(p => p == null);
            return paths;
        }

        /// <summary>Test runs: a drop of sample files and folders (made inside the run's own data folder).</summary>
        public List<string> DemoDrop(int files, int folders)
        {
            var paths = new List<string>();
            foreach (string d in DemoItems)
            {
                bool folder = d.EndsWith("\\", StringComparison.Ordinal);
                if (d.EndsWith("|gone", StringComparison.Ordinal)) continue;
                if (folder && folders > 0) { folders--; paths.Add(Demo(d)); }
                else if (!folder && files > 0) { files--; paths.Add(Demo(d)); }
            }
            paths.RemoveAll(p => p == null);
            return paths;
        }

        private string Demo(string spec)
        {
            if (!Test || _testHome == null) return null;
            try
            {
                string dir = Path.Combine(_testHome, "shelf-demo");
                Directory.CreateDirectory(dir);
                if (spec.EndsWith("\\", StringComparison.Ordinal))
                {
                    string folder = Path.Combine(dir, spec.TrimEnd('\\'));
                    Directory.CreateDirectory(folder);
                    return folder;
                }
                string[] p = spec.Split('|');
                string file = Path.Combine(dir, p[0]);
                long size;
                if (p.Length > 1 && long.TryParse(p[1], out size) && !File.Exists(file))
                    using (var fs = new FileStream(file, FileMode.CreateNew, FileAccess.Write)) fs.SetLength(size);
                return file;
            }
            catch (Exception) { return null; }
        }
    }

    /// <summary>The small icon Windows shows for a file or folder, as a frozen picture (made on any thread).</summary>
    internal static class ShellIcon
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyIcon(IntPtr icon);

        private const uint SHGFI_ICON = 0x100, SHGFI_SMALLICON = 0x1, SHGFI_USEFILEATTRIBUTES = 0x10;
        private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10, FILE_ATTRIBUTE_NORMAL = 0x80;

        /// <summary><paramref name="byNameOnly"/>: the icon of the item's kind, from its name alone (the file is not touched).</summary>
        public static ImageSource Small(string path, bool folder, bool byNameOnly)
        {
            var info = new SHFILEINFO();
            uint flags = SHGFI_ICON | SHGFI_SMALLICON | (byNameOnly ? SHGFI_USEFILEATTRIBUTES : 0);
            IntPtr ok;
            try { ok = SHGetFileInfo(path, folder ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL, ref info, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), flags); }
            catch (Exception) { return null; }
            if (ok == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
            try
            {
                BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                var bgra = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                int w = bgra.PixelWidth, h = bgra.PixelHeight;
                if (w <= 0 || h <= 0 || w > 256 || h > 256) return null;
                var px = new byte[w * h * 4];
                bgra.CopyPixels(px, w * 4, 0);
                BitmapSource copy = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
                copy.Freeze();
                return copy;
            }
            catch (Exception) { return null; }
            finally { DestroyIcon(info.hIcon); }
        }
    }
}
