using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    internal sealed partial class IslandWindow
    {
        /// <summary>
        /// The small markup editor: the picture fitted to at most 80 % of the monitor, a row of tools (Pen,
        /// Highlighter, Arrow, Box), four colours, Undo, Copy and Save. Marks are kept in pixels of the picture, so
        /// the saved file has them exactly where they were drawn. The real app shows it in a window of its own; a
        /// test run only draws it into a picture.
        /// </summary>
        private sealed class GrabEditor
        {
            public const double MinWidth = 600, Pad = 14, Bar = 32, Gap = 12;
            private static readonly MarkKind[] Kinds = { MarkKind.Pen, MarkKind.Highlighter, MarkKind.Arrow, MarkKind.Box };
            private static readonly string[] KindNames = { "Pen", "Highlighter", "Arrow", "Box" };
            private static readonly string[] KindGlyphs = { "", "", "", "" };

            public readonly GrabShot Shot;
            public readonly Grid Root = new Grid();
            public readonly double Fit;          // screen pixels per picture pixel while it is shown
            public readonly double Width, Height;
            public Action Copy, Save, Close;     // what the island does with it

            private readonly GrabMarks _marks = new GrabMarks();
            private readonly InkLayer _ink;
            private readonly string[] _inks;
            private readonly List<RadioButton> _toolChips = new List<RadioButton>();
            private readonly List<TextBlock> _toolLabels = new List<TextBlock>();
            private readonly List<Ellipse> _inkRings = new List<Ellipse>();
            private readonly Button _undo, _copy;
            private readonly TextBlock _copyWord;
            private readonly Grid _surface;
            private DispatcherTimer _copyBack;
            private MarkKind _tool = MarkKind.Pen;
            private int _inkAt;
            private GrabMark _live;

            public GrabEditor(GrabShot shot, string accentHex, int monitorW, int monitorH, double scale)
            {
                Shot = shot;
                if (scale <= 0) scale = 1;
                _inks = GrabInk.Colours(accentHex);
                Fit = GrabFit.Scale(shot.W, shot.H, monitorW, monitorH, 0.8);
                double picW = shot.W * Fit / scale, picH = shot.H * Fit / scale;
                Height = Math.Ceiling(picH + 2 * Pad + Bar + Gap);

                // the dashboard's own look: the island's black, deepening into the style's colour, a hairline rim
                var black = new Border { CornerRadius = new CornerRadius(18) };
                black.SetResourceReference(Border.BackgroundProperty, "IslandBrush");
                var shell = new Border { CornerRadius = new CornerRadius(18) };
                shell.SetResourceReference(Border.BackgroundProperty, "ShellBrush");
                var rim = new Border { CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), IsHitTestVisible = false };
                rim.SetResourceReference(Border.BorderBrushProperty, "Hairline");
                Root.Height = Height;
                Root.Children.Add(black);
                Root.Children.Add(shell);

                var content = new Grid { Margin = new Thickness(Pad) };
                content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Bar) });
                content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

                // ---- the row of tools
                var bar = new Grid { Background = Brushes.Transparent };
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                string group = "gt" + Guid.NewGuid().ToString("N");
                for (int i = 0; i < Kinds.Length; i++)
                {
                    MarkKind kind = Kinds[i];
                    var chip = new StackPanel { Orientation = Orientation.Horizontal, Height = 16 };
                    var icon = new TextBlock { Text = KindGlyphs[i], FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
                    icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
                    var label = new TextBlock { Text = KindNames[i], Padding = new Thickness(6, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
                    chip.Children.Add(icon);
                    chip.Children.Add(label);
                    var rb = new RadioButton { Content = chip, GroupName = group, ToolTip = KindNames[i], Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                    rb.SetResourceReference(StyleProperty, "Chip");
                    System.Windows.Automation.AutomationProperties.SetName(rb, KindNames[i]);
                    rb.Checked += (s, e) => { _tool = kind; ShowTool(); };
                    _toolChips.Add(rb);
                    _toolLabels.Add(label);
                    left.Children.Add(rb);
                }
                left.Children.Add(Divider());
                for (int i = 0; i < _inks.Length; i++)
                {
                    int at = i;
                    var dot = new Grid { Width = 20, Height = 20 };
                    var ring = new Ellipse { StrokeThickness = 1.5 };
                    var fill = new Ellipse { Width = 13, Height = 13, Fill = Solid(_inks[i]) };
                    // a soft edge, so white ink still shows on a light look
                    var soft = new Ellipse { Width = 13, Height = 13, StrokeThickness = 1, Opacity = 0.4 };
                    soft.SetResourceReference(Shape.StrokeProperty, "Muted");
                    dot.Children.Add(ring);
                    dot.Children.Add(fill);
                    dot.Children.Add(soft);
                    _inkRings.Add(ring);
                    Button b = Btn("Bare", dot, GrabInk.Names[i] + " ink", (s, e) => { _inkAt = at; ShowInk(); });
                    left.Children.Add(b);
                }
                left.Children.Add(Divider());
                _undo = Btn("Bare", "", "Undo (Ctrl+Z)", (s, e) => Undo());
                _undo.FontSize = 13;
                left.Children.Add(_undo);
                bar.Children.Add(left);

                var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                _copyWord = new TextBlock { Text = "Copy", VerticalAlignment = VerticalAlignment.Center };
                _copy = ActionButton("", _copyWord, "Copy the picture (Ctrl+C)", "Soft", () => { if (Copy != null) Copy(); });
                Button save = ActionButton("", new TextBlock { Text = "Save", VerticalAlignment = VerticalAlignment.Center }, "Save as a PNG file in Pictures > Screenshots (Ctrl+S)", "Primary", () => { if (Save != null) Save(); });
                save.Margin = new Thickness(6, 0, 4, 0);
                Button close = Btn("Bare", "", "Close without saving (Esc)", (s, e) => { if (Close != null) Close(); });
                close.FontSize = 12.5;
                close.Margin = new Thickness(2, 0, 0, 0);
                right.Children.Add(_copy);
                right.Children.Add(save);
                right.Children.Add(close);
                Grid.SetColumn(right, 2);
                bar.Children.Add(right);
                content.Children.Add(bar);

                // never narrower than the row of tools with its longest name showing ("Highlighter"), so the close
                // button always stays inside, however small the picture
                double need = 0;
                var any = new Size(double.PositiveInfinity, double.PositiveInfinity);
                right.Measure(any);
                left.Measure(any); // the first measure also builds the buttons' insides
                foreach (TextBlock name in _toolLabels)
                {
                    name.Visibility = Visibility.Visible;
                    Remeasure(name, left);
                    left.Measure(any);
                    need = Math.Max(need, left.DesiredSize.Width + right.DesiredSize.Width + 2 * Gap);
                    name.Visibility = Visibility.Collapsed;
                    Remeasure(name, left);
                }
                Width = Math.Ceiling(Math.Max(Math.Max(picW, need) + 2 * Pad, MinWidth));
                Root.Width = Width;

                // ---- the picture, with the marks over it (both in picture pixels, scaled to fit together)
                _surface = new Grid { Width = shot.W, Height = shot.H, Background = Brushes.Transparent };
                var img = new Image { Source = shot.Picture, Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(img, Fit < 1 ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
                _surface.Children.Add(img);
                _ink = new InkLayer(this) { Width = shot.W, Height = shot.H };
                _surface.Children.Add(_ink);
                var view = new Viewbox { Child = _surface, Width = picW, Height = picH, Stretch = Stretch.Fill };
                var frame = new Grid { Width = picW, Height = picH, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Clip = new RectangleGeometry(new Rect(0, 0, picW, picH), 8, 8) };
                frame.Children.Add(view);
                var edge = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), IsHitTestVisible = false };
                edge.SetResourceReference(Border.BorderBrushProperty, "Hairline");
                frame.Children.Add(edge);
                frame.Margin = new Thickness(0, Gap, 0, 0);
                Grid.SetRow(frame, 1);
                content.Children.Add(frame);
                _surface.MouseLeftButtonDown += (s, e) => { _surface.CaptureMouse(); Begin(e.GetPosition(_surface)); e.Handled = true; };
                _surface.MouseMove += (s, e) => { if (_live != null) Extend(e.GetPosition(_surface)); };
                _surface.MouseLeftButtonUp += (s, e) => { if (_live != null) { Extend(e.GetPosition(_surface)); End(); } _surface.ReleaseMouseCapture(); };
                _surface.LostMouseCapture += (s, e) => End();
                Root.Children.Add(content);
                Root.Children.Add(rim);
                DragBar = bar;
                ShowTool();
                ShowInk();
            }

            /// <summary>The row of tools: the real window can be moved by it.</summary>
            public readonly Grid DragBar;

            /// <summary>Asks for a new measure of everything from <paramref name="from"/> up to <paramref name="upTo"/> (a measure is kept until then).</summary>
            private static void Remeasure(DependencyObject from, UIElement upTo)
            {
                for (DependencyObject d = from; d != null; d = VisualTreeHelper.GetParent(d))
                {
                    var u = d as UIElement;
                    if (u != null) u.InvalidateMeasure();
                    if (d == upTo) break;
                }
            }

            private static FrameworkElement Divider()
            {
                var d = new Border { Width = 1, Height = 18, Margin = new Thickness(6, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                d.SetResourceReference(Border.BackgroundProperty, "Hairline");
                return d;
            }

            private static Button ActionButton(string glyph, TextBlock word, string tip, string style, Action click)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                var g = new TextBlock { Text = glyph, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 7, 0) };
                g.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
                sp.Children.Add(g);
                sp.Children.Add(word);
                Button b = Btn(style, sp, tip, (s, e) => click());
                b.Padding = new Thickness(12, 6, 13, 6);
                b.FontSize = 12.5;
                return b;
            }

            private static SolidColorBrush Solid(string hex)
            {
                byte r, g, b;
                GrabColour.TryParse(hex, out r, out g, out b);
                var s = new SolidColorBrush(Color.FromRgb(r, g, b));
                s.Freeze();
                return s;
            }

            private void ShowTool()
            {
                for (int i = 0; i < Kinds.Length; i++)
                {
                    bool on = Kinds[i] == _tool;
                    if (_toolChips[i].IsChecked != on) _toolChips[i].IsChecked = on;
                    _toolLabels[i].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                }
                _surface.Cursor = _tool == MarkKind.Pen || _tool == MarkKind.Highlighter ? Cursors.Pen : Cursors.Cross;
            }

            private void ShowInk()
            {
                for (int i = 0; i < _inkRings.Count; i++)
                {
                    if (i == _inkAt) _inkRings[i].SetResourceReference(Shape.StrokeProperty, "Cream");
                    else _inkRings[i].Stroke = Brushes.Transparent;
                }
                _undo.IsEnabled = _marks.CanUndo;
                _undo.Opacity = _marks.CanUndo ? 1 : 0.4;
            }

            // ---------------------------------------------------------------- drawing

            private void Begin(Point p)
            {
                _live = new GrabMark { Kind = _tool, Colour = _inks[_inkAt], Width = GrabFit.MarkWidth(_tool, Fit) };
                _live.Points.Add(new GrabPoint(p.X, p.Y));
                _ink.InvalidateVisual();
            }

            private void Extend(Point p)
            {
                if (_live == null) return;
                var gp = new GrabPoint(Math.Max(0, Math.Min(Shot.W, p.X)), Math.Max(0, Math.Min(Shot.H, p.Y)));
                if (_live.Kind == MarkKind.Arrow || _live.Kind == MarkKind.Box)
                {
                    if (_live.Points.Count > 1) _live.Points[1] = gp; else _live.Points.Add(gp);
                }
                else if (_live.Points.Count < 4000) _live.Points.Add(gp);
                _ink.InvalidateVisual();
            }

            private void End()
            {
                GrabMark m = _live;
                _live = null;
                if (m != null) _marks.Add(m);
                _ink.InvalidateVisual();
                ShowInk();
            }

            public void Undo()
            {
                if (_live != null) return;
                _marks.Undo();
                _ink.InvalidateVisual();
                ShowInk();
            }

            /// <summary>The editor's own keys (never global ones): Esc, Ctrl+Z, Ctrl+C, Ctrl+S. True = used.</summary>
            public bool OnKey(Key key, bool ctrl)
            {
                if (key == System.Windows.Input.Key.Escape) { if (Close != null) Close(); return true; }
                if (!ctrl) return false;
                if (key == System.Windows.Input.Key.Z) { Undo(); return true; }
                if (key == System.Windows.Input.Key.C) { if (Copy != null) Copy(); return true; }
                if (key == System.Windows.Input.Key.S) { if (Save != null) Save(); return true; }
                return false;
            }

            /// <summary>"Copied" on the Copy button for a moment.</summary>
            public void SayCopied()
            {
                _copyWord.Text = "Copied";
                if (_copyBack == null)
                {
                    _copyBack = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
                    _copyBack.Tick += (s, e) => { _copyBack.Stop(); _copyWord.Text = "Copy"; };
                }
                _copyBack.Stop();
                if (!TestArgs.Active) _copyBack.Start();
            }

            /// <summary>The picture with its marks, at its own size (for the clipboard and the file).</summary>
            public BitmapSource Compose()
            {
                var dv = new DrawingVisual();
                using (DrawingContext dc = dv.RenderOpen())
                {
                    dc.DrawImage(Shot.Picture, new Rect(0, 0, Shot.W, Shot.H));
                    foreach (GrabMark m in _marks.Items) DrawMark(dc, m);
                }
                var rtb = new RenderTargetBitmap(Shot.W, Shot.H, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);
                rtb.Freeze();
                return rtb;
            }

            private static void DrawMark(DrawingContext dc, GrabMark m)
            {
                if (m == null || m.Points.Count == 0) return;
                SolidColorBrush brush = Solid(m.Colour);
                var pen = new Pen(brush, m.Width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                pen.Freeze();
                GrabPoint a = m.Points[0], b = m.Points[m.Points.Count - 1];
                switch (m.Kind)
                {
                    case MarkKind.Pen:
                    case MarkKind.Highlighter:
                        if (m.Kind == MarkKind.Highlighter) dc.PushOpacity(GrabInk.HighlighterAlpha);
                        if (m.Points.Count == 1) dc.DrawEllipse(brush, null, new Point(a.X, a.Y), m.Width / 2, m.Width / 2);
                        else
                        {
                            var line = new StreamGeometry();
                            using (StreamGeometryContext c = line.Open())
                            {
                                c.BeginFigure(new Point(a.X, a.Y), false, false);
                                for (int i = 1; i < m.Points.Count; i++) c.LineTo(new Point(m.Points[i].X, m.Points[i].Y), true, true);
                            }
                            line.Freeze();
                            dc.DrawGeometry(null, pen, line);
                        }
                        if (m.Kind == MarkKind.Highlighter) dc.Pop();
                        break;
                    case MarkKind.Arrow:
                        if (m.Points.Count < 2) break;
                        GrabPoint l, r, neck;
                        GrabArrow.Head(a.X, a.Y, b.X, b.Y, m.Width, out l, out r, out neck);
                        dc.DrawLine(pen, new Point(a.X, a.Y), new Point(neck.X, neck.Y));
                        var head = new StreamGeometry();
                        using (StreamGeometryContext c = head.Open())
                        {
                            c.BeginFigure(new Point(b.X, b.Y), true, true);
                            c.LineTo(new Point(l.X, l.Y), true, true);
                            c.LineTo(new Point(r.X, r.Y), true, true);
                        }
                        head.Freeze();
                        var soft = new Pen(brush, Math.Max(1, m.Width * 0.5)) { LineJoin = PenLineJoin.Round };
                        soft.Freeze();
                        dc.DrawGeometry(brush, soft, head);
                        break;
                    case MarkKind.Box:
                        if (m.Points.Count < 2) break;
                        dc.DrawRectangle(null, pen, new Rect(new Point(a.X, a.Y), new Point(b.X, b.Y)));
                        break;
                }
            }

            /// <summary>The marks drawn over the picture, in its pixels.</summary>
            private sealed class InkLayer : FrameworkElement
            {
                private readonly GrabEditor _e;
                public InkLayer(GrabEditor e) { _e = e; IsHitTestVisible = false; }

                protected override void OnRender(DrawingContext dc)
                {
                    foreach (GrabMark m in _e._marks.Items) DrawMark(dc, m);
                    if (_e._live != null) DrawMark(dc, _e._live);
                }
            }

            // ---------------------------------------------------------------- test runs

            /// <summary>
            /// --grab-marks=pen+highlighter+arrow+box(+undo): draws sample marks the way a drag would, each in the
            /// colour it is usually drawn in, and leaves the last tool and colour chosen.
            /// </summary>
            public string Sample(string list)
            {
                int n = 0;
                double w = Shot.W, h = Shot.H;
                foreach (string raw in list.Split(new[] { '+', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string k = raw.Trim().ToLowerInvariant();
                    if (k == "undo") { Undo(); continue; }
                    var pts = new List<Point>();
                    if (k == "pen") { _tool = MarkKind.Pen; _inkAt = 0; for (int i = 0; i <= 40; i++) pts.Add(new Point(w * (0.06 + 0.5 * i / 40.0), h * (0.56 + 0.025 * Math.Sin(i / 40.0 * Math.PI * 6)))); }
                    else if (k == "highlighter") { _tool = MarkKind.Highlighter; _inkAt = 2; for (int i = 0; i <= 10; i++) pts.Add(new Point(w * (0.05 + 0.58 * i / 10.0), h * 0.2)); }
                    else if (k == "arrow") { _tool = MarkKind.Arrow; _inkAt = 1; pts.Add(new Point(w * 0.9, h * 0.88)); pts.Add(new Point(w * 0.7, h * 0.66)); }
                    else if (k == "box") { _tool = MarkKind.Box; _inkAt = 0; pts.Add(new Point(w * 0.62, h * 0.08)); pts.Add(new Point(w * 0.95, h * 0.5)); }
                    else continue;
                    Begin(pts[0]);
                    for (int i = 1; i < pts.Count; i++) Extend(pts[i]);
                    End();
                    n++;
                }
                ShowTool();
                ShowInk();
                return n + " marks, " + _marks.Count + " kept";
            }
        }
    }
}
