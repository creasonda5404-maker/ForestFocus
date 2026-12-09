using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// The Game tab's crosshair section: on/off, when it shows, style, colour (Inverted = the opposite of every pixel
    /// behind it) and its sizes, with a live preview over a light-to-dark strip. Every change also shows the real
    /// crosshair in the middle of the screen for a few seconds.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private Border _chPreview;
        private StackPanel _chArms, _chDot, _chRing;
        private Border _chHost;

        /// <summary>A change made elsewhere (the tray menu): rebuild the view so every control shows it.</summary>
        public void CrosshairSettingsChanged()
        {
            if (_chHost == null || _chBusy) return;
            _chHost.Child = BuildCrosshair();
        }

        private bool _chBusy;
        private RadioButton _gmCrossChip;

        /// <summary>Opens the Game tab on its Crosshair view (tray menu).</summary>
        public void ShowCrosshair()
        {
            if (_gmCrossChip != null) _gmCrossChip.IsChecked = true;
            ShowTab(TabGame);
        }

        private UIElement BuildCrosshair()
        {
            AppSettings s = _c.Settings;
            var sp = new StackPanel();

            var card = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 6, 14, 10), BorderThickness = new Thickness(1) };
            card.SetResourceReference(Border.BackgroundProperty, "Surface");
            card.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            var body = new StackPanel();
            card.Child = body;
            sp.Children.Add(card);

            body.Children.Add(Row("Crosshair", "Sits in the middle of the screen; clicks go through to the game",
                Switch(s.CrosshairOn, v => { s.CrosshairOn = v; CrosshairChanged(); })));

            // preview: the crosshair at 4x over a light-to-dark strip, so Inverted shows what it does
            _chPreview = new Border { Width = 132, Height = 132, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
                                      HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 8) };
            _chPreview.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            RenderOptions.SetBitmapScalingMode(_chPreview, BitmapScalingMode.NearestNeighbor);
            System.Windows.Automation.AutomationProperties.SetName(_chPreview, "Crosshair preview");
            body.Children.Add(_chPreview);

            body.Children.Add(ChLabel("SHOWS"));
            body.Children.Add(Chips(Crosshair.WhenNames, Crosshair.Whens, Crosshair.CleanWhen(s.CrosshairWhen), v => { s.CrosshairWhen = v; CrosshairChanged(); }));
            body.Children.Add(ChLabel("STYLE"));
            body.Children.Add(Chips(Crosshair.StyleNames, Crosshair.Styles, Crosshair.CleanStyle(s.CrosshairStyle), v => { s.CrosshairStyle = v; CrosshairChanged(); }));
            body.Children.Add(ChLabel("COLOUR"));
            body.Children.Add(Chips(Crosshair.ColorNames, Crosshair.Colors, Crosshair.CleanColor(s.CrosshairColor), v => { s.CrosshairColor = v; CrosshairChanged(); }));

            _chArms = new StackPanel();
            _chArms.Children.Add(ChStep("Length", "How long each line is", () => s.CrosshairLength, d => s.CrosshairLength += d));
            _chArms.Children.Add(ChStep("Gap", "Space in the middle", () => s.CrosshairGap, d => s.CrosshairGap += d));
            _chRing = new StackPanel();
            _chRing.Children.Add(ChStep("Circle size", "Radius of the circle", () => s.CrosshairLength, d => s.CrosshairLength += d));
            _chDot = new StackPanel();
            _chDot.Children.Add(ChStep("Dot size", "Width of the centre dot", () => s.CrosshairDot, d => s.CrosshairDot += d));
            body.Children.Add(_chArms);
            body.Children.Add(_chRing);
            body.Children.Add(_chDot);
            body.Children.Add(ChStep("Thickness", "Line width", () => s.CrosshairThickness, d => s.CrosshairThickness += d));
            body.Children.Add(ChStep("Outline", "Black edge around it (0 = none)", () => s.CrosshairOutline, d => s.CrosshairOutline += d));
            body.Children.Add(ChStep("Opacity", "How solid it is", () => s.CrosshairOpacity, d => s.CrosshairOpacity += d * 10, "%"));

            TextBlock note = Text("Use Windowed fullscreen or Fullscreen with Windows' fullscreen optimizations on. It never touches the game: nothing is injected or read from it.", 11, "Muted", FontWeights.Normal, null);
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(2, 6, 2, 0);
            sp.Children.Add(note);
            RefreshCrosshair();
            return sp;
        }

        private static TextBlock ChLabel(string t)
        {
            TextBlock l = Text(t, 10, "Muted", FontWeights.SemiBold, null);
            l.Margin = new Thickness(0, 8, 0, 3);
            return l;
        }

        private UIElement ChStep(string title, string desc, Func<int> get, Action<int> change, string unit = " px")
        {
            TextBlock val;
            return Row(title, desc, Stepper(out val, () => get() + unit, d => { change(d); _c.Settings.Normalize(); CrosshairChanged(); }));
        }

        private void CrosshairChanged()
        {
            _chBusy = true;   // this view already shows the change: no rebuild under the pointer
            try { _c.CrosshairChanged(true); } finally { _chBusy = false; }
            RefreshCrosshair();
        }

        private void RefreshCrosshair()
        {
            if (_chPreview == null) return;
            CrosshairSpec spec = _c.Settings.CrosshairSpec();
            _chArms.Visibility = Crosshair.HasArms(spec.Style) ? Visibility.Visible : Visibility.Collapsed;
            _chRing.Visibility = Crosshair.HasRing(spec.Style) ? Visibility.Visible : Visibility.Collapsed;
            _chDot.Visibility = Crosshair.HasDot(spec.Style) ? Visibility.Visible : Visibility.Collapsed;
            var brush = new ImageBrush(CrosshairBitmap(spec)) { Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.NearestNeighbor);
            brush.Freeze();
            _chPreview.Background = brush;
        }

        /// <summary>The crosshair drawn over a sky-to-shadow strip, exactly as the overlay would draw it there.</summary>
        private static BitmapSource CrosshairBitmap(CrosshairSpec spec)
        {
            int half;
            int[] mask = Crosshair.Mask(spec, out half);
            int n = 2 * half + 1, side = Math.Max(n, 33);
            int off = (side - n) / 2;
            var px = new int[side * side];
            uint rgb = Crosshair.Rgb(spec.Color);
            bool invert = spec.Color == Crosshair.Invert;
            double a = spec.Opacity / 100.0;
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    // background: light sky on the left, dark ground on the right, a soft band across the middle
                    double t = (double)x / (side - 1);
                    int br = (int)(214 - 190 * t), bg = (int)(226 - 196 * t), bb = (int)(232 - 206 * t);
                    if (y > side * 0.62) { br = br * 3 / 5; bg = bg * 4 / 5; bb = bb * 3 / 5; }
                    int r = br, g = bg, b = bb;
                    int mx = x - off, my = y - off;
                    int v = mx >= 0 && my >= 0 && mx < n && my < n ? mask[my * n + mx] : 0;
                    if (v != 0)
                    {
                        int cr, cg, cb;
                        if (v == 2) { cr = cg = cb = 0; }
                        else if (invert) { cr = 255 - br; cg = 255 - bg; cb = 255 - bb; }
                        else { cr = (int)(rgb >> 16) & 255; cg = (int)(rgb >> 8) & 255; cb = (int)rgb & 255; }
                        r = (int)(cr * a + br * (1 - a)); g = (int)(cg * a + bg * (1 - a)); b = (int)(cb * a + bb * (1 - a));
                    }
                    px[y * side + x] = unchecked((int)0xFF000000) | (r << 16) | (g << 8) | b;
                }
            BitmapSource bmp = BitmapSource.Create(side, side, 96, 96, PixelFormats.Bgra32, null, px, side * 4);
            bmp.Freeze();
            return bmp;
        }
    }
}
