using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>Glue shared by the newer dashboard tabs (Music, Duet, Tools): who is visible, when to refresh, clean-up.</summary>
    internal sealed partial class IslandWindow
    {
        /// <summary>True while the dashboard is open on the given tab and actually on screen.</summary>
        private bool Showing(int tab) { return _state.Mode == IslandMode.Dash && _tab == tab && IsVisible; }

        private void OnModeChanged(IslandMode mode)
        {
            // the Claude page only comes on once the capsule has finished changing shape
            _paneAfterUtc = DateTime.UtcNow.AddMilliseconds(Reduced ? 60 : 660);
            ExtrasVisibility();
        }

        private void OnTabChanged(int was, int now)
        {
            _paneAfterUtc = DateTime.UtcNow.AddMilliseconds(Reduced ? 60 : 340);
            if (_state.Mode == IslandMode.Dash && !DashFits) ApplyMode(true); // the Duet tab is a bigger window
            ExtrasVisibility();
        }

        /// <summary>Starts / stops whatever only needs to run while its tab is on screen.</summary>
        private void ExtrasVisibility()
        {
            MusicActive(Showing(TabMusic));
            ToolsActive(Showing(TabTools));
            CalendarTabActive(Showing(TabCalendar));
            GameTabActive(Showing(TabGame));
            SyncPane();
        }

        private void TickExtras(DateTime now)
        {
            UpdateSway();
            SyncPane();
            // time spent on the Claude page does not count as "the mouse left": the fold-away countdown starts afterwards
            if (_mouseLeftUtc != DateTime.MaxValue && PaneEngaged) _mouseLeftUtc = now;
        }

        private void RefreshExtraTab()
        {
            if (_tab == TabTools) RefreshTools();
            else if (_tab == TabCalendar) { if (Showing(TabCalendar)) RefreshCalendar(); }
            else if (_tab == TabMusic) RefreshMusic();
            else if (_tab == TabGame) RefreshGame();
        }

        private void ApplyExtraTheme()
        {
            if (_tab == TabMusic && _mTitle != null) RefreshMusic();
            SparkBrushes();
            ThemePane();
        }

        private void DisposeExtras()
        {
            MusicActive(false);
            ToolsActive(false);
            DisposePane();
        }

        /// <summary>
        /// A short note that pops out of the island: an icon, a title and one line (a low battery, an automation's
        /// message). It is the same card as "Beautiful work", with another icon; gold when it asks for attention.
        /// </summary>
        public void ShowNote(string glyph, bool attention, string title, string line, double seconds)
        {
            ShowNote(glyph, attention, title, line, seconds, -1);
        }

        /// <summary>The same, with the ring filled to a level (0..1): a battery's card shows how little is left.</summary>
        public void ShowNote(string glyph, bool attention, string title, string line, double seconds, double level)
        {
            ShowMessage(attention ? CardKind.Milestone : CardKind.Done, title, line, seconds);
            if (!string.IsNullOrEmpty(glyph)) _cardGlyph.Text = glyph;
            if (level >= 0) _cardRing.Progress = Math.Max(0, Math.Min(1, level));
        }

        private DateTime _holdOpenUntilUtc = DateTime.MinValue;

        /// <summary>
        /// Keeps the dashboard from folding away for a while although the mouse is elsewhere: you are following steps
        /// in the browser and want to keep reading them. 0 ends it. Never longer than ten minutes.
        /// </summary>
        private void HoldOpen(double seconds)
        {
            _holdOpenUntilUtc = seconds <= 0 ? DateTime.MinValue : DateTime.UtcNow.AddSeconds(Math.Min(seconds, 600));
        }

        private bool HeldOpen { get { return DateTime.UtcNow < _holdOpenUntilUtc; } }

        /// <summary>True while you are typing in this dashboard, using the Duet page or following setup steps.</summary>
        public bool Engaged { get { return InputEngaged; } }

        /// <summary>A small all-caps caption in the dashboard's gold, like the Settings sections.</summary>
        private static TextBlock Caption(string s)
        {
            return Text(s, 10.5, "Gold", FontWeights.SemiBold, null);
        }

        /// <summary>Wrapped helper text.</summary>
        private static TextBlock Note(string s, double size, string brush)
        {
            TextBlock t = Text(s, size, brush, FontWeights.Normal, null);
            t.TextWrapping = TextWrapping.Wrap;
            return t;
        }

        /// <summary>A scroll area in the Settings tab's style: thin bar, soft fade at the bottom edge.</summary>
        private static ScrollViewer Scroller(UIElement content)
        {
            // The (invisible) background makes the fade belong to the area's own bottom edge. Without it the fade
            // follows the content, and a short list has its last line dimmed although nothing is hidden below it.
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, PanningMode = PanningMode.VerticalOnly, Margin = new Thickness(0, 0, -8, 0), Content = content, Background = Brushes.Transparent };
            var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            fade.GradientStops.Add(new GradientStop(Colors.Black, 0));
            fade.GradientStops.Add(new GradientStop(Colors.Black, 0.93));
            fade.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            fade.Freeze();
            sv.OpacityMask = fade;
            return sv;
        }

        /// <summary>
        /// The same scroll area for content that ends right at the bottom edge: the fade shows only while there is more
        /// below (otherwise a short list would have its last line dimmed for no reason), and when the scroll bar
        /// appears the content gives up 6 px of its right margin so it keeps its width (give the content a right
        /// margin of 8, as the views do).
        /// </summary>
        private static ScrollViewer ScrollerSmart(FrameworkElement content)
        {
            ScrollViewer sv = Scroller(content);
            Brush fade = sv.OpacityMask;
            sv.OpacityMask = null;
            double right = content.Margin.Right;
            sv.ScrollChanged += (s, e) =>
            {
                bool bar = sv.ComputedVerticalScrollBarVisibility == Visibility.Visible;
                bool more = sv.ScrollableHeight > 0.5 && sv.VerticalOffset < sv.ScrollableHeight - 0.5;
                Brush want = more ? fade : null;
                if (!ReferenceEquals(sv.OpacityMask, want)) sv.OpacityMask = want;
                double r = bar ? Math.Max(0, right - 6) : right;
                Thickness m = content.Margin;
                if (Math.Abs(m.Right - r) > 0.01) content.Margin = new Thickness(m.Left, m.Top, r, m.Bottom);
            };
            return sv;
        }

        /// <summary>A small Soft button with an icon and a word.</summary>
        private static Button IconText(string glyph, string label, string tip, RoutedEventHandler click)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var g = new TextBlock { Text = glyph, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 7, 0) };
            g.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            sp.Children.Add(g);
            sp.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            Button b = Btn("Soft", sp, tip ?? label, click);
            b.Padding = new Thickness(12, 7, 13, 7);
            b.FontSize = 12.5;
            return b;
        }
    }

    /// <summary>Album art helpers: decode once, small, frozen (usable from any thread afterwards).</summary>
    internal static class Art
    {
        public static BitmapSource Decode(byte[] bytes, int pixelWidth)
        {
            if (bytes == null || bytes.Length == 0) return null;
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.DecodePixelWidth = pixelWidth;
                bi.StreamSource = new MemoryStream(bytes);
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch (Exception) { return null; }
        }

        /// <summary>The picture's main colours, for the light around the screen.</summary>
        public static Rgb[] Colours(byte[] bytes, int max, out bool colourful)
        {
            colourful = false;
            BitmapSource small = Decode(bytes, 48);
            if (small == null) return new[] { Palette.Neutral };
            try
            {
                var conv = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
                int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
                if (w <= 0 || h <= 0 || w > 512 || h > 512) return new[] { Palette.Neutral };
                var px = new byte[stride * h];
                conv.CopyPixels(px, stride, 0);
                return Palette.Extract(px, w, h, stride, max, out colourful);
            }
            catch (Exception) { return new[] { Palette.Neutral }; }
        }
    }
}
