using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// "Liquid open and close" (Settings > LOOK &amp; FEEL, off by default): the shell pours open and is drawn back up
    /// into the small island, frame by frame from <see cref="Motion"/>. Only runs while the island changes size;
    /// nothing renders at rest. With the switch off the app's own spring animations run exactly as before.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private EventHandler _liquidTick;
        private PxRect _liquidNow;               // where the shell is on the current frame (px)
        private TranslateTransform _liquidShift, _liquidOldShift;

        /// <summary>Stops a running liquid morph where it is. True = one was running.</summary>
        private bool StopLiquid()
        {
            if (_liquidTick == null) return false;
            CompositionTarget.Rendering -= _liquidTick;
            _liquidTick = null;
            EndLiquidShifts();
            return true;
        }

        private void StartLiquid(bool wasRunning, Size target, PxRect to, double radius, double themeOpacity, int version, Grid oldView, Grid newView)
        {
            double s = _display.Scale;
            PxRect from = wasRunning ? _liquidNow : _shellPx;
            var fromDip = new Size(_host.ActualWidth > 0 ? _host.ActualWidth : _shellDip.Width, _host.ActualHeight > 0 ? _host.ActualHeight : _shellDip.Height);
            double fromR = Radius, fromTheme = _bgTheme.Opacity;
            bool growing = target.Width * target.Height >= fromDip.Width * fromDip.Height;
            double len = Motion.Length(MotionStyle.Liquid, growing);

            _host.BeginAnimation(WidthProperty, null);
            _host.BeginAnimation(HeightProperty, null);
            _host.BeginAnimation(MarginProperty, null);
            BeginAnimation(RadiusProperty, null);
            _bgTheme.BeginAnimation(OpacityProperty, null);

            PxRect box = LiquidBox(MotionStyle.Liquid, from, to, fromDip, target, fromR, radius, fromTheme, themeOpacity, s);
            PxRect win = IslandLayout.WindowRect(box, M, s);
            SetWindowPx(win);
            _shellPx = to;
            _shellDip = target;
            _morphEndsUtc = DateTime.UtcNow + TimeSpan.FromSeconds(len) + TimeSpan.FromMilliseconds(150);

            double old0 = oldView.Opacity, new0 = oldView == newView ? 1 : newView.Opacity;
            PrepareViews(oldView, newView);
            var clock = Stopwatch.StartNew();
            _liquidTick = (sn, ev) =>
            {
                if (version != _morphVersion) { StopLiquid(); return; }
                MotionFrame f = Motion.At(MotionStyle.Liquid, clock.Elapsed.TotalSeconds, fromDip.Width, fromDip.Height, target.Width, target.Height, fromR, radius, fromTheme, themeOpacity);
                ApplyLiquidFrame(f, from, to, fromDip, target, win, s, oldView, newView, old0, new0);
                if (!f.Done) return;
                StopLiquid();
                _host.Width = target.Width;
                _host.Height = target.Height;
                _host.Margin = new Thickness(M);
                SetWindowPx(IslandLayout.WindowRect(to, M, s));
                if (oldView != newView) ShowView(newView);
                EndLiquidShifts();
            };
            CompositionTarget.Rendering += _liquidTick;
        }

        /// <summary>The views at the start of a morph: the one leaving and the one coming are shown, the others not.</summary>
        private void PrepareViews(Grid oldView, Grid newView)
        {
            foreach (Grid g in new[] { _pillView, _cardView, _dashView })
            {
                g.BeginAnimation(OpacityProperty, null);
                if (g == oldView || g == newView) continue;
                g.Opacity = 0;
                g.Visibility = Visibility.Collapsed;
                g.IsHitTestVisible = false;
            }
            if (oldView == newView) return;
            oldView.IsHitTestVisible = false;
            newView.Visibility = Visibility.Visible;
            newView.IsHitTestVisible = true;
            if (_liquidShift == null) _liquidShift = new TranslateTransform();
            if (_liquidOldShift == null) _liquidOldShift = new TranslateTransform();
            _liquidShift.X = 0; _liquidShift.Y = 0; _liquidOldShift.X = 0; _liquidOldShift.Y = 0;
            newView.RenderTransform = _liquidShift;
            oldView.RenderTransform = _liquidOldShift;
        }

        /// <summary>A view of fixed width (the dashboard, the card) stays centred in the shell while the shell is
        /// narrower or wider than the view, so it is revealed evenly from the middle (a view that stretches: 0).</summary>
        private static double CentreShift(Grid view, double shellWidth)
        {
            if (double.IsNaN(view.Width)) return 0;
            return (shellWidth - view.Width) / 2;
        }

        private void EndLiquidShifts()
        {
            if (_liquidShift != null) { _liquidShift.X = 0; _liquidShift.Y = 0; }
            if (_liquidOldShift != null) { _liquidOldShift.X = 0; _liquidOldShift.Y = 0; }
        }

        private void ApplyLiquidFrame(MotionFrame f, PxRect from, PxRect to, Size fromDip, Size toDip, PxRect win, double s,
                                      Grid oldView, Grid newView, double old0, double new0)
        {
            double l, t;
            _liquidNow = FrameRect(f, from, to, fromDip, toDip, s, out l, out t);
            _host.Width = f.W;
            _host.Height = f.H;
            _host.Margin = new Thickness((l - win.L) / s, (t - win.T) / s, 0, 0);
            Radius = f.Radius;
            _bgTheme.Opacity = f.Theme;
            if (oldView == newView) return;
            oldView.Opacity = old0 * f.OldOpacity;
            newView.Opacity = new0 + (1 - new0) * f.NewOpacity;
            if (_liquidShift != null) { _liquidShift.Y = f.NewShift; _liquidShift.X = f.Done ? 0 : CentreShift(newView, f.W); }
            if (_liquidOldShift != null) _liquidOldShift.X = CentreShift(oldView, f.W);
            if (f.OldOpacity <= 0 && oldView.Visibility == Visibility.Visible) oldView.Visibility = Visibility.Collapsed;
        }

        /// <summary>Where the shell is on a frame: it keeps the side it hangs from (top, centre) exactly as the
        /// start and end rectangles do, so the island never drifts.</summary>
        private static PxRect FrameRect(MotionFrame f, PxRect from, PxRect to, Size fromDip, Size toDip, double s, out double l, out double t)
        {
            double fx = Math.Abs(toDip.Width - fromDip.Width) > 0.5 ? (f.W - fromDip.Width) / (toDip.Width - fromDip.Width) : f.Progress;
            double fy = Math.Abs(toDip.Height - fromDip.Height) > 0.5 ? (f.H - fromDip.Height) / (toDip.Height - fromDip.Height) : f.Progress;
            l = from.L + (to.L - from.L) * fx;
            t = from.T + (to.T - from.T) * fy;
            return new PxRect((int)Math.Floor(l), (int)Math.Floor(t), (int)Math.Ceiling(l + f.W * s), (int)Math.Ceiling(t + f.H * s));
        }

        /// <summary>Every place the shell reaches during the morph (it overshoots a little), so the window holds it all.</summary>
        private static PxRect LiquidBox(MotionStyle style, PxRect from, PxRect to, Size fromDip, Size toDip, double fromR, double toR, double fromTheme, double toTheme, double s)
        {
            PxRect box = Union(from, to);
            bool growing = toDip.Width * toDip.Height >= fromDip.Width * fromDip.Height;
            double len = Motion.Length(style, growing);
            for (double t = 0; t <= len + 0.01; t += 0.005)
            {
                MotionFrame f = Motion.At(style, t, fromDip.Width, fromDip.Height, toDip.Width, toDip.Height, fromR, toR, fromTheme, toTheme);
                double l, tp;
                box = Union(box, FrameRect(f, from, to, fromDip, toDip, s, out l, out tp));
            }
            return new PxRect(box.L - 1, box.T - 1, box.R + 1, box.B + 1);
        }

        // ------------------------------------------------------------------ preview frames (test runs only)

        /// <summary>
        /// Test runs: draws a morph frame by frame into PNG files of one size ("motion:open;liquid;50" = opening,
        /// liquid, 50 frames a second), so the motion can be looked at and compared before anyone turns it on.
        /// </summary>
        public async Task<string> MotionFrames(string dir, string arg)
        {
            if (!TestArgs.Active && !_c.Offscreen) return "test runs only";
            string[] a = arg.Split(';');
            bool open = a[0].Trim().ToLowerInvariant() != "close";
            MotionStyle style = a.Length > 1 && a[1].Trim().ToLowerInvariant() == "spring" ? MotionStyle.Spring : MotionStyle.Liquid;
            int fps = 50;
            if (a.Length > 2) int.TryParse(a[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out fps);
            if (fps < 10 || fps > 240) fps = 50;

            string keepReduced = _c.Settings.ReducedMotion;
            _c.Settings.ReducedMotion = "On"; // the two ends are set at once; the frames come from Motion
            if (open) { Collapse(); await Task.Delay(400); } else { ShowTab(0); await Task.Delay(1200); }
            PxRect from = _shellPx;
            Size fromDip = _shellDip;
            double fromR = Radius, fromTheme = _bgTheme.Opacity;
            Grid oldView = ViewOf(_shownMode);
            if (open) { ShowTab(0); await Task.Delay(1200); } else { Collapse(); await Task.Delay(400); }
            PxRect to = _shellPx;
            Size target = _shellDip;
            double toR = Radius, toTheme = _bgTheme.Opacity;
            Grid newView = ViewOf(_shownMode);
            _c.Settings.ReducedMotion = keepReduced;

            double s = _display.Scale <= 0 ? 1 : _display.Scale;
            PxRect box = LiquidBox(style, from, to, fromDip, target, fromR, toR, fromTheme, toTheme, s);
            // both styles of one direction get the same picture size, so they can be shown side by side
            box = Union(box, LiquidBox(style == MotionStyle.Liquid ? MotionStyle.Spring : MotionStyle.Liquid, from, to, fromDip, target, fromR, toR, fromTheme, toTheme, s));
            PxRect win = IslandLayout.WindowRect(box, M, s);
            SetWindowPx(win);
            double old0 = 1, new0 = 0;
            oldView.Visibility = Visibility.Visible;
            oldView.Opacity = 1;
            newView.Opacity = 0;
            PrepareViews(oldView, newView);
            string name = "motion-" + (open ? "open" : "close") + "-" + style.ToString().ToLowerInvariant();
            int n = 0;
            int rest = 0;
            for (int i = 0; i < fps * 3 && rest < fps / 5; i++)
            {
                MotionFrame f = Motion.At(style, i / (double)fps, fromDip.Width, fromDip.Height, target.Width, target.Height, fromR, toR, fromTheme, toTheme);
                ApplyLiquidFrame(f, from, to, fromDip, target, win, s, oldView, newView, old0, new0);
                UpdateLayout();
                SaveFrame(Path.Combine(dir, name + "-" + n.ToString("000", CultureInfo.InvariantCulture) + ".png"), win, s);
                n++;
                if (f.Done) rest++;
            }
            ShowView(newView);
            EndLiquidShifts();
            _host.Width = target.Width;
            _host.Height = target.Height;
            _host.Margin = new Thickness(M);
            Radius = toR;
            _bgTheme.Opacity = toTheme;
            SetWindowPx(IslandLayout.WindowRect(to, M, s));
            await Task.Delay(100);
            return name + ": " + n + " frames at " + fps + "/s, " + win.W + "x" + win.H + " px";
        }

        private void SaveFrame(string path, PxRect win, double s)
        {
            var root = Content as FrameworkElement;
            if (root == null) return;
            double w = win.W / s, h = win.H / s;
            const double pad = 26;
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                var back = new LinearGradientBrush(Color.FromRgb(0x24, 0x28, 0x2C), Color.FromRgb(0x12, 0x14, 0x16), 90);
                dc.DrawRectangle(back, null, new Rect(0, 0, w + pad * 2, h + pad * 2));
                var vb = new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h) };
                dc.DrawRectangle(vb, null, new Rect(pad, pad, w, h));
            }
            var rtb = new RenderTargetBitmap((int)Math.Ceiling((w + pad * 2) * s), (int)Math.Ceiling((h + pad * 2) * s), 96 * s, 96 * s, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write)) enc.Save(fs);
        }
    }
}
