using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ForestFocus.Core
{
    // =========================================================================================== synced lyrics (LRC)

    public struct LrcLine
    {
        public double Ms;
        public string Text;
        public LrcLine(double ms, string text) { Ms = ms; Text = text; }
    }

    /// <summary>Parser for .lrc synced lyrics ("[01:23.45] words"), tolerant of the usual real-world variations.</summary>
    public static class Lrc
    {
        private static readonly Regex WordStamp = new Regex(@"<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>", RegexOptions.CultureInvariant);

        public static List<LrcLine> Parse(string lrc)
        {
            var lines = new List<LrcLine>();
            if (string.IsNullOrEmpty(lrc)) return lines;
            double offset = 0;
            foreach (string raw in lrc.Split('\n'))
            {
                string line = raw.Trim('\r', ' ', '\t', '﻿');
                if (line.Length == 0) continue;
                int i = 0;
                var stamps = new List<double>();
                while (i < line.Length && line[i] == '[')
                {
                    int close = line.IndexOf(']', i);
                    if (close < 0) break;
                    string tag = line.Substring(i + 1, close - i - 1).Trim();
                    double ms;
                    if (TryStamp(tag, out ms)) stamps.Add(ms);
                    else if (tag.StartsWith("offset:", StringComparison.OrdinalIgnoreCase))
                    {
                        double o;
                        if (double.TryParse(tag.Substring(7).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out o)) offset = o;
                    }
                    i = close + 1;
                }
                if (stamps.Count == 0) continue; // metadata ([ar:..], [ti:..]) or untimed text
                string text = WordStamp.Replace(line.Substring(i), "").Trim();
                foreach (double ms in stamps) lines.Add(new LrcLine(ms, text));
            }
            if (Math.Abs(offset) > 0.5)
                for (int k = 0; k < lines.Count; k++) lines[k] = new LrcLine(Math.Max(0, lines[k].Ms - offset), lines[k].Text); // +offset = lyrics earlier
            // stable sort by time (List.Sort is unstable, so order by (time, original index))
            var indexed = new List<KeyValuePair<int, LrcLine>>(lines.Count);
            for (int k = 0; k < lines.Count; k++) indexed.Add(new KeyValuePair<int, LrcLine>(k, lines[k]));
            indexed.Sort((a, b) => { int c = a.Value.Ms.CompareTo(b.Value.Ms); return c != 0 ? c : a.Key.CompareTo(b.Key); });
            lines.Clear();
            foreach (KeyValuePair<int, LrcLine> kv in indexed) lines.Add(kv.Value);
            return lines;
        }

        private static bool TryStamp(string tag, out double ms)
        {
            ms = 0;
            string[] p = tag.Split(':');
            if (p.Length < 2 || p.Length > 3) return false;
            double min, sec, frac = 0;
            if (!double.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out min)) return false;
            if (p.Length == 3)
            {
                // [mm:ss:xx] (hundredths after a second colon)
                if (!double.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out sec)) return false;
                double f;
                if (!double.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out f)) return false;
                frac = f / Math.Pow(10, p[2].Length);
            }
            else if (!double.TryParse(p[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out sec)) return false;
            if (sec >= 60.0001) return false;
            ms = (min * 60 + sec + frac) * 1000.0;
            return true;
        }

        /// <summary>Index of the line being sung at posMs (the last line that has started), or -1 before the first.</summary>
        public static int IndexAt(IList<LrcLine> lines, double posMs)
        {
            if (lines == null || lines.Count == 0) return -1;
            int lo = 0, hi = lines.Count - 1, ans = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (lines[mid].Ms <= posMs) { ans = mid; lo = mid + 1; } else hi = mid - 1;
            }
            return ans;
        }
    }

    // =========================================================================================== colours from album art

    public struct Rgb
    {
        public byte R, G, B;
        public Rgb(byte r, byte g, byte b) { R = r; G = g; B = b; }

        public static Rgb FromHsv(double h, double s, double v)
        {
            h = ((h % 360) + 360) % 360;
            s = s < 0 ? 0 : (s > 1 ? 1 : s);
            v = v < 0 ? 0 : (v > 1 ? 1 : v);
            double c = v * s, x = c * (1 - Math.Abs((h / 60.0) % 2 - 1)), m = v - c;
            double r, g, b;
            if (h < 60) { r = c; g = x; b = 0; }
            else if (h < 120) { r = x; g = c; b = 0; }
            else if (h < 180) { r = 0; g = c; b = x; }
            else if (h < 240) { r = 0; g = x; b = c; }
            else if (h < 300) { r = x; g = 0; b = c; }
            else { r = c; g = 0; b = x; }
            return new Rgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
        }

        public void ToHsv(out double h, out double s, out double v)
        {
            double r = R / 255.0, g = G / 255.0, b = B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            v = max;
            s = max <= 0 ? 0 : d / max;
            if (d <= 0) { h = 0; return; }
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }

        public override string ToString() { return "#" + R.ToString("X2") + G.ToString("X2") + B.ToString("X2"); }
    }

    /// <summary>Picks a few vivid, well-separated colours out of a picture (album art) for the screen-edge light.</summary>
    public static class Palette
    {
        public static readonly Rgb Neutral = new Rgb(0xE6, 0xEF, 0xDD); // soft cream-white for black & white covers

        /// <param name="px">32-bit pixels, blue-green-red-alpha byte order</param>
        /// <param name="colourful">false when the picture is (nearly) grey; the result is then the neutral colour</param>
        public static Rgb[] Extract(byte[] px, int width, int height, int stride, int max, out bool colourful)
        {
            colourful = false;
            if (px == null || width <= 0 || height <= 0 || stride < width * 4 || px.Length < stride * (height - 1) + width * 4 || max <= 0)
                return new[] { Neutral };
            const int Bins = 36;
            var w = new double[Bins];
            var sx = new double[Bins];
            var sy = new double[Bins];
            var ss = new double[Bins];
            var sv = new double[Bins];
            int step = Math.Max(1, (int)Math.Sqrt(width * (double)height / 4096.0));
            int samples = 0;
            double total = 0;
            for (int y = 0; y < height; y += step)
            {
                int row = y * stride;
                for (int x = 0; x < width; x += step)
                {
                    int o = row + x * 4;
                    if (px[o + 3] < 128) continue;
                    samples++;
                    double h, s, v;
                    new Rgb(px[o + 2], px[o + 1], px[o]).ToHsv(out h, out s, out v);
                    if (s < 0.18 || v < 0.15) continue;
                    double weight = Math.Pow(s, 1.5) * Math.Min(1, (v - 0.10) / 0.5);
                    int bin = (int)(h / 10.0) % Bins;
                    double rad = h * Math.PI / 180.0;
                    w[bin] += weight;
                    sx[bin] += Math.Cos(rad) * weight;
                    sy[bin] += Math.Sin(rad) * weight;
                    ss[bin] += s * weight;
                    sv[bin] += v * weight;
                    total += weight;
                }
            }
            if (samples == 0 || total / samples < 0.02) return new[] { Neutral };
            colourful = true;
            var result = new List<Rgb>();
            var used = new bool[Bins];
            double firstScore = 0;
            while (result.Count < max)
            {
                int best = -1;
                double bestScore = 0;
                for (int b = 0; b < Bins; b++)
                {
                    if (used[b]) continue;
                    double score = w[b] + 0.5 * (w[(b + 1) % Bins] + w[(b + Bins - 1) % Bins]);
                    if (score > bestScore) { bestScore = score; best = b; }
                }
                if (best < 0 || bestScore <= 0) break;
                if (result.Count == 0) firstScore = bestScore;
                else if (bestScore < firstScore * 0.07) break;
                // average this peak together with its two neighbours
                double cx = 0, cy = 0, cs = 0, cv = 0, cw = 0;
                for (int d = -1; d <= 1; d++)
                {
                    int b = (best + d + Bins) % Bins;
                    cx += sx[b]; cy += sy[b]; cs += ss[b]; cv += sv[b]; cw += w[b];
                }
                double hue = Math.Atan2(cy, cx) * 180.0 / Math.PI;
                if (hue < 0) hue += 360;
                double sat = cw > 0 ? cs / cw : 0.6, val = cw > 0 ? cv / cw : 0.9;
                // a light needs to be bright and clearly coloured, whatever the cover's mood
                result.Add(Rgb.FromHsv(hue, Math.Max(0.55, Math.Min(1, sat * 1.15)), Math.Max(0.88, val)));
                for (int d = -4; d <= 4; d++) used[(best + d + Bins) % Bins] = true; // keep picks at least ~40 degrees apart
            }
            if (result.Count == 0) { colourful = false; return new[] { Neutral }; }
            return result.ToArray();
        }

        /// <summary>Colour at position t (0..1, wraps) along a closed loop through the given colours.</summary>
        public static Rgb Loop(Rgb[] colours, double t)
        {
            if (colours == null || colours.Length == 0) return Neutral;
            if (colours.Length == 1) return colours[0];
            t = t - Math.Floor(t);
            double f = t * colours.Length;
            int i = (int)f % colours.Length;
            double k = f - Math.Floor(f);
            k = k * k * (3 - 2 * k); // smoothstep
            Rgb a = colours[i], b = colours[(i + 1) % colours.Length];
            return new Rgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
        }
    }

    // =========================================================================================== Spotify links

    public static class SpotifyLink
    {
        private static readonly Regex UriRx = new Regex(@"spotify:(?:user:[^:\s]+:)?(track|album|playlist|episode|show|artist):([A-Za-z0-9]{8,40})", RegexOptions.CultureInvariant);
        private static readonly Regex UrlRx = new Regex(@"open\.spotify\.com/(?:intl-[A-Za-z-]+/)?(?:embed/)?(?:user/[^/\s]+/)?(track|album|playlist|episode|show|artist)/([A-Za-z0-9]{8,40})", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        /// <summary>Finds a Spotify link or URI anywhere in the text and normalises it to "spotify:kind:id".</summary>
        public static bool TryParse(string text, out string uri, out string kind)
        {
            uri = null; kind = null;
            if (string.IsNullOrEmpty(text) || text.Length > 4096) return false;
            Match m = UriRx.Match(text);
            if (!m.Success) m = UrlRx.Match(text);
            if (!m.Success) return false;
            kind = m.Groups[1].Value.ToLowerInvariant();
            uri = "spotify:" + kind + ":" + m.Groups[2].Value;
            return true;
        }

        public static string ToUrl(string uri)
        {
            string u, k;
            if (!TryParse(uri, out u, out k)) return null;
            return "https://open.spotify.com/" + k + "/" + u.Substring(u.LastIndexOf(':') + 1);
        }

        /// <summary>What the light player can start directly (per Spotify's documentation).</summary>
        public static bool Playable(string kind) { return kind == "track" || kind == "album" || kind == "playlist" || kind == "episode"; }
    }

    // =========================================================================================== time helpers

    public static class MediaTime
    {
        /// <summary>Where playback is now, given a position reported at posUtc.</summary>
        public static double Extrapolate(double posMs, DateTime posUtc, DateTime nowUtc, double rate, bool playing, double durationMs)
        {
            double p = posMs;
            if (playing && posUtc != DateTime.MinValue)
            {
                double dt = (nowUtc - posUtc).TotalMilliseconds;
                if (dt > 0 && dt < 6 * 3600 * 1000.0) p += dt * (rate <= 0 ? 1 : rate);
            }
            if (p < 0) p = 0;
            if (durationMs > 0 && p > durationMs) p = durationMs;
            return p;
        }

        public static string Clock(double ms)
        {
            if (double.IsNaN(ms) || ms < 0) ms = 0;
            long s = (long)Math.Floor(ms / 1000.0);
            if (s >= 3600) return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", s / 3600, (s / 60) % 60, s % 60);
            return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", s / 60, s % 60);
        }
    }

    /// <summary>
    /// Turns the output level of the PC's speakers into a 0..1 "beat" value: it jumps on a hit that is louder than the
    /// recent average and falls back smoothly, so steady loud music does not just pin it at full.
    /// </summary>
    public sealed class BeatEnvelope
    {
        private double _fast, _slow, _pulse;
        public double Pulse { get { return _pulse; } }
        /// <summary>Recent average loudness (0..1); near zero means nothing audible is playing.</summary>
        public double Loudness { get { return _slow; } }

        public double Step(double peak, double dtSeconds)
        {
            if (double.IsNaN(peak) || peak < 0) peak = 0;
            if (peak > 1) peak = 1;
            if (dtSeconds <= 0) dtSeconds = 0.001;
            if (dtSeconds > 0.25) dtSeconds = 0.25;
            _fast = peak > _fast ? peak : _fast + (peak - _fast) * (1 - Math.Exp(-dtSeconds / 0.09));
            _slow += (peak - _slow) * (1 - Math.Exp(-dtSeconds / 1.1));
            double floor = Math.Max(0.02, _slow);
            double hit = (_fast - floor * 0.92) / (floor * 0.75);
            if (hit < 0) hit = 0;
            if (hit > 1) hit = 1;
            if (_slow < 0.004) hit = 0; // silence
            if (hit > _pulse) _pulse = hit;
            else _pulse += (hit - _pulse) * (1 - Math.Exp(-dtSeconds / 0.20));
            return _pulse;
        }

        public void Reset() { _fast = _slow = _pulse = 0; }
    }

    /// <summary>Friendly names for the apps Windows reports as playing media.</summary>
    public static class MediaApp
    {
        private static readonly string[][] Known =
        {
            new[] { "spotify", "Spotify" }, new[] { "chrome", "Chrome" }, new[] { "msedge", "Edge" }, new[] { "microsoftedge", "Edge" },
            new[] { "firefox", "Firefox" }, new[] { "308046b0af4a39cb", "Firefox" }, new[] { "brave", "Brave" }, new[] { "opera", "Opera" },
            new[] { "vivaldi", "Vivaldi" }, new[] { "youtube-music", "YouTube Music" }, new[] { "youtubemusic", "YouTube Music" }, new[] { "ytmdesktop", "YouTube Music" },
            new[] { "zunemusic", "Media Player" }, new[] { "zunevideo", "Films & TV" }, new[] { "vlc", "VLC" }, new[] { "aimp", "AIMP" },
            new[] { "foobar", "foobar2000" }, new[] { "musicbee", "MusicBee" }, new[] { "applemusic", "Apple Music" }, new[] { "itunes", "iTunes" },
            new[] { "tidal", "TIDAL" }, new[] { "deezer", "Deezer" }, new[] { "amazonmusic", "Amazon Music" }, new[] { "amazon music", "Amazon Music" },
            new[] { "soundcloud", "SoundCloud" }, new[] { "mpv", "mpv" }, new[] { "potplayer", "PotPlayer" }, new[] { "winamp", "Winamp" },
            new[] { "discord", "Discord" }, new[] { "powershell", "Test player" }, new[] { "fakeplayer", "Test player" },
        };

        public static string Pretty(string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return "Media";
            string low = aumid.ToLowerInvariant();
            foreach (string[] k in Known) if (low.Contains(k[0])) return k[1];
            string s = aumid;
            int bang = s.LastIndexOf('!');
            if (bang >= 0 && bang < s.Length - 1) s = s.Substring(bang + 1);
            int slash = Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/'));
            if (slash >= 0 && slash < s.Length - 1) s = s.Substring(slash + 1);
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            int us = s.IndexOf('_');
            if (us > 0) s = s.Substring(0, us);
            int dot = s.LastIndexOf('.');
            if (dot >= 0 && dot < s.Length - 1) s = s.Substring(dot + 1);
            if (s.Length == 0) return "Media";
            if (s.Length > 24) s = s.Substring(0, 24);
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        public static bool IsBrowser(string aumid)
        {
            string p = Pretty(aumid);
            return p == "Chrome" || p == "Edge" || p == "Firefox" || p == "Brave" || p == "Opera" || p == "Vivaldi";
        }

        /// <summary>
        /// Is this player playing a song (as opposed to a video, a stream or a call)? A music app always counts; a
        /// browser tab counts when it reports an album (music sites do, video sites do not) or lyrics were found for it.
        /// </summary>
        public static bool LooksLikeMusic(string playerId, bool isSpotifyLight, string album, double durationMs, bool lyricsFound)
        {
            if (isSpotifyLight) return true;
            if (durationMs > 30 * 60000.0) return false;                       // a film, a podcast, a mix
            if (IsBrowser(playerId)) return !string.IsNullOrEmpty(album) || lyricsFound;
            string p = Pretty(playerId);
            if (p == "Films & TV" || p == "Discord") return false;
            return true;
        }
    }

    // =========================================================================================== volume mixer

    /// <summary>
    /// What the volume mixer calls a program. Its own description is best ("Google Chrome"); when that is missing,
    /// far too long or says nothing, the file name is tidied up instead ("VALORANT-Win64-Shipping" becomes "VALORANT").
    /// </summary>
    public static class MixerName
    {
        public const int MaxLength = 30;

        // file names (lower case, no ".exe") whose description is missing or unhelpful
        private static readonly string[][] Known =
        {
            new[] { "soloist", "Spotify light player" }, new[] { "cs2", "Counter-Strike 2" }, new[] { "robloxplayerbeta", "Roblox" },
            new[] { "steamwebhelper", "Steam" }, new[] { "fortniteclient-win64-shipping", "Fortnite" }, new[] { "r5apex", "Apex Legends" },
            new[] { "r5apex_dx12", "Apex Legends" }, new[] { "forestfocus", "Forest Focus" },
        };

        private static readonly Regex BuildTail = new Regex(@"[-_ .](win64|win32|wingdk|x64|x86)([-_ .](shipping|release|retail))?$|[-_ .](shipping|retail)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The key programs are grouped by: the file name in lower case without ".exe" ("" when there is none).</summary>
        public static string Key(string fileNameOrPath)
        {
            string s = (fileNameOrPath ?? "").Trim();
            int slash = Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/'));
            if (slash >= 0) s = s.Substring(slash + 1);
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            return s.Trim().ToLowerInvariant();
        }

        public static string For(string fileNameOrPath, string description)
        {
            string key = Key(fileNameOrPath);
            foreach (string[] k in Known) if (k[0] == key) return k[1];
            string d = Clean(description);
            if (d.Length >= 2 && d.Length <= MaxLength && !d.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return d;

            string s = (fileNameOrPath ?? "").Trim();
            int slash = Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/'));
            if (slash >= 0) s = s.Substring(slash + 1);
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            s = BuildTail.Replace(s, "");
            s = Clean(s.Replace('_', ' ').Replace('-', ' '));
            if (s.Length == 0) return "A program";
            if (s.Length > MaxLength) s = s.Substring(0, MaxLength - 1).TrimEnd() + "…";
            return char.IsLower(s[0]) ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;
        }

        /// <summary>One line, no control characters, single spaces.</summary>
        private static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            bool space = false;
            foreach (char ch in s)
            {
                if (char.IsControl(ch) || char.IsWhiteSpace(ch)) { space = sb.Length > 0; continue; }
                if (space) { sb.Append(' '); space = false; }
                sb.Append(ch);
            }
            return sb.ToString();
        }

        /// <summary>The small line under a program's name: "72%", "72% · playing" or "Muted".</summary>
        public static string Status(double level, bool muted, bool playing)
        {
            if (muted) return "Muted";
            return Percent(level) + "%" + (playing ? " · playing" : "");
        }

        public static int Percent(double level)
        {
            if (double.IsNaN(level)) return 0;
            return (int)Math.Round(Math.Max(0, Math.Min(1, level)) * 100);
        }
    }

    // =========================================================================================== lyric look-ups

    /// <summary>
    /// Players decorate titles ("Song (Official Video)", "Song - Remastered 2011", "Artist - Song"); a lyrics library
    /// knows the song by its plain name. This turns what a player reports into what to ask for.
    /// </summary>
    public static class LyricQuery
    {
        private static readonly Regex Bracket = new Regex(@"\s*[\(\[\{]([^\)\]\}]*)[\)\]\}]", RegexOptions.CultureInvariant);
        private static readonly Regex Noise = new Regex(
            @"\b(official|video|audio|lyrics?|visuali[sz]er|remaster(ed)?|hd|hq|4k|mv|explicit|clean|version|edit|mix|remix|live|feat|ft|featuring|with|prod|bonus|deluxe|mono|stereo|soundtrack|ost|karaoke|acoustic|sped up|slowed|reverb|demo|single|\d{4})\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex DashSuffix = new Regex(
            @"\s+[-–—]\s+[^-–—]*\b(remaster(ed)?|version|edit|mix|mono|stereo|live|bonus|deluxe|single|recorded|acoustic|demo)\b[^-–—]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Featuring = new Regex(@"\s+(feat\.?|ft\.?|featuring)\s+.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Spaces = new Regex(@"\s{2,}", RegexOptions.CultureInvariant);
        private static readonly Regex ArtistSplit = new Regex(@"\s*(?:,|;|&|\bfeat\.?|\bft\.?|\bfeaturing\b|\bx\b|\bwith\b)\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <param name="fromBrowser">the player is a web browser (video sites put "Artist - Song" in the title and a channel name as the artist)</param>
        public static void Clean(string title, string artist, string album, bool fromBrowser, out string track, out string who)
        {
            string t = (title ?? "").Trim(), a = (artist ?? "").Trim();
            // brackets that only describe the upload / edition go; brackets that are part of the name stay
            t = Bracket.Replace(t, m => Noise.IsMatch(m.Groups[1].Value) ? "" : m.Value);
            if (a.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase)) a = a.Substring(0, a.Length - 8).Trim();
            if (fromBrowser && string.IsNullOrEmpty(album))
            {
                int dash = IndexOfDash(t);
                if (dash > 0 && dash < t.Length - 3)
                {
                    a = t.Substring(0, dash).Trim();
                    t = t.Substring(dash + 3).Trim();
                }
                else if (a.EndsWith("VEVO", StringComparison.Ordinal) && a.Length > 4) a = a.Substring(0, a.Length - 4).Trim();
            }
            t = DashSuffix.Replace(t, "");
            t = Featuring.Replace(t, "");
            t = Spaces.Replace(t, " ").Trim(' ', '-', '–', '—', '|', '"', '“', '”');
            a = Spaces.Replace(a, " ").Trim(' ', '-', '–', '—', '|');
            if (t.Length > 160) t = t.Substring(0, 160);
            if (a.Length > 120) a = a.Substring(0, 120);
            track = t;
            who = a;
        }

        private static readonly Regex SongMark = new Regex(
            @"\bofficial\s+(\w+\s+){0,2}(video|audio|visuali[sz]er)\b|\blyric\s+video\b|\bmusic\s+video\b|[\(\[\{]\s*(lyrics?|audio|visuali[sz]er|m/?v|with\s+lyrics)\s*[\)\]\}]",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// A browser plays videos of every kind, and what you watch is nobody else's business: a title from a browser
        /// is only ever sent to the lyrics library when it clearly is a song. That means a music site (it names the
        /// album), an artist's own channel ("... - Topic", "...VEVO"), or a title that says so ("Official Video",
        /// "Official Audio", "(Lyrics)" ...). Trailers, tutorials, game clips and the like are never looked up.
        /// </summary>
        public static bool SongInBrowser(string title, string artist, string album)
        {
            if (!string.IsNullOrWhiteSpace(album)) return true;
            string a = (artist ?? "").Trim();
            if (a.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase)) return true;
            if (a.Length > 4 && a.EndsWith("VEVO", StringComparison.Ordinal)) return true;
            return SongMark.IsMatch(title ?? "");
        }

        /// <summary>Position of the first " - " (any dash, with spaces around it), or -1.</summary>
        private static int IndexOfDash(string s)
        {
            for (int i = 1; i < s.Length - 1; i++)
                if ((s[i] == '-' || s[i] == '–' || s[i] == '—') && s[i - 1] == ' ' && s[i + 1] == ' ') return i - 1;
            return -1;
        }

        /// <summary>"A, B &amp; C" -> "A" (bands whose own name has such a word are found by the full name first).</summary>
        public static string PrimaryArtist(string who)
        {
            if (string.IsNullOrEmpty(who)) return "";
            foreach (string p in ArtistSplit.Split(who))
            {
                string s = p.Trim();
                if (s.Length > 1) return s;
            }
            return who.Trim();
        }

        /// <summary>Letters and digits only, lower case: for comparing names loosely.</summary>
        public static string Key(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s.Normalize(NormalizationForm.FormKD))
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }
    }

    // =========================================================================================== Spotify light player state

    public sealed class SoloistItem
    {
        public string Uri = "", Kind = "", Title = "", Artist = "", Album = "", CoverUrl = "";
        public double DurationMs;
        public bool Explicit;
        public bool IsEmpty { get { return string.IsNullOrEmpty(Uri) && string.IsNullOrEmpty(Title); } }
    }

    public sealed class SoloistQueueEntry
    {
        public string Uid = "", Source = "";
        public SoloistItem Item = new SoloistItem();
    }

    /// <summary>
    /// The state of Spotify's headless player as told by its local WebSocket events. Pure data + a reducer, so the wire
    /// format can be tested without the player.
    /// </summary>
    public sealed class SoloistState
    {
        public bool Connected;            // WebSocket open
        public bool LoggedIn, IsActive;
        public string DeviceName = "";
        public string Status = "idle";    // idle | playing | paused | buffering
        public SoloistItem Item = new SoloistItem();
        public string ContextUri = "", ContextName = "";
        public double PositionMs, Speed = 1;
        public DateTime PositionUtc = DateTime.MinValue;   // local receive time of the last position report
        public double Volume = -1;        // 0..100, -1 unknown
        public bool Shuffle;
        public string Repeat = "off";     // off | context | track
        public readonly Dictionary<string, bool> Actions = new Dictionary<string, bool>(StringComparer.Ordinal);
        public List<SoloistQueueEntry> Previous = new List<SoloistQueueEntry>(), Upcoming = new List<SoloistQueueEntry>();
        public string LastError = "", LastCommand = "";

        public bool Playing { get { return Status == "playing" || Status == "buffering"; } }

        public bool Can(string action, bool fallback)
        {
            bool v;
            return Actions.TryGetValue(action, out v) ? v : fallback;
        }

        /// <summary>Applies one message from the player. Returns its type, or null when it is not understood.</summary>
        public string Apply(string json, DateTime nowUtc)
        {
            object root;
            if (!Json.TryParse(json, out root) || !(root is Dictionary<string, object>)) return null;
            string type = Json.Str(root, "type", "");
            switch (type)
            {
                case "auth_state":
                    LoggedIn = Json.Bool(root, "logged_in", false);
                    IsActive = Json.Bool(root, "is_active", false);
                    DeviceName = Json.Str(root, "device_name", DeviceName) ?? "";
                    if (!LoggedIn) { Status = "idle"; Item = new SoloistItem(); Previous.Clear(); Upcoming.Clear(); }
                    break;
                case "playback_state":
                    Status = NormStatus(Json.Str(root, "status", Status));
                    if (Json.Has(root, "item")) Item = ParseItem(Json.At(root, "item"));
                    if (Json.Has(root, "context")) SetContext(Json.At(root, "context"));
                    if (Json.Has(root, "position")) SetPosition(Json.At(root, "position"), nowUtc);
                    if (Json.Has(root, "volume")) Volume = Json.Num(root, "volume", Volume);
                    IsActive = Json.Bool(root, "is_active", IsActive);
                    if (Json.Has(root, "options")) SetOptions(Json.At(root, "options"));
                    var acts = Json.Obj(root, "available_actions");
                    if (acts != null)
                    {
                        Actions.Clear();
                        foreach (KeyValuePair<string, object> kv in acts) if (kv.Value is bool) Actions[kv.Key] = (bool)kv.Value;
                    }
                    break;
                case "track_changed":
                    Item = ParseItem(Json.At(root, "item"));
                    PositionMs = 0; PositionUtc = nowUtc;
                    break;
                case "playback_changed":
                    {
                        string was = Status;
                        // freeze / restart the local clock at the moment the state flips
                        double at = MediaTime.Extrapolate(PositionMs, PositionUtc, nowUtc, Speed, Playing, Item.DurationMs);
                        Status = NormStatus(Json.Str(root, "status", Status));
                        if (was != Status) { PositionMs = at; PositionUtc = nowUtc; }
                    }
                    break;
                case "volume_changed": Volume = Json.Num(root, "volume", Volume); break;
                case "device_changed":
                    IsActive = Json.Bool(root, "is_active", IsActive);
                    DeviceName = Json.Str(root, "device_name", DeviceName) ?? "";
                    break;
                case "context_changed": SetContext(Json.At(root, "context")); break;
                case "options_changed": SetOptions(Json.At(root, "options")); break;
                case "position_sync": SetPosition(Json.At(root, "position"), nowUtc); break;
                case "queue_changed":
                    Previous = ParseQueue(Json.List(root, "previous"));
                    Upcoming = ParseQueue(Json.List(root, "upcoming"));
                    break;
                case "command_result": LastCommand = Json.Str(root, "command", "") ?? ""; LastError = ""; break;
                case "error": LastError = Json.Str(root, "message", "error") ?? "error"; break;
                default: return type.Length == 0 ? null : type;
            }
            return type;
        }

        private static string NormStatus(string s)
        {
            return s == "playing" || s == "paused" || s == "buffering" ? s : "idle";
        }

        private void SetContext(object ctx)
        {
            ContextUri = Json.Str(ctx, "uri", "") ?? "";
            ContextName = Json.Str(ctx, "decorations.identity.name", "") ?? "";
        }

        private void SetPosition(object pos, DateTime nowUtc)
        {
            if (pos == null) return;
            PositionMs = Math.Max(0, Json.Num(pos, "position_ms", PositionMs));
            Speed = Json.Num(pos, "speed", 1);
            PositionUtc = nowUtc;
        }

        private void SetOptions(object o)
        {
            if (o == null) return;
            Shuffle = Json.Bool(o, "shuffle", Shuffle);
            string r = Json.Str(o, "repeat", Repeat);
            Repeat = r == "context" || r == "track" ? r : "off";
        }

        public static SoloistItem ParseItem(object e)
        {
            var it = new SoloistItem();
            if (!(e is Dictionary<string, object>)) return it;
            it.Uri = Json.Str(e, "uri", "") ?? "";
            it.Kind = Json.Str(e, "entity_type", "") ?? "";
            it.Title = Json.Str(e, "decorations.identity.name", "") ?? "";
            it.DurationMs = Json.Num(e, "decorations.playback.duration_ms", 0);
            it.Album = Json.Str(e, "decorations.parent.entity.decorations.identity.name", "") ?? "";
            var names = new List<string>();
            foreach (object c in Json.List(e, "decorations.creators"))
            {
                string n = Json.Str(c, "entity.decorations.identity.name", null);
                if (!string.IsNullOrEmpty(n) && !names.Contains(n)) names.Add(n);
            }
            it.Artist = string.Join(", ", names.ToArray());
            it.CoverUrl = BestCover(Json.List(e, "decorations.visual_identity.cover"));
            if (it.CoverUrl.Length == 0) it.CoverUrl = BestCover(Json.List(e, "decorations.parent.entity.decorations.visual_identity.cover"));
            foreach (object r in Json.List(e, "decorations.playback.content_ratings"))
                if ((r as string) == "explicit") it.Explicit = true;
            return it;
        }

        /// <summary>Prefers the "default" size (about 300 px), then large, xlarge, small.</summary>
        private static string BestCover(List<object> covers)
        {
            string best = "";
            int bestRank = 99;
            foreach (object c in covers)
            {
                string url = Json.Str(c, "url", "");
                if (string.IsNullOrEmpty(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;
                string size = Json.Str(c, "size", "");
                int rank = size == "default" ? 0 : size == "large" ? 1 : size == "xlarge" ? 2 : size == "small" ? 3 : 4;
                if (rank < bestRank) { bestRank = rank; best = url; }
            }
            return best;
        }

        private static List<SoloistQueueEntry> ParseQueue(List<object> list)
        {
            var q = new List<SoloistQueueEntry>();
            foreach (object o in list)
            {
                var e = new SoloistQueueEntry();
                e.Uid = Json.Str(o, "uid", "") ?? "";
                e.Source = Json.Str(o, "source", "") ?? "";
                e.Item = ParseItem(Json.At(o, "item"));
                if (!e.Item.IsEmpty) q.Add(e);
            }
            return q;
        }

        // ---------------------------------------------------------------- outgoing commands

        public static string Cmd(string name) { return "{\"type\":\"command\",\"command\":" + Json.Quote(name) + "}"; }

        public static string Cmd(string name, string key, object value)
        {
            var sb = new StringBuilder();
            sb.Append("{\"type\":\"command\",\"command\":").Append(Json.Quote(name)).Append(',').Append(Json.Quote(key)).Append(':').Append(Json.Write(value)).Append('}');
            return sb.ToString();
        }

        /// <summary>Repeat needs two commands, in this order (per Spotify's documentation).</summary>
        public static string[] RepeatCommands(string mode)
        {
            if (mode == "track") return new[] { Cmd("set_repeat_context", "enabled", false), Cmd("set_repeat_track", "enabled", true) };
            if (mode == "context") return new[] { Cmd("set_repeat_track", "enabled", false), Cmd("set_repeat_context", "enabled", true) };
            return new[] { Cmd("set_repeat_track", "enabled", false), Cmd("set_repeat_context", "enabled", false) };
        }
    }
}
