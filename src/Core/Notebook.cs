using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Text;

namespace ForestFocus.Core
{
    /// <summary>One note of the notepad (Tools > Notes).</summary>
    [DataContract]
    public sealed class NotePage
    {
        [DataMember] public string Name;
        [DataMember] public string Text;
    }

    /// <summary>
    /// The notepad: up to twelve named notes, one of them open. It lives in notebook.json in the data folder
    /// (written beside the old file first and swapped in, with one backup). Earlier versions kept a single note in
    /// notes.txt: it is taken in once as the first note, and that file is never changed or removed.
    /// </summary>
    [DataContract]
    public sealed class Notebook
    {
        public const int MaxPages = 12, MaxName = 20;
        public const string FirstName = "Notes";
        public const string FileName = "notebook.json", OldFileName = "notes.txt";

        [DataMember] public int Version;
        [DataMember] public int Open;       // which note is open
        [DataMember] public bool OldTaken;  // notes.txt was taken in (or there was none): never look at it again
        [DataMember] public List<NotePage> Pages;

        public Notebook()
        {
            Version = 1;
            Pages = new List<NotePage> { new NotePage { Name = FirstName, Text = "" } };
        }

        // ------------------------------------------------------------ the store

        /// <summary>The stored notepad, or null when there is none that can be read (the backup is tried too).</summary>
        public static Notebook Load(string storePath)
        {
            Notebook book = JsonStore.Load<Notebook>(storePath);
            if (book != null) book.Normalize();
            return book;
        }

        public void Save(string storePath) { JsonStore.Save(storePath, this); }

        /// <summary>
        /// The notepad to work with when the app starts. <paramref name="write"/> = it holds something the store
        /// does not hold yet (the old notepad was just taken in): save it now. The old file is only ever read.
        /// A store that exists but cannot be read is put aside (".damaged") before a new one takes its place.
        /// </summary>
        public static Notebook Start(string storePath, string oldPath, out bool write)
        {
            write = false;
            Notebook book = Load(storePath);
            if (book == null)
            {
                try { if (File.Exists(storePath)) File.Copy(storePath, storePath + ".damaged", true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                book = new Notebook();
            }
            if (book.OldTaken) return book;
            string old;
            int found = ReadOld(oldPath, out old);
            if (found == 0) book.OldTaken = true;                       // a new installation: nothing to take in
            else if (found > 0) { book.TakeOld(old); write = true; }
            // found < 0: the file is there but cannot be read right now. Nothing is marked: the next start tries again.
            return book;
        }

        /// <summary>1 = read, 0 = there is no such file, -1 = it exists but could not be read.</summary>
        private static int ReadOld(string oldPath, out string text)
        {
            text = "";
            try
            {
                if (string.IsNullOrEmpty(oldPath) || !File.Exists(oldPath)) return 0;
                text = File.ReadAllText(oldPath, Encoding.UTF8);
                return 1;
            }
            catch (IOException) { return -1; }
            catch (UnauthorizedAccessException) { return -1; }
        }

        /// <summary>
        /// The old single note becomes the first note, named "Notes", with every letter as it was. When notes were
        /// already written here (the old file could not be read at an earlier start) they all stay, behind it.
        /// </summary>
        public void TakeOld(string oldText)
        {
            oldText = oldText ?? "";
            Normalize();
            if (Pages.Count == 1 && string.IsNullOrEmpty(Pages[0].Text)) Pages[0].Text = oldText;
            else if (oldText.Length > 0)
            {
                Pages.Insert(0, new NotePage { Name = FreeName(FirstName), Text = oldText });
                Open = 0;
            }
            OldTaken = true;
        }

        /// <summary>Repairs what a hand-edited or older store may lack. It never drops a note that holds text.</summary>
        public void Normalize()
        {
            if (Version < 1) Version = 1;
            if (Pages == null) Pages = new List<NotePage>();
            Pages.RemoveAll(p => p == null);
            if (Pages.Count == 0) Pages.Add(new NotePage { Name = FirstName, Text = "" });
            for (int i = 0; i < Pages.Count; i++)
            {
                NotePage p = Pages[i];
                if (p.Text == null) p.Text = "";
                string name = CleanName(p.Name);
                if (name == null) { p.Name = null; name = FreeName(i == 0 ? FirstName : "Note " + (i + 1).ToString(CultureInfo.InvariantCulture)); }
                p.Name = name;
            }
            if (Open < 0 || Open >= Pages.Count) Open = 0;
        }

        // ------------------------------------------------------------ the notes

        public NotePage Current { get { return Pages[Open < 0 || Open >= Pages.Count ? 0 : Open]; } }

        public bool CanAdd { get { return Pages.Count < MaxPages; } }

        /// <summary>Adds an empty note ("Note 2", "Note 3" ...) and opens it. False = twelve is the most.</summary>
        public bool Add()
        {
            if (!CanAdd) return false;
            Pages.Add(new NotePage { Name = FreeName("Note " + (Pages.Count + 1).ToString(CultureInfo.InvariantCulture)), Text = "" });
            Open = Pages.Count - 1;
            return true;
        }

        /// <summary>Deletes a note. The last one cannot be deleted. The note before it (or the new first one) opens.</summary>
        public bool Delete(int index)
        {
            if (Pages.Count <= 1 || index < 0 || index >= Pages.Count) return false;
            Pages.RemoveAt(index);
            if (Open > index || Open >= Pages.Count) Open = Math.Max(0, Open - 1);
            return true;
        }

        public bool OpenAt(int index)
        {
            if (index < 0 || index >= Pages.Count || index == Open) return false;
            Open = index;
            return true;
        }

        /// <summary>Null = the name can be used for this note; otherwise the reason, in words for the owner.</summary>
        public string NameProblem(int index, string name)
        {
            string clean = CleanName(name);
            if (clean == null) return "Give the note a name";
            for (int i = 0; i < Pages.Count; i++)
                if (i != index && string.Equals(Pages[i].Name, clean, StringComparison.OrdinalIgnoreCase)) return "Another note has this name";
            return null;
        }

        public bool Rename(int index, string name)
        {
            if (index < 0 || index >= Pages.Count || NameProblem(index, name) != null) return false;
            Pages[index].Name = CleanName(name);
            return true;
        }

        /// <summary>
        /// A name as it is kept: one line, single blanks, no blanks at the ends, at most 20 letters. Null = nothing
        /// is left of it.
        /// </summary>
        public static string CleanName(string name)
        {
            if (name == null) return null;
            var sb = new StringBuilder();
            bool gap = false;
            foreach (char c in name)
            {
                if (char.IsWhiteSpace(c) || char.IsControl(c)) { gap = sb.Length > 0; continue; }
                if (gap) sb.Append(' ');
                gap = false;
                sb.Append(c);
            }
            if (sb.Length > MaxName)
            {
                int cut = char.IsHighSurrogate(sb[MaxName - 1]) ? MaxName - 1 : MaxName; // never half a letter
                sb.Length = cut;
            }
            string s = sb.ToString().Trim();
            return s.Length == 0 ? null : s;
        }

        /// <summary>The wanted name, or the first of "name 2", "name 3" ... that no note has yet.</summary>
        public string FreeName(string wanted)
        {
            string name = CleanName(wanted) ?? FirstName;
            if (!HasName(name)) return name;
            string stem = name;
            int space = name.LastIndexOf(' ');
            int n;
            if (space > 0 && int.TryParse(name.Substring(space + 1), NumberStyles.None, CultureInfo.InvariantCulture, out n)) stem = name.Substring(0, space);
            for (int k = 2; ; k++)
            {
                string tail = " " + k.ToString(CultureInfo.InvariantCulture);
                string tryName = (stem.Length + tail.Length > MaxName ? stem.Substring(0, MaxName - tail.Length).TrimEnd() : stem) + tail;
                if (!HasName(tryName)) return tryName;
            }
        }

        private bool HasName(string name)
        {
            foreach (NotePage p in Pages)
                if (p != null && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    /// <summary>The count line under a note: "128 words · 742 characters".</summary>
    public static class NoteCount
    {
        /// <summary>
        /// Words: what stands between blanks and holds a letter or a digit ("don't", "e-mail" and "3.5" are one
        /// word each, a lone dash is none). In Chinese and Japanese writing, which has no blanks, every sign counts.
        /// </summary>
        public static int Words(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int words = 0;
            bool inWord = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c)) { inWord = false; continue; }
                if (StandsAlone(c)) { words++; inWord = false; continue; }
                if (!char.IsLetterOrDigit(text, i)) continue;
                if (!inWord) { words++; inWord = true; }
                if (char.IsHighSurrogate(c)) i++;
            }
            return words;
        }

        private static bool StandsAlone(char c)
        {
            return (c >= 0x3040 && c <= 0x30FF && c != 0x30FB) || (c >= 0x3400 && c <= 0x4DBF) || (c >= 0x4E00 && c <= 0x9FFF) || (c >= 0xF900 && c <= 0xFAFF);
        }

        /// <summary>Characters: everything that was typed except the line breaks. A sign made of two halves counts once.</summary>
        public static int Characters(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int n = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r' || c == '\n') continue;
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
                n++;
            }
            return n;
        }

        public static string Line(string text)
        {
            int w = Words(text), c = Characters(text);
            return w.ToString("N0", CultureInfo.InvariantCulture) + (w == 1 ? " word" : " words") + " · " + c.ToString("N0", CultureInfo.InvariantCulture) + (c == 1 ? " character" : " characters");
        }
    }
}
