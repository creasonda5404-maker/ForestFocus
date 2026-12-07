using System;
using System.Collections.Generic;
using System.Linq;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        private static byte[] Solid(int w, int h, Func<int, int, Rgb> at)
        {
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    Rgb c = at(x, y);
                    int o = (y * w + x) * 4;
                    px[o] = c.B; px[o + 1] = c.G; px[o + 2] = c.R; px[o + 3] = 255;
                }
            return px;
        }

        private static double HueOf(Rgb c) { double h, s, v; c.ToHsv(out h, out s, out v); return h; }

        private static double HueDist(double a, double b) { double d = Math.Abs(a - b) % 360; return d > 180 ? 360 - d : d; }

        private static void MusicTests()
        {
            Run("json: values, nesting, escapes, unicode, numbers", () =>
            {
                object v;
                Check(Json.TryParse("{\"a\":{\"b\":[1,2,{\"c\":\"x\\ny\"}]},\"t\":true,\"n\":null,\"f\":-1.5e2,\"u\":\"caf\\u00e9 \\\"q\\\" \\\\ \\/\"}", out v), "parses");
                Eq(Json.Str(v, "a.b.2.c"), "x\ny", "path into arrays + escape");
                Eq(Json.Num(v, "a.b.1", -1), 2.0, "number in array");
                Eq(Json.Bool(v, "t", false), true, "bool");
                Eq(Json.Num(v, "f", 0), -150.0, "exponent");
                Eq(Json.Str(v, "u"), "caf\u00e9 \"q\" \\ /", "unicode + escaped quotes");
                Check(Json.At(v, "n") == null && Json.At(v, "missing.deep") == null, "null and missing");
                Eq(Json.Str(v, "missing", "dflt"), "dflt", "fallback");
                Eq(Json.List(v, "a.b").Count, 3, "list");
                Eq(Json.List(v, "nope").Count, 0, "missing list is empty, not null");
                Check(Json.TryParse("  [ ]  ", out v) && ((List<object>)v).Count == 0, "empty array with spaces");
                Check(Json.TryParse("\"just a string\"", out v) && (string)v == "just a string", "bare string");
                Check(Json.TryParse("{\"emoji\":\"\\ud83c\\udf3f\"}", out v) && Json.Str(v, "emoji") == "\U0001F33F", "surrogate pair");
            });

            Run("json: hostile / broken input never throws", () =>
            {
                object v;
                string[] bad = { "", " ", "{", "}", "{\"a\"}", "{\"a\":}", "[1,]", "[1 2]", "tru", "\"open", "{\"a\":1}x", "\"bad\\q\"", "\"\\u12\"", "nul", "-", "1e", "{\"a\":1,}", null };
                foreach (string b in bad) Check(!Json.TryParse(b, out v) && v == null, "rejects " + (b ?? "(null)"));
                Check(!Json.TryParse(new string('[', 5000) + new string(']', 5000), out v), "deep nesting is refused, not a stack overflow");
                Check(Json.Parse("not json") == null, "Parse returns null");
            });

            Run("json: writer round-trips", () =>
            {
                var d = new Dictionary<string, object>();
                d["s"] = "a\"b\\c\n\u0001";
                d["n"] = 42;
                d["x"] = 1.5;
                d["b"] = false;
                d["z"] = null;
                d["l"] = new List<object> { "q", 2.0 };
                string text = Json.Write(d);
                object back;
                Check(Json.TryParse(text, out back), "written JSON parses: " + text);
                Eq(Json.Str(back, "s"), "a\"b\\c\n\u0001", "string survives");
                Eq(Json.Num(back, "n", 0), 42.0, "int survives");
                Eq(Json.Num(back, "x", 0), 1.5, "double survives");
                Eq(Json.Str(back, "l.0"), "q", "list survives");
                Eq(Json.Quote(null), "null", "null string");
            });

            Run("lrc: timestamps, repeats, offset, metadata, enhanced tags", () =>
            {
                string lrc = "[ar:Someone]\n[ti:Song]\n[00:12.50]First line\r\n[00:05.00][01:10.00]Chorus\n[00:20:25]Colon hundredths\n[00:30.5] <00:30.50>word <00:31.00>by word\n[00:40.00]\nno stamp here\n[99:99.00]bad seconds";
                List<LrcLine> l = Lrc.Parse(lrc);
                Eq(l.Count, 6, "six timed lines (metadata, untimed and invalid lines dropped)");
                Eq(l[0].Text, "Chorus", "sorted by time");
                Eq(l[0].Ms, 5000.0, "first stamp");
                Eq(l[1].Ms, 12500.0, "hundredths");
                Eq(l[2].Ms, 20250.0, "mm:ss:xx form");
                Eq(l[3].Text, "word by word", "word-level tags removed");
                Eq(l[3].Ms, 30500.0, "single-digit fraction");
                Eq(l[4].Text, "", "empty line kept (instrumental gap)");
                Eq(l[5].Ms, 70000.0, "repeated stamp expands");
                Eq(Lrc.IndexAt(l, 0), -1, "before the first line");
                Eq(Lrc.IndexAt(l, 5000), 0, "exactly at a line");
                Eq(Lrc.IndexAt(l, 12499), 0, "just before the next");
                Eq(Lrc.IndexAt(l, 999999), 5, "after the last");
                Eq(Lrc.IndexAt(new List<LrcLine>(), 10), -1, "empty list");
                List<LrcLine> off = Lrc.Parse("[offset:+500]\n[00:10.00]a\n[00:00.20]b");
                Eq(off[1].Ms, 9500.0, "positive offset shows lyrics earlier");
                Eq(off[0].Ms, 0.0, "offset never goes negative");
                Eq(Lrc.Parse(null).Count, 0, "null");
                Eq(Lrc.Parse("plain lyrics\nwithout times").Count, 0, "unsynced text yields nothing");
            });

            Run("palette: picks the cover's real colours, bright enough for a light", () =>
            {
                bool col;
                Rgb[] red = Palette.Extract(Solid(40, 40, (x, y) => new Rgb(200, 20, 20)), 40, 40, 160, 4, out col);
                Check(col && red.Length == 1 && HueDist(HueOf(red[0]), 0) < 12, "solid red -> one red (" + red[0] + ")");
                Rgb[] two = Palette.Extract(Solid(64, 64, (x, y) => x < 32 ? new Rgb(20, 60, 220) : new Rgb(240, 140, 20)), 64, 64, 256, 4, out col);
                Check(col && two.Length == 2, "two halves -> two colours (" + two.Length + ")");
                Check(two.Any(c => HueDist(HueOf(c), 228) < 15) && two.Any(c => HueDist(HueOf(c), 33) < 15), "blue and orange found");
                Rgb[] grey = Palette.Extract(Solid(32, 32, (x, y) => new Rgb((byte)(x * 8), (byte)(x * 8), (byte)(x * 8))), 32, 32, 128, 4, out col);
                Check(!col && grey.Length == 1 && grey[0].R == Palette.Neutral.R, "black & white cover -> neutral light");
                Rgb[] dark = Palette.Extract(Solid(32, 32, (x, y) => new Rgb(60, 10, 70)), 32, 32, 128, 4, out col);
                double h, s, v;
                dark[0].ToHsv(out h, out s, out v);
                Check(col && v >= 0.85 && s >= 0.5, "a dark purple cover still gives a bright, saturated light (" + dark[0] + ")");
                // many hues: never more than asked, and well separated
                Rgb[] rainbow = Palette.Extract(Solid(72, 8, (x, y) => Rgb.FromHsv(x * 5, 0.9, 0.9)), 72, 8, 288, 4, out col);
                Check(rainbow.Length <= 4 && rainbow.Length >= 3, "rainbow capped at 4 (" + rainbow.Length + ")");
                for (int i = 0; i < rainbow.Length; i++)
                    for (int j = i + 1; j < rainbow.Length; j++)
                        Check(HueDist(HueOf(rainbow[i]), HueOf(rainbow[j])) >= 30, "picks are apart");
                Check(Palette.Extract(null, 0, 0, 0, 4, out col).Length == 1 && !col, "no picture -> neutral");
                Check(Palette.Extract(new byte[10], 40, 40, 160, 4, out col).Length == 1, "short buffer is refused safely");
                var tr = Solid(16, 16, (x, y) => new Rgb(255, 0, 0));
                for (int i = 3; i < tr.Length; i += 4) tr[i] = 0;
                Check(Palette.Extract(tr, 16, 16, 64, 4, out col).Length == 1 && !col, "fully transparent picture -> neutral");
            });

            Run("palette: hsv round trip and colour loop", () =>
            {
                foreach (double hue in new[] { 0.0, 45, 120, 200, 275, 359 })
                {
                    double h, s, v;
                    Rgb.FromHsv(hue, 0.8, 0.9).ToHsv(out h, out s, out v);
                    Check(HueDist(h, hue) < 2 && Math.Abs(s - 0.8) < 0.02 && Math.Abs(v - 0.9) < 0.02, "hsv round trip at " + hue);
                }
                var cols = new[] { new Rgb(255, 0, 0), new Rgb(0, 0, 255) };
                Eq(Palette.Loop(cols, 0).R, (byte)255, "loop starts on the first colour");
                Eq(Palette.Loop(cols, 0.5).B, (byte)255, "half way is the second");
                Eq(Palette.Loop(cols, 1.0).R, (byte)255, "wraps");
                Rgb mid = Palette.Loop(cols, 0.25);
                Check(mid.R > 100 && mid.B > 100, "blends in between");
                Eq(Palette.Loop(cols, -0.5).B, (byte)255, "negative positions wrap too");
                Eq(Palette.Loop(new Rgb[0], 0.3).G, Palette.Neutral.G, "empty -> neutral");
            });

            Run("spotify links: urls, uris, noise around them", () =>
            {
                string uri, kind;
                Check(SpotifyLink.TryParse("https://open.spotify.com/track/4cOdK2wGLETKBW3PvgPWqT?si=abc123", out uri, out kind) && uri == "spotify:track:4cOdK2wGLETKBW3PvgPWqT" && kind == "track", "track url");
                Check(SpotifyLink.TryParse("check this https://open.spotify.com/intl-de/album/1DFixLWuPkv3KT3TnV35m3 out", out uri, out kind) && uri == "spotify:album:1DFixLWuPkv3KT3TnV35m3", "localised album url inside text");
                Check(SpotifyLink.TryParse("spotify:playlist:37i9dQZF1DXcBWIGoYBM5M", out uri, out kind) && kind == "playlist", "uri");
                Check(SpotifyLink.TryParse("spotify:user:someone:playlist:37i9dQZF1DXcBWIGoYBM5M", out uri, out kind) && uri == "spotify:playlist:37i9dQZF1DXcBWIGoYBM5M", "legacy user playlist uri");
                Check(SpotifyLink.TryParse("open.spotify.com/embed/episode/512ojhOuo1ktJprKbVcKyQ", out uri, out kind) && kind == "episode", "embed url without scheme");
                Check(!SpotifyLink.TryParse("https://example.com/track/4cOdK2wGLETKBW3PvgPWqT", out uri, out kind), "other sites are not links");
                Check(!SpotifyLink.TryParse("https://open.spotify.com/track/short", out uri, out kind), "too-short id");
                Check(!SpotifyLink.TryParse(null, out uri, out kind) && !SpotifyLink.TryParse("", out uri, out kind), "null / empty");
                Check(!SpotifyLink.TryParse(new string('a', 5000), out uri, out kind), "huge clipboard text is skipped");
                Eq(SpotifyLink.ToUrl("spotify:track:4cOdK2wGLETKBW3PvgPWqT"), "https://open.spotify.com/track/4cOdK2wGLETKBW3PvgPWqT", "back to a url");
                Check(SpotifyLink.Playable("track") && SpotifyLink.Playable("playlist") && !SpotifyLink.Playable("artist"), "playable kinds");
            });

            Run("media time: extrapolation and clock text", () =>
            {
                DateTime t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                Eq(MediaTime.Extrapolate(10000, t0, t0.AddSeconds(5), 1, true, 200000), 15000.0, "playing moves forward");
                Eq(MediaTime.Extrapolate(10000, t0, t0.AddSeconds(5), 1, false, 200000), 10000.0, "paused stays");
                Eq(MediaTime.Extrapolate(195000, t0, t0.AddSeconds(30), 1, true, 200000), 200000.0, "never past the end");
                Eq(MediaTime.Extrapolate(10000, t0, t0.AddSeconds(4), 0.5, true, 0), 12000.0, "playback speed");
                Eq(MediaTime.Extrapolate(10000, t0, t0.AddSeconds(-3), 1, true, 0), 10000.0, "clock skew never goes backwards");
                Eq(MediaTime.Extrapolate(10000, DateTime.MinValue, t0, 1, true, 0), 10000.0, "unknown report time");
                Eq(MediaTime.Clock(0), "0:00", "zero");
                Eq(MediaTime.Clock(187000), "3:07", "minutes");
                Eq(MediaTime.Clock(3723000), "1:02:03", "hours");
                Eq(MediaTime.Clock(double.NaN), "0:00", "NaN");
            });

            Run("beat: jumps on a hit, calm on steady sound, zero in silence", () =>
            {
                var b = new BeatEnvelope();
                for (int i = 0; i < 200; i++) b.Step(0, 0.02);
                Eq(b.Pulse, 0.0, "silence -> nothing");
                for (int i = 0; i < 400; i++) b.Step(0.5, 0.02);
                Check(b.Pulse < 0.25, "steady loud sound settles low (" + b.Pulse.ToString("0.00") + ")");
                double atHit = b.Step(0.95, 0.02);
                Check(atHit > 0.8, "a hit louder than the average pops (" + atHit.ToString("0.00") + ")");
                for (int i = 0; i < 40; i++) b.Step(0.5, 0.02);
                Check(b.Pulse < 0.35, "and falls back within a second (" + b.Pulse.ToString("0.00") + ")");
                // quiet music still pulses: the scale is relative to the recent average
                var q = new BeatEnvelope();
                for (int i = 0; i < 300; i++) q.Step(i % 25 == 0 ? 0.12 : 0.03, 0.02);
                double max = 0;
                for (int i = 0; i < 50; i++) max = Math.Max(max, q.Step(i % 25 == 0 ? 0.12 : 0.03, 0.02));
                Check(max > 0.7, "quiet track's beats still register (" + max.ToString("0.00") + ")");
                Check(!double.IsNaN(b.Step(double.NaN, -1)), "bad input is harmless");
            });

            Run("media app names", () =>
            {
                Eq(MediaApp.Pretty("Spotify.exe"), "Spotify", "spotify exe");
                Eq(MediaApp.Pretty("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify"), "Spotify", "spotify store app");
                Eq(MediaApp.Pretty("Chrome"), "Chrome", "chrome");
                Eq(MediaApp.Pretty("MSEdge"), "Edge", "edge");
                Eq(MediaApp.Pretty("308046B0AF4A39CB"), "Firefox", "firefox's odd id");
                Eq(MediaApp.Pretty("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic"), "Media Player", "media player");
                Eq(MediaApp.Pretty("com.github.th-ch.youtube-music"), "YouTube Music", "youtube music desktop");
                Eq(MediaApp.Pretty("C:\\Apps\\coolplayer.exe"), "Coolplayer", "unknown exe path");
                Eq(MediaApp.Pretty(""), "Media", "empty");
                Check(MediaApp.IsBrowser("chrome.exe") && !MediaApp.IsBrowser("Spotify.exe"), "browser check");
            });

            Run("spotify player: full state, then the small update events (documented wire format)", () =>
            {
                DateTime t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                var s = new SoloistState();
                Eq(s.Apply("{\"type\":\"auth_state\",\"logged_in\":true,\"is_active\":false,\"device_name\":\"Forest Focus\"}", t0), "auth_state", "auth event");
                Check(s.LoggedIn && !s.IsActive && s.DeviceName == "Forest Focus", "auth fields");
                string item = "{\"uri\":\"spotify:track:AAA\",\"entity_type\":\"track\",\"decorations\":{\"identity\":{\"name\":\"Night Drive\"},"
                    + "\"visual_identity\":{\"cover\":[{\"url\":\"https://i.scdn.co/image/small\",\"size\":\"small\"},{\"url\":\"https://i.scdn.co/image/default\",\"size\":\"default\"},{\"url\":\"https://i.scdn.co/image/xl\",\"size\":\"xlarge\"}]},"
                    + "\"parent\":{\"entity\":{\"uri\":\"spotify:album:BBB\",\"entity_type\":\"album\",\"decorations\":{\"identity\":{\"name\":\"After Hours\"}}}},"
                    + "\"creators\":[{\"entity\":{\"uri\":\"spotify:artist:C1\",\"decorations\":{\"identity\":{\"name\":\"Ana\"}}}},{\"entity\":{\"decorations\":{\"identity\":{\"name\":\"Ben\"}}}}],"
                    + "\"playback\":{\"duration_ms\":201000,\"content_ratings\":[\"explicit\"]}}}";
                string state = "{\"type\":\"playback_state\",\"status\":\"playing\",\"item\":" + item + ",\"context\":{\"uri\":\"spotify:playlist:PPP\",\"entity_type\":\"playlist\",\"decorations\":{\"identity\":{\"name\":\"Focus Mix\"}}},"
                    + "\"position\":{\"position_ms\":30000,\"timestamp_ms\":1767225600000,\"speed\":1.0},\"volume\":64,\"is_active\":true,"
                    + "\"options\":{\"shuffle\":true,\"repeat\":\"context\",\"playback_speed\":1.0,\"modes\":{}},\"available_actions\":{\"skip_next\":true,\"skip_prev\":false,\"seek\":true}}";
                Eq(s.Apply(state, t0), "playback_state", "state event");
                Check(s.Playing && s.IsActive, "playing + active");
                Eq(s.Item.Title, "Night Drive", "title");
                Eq(s.Item.Artist, "Ana, Ben", "all artists, in order");
                Eq(s.Item.Album, "After Hours", "album from the parent entity");
                Eq(s.Item.CoverUrl, "https://i.scdn.co/image/default", "prefers the default-size cover");
                Eq(s.Item.DurationMs, 201000.0, "duration");
                Check(s.Item.Explicit, "explicit flag");
                Eq(s.ContextName, "Focus Mix", "context name");
                Eq(s.Volume, 64.0, "volume");
                Check(s.Shuffle && s.Repeat == "context", "options");
                Check(s.Can("skip_next", false) && !s.Can("skip_prev", true) && s.Can("unknown_action", true), "available actions with fallback");
                Eq(MediaTime.Extrapolate(s.PositionMs, s.PositionUtc, t0.AddSeconds(10), s.Speed, s.Playing, s.Item.DurationMs), 40000.0, "position runs on the local clock");

                s.Apply("{\"type\":\"playback_changed\",\"status\":\"paused\"}", t0.AddSeconds(10));
                Check(!s.Playing && Math.Abs(s.PositionMs - 40000) < 1, "pause freezes the position where it was");
                s.Apply("{\"type\":\"playback_changed\",\"status\":\"playing\"}", t0.AddSeconds(60));
                Eq(MediaTime.Extrapolate(s.PositionMs, s.PositionUtc, t0.AddSeconds(61), s.Speed, s.Playing, s.Item.DurationMs), 41000.0, "resume continues from there (the pause is not counted)");
                s.Apply("{\"type\":\"position_sync\",\"position\":{\"position_ms\":90000,\"timestamp_ms\":1,\"speed\":1.0}}", t0.AddSeconds(70));
                Eq(s.PositionMs, 90000.0, "position sync (seek)");
                s.Apply("{\"type\":\"volume_changed\",\"volume\":20}", t0);
                Eq(s.Volume, 20.0, "volume event");
                s.Apply("{\"type\":\"options_changed\",\"options\":{\"shuffle\":false,\"repeat\":\"track\"}}", t0);
                Check(!s.Shuffle && s.Repeat == "track", "options event");
                s.Apply("{\"type\":\"track_changed\",\"item\":{\"uri\":\"spotify:track:ZZZ\",\"entity_type\":\"track\",\"decorations\":{\"identity\":{\"name\":\"Next One\"}}}}", t0.AddSeconds(80));
                Check(s.Item.Title == "Next One" && s.Item.Artist == "" && s.Item.CoverUrl == "" && s.PositionMs == 0, "sparse track: missing parts become empty, position restarts");
                s.Apply("{\"type\":\"queue_changed\",\"previous\":[],\"upcoming\":[{\"uid\":\"u1\",\"source\":\"queue\",\"item\":" + item + "},{\"uid\":\"u2\",\"source\":\"context\",\"item\":{}},{\"uid\":\"u3\",\"source\":\"autoplay\",\"item\":{\"uri\":\"spotify:track:Q3\",\"decorations\":{\"identity\":{\"name\":\"Third\"}}}}]}", t0);
                Eq(s.Upcoming.Count, 2, "queue: empty items dropped");
                Check(s.Upcoming[0].Source == "queue" && s.Upcoming[1].Item.Title == "Third", "queue entries");
                s.Apply("{\"type\":\"error\",\"message\":\"not logged in\"}", t0);
                Eq(s.LastError, "not logged in", "error kept");
                s.Apply("{\"type\":\"command_result\",\"command\":\"pause\"}", t0);
                Check(s.LastCommand == "pause" && s.LastError == "", "command result clears the error");
                s.Apply("{\"type\":\"device_changed\",\"is_active\":false,\"device_name\":\"Forest Focus\"}", t0);
                Check(!s.IsActive, "device event");
                s.Apply("{\"type\":\"context_changed\",\"context\":{\"uri\":\"spotify:album:BBB\",\"decorations\":{\"identity\":{\"name\":\"After Hours\"}}}}", t0);
                Eq(s.ContextUri, "spotify:album:BBB", "context event");
                s.Apply("{\"type\":\"auth_state\",\"logged_in\":false,\"is_active\":false,\"device_name\":\"Forest Focus\"}", t0);
                Check(!s.LoggedIn && s.Status == "idle" && s.Item.IsEmpty && s.Upcoming.Count == 0, "logout clears playback");
            });

            Run("spotify player: junk and unknown messages are harmless", () =>
            {
                var s = new SoloistState();
                DateTime t = DateTime.UtcNow;
                Check(s.Apply("not json", t) == null, "garbage");
                Check(s.Apply("[1,2,3]", t) == null, "array at top level");
                Check(s.Apply("{\"no_type\":1}", t) == null, "no type");
                Eq(s.Apply("{\"type\":\"something_new\",\"x\":1}", t), "something_new", "unknown type is reported but changes nothing");
                s.Apply("{\"type\":\"playback_state\",\"status\":\"weird\",\"item\":null,\"position\":\"oops\",\"volume\":\"loud\",\"options\":7,\"available_actions\":[]}", t);
                Check(s.Status == "idle" && s.Item.IsEmpty && s.Volume == -1, "wrong field types fall back to safe values");
                s.Apply("{\"type\":\"track_changed\",\"item\":{\"decorations\":{\"visual_identity\":{\"cover\":[{\"url\":\"http://plain.example/x\",\"size\":\"default\"},{\"url\":\"file:///c:/x\"}]}}}}", t);
                Eq(s.Item.CoverUrl, "", "only https cover urls are accepted");
            });

            Run("spotify player: commands", () =>
            {
                Eq(SoloistState.Cmd("pause"), "{\"type\":\"command\",\"command\":\"pause\"}", "plain");
                Eq(SoloistState.Cmd("seek", "position_ms", 61500), "{\"type\":\"command\",\"command\":\"seek\",\"position_ms\":61500}", "integer parameter");
                Eq(SoloistState.Cmd("play", "uri", "spotify:track:A\"B"), "{\"type\":\"command\",\"command\":\"play\",\"uri\":\"spotify:track:A\\\"B\"}", "string parameter is escaped");
                Eq(SoloistState.Cmd("set_shuffle", "enabled", true), "{\"type\":\"command\",\"command\":\"set_shuffle\",\"enabled\":true}", "bool parameter");
                string[] off = SoloistState.RepeatCommands("off"), ctx = SoloistState.RepeatCommands("context"), trk = SoloistState.RepeatCommands("track");
                Check(off[0].Contains("set_repeat_track") && off[0].Contains("false") && off[1].Contains("set_repeat_context") && off[1].Contains("false"), "repeat off: track false, then context false");
                Check(ctx[0].Contains("set_repeat_track") && ctx[0].Contains("false") && ctx[1].Contains("set_repeat_context") && ctx[1].Contains("true"), "repeat all: track false, then context true");
                Check(trk[0].Contains("set_repeat_context") && trk[0].Contains("false") && trk[1].Contains("set_repeat_track") && trk[1].Contains("true"), "repeat one: context false, then track true");
                object v;
                foreach (string c in off.Concat(ctx).Concat(trk)) Check(Json.TryParse(c, out v), "valid json: " + c);
            });

            Run("lyrics: what to ask the lyrics library for", () =>
            {
                string t, a;
                LyricQuery.Clean("Blank Space", "Taylor Swift", "1989", false, out t, out a);
                Check(t == "Blank Space" && a == "Taylor Swift", "a plain title is left alone");
                LyricQuery.Clean("Bohemian Rhapsody - Remastered 2011", "Queen", "A Night at the Opera", false, out t, out a);
                Eq(t, "Bohemian Rhapsody", "edition suffix after a dash goes");
                LyricQuery.Clean("Oasis - Live Forever (Official HD Remastered Video)", "OasisVEVO", "", true, out t, out a);
                Check(t == "Live Forever" && a == "Oasis", "video site: 'Artist - Song (Official Video)' -> " + a + " / " + t);
                LyricQuery.Clean("Live Forever - Remastered", "Oasis", "Definitely Maybe", true, out t, out a);
                Check(t == "Live Forever" && a == "Oasis", "music site in a browser (has an album): the title is not split -> " + a + " / " + t);
                LyricQuery.Clean("(I Can't Get No) Satisfaction - Mono Version", "The Rolling Stones", "Out of Our Heads", false, out t, out a);
                Eq(t, "(I Can't Get No) Satisfaction", "brackets that belong to the name stay");
                LyricQuery.Clean("Sunflower (feat. Swae Lee)", "Post Malone, Swae Lee", "Hollywood's Bleeding", false, out t, out a);
                Check(t == "Sunflower" && a == "Post Malone, Swae Lee", "featured artists leave the title");
                Eq(LyricQuery.PrimaryArtist(a), "Post Malone", "first artist of several");
                LyricQuery.Clean("Song feat. Someone Else", "Artist", "Album", false, out t, out a);
                Eq(t, "Song", "feat. without brackets");
                LyricQuery.Clean("Jay-Z - 99 Problems", "Some Channel", "", true, out t, out a);
                Check(t == "99 Problems" && a == "Jay-Z", "a hyphen inside a name is not a separator -> " + a + " / " + t);
                LyricQuery.Clean("Some Song [Official Audio]", "Artist - Topic", "", true, out t, out a);
                Check(t == "Some Song" && a == "Artist", "auto-generated channel names -> " + a + " / " + t);
                LyricQuery.Clean("1999 (2019 Remaster)", "Prince", "1999", false, out t, out a);
                Eq(t, "1999", "a title that is a year survives");
                LyricQuery.Clean(null, null, null, true, out t, out a);
                Check(t == "" && a == "", "nothing in, nothing out");
                Eq(LyricQuery.PrimaryArtist("Simon & Garfunkel"), "Simon", "split on &");
                Eq(LyricQuery.PrimaryArtist("Queen"), "Queen", "single artist");
                Eq(LyricQuery.PrimaryArtist(""), "", "empty artist");
                Eq(LyricQuery.Key("AC/DC - Back In Black!"), "acdcbackinblack", "loose comparison key");
                Eq(LyricQuery.Key("Beyoncé"), "beyonce", "accents do not matter");
                // from a browser only clear songs are looked up: what you watch is not sent anywhere
                Check(LyricQuery.SongInBrowser("Live Forever", "Oasis", "Definitely Maybe"), "browser: a music site names the album");
                Check(LyricQuery.SongInBrowser("Oasis - Live Forever (Official HD Remastered Video)", "OasisVEVO", ""), "browser: an artist's VEVO channel");
                Check(LyricQuery.SongInBrowser("Some Song", "Artist - Topic", ""), "browser: an auto-generated artist channel");
                Check(LyricQuery.SongInBrowser("Artist - Song (Official Video)", "Some Channel", ""), "browser: official video");
                Check(LyricQuery.SongInBrowser("Artist - Song (Official 4K Video)", "Some Channel", ""), "browser: official ... video");
                Check(LyricQuery.SongInBrowser("Artist - Song [Official Audio]", "Some Channel", ""), "browser: official audio");
                Check(LyricQuery.SongInBrowser("Artist - Song (Lyrics)", "Some Channel", ""), "browser: (Lyrics)");
                Check(LyricQuery.SongInBrowser("Artist - Song [MV]", "Some Channel", ""), "browser: [MV]");
                Check(LyricQuery.SongInBrowser("Artist - Song (Official Music Video)", "Some Channel", ""), "browser: official music video");
                Check(!LyricQuery.SongInBrowser("How to build a PC - full guide", "Tech Channel", ""), "browser: a tutorial is not looked up");
                Check(!LyricQuery.SongInBrowser("Minecraft - Episode 5", "Some Gamer", ""), "browser: a game video is not looked up");
                Check(!LyricQuery.SongInBrowser("Big Film (Official Trailer)", "A Studio", ""), "browser: a trailer is not looked up");
                Check(!LyricQuery.SongInBrowser("Best audio settings for ranked", "Some Channel", ""), "browser: the word audio alone is not enough");
                Check(!LyricQuery.SongInBrowser("My video about lyrics writing", "Some Channel", ""), "browser: the word lyrics alone is not enough");
                Check(!LyricQuery.SongInBrowser(null, null, null), "browser: nothing in, nothing sent");
            });

            Run("music or not", () =>
            {
                Check(MediaApp.LooksLikeMusic("spotify-light", true, "", 0, false), "the light Spotify player is always music");
                Check(MediaApp.LooksLikeMusic("win:Spotify.exe", false, "", 200000, false), "a music app");
                Check(MediaApp.LooksLikeMusic("win:chrome", false, "Some Album", 200000, false), "a browser tab that reports an album");
                Check(!MediaApp.LooksLikeMusic("win:chrome", false, "", 200000, false), "a browser tab with no album and no lyrics is a video");
                Check(MediaApp.LooksLikeMusic("win:msedge", false, "", 200000, true), "... unless lyrics were found for it");
                Check(!MediaApp.LooksLikeMusic("win:Spotify.exe", false, "x", 45 * 60000.0, false), "45 minutes is a podcast or a mix");
                Check(!MediaApp.LooksLikeMusic("win:Microsoft.ZuneVideo_8wekyb3d8bbwe!Microsoft.ZuneVideo", false, "", 0, false), "a video player");
            });

            Run("duet: which page is remembered", () =>
            {
                Eq(AppSettings.DuetPageToRemember("https://claude.ai/chat/0a1b2c3d-1111-2222-3333-444455556666"), "https://claude.ai/chat/0a1b2c3d-1111-2222-3333-444455556666", "a chat");
                Eq(AppSettings.DuetPageToRemember("https://claude.ai/new?q=secret+prompt#frag"), "https://claude.ai/new", "the query and fragment are dropped");
                Eq(AppSettings.DuetPageToRemember("https://claude.ai/"), "https://claude.ai/", "home");
                Eq(AppSettings.DuetPageToRemember("https://claude.ai/logout"), null, "never the sign-out step");
                Eq(AppSettings.DuetPageToRemember("https://claude.ai/login?returnTo=%2Fnew"), null, "never the sign-in step");
                Eq(AppSettings.DuetPageToRemember("https://claude.ai/magic-link#abc123:token"), null, "never a one-time link");
                Eq(AppSettings.DuetPageToRemember("https://claude.ai/api/auth/callback/google?code=1"), null, "never a sign-in return address");
                Eq(AppSettings.DuetPageToRemember("https://support.claude.ai/hc/articles/1"), null, "side sites are not the app");
                Eq(AppSettings.DuetPageToRemember("https://accounts.google.com/o/oauth2/auth"), null, "another site");
                Eq(AppSettings.DuetPageToRemember("http://claude.ai/new"), null, "not without https");
                Eq(AppSettings.DuetPageToRemember("https://claude.ai.evil.example/new"), null, "a look-alike host");
                Eq(AppSettings.DuetPageToRemember(null), null, "nothing");
                Eq(AppSettings.DuetPageToRemember("https://claude.ai/" + new string('a', 400)), null, "an absurdly long path");
                var s = new AppSettings();
                s.DuetUrl = "https://example.com/";
                s.Normalize();
                Eq(s.DuetUrl, AppSettings.DefaultDuetUrl, "a remembered page that is not Claude's is replaced on load");
            });

            Run("mixer: what a program is called", () =>
            {
                Eq(MixerName.For(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "Google Chrome"), "Google Chrome", "the program's own description wins");
                Eq(MixerName.Key(@"C:\Program Files\Google\Chrome\Application\chrome.exe"), "chrome", "programs are grouped by file name");
                Eq(MixerName.Key("Discord.EXE"), "discord", "the key ignores case and .exe");
                Eq(MixerName.Key("D:/Games/Some Game/Game.exe"), "game", "forward slashes too");
                Eq(MixerName.Key(null), "", "no name, no key");
                Eq(MixerName.For("VALORANT-Win64-Shipping.exe", ""), "VALORANT", "a game's build suffix goes");
                Eq(MixerName.For("SomeGame_x64.exe", null), "SomeGame", "x64 goes");
                Eq(MixerName.For("my-little_tool.exe", "  "), "My little tool", "dashes and underscores become spaces");
                Eq(MixerName.For("cs2.exe", ""), "Counter-Strike 2", "a known short name");
                Eq(MixerName.For(@"C:\Users\me\AppData\Local\ForestFocus\spotify\bin\soloist.exe", "whatever it says"), "Spotify light player", "Spotify's light player is called what the Music tab calls it");
                Eq(MixerName.For("RobloxPlayerBeta.exe", "Roblox Game Client"), "Roblox", "known names beat the description");
                Eq(MixerName.For("javaw.exe", "OpenJDK Platform binary"), "OpenJDK Platform binary", "an honest description is kept");
                Eq(MixerName.For("thing.exe", "A description that goes on and on and on for far too long to fit"), "Thing", "an over-long description is not used");
                Eq(MixerName.For("thing.exe", "thing.exe"), "Thing", "a description that is just the file name is not used");
                Eq(MixerName.For("tool.exe", "Line one\r\n\tline   two"), "Line one line two", "one line, single spaces");
                Eq(MixerName.For("", ""), "A program", "nothing to go on");
                Eq(MixerName.For(null, null), "A program", "nulls");
                string longName = MixerName.For(new string('a', 80) + ".exe", "");
                Check(longName.Length <= MixerName.MaxLength && longName.EndsWith("…"), "a very long file name is cut (" + longName.Length + ")");
                Eq(MixerName.For("x.exe", "x"), "X", "a one-letter description is not a name");

                Eq(MixerName.Status(0.72, false, false), "72%", "level as a percentage");
                Eq(MixerName.Status(0.72, false, true), "72% · playing", "playing now");
                Eq(MixerName.Status(0.72, true, true), "Muted", "muted says so");
                Eq(MixerName.Status(0.004, false, false), "0%", "rounds down");
                Eq(MixerName.Status(0.995, false, false), "100%", "rounds up");
                Eq(MixerName.Percent(1.7), 100, "never above 100");
                Eq(MixerName.Percent(-0.2), 0, "never below 0");
                Eq(MixerName.Percent(double.NaN), 0, "not a number -> 0");

                var s = new AppSettings();
                s.ToolsView = "Mixer";
                s.Normalize();
                Eq(s.ToolsView, "Mixer", "the mixer is remembered as the open tool");
                s.ToolsView = "Nonsense";
                s.Normalize();
                Eq(s.ToolsView, "PC", "an unknown tool falls back to the PC view");
            });
        }
    }
}
