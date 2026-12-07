using System;
using System.Collections.Generic;

namespace ForestFocus.Core
{
    /// <summary>
    /// A short note that pops out of the island: an icon, a title and one line (a low battery, a calendar reminder,
    /// an automation's message).
    /// </summary>
    public sealed class IslandNote
    {
        public string Glyph = "";          // an icon from the app's icon font
        public bool Attention;             // gold instead of the accent
        public string Title = "";
        public string Line = "";
        public string Short = "";          // a few words for the combined card ("Mouse 12%"); the title when empty
        public double Seconds = 5;         // how long it stays
        public double Level = -1;          // 0..1 fills the ring to that level (a battery); -1 = a full ring
        public string Key = "";            // a waiting note with the same key is replaced by a newer one ("" = never)
        public DateTime UntilUtc = DateTime.MinValue; // not shown after this moment; MinValue = two hours from when it was added

        /// <summary>
        /// Asked just before a note that had to wait is shown: is it still true? It may bring its words up to date
        /// (a battery level changes). False drops the note. Null = always true.
        /// </summary>
        public Func<IslandNote, bool> StillTrue;

        /// <summary>
        /// Stays until it is answered: it does not close by itself, and it comes back when something else (an eye
        /// break, another card) pushes it away. With buttons, only a button answers it; without, a click on the card.
        /// </summary>
        public bool Sticky;
        /// <summary>Up to two small buttons under the text ("Again", "Done"). "" = no such button.</summary>
        public string Action1 = "", Action2 = "";
        /// <summary>The first button's tooltip ("" = none): the whole text the card had to shorten (a long file name).</summary>
        public string Tip = "";
        /// <summary>
        /// Called once when the card was answered: 1 or 2 = that button, 0 = it closed without one (a click on the
        /// card, or its time ran out). Not called for a note that never made it to the screen.
        /// </summary>
        public Action<int> Answer;
        /// <summary>Called when the card is put on screen (each time, also when it comes back).</summary>
        public Action Shown;

        public bool HasActions { get { return !string.IsNullOrEmpty(Action1) || !string.IsNullOrEmpty(Action2); } }
        /// <summary>True for a note that must be shown as it is, never folded into the combined card.</summary>
        public bool Alone { get { return Sticky || HasActions; } }
    }

    /// <summary>
    /// Notes wait here while they must not be shown (a game in front, the PC locked, an eye break, another note on
    /// screen). When the way is free, one waiting note is shown as it is; several become one card, so the end of a
    /// match is not followed by a row of cards.
    /// </summary>
    public sealed class NoteQueue
    {
        public const int Max = 6;
        public const string ManyTitle = "While you were away";
        public const string ManyGlyph = ""; // a bell

        private sealed class Waiting { public IslandNote Note; public DateTime AddedUtc; }

        private readonly List<Waiting> _waiting = new List<Waiting>();
        private DateTime _freeUtc = DateTime.MinValue; // the note on screen is done at this moment

        public int Count { get { return _waiting.Count; } }

        /// <summary>True when a call to Next could have something to do (cheap; for the caller's timer).</summary>
        public bool Any { get { return _waiting.Count > 0; } }

        public void Add(IslandNote note, DateTime nowUtc)
        {
            if (note == null || string.IsNullOrEmpty(note.Title)) return;
            if (note.UntilUtc == DateTime.MinValue) note.UntilUtc = note.Sticky ? DateTime.MaxValue : nowUtc.AddHours(2);
            if (!string.IsNullOrEmpty(note.Key)) _waiting.RemoveAll(w => w.Note.Key == note.Key);
            _waiting.Add(new Waiting { Note = note, AddedUtc = nowUtc });
            while (_waiting.Count > Max)
            {
                // the oldest goes, but one that stays until it is answered only when nothing else is left to drop
                int drop = _waiting.FindIndex(w => !w.Note.Sticky);
                _waiting.RemoveAt(drop < 0 ? 0 : drop);
            }
        }

        /// <summary>Forgets every waiting note with this key (the thing it was about is over).</summary>
        public void Drop(string key)
        {
            if (!string.IsNullOrEmpty(key)) _waiting.RemoveAll(w => w.Note.Key == key);
        }

        public void Clear() { _waiting.Clear(); }

        /// <summary>True when a waiting note has waited at least this long (nothing waiting: false).</summary>
        public bool WaitedAtLeast(DateTime nowUtc, double seconds)
        {
            foreach (Waiting w in _waiting) if ((nowUtc - w.AddedUtc).TotalSeconds >= seconds) return true;
            return false;
        }

        /// <summary>
        /// The note to show now, or null. <paramref name="free"/> = nothing stands in the way (no game in front, not
        /// locked, no eye break, an island is visible). Notes that came in the same moment as the call are shown as
        /// they are; ones that had to wait are checked first, and several are combined.
        /// </summary>
        public IslandNote Next(DateTime nowUtc, bool free)
        {
            if (_waiting.Count == 0) return null;
            _waiting.RemoveAll(w => nowUtc > w.Note.UntilUtc);
            if (!free || nowUtc < _freeUtc || _waiting.Count == 0) return null;

            var ready = new List<IslandNote>();
            foreach (Waiting w in _waiting)
            {
                bool waited = (nowUtc - w.AddedUtc).TotalSeconds >= 1;
                bool ok = true;
                if (waited && w.Note.StillTrue != null)
                {
                    try { ok = w.Note.StillTrue(w.Note); } catch (Exception) { ok = false; }
                }
                if (ok && !string.IsNullOrEmpty(w.Note.Title)) ready.Add(w.Note);
            }
            // a note with buttons, or one that stays, is shown as it is and by itself; the others keep waiting for their turn
            IslandNote alone = ready.Find(n => n.Alone);
            if (alone == null) _waiting.Clear();
            else _waiting.RemoveAll(w => w.Note == alone || !ready.Contains(w.Note));
            if (ready.Count == 0) return null;

            IslandNote show = alone ?? (ready.Count == 1 ? ready[0] : Combine(ready));
            if (show.Seconds < 2) show.Seconds = 2;
            if (show.Seconds > 20) show.Seconds = 20;
            _freeUtc = nowUtc.AddSeconds((show.Sticky ? 0 : show.Seconds) + 0.8); // one that stays is over when it is answered, not after a time
            return show;
        }

        private static IslandNote Combine(List<IslandNote> notes)
        {
            var parts = new List<string>();
            bool attention = false;
            foreach (IslandNote n in notes)
            {
                attention |= n.Attention;
                string s = string.IsNullOrEmpty(n.Short) ? n.Title : n.Short;
                if (parts.Count < 2) parts.Add(Clip(s, 26));
            }
            string line = string.Join(" · ", parts.ToArray());
            if (notes.Count > 2) line += " · +" + (notes.Count - 2) + " more";
            return new IslandNote { Glyph = ManyGlyph, Attention = attention, Title = ManyTitle, Line = line, Seconds = 7 };
        }

        private static string Clip(string s, int max)
        {
            if (s == null) return "";
            s = s.Trim();
            return s.Length <= max ? s : s.Substring(0, max - 1).TrimEnd() + "…";
        }
    }
}
