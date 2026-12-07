using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Tools > Clipboard: the last things you copied and the ones you pinned. A click pastes into the window you were
    /// using (or only copies where a paste would be wrong), a search narrows the list, a row can show a QR code.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private StackPanel _clStack;
        private ScrollViewer _clScroll;
        private TextBlock _clInfo;
        private Button _clClear;
        private string _clSig = "\n";
        private TextBox _clSearch;
        private Border _clSearchField;
        private List<ClipRow> _clRows = new List<ClipRow>();
        private readonly List<FrameworkElement> _clRowViews = new List<FrameworkElement>();
        private int _clHi = -1;             // the row the arrow keys highlight (-1 = none)
        private bool _clHiFresh = true;     // the search changed: the highlight starts again
        private string _clQr;               // the text whose QR code is open
        private bool _clQrNew;              // it just opened: scroll it into view
        private string _clFlash, _clFlashWord;
        private DateTime _clFlashUntil;
        private int _clChanges;
        private long _clBefore;             // the window that had the keyboard before one of our text boxes took it
        private DispatcherTimer _clWait;
        private bool _clTestDone;

        private Grid BuildClipboardView()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // the capture buttons (IslandWindow.Grab.cs)
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var cb = new CheckBox { IsChecked = _c.Settings.ClipboardHistory };
            cb.SetResourceReference(StyleProperty, "Switch");
            cb.Click += (s, e) =>
            {
                _c.Settings.ClipboardHistory = cb.IsChecked == true;
                _c.SaveSettings();
                _clSig = "\n";
                RefreshClipboard();
            };
            System.Windows.Automation.AutomationProperties.SetName(cb, "Remember copied text");
            Grid head = Row("Remember copied text", "In memory only. Gone when Forest Focus closes.", cb);
            head.Margin = new Thickness(0, 2, 0, 8);
            g.Children.Add(head);
            FrameworkElement grab = BuildGrabRow();
            Grid.SetRow(grab, 1);
            g.Children.Add(grab);

            _clSearchField = Field(out _clSearch, "Search copied text", "Search copied text");
            _clSearchField.Margin = new Thickness(0, 0, 0, 6);
            _clSearch.Padding = new Thickness(0, 5, 22, 5);
            TextBlock lens = Glyph("", 12, "Muted");
            lens.HorizontalAlignment = HorizontalAlignment.Right;
            lens.IsHitTestVisible = false;
            ((Grid)_clSearchField.Child).Children.Add(lens);
            _clSearch.TextChanged += (s, e) => { _clHiFresh = true; RefreshClipboard(); };
            _clSearch.PreviewKeyDown += (s, e) => { if (ClipKey(e.Key)) e.Handled = true; };
            Grid.SetRow(_clSearchField, 2);
            g.Children.Add(_clSearchField);

            var body = new Grid();
            Grid.SetRow(body, 3);
            // the scroll area reaches 10 px further left than the text, so a row's hover and highlight are not cut there
            var list = new StackPanel { Margin = new Thickness(10, 0, 10, 14) };
            _clStack = new StackPanel();
            list.Children.Add(_clStack);
            _clClear = Small(IconText("", "Forget all", "Empty this list (pins stay, the clipboard itself is not touched)", (s, e) => _c.Clip.Clear()));
            _clClear.Margin = new Thickness(0, 8, 0, 0);
            list.Children.Add(_clClear);
            list.Children.Add(BuildShelfSection());
            _clScroll = Scroller(list);
            _clScroll.Margin = new Thickness(-10, 0, -8, 0);
            body.Children.Add(_clScroll);
            _clInfo = Note("", 12.5, "Muted");
            _clInfo.TextAlignment = TextAlignment.Center;
            _clInfo.VerticalAlignment = VerticalAlignment.Center;
            _clInfo.Margin = new Thickness(18, 0, 18, 30);
            body.Children.Add(_clInfo);
            g.Children.Add(body);
            TextMenu(_clSearch, g);
            // the window that has the keyboard right before a click in the island (it gets it back for a paste)
            if (_host != null) _host.PreviewMouseLeftButtonDown += (s, e) => NoteKeyboardOwner();
            return g;
        }

        public void ClipboardChanged()
        {
            _clChanges++;
            if (Showing(TabTools) && _c.Settings.ToolsView == "Clipboard") RefreshClipboard();
        }

        private static string Ago(DateTime utc)
        {
            double s = (DateTime.UtcNow - utc).TotalSeconds;
            if (s < 50) return "just now";
            if (s < 3600) return Math.Max(1, (int)Math.Round(s / 60)) + " min ago";
            return Math.Max(1, (int)Math.Round(s / 3600)) + " h ago";
        }

        private void RefreshClipboard()
        {
            ClipboardHistory clip = _c.Clip;
            bool on = _c.Settings.ClipboardHistory;
            string query = _clSearch.Text;
            var copied = new List<ClipRow>();
            foreach (ClipEntry e in clip.Items) copied.Add(new ClipRow { Text = e.Text, AtUtc = e.AtUtc });
            List<ClipRow> rows = ClipRows.Build(clip.Pins.Items, copied, query);
            bool any = clip.Pins.Count > 0 || clip.Items.Count > 0;
            string info = !on && clip.Pins.Count == 0 ? "Clipboard history is off."
                : (!any ? (_c.Settings.ClickPastes ? "Copy some text anywhere and it shows up here, ready to paste again." : "Copy some text anywhere and it shows up here, ready to be copied again.")
                : (rows.Count == 0 ? "Nothing here matches your search." : null));
            _clInfo.Text = info ?? "";
            _clInfo.Visibility = info != null ? Visibility.Visible : Visibility.Collapsed;
            _clScroll.Visibility = info == null ? Visibility.Visible : Visibility.Collapsed;
            _clSearchField.Visibility = any || query.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_clHiFresh) { _clHi = ClipRows.Start(query, rows.Count); _clHiFresh = false; }
            if (_clHi >= rows.Count) _clHi = rows.Count - 1;
            bool flash = _clFlash != null && DateTime.UtcNow < _clFlashUntil;
            // the list is rebuilt when its content changes, and once a minute so "3 min ago" stays true
            string sig = on + "|" + _clChanges + "|" + clip.Items.Count + "|" + clip.Pins.Count + "|" + (clip.Items.Count > 0 ? clip.Items[0].AtUtc.Ticks : 0) + "|" + DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute
                + "|" + query + "|" + _clHi + "|" + _clQr + "|" + (flash ? _clFlash + _clFlashWord : "") + "|" + _c.Settings.Theme + _c.Settings.Accent;
            if (sig != _clSig)
            {
                _clSig = sig;
                _clRows = rows;
                _clStack.Children.Clear();
                _clRowViews.Clear();
                bool anyPinned = rows.Exists(r => r.Pinned);
                bool pinsSaid = false, recentSaid = false;
                for (int i = 0; i < rows.Count; i++)
                {
                    ClipRow r = rows[i];
                    if (anyPinned && r.Pinned && !pinsSaid) { pinsSaid = true; _clStack.Children.Add(ClipCaption("PINNED", true)); }
                    if (anyPinned && !r.Pinned && !recentSaid) { recentSaid = true; _clStack.Children.Add(ClipCaption("RECENT", !pinsSaid)); }
                    FrameworkElement v = ClipRowView(r, i, flash);
                    _clRowViews.Add(v);
                    if (_clQr != r.Text) { _clStack.Children.Add(v); continue; }
                    // the row and its code stay together: a code that just opened is scrolled into view with its row
                    var pair = new StackPanel();
                    pair.Children.Add(v);
                    pair.Children.Add(QrView(r.Text));
                    _clStack.Children.Add(pair);
                    if (_clQrNew) Dispatcher.BeginInvoke(new Action(() => pair.BringIntoView()), DispatcherPriority.Loaded);
                    _clQrNew = false;
                }
                _clClear.Visibility = clip.Items.Count > 0 && query.Length == 0 && rows.Exists(r => !r.Pinned) ? Visibility.Visible : Visibility.Collapsed;
                if (_clHi >= 0 && _clHi < _clRowViews.Count)
                {
                    FrameworkElement hi = _clRowViews[_clHi];
                    Dispatcher.BeginInvoke(new Action(() => hi.BringIntoView()), DispatcherPriority.Loaded);
                }
            }
            RefreshShelf();
            if (!_clTestDone && TestArgs.Active) ClipTestSteps();
        }

        private static TextBlock ClipCaption(string text, bool first)
        {
            TextBlock t = Caption(text);
            t.Margin = new Thickness(0, first ? 2 : 12, 0, 4);
            return t;
        }

        /// <summary>One row: the text, when it was copied (or a pin), and its three small buttons on hover.</summary>
        private FrameworkElement ClipRowView(ClipRow r, int index, bool flash)
        {
            string full = r.Text;
            string preview = Regex.Replace(full.Length > 400 ? full.Substring(0, 400) : full, @"\s+", " ").Trim();
            bool highlighted = index == _clHi;
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock text = Text(preview, 12.5, "Cream", FontWeights.Normal, null);
            text.TextWrapping = TextWrapping.Wrap;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            text.MaxHeight = 35;
            text.Loaded += (s, a) => ClampTwoLines(text);
            row.Children.Add(text);
            FrameworkElement when;
            if (flash && _clFlash == full)
            {
                TextBlock said = Text(_clFlashWord, 10.5, "Sage", FontWeights.SemiBold, null);
                said.Margin = new Thickness(10, 1, 0, 0);
                when = said;
            }
            else if (r.Pinned)
            {
                TextBlock pin = Glyph("", 10.5, "Muted");
                pin.Margin = new Thickness(10, 3, 1, 0);
                pin.ToolTip = "Pinned";
                when = pin;
            }
            else
            {
                TextBlock ago = Text(Ago(r.AtUtc), 10.5, "Muted", FontWeights.Normal, null);
                ago.Margin = new Thickness(10, 1, 0, 0);
                when = ago;
            }
            when.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(when, 1);
            row.Children.Add(when);

            // the row's own buttons: shown while the pointer is on the row or the arrow keys are on it
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            actions.Children.Add(ClipAction("", "Only copy", () => ClipUse(full, true, false)));
            if (Qr.Fits(full)) actions.Children.Add(ClipAction("", _clQr == full ? "Hide the QR code" : "Show as QR code", () => { _clQr = _clQr == full ? null : full; _clQrNew = _clQr != null; RefreshClipboard(); }));
            actions.Children.Add(ClipAction(r.Pinned ? "" : "", r.Pinned ? "Unpin" : "Pin to keep it", () =>
            {
                if (r.Pinned) _c.Clip.Unpin(full);
                else
                {
                    PinResult pr = _c.Clip.Pin(full);
                    if (pr == PinResult.Full) ClipFlash(full, "30 pins is the most");
                    else if (pr == PinResult.TooLong) ClipFlash(full, "Too long to pin");
                }
            }));
            // drawn over the time, but takes no height of its own (the bottom margin gives it back): a row of one line
            // stays exactly as tall as it always was
            var strip = new Border { Child = actions, CornerRadius = new CornerRadius(10), Padding = new Thickness(6, 0, 0, 0), Margin = new Thickness(0, -6, -6, -22),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            strip.SetResourceReference(Border.BackgroundProperty, "Surface");
            Grid.SetColumnSpan(strip, 2);
            row.Children.Add(strip);

            string tip = _c.Settings.ClickPastes ? "Click to paste · Shift+click to only copy" : "Click to copy";
            if (!r.Pinned) tip += " · right-click to forget";
            Button b = Btn("RowButton", row, tip, (s, a) => ClipUse(full, false, false));
            System.Windows.Automation.AutomationProperties.SetName(b, preview.Length > 60 ? preview.Substring(0, 60) : preview);
            if (!r.Pinned)
                b.MouseRightButtonUp += (s, a) =>
                {
                    a.Handled = true;
                    ClipEntry e = _c.Clip.Items.Find(x => x.Text == full);
                    if (e != null) _c.Clip.Remove(e);
                };
            var wrap = new Border { Child = b, CornerRadius = new CornerRadius(12), Margin = new Thickness(-10, 0, 0, 2) };
            if (highlighted) wrap.SetResourceReference(Border.BackgroundProperty, "Surface");
            // while the row says "Pasted" or "Copied", the arrow keys' highlight does not cover the word with the buttons
            bool showKeys = highlighted && !(flash && _clFlash == full);
            ShowStrip(strip, showKeys, false);
            b.MouseEnter += (s, a) => ShowStrip(strip, true, true);
            b.MouseLeave += (s, a) => ShowStrip(strip, showKeys, true);
            return wrap;
        }

        /// <summary>
        /// A text that needs more than two lines gets a fixed line height: only then does it end in "…" on its second
        /// line (left to itself the box gives up after the first line and leaves the second one empty).
        /// </summary>
        private static void ClampTwoLines(TextBlock t)
        {
            if (t.ActualWidth <= 0 || t.LineStackingStrategy == LineStackingStrategy.BlockLineHeight) return;
            var ft = new FormattedText(t.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch),
                t.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(t).PixelsPerDip) { MaxTextWidth = t.ActualWidth };
            if (ft.Height <= t.FontSize * t.FontFamily.LineSpacing * 2.5) return;
            t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            t.LineHeight = 17;
        }

        private static Button ClipAction(string glyph, string tip, Action click)
        {
            Button b = Btn("Bare", glyph, tip, (s, e) => { e.Handled = true; click(); });
            b.FontSize = 12.5;
            return b;
        }

        private void ShowStrip(Border strip, bool show, bool animate)
        {
            strip.IsHitTestVisible = show;
            double to = show ? 1 : 0;
            if (!animate || Reduced) { strip.BeginAnimation(OpacityProperty, null); strip.Opacity = to; return; }
            strip.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(150)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        }

        /// <summary>The row says what happened ("Copied", "Pasted") for a moment.</summary>
        private void ClipFlash(string text, string word)
        {
            _clFlash = text;
            _clFlashWord = word;
            _clFlashUntil = DateTime.UtcNow.AddSeconds(1.6);
            RefreshClipboard();
        }

        /// <summary>
        /// A click (or Enter) on a copied text: paste it into the window you were using, or only copy it where a paste
        /// would be wrong. Everything real goes through _c.ClipHands, which in a test run only writes a line.
        /// </summary>
        private void ClipUse(string text, bool onlyCopy, bool fromKeys)
        {
            if (string.IsNullOrEmpty(text) || _c.ClipHands == null) return;
            bool oursHasKeys = fromKeys || _clSearch.IsKeyboardFocused;
            PasteFacts f;
            if (TestArgs.Active) f = ClipPaste.Sample(TestArgs.Get("clip-front"), onlyCopy, _c.Settings.ClickPastes, oursHasKeys);
            else
            {
                long front = ClipWin.Front();
                f = new PasteFacts
                {
                    CopyAsked = onlyCopy || (!fromKeys && ClipWin.ShiftDown()), // Shift+click only copies
                    SettingOn = _c.Settings.ClickPastes, GameOpen = _c.GameOpen, Exclusive = _c.Exclusive || _c.Busy || ClipWin.FrontFull(), KeyHeld = ClipWin.KeyHeld(),
                    Front = front, FrontIsOurs = ClipWin.Ours(front), Before = _clBefore, BeforeThere = ClipWin.Usable(_clBefore),
                };
                // the rights of the window's program are read only when everything else allows a paste (never a game's)
                PastePlan first = ClipPaste.Decide(f);
                if (first.Step != PasteStep.CopyOnly) f.TargetAdmin = ClipWin.AdminState(first.Target);
            }
            PastePlan plan = ClipPaste.Decide(f);
            PasteStep step = _c.ClipHands.Start(plan, text);
            if (step != PasteStep.GiveBackThenPaste) { ClipFlash(text, step == PasteStep.Paste ? "Pasted" : "Copied"); return; }
            // the keyboard went back to the window that had it: paste only once that window is really in front again
            if (_clWait != null) _clWait.Stop();
            int ticks = 0;
            var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
            _clWait = wait;
            wait.Tick += (s, e) =>
            {
                ticks++;
                bool right = ClipPaste.StillRight(plan, ClipWin.Front(), _c.GameOpen, _c.Exclusive || _c.Busy || ClipWin.FrontFull(), ClipWin.KeyHeld());
                if (right && ticks >= 2) { wait.Stop(); ClipFlash(text, _c.ClipHands.Finish(plan) ? "Pasted" : "Copied"); }
                else if (ticks >= 8) { wait.Stop(); ClipFlash(text, "Copied"); }
            };
            wait.Start();
        }

        /// <summary>Down / Up move the highlight, Enter pastes it, Esc empties the search. True = the key was used.</summary>
        private bool ClipKey(Key key)
        {
            if (key == Key.Escape && _tmPanel != null) { CloseTextMenu(); return true; } // Esc closes the right-click panel first
            if (key == Key.Down || key == Key.Up)
            {
                _clHi = ClipRows.Move(_clHi, _clRows.Count, key == Key.Down ? 1 : -1);
                RefreshClipboard();
                return true;
            }
            if (key == Key.Enter)
            {
                if (_clHi >= 0 && _clHi < _clRows.Count) ClipUse(_clRows[_clHi].Text, false, true);
                return true;
            }
            if (key == Key.Escape && _clSearch.Text.Length > 0) { _clSearch.Text = ""; return true; }
            return false;
        }

        private void NoteKeyboardOwner()
        {
            if (TestArgs.Active) return; // a test run never looks at the owner's windows
            long front = ClipWin.Front();
            if (front != 0 && !ClipWin.Ours(front)) _clBefore = front;
        }

        /// <summary>The QR code of a text, drawn dark on a light square with a quiet zone of four modules.</summary>
        private FrameworkElement QrView(string text)
        {
            bool[,] m = Qr.Make(text);
            var holder = new StackPanel { Margin = new Thickness(0, 2, 0, 8), HorizontalAlignment = HorizontalAlignment.Center };
            if (m == null) return holder;
            string light, dark;
            QrInk.Pick(BrushHex("Cream"), BrushHex("OnAccent"), out light, out dark);
            int n = m.GetLength(0), px = QrInk.ModulePx(n), side = (n + 2 * QrInk.QuietZone) * px;
            var modules = new StreamGeometry();
            using (StreamGeometryContext ctx = modules.Open())
            {
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        if (!m[y, x]) continue;
                        double l = (x + QrInk.QuietZone) * px, t = (y + QrInk.QuietZone) * px;
                        ctx.BeginFigure(new Point(l, t), true, true);
                        ctx.PolyLineTo(new[] { new Point(l + px, t), new Point(l + px, t + px), new Point(l, t + px) }, false, false);
                    }
            }
            modules.Freeze();
            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(Frozen(light), null, new RectangleGeometry(new Rect(0, 0, side, side))));
            group.Children.Add(new GeometryDrawing(Frozen(dark), null, modules));
            group.Freeze();
            var img = new Image { Source = new DrawingImage(group), Width = side, Height = side, Stretch = Stretch.None, SnapsToDevicePixels = true };
            RenderOptions.SetEdgeMode(img, EdgeMode.Aliased);
            System.Windows.Automation.AutomationProperties.SetName(img, "QR code of this text");
            // a little light beyond the quiet zone, so the round corners never cut into it
            var square = new Border { Child = img, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Center };
            square.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            square.Background = Frozen(light);
            holder.Children.Add(square);
            TextBlock hint = Text("Point your phone's camera at it", 11, "Muted", FontWeights.Normal, null);
            hint.HorizontalAlignment = HorizontalAlignment.Center;
            hint.Margin = new Thickness(0, 6, 0, 0);
            holder.Children.Add(hint);
            return holder;
        }

        private string BrushHex(string key)
        {
            var b = TryFindResource(key) as SolidColorBrush;
            Color c = b != null ? b.Color : Colors.Black;
            return "#" + c.R.ToString("X2", CultureInfo.InvariantCulture) + c.G.ToString("X2", CultureInfo.InvariantCulture) + c.B.ToString("X2", CultureInfo.InvariantCulture);
        }

        private static SolidColorBrush Frozen(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        /// <summary>
        /// Test runs only: --clip-keys=Down+Down+Enter presses keys in the search field, --clip-qr=N opens the QR code
        /// of row N, --text-menu=Search opens the right-click panel of the search field (before the keys).
        /// </summary>
        private void ClipTestSteps()
        {
            if (_clStack.ActualWidth <= 0) return; // wait until the view is laid out
            _clTestDone = true;
            if (TestArgs.Get("text-menu") == "Search") OpenTextMenu(_clSearch, new Point(150, 70));
            string keys = TestArgs.Get("clip-keys");
            if (keys != null)
                foreach (string k in keys.Split(new[] { '+', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    Key key;
                    if (Enum.TryParse(k.Trim(), true, out key)) ClipKey(key);
                }
            int n;
            if (int.TryParse(TestArgs.Get("clip-qr"), out n) && n >= 0 && n < _clRows.Count) { _clQr = _clRows[n].Text; _clQrNew = true; RefreshClipboard(); }
        }
    }
}
