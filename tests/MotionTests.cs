using System;
using ForestFocus.Core;

namespace ForestFocus.Tests
{
    internal static partial class Program
    {
        /// <summary>Unit tests of the island's open / fold motion (the spring it always had, and "liquid").</summary>
        private static void MotionTests()
        {
            // the pill and the dashboard as the app has them (DIP)
            const double pw = 35, ph = 22, dw = 372, dh = 512, pr = 11, dr = 30;

            Run("Motion: the curves", () =>
            {
                Eq(Motion.SpringStep(0, 0.4, 0.7), 0.0, "a spring starts at 0");
                Eq(Motion.SpringStep(-1, 0.4, 0.7), 0.0, "and is 0 before it starts");
                Check(Math.Abs(Motion.SpringStep(3, 0.4, 0.7) - 1) < 1e-6, "and comes to rest at 1");
                double peak = 0;
                for (double t = 0; t < 2; t += 0.0005) peak = Math.Max(peak, Motion.SpringStep(t, 0.5, 0.64));
                double want = Math.Exp(-Math.PI * 0.64 / Math.Sqrt(1 - 0.64 * 0.64));
                Check(Math.Abs(peak - 1 - want) < 0.002, "its overshoot is the textbook one (" + Math.Round(peak - 1, 4) + " vs " + Math.Round(want, 4) + ")");
                double crit = 0;
                for (double t = 0; t < 2; t += 0.001) crit = Math.Max(crit, Motion.SpringStep(t, 0.5, 1.0));
                Check(crit <= 1 + 1e-9, "damping 1 never overshoots");
                Eq(Motion.BackIn(0, 0.7), 0.0, "the pull curve starts at 0");
                Eq(Motion.BackIn(1, 0.7), 1.0, "and ends at 1");
                Check(Motion.BackIn(0.27, 0.7) < 0, "it first goes the other way");
                Check(Motion.BackIn(0.27, 0.7) > -0.02, "but only a little");
                Eq(Motion.AppSpring(1), 1.0, "the app's spring ends at 1");
                Check(Math.Abs(Motion.AppSpring(0.5) - (1 - Math.Exp(-3.5) * Math.Cos(2 * Math.PI * 0.525))) < 1e-12, "the app's spring is the same formula as SpringEase");
                Eq(Motion.CubicOut(0), 0.0, "cubic out 0"); Eq(Motion.CubicOut(1), 1.0, "cubic out 1");
                Eq(Motion.CubicInOut(0.5), 0.5, "cubic in-out is half-way at half time");
                Eq(Motion.Wobble(0), 0.0, "no wobble before landing");
                Eq(Motion.Wobble(-0.1), 0.0, "no wobble before landing (earlier)");
                Check(Motion.Wobble(0.04) > 0, "the wobble starts one way");
                Check(Math.Abs(Motion.Wobble(0.5)) < 0.01, "and dies away");
            });

            Run("Motion: the spring it always had is unchanged", () =>
            {
                MotionFrame a = Motion.At(MotionStyle.Spring, 0, pw, ph, dw, dh, pr, dr, 0, 1);
                Eq(a.W, pw, "starts at the pill's width"); Eq(a.H, ph, "and height");
                MotionFrame m = Motion.At(MotionStyle.Spring, 0.24, pw, ph, dw, dh, pr, dr, 0, 1);
                double p = 1 - Math.Exp(-7.0 * 0.5) * Math.Cos(2 * Math.PI * 1.05 * 0.5);
                Check(Math.Abs(m.W - (pw + (dw - pw) * p)) < 1e-9, "half-way it is where the WPF spring animation puts it");
                Check(Math.Abs(m.Theme - 0.24 / 0.36) < 1e-9, "the background fades in over 360 ms");
                MotionFrame e = Motion.At(MotionStyle.Spring, 0.48, pw, ph, dw, dh, pr, dr, 0, 1);
                Check(e.Done && e.W == dw && e.H == dh && e.Radius == dr && e.Theme == 1, "done at 480 ms, exactly at the end");
                MotionFrame c = Motion.At(MotionStyle.Spring, 0.16, dw, dh, pw, ph, dr, pr, 1, 0);
                Check(Math.Abs(c.W - (dw + (pw - dw) * 0.5)) < 1e-9, "folding: half-way at 160 ms (cubic in-out over 320 ms)");
                Eq(Motion.Length(MotionStyle.Spring, true), 0.48, "open length");
            });

            Run("Motion: liquid opening", () =>
            {
                MotionFrame a = Motion.At(MotionStyle.Liquid, 0, pw, ph, dw, dh, pr, dr, 0, 1);
                Eq(a.W, pw, "starts as the pill (width)"); Eq(a.H, ph, "starts as the pill (height)");
                Eq(a.Radius, pr, "fully round at the start");
                Eq(a.OldOpacity, 1.0, "the pill's leaf is there at the start"); Eq(a.NewOpacity, 0.0, "the dashboard is not");
                MotionFrame early = Motion.At(MotionStyle.Liquid, 0.08, pw, ph, dw, dh, pr, dr, 0, 1);
                Check((early.H - ph) / (dh - ph) > (early.W - pw) / (dw - pw) + 0.05, "it pours down first: the height leads the width");
                double maxW = 0, maxH = 0, minW = 1e9, maxJump = 0;
                MotionFrame prev = a;
                bool roundOk = true, cornersOk = true;
                for (double t = 0.005; t < 0.8; t += 0.005)
                {
                    MotionFrame f = Motion.At(MotionStyle.Liquid, t, pw, ph, dw, dh, pr, dr, 0, 1);
                    maxW = Math.Max(maxW, f.W); maxH = Math.Max(maxH, f.H); minW = Math.Min(minW, f.W);
                    maxJump = Math.Max(maxJump, Math.Max(Math.Abs(f.W - prev.W), Math.Abs(f.H - prev.H)));
                    if (f.Radius > Math.Min(f.W, f.H) / 2 + 1e-9) roundOk = false;
                    double plain = Math.Min(pr + (dr - pr) * Motion.Clamp01((f.H - ph) / (dh - ph)), Math.Min(f.W, f.H) / 2);
                    if (t > 0.02 && t < 0.4 && f.Radius < plain - 1e-6) cornersOk = false;
                    prev = f;
                }
                Check(maxW > dw + 4, "the width overshoots a little (" + Math.Round(maxW - dw, 1) + " px), like a liquid settling");
                Check(maxW < dw + (dw - pw) * 0.08, "but never more than 8 % of the way");
                Check(maxH < dh + (dh - ph) * 0.04, "the height overshoots less than 4 %");
                Check(minW >= pw - 0.01, "it never gets narrower than the pill");
                double springJump = 0;
                for (double t = 0.005; t < 0.48; t += 0.005)
                    springJump = Math.Max(springJump, Motion.At(MotionStyle.Spring, t, pw, ph, dw, dh, pr, dr, 0, 1).H - Motion.At(MotionStyle.Spring, t - 0.005, pw, ph, dw, dh, pr, dr, 0, 1).H);
                Check(maxJump < springJump, "never faster than the spring it always had (" + Math.Round(maxJump, 1) + " vs " + Math.Round(springJump, 1) + " px per 5 ms)");
                Check(roundOk, "a corner is never more than half the shorter side");
                Check(cornersOk, "corners are never less round than a plain blend while it pours open");
                MotionFrame drop = Motion.At(MotionStyle.Liquid, 0.06, pw, ph, dw, dh, pr, dr, 0, 1);
                Check(drop.Radius > Math.Min(drop.W, drop.H) / 2 * 0.8, "early on it is still almost a capsule (a drop)");
                MotionFrame end = Motion.At(MotionStyle.Liquid, 0.799, pw, ph, dw, dh, pr, dr, 0, 1);
                Check(Math.Abs(end.W - dw) < 0.6 && Math.Abs(end.H - dh) < 0.6, "at rest just before the end: no jump into the last frame");
                MotionFrame done = Motion.At(MotionStyle.Liquid, 0.8, pw, ph, dw, dh, pr, dr, 0, 1);
                Check(done.Done && done.W == dw && done.H == dh && done.Radius == dr && done.Theme == 1 && done.NewOpacity == 1 && done.OldOpacity == 0 && done.NewShift == 0, "done at 800 ms, exactly the dashboard");
                Eq(Motion.At(MotionStyle.Liquid, 0.12, pw, ph, dw, dh, pr, dr, 0, 1).NewOpacity, 0.0, "the dashboard's content waits until the shell has some room");
                Eq(Motion.At(MotionStyle.Liquid, 0.11, pw, ph, dw, dh, pr, dr, 0, 1).OldOpacity, 0.0, "the leaf is gone after 100 ms");
                Check(Motion.At(MotionStyle.Liquid, 0.2, pw, ph, dw, dh, pr, dr, 0, 1).NewShift > 0, "the content slides up into place");
            });

            Run("Motion: liquid folding", () =>
            {
                double len = Motion.Length(MotionStyle.Liquid, false);
                Check(len < Motion.Length(MotionStyle.Liquid, true), "folding is quicker than opening");
                MotionFrame a = Motion.At(MotionStyle.Liquid, 0, dw, dh, pw, ph, dr, pr, 1, 0);
                Eq(a.W, dw, "starts as the dashboard"); Eq(a.H, dh, "starts as the dashboard (height)");
                double maxH = 0;
                for (double t = 0; t < 0.12; t += 0.002) maxH = Math.Max(maxH, Motion.At(MotionStyle.Liquid, t, dw, dh, pw, ph, dr, pr, 1, 0).H);
                Check(maxH > dh + 2, "a short pull first (" + Math.Round(maxH - dh, 1) + " px)");
                Check(maxH < dh + (dh - ph) * 0.025, "only a little");
                double minW = 1e9, minH = 1e9, maxJump = 0;
                MotionFrame prev = a;
                bool roundOk = true;
                for (double t = 0.002; t < len; t += 0.002)
                {
                    MotionFrame f = Motion.At(MotionStyle.Liquid, t, dw, dh, pw, ph, dr, pr, 1, 0);
                    minW = Math.Min(minW, f.W); minH = Math.Min(minH, f.H);
                    maxJump = Math.Max(maxJump, Math.Max(Math.Abs(f.W - prev.W), Math.Abs(f.H - prev.H)));
                    if (f.Radius > Math.Min(f.W, f.H) / 2 + 1e-9) roundOk = false;
                    prev = f;
                }
                Check(minW < pw - 1, "it lands with a wobble (narrower for a moment)");
                Check(minW > pw * 0.8, "a small one: never under 80 % of the pill's width");
                Check(minH > ph * 0.8, "and never under 80 % of its height");
                Check(maxJump < 16, "no jumps between 2 ms steps (" + Math.Round(maxJump, 1) + " px)");
                Check(roundOk, "a corner is never more than half the shorter side");
                MotionFrame end = Motion.At(MotionStyle.Liquid, len - 0.002, dw, dh, pw, ph, dr, pr, 1, 0);
                Check(Math.Abs(end.W - pw) < 0.3 && Math.Abs(end.H - ph) < 0.3, "the wobble has died away before the end");
                MotionFrame done = Motion.At(MotionStyle.Liquid, len, dw, dh, pw, ph, dr, pr, 1, 0);
                Check(done.Done && done.W == pw && done.H == ph && done.Radius == pr && done.Theme == 0, "done: exactly the pill");
                Eq(Motion.At(MotionStyle.Liquid, 0.1, dw, dh, pw, ph, dr, pr, 1, 0).OldOpacity, 0.0, "the dashboard's content is gone after 90 ms");
                Eq(Motion.At(MotionStyle.Liquid, 0.25, dw, dh, pw, ph, dr, pr, 1, 0).Theme, 0.0, "and its background after 200 ms");
            });

            Run("Motion: odd sizes and times", () =>
            {
                MotionFrame same = Motion.At(MotionStyle.Liquid, 0.2, 100, 50, 100, 50, 25, 25, 1, 1);
                Eq(same.W, 100.0, "no change in size: stays"); Eq(same.H, 50.0, "no change in size: stays (height)");
                MotionFrame neg = Motion.At(MotionStyle.Liquid, -1, pw, ph, dw, dh, pr, dr, 0, 1);
                Eq(neg.W, pw, "a time before the start is the start");
                MotionFrame late = Motion.At(MotionStyle.Liquid, 99, pw, ph, dw, dh, pr, dr, 0, 1);
                Check(late.Done && late.W == dw, "a time long after the end is the end");
                MotionFrame tiny = Motion.At(MotionStyle.Liquid, 0.3, 4, 2, 2, 1, 1, 0.5, 0, 0);
                Check(tiny.W >= 1 && tiny.H >= 1, "never smaller than 1 px");
                for (double t = 0; t < 1; t += 0.01)
                {
                    MotionFrame f = Motion.At(MotionStyle.Liquid, t, pw, ph, 340, 150, pr, 32, 0, 0);
                    Check(!double.IsNaN(f.W) && !double.IsNaN(f.H) && !double.IsNaN(f.Radius) && f.Radius >= 0, "the card: always a real shape (" + t + ")");
                    Check(f.OldOpacity >= 0 && f.OldOpacity <= 1 && f.NewOpacity >= 0 && f.NewOpacity <= 1, "opacities stay between 0 and 1 (" + t + ")");
                }
            });
        }
    }
}
