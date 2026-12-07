using System;
using System.Collections.Generic;
using System.Globalization;

namespace ForestFocus.Core
{
    /// <summary>One thing on the shelf: where it is (a path, never a copy) and when it was put there.</summary>
    public sealed class ShelfItem
    {
        public string Path = "";
        public DateTime AddedUtc;
    }

    /// <summary>
    /// The shelf: files and folders parked for a moment, newest first, at most 30. It keeps paths only: nothing on
    /// disk is copied, moved or deleted because of it. Every path is data: it is checked before it is kept, and one
    /// that is not a plain file or folder path (a device, a web address, a stream, a wildcard) is never taken.
    /// </summary>
    public sealed class ShelfList
    {
        public const int Max = 30;
        public const int MaxPathLength = 2048;
        public const int MaxFileBytes = 256 * 1024;   // shelf.json is never read past this size
        public const string FileName = "shelf.json";

        private static readonly string[] Reserved = { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
            "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
            "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³" };

        private readonly List<ShelfItem> _items = new List<ShelfItem>();

        /// <summary>Newest first.</summary>
        public IList<ShelfItem> Items { get { return _items.AsReadOnly(); } }
        public int Count { get { return _items.Count; } }

        /// <summary>
        /// Puts paths on the shelf; the first of them ends on top. One that is there already moves to the top instead
        /// of showing twice, one that is not a plain path is skipped, and past 30 the oldest fall off. Returns how many
        /// of the given paths are on the shelf afterwards.
        /// </summary>
        public int Add(IEnumerable<string> paths, DateTime utc)
        {
            var take = new List<string>();
            if (paths != null)
                foreach (string p in paths)
                {
                    string n = Clean(p);
                    if (n != null && !take.Exists(x => Same(x, n))) take.Add(n);
                }
            if (take.Count > Max) take.RemoveRange(Max, take.Count - Max);
            for (int i = take.Count - 1; i >= 0; i--)
            {
                string p = take[i];
                _items.RemoveAll(x => Same(x.Path, p));
                _items.Insert(0, new ShelfItem { Path = p, AddedUtc = utc });
            }
            if (_items.Count > Max) _items.RemoveRange(Max, _items.Count - Max);
            return take.Count;
        }

        /// <summary>Takes one item off the shelf (the file itself stays where it is). False = it was not there.</summary>
        public bool Remove(string path)
        {
            string n = Clean(path);
            return n != null && _items.RemoveAll(x => Same(x.Path, n)) > 0;
        }

        /// <summary>Takes everything off the shelf (the files themselves stay where they are).</summary>
        public void Clear() { _items.Clear(); }

        public bool Contains(string path)
        {
            string n = Clean(path);
            return n != null && _items.Exists(x => Same(x.Path, n));
        }

        /// <summary>Windows paths: the same file whatever the letter case, with or without a closing backslash.</summary>
        public static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        /// <summary>The path as the shelf keeps it (no closing backslash except on a drive), or null when it is not safe.</summary>
        public static string Clean(string path)
        {
            if (!IsSafePath(path)) return null;
            string p = path;
            while (p.EndsWith("\\", StringComparison.Ordinal) && !(p.Length == 3 && p[1] == ':')) p = p.Substring(0, p.Length - 1);
            return IsSafePath(p) ? p : null;
        }

        /// <summary>
        /// A full local or network path to a file or a folder ("C:\Users\me\a.pdf", "\\server\share\b.docx"), and
        /// nothing else: no relative path, web address, device ("\\.\", "\\?\", "NUL"), stream ("a.txt:x"), wildcard,
        /// quote or control sign, no "." or ".." step, at most 2048 signs.
        /// </summary>
        public static bool IsSafePath(string p)
        {
            if (string.IsNullOrEmpty(p) || p.Length > MaxPathLength) return false;
            if (char.IsWhiteSpace(p[0]) || char.IsWhiteSpace(p[p.Length - 1])) return false;
            foreach (char c in p)
                if (c < 0x20 || c == 0x7F || c == '"' || c == '<' || c == '>' || c == '|' || c == '*' || c == '?' || c == '/') return false;
            bool drive = p.Length >= 3 && ((p[0] >= 'A' && p[0] <= 'Z') || (p[0] >= 'a' && p[0] <= 'z')) && p[1] == ':' && p[2] == '\\';
            bool unc = !drive && p.Length >= 5 && p[0] == '\\' && p[1] == '\\' && p[2] != '\\' && p[2] != '.';
            if (!drive && !unc) return false;
            if (p.IndexOf(':', drive ? 2 : 0) >= 0) return false;
            string rest = drive ? p.Substring(3) : p.Substring(2);
            if (rest.EndsWith("\\", StringComparison.Ordinal)) rest = rest.Substring(0, rest.Length - 1);
            if (rest.Length == 0) return drive; // "C:\" is a drive; "\\" alone is nothing
            string[] parts = rest.Split('\\');
            if (unc && parts.Length < 2) return false; // \\server\share at the least
            foreach (string part in parts)
            {
                if (part.Length == 0 || part == "." || part == "..") return false;
                string stem = part;
                int dot = stem.IndexOf('.');
                if (dot >= 0) stem = stem.Substring(0, dot);
                foreach (string r in Reserved) if (string.Equals(stem.TrimEnd(' '), r, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        /// <summary>The name shown for a path: the file's or folder's own name ("C:" for a whole drive).</summary>
        public static string NameOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string p = path.TrimEnd('\\');
            int cut = p.LastIndexOf('\\');
            string name = cut >= 0 ? p.Substring(cut + 1) : p;
            return name.Length > 0 ? name : path;
        }

        // ------------------------------------------------------------ shelf.json

        public string ToJson()
        {
            var list = new List<object>();
            foreach (ShelfItem it in _items)
                list.Add(new Dictionary<string, object> { { "path", it.Path }, { "added", it.AddedUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) } });
            return Json.Write(new Dictionary<string, object> { { "items", list } });
        }

        /// <summary>
        /// Reads shelf.json. Anyone with the owner's rights can edit that file, so it is read as untrusted: too big =
        /// nothing, broken = nothing, and of its entries only the plain file and folder paths are kept (30 at most).
        /// </summary>
        public static ShelfList FromJson(string json)
        {
            var shelf = new ShelfList();
            if (string.IsNullOrEmpty(json) || json.Length > MaxFileBytes) return shelf;
            object root = Json.Parse(json);
            if (root == null) return shelf;
            foreach (object o in Json.List(root, "items"))
            {
                if (shelf._items.Count >= Max) break;
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                object raw;
                string path = d.TryGetValue("path", out raw) ? raw as string : null;
                string n = Clean(path);
                if (n == null || shelf._items.Exists(x => Same(x.Path, n))) continue;
                DateTime added;
                string at = Json.Str(d, "added");
                if (at == null || !DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out added)) added = DateTime.MinValue;
                shelf._items.Add(new ShelfItem { Path = n, AddedUtc = added });
            }
            return shelf;
        }
    }

    /// <summary>The shelf's words: sizes, a row's second line, the card after a drop.</summary>
    public static class ShelfWords
    {
        public const string Folder = "Folder";
        public const string NotFound = "Not found";

        /// <summary>"512 bytes", "86 KB", "2.4 MB" (from 1000 KB up, the PC part's own sizes).</summary>
        public static string Size(long bytes)
        {
            if (bytes < 0) return "";
            if (bytes < 1024) return bytes == 1 ? "1 byte" : bytes.ToString(CultureInfo.InvariantCulture) + " bytes";
            double kb = Math.Ceiling(bytes / 1024.0);
            if (kb < 1000) return kb.ToString("0", CultureInfo.InvariantCulture) + " KB";
            return SizeText.Of(bytes);
        }

        /// <summary>A row's second line: the size, "Folder", "Not found", or nothing while it is still being looked at.</summary>
        public static string Detail(bool known, bool exists, bool folder, long size)
        {
            if (!known) return "";
            if (!exists) return NotFound;
            return folder ? Folder : Size(size);
        }

        /// <summary>"1 file on the shelf", "3 files on the shelf", "2 folders and a file on the shelf".</summary>
        public static string DropTitle(int files, int folders)
        {
            files = Math.Max(0, files);
            folders = Math.Max(0, folders);
            string what;
            if (files + folders == 0) what = "Nothing";
            else if (folders == 0) what = Count(files, "file");
            else if (files == 0) what = Count(folders, "folder");
            else what = Some(folders, "folder") + " and " + Some(files, "file");
            what = char.ToUpperInvariant(what[0]) + what.Substring(1);
            return what + " on the shelf";
        }

        /// <summary>The card's second line: where the shelf is, or that it took only the newest 30.</summary>
        public static string DropLine(int taken, int dropped)
        {
            return dropped > taken && taken >= ShelfList.Max ? "The shelf holds " + ShelfList.Max + " at most" : "In Tools > Clipboard";
        }

        private static string Count(int n, string word) { return n.ToString(CultureInfo.InvariantCulture) + " " + word + (n == 1 ? "" : "s"); }

        private static string Some(int n, string word) { return n == 1 ? "a " + word : Count(n, word); }
    }
}
