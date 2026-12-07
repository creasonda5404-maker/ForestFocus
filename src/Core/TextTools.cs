using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ForestFocus.Core
{
    public enum TextTool { Upper, Lower, Title, Sentence, TrimSpaces, JoinLines, RemoveEmpty, SortLines, RemoveRepeated }

    /// <summary>
    /// The text tools of the notes: letter case and line tools. Each takes a text (the selection, or the whole note)
    /// and gives back the changed text. Line breaks stay what they were ("\r\n" stays "\r\n"), and a text that ended
    /// with a line break still does, so a tool used on whole lines never glues them to the line after.
    /// </summary>
    public static class TextTools
    {
        public static readonly TextTool[] CaseTools = { TextTool.Upper, TextTool.Lower, TextTool.Title, TextTool.Sentence };
        public static readonly TextTool[] LineTools = { TextTool.TrimSpaces, TextTool.JoinLines, TextTool.RemoveEmpty, TextTool.SortLines, TextTool.RemoveRepeated };

        /// <summary>The words on the tool's button.</summary>
        public static string Label(TextTool t)
        {
            switch (t)
            {
                case TextTool.Upper: return "UPPER CASE";
                case TextTool.Lower: return "lower case";
                case TextTool.Title: return "Title Case";
                case TextTool.Sentence: return "Sentence case";
                case TextTool.TrimSpaces: return "Trim spaces";
                case TextTool.JoinLines: return "Join lines";
                case TextTool.RemoveEmpty: return "Remove empty lines";
                case TextTool.SortLines: return "Sort lines A–Z";
                default: return "Remove repeated lines";
            }
        }

        /// <summary>The text after the tool. <paramref name="culture"/> decides the letter rules (the Turkish i, for one).</summary>
        public static string Apply(TextTool t, string text, CultureInfo culture)
        {
            text = text ?? "";
            culture = culture ?? CultureInfo.InvariantCulture;
            switch (t)
            {
                case TextTool.Upper: return culture.TextInfo.ToUpper(text);
                case TextTool.Lower: return culture.TextInfo.ToLower(text);
                case TextTool.Title: return Title(text, culture);
                case TextTool.Sentence: return Sentence(text, culture);
                case TextTool.TrimSpaces: return TrimSpaces(text);
                case TextTool.JoinLines: return JoinLines(text);
                case TextTool.RemoveEmpty: return RemoveEmpty(text);
                case TextTool.SortLines: return SortLines(text, culture);
                default: return RemoveRepeated(text);
            }
        }

        // ------------------------------------------------------------ letter case

        /// <summary>Every word starts with a capital, the rest is small ("don't" stays one word, "3rd" keeps its small r).</summary>
        public static string Title(string text, CultureInfo culture)
        {
            TextInfo ti = culture.TextInfo;
            var sb = new StringBuilder(text.Length);
            bool inWord = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsLetter(c)) { sb.Append(inWord ? ti.ToLower(c) : ti.ToUpper(c)); inWord = true; }
                else if (char.IsDigit(c) || IsMark(c)) { sb.Append(c); inWord = true; }
                else if (IsApostrophe(c) && inWord && i + 1 < text.Length && char.IsLetter(text[i + 1])) sb.Append(c);
                else { sb.Append(c); inWord = false; }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Small letters, with a capital at the start of the text, of every line and after ". ", "! " and "? ".
        /// A lone "i" becomes "I". A line that starts with a number ("3 tries") keeps its next word small.
        /// </summary>
        public static string Sentence(string text, CultureInfo culture)
        {
            TextInfo ti = culture.TextInfo;
            string low = ti.ToLower(text);
            var sb = new StringBuilder(low.Length);
            bool start = true;
            for (int i = 0; i < low.Length; i++)
            {
                char c = low[i];
                if (c == '\r' || c == '\n') { start = true; sb.Append(c); continue; }
                if (char.IsLetter(c))
                {
                    bool loneI = c == 'i' && (i == 0 || !IsWordChar(low[i - 1])) && (i + 1 >= low.Length || !char.IsLetterOrDigit(low[i + 1]));
                    sb.Append(start || loneI ? ti.ToUpper(c) : c);
                    start = false;
                    continue;
                }
                if (char.IsDigit(c)) start = false;
                else if ((c == '.' || c == '!' || c == '?') && i + 1 < low.Length && char.IsWhiteSpace(low[i + 1])) start = true;
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static bool IsMark(char c)
        {
            UnicodeCategory u = CharUnicodeInfo.GetUnicodeCategory(c);
            return u == UnicodeCategory.NonSpacingMark || u == UnicodeCategory.SpacingCombiningMark || u == UnicodeCategory.EnclosingMark;
        }

        private static bool IsApostrophe(char c) { return c == '\'' || c == '’'; }

        private static bool IsWordChar(char c) { return char.IsLetterOrDigit(c) || IsMark(c) || IsApostrophe(c); }

        // ------------------------------------------------------------ lines

        /// <summary>Each line without blanks at its ends, and runs of blanks inside it made one space.</summary>
        public static string TrimSpaces(string text)
        {
            string nl;
            bool tail;
            List<string> lines = Split(text, out nl, out tail);
            for (int i = 0; i < lines.Count; i++) lines[i] = Squeeze(lines[i]);
            return Glue(lines, nl, tail);
        }

        /// <summary>All lines as one, with one space between them; empty lines drop out.</summary>
        public static string JoinLines(string text)
        {
            string nl;
            bool tail;
            List<string> lines = Split(text, out nl, out tail);
            var parts = new List<string>();
            foreach (string l in lines) { string t = l.Trim(); if (t.Length > 0) parts.Add(t); }
            string one = string.Join(" ", parts);
            return tail && one.Length > 0 ? one + nl : one;
        }

        /// <summary>Drops the lines that are empty or hold only blanks.</summary>
        public static string RemoveEmpty(string text)
        {
            string nl;
            bool tail;
            List<string> lines = Split(text, out nl, out tail);
            lines.RemoveAll(l => l.Trim().Length == 0);
            return Glue(lines, nl, tail);
        }

        /// <summary>
        /// Lines from A to Z as people read them: small and capital letters alike, accents in their place, numbers by
        /// their value ("item 2" before "item 10"). Lines that are the same keep their order; empty lines go last.
        /// </summary>
        public static string SortLines(string text, CultureInfo culture)
        {
            string nl;
            bool tail;
            List<string> lines = Split(text, out nl, out tail);
            var order = new List<KeyValuePair<int, string>>();
            for (int i = 0; i < lines.Count; i++) order.Add(new KeyValuePair<int, string>(i, lines[i]));
            CompareInfo ci = culture.CompareInfo;
            order.Sort((a, b) =>
            {
                bool ea = a.Value.Trim().Length == 0, eb = b.Value.Trim().Length == 0;
                int r = ea != eb ? (ea ? 1 : -1) : Natural(a.Value, b.Value, ci);
                return r != 0 ? r : a.Key.CompareTo(b.Key);
            });
            var sorted = new List<string>();
            foreach (KeyValuePair<int, string> kv in order) sorted.Add(kv.Value);
            return Glue(sorted, nl, tail);
        }

        /// <summary>Keeps the first of lines that say the same (blanks at the ends do not count); empty lines all stay.</summary>
        public static string RemoveRepeated(string text)
        {
            string nl;
            bool tail;
            List<string> lines = Split(text, out nl, out tail);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var keep = new List<string>();
            foreach (string l in lines)
            {
                string t = l.Trim();
                if (t.Length == 0 || seen.Add(t)) keep.Add(l);
            }
            return Glue(keep, nl, tail);
        }

        /// <summary>Compares two lines, numbers by their value and the rest as words.</summary>
        public static int Natural(string a, string b, CompareInfo ci)
        {
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                bool da = char.IsDigit(a[i]) && a[i] < 128, db = char.IsDigit(b[j]) && b[j] < 128;
                int si = i, sj = j;
                if (da && db)
                {
                    while (i < a.Length && char.IsDigit(a[i]) && a[i] < 128) i++;
                    while (j < b.Length && char.IsDigit(b[j]) && b[j] < 128) j++;
                    string na = a.Substring(si, i - si).TrimStart('0'), nb = b.Substring(sj, j - sj).TrimStart('0');
                    if (na.Length != nb.Length) return na.Length < nb.Length ? -1 : 1;
                    int n = string.CompareOrdinal(na, nb);
                    if (n != 0) return n;
                    continue;
                }
                while (i < a.Length && !(char.IsDigit(a[i]) && a[i] < 128)) i++;
                while (j < b.Length && !(char.IsDigit(b[j]) && b[j] < 128)) j++;
                int r = ci.Compare(a.Substring(si, i - si), b.Substring(sj, j - sj), CompareOptions.IgnoreCase);
                if (r != 0) return r;
            }
            if (i < a.Length) return 1;
            if (j < b.Length) return -1;
            return ci.Compare(a, b, CompareOptions.None);
        }

        /// <summary>The lines of a text, without their line breaks. <paramref name="nl"/> is the text's own line break.</summary>
        private static List<string> Split(string text, out string nl, out bool tail)
        {
            var lines = new List<string>();
            nl = null;
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c != '\r' && c != '\n') continue;
                string br = c == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? "\r\n" : c.ToString();
                if (nl == null) nl = br;
                lines.Add(text.Substring(start, i - start));
                i += br.Length - 1;
                start = i + 1;
            }
            tail = nl != null && start == text.Length;
            if (!tail) lines.Add(text.Substring(start));
            if (nl == null) nl = "\r\n";
            return lines;
        }

        private static string Glue(List<string> lines, string nl, bool tail)
        {
            string s = string.Join(nl, lines);
            return tail && lines.Count > 0 ? s + nl : s;
        }

        private static string Squeeze(string line)
        {
            var sb = new StringBuilder(line.Length);
            bool gap = false;
            foreach (char c in line)
            {
                if (char.IsWhiteSpace(c)) { gap = true; continue; }
                if (gap && sb.Length > 0) sb.Append(' ');
                gap = false;
                sb.Append(c);
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------ counting

        /// <summary>Lines: none for an empty text; a closing line break does not start one more.</summary>
        public static int LineCount(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            string nl;
            bool tail;
            return Split(text, out nl, out tail).Count;
        }

        /// <summary>"182 words · 1,034 characters · 12 lines" (words and characters counted as under the note).</summary>
        public static string CountLine(string text)
        {
            int w = NoteCount.Words(text), c = NoteCount.Characters(text), l = LineCount(text);
            return Count(w, "word") + " · " + Count(c, "character") + " · " + Count(l, "line");
        }

        private static string Count(int n, string word) { return n.ToString("N0", CultureInfo.InvariantCulture) + " " + word + (n == 1 ? "" : "s"); }
    }
}
