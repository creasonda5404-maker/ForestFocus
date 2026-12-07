using System;
using System.Globalization;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        /// <summary>Unit tests of: the text tools of the notes (letter case, line tools, the count line).</summary>
        private static void TextToolsTests()
        {
            Console.WriteLine("Text tools");
            CultureInfo en = CultureInfo.GetCultureInfo("en-US");
            CultureInfo tr = CultureInfo.GetCultureInfo("tr-TR");
            Func<TextTool, string, string> A = (t, s) => TextTools.Apply(t, s, en);

            Run("text tools: every tool leaves an empty text empty", () =>
            {
                foreach (TextTool t in TextTools.CaseTools) Eq(A(t, ""), "", TextTools.Label(t) + " of nothing");
                foreach (TextTool t in TextTools.LineTools) Eq(A(t, ""), "", TextTools.Label(t) + " of nothing");
                Eq(TextTools.Apply(TextTool.Upper, null, en), "", "null is treated as empty");
                Eq(TextTools.CaseTools.Length + TextTools.LineTools.Length, 9, "nine tools");
            });

            Run("text tools: labels", () =>
            {
                Eq(TextTools.Label(TextTool.Upper), "UPPER CASE", "upper");
                Eq(TextTools.Label(TextTool.Lower), "lower case", "lower");
                Eq(TextTools.Label(TextTool.Title), "Title Case", "title");
                Eq(TextTools.Label(TextTool.Sentence), "Sentence case", "sentence");
                Eq(TextTools.Label(TextTool.SortLines), "Sort lines A–Z", "sort");
                Eq(TextTools.Label(TextTool.RemoveRepeated), "Remove repeated lines", "repeats");
            });

            Run("text tools: upper and lower case, with accents and numbers", () =>
            {
                Eq(A(TextTool.Upper, "café au lait 3x"), "CAFÉ AU LAIT 3X", "upper with an accent and numbers");
                Eq(A(TextTool.Lower, "CAFÉ AU LAIT 3X"), "café au lait 3x", "lower with an accent and numbers");
                Eq(A(TextTool.Upper, "straße"), "STRAßE", "ß has no single capital: it stays (no length change)");
                Eq(A(TextTool.Lower, "İSTANBUL"), "istanbul", "the dotted capital I in English");
                Eq(TextTools.Apply(TextTool.Lower, "İSTANBUL", tr), "istanbul", "the dotted capital I in Turkish");
                Eq(TextTools.Apply(TextTool.Upper, "istanbul", tr), "İSTANBUL", "Turkish: i becomes the dotted capital");
                Eq(A(TextTool.Upper, "a\r\nb\r\n"), "A\r\nB\r\n", "Windows line breaks stay");
                Eq(A(TextTool.Upper, "12 + 30 = 42"), "12 + 30 = 42", "numbers and signs stay");
            });

            Run("text tools: Title Case", () =>
            {
                Eq(A(TextTool.Title, "the QUICK brown fox"), "The Quick Brown Fox", "each word");
                Eq(A(TextTool.Title, "don't stop"), "Don't Stop", "an apostrophe stays inside the word");
                Eq(A(TextTool.Title, "rock’n roll"), "Rock’n Roll", "a curly apostrophe too");
                Eq(A(TextTool.Title, "3rd place"), "3rd Place", "a number in front keeps the letter small");
                Eq(A(TextTool.Title, "well-known élan"), "Well-Known Élan", "a dash starts a word; accents");
                Eq(A(TextTool.Title, "one\ntwo\n"), "One\nTwo\n", "each line, its breaks kept");
                Eq(A(TextTool.Title, "straße ist gut"), "Straße Ist Gut", "ß inside a word stays");
            });

            Run("text tools: Sentence case", () =>
            {
                Eq(A(TextTool.Sentence, "HELLO THERE. HOW ARE YOU? FINE!"), "Hello there. How are you? Fine!", "after . ? and !");
                Eq(A(TextTool.Sentence, "first line\r\nsecond line\r\n"), "First line\r\nSecond line\r\n", "each line, Windows breaks kept");
                Eq(A(TextTool.Sentence, "- buy milk\n- call mum"), "- Buy milk\n- Call mum", "list lines");
                Eq(A(TextTool.Sentence, "3 FOCUS SESSIONS"), "3 focus sessions", "a line starting with a number");
                Eq(A(TextTool.Sentence, "1. read notes"), "1. Read notes", "a numbered line");
                Eq(A(TextTool.Sentence, "today i think i'm ready"), "Today I think I'm ready", "a lone i");
                Eq(A(TextTool.Sentence, "version 2.5 is out"), "Version 2.5 is out", "a point inside a number is no end");
                Eq(A(TextTool.Sentence, "ÉCOLE. ÉTÉ"), "École. Été", "accented capitals");
            });

            Run("text tools: Trim spaces", () =>
            {
                Eq(A(TextTool.TrimSpaces, "  a   b  "), "a b", "one line");
                Eq(A(TextTool.TrimSpaces, " a \r\n\t b\t\tc \r\n"), "a\r\nb c\r\n", "Windows breaks and the closing break stay");
                Eq(A(TextTool.TrimSpaces, "a\n  \nb"), "a\n\nb", "a line of blanks becomes empty, not removed");
                Eq(A(TextTool.TrimSpaces, "x"), "x", "nothing to trim");
            });

            Run("text tools: Join lines", () =>
            {
                Eq(A(TextTool.JoinLines, "a\r\nb\r\n\r\n c "), "a b c", "one space between, empty lines out");
                Eq(A(TextTool.JoinLines, "a\nb\n"), "a b\n", "the closing break stays");
                Eq(A(TextTool.JoinLines, "one line"), "one line", "one line");
                Eq(A(TextTool.JoinLines, "\r\n\r\n"), "", "only breaks: nothing left");
            });

            Run("text tools: Remove empty lines", () =>
            {
                Eq(A(TextTool.RemoveEmpty, "a\r\n\r\n  \r\nb\r\n"), "a\r\nb\r\n", "empty and blank lines out, breaks kept");
                Eq(A(TextTool.RemoveEmpty, "a\n\nb"), "a\nb", "no closing break stays none");
                Eq(A(TextTool.RemoveEmpty, "only"), "only", "one line");
                Eq(A(TextTool.RemoveEmpty, "\n"), "", "a lone break");
            });

            Run("text tools: Sort lines A-Z", () =>
            {
                Eq(A(TextTool.SortLines, "banana\r\napple\r\nCherry\r\n"), "apple\r\nbanana\r\nCherry\r\n", "small and capital letters alike, breaks kept");
                Eq(A(TextTool.SortLines, "item 10\nitem 2\nitem 1"), "item 1\nitem 2\nitem 10", "numbers by their value");
                Eq(A(TextTool.SortLines, "b\n\na"), "a\nb\n", "empty lines go last");
                Eq(A(TextTool.SortLines, "Émile\nzoe\nEmma"), "Émile\nEmma\nzoe", "accents sort with their letter");
                Eq(A(TextTool.SortLines, "x\nx\na"), "a\nx\nx", "the same lines stay together");
                Eq(A(TextTool.SortLines, "single"), "single", "one line");
                Check(TextTools.Natural("a2", "a10", en.CompareInfo) < 0, "2 before 10");
                Check(TextTools.Natural("a010", "a9", en.CompareInfo) > 0, "a leading zero does not change the value (10 after 9)");
            });

            Run("text tools: Remove repeated lines", () =>
            {
                Eq(A(TextTool.RemoveRepeated, "milk\r\neggs\r\nmilk \r\nbread\r\n"), "milk\r\neggs\r\nbread\r\n", "the first stays, blanks at the ends do not count");
                Eq(A(TextTool.RemoveRepeated, "a\n\nb\n\na"), "a\n\nb\n", "empty lines all stay");
                Eq(A(TextTool.RemoveRepeated, "Milk\nmilk"), "Milk\nmilk", "a different letter case is a different line");
                Eq(A(TextTool.RemoveRepeated, "once"), "once", "one line");
            });

            Run("text tools: lines and the count line", () =>
            {
                Eq(TextTools.LineCount(""), 0, "no lines in nothing");
                Eq(TextTools.LineCount("a"), 1, "one");
                Eq(TextTools.LineCount("a\r\nb"), 2, "two");
                Eq(TextTools.LineCount("a\r\nb\r\n"), 2, "a closing break is no extra line");
                Eq(TextTools.LineCount("a\n\n"), 2, "an empty line after a");
                Eq(TextTools.CountLine(""), "0 words · 0 characters · 0 lines", "empty");
                Eq(TextTools.CountLine("Hi"), "1 word · 2 characters · 1 line", "one of each, singular");
                Eq(TextTools.CountLine("one two\r\nthree"), "3 words · 12 characters · 2 lines", "line breaks are no characters");
                string big = new string('x', 1034);
                Eq(TextTools.CountLine(big), "1 word · 1,034 characters · 1 line", "a thousands separator");
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < 1200; i++) sb.Append("w ");
                Check(TextTools.CountLine(sb.ToString()).StartsWith("1,200 words", StringComparison.Ordinal), "1,200 words");
            });

            Run("text tools: emoji (surrogate pairs) are never split", () =>
            {
                Func<string, bool> whole = s =>
                {
                    for (int i = 0; i < s.Length; i++)
                    {
                        if (char.IsHighSurrogate(s[i])) { if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1])) return false; i++; }
                        else if (char.IsLowSurrogate(s[i])) return false;
                    }
                    return true;
                };
                string emo = "ok \U0001F600 go\r\n\U0001F44D\U0001F3FD yes\r\n";
                foreach (TextTool t in TextTools.CaseTools) Check(whole(A(t, emo)) && A(t, emo).Contains("\U0001F600") && A(t, emo).Contains("\U0001F44D\U0001F3FD"), TextTools.Label(t) + ": emoji intact");
                foreach (TextTool t in TextTools.LineTools) Check(whole(A(t, emo)) && A(t, emo).Contains("\U0001F600") && A(t, emo).Contains("\U0001F44D\U0001F3FD"), TextTools.Label(t) + ": emoji intact");
                Eq(A(TextTool.Upper, emo), "OK \U0001F600 GO\r\n\U0001F44D\U0001F3FD YES\r\n", "upper case around emoji");
                Eq(A(TextTool.Title, emo), "Ok \U0001F600 Go\r\n\U0001F44D\U0001F3FD Yes\r\n", "title case: the word after an emoji starts with a capital");
                Eq(A(TextTool.Sentence, emo), "Ok \U0001F600 go\r\n\U0001F44D\U0001F3FD Yes\r\n", "sentence case: a line that starts with an emoji capitalizes its first word");
                Eq(A(TextTool.JoinLines, emo), "ok \U0001F600 go \U0001F44D\U0001F3FD yes\r\n", "join lines keeps the emoji and the closing Windows break");
                Eq(TextTools.CountLine("\U0001F600\U0001F600"), "0 words · 2 characters · 1 line", "an emoji is one character, as under the note");
            });

            Run("text tools: Turkish letters in Title Case and Sentence case", () =>
            {
                Eq(TextTools.Apply(TextTool.Title, "istanbul ılık İZMİR", tr), "İstanbul Ilık İzmir", "dotted and dotless i keep their own capitals");
                Eq(TextTools.Apply(TextTool.Sentence, "İSTANBUL GÜZEL. IŞIK VAR", tr), "İstanbul güzel. Işık var", "Turkish sentence case");
                Eq(TextTools.Apply(TextTool.Upper, "ılık", tr), "ILIK", "dotless i up");
                Eq(A(TextTool.Title, "ÉCOLE ß ÉTÉ"), "École ß Été", "a lone ß has no single capital and stays");
            });

            Run("text tools: the line order is consistent (a sort can never fail)", () =>
            {
                string[] bits = { "a", "B", "é", "E", "1", "01", "10", "2", " ", "-", "­", "‍", "\U0001F600", "ß", "İ", "z", "Z9", "0" };
                var rnd = new Random(20261205);
                var lines = new System.Collections.Generic.List<string>();
                for (int n = 0; n < 60; n++)
                {
                    var b = new System.Text.StringBuilder();
                    int len = rnd.Next(0, 5);
                    for (int k = 0; k < len; k++) b.Append(bits[rnd.Next(bits.Length)]);
                    lines.Add(b.ToString());
                }
                CompareInfo ci = en.CompareInfo;
                int bad = 0;
                foreach (string x in lines)
                {
                    if (TextTools.Natural(x, x, ci) != 0) bad++;
                    foreach (string y in lines)
                    {
                        int xy = Math.Sign(TextTools.Natural(x, y, ci)), yx = Math.Sign(TextTools.Natural(y, x, ci));
                        if (xy != -yx) bad++;
                        if (xy > 0) continue;
                        foreach (string z in lines) if (Math.Sign(TextTools.Natural(y, z, ci)) <= 0 && TextTools.Natural(x, z, ci) > 0) bad++;
                    }
                }
                Eq(bad, 0, "every pair answers both ways alike and the order is transitive");
                string sorted = A(TextTool.SortLines, string.Join("\r\n", lines));
                string[] back = sorted.Split(new[] { "\r\n" }, StringSplitOptions.None);
                Eq(back.Length, lines.Count, "no line lost");
                bool inOrder = true;
                for (int i = 1; i < back.Length; i++)
                {
                    bool e0 = back[i - 1].Trim().Length == 0, e1 = back[i].Trim().Length == 0;
                    if (e0 && !e1) inOrder = false;
                    else if (e0 == e1 && TextTools.Natural(back[i - 1], back[i], ci) > 0) inOrder = false;
                }
                Check(inOrder, "the result is in order, empty lines last");
            });
        }
    }
}
