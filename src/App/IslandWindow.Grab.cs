using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Screenshots, the colour picker and text from the screen: the row of four buttons at the top of Tools >
    /// Clipboard, what each of them does, and the SCREENSHOTS section in Settings. The screen is read only when a
    /// button is pressed, never in a test run (its screen is a picture of its own) and never while a game is open.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private enum GrabKind { Area, Screen, Colour, Text }

        private static readonly string[] GrabNames = { "Area", "Screen", "Colour", "Text" };
        private static readonly string[] GrabGlyphs = { "", "", "", "" };
        private static readonly string[] GrabTips =
        {
            "Area: drag over a part of the screen, then mark it up",
            "Screen: a picture of this whole screen, then mark it up",
            "Colour: copy the colour of any spot on the screen",
            "Text: copy the text in an area of the screen",
        };
        private static readonly string[] GrabHints =
        {
            "Drag over an area  ·  Esc cancels",
            "",
            "Click a colour to copy it  ·  Esc cancels",
            "Drag over the text you want  ·  Esc cancels",
        };

        private Grid _grSwatchRow;
        private StackPanel _grSwatches;
        private TextBlock _grHex;
        private string _grSwatchSig;
        private DispatcherTimer _grHexBack;
        private bool _grBusy;               // a capture is under way (the dashboard folding away, the overlay open)

        /// <summary>The four buttons, and under them the last colours picked (Tools > Clipboard, above the search field).</summary>
        private FrameworkElement BuildGrabRow()
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var buttons = new UIElement[GrabNames.Length];
            for (int i = 0; i < GrabNames.Length; i++)
            {
                var kind = (GrabKind)i;
                string tip = GrabTips[i];
                Button b = IconText(GrabGlyphs[i], GrabNames[i], tip, (s, e) => GrabStart(kind));
                b.Padding = new Thickness(6, 6, 7, 6);
                b.FontSize = 12;
                System.Windows.Automation.AutomationProperties.SetName(b, GrabNames[i]);
                // while a game is open the buttons do nothing, and say why
                b.ToolTipOpening += (s, e) => { b.ToolTip = GrabBlocked() ?? tip; };
                buttons[i] = b;
            }
            sp.Children.Add(Columns(buttons));
            _grSwatchRow = new Grid { Margin = new Thickness(-6, 4, 0, 0), Visibility = Visibility.Collapsed };
            _grSwatchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _grSwatchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _grSwatches = new StackPanel { Orientation = Orientation.Horizontal };
            _grSwatchRow.Children.Add(_grSwatches);
            _grHex = Text("", 11.5, "Muted", FontWeights.Normal, null);
            _grHex.VerticalAlignment = VerticalAlignment.Center;
            _grHex.Margin = new Thickness(6, 0, 0, 1);
            Grid.SetColumn(_grHex, 1);
            _grSwatchRow.Children.Add(_grHex);
            sp.Children.Add(_grSwatchRow);
            if (TestArgs.Active) GrabSampleColours();
            GrabColoursChanged();
            return sp;
        }

        // ------------------------------------------------------------ one plain method per action (a shortcut can call them)

        public void CaptureArea() { GrabStart(GrabKind.Area); }
        public void CaptureScreen() { GrabStart(GrabKind.Screen); }
        public void PickColour() { GrabStart(GrabKind.Colour); }
        public void ReadScreenText() { GrabStart(GrabKind.Text); }

        /// <summary>Null when the screen may be read now; otherwise why not ("Not while a game is open").</summary>
        private string GrabBlocked()
        {
            bool game = _c.GameOpen || (TestArgs.Active && TestArgs.Get("grab-game") == "1");
            return GrabGate.Blocked(game, _c.Exclusive);
        }

        private async void GrabStart(GrabKind kind)
        {
            string why = GrabBlocked();
            if (why != null)
            {
                if (TestArgs.Active) GrabService.Log("grab blocked: " + why);
                return;
            }
            if (_grBusy) return;
            _grBusy = true;
            bool handedOn = false;
            try
            {
                // the dashboard folds away first: it is not in the picture
                Collapse();
                await Task.Delay(Reduced ? 150 : 520);
                if (GrabBlocked() != null) return; // a game came to the front meanwhile
                if (IsDashOpen) return;            // the owner opened the dashboard again: it would be in the picture
                GrabShot shot = GrabTake(kind == GrabKind.Screen);
                if (shot == null) return;
                if (kind == GrabKind.Screen) { GrabOpenEditor(shot); return; }
                var ov = new GrabOverlay(shot, kind == GrabKind.Colour, GrabGlyphs[(int)kind], GrabHints[(int)kind]);
                ov.Picked = box =>
                {
                    GrabShot part = shot.Crop(box);
                    if (TestArgs.Active) GrabService.Log("grab area " + box);
                    if (kind == GrabKind.Text) GrabRead(part); else GrabOpenEditor(part);
                };
                ov.ColourPicked = GrabColourPicked;
                handedOn = true;
                if (TestArgs.Active) GrabOverlayTest(ov, shot, kind);
                else GrabOverlayShow(ov, shot);
            }
            catch (Exception ex)
            {
                // nothing half-done stays behind (the overlay closes itself when it fails), and the buttons keep working
                handedOn = false;
                if (TestArgs.Active) GrabService.Log("grab failed: " + ex.Message);
            }
            finally { if (!handedOn) _grBusy = false; }
        }

        /// <summary>The picture to work on: the island's monitor (Screen) or all of them (the overlay).</summary>
        private GrabShot GrabTake(bool thisMonitor)
        {
            if (TestArgs.Active) return GrabService.Demo(); // a test run's screen is a picture of its own
            var mon = new GrabBox(_display.Bounds.L, _display.Bounds.T, _display.Bounds.W, _display.Bounds.H);
            GrabShot s = GrabService.ReadScreen(thisMonitor ? mon : GrabService.VirtualScreen(), _c.GameOpen, _c.Exclusive);
            if (s == null) return null;
            s.Monitor = mon;
            s.MonitorScale = _display.Scale;
            return s;
        }

        /// <summary>The overlay in a window over all monitors (the real app only).</summary>
        private void GrabOverlayShow(GrabOverlay ov, GrabShot shot)
        {
            var host = new GrabHost(shot.Bounds, shot.MonitorScale, true) { Content = ov.Root };
            // While it is open only: a game that comes in front closes it, even when it never got the keyboard.
            var guard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            bool closed = false;
            Action close = () =>
            {
                if (closed) return;
                closed = true;
                guard.Stop();
                _grBusy = false;
                try { host.Close(); } catch (Exception) { }
            };
            guard.Tick += (s, e) => { if (GrabBlocked() != null) ov.Cancel(); };
            Func<Native.POINT> at = () => { Native.POINT p; Native.GetCursorPos(out p); return p; };
            ov.Cancelled = close;
            Action<GrabBox> picked = ov.Picked;
            ov.Picked = box => { close(); picked(box); };
            Action<string> colour = ov.ColourPicked;
            ov.ColourPicked = hex => { close(); colour(hex); };
            ov.Root.MouseMove += (s, e) => { Native.POINT p = at(); ov.Move(p.X, p.Y); };
            ov.Root.MouseLeftButtonDown += (s, e) => { ov.Root.CaptureMouse(); Native.POINT p = at(); ov.Down(p.X, p.Y); };
            ov.Root.MouseLeftButtonUp += (s, e) => { ov.Root.ReleaseMouseCapture(); Native.POINT p = at(); ov.Up(p.X, p.Y); };
            ov.Root.MouseRightButtonUp += (s, e) => ov.Cancel();
            host.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; ov.Cancel(); } };
            host.Deactivated += (s, e) => ov.Cancel(); // another window came in front: never leave the screen covered
            host.Closed += (s, e) => { closed = true; guard.Stop(); _grBusy = false; };
            host.Loaded += (s, e) =>
            {
                double scale = VisualTreeHelper.GetDpi(host).DpiScaleX;
                ov.SetScale(1 / (scale > 0 ? scale : 1));
                Native.POINT p = at();
                ov.Move(p.X, p.Y);
            };
            try
            {
                host.Show();
                host.Activate();
                if (!closed) guard.Start();
            }
            catch (Exception) { close(); throw; }
        }

        /// <summary>
        /// A test run: the overlay is drawn into pictures, never shown. --grab-drag=X1;Y1;X2;Y2 is the drag (screen
        /// pixels), --grab-at=X;Y the colour picker's pointer, --grab-cancel=1 ends with Esc instead.
        /// </summary>
        private void GrabOverlayTest(GrabOverlay ov, GrabShot shot, GrabKind kind)
        {
            double scale = shot.MonitorScale;
            ov.SetScale(1 / scale);
            double w = shot.W / scale, h = shot.H / scale;
            bool cancel = TestArgs.Get("grab-cancel") == "1";
            ov.Cancelled = () => { _grBusy = false; GrabService.Log("grab cancelled"); };
            try
            {
                if (kind == GrabKind.Colour)
                {
                    int[] p = GrabInts(TestArgs.Get("grab-at"), 2) ?? new[] { shot.Bounds.X + 1342, shot.Bounds.Y + 218 };
                    ov.Move(p[0], p[1]);
                    GrabService.Picture(ov.Root, w, h, scale, "grab-colour", false);
                    if (cancel) ov.Cancel(); else ov.Down(p[0], p[1]);
                    return;
                }
                string name = kind == GrabKind.Text ? "grab-text" : "grab-area";
                int[] d = GrabInts(TestArgs.Get("grab-drag"), 4) ?? new[] { shot.Bounds.X + 200, shot.Bounds.Y + 215, shot.Bounds.X + 940, shot.Bounds.Y + 430 };
                ov.Move(d[0], d[1]);
                GrabService.Picture(ov.Root, w, h, scale, name + "-start", false);
                ov.Down(d[0], d[1]);
                ov.Move((d[0] + d[2]) / 2, (d[1] + d[3]) / 2);
                ov.Move(d[2], d[3]);
                GrabService.Picture(ov.Root, w, h, scale, name, false);
                if (cancel) ov.Cancel(); else ov.Up(d[2], d[3]);
            }
            finally { _grBusy = false; }
        }

        private static int[] GrabInts(string v, int n)
        {
            if (v == null) return null;
            string[] p = v.Split(';');
            if (p.Length != n) return null;
            var r = new int[n];
            for (int i = 0; i < n; i++) if (!int.TryParse(p[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out r[i])) return null;
            return r;
        }

        // ------------------------------------------------------------ the markup editor

        private void GrabOpenEditor(GrabShot pic)
        {
            if (pic == null) return;
            if (_c.Settings.GrabCopyAtOnce) GrabService.CopyPicture(_c, pic.Picture);
            PxRect work = _display.Work.IsEmpty ? _display.Bounds : _display.Work;
            double scale = TestArgs.Active ? pic.MonitorScale : _display.Scale;
            int monW = TestArgs.Active ? pic.Monitor.W : work.W, monH = TestArgs.Active ? pic.Monitor.H : work.H;
            var ed = new GrabEditor(pic, BrushHex("Sage"), monW, monH, scale);
            ed.Copy = () => { if (GrabService.CopyPicture(_c, ed.Compose())) ed.SayCopied(); };
            if (TestArgs.Active) { GrabEditorTest(ed, scale); return; }

            int pw = (int)Math.Round(ed.Width * scale), ph = (int)Math.Round(ed.Height * scale);
            int x = work.L + Math.Max(0, (work.W - pw) / 2), y = work.T + Math.Max(0, (work.H - ph) / 2);
            var host = new GrabHost(new GrabBox(x, y, pw, ph), scale, false) { Content = ed.Root };
            ed.Close = () => { try { host.Close(); } catch (Exception) { } };
            ed.Save = () => GrabSaveFrom(ed);
            host.PreviewKeyDown += (s, e) =>
            {
                if (ed.OnKey(e.Key, (Keyboard.Modifiers & ModifierKeys.Control) != 0)) e.Handled = true;
            };
            ed.DragBar.MouseLeftButtonDown += (s, e) => { if (e.OriginalSource == ed.DragBar) { try { host.DragMove(); } catch (Exception) { } } };
            try
            {
                host.Show();
                host.Activate();
            }
            catch (Exception) { ed.Close(); throw; }
        }

        /// <summary>Save: the file, then the editor closes. When the file cannot be written the editor stays open, so the picture is not lost.</summary>
        private void GrabSaveFrom(GrabEditor ed)
        {
            string path = GrabService.Save(_c, ed.Compose());
            if (path != null) ed.Close();
            GrabSaved(path);
        }

        /// <summary>
        /// A test run: the editor is drawn into a picture, never shown. --grab-marks=pen+highlighter+arrow+box(+undo)
        /// draws marks, --grab-then=copy+save (or close) uses its buttons afterwards.
        /// </summary>
        private void GrabEditorTest(GrabEditor ed, double scale)
        {
            ed.Close = () => GrabService.Log("grab editor closed");
            ed.Save = () => GrabSaveFrom(ed);
            string marks = TestArgs.Get("grab-marks");
            if (marks != null) GrabService.Log("grab marks: " + ed.Sample(marks));
            GrabService.Log("grab editor " + ed.Shot.W + "x" + ed.Shot.H + " shown at " + Math.Round(ed.Fit * 100) + " %, window " + ed.Width + "x" + ed.Height);
            GrabService.Picture(ed.Root, ed.Width, ed.Height, scale, "grab-editor", true);
            string then = TestArgs.Get("grab-then");
            if (then == null) return;
            foreach (string step in then.Split('+'))
            {
                string s = step.Trim().ToLowerInvariant();
                if (s == "copy") { ed.Copy(); GrabService.Picture(ed.Root, ed.Width, ed.Height, scale, "grab-editor-copied", true); }
                else if (s == "save") { ed.Save(); break; }
                else if (s == "close" || s == "esc") { ed.OnKey(Key.Escape, false); break; }
            }
        }

        private void GrabSaved(string path)
        {
            if (path == null)
            {
                _c.Notify(new IslandNote { Glyph = "", Attention = true, Title = "Could not save", Line = "The Screenshots folder cannot be written", Seconds = 6, Key = "grab:saved" });
                return;
            }
            _c.Notify(new IslandNote
            {
                Glyph = "", Title = "Saved", Line = Path.GetFileName(path), Seconds = 8, Key = "grab:saved",
                Action1 = "Show in folder", Answer = w => { if (w == 1) GrabService.ShowInFolder(path); },
            });
        }

        // ------------------------------------------------------------ text from the screen

        private async void GrabRead(GrabShot area)
        {
            if (area == null) return;
            GrabReading r;
            string fake = TestArgs.Active ? TestArgs.Get("grab-ocr") : null;
            if (fake == "nolang") r = new GrabReading { Result = GrabReadResult.NoLanguage };
            else if (fake == "none") r = new GrabReading { Result = GrabReadResult.Read };
            else
            {
                try
                {
                    double f = GrabText.ReadScale(area.W, area.H, GrabOcr.MaxSide);
                    int w = Math.Max(1, (int)Math.Round(area.W * f)), h = Math.Max(1, (int)Math.Round(area.H * f));
                    byte[] px;
                    if (w == area.W && h == area.H) px = area.Pixels;
                    else
                    {
                        var dv = new DrawingVisual();
                        RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
                        using (DrawingContext dc = dv.RenderOpen()) dc.DrawImage(area.Picture, new Rect(0, 0, w, h));
                        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                        rtb.Render(dv);
                        px = new byte[w * h * 4];
                        rtb.CopyPixels(px, w * 4, 0);
                    }
                    r = await GrabOcr.ReadAsync(px, w, h);
                }
                catch (Exception) { r = new GrabReading { Result = GrabReadResult.Failed }; }
            }
            string text = r.Result == GrabReadResult.Read ? r.Text : "";
            bool copied = text.Length > 0 && GrabService.CopyText(_c, text);
            if (TestArgs.Active) GrabService.Log("grab text: " + r.Result + ", " + r.Lines.Count + " lines, " + text.Length + " letters: " + text.Replace("\r\n", " | "));
            string title, line;
            GrabText.Card(r.Result, text, out title, out line);
            if (text.Length > 0 && !copied) { title = "Could not copy the text"; line = "Another program is using the clipboard"; }
            _c.Notify(new IslandNote { Glyph = GrabGlyphs[(int)GrabKind.Text], Attention = !copied, Title = title, Line = line, Seconds = copied ? 5 : 8, Key = "grab:text" });
        }

        // ------------------------------------------------------------ colours

        private void GrabColourPicked(string hex)
        {
            GrabService.Swatches.Add(hex);
            bool copied = GrabService.CopyText(_c, hex);
            if (TestArgs.Active) GrabService.Log("grab colour " + hex);
            if (_c.Manager != null) foreach (IslandWindow w in _c.Manager.Windows) w.GrabColoursChanged();
            _c.Notify(new IslandNote { Glyph = GrabGlyphs[(int)GrabKind.Colour], Attention = !copied, Title = copied ? "Colour copied" : "Could not copy the colour", Line = hex, Seconds = 4, Key = "grab:colour" });
        }

        /// <summary>The last colours picked changed (on this island or another one): the small swatches follow.</summary>
        public void GrabColoursChanged()
        {
            if (_grSwatches == null) return;
            string sig = string.Join(" ", GrabService.Swatches.Items);
            if (sig == _grSwatchSig) return;
            _grSwatchSig = sig;
            _grSwatches.Children.Clear();
            foreach (string hex in GrabService.Swatches.Items)
            {
                string h = hex;
                byte r, g, b;
                GrabColour.TryParse(h, out r, out g, out b);
                var fill = new SolidColorBrush(Color.FromRgb(r, g, b));
                fill.Freeze();
                var dot = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Background = fill };
                dot.SetResourceReference(Border.BorderBrushProperty, "Hairline");
                Button sw = Btn("Bare", dot, h + ": click to copy it again", (s, e) => GrabSwatchClicked(h));
                System.Windows.Automation.AutomationProperties.SetName(sw, "Copy colour " + h);
                _grSwatches.Children.Add(sw);
            }
            _grSwatchRow.Visibility = GrabService.Swatches.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            GrabHexLine(null);
        }

        private void GrabSwatchClicked(string hex)
        {
            if (GrabService.CopyText(_c, hex)) GrabHexLine(hex);
        }

        /// <summary>Beside the swatches: the newest colour's code, or "#XXXXXX copied" for a moment after a click.</summary>
        private void GrabHexLine(string copied)
        {
            if (_grHex == null) return;
            if (_grHexBack != null) _grHexBack.Stop();
            if (copied == null)
            {
                _grHex.Text = GrabService.Swatches.Count > 0 ? GrabService.Swatches.Items[0] : "";
                _grHex.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                return;
            }
            _grHex.Text = copied + " copied";
            _grHex.SetResourceReference(TextBlock.ForegroundProperty, "Sage");
            if (_grHexBack == null)
            {
                _grHexBack = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
                _grHexBack.Tick += (s, e) => GrabHexLine(null);
            }
            if (!TestArgs.Active) _grHexBack.Start(); // a picture run keeps the word, so it can be seen
        }

        /// <summary>--grab-colours=N: N sample colours in the row (test runs only).</summary>
        private static void GrabSampleColours()
        {
            int n;
            if (GrabService.Swatches.Count > 0 || !int.TryParse(TestArgs.Get("grab-colours"), out n)) return;
            string[] sample = { "#F2F2F2", "#2E4057", "#669BBC", "#A8C686", "#F3A712", "#E4572E", "#7C5CBF", "#1D2329" };
            for (int i = Math.Min(n, sample.Length) - 1; i >= 0; i--) GrabService.Swatches.Add(sample[i]);
        }

        // ------------------------------------------------------------ settings

        /// <summary>SCREENSHOTS: copy every screenshot at once (off), and the folder they are saved in.</summary>
        private void AddGrabSettings(StackPanel sp)
        {
            AppSettings st = _c.Settings;
            Section(sp, "SCREENSHOTS");
            sp.Children.Add(Row("Copy every screenshot right away", "It goes to the clipboard as soon as it is taken", Switch(st.GrabCopyAtOnce, v => st.GrabCopyAtOnce = v)));
            Button open = Small(IconText("", "Open", "Open the Screenshots folder", (s, e) => GrabService.OpenFolder(_c)));
            sp.Children.Add(Row("Saved in", "Pictures > Screenshots", open));
        }
    }
}
