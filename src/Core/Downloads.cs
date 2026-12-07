using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ForestFocus.Core
{
    /// <summary>Where the download and Steam cards get their events from.</summary>
    public enum WatchSource { None, Demo, Real }

    /// <summary>
    /// The one place that decides whether anything real is watched. A test run never watches a real folder and never
    /// reads the registry or a Steam file: it plays the invented events of its own switch, or nothing at all.
    /// </summary>
    public static class DownloadGuard
    {
        public static WatchSource For(bool testRun, bool switchOn, string demo)
        {
            if (!switchOn) return WatchSource.None;
            if (testRun) return demo != null ? WatchSource.Demo : WatchSource.None;
            return WatchSource.Real;
        }
    }

    /// <summary>Names a browser or a program uses while a file is still arriving.</summary>
    public static class DownloadNames
    {
        private static readonly string[] TempEnds = { ".crdownload", ".part", ".partial", ".tmp", ".download", ".opdownload" };

        /// <summary>True for a name that is not (yet) a finished file: a browser's temporary name, a lock file, nothing.</summary>
        public static bool IsTemporary(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            string n = name.Trim();
            if (n.Length == 0) return true;
            if (n.StartsWith("~", StringComparison.Ordinal)) return true;
            if (n.StartsWith("Unconfirmed", StringComparison.OrdinalIgnoreCase)) return true;
            foreach (string end in TempEnds)
                if (n.EndsWith(end, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    /// <summary>
    /// Which events of the folder mean "a file arrived". A new file counts (also one moved in). A rename counts only
    /// from a temporary name (a browser finishing): a file the owner renames inside the folder is no download. And a
    /// name that was renamed away a moment ago and comes back is an editor saving a file it opened from there (Word
    /// renames the old file away, then its temporary file onto the name), not a download either.
    /// </summary>
    public sealed class ArrivalRule
    {
        public const double SaveSeconds = 10;
        public const int MaxRemembered = 256;
        private readonly Dictionary<string, DateTime> _left = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        /// <summary><paramref name="oldName"/> / <paramref name="oldPath"/> are null for a new file.</summary>
        public bool Arrived(string name, string path, string oldName, string oldPath, DateTime nowUtc)
        {
            bool renamed = oldName != null;
            if (renamed && !DownloadNames.IsTemporary(oldName) && !string.IsNullOrEmpty(oldPath)) Left(oldPath, nowUtc);
            if (DownloadNames.IsTemporary(name) || string.IsNullOrEmpty(path)) return false;
            if (renamed && !DownloadNames.IsTemporary(oldName)) return false;
            DateTime at;
            if (_left.TryGetValue(path, out at))
            {
                _left.Remove(path);
                if (at <= nowUtc && (nowUtc - at).TotalSeconds < SaveSeconds) return false;
            }
            return true;
        }

        private void Left(string path, DateTime nowUtc)
        {
            if (_left.Count >= MaxRemembered)
            {
                var old = new List<string>();
                foreach (KeyValuePair<string, DateTime> kv in _left)
                    if (kv.Value > nowUtc || (nowUtc - kv.Value).TotalSeconds >= SaveSeconds) old.Add(kv.Key);
                foreach (string k in old) _left.Remove(k);
                if (_left.Count >= MaxRemembered) _left.Clear();
            }
            _left[path] = nowUtc;
        }
    }

    /// <summary>What a look at one file found (never its content: only whether it is there, its size and kind).</summary>
    public struct FileLook
    {
        public bool Exists, Folder, Hidden, System, CanOpen;
        public long Size;
    }

    public enum Settle { Wait, Finished, Drop }

    /// <summary>One file that is being watched until it has finished arriving.</summary>
    public sealed class SettleTrack
    {
        public string Path = "", Name = "";
        public DateTime FirstUtc, ChangedUtc;
        public long Size = -1;
    }

    /// <summary>
    /// "Finished" means: a final name, not hidden or a system file, not empty, the size did not change for two
    /// seconds, and the file can be opened for reading. Firefox makes the final name as an EMPTY file at the start
    /// and replaces it at the end, so an empty file waits (and is given up after two minutes: the replacement is a
    /// new event). A big file copied into the folder grows for a long time: it waits as long as it grows.
    /// </summary>
    public static class DownloadSettle
    {
        public const double QuietSeconds = 2, EmptyGiveUpSeconds = 120, GiveUpHours = 6;

        public static SettleTrack Start(string path, string name, DateTime nowUtc)
        {
            return new SettleTrack { Path = path ?? "", Name = name ?? "", FirstUtc = nowUtc, ChangedUtc = nowUtc, Size = -1 };
        }

        /// <summary>A new event for a file already watched (it was replaced or renamed again): it gets a fresh start.</summary>
        public static void Again(SettleTrack t, DateTime nowUtc)
        {
            if (t == null) return;
            t.FirstUtc = nowUtc;
            t.ChangedUtc = nowUtc;
            t.Size = -1;
        }

        /// <summary>Only when everything else says "finished" is the file opened (to see that nobody still writes it).</summary>
        public static bool ReadyToOpen(SettleTrack t, long size, DateTime nowUtc)
        {
            return t != null && size > 0 && size == t.Size && (nowUtc - t.ChangedUtc).TotalSeconds >= QuietSeconds;
        }

        public static Settle Judge(SettleTrack t, FileLook f, DateTime nowUtc)
        {
            if (t == null || DownloadNames.IsTemporary(t.Name)) return Settle.Drop;
            if (!f.Exists || f.Folder || f.Hidden || f.System) return Settle.Drop;
            if (nowUtc < t.FirstUtc) { t.FirstUtc = nowUtc; t.ChangedUtc = nowUtc; } // the clock was set back
            if ((nowUtc - t.FirstUtc).TotalHours >= GiveUpHours) return Settle.Drop;
            if (f.Size != t.Size)
            {
                t.Size = f.Size;
                t.ChangedUtc = nowUtc;
            }
            if (f.Size <= 0) return (nowUtc - t.FirstUtc).TotalSeconds >= EmptyGiveUpSeconds ? Settle.Drop : Settle.Wait;
            if ((nowUtc - t.ChangedUtc).TotalSeconds < QuietSeconds) return Settle.Wait;
            return f.CanOpen ? Settle.Finished : Settle.Wait;
        }
    }

    /// <summary>A file that has finished arriving.</summary>
    public sealed class FinishedFile
    {
        public string Path = "", Name = "";
        public long Size;
    }

    /// <summary>What one card says and does.</summary>
    public sealed class DownloadCard
    {
        public bool Many;
        public int Count;
        public FinishedFile File;                         // the one file (null on the many-files card)
        public readonly List<FinishedFile> Files = new List<FinishedFile>();
        public string Title = "", Line = "", Short = "", Action = "", Key = "";
        public string Tip = "";                           // the whole name, when the card had to shorten it
    }

    /// <summary>
    /// Finished files are collected for a few seconds, so many at once (an archive unpacked there) become one card.
    /// Up to three that come together get a card each; four or more get one. A slow unpack keeps the card back while
    /// files keep finishing (a minute at most), so it stays one card. While a game is open (or the PC is locked) they
    /// are kept, and what finished meanwhile becomes one card when the way is free again.
    /// </summary>
    public sealed class DownloadBatcher
    {
        public const double GroupSeconds = 3, LongestWaitSeconds = 60;
        public const int ManyFrom = 4, MaxKept = 2000;

        private readonly List<FinishedFile> _files = new List<FinishedFile>();
        private readonly HashSet<string> _paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private int _count;
        private bool _held;
        private DateTime _firstUtc, _lastUtc;

        public int Count { get { return _count; } }
        public bool Any { get { return _count > 0; } }
        public bool Held { get { return _held; } }

        /// <summary>False when that file already waits for its card.</summary>
        public bool Add(FinishedFile f, DateTime nowUtc)
        {
            if (f == null || string.IsNullOrEmpty(f.Path)) return false;
            if (_paths.Contains(f.Path)) return false;
            if (_count == 0) _firstUtc = nowUtc;
            _lastUtc = nowUtc;
            _count++;
            if (_files.Count < MaxKept) { _files.Add(f); _paths.Add(f.Path); }
            return true;
        }

        /// <summary>Files whose card had to wait and was taken back (a game opened): they come again, as one card.</summary>
        public void PutBack(IEnumerable<FinishedFile> files, int count, DateTime nowUtc)
        {
            int added = 0;
            if (files != null) foreach (FinishedFile f in files) if (Add(f, nowUtc)) added++;
            for (int i = added; i < count; i++) { if (_count == 0) _firstUtc = nowUtc; _count++; }
            if (_count > 0) _held = true;
        }

        public void Clear()
        {
            _files.Clear();
            _paths.Clear();
            _count = 0;
            _held = false;
        }

        /// <summary>The cards that are due now (none while <paramref name="quiet"/>; then they are kept).</summary>
        public List<DownloadCard> Take(DateTime nowUtc, bool quiet)
        {
            var none = new List<DownloadCard>();
            if (_count == 0) return none;
            if (quiet) { _held = true; return none; }
            if (nowUtc < _firstUtc || nowUtc < _lastUtc) { _firstUtc = nowUtc; _lastUtc = nowUtc; } // the clock was set back
            if (!_held && (nowUtc - _lastUtc).TotalSeconds < GroupSeconds && (nowUtc - _firstUtc).TotalSeconds < LongestWaitSeconds) return none;
            List<DownloadCard> cards = DownloadWords.Cards(_files, _count, _held);
            Clear();
            return cards;
        }
    }

    /// <summary>The words of the download and Steam cards.</summary>
    public static class DownloadWords
    {
        public const string Title = "Downloaded", ShowInFolder = "Show in folder", OpenFolder = "Open folder";
        public const string SteamTitle = "Steam finished";
        public const int NameMax = 32, GameMax = 40;
        public const string KeyOne = "dl:file:", KeyMany = "dl:many", KeySteam = "dl:steam:";

        public static List<DownloadCard> Cards(IList<FinishedFile> files, int count, bool held)
        {
            var cards = new List<DownloadCard>();
            if (count <= 0) return cards;
            bool one = count == 1 && files != null && files.Count == 1;
            bool separate = !held && count < DownloadBatcher.ManyFrom && files != null && files.Count == count;
            if (one || separate)
            {
                foreach (FinishedFile f in files) cards.Add(One(f));
                return cards;
            }
            var c = new DownloadCard { Many = true, Count = count, Title = Title, Line = Many(count), Short = Many(count), Action = OpenFolder, Key = KeyMany };
            if (files != null) c.Files.AddRange(files);
            cards.Add(c);
            return cards;
        }

        public static DownloadCard One(FinishedFile f)
        {
            var c = new DownloadCard { Count = 1, File = f, Title = Title, Action = ShowInFolder, Key = KeyOne + (f.Path ?? "") };
            c.Files.Add(f);
            string name = ShortName(f.Name, NameMax);
            c.Line = name + " · " + Size(f.Size);   // the size never stands alone on a line
            c.Short = name;
            string whole = Clean(f.Name);
            if (name != whole) c.Tip = whole.Length > 260 ? whole.Substring(0, 259) + "…" : whole;
            return c;
        }

        /// <summary>"12 new files in Downloads".</summary>
        public static string Many(int n)
        {
            if (n == 1) return "1 new file in Downloads";
            return n.ToString("N0", CultureInfo.InvariantCulture) + " new files in Downloads";
        }

        /// <summary>A file's size as short text: "1 byte", "512 bytes", "12 KB", "2.4 MB", "1.6 GB".</summary>
        public static string Size(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes == 1) return "1 byte";
            if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " bytes";
            double kb = Math.Round(bytes / 1024.0, MidpointRounding.AwayFromZero);
            if (kb < 1000) return Math.Max(1, kb).ToString("0", CultureInfo.InvariantCulture) + " KB";
            return SizeText.Of(bytes);
        }

        /// <summary>A long name is shortened in the middle, so its start and its type stay readable.</summary>
        public static string ShortName(string name, int max)
        {
            string s = Clean(name);
            if (max < 8) max = 8;
            if (s.Length <= max) return s;
            int dot = s.LastIndexOf('.');
            string ext = dot > 0 && s.Length - dot <= 8 ? s.Substring(dot) : "";
            string stem = ext.Length > 0 ? s.Substring(0, dot) : s;
            // the end of the name often tells the version ("(2)", "final"): its last word stays when it is short
            int cut = stem.LastIndexOfAny(new[] { ' ', '_', '-', '(' });
            int keepEnd = cut >= 0 && stem.Length - cut - 1 <= 9 ? stem.Length - cut - 1 : Math.Min(6, stem.Length / 4);
            int keepStart = max - 1 - ext.Length - keepEnd;
            if (keepStart < 3) { keepStart = max - 1; keepEnd = 0; ext = ""; stem = s; }
            string start = stem.Substring(0, Math.Min(keepStart, stem.Length)).TrimEnd();
            string end = keepEnd > 0 ? stem.Substring(stem.Length - keepEnd).TrimStart() : "";
            return start + "…" + end + ext;
        }

        /// <summary>No control or invisible format characters, single spaces, trimmed.</summary>
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(Math.Min(s.Length, 512));
            bool space = false;
            foreach (char ch in s)
            {
                if (sb.Length >= 512) break;
                UnicodeCategory cat = char.GetUnicodeCategory(ch);
                if (char.IsWhiteSpace(ch)) { space = sb.Length > 0; continue; }
                if (cat == UnicodeCategory.Control || cat == UnicodeCategory.Format) continue;
                if (space) { sb.Append(' '); space = false; }
                sb.Append(ch);
            }
            return sb.ToString();
        }

        /// <summary>The Steam card's line: "Ridge Runner is ready to play".</summary>
        public static string SteamLine(string game)
        {
            return SteamGame(game) + " is ready to play";
        }

        /// <summary>The game's name as the card shows it (a game without a name is "A game").</summary>
        public static string SteamGame(string game)
        {
            string g = Clean(game);
            if (g.Length == 0) return "A game";
            if (g.Length > GameMax) g = g.Substring(0, GameMax - 1).TrimEnd() + "…";
            return g;
        }
    }

    /// <summary>
    /// "Show in folder" only ever points Explorer at a file that is directly inside the Downloads folder: no "..",
    /// no other drive, no device name, no stream, no odd prefix.
    /// </summary>
    public static class DownloadPath
    {
        private static readonly string[] Devices = { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" };
        private const int MaxLength = 1024;

        /// <summary>A plain folder path: "C:\Users\x\Downloads" or "\\server\share\Downloads".</summary>
        public static bool IsPlainFolder(string folder)
        {
            string f = Norm(folder);
            if (f == null) return false;
            bool drive = f.Length >= 3 && IsLetter(f[0]) && f[1] == ':' && f[2] == '\\';
            bool unc = f.StartsWith("\\\\", StringComparison.Ordinal) && f.Length > 2 && f[2] != '?' && f[2] != '.' && f[2] != '\\';
            if (!drive && !unc) return false;
            if (f.IndexOf(':', 2) >= 0) return false;
            string[] parts = f.Substring(drive ? 3 : 2).Split('\\');
            foreach (string p in parts)
            {
                if (p.Length == 0) continue;
                if (!PlainSegment(p)) return false;
            }
            return true;
        }

        /// <summary>True when <paramref name="path"/> is a file directly inside <paramref name="folder"/>.</summary>
        public static bool IsDirectChild(string folder, string path)
        {
            if (!IsPlainFolder(folder)) return false;
            string f = Norm(folder), p = Norm(path);
            if (p == null) return false;
            f = f.TrimEnd('\\');
            if (p.Length <= f.Length + 1) return false;
            if (!p.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase)) return false;
            string name = p.Substring(f.Length + 1);
            if (name.IndexOf('\\') >= 0 || name.IndexOf(':') >= 0) return false;
            return PlainSegment(name);
        }

        private static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > MaxLength) return null;
            foreach (char ch in s)
                if (ch < 32 || ch == '"' || ch == '<' || ch == '>' || ch == '|' || ch == '?' || ch == '*') return null;
            string n = s.Replace('/', '\\');
            if (n.StartsWith("\\\\?\\", StringComparison.Ordinal) || n.StartsWith("\\\\.\\", StringComparison.Ordinal)) return null;
            return n;
        }

        private static bool PlainSegment(string seg)
        {
            if (seg.Length == 0 || seg == "." || seg == "..") return false;
            if (seg.EndsWith(".", StringComparison.Ordinal) || seg.EndsWith(" ", StringComparison.Ordinal) || seg.StartsWith(" ", StringComparison.Ordinal)) return false;
            if (seg.IndexOf(':') >= 0) return false;
            string stem = seg;
            int dot = stem.IndexOf('.');
            if (dot >= 0) stem = stem.Substring(0, dot);
            stem = stem.TrimEnd().ToUpperInvariant();
            foreach (string d in Devices) if (stem == d) return false;
            if (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)))
            {
                char last = stem[3];
                if ((last >= '0' && last <= '9') || last == '¹' || last == '²' || last == '³') return false;
            }
            return true;
        }

        private static bool IsLetter(char c) { return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'); }
    }

    /// <summary>A watcher that failed is started again, but at most once a minute.</summary>
    public static class WatchRestart
    {
        public const double MinSeconds = 60;

        public static DateTime Next(DateTime lastStartUtc, DateTime nowUtc)
        {
            if (lastStartUtc == DateTime.MinValue) return nowUtc;
            if (lastStartUtc > nowUtc) return nowUtc.AddSeconds(MinSeconds); // the clock was set back
            DateTime next = lastStartUtc.AddSeconds(MinSeconds);
            return next > nowUtc ? next : nowUtc;
        }
    }

    // ================================================================================ Steam's small text files

    /// <summary>One entry of Steam's text format (KeyValues): a key with a text value, or with entries inside.</summary>
    public sealed class KvNode
    {
        public string Key = "";
        public string Value;                 // null for a block
        public List<KvNode> Children;        // null for a value

        public string Get(string key)
        {
            KvNode n = Child(key);
            return n == null ? null : n.Value;
        }

        public KvNode Child(string key)
        {
            if (Children == null) return null;
            foreach (KvNode n in Children) if (string.Equals(n.Key, key, StringComparison.OrdinalIgnoreCase)) return n;
            return null;
        }
    }

    /// <summary>
    /// Reads Steam's small text files ("appmanifest_*.acf", "libraryfolders.vdf"): quoted or plain keys and values,
    /// blocks in braces, // comments, \\ and \" escapes, [$WIN32]-style conditions (skipped). A file that is cut off
    /// (Steam is writing it), has a stray brace, is too big or too deep gives null: nothing is guessed.
    /// </summary>
    public static class SteamKv
    {
        public const int MaxChars = 256 * 1024, MaxDepth = 16, MaxNodes = 20000;

        private sealed class Reader
        {
            public string S;
            public int I, Nodes;
        }

        public static KvNode Parse(string text)
        {
            if (text == null || text.Length > MaxChars) return null;
            var r = new Reader { S = text };
            var root = new KvNode { Key = "", Children = new List<KvNode>() };
            if (!ReadList(r, root.Children, 0)) return null;
            return root;
        }

        private static bool ReadList(Reader r, List<KvNode> into, int depth)
        {
            if (depth > MaxDepth) return false;
            while (true)
            {
                string tok;
                int kind = Next(r, out tok);
                if (kind == TokEnd) return depth == 0;
                if (kind == TokClose) return depth > 0;
                if (kind != TokText) return false;
                if (++r.Nodes > MaxNodes) return false;
                var n = new KvNode { Key = tok };
                string val;
                int k2 = Next(r, out val);
                if (k2 == TokText) n.Value = val;
                else if (k2 == TokOpen)
                {
                    n.Children = new List<KvNode>();
                    if (!ReadList(r, n.Children, depth + 1)) return false;
                }
                else return false;
                into.Add(n);
            }
        }

        private const int TokEnd = 0, TokText = 1, TokOpen = 2, TokClose = 3, TokBad = 4;

        private static int Next(Reader r, out string tok)
        {
            tok = null;
            string s = r.S;
            while (r.I < s.Length)
            {
                char c = s[r.I];
                if (char.IsWhiteSpace(c) || c == '\uFEFF') { r.I++; continue; }
                if (c == '/' && r.I + 1 < s.Length && s[r.I + 1] == '/')
                {
                    while (r.I < s.Length && s[r.I] != '\n') r.I++;
                    continue;
                }
                if (c == '[')
                {
                    // a condition such as [$WIN32] after a value: not needed here, skipped
                    int close = s.IndexOf(']', r.I);
                    if (close < 0) return TokBad;
                    r.I = close + 1;
                    continue;
                }
                break;
            }
            if (r.I >= s.Length) return TokEnd;
            char ch = s[r.I];
            if (ch == '{') { r.I++; return TokOpen; }
            if (ch == '}') { r.I++; return TokClose; }
            var sb = new StringBuilder();
            if (ch == '"')
            {
                r.I++;
                while (true)
                {
                    if (r.I >= s.Length) return TokBad;             // cut off inside a text
                    char c = s[r.I++];
                    if (c == '"') break;
                    if (c == '\\' && r.I < s.Length)
                    {
                        char e = s[r.I++];
                        if (e == '\\' || e == '"') sb.Append(e);
                        else if (e == 'n') sb.Append('\n');
                        else if (e == 't') sb.Append('\t');
                        else { sb.Append('\\'); sb.Append(e); }
                        continue;
                    }
                    sb.Append(c);
                }
                tok = sb.ToString();
                return TokText;
            }
            while (r.I < s.Length)
            {
                char c = s[r.I];
                if (char.IsWhiteSpace(c) || c == '"' || c == '{' || c == '}') break;
                sb.Append(c);
                r.I++;
            }
            tok = sb.ToString();
            return TokText;
        }
    }

    /// <summary>What one "appmanifest_*.acf" says about a game.</summary>
    public sealed class SteamApp
    {
        public string Id = "", Name = "";
        public long Flags;
        public long ToDownload = -1, Downloaded = -1;   // -1 = not in the file
    }

    /// <summary>The two kinds of Steam files that are read, and what their numbers mean.</summary>
    public static class SteamFiles
    {
        public const int MaxLibraries = 16;

        // StateFlags bits (public list of Steam's app states)
        public const long Uninstalled = 1, UpdateRequired = 2, FullyInstalled = 4, FilesMissing = 32, FilesCorrupt = 128,
            UpdateRunning = 256, UpdatePaused = 512, UpdateStarted = 1024, Uninstalling = 2048, Validating = 131072,
            AddingFiles = 262144, Preallocating = 524288, Downloading = 1048576, Staging = 2097152, Committing = 4194304,
            UpdateStopping = 8388608;

        private const long DownloadingBits = UpdateRunning | UpdateStarted | AddingFiles | Preallocating | Downloading | Staging | Committing;
        private const long NotReadyBits = DownloadingBits | UpdateRequired | UpdatePaused | FilesMissing | FilesCorrupt | Uninstalling | Validating | UpdateStopping;

        /// <summary>"appmanifest_1234.acf" (any case): the only files read in a steamapps folder.</summary>
        public static bool IsManifestName(string name)
        {
            return IdFromName(name) != null;
        }

        public static string IdFromName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 40) return null;
            const string pre = "appmanifest_", post = ".acf";
            if (!name.StartsWith(pre, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(post, StringComparison.OrdinalIgnoreCase)) return null;
            string id = name.Substring(pre.Length, name.Length - pre.Length - post.Length);
            if (id.Length == 0 || id.Length > 12) return null;
            foreach (char c in id) if (c < '0' || c > '9') return null;
            return id;
        }

        /// <summary>The game's id, name, state and bytes, or null when the text is not a whole manifest.</summary>
        public static SteamApp ReadManifest(string text)
        {
            KvNode root = SteamKv.Parse(text);
            if (root == null) return null;
            KvNode app = root.Child("AppState");
            if (app == null || app.Children == null) return null;
            string id = app.Get("appid");
            long flags;
            if (string.IsNullOrEmpty(id) || !Digits(id) || !long.TryParse(app.Get("StateFlags") ?? "", NumberStyles.None, CultureInfo.InvariantCulture, out flags)) return null;
            var a = new SteamApp { Id = id, Name = app.Get("name") ?? "", Flags = flags };
            long v;
            if (long.TryParse(app.Get("BytesToDownload") ?? "", NumberStyles.None, CultureInfo.InvariantCulture, out v)) a.ToDownload = v;
            if (long.TryParse(app.Get("BytesDownloaded") ?? "", NumberStyles.None, CultureInfo.InvariantCulture, out v)) a.Downloaded = v;
            return a;
        }

        /// <summary>The library folders of "libraryfolders.vdf" (new form: blocks with "path"; old form: "1" "D:\\Games").</summary>
        public static List<string> LibraryPaths(string text)
        {
            var list = new List<string>();
            KvNode root = SteamKv.Parse(text);
            KvNode lib = root == null ? null : root.Child("libraryfolders");
            if (lib == null || lib.Children == null) return list;
            foreach (KvNode n in lib.Children)
            {
                string p = n.Children != null ? n.Get("path") : (Digits(n.Key) ? n.Value : null);
                if (string.IsNullOrEmpty(p) || p.Length > 400) continue;
                p = p.Replace('/', '\\').TrimEnd('\\');
                if (p.Length == 0 || list.Exists(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase))) continue;
                list.Add(p);
                if (list.Count >= MaxLibraries) break;
            }
            return list;
        }

        /// <summary>Steam is fetching or applying a download for this game right now.</summary>
        public static bool IsDownloading(SteamApp a)
        {
            return a != null && (a.Flags & DownloadingBits) != 0;
        }

        /// <summary>Fully installed, nothing left to fetch or apply.</summary>
        public static bool IsReady(SteamApp a)
        {
            if (a == null || (a.Flags & FullyInstalled) == 0 || (a.Flags & NotReadyBits) != 0) return false;
            return a.ToDownload < 0 || a.Downloaded < 0 || a.Downloaded >= a.ToDownload;
        }

        private static bool Digits(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 12) return false;
            foreach (char c in s) if (c < '0' || c > '9') return false;
            return true;
        }
    }

    /// <summary>"Finished" for Steam: we saw the game downloading, and now it is fully installed.</summary>
    public sealed class SteamWatchRule
    {
        public const int MaxGames = 4096;
        private readonly HashSet<string> _downloading = new HashSet<string>();

        public int Watching { get { return _downloading.Count; } }

        /// <summary>True exactly once: when a game we saw downloading is ready now.</summary>
        public bool Seen(SteamApp a)
        {
            if (a == null || string.IsNullOrEmpty(a.Id)) return false;
            if (SteamFiles.IsDownloading(a))
            {
                if (_downloading.Count < MaxGames) _downloading.Add(a.Id);
                return false;
            }
            if (SteamFiles.IsReady(a)) return _downloading.Remove(a.Id);
            if ((a.Flags & (SteamFiles.Uninstalled | SteamFiles.Uninstalling)) != 0) _downloading.Remove(a.Id);
            return false;   // paused, queued, being checked: it keeps its mark
        }

        /// <summary>The manifest is gone (the game was uninstalled).</summary>
        public void Gone(string id)
        {
            if (id != null) _downloading.Remove(id);
        }
    }

    // ================================================================================ test runs: invented events

    /// <summary>One invented event of a test run (--downloads-demo=...).</summary>
    public sealed class DownloadDemoEvent
    {
        public string Kind = "";     // file, chrome, firefox, grow, many, steam
        public string Name = "";
        public long Size;
        public int Count;
        public int AtMs;
        public string AppId = "";
    }

    /// <summary>
    /// --downloads-demo=ITEM;ITEM;... with ITEM one of
    /// file|NAME|SIZE|MS, chrome|NAME|SIZE|MS, firefox|NAME|SIZE|MS, grow|NAME|SIZE|MS, many|COUNT|MS, steam|APPID|NAME|MS,
    /// rename|NAME|SIZE|MS (a file that was there is renamed "Renamed NAME": no card), save|NAME|SIZE|MS (an editor
    /// saves NAME the way Word does: no card). MS is when it happens (or ends), counted from the start of the run.
    /// Broken items are left out.
    /// --downloads-game=FROM-TO: a game counts as open between those two moments (ms); "1" = all the time.
    /// </summary>
    public static class DownloadDemo
    {
        public const int MaxEvents = 40, MaxMany = 5000, MaxMs = 120000;

        public static List<DownloadDemoEvent> Parse(string spec)
        {
            var list = new List<DownloadDemoEvent>();
            if (string.IsNullOrEmpty(spec)) return list;
            foreach (string raw in spec.Split(';'))
            {
                if (list.Count >= MaxEvents) break;
                string[] p = raw.Split('|');
                string kind = p[0].Trim().ToLowerInvariant();
                var e = new DownloadDemoEvent { Kind = kind };
                if (kind == "file" || kind == "chrome" || kind == "firefox" || kind == "grow" || kind == "rename" || kind == "save")
                {
                    if (p.Length < 3 || DownloadWords.Clean(p[1]).Length == 0 || p[1].IndexOfAny(new[] { '\\', '/', ':' }) >= 0) continue;
                    long size;
                    if (!long.TryParse(p[2].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out size)) continue;
                    e.Name = p[1].Trim();
                    e.Size = size;
                    e.AtMs = p.Length > 3 ? Ms(p[3]) : 0;
                }
                else if (kind == "many")
                {
                    int n;
                    if (p.Length < 2 || !int.TryParse(p[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 1) continue;
                    e.Count = Math.Min(n, MaxMany);
                    e.AtMs = p.Length > 2 ? Ms(p[2]) : 0;
                }
                else if (kind == "steam")
                {
                    if (p.Length < 3 || SteamFiles.IdFromName("appmanifest_" + p[1].Trim() + ".acf") == null) continue;
                    e.AppId = p[1].Trim();
                    e.Name = p[2].Trim();
                    e.AtMs = p.Length > 3 ? Ms(p[3]) : 0;
                }
                else continue;
                if (e.AtMs < 0) continue;
                list.Add(e);
            }
            return list;
        }

        /// <summary>Whether the invented game is open at this moment of the run.</summary>
        public static bool GameOpenAt(string spec, double ms)
        {
            if (string.IsNullOrEmpty(spec) || spec == "0") return false;
            if (spec == "1") return true;
            string[] p = spec.Split('-');
            int from, to;
            if (p.Length != 2 || !int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out from) || !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out to)) return false;
            return ms >= from && ms < to;
        }

        /// <summary>An invented manifest, as Steam writes one (downloading or ready).</summary>
        public static string Manifest(string appId, string name, bool downloading)
        {
            long flags = downloading ? SteamFiles.FullyInstalled | SteamFiles.UpdateRequired | SteamFiles.UpdateRunning | SteamFiles.UpdateStarted | SteamFiles.Downloading : SteamFiles.FullyInstalled;
            string esc = (name ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
            return "\"AppState\"\n{\n\t\"appid\"\t\t\"" + appId + "\"\n\t\"Universe\"\t\t\"1\"\n\t\"name\"\t\t\"" + esc + "\"\n\t\"StateFlags\"\t\t\""
                + flags.ToString(CultureInfo.InvariantCulture) + "\"\n\t\"installdir\"\t\t\"Demo\"\n\t\"BytesToDownload\"\t\t\"734003200\"\n\t\"BytesDownloaded\"\t\t\""
                + (downloading ? "201326592" : "734003200") + "\"\n}\n";
        }

        private static int Ms(string s)
        {
            int v;
            if (!int.TryParse((s ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out v)) return -1;
            return v > MaxMs ? MaxMs : v;
        }
    }
}
