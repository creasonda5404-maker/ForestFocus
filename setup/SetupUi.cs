using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// The one window of Setup and of Uninstall, in Forest Focus's own look: the app's Styles.xaml (embedded as it is)
// with the Forest colours, the app's sprout and ring. /snapshot draws every page of it into pictures without
// ever showing a window.
namespace ForestFocus.Setup
{
    /// <summary>The colours of the Forest style (Theme.Apply in src\App\Visuals.cs) under the keys Styles.xaml expects.</summary>
    internal static class Look
    {
        public const string Styles = "setup.Styles.xaml";

        /// <param name="windows10Fonts">
        /// Pictures only: leave out the two fonts that only Windows 11 has, so every text and icon falls back to
        /// the next font of its list, exactly as on Windows 10.
        /// </param>
        public static ResourceDictionary Build(bool windows10Fonts)
        {
            string xaml = Xaml();
            if (windows10Fonts)
                xaml = xaml.Replace("Segoe UI Variable Text, ", "").Replace("Segoe UI Variable Display, ", "").Replace("Segoe Fluent Icons, ", "");

            var r = new ResourceDictionary();
            r.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(xaml));
            r["ShellBrush"] = Gradient("#070A08", "#16301F", 90);
            Solid(r, "Surface", "#203D31");
            Solid(r, "SurfaceHover", "#2A4D3E");
            Solid(r, "Sage", "#A7D39F");
            Solid(r, "Mint", "#C8E6BA");
            Solid(r, "Cream", "#F3F7E9");
            Solid(r, "Muted", "#B0CAB5");
            Solid(r, "Gold", "#E3C98B");
            Solid(r, "Hairline", "#2EA7D39F");
            Solid(r, "Track", "#24C8E6BA");
            Solid(r, "OnAccent", "#142820");
            r["RingBrush"] = Gradient("#A7D39F", "#D9EFC9", 45);
            return r;
        }

        /// <summary>Pictures only: what the app's styles ask for by name and this look does not have (nothing, unless Styles.xaml has changed since).</summary>
        public static List<string> Missing(ResourceDictionary look)
        {
            var missing = new List<string>();
            foreach (Match m in Regex.Matches(Xaml(), @"\{(?:Dynamic|Static)Resource\s+(\w+)\}"))
            {
                string key = m.Groups[1].Value;
                if (!look.Contains(key) && !missing.Contains(key)) missing.Add(key);
            }
            return missing;
        }

        private static string Xaml()
        {
            using (var reader = new StreamReader(Embedded.Open(Styles), Encoding.UTF8)) return reader.ReadToEnd();
        }

        private static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }

        private static void Solid(ResourceDictionary r, string key, string hex)
        {
            var b = new SolidColorBrush(C(hex));
            b.Freeze();
            r[key] = b;
        }

        private static Brush Gradient(string from, string to, double angle)
        {
            var b = new LinearGradientBrush(C(from), C(to), angle);
            b.Freeze();
            return b;
        }
    }

    /// <summary>The icons: glyphs that Segoe Fluent Icons (Windows 11) and Segoe MDL2 Assets (Windows 10) both have.</summary>
    internal static class Glyphs
    {
        public static readonly string Close = Of(0xE8BB), Check = Of(0xE73E), Warning = Of(0xE7BA), Info = Of(0xE946);
        public static readonly string[] Facts = { Of(0xE77B), Of(0xEA18), Of(0xE74D) };   // a person, a shield, a bin: one for each line of the card

        public static string[] All
        {
            get { return new[] { Close, Check, Warning, Info, Facts[0], Facts[1], Facts[2] }; }
        }

        private static string Of(int code) { return ((char)code).ToString(); }
    }

    /// <summary>
    /// The seedling of the dashboard's header: Plant in src\App\Visuals.cs before it has grown, the same shapes
    /// and proportions. The app's plant keeps most of its box free to grow into; this one stays a seedling, so it
    /// is drawn larger and in the middle, and fills its box the way an icon does.
    /// </summary>
    internal sealed class Sprout : FrameworkElement
    {
        public Brush Leaf, Leaf2, Stem;

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            double unit = Math.Min(w, h) * 1.42;
            double baseY = h / 2 + unit * 0.247, stemH = unit * 0.38, cx = w / 2 - unit * 0.02;
            dc.DrawLine(new Pen(Stem, Math.Max(1, unit * 0.04)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                new Point(cx - unit * 0.18, baseY), new Point(cx + unit * 0.18, baseY));
            var stemPen = new Pen(Stem, Math.Max(1.1, unit * 0.055)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var top = new Point(cx + unit * 0.03, baseY - stemH);
            var stem = new StreamGeometry();
            using (StreamGeometryContext ctx = stem.Open())
            {
                ctx.BeginFigure(new Point(cx, baseY), false, false);
                ctx.QuadraticBezierTo(new Point(cx - unit * 0.06, baseY - stemH * 0.55), top, true, true);
            }
            stem.Freeze();
            dc.DrawGeometry(null, stemPen, stem);
            double size = unit * 0.27 * 0.8;
            DrawLeaf(dc, top, size, -1, Leaf);
            DrawLeaf(dc, top, size * 0.92, 1, Leaf2);
        }

        private static void DrawLeaf(DrawingContext dc, Point at, double size, int dir, Brush b)
        {
            var tip = new Point(at.X + dir * size * 1.15, at.Y - size * 0.55);
            var g = new StreamGeometry();
            using (StreamGeometryContext ctx = g.Open())
            {
                ctx.BeginFigure(at, true, true);
                ctx.BezierTo(new Point(at.X + dir * size * 0.2, at.Y - size * 0.75), new Point(tip.X - dir * size * 0.25, tip.Y - size * 0.15), tip, true, true);
                ctx.BezierTo(new Point(tip.X - dir * size * 0.15, tip.Y + size * 0.45), new Point(at.X + dir * size * 0.45, at.Y + size * 0.1), at, true, true);
            }
            g.Freeze();
            dc.DrawGeometry(b, null, g);
        }
    }

    /// <summary>The app's ring when it is complete (Ring in src\App\Visuals.cs at full progress): track, soft glow, rounded stroke.</summary>
    internal sealed class FullRing : FrameworkElement
    {
        private const double Thickness = 6;
        public Brush Fill, Track;

        protected override void OnRender(DrawingContext dc)
        {
            double size = Math.Min(ActualWidth, ActualHeight);
            double r = size / 2 - (Thickness / 2 + Thickness * 0.6);
            if (r <= 1) return;
            var c = new Point(ActualWidth / 2, ActualHeight / 2);
            dc.DrawEllipse(null, new Pen(Track, Thickness), c, r, r);
            dc.PushOpacity(0.13);
            dc.DrawEllipse(null, new Pen(Fill, Thickness * 2.1), c, r, r);
            dc.Pop();
            dc.DrawEllipse(null, new Pen(Fill, Thickness), c, r, r);
        }
    }

    internal sealed class SetupWindow : Window
    {
        public const double FrameWidth = 440;
        private const double MinFrameHeight = 340, Side = 24, ButtonHeight = 38, LineWidth = 264;
        private const double MessageWidth = FrameWidth - 2 * Side - 16;   // the centred texts of a result page
        private const double FocusGap = 3, FocusLine = 1.5;

        private readonly bool _motion;
        private readonly Grid _frame, _host;
        private readonly Canvas _marks;
        private readonly Button _close;
        private Button _main;
        private ProgressBar _line;
        private TextBlock _status;
        private bool _busy;

        /// <param name="motion">Pages fade in and the progress line glides (never in pictures, and never when Windows' animations are off).</param>
        public SetupWindow(string title, bool motion)
        {
            _motion = motion && SystemParameters.ClientAreaAnimation;
            Title = title;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanMinimize;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            UseLayoutRounding = true;
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            _frame = new Grid { Width = FrameWidth, MinHeight = MinFrameHeight };
            var back = new Border { CornerRadius = new CornerRadius(24) };
            back.SetResourceReference(Border.BackgroundProperty, "ShellBrush");
            _frame.Children.Add(back);

            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(56) });
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var header = new Grid { Background = Brushes.Transparent };
            header.MouseLeftButtonDown += (s, e) => DragMove();
            var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Side - 4, 0, 0, 0) };
            brand.Children.Add(new Sprout { Width = 26, Height = 26, Leaf = Paint("Sage"), Leaf2 = Paint("Mint"), Stem = Paint("Muted"), Margin = new Thickness(0, 0, 8, 2) });
            TextBlock name = Text(Words.AppName, 15, "Cream", FontWeights.SemiBold, "DisplayFont");
            name.VerticalAlignment = VerticalAlignment.Center;
            brand.Children.Add(name);
            header.Children.Add(brand);
            _close = new Button { Content = Glyphs.Close, Focusable = true, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, Side - 8, 0), ToolTip = Words.Close };
            _close.SetResourceReference(StyleProperty, "Bare");
            _close.FocusVisualStyle = FocusMark(14);
            AutomationProperties.SetName(_close, Words.Close);
            _close.Click += (s, e) => Close();
            header.Children.Add(_close);
            body.Children.Add(header);
            _host = new Grid { Margin = new Thickness(Side, 6, Side, 20) };
            Grid.SetRow(_host, 1);
            body.Children.Add(_host);
            _frame.Children.Add(body);

            var rim = new Border { CornerRadius = new CornerRadius(24), BorderThickness = new Thickness(1), IsHitTestVisible = false };
            rim.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            _frame.Children.Add(rim);
            _marks = new Canvas { IsHitTestVisible = false };
            _frame.Children.Add(_marks);
            Content = _frame;

            Closing += (s, e) => { if (_busy) e.Cancel = true; };   // not while the work is under way
            Loaded += (s, e) => KeepHeight(_frame.ActualHeight);
        }

        public FrameworkElement Shell { get { return _frame; } }

        /// <summary>The window keeps the height of its first page: the pages after it never make it jump.</summary>
        public void KeepHeight(double height)
        {
            if (height > _frame.MinHeight) _frame.MinHeight = height;
        }

        // ------------------------------------------------------------------ the pages

        public void ShowForm(Page page, Row[] rows, Action main, Action other)
        {
            var top = new StackPanel();
            top.Children.Add(Text(page.Title, 22, "Cream", FontWeights.SemiBold, "DisplayFont"));
            TextBlock body = Wrapped(page.Body, 13, "Muted");
            body.Margin = new Thickness(0, 6, 0, 0);
            top.Children.Add(body);
            if (page.Facts.Length > 0) top.Children.Add(Card(page.Facts));
            var switches = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            for (int i = 0; i < rows.Length; i++) switches.Children.Add(Switch(rows[i], i + 1));
            top.Children.Add(switches);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Button cancel = Press("Soft", page.Other, 14, other);
            cancel.IsCancel = true;
            cancel.TabIndex = 20;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            buttons.Children.Add(cancel);
            _main = Press("Primary", page.Main, 16, main);
            _main.IsDefault = true;
            _main.TabIndex = 21;
            buttons.Children.Add(_main);
            Turn(Stack(top, buttons), false);
        }

        public void ShowWorking(Page page)
        {
            var scene = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock title = Text(page.Title, 22, "Cream", FontWeights.SemiBold, "DisplayFont");
            title.HorizontalAlignment = HorizontalAlignment.Center;
            scene.Children.Add(title);
            _line = new ProgressBar { Minimum = 0, Maximum = 1, Width = LineWidth, Height = 4, Margin = new Thickness(0, 22, 0, 0), Focusable = false, Template = LineTemplate() };
            AutomationProperties.SetName(_line, page.Title);
            scene.Children.Add(_line);
            _status = Text(" ", 13, "Muted", FontWeights.Normal, null);
            _status.HorizontalAlignment = HorizontalAlignment.Center;
            _status.Margin = new Thickness(0, 12, 0, 0);
            scene.Children.Add(_status);
            _main = null;
            Turn(Stack(scene, new Border { Height = ButtonHeight }), true);   // no buttons while it works; their place stays
        }

        public void SetProgress(double fraction, string status)
        {
            if (_line == null || fraction < 0) return;
            _status.Text = status;
            if (_motion) _line.BeginAnimation(RangeBase.ValueProperty, new DoubleAnimation(fraction, TimeSpan.FromMilliseconds(220)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
            else _line.Value = fraction;
        }

        public void ShowMessage(Page page, Action main)
        {
            var scene = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 10) };   // air, also on a page that makes the window grow
            scene.Children.Add(Emblem(page.Kind));
            TextBlock title = Centred(page.Title, 22, "Cream", FontWeights.SemiBold, "DisplayFont");
            title.Margin = new Thickness(0, 18, 0, 0);
            scene.Children.Add(title);
            TextBlock body = Centred(page.Body, 13, "Muted", FontWeights.Normal, null);
            body.Margin = new Thickness(0, 8, 0, 0);
            scene.Children.Add(body);
            for (int i = 0; i < page.Extra.Length; i++)
            {
                TextBlock extra = Centred(page.Extra[i], 12.5, "Gold", FontWeights.Normal, null);
                extra.Margin = new Thickness(0, i == 0 ? 14 : 8, 0, 0);   // each of these lines is a message of its own: more air between two of them than between the lines of one
                scene.Children.Add(extra);
            }
            _main = Press("Primary", page.Main, 16, main);
            _main.IsDefault = true;
            _main.IsCancel = true;
            _main.TabIndex = 21;
            _main.HorizontalAlignment = HorizontalAlignment.Right;
            _line = null;
            Turn(Stack(scene, _main), false);
        }

        /// <summary>A page: what it says above, and its buttons in the last line.</summary>
        private static Grid Stack(UIElement above, UIElement lastLine)
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(above);
            var fe = (FrameworkElement)lastLine;
            fe.Margin = new Thickness(fe.Margin.Left, 18, fe.Margin.Right, 0);
            Grid.SetRow(fe, 1);
            g.Children.Add(fe);
            return g;
        }

        /// <summary>Turns to a page: it fades in over 180 ms and rises 8 px, unless motion is off.</summary>
        private void Turn(FrameworkElement page, bool busy)
        {
            _busy = busy;
            _close.IsEnabled = !busy;
            _close.Opacity = busy ? 0.35 : 1;
            _host.Children.Clear();
            _host.Children.Add(page);
            if (_main != null && IsLoaded) _main.Focus();
            if (!_motion) return;
            var rise = new TranslateTransform(0, 8);
            page.RenderTransform = rise;
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        }

        protected override void OnContentRendered(EventArgs e)
        {
            base.OnContentRendered(e);
            if (_main != null) _main.Focus();   // Enter and Space press the main button; Tab goes on from there
        }

        // ------------------------------------------------------------------ the parts

        private static Brush Paint(string key) { return (Brush)Application.Current.Resources[key]; }

        private static TextBlock Text(string text, double size, string brushKey, FontWeight weight, string fontKey)
        {
            var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.NoWrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            t.SetResourceReference(TextBlock.FontFamilyProperty, fontKey ?? "UiFont");
            return t;
        }

        private static TextBlock Wrapped(string text, double size, string brushKey)
        {
            TextBlock t = Text(text, size, brushKey, FontWeights.Normal, null);
            t.TextWrapping = TextWrapping.Wrap;
            return t;
        }

        /// <summary>A centred text of a result page, broken into lines by Lines.Balance: in balance, never one word alone at the end.</summary>
        private static TextBlock Centred(string text, double size, string brushKey, FontWeight weight, string fontKey)
        {
            TextBlock t = Text(text, size, brushKey, weight, fontKey);
            var face = new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch);
            Func<string, double> measure = s => new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, Brushes.Black, 1.0).Width;
            t.Text = string.Join("\n", Lines.Balance(text, MessageWidth, measure));
            t.TextWrapping = TextWrapping.Wrap;   // only a single word that is wider than the page is still broken
            t.TextAlignment = TextAlignment.Center;
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.MaxWidth = MessageWidth;
            return t;
        }

        private static TextBlock Glyph(string glyph, double size, string brushKey)
        {
            TextBlock t = Text(glyph, size, brushKey, FontWeights.Normal, "IconFont");
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        /// <summary>The card of the first page: a few short lines, each with a small line icon.</summary>
        private static Border Card(string[] facts)
        {
            var card = new Border { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Padding = new Thickness(14, 13, 14, 13), Margin = new Thickness(0, 16, 0, 0) };
            card.SetResourceReference(Border.BackgroundProperty, "Surface");
            card.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            var lines = new StackPanel();
            for (int i = 0; i < facts.Length; i++)
            {
                var line = new Grid { Margin = new Thickness(0, i == 0 ? 0 : 9, 0, 0) };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                TextBlock icon = Glyph(Glyphs.Facts[i % Glyphs.Facts.Length], 14, "Sage");
                icon.HorizontalAlignment = HorizontalAlignment.Left;
                icon.VerticalAlignment = VerticalAlignment.Top;
                icon.Margin = new Thickness(0, 2, 0, 0);
                line.Children.Add(icon);
                TextBlock text = Wrapped(facts[i], 12.5, "Cream");
                Grid.SetColumn(text, 1);
                line.Children.Add(text);
                lines.Children.Add(line);
            }
            card.Child = lines;
            return card;
        }

        /// <summary>A row as in the app's Settings: a title, one line under it, the app's switch on the right.</summary>
        private static Grid Switch(Row row, int tabIndex)
        {
            var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Wrapped(row.Title, 13, "Cream"));
            text.Children.Add(Wrapped(row.Line, 11.5, "Muted"));
            g.Children.Add(text);
            var box = new CheckBox { IsChecked = row.On, Focusable = true, TabIndex = tabIndex, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            box.SetResourceReference(StyleProperty, "Switch");
            box.FocusVisualStyle = FocusMark(11.5);
            AutomationProperties.SetName(box, row.Title);
            AutomationProperties.SetHelpText(box, row.Line);
            box.Click += (s, e) => row.On = box.IsChecked == true;
            Grid.SetColumn(box, 1);
            g.Children.Add(box);
            return g;
        }

        private static Button Press(string styleKey, string label, double cornerRadius, Action click)
        {
            var b = new Button { Content = label, Height = ButtonHeight, MinWidth = 96, Focusable = true };
            b.SetResourceReference(StyleProperty, styleKey);
            b.FocusVisualStyle = FocusMark(cornerRadius);
            AutomationProperties.SetName(b, label);
            b.Click += (s, e) => click();
            return b;
        }

        /// <summary>What stands above the title of a result: the app's ring with a check mark, or a quiet round badge with an icon.</summary>
        private static FrameworkElement Emblem(string kind)
        {
            var g = new Grid { Width = 96, Height = 96, HorizontalAlignment = HorizontalAlignment.Center };
            if (kind == Page.Done)
            {
                g.Children.Add(new FullRing { Fill = Paint("RingBrush"), Track = Paint("Track") });
                g.Children.Add(Glyph(Glyphs.Check, 30, "Sage"));
                return g;
            }
            var badge = new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(36), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            badge.SetResourceReference(Border.BackgroundProperty, "Surface");
            badge.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            badge.Child = kind == Page.Warn ? Glyph(Glyphs.Warning, 30, "Gold") : Glyph(Glyphs.Info, 30, "Sage");
            g.Children.Add(badge);
            return g;
        }

        /// <summary>The thin progress line: the app's track and accent colours, 4 px, rounded.</summary>
        private static ControlTemplate LineTemplate()
        {
            var track = new FrameworkElementFactory(typeof(Border), "PART_Track");
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            track.SetResourceReference(Border.BackgroundProperty, "Track");
            var fill = new FrameworkElementFactory(typeof(Border), "PART_Indicator");
            fill.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            fill.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
            fill.SetResourceReference(Border.BackgroundProperty, "Sage");
            var root = new FrameworkElementFactory(typeof(Grid));
            root.AppendChild(track);
            root.AppendChild(fill);
            return new ControlTemplate(typeof(ProgressBar)) { VisualTree = root };
        }

        /// <summary>The mark of the keyboard focus (after Tab): a thin light outline around the control, a little off its edge.</summary>
        private static Style FocusMark(double cornerRadius)
        {
            var outline = new FrameworkElementFactory(typeof(Border));
            outline.SetValue(Border.BorderThicknessProperty, new Thickness(FocusLine));
            outline.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius + FocusGap + FocusLine));
            outline.SetValue(MarginProperty, new Thickness(-FocusGap - FocusLine));
            outline.SetValue(SnapsToDevicePixelsProperty, true);
            outline.SetResourceReference(Border.BorderBrushProperty, "Mint");
            var style = new Style(typeof(Control));
            style.Setters.Add(new Setter(TemplateProperty, new ControlTemplate(typeof(Control)) { VisualTree = outline }));
            return style;
        }

        // ------------------------------------------------------------------ for the pictures and the off-screen run

        /// <summary>The button or switch with this name (its automation name), on the page first, then in the header.</summary>
        private ButtonBase Named(string name)
        {
            return Named(_host, name) ?? Named(_close, name);
        }

        private static ButtonBase Named(DependencyObject under, string name)
        {
            var b = under as ButtonBase;
            if (b != null && AutomationProperties.GetName(b) == name) return b;
            int n = VisualTreeHelper.GetChildrenCount(under);
            for (int i = 0; i < n; i++)
            {
                ButtonBase found = Named(VisualTreeHelper.GetChild(under, i), name);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>Presses a button or flips a switch by its name, exactly as a click would.</summary>
        public string Click(string name)
        {
            ButtonBase b = Named(name);
            if (b == null) return "not found";
            if (!b.IsEnabled) return "disabled";
            var box = b as CheckBox;
            if (box != null) box.IsChecked = box.IsChecked != true;
            b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            return "ok";
        }

        public string MainName { get { return _main == null ? null : AutomationProperties.GetName(_main); } }

        /// <summary>Pictures only: draws the focus mark of this control, as Windows shows it after Tab (a window that is never shown has no keyboard focus).</summary>
        public bool MarkFocus(string name)
        {
            ButtonBase b = Named(name);
            if (b == null || b.FocusVisualStyle == null) return false;
            Point at = b.TranslatePoint(new Point(0, 0), _frame);
            var mark = new Control { Style = b.FocusVisualStyle, Width = b.ActualWidth, Height = b.ActualHeight };
            Canvas.SetLeft(mark, at.X);
            Canvas.SetTop(mark, at.Y);
            _marks.Children.Add(mark);
            return true;
        }
    }

    /// <summary>Leads a window through a flow: the question, the work, the result.</summary>
    internal sealed class Conductor
    {
        private const int CalmMs = 700;   // the working page stays at least this long: a page that only flashes by reads as a glitch

        private readonly IFlow _flow;
        private readonly SetupWindow _window;
        private readonly bool _calm;

        public Conductor(IFlow flow, SetupWindow window, bool calm) { _flow = flow; _window = window; _calm = calm; }

        /// <summary>The last page is up.</summary>
        public bool Finished { get; private set; }

        /// <summary>A window that is closed before the work was started counts as cancelled.</summary>
        public int ExitCode { get { return Finished ? _flow.ExitCode : ExitCodes.Cancelled; } }

        public void Begin()
        {
            Page first = _flow.First();
            if (first.Kind == Page.Form) _window.ShowForm(first, _flow.Rows, Work, _window.Close);
            else
            {
                Finished = true;
                _window.ShowMessage(first, _window.Close);
            }
        }

        private void Work()
        {
            _window.ShowWorking(_flow.Working);
            var worker = new Thread(() =>
            {
                Stopwatch clock = Stopwatch.StartNew();
                Page last = _flow.Run((step, fraction) => Post(() => _window.SetProgress(fraction, Words.Status(step))));
                if (_calm && clock.ElapsedMilliseconds < CalmMs) Thread.Sleep(CalmMs - (int)clock.ElapsedMilliseconds);
                Post(() =>
                {
                    Finished = true;
                    _window.ShowMessage(last, _window.Close);
                });
            });
            worker.SetApartmentState(ApartmentState.STA);   // the Start menu shortcut is made through the shell's COM interface
            worker.Start();
        }

        private void Post(Action action) { _window.Dispatcher.BeginInvoke(action); }
    }

    internal static class Ui
    {
        /// <summary>Shows the window and returns the exit code. With /drive nothing is shown: the window is built, pressed and drawn off-screen.</summary>
        public static int Show(IFlow flow, Options o, Log log)
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;   // as the app: this small window never needs the graphics card
            var app = new Application();
            app.Resources = Look.Build(false);
            app.DispatcherUnhandledException += (s, e) =>
            {
                log.Error("Window", e.Exception);
                e.Handled = true;   // the work has its own thread and its own error page; a drawing problem must not end it
            };
            var window = new SetupWindow(flow.Title, !o.Drive);
            var conductor = new Conductor(flow, window, !o.Drive);
            conductor.Begin();
            if (o.Drive) return Pictures.Drive(o, window, conductor);
            app.Run(window);
            return conductor.ExitCode;
        }
    }

    /// <summary>One picture of /snapshot: a page in a state.</summary>
    internal sealed class Scene
    {
        public string Name;                  // the picture's file name, without ".png"
        public Page Page;
        public Row[] Rows = new Row[0];      // the switches of a question
        public double Progress;              // a working page: how far the line is
        public string Status;                // ... and the line under it
        public string FrameOf;               // the question this page follows in a real run: it keeps that window's height
        public string Focus;                 // the control that carries the keyboard focus mark in this picture
    }

    /// <summary>
    /// The window without a screen: it is built, never shown, measured and arranged by hand and drawn into PNG
    /// files, on the same dark backdrop as the app's own --snapshot pictures.
    /// </summary>
    internal static class Pictures
    {
        private const double Backdrop = 26;
        private const int DriveLimitMs = 240000;

        /// <summary>/snapshot=FOLDER: every page, once with this PC's fonts and once with the fonts of Windows 10, and snapshots.txt.</summary>
        public static int DrawAll(Options o, string title, Scene[] scenes)
        {
            try { using (Process me = Process.GetCurrentProcess()) me.PriorityClass = ProcessPriorityClass.BelowNormal; }
            catch (Exception) { }   // drawing is never urgent
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            var app = new Application();
            var report = new StringBuilder();
            report.AppendLine(title + ": " + scenes.Length + " pictures, " + SetupWindow.FrameWidth + " px wide, scale " + o.Scale.ToString(CultureInfo.InvariantCulture));
            int problems = 0;
            foreach (bool windows10Fonts in new[] { false, true })
            {
                string folder = windows10Fonts ? Path.Combine(o.Snapshot, "windows10-fonts") : o.Snapshot;
                Directory.CreateDirectory(folder);
                app.Resources = Look.Build(windows10Fonts);
                report.AppendLine();
                report.AppendLine(windows10Fonts ? "with the fonts of Windows 10 (folder windows10-fonts)" : "with this PC's fonts");
                foreach (string key in new[] { "UiFont", "DisplayFont", "IconFont" })
                {
                    string fonts = "" + app.Resources[key];
                    report.AppendLine("  " + key + " = " + fonts);
                    if (windows10Fonts && (fonts.Contains("Segoe UI Variable") || fonts.Contains("Segoe Fluent Icons")))
                    {
                        problems++;
                        report.AppendLine("  NOT THE FONTS OF WINDOWS 10: Styles.xaml names its fonts differently now");
                    }
                }
                foreach (string key in Look.Missing(app.Resources))
                {
                    problems++;
                    report.AppendLine("  MISSING IN THE LOOK: " + key + " (Styles.xaml asks for it)");
                }
                var heights = new Dictionary<string, double>();
                foreach (Scene scene in scenes)
                {
                    SetupWindow window = Compose(title, scene);
                    if (scene.FrameOf != null && heights.ContainsKey(scene.FrameOf)) window.KeepHeight(heights[scene.FrameOf]);
                    Layout(window);
                    heights[scene.Name] = window.Shell.ActualHeight;
                    if (scene.Focus != null && window.MarkFocus(scene.Focus)) Layout(window);
                    Save(window, Path.Combine(folder, scene.Name + ".png"), o.Scale);
                    List<string> found = LayoutProblems(window.Shell);
                    problems += found.Count;
                    report.AppendLine("  " + scene.Name + ".png  " + window.Shell.ActualWidth + " x " + window.Shell.ActualHeight + (found.Count == 0 ? "  layout ok" : "  LAYOUT: " + string.Join("; ", found.ToArray())));
                }
            }
            report.AppendLine();
            report.AppendLine("icons (each has to be in both icon fonts)");
            foreach (string glyph in Glyphs.All)
            {
                string line = GlyphLine(glyph);
                if (line.Contains("MISSING")) problems++;
                report.AppendLine("  " + line);
            }
            report.AppendLine();
            report.AppendLine(problems == 0 ? "no problem found" : problems + " problem(s) found");
            File.WriteAllText(Path.Combine(o.Snapshot, "snapshots.txt"), report.ToString(), new UTF8Encoding(false));
            return problems == 0 ? ExitCodes.Done : ExitCodes.Failed;
        }

        /// <summary>
        /// /drive (with /snapshot and /testroot): the window is built but never shown, the named switches are
        /// flipped and the main button is pressed as clicks would do it, the work runs for real inside the test
        /// root, and the first and the last page are saved as pictures.
        /// </summary>
        public static int Drive(Options o, SetupWindow window, Conductor conductor)
        {
            Directory.CreateDirectory(o.Snapshot);
            var report = new StringBuilder();
            Layout(window);
            window.KeepHeight(window.Shell.ActualHeight);
            Save(window, Path.Combine(o.Snapshot, "drive-1-first.png"), o.Scale);
            bool timedOut = false;
            if (!conductor.Finished)
            {
                foreach (string name in (o.DriveClicks ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                    report.AppendLine("click " + name.Trim() + ": " + window.Click(name.Trim()));
                Layout(window);
                Save(window, Path.Combine(o.Snapshot, "drive-2-chosen.png"), o.Scale);
                report.AppendLine("click " + window.MainName + ": " + window.Click(window.MainName));

                // the work has its own thread and reports through this thread's queue: keep the queue going until the last page is up
                var frame = new DispatcherFrame();
                Stopwatch clock = Stopwatch.StartNew();
                var watch = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (s, e) =>
                {
                    timedOut = !conductor.Finished && clock.ElapsedMilliseconds > DriveLimitMs;
                    if (conductor.Finished || timedOut) frame.Continue = false;
                }, Dispatcher.CurrentDispatcher);
                Dispatcher.PushFrame(frame);
                watch.Stop();
                Layout(window);
                Save(window, Path.Combine(o.Snapshot, "drive-3-last.png"), o.Scale);
            }
            report.AppendLine(timedOut ? "the work did not finish in time" : "exit code " + conductor.ExitCode);
            File.WriteAllText(Path.Combine(o.Snapshot, "drive.txt"), report.ToString(), new UTF8Encoding(false));
            return timedOut ? ExitCodes.Failed : conductor.ExitCode;
        }

        private static SetupWindow Compose(string title, Scene scene)
        {
            var window = new SetupWindow(title, false);
            Action nothing = () => { };
            if (scene.Page.Kind == Page.Form) window.ShowForm(scene.Page, scene.Rows, nothing, nothing);
            else if (scene.Page.Kind == Page.Working)
            {
                window.ShowWorking(scene.Page);
                Layout(window);
                window.SetProgress(scene.Progress, scene.Status);
            }
            else window.ShowMessage(scene.Page, nothing);
            return window;
        }

        private static void Layout(SetupWindow window)
        {
            FrameworkElement frame = window.Shell;
            frame.InvalidateMeasure();
            frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            frame.Arrange(new Rect(frame.DesiredSize));
            frame.UpdateLayout();
        }

        private static void Save(SetupWindow window, string file, double scale)
        {
            FrameworkElement frame = window.Shell;
            double w = frame.ActualWidth, h = frame.ActualHeight;
            var picture = new DrawingVisual();
            using (DrawingContext dc = picture.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x24, 0x28, 0x2C), Color.FromRgb(0x12, 0x14, 0x16), 90), null, new Rect(0, 0, w + Backdrop * 2, h + Backdrop * 2));
                var brush = new VisualBrush(frame) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h) };
                dc.DrawRectangle(brush, null, new Rect(Backdrop, Backdrop, w, h));
            }
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling((w + Backdrop * 2) * scale), (int)Math.Ceiling((h + Backdrop * 2) * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(picture);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = new FileStream(file, FileMode.Create, FileAccess.Write)) png.Save(stream);
        }

        /// <summary>What a careful look would also catch, found by measuring: a text that is cut off, or that leaves the window or its side margins.</summary>
        private static List<string> LayoutProblems(FrameworkElement frame)
        {
            var found = new List<string>();
            Visit(frame, element =>
            {
                var text = element as TextBlock;
                if (text == null || string.IsNullOrEmpty(text.Text) || text.ActualWidth <= 0) return;
                Point at = text.TranslatePoint(new Point(0, 0), frame);
                string what = (text.Text.Length > 40 ? text.Text.Substring(0, 40) + "..." : text.Text).Replace('\n', ' ');
                if (at.X < 15.5 || at.X + text.ActualWidth > frame.ActualWidth - 15.5 || at.Y < 0 || at.Y + text.ActualHeight > frame.ActualHeight - 15.5)
                    found.Add("too close to the edge: \"" + what + "\"");
                if (text.TextWrapping != TextWrapping.NoWrap) return;
                var natural = new FormattedText(text.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch), text.FontSize, Brushes.Black, 1.0);
                if (natural.WidthIncludingTrailingWhitespace > text.ActualWidth + 1) found.Add("cut off: \"" + what + "\"");
            });
            return found;
        }

        private static void Visit(DependencyObject under, Action<DependencyObject> each)
        {
            each(under);
            int n = VisualTreeHelper.GetChildrenCount(under);
            for (int i = 0; i < n; i++) Visit(VisualTreeHelper.GetChild(under, i), each);
        }

        private static string GlyphLine(string glyph)
        {
            var line = new StringBuilder("U+" + ((int)glyph[0]).ToString("X4", CultureInfo.InvariantCulture));
            foreach (string family in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
            {
                GlyphTypeface face;
                string answer = "font not installed on this PC";
                if (new Typeface(new FontFamily(family), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out face)
                    && face.Win32FamilyNames.Values.Contains(family))
                    answer = face.CharacterToGlyphMap.ContainsKey(glyph[0]) ? "yes" : "MISSING";
                line.Append("   " + family + ": " + answer);
            }
            return line.ToString();
        }
    }
}
