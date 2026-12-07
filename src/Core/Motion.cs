using System;

namespace ForestFocus.Core
{
    /// <summary>How the island opens and folds: the spring it always had, or "liquid" (it pours open like a drop
    /// of water, and is drawn back up into the small island, landing with a small wobble).</summary>
    public enum MotionStyle { Spring, Liquid }

    /// <summary>One moment of a morph: the shell's size (DIP), its corner radius, how much of the dashboard's own
    /// background shows, and the content's cross-fade (the view that leaves, the view that comes, and its slide).</summary>
    public struct MotionFrame
    {
        public double W, H, Radius, Theme, OldOpacity, NewOpacity, NewShift;
        /// <summary>0..1: time through the morph (used to place the shell when its size does not change).</summary>
        public double Progress;
        public bool Done;
    }

    /// <summary>
    /// The island's open / fold motion as plain functions of time, so it can be drawn frame by frame, shown in
    /// pictures and tested. Spring = the motion the app always had (the same numbers as its WPF animations);
    /// Liquid = height and width on two springs a moment apart (the shell pours open, then settles with a small
    /// overshoot), round corners while it moves, and on folding a short pull before it is drawn up, then a
    /// little wobble as it lands.
    /// </summary>
    public static class Motion
    {
        // Liquid: the numbers that shape it (seconds; damping 1 = no overshoot)
        private const double OpenHeightResponse = 0.42, OpenHeightDamping = 0.74;
        private const double OpenWidthResponse = 0.46, OpenWidthDamping = 0.64, OpenWidthDelay = 0.04;
        private const double OpenLength = 0.80;
        private const double FoldWidthTime = 0.24, FoldHeightTime = 0.25, FoldHeightDelay = 0.035, FoldPull = 0.7;
        private const double WobbleDecay = 0.085, WobblePeriod = 0.17, WobbleHeight = 0.16, WobbleWidth = 0.14;
        private const double FoldSettle = 0.36;

        /// <summary>Seconds from start to rest.</summary>
        public static double Length(MotionStyle style, bool growing)
        {
            if (style == MotionStyle.Spring) return growing ? 0.48 : 0.38; // the shell (0.48 / 0.32) and the content's slide
            return growing ? OpenLength : FoldHeightDelay + FoldHeightTime + FoldSettle;
        }

        /// <summary>The step response of a damped spring from 0 to 1 (overshoots when damping is below 1).</summary>
        public static double SpringStep(double t, double response, double damping)
        {
            if (t <= 0) return 0;
            double w0 = 2 * Math.PI / response;
            if (damping >= 1) return 1 - (1 + w0 * t) * Math.Exp(-w0 * t);
            double wd = w0 * Math.Sqrt(1 - damping * damping);
            return 1 - Math.Exp(-damping * w0 * t) * (Math.Cos(wd * t) + damping * w0 / wd * Math.Sin(wd * t));
        }

        /// <summary>Ease-in with a short pull back first (the "back" curve); <paramref name="s"/> = how far back.</summary>
        public static double BackIn(double u, double s)
        {
            u = Clamp01(u);
            return u * u * ((s + 1) * u - s);
        }

        /// <summary>The app's own spring ease (Visuals.SpringEase).</summary>
        public static double AppSpring(double u)
        {
            if (u >= 1) return 1;
            if (u <= 0) return 0;
            return 1 - Math.Exp(-7.0 * u) * Math.Cos(2 * Math.PI * 1.05 * u);
        }

        public static double CubicOut(double u) { u = Clamp01(u); double v = 1 - u; return 1 - v * v * v; }

        public static double CubicInOut(double u)
        {
            u = Clamp01(u);
            return u < 0.5 ? 4 * u * u * u : 1 - Math.Pow(-2 * u + 2, 3) / 2;
        }

        public static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }

        /// <summary>The morph from one shell size to another at <paramref name="t"/> seconds.</summary>
        public static MotionFrame At(MotionStyle style, double t, double fromW, double fromH, double toW, double toH,
                                     double fromR, double toR, double fromTheme, double toTheme)
        {
            bool growing = toW * toH >= fromW * fromH;
            double len = Length(style, growing);
            if (t < 0) t = 0;
            var f = new MotionFrame { Progress = Clamp01(t / len) };
            if (t >= len)
            {
                f.W = toW; f.H = toH; f.Radius = toR; f.Theme = toTheme;
                f.OldOpacity = 0; f.NewOpacity = 1; f.NewShift = 0; f.Progress = 1; f.Done = true;
                return f;
            }
            if (style == MotionStyle.Spring) Spring(ref f, t, growing, fromW, fromH, toW, toH, fromR, toR, fromTheme, toTheme);
            else if (growing) LiquidOpen(ref f, t, fromW, fromH, toW, toH, fromR, toR, fromTheme, toTheme);
            else LiquidFold(ref f, t, fromW, fromH, toW, toH, fromR, toR, fromTheme, toTheme);
            if (f.W < 1) f.W = 1;
            if (f.H < 1) f.H = 1;
            return f;
        }

        private static void Spring(ref MotionFrame f, double t, bool growing, double fromW, double fromH, double toW, double toH,
                                   double fromR, double toR, double fromTheme, double toTheme)
        {
            double dur = growing ? 0.48 : 0.32;
            double u = Clamp01(t / dur);
            double p = growing ? AppSpring(u) : CubicInOut(u);
            f.W = fromW + (toW - fromW) * p;
            f.H = fromH + (toH - fromH) * p;
            f.Radius = fromR + (toR - fromR) * CubicOut(u);
            f.Theme = fromTheme + (toTheme - fromTheme) * Clamp01(t / (growing ? 0.36 : 0.22));
            Content(ref f, t, 0.11, growing ? 0.13 : 0.06, 0.26, 0.32, growing ? 8 : -3);
        }

        private static void LiquidOpen(ref MotionFrame f, double t, double fromW, double fromH, double toW, double toH,
                                       double fromR, double toR, double fromTheme, double toTheme)
        {
            double ph = SpringStep(t, OpenHeightResponse, OpenHeightDamping);
            double pw = SpringStep(t - OpenWidthDelay, OpenWidthResponse, OpenWidthDamping);
            f.W = fromW + (toW - fromW) * pw;
            f.H = fromH + (toH - fromH) * ph;
            f.Radius = Blob(f.W, f.H, fromR, toR, ph, pw, true);
            f.Theme = fromTheme + (toTheme - fromTheme) * CubicOut(t / 0.34);
            Content(ref f, t, 0.05, 0.16, 0.22, 0.34, 10); // the small island's leaf is gone before the shell has grown
        }

        private static void LiquidFold(ref MotionFrame f, double t, double fromW, double fromH, double toW, double toH,
                                       double fromR, double toR, double fromTheme, double toTheme)
        {
            // The reverse of opening: the sides pull in first, then it is drawn up into the small island.
            double pw = BackIn(t / FoldWidthTime, FoldPull);
            double ph = BackIn((t - FoldHeightDelay) / FoldHeightTime, FoldPull);
            f.W = fromW + (toW - fromW) * pw;
            f.H = fromH + (toH - fromH) * ph;
            // Landed: a small wobble that dies away (narrower and flatter first, as a drop that has just arrived).
            f.W -= toW * WobbleWidth * Wobble(t - FoldWidthTime);
            f.H -= toH * WobbleHeight * Wobble(t - FoldHeightDelay - FoldHeightTime);
            f.Radius = Blob(f.W, f.H, fromR, toR, ph, pw, false);
            f.Theme = fromTheme + (toTheme - fromTheme) * Clamp01(t / 0.2);
            Content(ref f, t, 0.09, FoldHeightDelay + FoldHeightTime, 0.06, 0.10, 0); // the leaf comes back as it lands
        }

        /// <summary>A damped wobble after landing: 0 before, starts at 0, dies away.</summary>
        public static double Wobble(double since)
        {
            if (since <= 0) return 0;
            return Math.Exp(-since / WobbleDecay) * Math.Sin(2 * Math.PI * since / WobblePeriod);
        }

        /// <summary>Corners stay rounder while the shell moves (a drop has no sharp corners): opening, it starts as a
        /// capsule and only slowly takes the dashboard's corners; folding, the corners round off on the way up. Never
        /// more than half of the shorter side.</summary>
        private static double Blob(double w, double h, double fromR, double toR, double ph, double pw, bool opening)
        {
            double done = Clamp01(Math.Min(ph, pw));
            double plain = fromR + (toR - fromR) * Clamp01(ph);
            double cap = Math.Min(w, h) / 2;
            double round = opening ? Math.Pow(1 - done, 1.5) : 2 * done * (1 - done);
            double r = cap > plain ? plain + (cap - plain) * round : plain;
            return r > cap ? cap : (r < 0 ? 0 : r);
        }

        private static void Content(ref MotionFrame f, double t, double fadeOut, double delay, double fadeIn, double slide, double shift)
        {
            f.OldOpacity = 1 - Clamp01(t / fadeOut);
            f.NewOpacity = t <= delay ? 0 : Clamp01((t - delay) / fadeIn);
            f.NewShift = t <= delay ? shift : shift * (1 - CubicOut((t - delay) / slide));
        }
    }
}
