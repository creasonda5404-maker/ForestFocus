using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// The shelf: files and folders dropped on the island wait at the end of Tools > Clipboard until they are dragged
    /// into another program, opened, or taken off. Only paths are kept; nothing is opened or shown by itself.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private const string ShelfGlyph = "";
        private ShelfService _shelf;
        private StackPanel _shSection, _shRows;
        private TextBlock _shInfo, _shCaption;
        private string _shSig = "\n";
        private DateTime _shSeenUtc = DateTime.MinValue;
        private bool _shTestDone;

        // the drop
        private bool _shOver, _shGrow;
        private int _shGrowVersion;
        private DispatcherTimer _shLeave, _shDashTimer;
        private Rectangle _shRing;
        private Grid _shDash;
        private Border _shDashRing;
        private TextBlock _shDashText;

        // ================================================================================ Tools > Clipboard

        /// <summary>The "SHELF" section at the end of the clipboard list (not there at all while the shelf is empty).</summary>
        private FrameworkElement BuildShelfSection()
        {
            _shelf = ShelfService.Of(_c);
            _shSection = new StackPanel { Visibility = Visibility.Collapsed };
            _shInfo = Note("", 12.5, "Muted");
            _shInfo.Visibility = Visibility.Collapsed;
            _shSection.Children.Add(_shInfo);
            _shCaption = ClipCaption("SHELF", false);
            _shSection.Children.Add(_shCaption);
            _shRows = new StackPanel();
            _shSection.Children.Add(_shRows);
            Button clear = Small(IconText("", "Clear shelf", "Take everything off the shelf (the files stay where they are)", (s, e) => _shelf.Clear()));
            clear.Margin = new Thickness(0, 8, 0, 0);
            _shSection.Children.Add(clear);
            Action changed = ShelfChanged;
            _shelf.Changed += changed;
            Closed += (s, e) => _shelf.Changed -= changed;
            return _shSection;
        }

        private void ShelfChanged()
        {
            if (_shSection != null && Showing(TabTools) && _c.Settings.ToolsView == "Clipboard") RefreshClipboard();
        }

        /// <summary>Called at the end of every refresh of the clipboard list (about once a second while it is on screen).</summary>
        private void RefreshShelf()
        {
            if (_shSection == null) return;
            ShelfList list = _shelf.List;
            // the shelf rests while you search the copied texts
            bool show = list.Count > 0 && _clSearch.Text.Length == 0;
            bool said = false;
            if (show && _clInfo.Visibility == Visibility.Visible)
            {
                // the copied texts' own message stands above the shelf instead of in the middle of the view
                _shInfo.Text = _clInfo.Text;
                _clInfo.Visibility = Visibility.Collapsed;
                _clScroll.Visibility = Visibility.Visible;
                said = true;
            }
            _shInfo.Visibility = said ? Visibility.Visible : Visibility.Collapsed;
            _shSection.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;
            _shCaption.Margin = new Thickness(0, said ? 14 : (_clStack.Children.Count > 0 ? 18 : 2), 0, 4);
            // what each item is: looked at when the view opens, then every ten seconds while it stays open
            DateTime now = DateTime.UtcNow;
            _shelf.LookIfOld((now - _shSeenUtc).TotalSeconds > 2 ? 0 : 10);
            _shSeenUtc = now;
            string sig = _shelf.Version + "|" + list.Count + "|" + _c.Settings.Theme + _c.Settings.Accent;
            if (sig != _shSig)
            {
                _shSig = sig;
                _shRows.Children.Clear();
                int hover;
                if (!TestArgs.Active || !int.TryParse(TestArgs.Get("shelf-hover"), out hover)) hover = -1;
                for (int i = 0; i < list.Count; i++) _shRows.Children.Add(ShelfRow(list.Items[i], i == hover));
            }
            if (!_shTestDone && TestArgs.Active) ShelfTestSteps();
        }

        /// <summary>One row: the item's own icon, its name, its size (or "Folder", "Not found"), and on hover three buttons.</summary>
        private FrameworkElement ShelfRow(ShelfItem item, bool hovered)
        {
            string path = item.Path, name = ShelfList.NameOf(path);
            ShelfFacts f = _shelf.FactsOf(path);
            bool known = f != null, gone = known && !f.Exists;
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var iconBox = new Grid { Width = 16, Height = 16, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            if (known && f.Icon != null)
            {
                var img = new Image { Source = f.Icon, Width = 16, Height = 16, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                iconBox.Children.Add(img);
            }
            else
            {
                TextBlock g = Glyph(known && f.Folder ? "" : "", 13, "Muted");
                g.HorizontalAlignment = HorizontalAlignment.Center;
                iconBox.Children.Add(g);
            }
            if (gone) iconBox.Opacity = 0.4;
            row.Children.Add(iconBox);

            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock title = Text(name, 12.5, gone ? "Muted" : "Cream", FontWeights.Normal, null);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            words.Children.Add(title);
            TextBlock detail = Text(ShelfWords.Detail(known, known && f.Exists, known && f.Folder, known ? f.Size : -1), 10.5, gone ? "Gold" : "Muted", FontWeights.Normal, null);
            detail.Margin = new Thickness(0, 1, 0, 0);
            words.Children.Add(detail);
            Grid.SetColumn(words, 1);
            row.Children.Add(words);

            // the row's own buttons, drawn over the end of the name while the pointer is on the row
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            if (!gone)
            {
                actions.Children.Add(ShelfAction("", "Open", "Open " + name, () => _shelf.Open(path)));
                actions.Children.Add(ShelfAction("", "Show in folder", "Show " + name + " in its folder", () => _shelf.ShowInFolder(path)));
            }
            actions.Children.Add(ShelfAction("", "Remove (the file stays where it is)", "Take " + name + " off the shelf", () => _shelf.Remove(path)));
            var strip = new Border { Child = actions, CornerRadius = new CornerRadius(10), Padding = new Thickness(6, 0, 0, 0), Margin = new Thickness(0, 0, -6, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            strip.SetResourceReference(Border.BackgroundProperty, "Surface");
            Grid.SetColumnSpan(strip, 2);
            row.Children.Add(strip);

            var wrap = new Border { Child = row, CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(-10, 0, 0, 2), Background = Brushes.Transparent };
            wrap.ToolTip = gone ? path + "\nNot there any more: it was moved, renamed or deleted." : path + "\nDrag it into any program.";
            System.Windows.Automation.AutomationProperties.SetName(wrap, name);
            // while the buttons show, a long name ends in "…" just before them instead of being cut under them
            Action fit = () => title.Margin = new Thickness(0, 0, strip.IsHitTestVisible && strip.ActualWidth > 0 ? strip.ActualWidth - 4 : 0, 0);
            strip.SizeChanged += (s, a) => fit();
            Action<bool> look = on =>
            {
                if (on) wrap.SetResourceReference(Border.BackgroundProperty, "Surface");
                else wrap.Background = Brushes.Transparent;
                strip.IsHitTestVisible = on;
                fit();
            };
            look(hovered);
            ShowStrip(strip, hovered, false);
            wrap.MouseEnter += (s, a) => { look(true); ShowStrip(strip, true, true); };
            wrap.MouseLeave += (s, a) => { look(false); ShowStrip(strip, false, true); };
            if (!gone) ShelfDragSource(wrap, path);
            return wrap;
        }

        private static Button ShelfAction(string glyph, string tip, string name, Action click)
        {
            Button b = ClipAction(glyph, tip, click);
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            return b;
        }

        /// <summary>A row can be dragged out of the island into any program, as a file from Explorer would be.</summary>
        private void ShelfDragSource(FrameworkElement row, string path)
        {
            Point down = new Point();
            bool armed = false;
            row.PreviewMouseLeftButtonDown += (s, e) =>
            {
                armed = !IsInteractive(e.OriginalSource as DependencyObject, row);
                down = e.GetPosition(row);
            };
            row.PreviewMouseLeftButtonUp += (s, e) => armed = false;
            row.MouseLeave += (s, e) => { if (e.LeftButton != MouseButtonState.Pressed) armed = false; };
            row.PreviewMouseMove += (s, e) =>
            {
                if (!armed || e.LeftButton != MouseButtonState.Pressed) return;
                Point p = e.GetPosition(row);
                if (Math.Abs(p.X - down.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - down.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                armed = false;
                _shOut = true;
                try { _shelf.DragOut(row, path); }
                finally { _shOut = false; }
            };
        }

        private bool _shOut;   // one of our own rows is being dragged: the island does not take it back

        /// <summary>Test runs only: --shelf-scroll=1 (or end) shows the shelf, --shelf-drag-out=N drags row N out (a dry line).</summary>
        private void ShelfTestSteps()
        {
            if (_shRows.ActualWidth <= 0) return;
            _shTestDone = true;
            string scroll = TestArgs.Get("shelf-scroll");
            if (scroll != null)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var content = _clScroll.Content as UIElement;
                    if (scroll == "end") _clScroll.ScrollToEnd();
                    else if (content != null) _clScroll.ScrollToVerticalOffset(Math.Max(0, _shCaption.TranslatePoint(new Point(0, 0), content).Y - 8));
                }), DispatcherPriority.Loaded);
            int n;
            if (int.TryParse(TestArgs.Get("shelf-drag-out"), out n) && n >= 0 && n < _shelf.List.Count) _shelf.DragOut(null, _shelf.List.Items[n].Path);
        }

        // ================================================================================ the drop

        /// <summary>
        /// Files dragged onto the island go on the shelf: the small pill grows a little and shows a "drop here" outline,
        /// the open dashboard shows a ring and a short line. Only files and folders are taken; text is ignored.
        /// </summary>
        private void BuildShelfDrop()
        {
            if (_shelf == null) _shelf = ShelfService.Of(_c);
            _host.AllowDrop = true;
            _host.AddHandler(DragDrop.DragEnterEvent, new DragEventHandler(ShelfDragOver), true);
            _host.AddHandler(DragDrop.DragOverEvent, new DragEventHandler(ShelfDragOver), true);
            _host.AddHandler(DragDrop.DragLeaveEvent, new DragEventHandler((s, e) => { _shLeave.Stop(); _shLeave.Start(); }), true);
            _host.AddHandler(DragDrop.DropEvent, new DragEventHandler(ShelfDrop), true);
            // moving from one part of the island to another raises "leave" and "over" right after each other
            _shLeave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _shLeave.Tick += (s, e) => { _shLeave.Stop(); ShelfDragHere(false, 0); };

            _shRing = new Rectangle { StrokeThickness = 1.2, StrokeDashArray = new DoubleCollection { 2.4, 1.8 }, Margin = new Thickness(2.5), IsHitTestVisible = false, Opacity = 0, Visibility = Visibility.Collapsed };
            _shRing.SetResourceReference(Shape.StrokeProperty, "PillText");
            _pillView.SizeChanged += (s, e) => { double r = Math.Max(0, (e.NewSize.Height - 5) / 2); _shRing.RadiusX = r; _shRing.RadiusY = r; };
            _pillView.Children.Add(_shRing);

            _shDash = new Grid { IsHitTestVisible = false, Opacity = 0, Visibility = Visibility.Collapsed };
            Panel.SetZIndex(_shDash, 90);
            _shDashRing = new Border { BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(29), Margin = new Thickness(1), IsHitTestVisible = false };
            _shDashRing.SetResourceReference(Border.BorderBrushProperty, "Sage");
            _shDash.Children.Add(_shDashRing);
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock icon = Glyph(ShelfGlyph, 13, "Sage");
            icon.Margin = new Thickness(0, 0, 9, 0);
            line.Children.Add(icon);
            _shDashText = Text("", 12.5, "Cream", FontWeights.Normal, null);
            _shDashText.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(_shDashText);
            var label = new Border { Child = line, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Padding = new Thickness(14, 8, 16, 9),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 24) };
            label.SetResourceReference(Border.BackgroundProperty, "SurfaceHover");
            label.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            _shDash.Children.Add(label);
            _dashView.Children.Add(_shDash);

            if (TestArgs.Active) ShelfTestTimers();
        }

        /// <summary>The small pill's size: a little bigger while files are dragged over it.</summary>
        private Size ShelfPillSize(Size pill)
        {
            // grows by the same few pixels whatever its width (35x22 -> 44x28; a wide music pill does not balloon)
            return _shGrow ? new Size(pill.Width + pill.Height * 0.4, pill.Height * 1.25) : pill;
        }

        private static string[] ShelfFiles(IDataObject data)
        {
            try
            {
                if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return null;
                var files = data.GetData(DataFormats.FileDrop) as string[];
                return files != null && files.Length > 0 ? files : null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>Text dragged onto one of our text boxes is theirs, as it always was.</summary>
        private static bool ForTextBox(DragEventArgs e)
        {
            var d = e.OriginalSource as DependencyObject;
            bool inBox = false;
            while (d != null && !inBox)
            {
                if (d is TextBoxBase || d is PasswordBox) inBox = true;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            if (!inBox) return false;
            try { return ShelfFiles(e.Data) == null || e.Data.GetDataPresent(DataFormats.UnicodeText) || e.Data.GetDataPresent(DataFormats.Text); }
            catch (Exception) { return true; }
        }

        private static DragDropEffects ShelfEffect(DragDropEffects allowed)
        {
            // a link: the shelf keeps the path. Never "move": the place the file came from must not give it up.
            if ((allowed & DragDropEffects.Link) != 0) return DragDropEffects.Link;
            return (allowed & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void ShelfDragOver(object sender, DragEventArgs e)
        {
            if (ForTextBox(e)) return;
            string[] files = _shOut ? null : ShelfFiles(e.Data);
            e.Effects = files == null ? DragDropEffects.None : ShelfEffect(e.AllowedEffects);
            e.Handled = true;
            if (e.Effects != DragDropEffects.None) ShelfDragHere(true, files.Length);
        }

        private void ShelfDrop(object sender, DragEventArgs e)
        {
            _shLeave.Stop();
            if (ForTextBox(e)) { ShelfDragHere(false, 0); return; }
            string[] files = _shOut ? null : ShelfFiles(e.Data);
            e.Effects = files == null ? DragDropEffects.None : ShelfEffect(e.AllowedEffects);
            e.Handled = true;
            if (files == null || e.Effects == DragDropEffects.None) { ShelfDragHere(false, 0); return; }
            ShelfTake(files);
        }

        /// <summary>
        /// Dropped files go on the shelf. Nothing is opened. The small island answers with a short card ("3 files on
        /// the shelf"); the open dashboard says the same in its own line, without a card over what you are doing.
        /// </summary>
        private void ShelfTake(IList<string> dropped)
        {
            bool dash = _state.Mode == IslandMode.Dash;
            var paths = new List<string>();
            foreach (string p in dropped) if (ShelfList.IsSafePath(p)) paths.Add(p);
            ShelfDropEnd(dash && paths.Count > 0);
            if (paths.Count == 0) return;
            int taken = _shelf.Add(paths);
            var top = new List<string>();
            for (int i = 0; i < taken && i < _shelf.List.Count; i++) top.Add(_shelf.List.Items[i].Path);
            int asked = paths.Count;
            _shelf.Look(top, facts =>
            {
                int files = 0, folders = 0;
                foreach (ShelfFacts f in facts) { if (f.Folder) folders++; else files++; }
                string title = ShelfWords.DropTitle(files, folders);
                if (dash && _state.Mode == IslandMode.Dash) { ShelfDashSay(title); return; }
                _c.Notify(new IslandNote { Glyph = ShelfGlyph, Attention = false, Title = title, Line = ShelfWords.DropLine(taken, asked), Short = title,
                    Seconds = 4, Key = "shelf:drop", UntilUtc = DateTime.UtcNow.AddMinutes(1) });
            });
        }

        /// <summary>Files are dragged over this island (true) or went away (false).</summary>
        private void ShelfDragHere(bool on, int count)
        {
            if (on) _shLeave.Stop();
            if (on && _shOver) return;
            if (!on && !_shOver) return;
            _shOver = on;
            // a drag from another program sends the island no mouse moves: while files are over it, it counts as
            // pointed at (an edge-peek pill does not tuck away under the drag, an open dashboard does not fold)
            _mouseLeftUtc = on ? DateTime.MaxValue : DateTime.UtcNow;
            if (on && _state.Mode == IslandMode.Pill) ShelfPillLook(true);
            else if (!on && _shGrow) ShelfPillLook(false);
            if (on && _state.Mode == IslandMode.Dash)
            {
                _shDashText.Text = count == 1 ? "Drop to keep it on the shelf" : "Drop to keep them on the shelf";
                ShelfDashLook(true);
            }
            else if (!on) ShelfDashLook(false);
        }

        /// <summary>The drop happened: the pill goes back to its size (a card follows), the dashboard keeps its line.</summary>
        private void ShelfDropEnd(bool dashSays)
        {
            if (_shOver) _mouseLeftUtc = DateTime.UtcNow;
            _shOver = false;
            if (_shGrow)
            {
                // straight back with the usual morph: the card that follows grows out of it
                ++_shGrowVersion;
                _hostScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _hostScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                _hostScale.ScaleX = _hostScale.ScaleY = 1;
                _host.RenderTransformOrigin = new Point(0.5, 0.5);
                _shRing.BeginAnimation(OpacityProperty, null);
                _shRing.Opacity = 0;
                _shRing.Visibility = Visibility.Collapsed;
                _shGrow = false;
                Hover(false);
                ApplyMode(true);
            }
            if (dashSays) { _shDashText.Text = "On the shelf"; ShelfDashSay(null); }
            else ShelfDashLook(false);
        }

        private void ShelfPillLook(bool on)
        {
            int v = ++_shGrowVersion;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            Size small = PillSize(), big = new Size(small.Width * 1.25, small.Height * 1.25);
            if (on)
            {
                _shGrow = true;
                _peeked = false;
                ApplyMode(false); // the window takes the bigger size at once; the capsule grows into it
                Hover(true);
                _shRing.Visibility = Visibility.Visible;
                if (Reduced) { _shRing.Opacity = 1; return; }
                _host.RenderTransformOrigin = new Point(_anchor.Align == Align.Left ? 0 : 0.5, 0);
                _hostScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(small.Width / big.Width, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
                _hostScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(small.Height / big.Height, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
                _shRing.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
                return;
            }
            Action done = () =>
            {
                if (v != _shGrowVersion) return;
                _hostScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _hostScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                _hostScale.ScaleX = _hostScale.ScaleY = 1;
                _host.RenderTransformOrigin = new Point(0.5, 0.5);
                _shRing.BeginAnimation(OpacityProperty, null);
                _shRing.Opacity = 0;
                _shRing.Visibility = Visibility.Collapsed;
                _shGrow = false;
                Hover(false);
                if (_state.Mode == IslandMode.Pill) ApplyMode(false);
            };
            if (Reduced || _state.Mode != IslandMode.Pill) { done(); return; }
            var shrink = new DoubleAnimation(small.Width / big.Width, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease };
            shrink.Completed += (s, e) => done();
            _hostScale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
            _hostScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(small.Height / big.Height, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
            _shRing.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(160)));
        }

        private void ShelfDashLook(bool on)
        {
            if (_shDashTimer != null) _shDashTimer.Stop();
            _shDash.IsHitTestVisible = false; // during a drag the overlay never takes the mouse
            if (on)
            {
                _shDashRing.BeginAnimation(OpacityProperty, null);
                _shDashRing.Opacity = 1;
                _shDash.Visibility = Visibility.Visible;
                ShelfFade(_shDash, 1, 150);
            }
            else if (_shDash.Visibility == Visibility.Visible) ShelfFade(_shDash, 0, 150);
        }

        /// <summary>The dashboard's line says what was put on the shelf for a moment (null = keep its words), then goes.</summary>
        private void ShelfDashSay(string words)
        {
            if (words != null) _shDashText.Text = words;
            _shDash.Visibility = Visibility.Visible;
            _shDash.IsHitTestVisible = true; // the label covers the list for a moment: a click on it must not reach "Clear shelf" below
            _shDash.BeginAnimation(OpacityProperty, null);
            _shDash.Opacity = 1;
            if (Reduced) _shDashRing.Opacity = 0;
            else _shDashRing.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(150)));
            if (_shDashTimer == null)
            {
                _shDashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
                _shDashTimer.Tick += (s, e) => { _shDashTimer.Stop(); _shDash.IsHitTestVisible = false; ShelfFade(_shDash, 0, 200); };
            }
            _shDashTimer.Stop();
            _shDashTimer.Start();
        }

        private void ShelfFade(UIElement el, double to, int ms)
        {
            if (Reduced)
            {
                el.BeginAnimation(OpacityProperty, null);
                el.Opacity = to;
                if (to == 0) el.Visibility = Visibility.Collapsed;
                return;
            }
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            if (to == 0) a.Completed += (s, e) => { if (el.Opacity < 0.01 && !_shOver) el.Visibility = Visibility.Collapsed; };
            el.BeginAnimation(OpacityProperty, a);
        }

        /// <summary>
        /// Test runs only (the island that the pictures are taken of): --shelf-drag=COUNT[@MS] acts as if COUNT files
        /// were dragged over the island, --shelf-drop=FILES;FOLDERS[@MS] drops sample files of the run's own data folder.
        /// MS is when, after the start (3000 if not given).
        /// </summary>
        private void ShelfTestTimers()
        {
            if (!_display.Primary) return;
            ShelfTestAt(TestArgs.Get("shelf-drag"), arg =>
            {
                int n;
                ShelfService.Dry("shelf test island before the drag: " + ShelfTestRect());
                ShelfDragHere(true, int.TryParse(arg, out n) ? n : 1);
                ShelfTestAt("@600", x => ShelfService.Dry("shelf test island during the drag: " + ShelfTestRect()));
            });
            // --shelf-leave=@MS: the dragged files go away again (the island must end exactly as it was before)
            ShelfTestAt(TestArgs.Get("shelf-leave"), arg =>
            {
                ShelfDragHere(false, 0);
                ShelfTestAt("@600", x => ShelfService.Dry("shelf test island after the drag left: " + ShelfTestRect()));
            });
            ShelfTestAt(TestArgs.Get("shelf-drop"), arg =>
            {
                string[] p = arg.Split(';');
                int files, folders;
                if (!int.TryParse(p[0], out files)) files = 1;
                if (p.Length < 2 || !int.TryParse(p[1], out folders)) folders = 0;
                List<string> demo = _shelf.DemoDrop(files, folders);
                ShelfTake(demo);
            });
        }

        /// <summary>Test runs: where the window is and how big the capsule is, for the log.</summary>
        private string ShelfTestRect()
        {
            PxRect w = WindowPx;
            return "mode=" + _state.Mode + " window " + w.L + "," + w.T + " " + (w.R - w.L) + "x" + (w.B - w.T) + " capsule " + Math.Round(_host.ActualWidth, 2) + "x" + Math.Round(_host.ActualHeight, 2)
                + " scale " + Math.Round(_hostScale.ScaleX, 3) + " ring " + _shRing.Visibility + " peek " + _peeked;
        }

        private void ShelfTestAt(string value, Action<string> act)
        {
            if (value == null) return;
            int at = value.LastIndexOf('@'), ms;
            string arg = at >= 0 ? value.Substring(0, at) : value;
            if (at < 0 || !int.TryParse(value.Substring(at + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out ms)) ms = 3000;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(1, ms)) };
            t.Tick += (s, e) => { t.Stop(); act(arg); };
            t.Start();
        }
    }
}
