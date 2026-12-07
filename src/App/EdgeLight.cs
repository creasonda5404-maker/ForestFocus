using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>One display to light: its full bounds in pixels, its scale, and the island window the light stays beneath.</summary>
    internal struct LightArea
    {
        public int L, T, W, H;
        public double Scale;
        public IntPtr Above;
    }

    /// <summary>
    /// A soft light along the edges of the screen in the colours of the album cover, breathing with the music.
    ///
    /// It is four thin see-through strips per display (never one screen-sized window), the mouse goes straight through
    /// them, they never take focus, and they only exist while music plays: when it stops they fade out and are removed,
    /// and the thread behind them sleeps without using any processor time. Everything here runs on its own
    /// low-priority thread so the rest of the app never waits for it.
    /// </summary>
    internal sealed class EdgeLight : IDisposable
    {
        private readonly object _gate = new object();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private Thread _thread;
        private bool _on, _reduced, _quit, _failed;
        private int _strength = 2, _layout, _coloursVer;
        private Rgb[] _colours = { Palette.Neutral };
        private LightArea[] _areas = new LightArea[0];

        /// <summary>True while the strips are (or are about to be) on screen.</summary>
        public bool On { get { lock (_gate) return _on; } }

        public void Set(bool on, int strength, bool reduced, LightArea[] areas)
        {
            if (areas == null) areas = new LightArea[0];
            if (areas.Length == 0) on = false;
            lock (_gate)
            {
                if (_failed || _quit) return;
                if (!on && !_on) return; // already dark: nothing to wake the thread for
                bool sameLayout = strength == _strength && Same(areas, _areas);
                if (on == _on && reduced == _reduced && sameLayout) return;
                _on = on;
                _reduced = reduced;
                if (!sameLayout && areas.Length > 0)
                {
                    _strength = strength;
                    _areas = areas;
                    _layout++;
                }
                if (on && _thread == null)
                {
                    _thread = new Thread(Run) { IsBackground = true, Name = "Forest Focus light", Priority = ThreadPriority.BelowNormal };
                    _thread.Start();
                }
            }
            _wake.Set();
        }

        public void SetColours(Rgb[] colours)
        {
            if (colours == null || colours.Length == 0) colours = new[] { Palette.Neutral };
            lock (_gate)
            {
                if (SameColours(colours, _colours)) return;
                _colours = colours;
                _coloursVer++;
            }
            _wake.Set();
        }

        private static bool Same(LightArea[] a, LightArea[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i].L != b[i].L || a[i].T != b[i].T || a[i].W != b[i].W || a[i].H != b[i].H || a[i].Scale != b[i].Scale || a[i].Above != b[i].Above) return false;
            return true;
        }

        private static bool SameColours(Rgb[] a, Rgb[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i].R != b[i].R || a[i].G != b[i].G || a[i].B != b[i].B) return false;
            return true;
        }

        public void Dispose()
        {
            Thread t;
            lock (_gate) { _quit = true; _on = false; t = _thread; }
            _wake.Set();
            if (t != null) { try { t.Join(1200); } catch (Exception) { } }
        }

        // ================================================================================ the light itself (worker thread)

        private sealed class Strip
        {
            public IntPtr Hwnd, Dc, Bmp, OldBmp, Bits;
            public int X, Y, W, H;
            public int[] Px;
            public bool Horizontal;   // top / bottom (full width, both corners) or left / right (between the corners)
            public bool Far;          // bottom or right: the bright edge is the last row / column
            public double Start, Step;// position along the screen's outline (0..1) of the first pixel, and per pixel
            public byte[] Fall;       // strength by distance from the screen edge
            public int[] Cr, Cg, Cb;  // colour per 8-pixel block along the strip
            public int[] Line;
            public bool Shown;
        }

        private bool _cheapAlpha = true;

        private void Run()
        {
            var strips = new List<Strip>();
            var beat = new BeatEnvelope();
            double fade = 0, phase = 0, mix = 1, sincePaint = 1e9;
            Rgb[] from = { Palette.Neutral }, to = { Palette.Neutral };
            int builtLayout = -1, seenColours = -1;
            int lastAlpha = -1;
            long last = Stopwatch.GetTimestamp();
            try
            {
                while (true)
                {
                    bool on, reduced;
                    int strength, layout, coloursVer;
                    Rgb[] colours;
                    LightArea[] areas;
                    lock (_gate)
                    {
                        if (_quit) break;
                        on = _on; reduced = _reduced; strength = _strength; layout = _layout; coloursVer = _coloursVer; colours = _colours; areas = _areas;
                    }
                    if (!on && fade <= 0.004)
                    {
                        // dark: remove the strips and sleep until there is music again
                        Destroy(strips);
                        builtLayout = -1;
                        fade = 0;
                        lastAlpha = -1;
                        Loudness.Done(Loudness.Light);
                        beat.Reset();
                        _wake.WaitOne();
                        last = Stopwatch.GetTimestamp();
                        continue;
                    }
                    long nowT = Stopwatch.GetTimestamp();
                    double dt = (nowT - last) / (double)Stopwatch.Frequency;
                    last = nowT;
                    if (dt > 0.25) dt = 0.25;

                    if (layout != builtLayout)
                    {
                        Destroy(strips);
                        foreach (LightArea a in areas) Build(strips, a, strength);
                        builtLayout = layout;
                        sincePaint = 1e9;
                        lastAlpha = -1;
                    }
                    if (coloursVer != seenColours)
                    {
                        from = to;
                        to = colours;
                        mix = seenColours < 0 ? 1 : 0; // a new cover fades in over the old one
                        seenColours = coloursVer;
                        sincePaint = 1e9;
                    }
                    if (mix < 1) { mix = Math.Min(1, mix + dt / 1.4); sincePaint = 1e9; }

                    fade += ((on ? 1 : 0) - fade) * (1 - Math.Exp(-dt / (on ? 0.45 : 0.55)));
                    if (on && fade > 0.995) fade = 1;

                    double pulse = 0;
                    if (!reduced)
                    {
                        double peak = Loudness.Peak(Loudness.Light); // the app's one meter, shared with the small island
                        pulse = beat.Step(peak, dt);
                        phase += dt / 28.0;
                        if (phase > 1) phase -= 1;
                    }

                    sincePaint += dt;
                    bool paint = sincePaint >= (reduced ? 1e8 : 0.1);
                    if (paint)
                    {
                        foreach (Strip s in strips) Paint(s, from, to, mix, phase);
                        sincePaint = 0;
                    }
                    int alpha = (int)Math.Round(255 * fade * (reduced ? 0.8 : 0.52 + 0.48 * pulse));
                    if (alpha < 0) alpha = 0;
                    if (alpha > 255) alpha = 255;
                    if (paint || alpha != lastAlpha)
                    {
                        foreach (Strip s in strips) Present(s, (byte)alpha, paint);
                        lastAlpha = alpha;
                    }
                    Pump();
                    _wake.WaitOne(33);
                }
            }
            catch (Exception)
            {
                lock (_gate) { _failed = true; _on = false; }
            }
            finally
            {
                try { Destroy(strips); } catch (Exception) { }
                Loudness.Done(Loudness.Light);
            }
        }

        private static void Build(List<Strip> strips, LightArea a, int strength)
        {
            if (a.W < 200 || a.H < 200) return;
            double scale = a.Scale <= 0 ? 1 : a.Scale;
            int t = (int)Math.Round(scale * (strength <= 1 ? 46 : (strength == 2 ? 70 : 100)));
            t = Math.Max(8, Math.Min(t, Math.Min(a.W, a.H) / 4));
            double peak = strength <= 1 ? 0.40 : (strength == 2 ? 0.60 : 0.80);
            var fall = new byte[t];
            for (int d = 0; d < t; d++) fall[d] = (byte)Math.Round(255 * peak * Math.Pow(1 - d / (double)t, 2.4));
            double p = 2.0 * (a.W + a.H);
            // clockwise around the screen: top (left to right), right (down), bottom (right to left), left (up)
            Add(strips, Make(a.L, a.T, a.W, t, true, false, 0, 1 / p, fall, a.Above));
            Add(strips, Make(a.L + a.W - t, a.T + t, t, a.H - 2 * t, false, true, (a.W + t) / p, 1 / p, fall, a.Above));
            Add(strips, Make(a.L, a.T + a.H - t, a.W, t, true, true, (2.0 * a.W + a.H) / p, -1 / p, fall, a.Above));
            Add(strips, Make(a.L, a.T + t, t, a.H - 2 * t, false, false, (2.0 * a.W + 2.0 * a.H - t) / p, -1 / p, fall, a.Above));
        }

        private static void Add(List<Strip> strips, Strip s) { if (s != null) strips.Add(s); }

        private static Strip Make(int x, int y, int w, int h, bool horizontal, bool far, double start, double step, byte[] fall, IntPtr above)
        {
            if (w <= 0 || h <= 0) return null;
            var s = new Strip { X = x, Y = y, W = w, H = h, Horizontal = horizontal, Far = far, Start = start, Step = step, Fall = fall, Px = new int[w * h] };
            int blocks = ((horizontal ? w : h) + 7) >> 3;
            s.Cr = new int[blocks]; s.Cg = new int[blocks]; s.Cb = new int[blocks];
            s.Line = new int[w];
            const int WS_POPUP = unchecked((int)0x80000000);
            const int EX = 0x00080000 | 0x00000020 | 0x08000000 | 0x00000080 | 0x00000008; // layered, click-through, never active, no taskbar button, topmost
            s.Hwnd = CreateWindowEx(EX, "Static", "Forest Focus light", WS_POPUP, x, y, w, h, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            if (s.Hwnd == IntPtr.Zero) return null;
            var bi = new BITMAPINFO();
            bi.Size = 40; bi.Width = w; bi.Height = -h; bi.Planes = 1; bi.BitCount = 32; bi.Compression = 0;
            s.Dc = CreateCompatibleDC(IntPtr.Zero);
            s.Bmp = CreateDIBSection(s.Dc, ref bi, 0, out s.Bits, IntPtr.Zero, 0);
            if (s.Dc == IntPtr.Zero || s.Bmp == IntPtr.Zero || s.Bits == IntPtr.Zero) { Free(s); return null; }
            s.OldBmp = SelectObject(s.Dc, s.Bmp);
            // just beneath the island (which is also "always on top"), so the island itself stays crisp
            SetWindowPos(s.Hwnd, above != IntPtr.Zero ? above : new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            return s;
        }

        private static void Free(Strip s)
        {
            if (s.Dc != IntPtr.Zero && s.OldBmp != IntPtr.Zero) SelectObject(s.Dc, s.OldBmp);
            if (s.Bmp != IntPtr.Zero) DeleteObject(s.Bmp);
            if (s.Dc != IntPtr.Zero) DeleteDC(s.Dc);
            if (s.Hwnd != IntPtr.Zero) DestroyWindow(s.Hwnd);
            s.Hwnd = s.Dc = s.Bmp = s.OldBmp = s.Bits = IntPtr.Zero;
        }

        private static void Destroy(List<Strip> strips)
        {
            foreach (Strip s in strips) Free(s);
            strips.Clear();
        }

        private static void Colour(Rgb[] from, Rgb[] to, double mix, double phase, double pos, out int r, out int g, out int b)
        {
            Rgb c = Palette.Loop(to, pos + phase);
            double cr = c.R, cg = c.G, cb = c.B;
            if (mix < 1)
            {
                Rgb o = Palette.Loop(from, pos + phase);
                cr = o.R + (cr - o.R) * mix; cg = o.G + (cg - o.G) * mix; cb = o.B + (cb - o.B) * mix;
            }
            // a slow swell of brightness travels the other way, so even a one-colour cover feels alive
            double wave = 0.84 + 0.16 * Math.Sin(2 * Math.PI * (pos * 3 - phase * 5));
            r = (int)(cr * wave); g = (int)(cg * wave); b = (int)(cb * wave);
        }

        private static int Pack(int a, int r, int g, int b)
        {
            // premultiplied, as layered windows expect
            return (a << 24) | ((r * a / 255) << 16) | ((g * a / 255) << 8) | (b * a / 255);
        }

        private static void Paint(Strip s, Rgb[] from, Rgb[] to, double mix, double phase)
        {
            int[] px = s.Px;
            byte[] fall = s.Fall;
            int t = fall.Length;
            int[] cr = s.Cr, cg = s.Cg, cb = s.Cb;
            for (int k = 0; k < cr.Length; k++) Colour(from, to, mix, phase, s.Start + s.Step * (k * 8 + 4), out cr[k], out cg[k], out cb[k]);
            if (s.Horizontal)
            {
                int w = s.W, end = w - t;
                for (int y = 0; y < s.H; y++)
                {
                    int ay = fall[s.Far ? s.H - 1 - y : y];
                    int row = y * w;
                    // where two edges meet, their light adds up softly
                    for (int x = 0; x < t; x++)
                    {
                        int ax = fall[x];
                        int k = x >> 3;
                        px[row + x] = Pack(ax + ay - (ax * ay + 127) / 255, cr[k], cg[k], cb[k]);
                    }
                    for (int x = end; x < w; x++)
                    {
                        int ax = fall[w - 1 - x];
                        int k = x >> 3;
                        px[row + x] = Pack(ax + ay - (ax * ay + 127) / 255, cr[k], cg[k], cb[k]);
                    }
                    int x0 = t;
                    while (x0 < end)
                    {
                        int k = x0 >> 3;
                        int x1 = Math.Min(end, (k + 1) << 3);
                        int v = Pack(ay, cr[k], cg[k], cb[k]);
                        for (int x = x0; x < x1; x++) px[row + x] = v;
                        x0 = x1;
                    }
                }
            }
            else
            {
                int w = s.W;
                int[] line = s.Line;
                for (int y0 = 0; y0 < s.H; y0 += 8)
                {
                    int k = y0 >> 3;
                    for (int x = 0; x < w; x++) line[x] = Pack(fall[s.Far ? w - 1 - x : x], cr[k], cg[k], cb[k]);
                    int y1 = Math.Min(s.H, y0 + 8);
                    for (int y = y0; y < y1; y++) Array.Copy(line, 0, px, y * w, w);
                }
            }
        }

        private void Present(Strip s, byte alpha, bool pixelsChanged)
        {
            var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 };
            if (!pixelsChanged && s.Shown && _cheapAlpha)
            {
                // only the overall strength changed: no need to hand the picture over again
                if (UpdateLayeredWindowAlpha(s.Hwnd, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, ref blend, 2)) return;
                _cheapAlpha = false;
            }
            Marshal.Copy(s.Px, 0, s.Bits, s.Px.Length);
            var dst = new POINT { X = s.X, Y = s.Y };
            var size = new SIZE { W = s.W, H = s.H };
            var src = new POINT();
            UpdateLayeredWindow(s.Hwnd, IntPtr.Zero, ref dst, ref size, s.Dc, ref src, 0, ref blend, 2);
            if (!s.Shown) { ShowWindow(s.Hwnd, 4); s.Shown = true; } // 4 = show without activating
        }

        private static void Pump()
        {
            MSG m;
            int guard = 0;
            while (guard++ < 200 && PeekMessage(out m, IntPtr.Zero, 0, 0, 1))
            {
                TranslateMessage(ref m);
                DispatchMessage(ref m);
            }
        }

        // ================================================================================ Win32

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int W, H; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public int Size, Width, Height;
            public short Planes, BitCount;
            public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
            public int Colours;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct MSG { public IntPtr Hwnd; public uint Message; public IntPtr WParam, LParam; public uint Time; public int X, Y; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT dst, ref SIZE size, IntPtr hdcSrc, ref POINT src, int key, ref BLENDFUNCTION blend, int flags);
        [DllImport("user32.dll", EntryPoint = "UpdateLayeredWindow")]
        private static extern bool UpdateLayeredWindowAlpha(IntPtr hwnd, IntPtr hdcDst, IntPtr dst, IntPtr size, IntPtr hdcSrc, IntPtr src, int key, ref BLENDFUNCTION blend, int flags);
        [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG m);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    }
}
