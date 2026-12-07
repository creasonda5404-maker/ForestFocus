using System;
using System.Collections.Generic;
using System.Text;

namespace ForestFocus.Core
{
    public enum PinResult { Added, Already, Full, TooLong, Empty }

    /// <summary>
    /// The copied texts the owner chose to keep. They sit on top of the list, in the order they were pinned, and
    /// survive "Forget all" and a restart. At most 30, each at most 4000 letters.
    /// </summary>
    public sealed class ClipPins
    {
        public const int Max = 30, MaxLetters = 4000;
        private const string Header = "FFPINS1";
        private readonly List<string> _items = new List<string>();

        public IList<string> Items { get { return _items.AsReadOnly(); } }
        public int Count { get { return _items.Count; } }

        public bool Has(string text) { return text != null && _items.Contains(text); }

        /// <summary>What <see cref="Add"/> would answer, without changing anything.</summary>
        public PinResult Check(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return PinResult.Empty;
            if (text.Length > MaxLetters) return PinResult.TooLong;
            if (_items.Contains(text)) return PinResult.Already;
            return _items.Count >= Max ? PinResult.Full : PinResult.Added;
        }

        public PinResult Add(string text)
        {
            PinResult r = Check(text);
            if (r == PinResult.Added) _items.Add(text);
            return r;
        }

        public bool Remove(string text) { return text != null && _items.Remove(text); }

        /// <summary>Takes out every pin that says the same once the blanks around it are gone. True = something went.</summary>
        public bool Forget(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim();
            return _items.RemoveAll(x => x.Trim() == t) > 0;
        }

        /// <summary>The pins as bytes for the store (they are protected by Windows before they reach the disk).</summary>
        public byte[] Pack()
        {
            var sb = new StringBuilder(Header).Append('\n');
            foreach (string s in _items) sb.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(s))).Append('\n');
            return Encoding.ASCII.GetBytes(sb.ToString());
        }

        /// <summary>Reads a store back. A damaged one gives the pins that can still be read, or none; it never throws.</summary>
        public static ClipPins Unpack(byte[] bytes)
        {
            var pins = new ClipPins();
            if (bytes == null || bytes.Length == 0) return pins;
            string[] lines = Encoding.ASCII.GetString(bytes).Split('\n');
            if (lines[0] != Header) return pins;
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                try { pins.Add(new UTF8Encoding(false, true).GetString(Convert.FromBase64String(lines[i]))); }
                catch (FormatException) { }
                catch (ArgumentException) { }
            }
            return pins;
        }
    }

    /// <summary>One line of the Clipboard view.</summary>
    public sealed class ClipRow
    {
        public string Text = "";
        public bool Pinned;
        public DateTime AtUtc;
    }

    /// <summary>What the Clipboard view lists, the search, and the highlight the arrow keys move.</summary>
    public static class ClipRows
    {
        /// <summary>The pins that match, in their order, then the copied texts that match and are not pinned.</summary>
        public static List<ClipRow> Build(IList<string> pins, IList<ClipRow> history, string query)
        {
            var rows = new List<ClipRow>();
            var pinned = new HashSet<string>(StringComparer.Ordinal);
            if (pins != null)
                foreach (string p in pins)
                {
                    if (string.IsNullOrEmpty(p) || !pinned.Add(p)) continue;
                    if (Matches(p, query)) rows.Add(new ClipRow { Text = p, Pinned = true });
                }
            if (history != null)
                foreach (ClipRow h in history)
                    if (h != null && !string.IsNullOrEmpty(h.Text) && !pinned.Contains(h.Text) && Matches(h.Text, query))
                        rows.Add(new ClipRow { Text = h.Text, AtUtc = h.AtUtc });
            return rows;
        }

        /// <summary>True when the text holds every word of the search, in any order, large or small letters alike.</summary>
        public static bool Matches(string text, string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return true;
            if (string.IsNullOrEmpty(text)) return false;
            foreach (string word in query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                if (text.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0) return false;
            return true;
        }

        /// <summary>The highlighted row after an arrow key (-1 = none). It stops at both ends.</summary>
        public static int Move(int index, int count, int delta)
        {
            if (count <= 0) return -1;
            if (index < 0) return delta >= 0 ? 0 : count - 1;
            return Math.Max(0, Math.Min(count - 1, index + delta));
        }

        /// <summary>The highlight after the list or the search changed: the first match while searching, else none.</summary>
        public static int Start(string query, int count)
        {
            return count > 0 && !string.IsNullOrWhiteSpace(query) ? 0 : -1;
        }
    }

    /// <summary>How a QR code is drawn: dark modules on a light square with a quiet zone, in every style.</summary>
    public static class QrInk
    {
        /// <summary>Empty modules around the code on every side, as the standard asks.</summary>
        public const int QuietZone = 4;

        /// <summary>The lighter of two colours ("#RRGGBB") becomes the square, the darker one the modules.</summary>
        public static void Pick(string a, string b, out string light, out string dark)
        {
            bool aLighter = Looks.Luminance(a) >= Looks.Luminance(b);
            light = aLighter ? a : b;
            dark = aLighter ? b : a;
        }

        /// <summary>Pixels per module for a code this many modules wide: 3 to 6, so the square is about 200 px or less.</summary>
        public static int ModulePx(int modules)
        {
            int px = 200 / Math.Max(1, modules + 2 * QuietZone);
            return px < 3 ? 3 : (px > 6 ? 6 : px);
        }
    }
}
