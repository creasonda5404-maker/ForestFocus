using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ForestFocus.Core;

namespace ForestFocus.App
{
    internal static class Theme
    {
        public static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }

        /// <summary>Paints every brush of the app from the chosen style (settings.Theme, .Accent, .Glass).</summary>
        public static void Apply(ResourceDictionary r, AppSettings settings)
        {
            StylePalette p = Looks.PaletteOf(settings.Theme, settings.Accent);
            byte a = settings.Glass ? (byte)0xF4 : (byte)0xFF;
            // Dashboard: grows out of the black island, deepening into the style's colour.
            Color top = C(p.ShellTop);
            Color bottom = C(p.ShellBottom);
            top.A = a; bottom.A = a;
            var shell = new LinearGradientBrush(top, bottom, 90);
            shell.Freeze();
            r["ShellBrush"] = shell;

            Set(r, "Surface", p.Surface);
            Set(r, "SurfaceHover", p.SurfaceHover);
            Set(r, "Sage", p.Sage);
            Set(r, "Mint", p.Mint);
            Set(r, "Cream", p.Cream);
            Set(r, "Muted", p.Muted);
            Set(r, "Gold", p.Gold);
            Set(r, "Hairline", p.Hairline);
            Set(r, "Track", p.Track);
            Set(r, "OnAccent", p.OnAccent);
            Set(r, "ShadowLayer", p.ShadowLayer); // stacked 6x = soft falloff

            // The island itself is always a near-black OLED capsule with very subtle forest-green light, in every style.
            var island = new LinearGradientBrush(C("#040605"), C("#08110C"), 90);
            island.Freeze();
            r["IslandBrush"] = island;
            var rim = new LinearGradientBrush(C("#05A7D39F"), C("#24A7D39F"), 90); // barely-there green light along the lower edge
            rim.Freeze();
            r["IslandRim"] = rim;
            Set(r, "PillText", "#A7D39F");
            Set(r, "PillLeaf2", "#C8E6BA");
            Set(r, "PillStem", "#6E9277");
            Set(r, "IslandTrack", "#24C8E6BA");
            Set(r, "IslandText", "#F3F7E9");
            Set(r, "IslandMuted", "#9DB8A3");
            Set(r, "IslandSurface", "#152219");
            Set(r, "IslandSurfaceHover", "#1E3125");
            var hover = new LinearGradientBrush(C("#0B130E"), C("#132119"), 90); // compact island under the mouse
            hover.Freeze();
            r["IslandHover"] = hover;
            Set(r, "LeafTrack", "#1FA7D39F");
            Set(r, "LeafArc", "#8CA7D39F");

            r["RingBrush"] = Gradient(p.RingStart, p.RingEnd, 45);
            r["GoldRingBrush"] = Gradient(p.GoldRingStart, p.GoldRingEnd, 45);
        }

        /// <summary>A frozen two-colour gradient (90 = top to bottom, 45 = the rings' diagonal).</summary>
        public static Brush Gradient(string from, string to, double angle)
        {
            var b = new LinearGradientBrush(C(from), C(to), angle);
            b.Freeze();
            return b;
        }

        /// <summary>A frozen plain brush.</summary>
        public static Brush Solid(string hex)
        {
            var b = new SolidColorBrush(C(hex));
            b.Freeze();
            return b;
        }

        private static void Set(ResourceDictionary r, string key, string hex) { r[key] = Solid(hex); }
    }

    /// <summary>Soft damped spring: quick settle with one gentle ~4% overshoot.</summary>
    internal sealed class SpringEase : EasingFunctionBase
    {
        public SpringEase() { EasingMode = EasingMode.EaseIn; }
        protected override double EaseInCore(double t)
        {
            if (t >= 1) return 1;
            return 1 - Math.Exp(-7.0 * t) * Math.Cos(2 * Math.PI * 1.05 * t);
        }
        protected override Freezable CreateInstanceCore() { return new SpringEase(); }
    }

    /// <summary>Circular progress ring with rounded caps and a cheap soft glow (no bitmap effects).</summary>
    internal sealed class Ring : FrameworkElement
    {
        public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
            "Progress", typeof(double), typeof(Ring), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
            "Fill", typeof(Brush), typeof(Ring), new FrameworkPropertyMetadata(Brushes.LightGreen, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
            "Track", typeof(Brush), typeof(Ring), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

        public double Progress { get { return (double)GetValue(ProgressProperty); } set { SetValue(ProgressProperty, value); } }
        public Brush Fill { get { return (Brush)GetValue(FillProperty); } set { SetValue(FillProperty, value); } }
        public Brush Track { get { return (Brush)GetValue(TrackProperty); } set { SetValue(TrackProperty, value); } }
        public double Thickness = 8;
        public bool Glow = true;

        protected override void OnRender(DrawingContext dc)
        {
            try { RenderRing(dc); } catch { } // purely decorative: a drawing problem must never take the app down
        }

        private void RenderRing(DrawingContext dc)
        {
            double size = Math.Min(ActualWidth, ActualHeight);
            if (size <= 0) return;
            double pad = Thickness / 2 + (Glow ? Thickness * 0.6 : 0);
            double r = size / 2 - pad;
            if (r <= 1) return;
            var c = new Point(ActualWidth / 2, ActualHeight / 2);
            dc.DrawEllipse(null, new Pen(Track, Thickness), c, r, r);
            double p = Math.Max(0, Math.Min(1, Progress));
            if (p <= 0.0005) return;
            Geometry arc = Arc(c, r, p);
            if (Glow)
            {
                var glowPen = new Pen(Fill, Thickness * 2.1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.PushOpacity(0.13);
                dc.DrawGeometry(null, glowPen, arc);
                dc.Pop();
            }
            var pen = new Pen(Fill, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawGeometry(null, pen, arc);
        }

        private static Geometry Arc(Point c, double r, double p)
        {
            if (p >= 0.9995) return new EllipseGeometry(c, r, r);
            double a0 = -Math.PI / 2, a1 = a0 + p * 2 * Math.PI;
            var s = new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0));
            var e = new Point(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1));
            var g = new StreamGeometry();
            using (StreamGeometryContext ctx = g.Open())
            {
                ctx.BeginFigure(s, false, false);
                ctx.ArcTo(e, new Size(r, r), 0, p > 0.5, SweepDirection.Clockwise, true, true);
            }
            g.Freeze();
            return g;
        }
    }

    /// <summary>
    /// A small decorative sprout that grows with today's study time (purely visual, nothing to collect).
    /// Growth 0 = seedling, 1 = full little plant; Bloom adds a tiny golden bud.
    /// </summary>
    internal sealed class Plant : FrameworkElement
    {
        public static readonly DependencyProperty GrowthProperty = DependencyProperty.Register(
            "Growth", typeof(double), typeof(Plant), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        public double Growth { get { return (double)GetValue(GrowthProperty); } set { SetValue(GrowthProperty, value); } }
        public bool Bloom;
        public Brush Leaf = Brushes.LightGreen;
        public Brush Leaf2 = Brushes.PaleGreen;
        public Brush Stem = Brushes.DarkSeaGreen;
        public Brush Bud = Brushes.Goldenrod;

        protected override void OnRender(DrawingContext dc)
        {
            try { RenderPlant(dc); } catch { }
        }

        private void RenderPlant(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            double g = Math.Max(0, Math.Min(1, Growth));
            double unit = Math.Min(w, h);
            double baseY = h - unit * 0.06;
            double stemH = unit * (0.38 + 0.5 * g);
            double cx = w / 2;
            // soil line
            dc.DrawLine(new Pen(Stem, Math.Max(1, unit * 0.04)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                new Point(cx - unit * 0.18, baseY), new Point(cx + unit * 0.18, baseY));
            var stemPen = new Pen(Stem, Math.Max(1.1, unit * 0.055)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var topPt = new Point(cx + unit * 0.03, baseY - stemH);
            var sg = new StreamGeometry();
            using (var ctx = sg.Open())
            {
                ctx.BeginFigure(new Point(cx, baseY), false, false);
                ctx.QuadraticBezierTo(new Point(cx - unit * 0.06, baseY - stemH * 0.55), topPt, true, true);
            }
            sg.Freeze();
            dc.DrawGeometry(null, stemPen, sg);

            int pairs = 1 + (int)Math.Floor(g * 3.0 + 0.0001); // 1..4 leaf pairs
            if (pairs > 4) pairs = 4;
            for (int i = 0; i < pairs; i++)
            {
                double t = pairs == 1 ? 1.0 : 0.35 + 0.65 * i / (pairs - 1);
                double y = baseY - stemH * t;
                double x = cx + (unit * 0.03) * t - unit * 0.03 * (1 - t) * 0.5;
                double size = unit * (0.17 + 0.1 * (i == pairs - 1 ? 1 : 0.6)) * (0.8 + 0.4 * g);
                DrawLeaf(dc, new Point(x, y), size, -1, i % 2 == 0 ? Leaf : Leaf2);
                DrawLeaf(dc, new Point(x, y), size * 0.92, 1, i % 2 == 0 ? Leaf2 : Leaf);
            }
            if (Bloom)
            {
                dc.DrawEllipse(Bud, null, new Point(topPt.X, topPt.Y - unit * 0.04), unit * 0.065, unit * 0.065);
            }
        }

        private static void DrawLeaf(DrawingContext dc, Point at, double size, int dir, Brush b)
        {
            var tip = new Point(at.X + dir * size * 1.15, at.Y - size * 0.55);
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(at, true, true);
                ctx.BezierTo(new Point(at.X + dir * size * 0.2, at.Y - size * 0.75), new Point(tip.X - dir * size * 0.25, tip.Y - size * 0.15), tip, true, true);
                ctx.BezierTo(new Point(tip.X - dir * size * 0.15, tip.Y + size * 0.45), new Point(at.X + dir * size * 0.45, at.Y + size * 0.1), at, true, true);
            }
            g.Freeze();
            dc.DrawGeometry(b, null, g);
        }
    }

    /// <summary>Minimal rounded bar chart of the last N days (minutes).</summary>
    internal sealed class BarChart : FrameworkElement
    {
        public double[] Values = new double[7];
        public string[] Labels = { "", "", "", "", "", "", "" };
        public int Highlight = 6;
        public Brush Bar = Brushes.LightGreen;
        public Brush BarHighlight = Brushes.Goldenrod;
        public Brush Text = Brushes.Gray;
        public Brush TrackBrush = Brushes.DimGray;
        public FontFamily Font = new FontFamily("Segoe UI");

        public void Set(double[] values, string[] labels, int highlight)
        {
            Values = values; Labels = labels; Highlight = highlight;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            try { RenderBars(dc); } catch { }
        }

        private void RenderBars(DrawingContext dc)
        {
            int n = Values == null ? 0 : Values.Length;
            if (n == 0 || ActualWidth <= 0) return;
            double ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            double labelH = 16, valueH = 14;
            double chartH = ActualHeight - labelH - valueH - 4;
            double slot = ActualWidth / n;
            double bw = Math.Min(22, slot * 0.56);
            double max = 30;
            foreach (double v in Values) max = Math.Max(max, v);
            var tf = new Typeface(Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            for (int i = 0; i < n; i++)
            {
                double x = slot * i + (slot - bw) / 2;
                double top = valueH;
                dc.DrawRoundedRectangle(TrackBrush, null, new Rect(x, top, bw, chartH), bw / 2.6, bw / 2.6);
                double hgt = Values[i] <= 0 ? 0 : Math.Max(bw * 0.5, chartH * Values[i] / max);
                if (hgt > 0)
                    dc.DrawRoundedRectangle(i == Highlight ? BarHighlight : Bar, null, new Rect(x, top + chartH - hgt, bw, hgt), bw / 2.6, bw / 2.6);
                string lbl = (Labels != null && i < Labels.Length ? Labels[i] : null) ?? "";
                var ft = new FormattedText(lbl, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 10.5, Text, ppd);
                dc.DrawText(ft, new Point(slot * i + (slot - ft.Width) / 2, top + chartH + 4));
                if (Values[i] > 0)
                {
                    string val = Values[i] >= 60 ? (Values[i] / 60).ToString("0.#", CultureInfo.CurrentCulture) + "h" : ((int)Values[i]).ToString(CultureInfo.CurrentCulture) + "m";
                    var fv = new FormattedText(val, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 9.5, Text, ppd);
                    double vy = Math.Max(0, top + chartH - hgt - fv.Height - 1);
                    dc.DrawText(fv, new Point(slot * i + (slot - fv.Width) / 2, vy));
                }
            }
        }
    }

    /// <summary>
    /// The compact island's mark: a tiny two-leaf sprout drawn for 12-18 px, with an optional, very faint progress arc
    /// around it. Static unless the state changes (no idle animation).
    /// </summary>
    internal sealed class LeafMark : FrameworkElement
    {
        public Brush Leaf = Brushes.LightGreen, Leaf2 = Brushes.PaleGreen, Stem = Brushes.Gray, Track = Brushes.Transparent, Arc = Brushes.LightGreen;
        public double Progress = -1; // < 0 = no progress hint

        protected override void OnRender(DrawingContext dc)
        {
            try
            {
                double w = ActualWidth, h = ActualHeight;
                double s = Math.Min(w, h);
                if (s <= 2) return;
                var c = new Point(w / 2, h / 2);
                double leafBox = s;
                if (Progress >= 0)
                {
                    double r = s / 2 - 0.9;
                    var tp = new Pen(Track, 1.2);
                    dc.DrawEllipse(null, tp, c, r, r);
                    double p = Math.Max(0, Math.Min(1, Progress));
                    if (p > 0.002)
                    {
                        var pen = new Pen(Arc, 1.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                        if (p >= 0.999) dc.DrawEllipse(null, pen, c, r, r);
                        else
                        {
                            double a0 = -Math.PI / 2, a1 = a0 + p * 2 * Math.PI;
                            var g = new StreamGeometry();
                            using (StreamGeometryContext ctx = g.Open())
                            {
                                ctx.BeginFigure(new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0)), false, false);
                                ctx.ArcTo(new Point(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1)), new Size(r, r), 0, p > 0.5, SweepDirection.Clockwise, true, false);
                            }
                            g.Freeze();
                            dc.DrawGeometry(null, pen, g);
                        }
                    }
                    leafBox = s * 0.62;
                }
                // sprout in a unit box scaled to leafBox, centred
                double u = leafBox / 16.0, ox = c.X - leafBox / 2, oy = c.Y - leafBox / 2;
                Func<double, double, Point> P = (x, y) => new Point(ox + x * u, oy + y * u);
                var stem = new Pen(Stem, Math.Max(0.9, 1.5 * u)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                var sg = new StreamGeometry();
                using (StreamGeometryContext ctx = sg.Open())
                {
                    ctx.BeginFigure(P(8, 15), false, false);
                    ctx.BezierTo(P(7.9, 12.5), P(7.8, 10.5), P(8, 8.2), true, false);
                }
                sg.Freeze();
                dc.DrawGeometry(null, stem, sg);
                var left = new StreamGeometry();
                using (StreamGeometryContext ctx = left.Open())
                {
                    ctx.BeginFigure(P(8, 10.2), true, true);
                    ctx.BezierTo(P(6.4, 6.4), P(3.4, 5.6), P(1.4, 6.2), true, false);
                    ctx.BezierTo(P(2.0, 9.4), P(4.8, 11.2), P(8, 10.2), true, false);
                }
                left.Freeze();
                dc.DrawGeometry(Leaf, null, left);
                var right = new StreamGeometry();
                using (StreamGeometryContext ctx = right.Open())
                {
                    ctx.BeginFigure(P(8, 8.6), true, true);
                    ctx.BezierTo(P(9.2, 4.0), P(12.2, 1.8), P(15.0, 1.9), true, false);
                    ctx.BezierTo(P(14.8, 5.6), P(12.0, 8.8), P(8, 8.6), true, false);
                }
                right.Freeze();
                dc.DrawGeometry(Leaf2, null, right);
            }
            catch { }
        }
    }
}
