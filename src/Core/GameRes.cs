using System;
using System.Collections.Generic;
using System.Globalization;

namespace ForestFocus.Core
{
    /// <summary>One resolution the Game tab offers: "Default" is the screen's own size, the others are stretched.</summary>
    public sealed class ResChoice
    {
        public readonly string Name;
        public readonly int Width, Height;

        public ResChoice(string name, int width, int height)
        {
            Name = name;
            Width = width;
            Height = height;
        }

        /// <summary>"1680 × 1050"</summary>
        public string Size { get { return Width.ToString(CultureInfo.InvariantCulture) + " × " + Height.ToString(CultureInfo.InvariantCulture); } }

        /// <summary>How much wider people look when this fills a screen of the given size, in whole percent (0 = not stretched).</summary>
        public int WiderPercent(int screenW, int screenH)
        {
            if (Width <= 0 || Height <= 0 || screenW <= 0 || screenH <= 0) return 0;
            double p = ((double)screenW / screenH) / ((double)Width / Height) * 100.0 - 100.0;
            return Math.Max(0, (int)Math.Round(p));
        }

        public bool Same(int w, int h) { return Width == w && Height == h; }
    }

    /// <summary>
    /// The Game tab's resolution switch for Fortnite: which sizes to offer, and the change to Fortnite's own settings
    /// file (GameUserSettings.ini). Pure text in, text out; the caller reads and writes the file, and only while the
    /// game is closed (Fortnite writes the file again when it exits).
    /// </summary>
    public static class GameRes
    {
        public const string Section = "[/Script/FortniteGame.FortGameUserSettings]";
        public const int Fullscreen = 0, WindowedFullscreen = 1, Windowed = 2;

        // stretched sizes, mildest first; each is offered only when the screen can show it (at full refresh rate)
        private static readonly int[][] Stretched = { new[] { 1680, 1050 }, new[] { 1440, 1080 }, new[] { 1280, 1024 } };
        private static readonly string[] StretchedNames = { "Light stretch", "True stretch", "Max stretch" };
        public const int LaptopW = 2560, LaptopH = 1600;
        public const string LaptopName = "Laptop res";

        private static readonly string[] WidthKeys = { "ResolutionSizeX", "LastUserConfirmedResolutionSizeX", "DesiredScreenWidth", "LastUserConfirmedDesiredScreenWidth" };
        private static readonly string[] HeightKeys = { "ResolutionSizeY", "LastUserConfirmedResolutionSizeY", "DesiredScreenHeight", "LastUserConfirmedDesiredScreenHeight" };
        private static readonly string[] ModeKeys = { "FullscreenMode", "LastConfirmedFullscreenMode", "PreferredFullscreenMode" };

        /// <summary>
        /// The choices for a screen of the given size: Default (the screen's own size) first, then each stretched size
        /// that is narrower than the screen, not taller, and in <paramref name="modes"/> ("1680x1050"; null = all).
        /// </summary>
        public static List<ResChoice> Choices(int screenW, int screenH, ICollection<string> modes)
        {
            var list = new List<ResChoice>();
            if (screenW <= 0 || screenH <= 0) return list;
            list.Add(new ResChoice("Default", screenW, screenH));
            for (int i = 0; i < Stretched.Length; i++)
            {
                int w = Stretched[i][0], h = Stretched[i][1];
                if (h > screenH || (double)w / h >= (double)screenW / screenH - 0.01) continue;
                if (modes != null && !modes.Contains(w.ToString(CultureInfo.InvariantCulture) + "x" + h.ToString(CultureInfo.InvariantCulture))) continue;
                list.Add(new ResChoice(StretchedNames[i], w, h));
            }
            // the owner's laptop size: always offered and pickable (owner's choice), even on a screen that can't show it
            if (!(screenW == LaptopW && screenH == LaptopH)) list.Add(new ResChoice(LaptopName, LaptopW, LaptopH));
            return list;
        }

        /// <summary>The choice with this size, or null.</summary>
        public static ResChoice Find(IList<ResChoice> choices, int w, int h)
        {
            if (choices == null) return null;
            foreach (ResChoice c in choices) if (c.Same(w, h)) return c;
            return null;
        }

        /// <summary>
        /// The screen's own size from Windows' list of modes ({width, height, hz} each): the largest one, at the
        /// highest refresh rate it has. Used instead of the desktop's size, because the desktop itself may be stretched.
        /// </summary>
        public static bool PickNative(IList<int[]> modes, out int width, out int height, out int hz)
        {
            width = height = hz = 0;
            if (modes == null) return false;
            foreach (int[] m in modes)
            {
                if (m == null || m.Length < 3 || m[0] <= 0 || m[1] <= 0) continue;
                long area = (long)m[0] * m[1], best = (long)width * height;
                if (area > best || (area == best && m[0] > width)) { width = m[0]; height = m[1]; hz = m[2]; }
                else if (m[0] == width && m[1] == height && m[2] > hz) hz = m[2];
            }
            return width > 0;
        }

        /// <summary>The sizes ("1680x1050") Windows can show at (about) the given refresh rate.</summary>
        public static HashSet<string> SizesAt(IList<int[]> modes, int hz)
        {
            var s = new HashSet<string>(StringComparer.Ordinal);
            if (modes == null) return s;
            foreach (int[] m in modes)
                if (m != null && m.Length >= 3 && m[2] + 1 >= hz)
                    s.Add(m[0].ToString(CultureInfo.InvariantCulture) + "x" + m[1].ToString(CultureInfo.InvariantCulture));
            return s;
        }

        /// <summary>The highest refresh rate this size has, not above <paramref name="maxHz"/> (0 = not in the list).</summary>
        public static int BestHz(IList<int[]> modes, int width, int height, int maxHz)
        {
            int best = 0;
            if (modes == null) return 0;
            foreach (int[] m in modes)
                if (m != null && m.Length >= 3 && m[0] == width && m[1] == height && m[2] > best && (maxHz <= 0 || m[2] <= maxHz)) best = m[2];
            return best;
        }

        /// <summary>
        /// "Stretch the whole PC": the size Windows should run at so a game in Fullscreen never changes the screen's
        /// mode. The size Fortnite will use (a waiting pick first); the screen's own size when that is Default or unknown.
        /// </summary>
        public static ResChoice PcTarget(ResChoice pending, bool known, int gameW, int gameH, int nativeW, int nativeH)
        {
            if (pending != null) return pending;
            if (known && gameW > 0 && gameH > 0 && gameW <= nativeW && gameH <= nativeH) return new ResChoice("", gameW, gameH);
            return new ResChoice("Default", nativeW, nativeH);
        }

        /// <summary>
        /// What Fortnite will start with: its resolution and window mode (0 Fullscreen, 1 Windowed fullscreen,
        /// 2 Windowed; 1 when the file does not say). False when the file has no resolution in its section.
        /// </summary>
        public static bool Read(string ini, out int width, out int height, out int mode)
        {
            width = height = 0;
            mode = WindowedFullscreen;
            if (ini == null) return false;
            List<string> lines; string nl; int start, end;
            if (!Locate(ini, out lines, out nl, out start, out end)) return false;
            int v;
            if (TryInt(lines, start, end, "ResolutionSizeX", out v)) width = v;
            if (TryInt(lines, start, end, "ResolutionSizeY", out v)) height = v;
            if (TryInt(lines, start, end, "FullscreenMode", out v)) mode = v;
            else if (TryInt(lines, start, end, "PreferredFullscreenMode", out v)) mode = v;
            return width > 0 && height > 0;
        }

        /// <summary>
        /// The file with the new size in all four width/height pairs Fortnite keeps, and Fullscreen (a stretched picture
        /// needs Fullscreen; Windowed fullscreen always draws at the desktop's size). Every other line, and the line
        /// endings, stay as they were; a key the section lacks is added at its end. Null when the file has no Fortnite
        /// section or the size is not sensible.
        /// </summary>
        public static string Apply(string ini, int width, int height)
        {
            if (ini == null || width < 640 || height < 480 || width > 16384 || height > 16384) return null;
            List<string> lines; string nl; int start, end;
            if (!Locate(ini, out lines, out nl, out start, out end)) return null;
            string w = width.ToString(CultureInfo.InvariantCulture), h = height.ToString(CultureInfo.InvariantCulture);
            foreach (string k in WidthKeys) Set(lines, start, ref end, k, w);
            foreach (string k in HeightKeys) Set(lines, start, ref end, k, h);
            foreach (string k in ModeKeys) Set(lines, start, ref end, k, Fullscreen.ToString(CultureInfo.InvariantCulture));
            return string.Join(nl, lines.ToArray());
        }

        /// <summary>Splits the file and finds the Fortnite section: its header line and the first line after it.</summary>
        private static bool Locate(string ini, out List<string> lines, out string nl, out int start, out int end)
        {
            nl = ini.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            lines = new List<string>(ini.Split(new[] { nl }, StringSplitOptions.None));
            start = -1;
            end = -1;
            for (int i = 0; i < lines.Count; i++)
                if (lines[i].Trim() == Section) { start = i; break; }
            if (start < 0) return false;
            end = start + 1;
            while (end < lines.Count && !lines[end].TrimStart().StartsWith("[", StringComparison.Ordinal)) end++;
            return true;
        }

        private static int IndexOfKey(List<string> lines, int start, int end, string key)
        {
            for (int i = start + 1; i < end; i++)
                if (lines[i].StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private static bool TryInt(List<string> lines, int start, int end, string key, out int value)
        {
            value = 0;
            int i = IndexOfKey(lines, start, end, key);
            if (i < 0) return false;
            string v = lines[i].Substring(key.Length + 1).Trim();
            double d;
            if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return false;
            value = (int)Math.Round(d);
            return true;
        }

        private static void Set(List<string> lines, int start, ref int end, string key, string value)
        {
            int i = IndexOfKey(lines, start, end, key);
            if (i >= 0) { lines[i] = key + "=" + value; return; }
            int at = end;
            while (at > start + 1 && lines[at - 1].Trim().Length == 0) at--; // before the blank line that ends the section
            lines.Insert(at, key + "=" + value);
            end++;
        }
    }
}
