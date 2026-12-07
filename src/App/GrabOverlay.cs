using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ForestFocus.Core;

namespace ForestFocus.App
{
    internal sealed partial class IslandWindow
    {
        /// <summary>
        /// The frozen screen under a dim veil: drag an area (Area, Text) or point at a colour (Colour). It works in
        /// screen pixels and draws in window units (one pixel = <c>_k</c> units), so it is exact at every scale. The
        /// real app puts it in a window over all monitors; a test run only draws it into a picture.
        /// </summary>
        private sealed class GrabOverlay
        {
            private const double Cell = 12, Lens = Cell * GrabLoupe.Cells;

            public readonly Grid Root = new Grid { ClipToBounds = true, Cursor = Cursors.Cross };
            public Action<GrabBox> Picked;
            public Action<string> ColourPicked;
            public Action Cancelled;

            private readonly GrabShot _shot;
            private readonly bool _colour;
            private readonly Canvas _layer = new Canvas { IsHitTestVisible = false };
            private readonly Path _dim = new Path();
            private readonly Border _frame, _size, _hint;
            private readonly TextBlock _sizeText;
            private readonly StackPanel _loupe;
            private readonly WriteableBitmap _cells = new WriteableBitmap(GrabLoupe.Cells, GrabLoupe.Cells, 96, 96, PixelFormats.Bgra32, null);
            private readonly byte[] _cellPx = new byte[GrabLoupe.Cells * GrabLoupe.Cells * 4];
            private readonly Rectangle _centre;
            private readonly TextBlock _hexText;
            private readonly Ellipse _hexDot;
            private double _k = 1;
            private bool _down, _done, _pointer;
            private int _x0, _y0, _x, _y;
            private GrabBox _box;

            public GrabOverlay(GrabShot shot, bool colour, string glyph, string hint)
            {
                _shot = shot;
                _colour = colour;
                var img = new Image { Source = shot.Picture, Stretch = Stretch.Fill, IsHitTestVisible = false };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
                Root.Children.Add(img);
                _dim.SetResourceReference(Shape.FillProperty, "IslandBrush");
                _dim.Opacity = colour ? 0.32 : 0.5;
                _dim.IsHitTestVisible = false;
                Root.Children.Add(_dim);
                Root.Children.Add(_layer);
                Root.Background = Brushes.Transparent; // the whole overlay takes the pointer

                // the area: a thin accent line just outside it, its size beside it
                _frame = new Border { Visibility = Visibility.Collapsed, SnapsToDevicePixels = true };
                _frame.SetResourceReference(Border.BorderBrushProperty, "Sage");
                _layer.Children.Add(_frame);
                _sizeText = Num(12, "IslandText", FontWeights.SemiBold);
                _size = Pill(_sizeText);
                _size.Visibility = Visibility.Collapsed;
                _layer.Children.Add(_size);

                // what to do, at the top of the island's monitor
                var words = new StackPanel { Orientation = Orientation.Horizontal };
                TextBlock g = Glyph(glyph, 12.5, "Sage");
                g.Margin = new Thickness(0, 1, 8, 0);
                words.Children.Add(g);
                words.Children.Add(Text(hint, 12.5, "IslandText", FontWeights.Normal, null));
                _hint = Pill(words);
                _layer.Children.Add(_hint);

                // the colour picker's round magnifier and the colour's code under it
                _loupe = new StackPanel { Visibility = Visibility.Collapsed };
                var lens = new Grid { Width = Lens, Height = Lens, Clip = new EllipseGeometry(new Point(Lens / 2, Lens / 2), Lens / 2, Lens / 2) };
                var cells = new Image { Source = _cells, Width = Lens, Height = Lens, Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(cells, BitmapScalingMode.NearestNeighbor);
                lens.Children.Add(cells);
                var grid = new StreamGeometry();
                using (StreamGeometryContext c = grid.Open())
                {
                    for (int i = 1; i < GrabLoupe.Cells; i++)
                    {
                        double p = i * Cell + 0.5;
                        c.BeginFigure(new Point(p, 0), false, false); c.LineTo(new Point(p, Lens), true, false);
                        c.BeginFigure(new Point(0, p), false, false); c.LineTo(new Point(Lens, p), true, false);
                    }
                }
                grid.Freeze();
                var lines = new Path { Data = grid, StrokeThickness = 1, Opacity = 0.3 };
                lines.SetResourceReference(Shape.StrokeProperty, "IslandBrush");
                lens.Children.Add(lines);
                var mid = new Canvas();
                _centre = new Rectangle { Width = Cell + 2, Height = Cell + 2, StrokeThickness = 2 };
                Canvas.SetLeft(_centre, Cell * (GrabLoupe.Cells / 2) - 0.5);
                Canvas.SetTop(_centre, Cell * (GrabLoupe.Cells / 2) - 0.5);
                mid.Children.Add(_centre);
                lens.Children.Add(mid);
                var round = new Grid { Width = Lens + 6, Height = Lens + 6, HorizontalAlignment = HorizontalAlignment.Center };
                round.Children.Add(lens);
                var outer = new Ellipse { StrokeThickness = 3 };
                outer.SetResourceReference(Shape.StrokeProperty, "IslandBrush");
                var inner = new Ellipse { StrokeThickness = 1, Margin = new Thickness(2.5), Opacity = 0.75 };
                inner.SetResourceReference(Shape.StrokeProperty, "IslandText");
                round.Children.Add(outer);
                round.Children.Add(inner);
                _loupe.Children.Add(round);
                var code = new StackPanel { Orientation = Orientation.Horizontal };
                _hexDot = new Ellipse { Width = 11, Height = 11, StrokeThickness = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 7, 0) };
                _hexDot.SetResourceReference(Shape.StrokeProperty, "IslandTrack");
                _hexText = Num(12.5, "IslandText", FontWeights.SemiBold);
                code.Children.Add(_hexDot);
                code.Children.Add(_hexText);
                Border pill = Pill(code);
                pill.HorizontalAlignment = HorizontalAlignment.Center;
                pill.Margin = new Thickness(0, 8, 0, 0);
                _loupe.Children.Add(pill);
                _layer.Children.Add(_loupe);
            }

            /// <summary>A small capsule in the island's own black, for the words over the screen.</summary>
            private static Border Pill(UIElement content)
            {
                var b = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(11, 5, 12, 6), BorderThickness = new Thickness(1), Child = content };
                b.SetResourceReference(Border.BackgroundProperty, "IslandBrush");
                b.SetResourceReference(Border.BorderBrushProperty, "IslandTrack");
                return b;
            }

            /// <summary>Window units per screen pixel (1 / the monitor's scale). Sizes the overlay to the whole shot.</summary>
            public void SetScale(double k)
            {
                _k = k > 0 ? k : 1;
                Root.Width = _shot.W * _k;
                Root.Height = _shot.H * _k;
                Redraw();
            }

            public bool Done { get { return _done; } }

            /// <summary>The pointer is on screen pixel (x, y).</summary>
            public void Move(int x, int y)
            {
                if (_done) return;
                _x = x;
                _y = y;
                _pointer = true;
                if (_down) _box = GrabRect.FromPoints(_x0, _y0, x, y, _shot.Bounds);
                Redraw();
            }

            /// <summary>The button went down: a drag starts (Area, Text) or the colour is taken (Colour).</summary>
            public void Down(int x, int y)
            {
                if (_done) return;
                if (_colour)
                {
                    string hex = _shot.HexAt(x, y);
                    if (hex == null) return;
                    _done = true;
                    if (ColourPicked != null) ColourPicked(hex);
                    return;
                }
                _down = true;
                _x0 = x;
                _y0 = y;
                Move(x, y);
            }

            /// <summary>The button came up: an area big enough is taken; a click without a drag starts over.</summary>
            public void Up(int x, int y)
            {
                if (_done || !_down) return;
                _down = false;
                GrabBox box = GrabRect.FromPoints(_x0, _y0, x, y, _shot.Bounds);
                if (!GrabRect.Usable(box)) { _box = new GrabBox(); Redraw(); return; }
                _done = true;
                if (Picked != null) Picked(box);
            }

            public void Cancel()
            {
                if (_done) return;
                _done = true;
                if (Cancelled != null) Cancelled();
            }

            private Rect Dip(GrabBox b)
            {
                return new Rect(GrabMap.ToDip(b.X, _shot.Bounds.X, 1 / _k), GrabMap.ToDip(b.Y, _shot.Bounds.Y, 1 / _k), b.W * _k, b.H * _k);
            }

            private void Redraw()
            {
                double w = _shot.W * _k, h = _shot.H * _k;
                bool area = !_colour && _down && GrabRect.Usable(_box);
                var all = new RectangleGeometry(new Rect(0, 0, w, h));
                if (area)
                {
                    var veil = new GeometryGroup { FillRule = FillRule.EvenOdd };
                    veil.Children.Add(all);
                    veil.Children.Add(new RectangleGeometry(Dip(_box)));
                    _dim.Data = veil;
                }
                else _dim.Data = all;

                _frame.Visibility = area ? Visibility.Visible : Visibility.Collapsed;
                _size.Visibility = area ? Visibility.Visible : Visibility.Collapsed;
                if (area)
                {
                    Rect r = Dip(_box);
                    double t = Math.Round(Math.Max(1.5, 1.5 / _k)) * _k; // whole screen pixels: two up to 150 %, three above
                    _frame.BorderThickness = new Thickness(t);
                    Canvas.SetLeft(_frame, r.X - t);
                    Canvas.SetTop(_frame, r.Y - t);
                    _frame.Width = r.Width + 2 * t;
                    _frame.Height = r.Height + 2 * t;
                    _sizeText.Text = GrabRect.SizeText(_box);
                    _size.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    double sw = _size.DesiredSize.Width, sh = _size.DesiredSize.Height;
                    double sx = Math.Max(0, Math.Min(r.X, w - sw)), sy = r.Bottom + 8;
                    if (sy + sh > h) sy = r.Y - sh - 8;
                    if (sy < 0) sy = r.Y + 8;
                    Canvas.SetLeft(_size, sx);
                    Canvas.SetTop(_size, sy);
                }

                // the words at the top go once a drag starts
                _hint.Visibility = _down ? Visibility.Collapsed : Visibility.Visible;
                _hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                GrabBox m = _shot.Monitor.IsEmpty ? _shot.Bounds : _shot.Monitor;
                double cx = GrabMap.ToDip(m.X, _shot.Bounds.X, 1 / _k) + m.W * _k / 2;
                Canvas.SetLeft(_hint, Math.Max(0, Math.Min(w - _hint.DesiredSize.Width, cx - _hint.DesiredSize.Width / 2)));
                Canvas.SetTop(_hint, Math.Max(0, GrabMap.ToDip(m.Y, _shot.Bounds.Y, 1 / _k) + 28));

                _loupe.Visibility = _colour && _pointer ? Visibility.Visible : Visibility.Collapsed;
                if (_colour && _pointer) DrawLoupe(w, h);
            }

            private void DrawLoupe(double w, double h)
            {
                int lx = _x - _shot.Bounds.X, ly = _y - _shot.Bounds.Y;
                for (int cy = 0; cy < GrabLoupe.Cells; cy++)
                    for (int cx = 0; cx < GrabLoupe.Cells; cx++)
                    {
                        int sx, sy, o = (cy * GrabLoupe.Cells + cx) * 4;
                        if (GrabLoupe.Cell(lx, ly, cx, cy, _shot.W, _shot.H, out sx, out sy)) Buffer.BlockCopy(_shot.Pixels, (sy * _shot.W + sx) * 4, _cellPx, o, 4);
                        else { _cellPx[o] = _cellPx[o + 1] = _cellPx[o + 2] = _cellPx[o + 3] = 0; }
                    }
                _cells.WritePixels(new Int32Rect(0, 0, GrabLoupe.Cells, GrabLoupe.Cells), _cellPx, GrabLoupe.Cells * 4, 0);
                string hex = _shot.HexAt(_x, _y) ?? "";
                _hexText.Text = hex;
                byte r, g, b;
                if (GrabColour.TryParse(hex, out r, out g, out b))
                {
                    var fill = new SolidColorBrush(Color.FromRgb(r, g, b));
                    fill.Freeze();
                    _hexDot.Fill = fill;
                    // the centre pixel's frame stands out from that pixel: dark on a light one, light on a dark one
                    _centre.SetResourceReference(Shape.StrokeProperty, GrabColour.Light(r, g, b) ? "IslandBrush" : "IslandText");
                }
                _loupe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double x, y;
                GrabLoupe.Place(lx * _k, ly * _k, _loupe.DesiredSize.Width, _loupe.DesiredSize.Height, w, h, 18, out x, out y);
                Canvas.SetLeft(_loupe, x);
                Canvas.SetTop(_loupe, y);
            }
        }
    }
}
