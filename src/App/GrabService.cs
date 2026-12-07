using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>A frozen copy of (a part of) the screen, in physical pixels.</summary>
    internal sealed class GrabShot
    {
        public BitmapSource Picture;    // frozen, 32-bit BGRA, opaque
        public byte[] Pixels;           // the same pixels, rows of W * 4 bytes (the colour picker reads them)
        public GrabBox Bounds;          // where it lies on the virtual screen
        public GrabBox Monitor;         // the monitor the island is on (the overlay's hint and the editor go there)
        public double MonitorScale = 1; // that monitor's scale (1.25 at 125 %)

        public int W { get { return Bounds.W; } }
        public int H { get { return Bounds.H; } }

        public static GrabShot From(byte[] bgra, GrabBox bounds)
        {
            BitmapSource bmp = BitmapSource.Create(bounds.W, bounds.H, 96, 96, PixelFormats.Bgra32, null, bgra, bounds.W * 4);
            bmp.Freeze();
            return new GrabShot { Picture = bmp, Pixels = bgra, Bounds = bounds, Monitor = bounds };
        }

        /// <summary>The part of the shot inside <paramref name="area"/> (screen pixels), as a shot of its own.</summary>
        public GrabShot Crop(GrabBox area)
        {
            GrabBox a = GrabRect.Clip(area, Bounds);
            if (a.IsEmpty) return null;
            var px = new byte[a.W * a.H * 4];
            for (int y = 0; y < a.H; y++)
                Buffer.BlockCopy(Pixels, ((a.Y - Bounds.Y + y) * W + (a.X - Bounds.X)) * 4, px, y * a.W * 4, a.W * 4);
            GrabShot s = From(px, a);
            s.Monitor = Monitor;
            s.MonitorScale = MonitorScale;
            return s;
        }

        /// <summary>"#RRGGBB" of one screen pixel (null outside the shot).</summary>
        public string HexAt(int x, int y)
        {
            int i = ((y - Bounds.Y) * W + (x - Bounds.X)) * 4;
            if (!Bounds.Contains(x, y) || i < 0 || i + 3 >= Pixels.Length) return null;
            return GrabColour.Hex(Pixels[i + 2], Pixels[i + 1], Pixels[i]);
        }
    }

    /// <summary>
    /// Screenshots, the colour picker and text from the screen: everything here that touches something real (the
    /// screen, the clipboard, a folder, Explorer) checks first whether this is a test run. A test run's "screen" is a
    /// picture of its own, and what it would have done is logged ("grab dry ...", into snapshots.txt).
    /// </summary>
    internal static class GrabService
    {
        /// <summary>What the grab part did or would have done in a test run, for snapshots.txt.</summary>
        public static readonly List<string> DryLog = new List<string>();

        /// <summary>The last colours picked (newest first). In memory only, like the list of copied texts.</summary>
        public static readonly GrabSwatches Swatches = new GrabSwatches();

        public static void Log(string line)
        {
            lock (DryLog) { if (DryLog.Count < 300) DryLog.Add(line); }
        }

        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

        /// <summary>All monitors together, in physical pixels (the app is per-monitor DPI aware).</summary>
        public static GrabBox VirtualScreen()
        {
            return new GrabBox(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
        }

        // ------------------------------------------------------------ reading the screen

        /// <summary>
        /// The one place that reads the real screen: a plain desktop copy of <paramref name="area"/>, only when the
        /// owner pressed a button. Asked twice: the caller's gate, and here again for every way in. Never in a test
        /// run (null; the test run's picture comes from <see cref="Demo"/>), never while a game is open.
        /// </summary>
        public static GrabShot ReadScreen(GrabBox area, bool gameOpen, bool exclusive)
        {
            if (TestArgs.Active || !GrabGate.MayReadScreen(TestArgs.Active, gameOpen, exclusive)) return null;
            if (area.IsEmpty || area.W > 32768 || area.H > 32768) return null;
            try
            {
                using (var bmp = new System.Drawing.Bitmap(area.W, area.H, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                {
                    using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
                        g.CopyFromScreen(area.X, area.Y, 0, 0, new System.Drawing.Size(area.W, area.H), System.Drawing.CopyPixelOperation.SourceCopy);
                    var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, area.W, area.H), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                    var px = new byte[area.W * area.H * 4];
                    try
                    {
                        for (int y = 0; y < area.H; y++) Marshal.Copy(data.Scan0 + y * data.Stride, px, y * area.W * 4, area.W * 4);
                    }
                    finally { bmp.UnlockBits(data); }
                    for (int i = 3; i < px.Length; i += 4) px[i] = 255;
                    return GrabShot.From(px, area);
                }
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// A test run's screen: --grab-demo=PATH (a picture file) or a scene drawn here (a desktop with a window of
        /// text and a few colours), --grab-origin=X;Y moves it (a monitor left of the main one), --grab-scale=1.25
        /// is the monitor's setting. The real screen is never read in a test run.
        /// </summary>
        public static GrabShot Demo()
        {
            int ox = 0, oy = 0;
            string o = TestArgs.Get("grab-origin");
            if (o != null)
            {
                string[] p = o.Split(';');
                if (p.Length == 2) { int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out ox); int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out oy); }
            }
            BitmapSource pic = null;
            string path = TestArgs.Get("grab-demo");
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                try
                {
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.UriSource = new Uri(Path.GetFullPath(path));
                    bi.EndInit();
                    pic = new FormatConvertedBitmap(bi, PixelFormats.Bgra32, null, 0);
                }
                catch (Exception) { pic = null; }
            }
            if (pic == null) pic = DemoScene(1600, 900);
            int w = pic.PixelWidth, h = pic.PixelHeight;
            var px = new byte[w * h * 4];
            pic.CopyPixels(px, w * 4, 0);
            for (int i = 3; i < px.Length; i += 4) px[i] = 255;
            GrabShot s = GrabShot.From(px, new GrabBox(ox, oy, w, h));
            s.MonitorScale = DemoScale();
            Log("grab dry capture: test picture " + w + "x" + h + " at " + ox + "," + oy + " (a test run never reads the screen)");
            return s;
        }

        public static double DemoScale()
        {
            double s;
            string v = TestArgs.Get("grab-scale");
            return v != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out s) && s >= 1 && s <= 3 ? s : 1;
        }

        /// <summary>The drawn test scene: a desktop, a window with three lines of text, six colour tiles and a photo.</summary>
        private static BitmapSource DemoScene(int w, int h)
        {
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(Theme.C("#22374A"), Theme.C("#4C6A86"), 70), null, new Rect(0, 0, w, h));
                dc.DrawEllipse(new SolidColorBrush(Theme.C("#33FFFFFF")), null, new Point(1320, 760), 260, 260);
                dc.DrawEllipse(new SolidColorBrush(Theme.C("#22FFFFFF")), null, new Point(160, 820), 180, 180);
                // a window with notes
                dc.DrawRoundedRectangle(Brushes.White, null, new Rect(180, 140, 780, 470), 10, 10);
                dc.DrawRoundedRectangle(new SolidColorBrush(Theme.C("#EEF1F4")), null, new Rect(180, 140, 780, 50), 10, 10);
                dc.DrawRectangle(new SolidColorBrush(Theme.C("#EEF1F4")), null, new Rect(180, 170, 780, 20));
                var ui = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                var bold = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
                DemoText(dc, "Study notes", bold, 17, "#33404D", 206, 153);
                string[] lines = { "Chapter 4 summary is due on Friday", "Read pages 40 to 62 before class", "Bring the charger and some water" };
                for (int i = 0; i < lines.Length; i++) DemoText(dc, lines[i], ui, 30, "#1D2329", 222, 236 + i * 64);
                dc.DrawRectangle(new SolidColorBrush(Theme.C("#E8ECEF")), null, new Rect(222, 444, 690, 2));
                DemoText(dc, "Group meeting at the library, second floor", ui, 22, "#5B6672", 222, 470);
                // colour tiles
                string[] tiles = { "#E4572E", "#F3A712", "#A8C686", "#669BBC", "#2E4057", "#F2F2F2" };
                dc.DrawRoundedRectangle(new SolidColorBrush(Theme.C("#1C2833")), null, new Rect(1040, 140, 380, 260), 10, 10);
                for (int i = 0; i < tiles.Length; i++)
                    dc.DrawRoundedRectangle(new SolidColorBrush(Theme.C(tiles[i])), null, new Rect(1070 + (i % 3) * 112, 170 + (i / 3) * 112, 96, 96), 6, 6);
                // a photo
                var sky = new LinearGradientBrush(Theme.C("#F6B26B"), Theme.C("#6FA8DC"), 90);
                dc.DrawRoundedRectangle(sky, null, new Rect(1040, 430, 380, 180), 10, 10);
                dc.DrawEllipse(new SolidColorBrush(Theme.C("#FFE599")), null, new Point(1330, 500), 34, 34);
                var hill = new StreamGeometry();
                using (StreamGeometryContext g = hill.Open())
                {
                    g.BeginFigure(new Point(1040, 610), true, true);
                    g.LineTo(new Point(1040, 560), false, false);
                    g.QuadraticBezierTo(new Point(1170, 500), new Point(1300, 570), false, true);
                    g.QuadraticBezierTo(new Point(1360, 600), new Point(1420, 560), false, true);
                    g.LineTo(new Point(1420, 610), false, false);
                }
                dc.DrawGeometry(new SolidColorBrush(Theme.C("#3D6B4F")), null, hill);
                // a taskbar
                dc.DrawRectangle(new SolidColorBrush(Theme.C("#1E2226")), null, new Rect(0, h - 48, w, 48));
                for (int i = 0; i < 5; i++) dc.DrawRoundedRectangle(new SolidColorBrush(Theme.C(i == 0 ? "#5B8DEF" : "#3A4048")), null, new Rect(w / 2 - 130 + i * 54, h - 38, 28, 28), 6, 6);
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        private static void DemoText(DrawingContext dc, string text, Typeface face, double size, string hex, double x, double y)
        {
            var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, new SolidColorBrush(Theme.C(hex)), 1.0);
            dc.DrawText(ft, new Point(x, y));
        }

        // ------------------------------------------------------------ what the owner keeps

        /// <summary>Puts a picture on the clipboard (the same guard as the clipboard tools: a test run only logs).</summary>
        public static bool CopyPicture(Controller c, BitmapSource pic)
        {
            if (pic == null) return false;
            if (TestArgs.Active || c.ClipHands == null || c.ClipHands.Dry)
            {
                Log("grab dry copy picture " + pic.PixelWidth + "x" + pic.PixelHeight);
                return true;
            }
            for (int i = 0; i < 3; i++)
            {
                try { Clipboard.SetImage(pic); return true; }
                catch (Exception) { System.Threading.Thread.Sleep(15); }
            }
            return false;
        }

        /// <summary>Puts a text (a colour, the text read) on the clipboard, through the clipboard tools' own guarded way.</summary>
        public static bool CopyText(Controller c, string text)
        {
            if (string.IsNullOrEmpty(text) || c.ClipHands == null) return false;
            return c.ClipHands.Copy(text);
        }

        /// <summary>
        /// Where screenshots are saved: Pictures\Screenshots, made when it is missing. A test run saves only inside
        /// its own data folder.
        /// </summary>
        public static string Folder(Controller c)
        {
            string root = TestArgs.Active ? c.DataDir : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (string.IsNullOrEmpty(root)) root = c.DataDir;
            return Path.Combine(root, GrabFiles.Folder);
        }

        /// <summary>Writes the picture as a new PNG file (never over another one). The full path, or null when it failed.</summary>
        public static string Save(Controller c, BitmapSource pic)
        {
            if (pic == null) return null;
            try
            {
                string dir = Folder(c);
                Directory.CreateDirectory(dir);
                DateTime now = TestArgs.Active ? TestArgs.LocalNow : DateTime.Now;
                for (int tries = 0; tries < 3; tries++)
                {
                    string name = GrabFiles.Unique(GrabFiles.Name(now), n => File.Exists(Path.Combine(dir, n)));
                    string path = Path.Combine(dir, name);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(pic));
                    try
                    {
                        using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) enc.Save(fs);
                    }
                    catch (IOException) { if (File.Exists(path)) continue; throw; }
                    if (TestArgs.Active) Log("grab save " + name + " " + pic.PixelWidth + "x" + pic.PixelHeight + " (in the test run's own data folder)");
                    return path;
                }
            }
            catch (Exception) { }
            return null;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr ILCreateFromPathW(string path);
        [DllImport("shell32.dll")] private static extern int SHOpenFolderAndSelectItems(IntPtr item, uint count, IntPtr items, uint flags);
        [DllImport("shell32.dll")] private static extern void ILFree(IntPtr item);

        /// <summary>
        /// Opens the folder in Explorer with the file selected (a test run only logs). Windows' own call for this: no
        /// command line is made from the path.
        /// </summary>
        public static void ShowInFolder(string path)
        {
            if (TestArgs.Active) { Log("grab dry show in folder " + Path.GetFileName(path)); return; }
            try
            {
                IntPtr item = ILCreateFromPathW(path);
                if (item == IntPtr.Zero) { OpenDir(Path.GetDirectoryName(path)); return; } // the file is gone: its folder
                try { SHOpenFolderAndSelectItems(item, 0, IntPtr.Zero, 0); }
                finally { ILFree(item); }
            }
            catch (Exception) { }
        }

        /// <summary>Opens the screenshots folder (made when missing; a test run only logs).</summary>
        public static void OpenFolder(Controller c)
        {
            if (TestArgs.Active) { Log("grab dry open folder"); return; }
            try
            {
                string dir = Folder(c);
                Directory.CreateDirectory(dir);
                OpenDir(dir);
            }
            catch (Exception) { }
        }

        /// <summary>Opens a folder the way a double click on it does (the trailing "\" makes it a folder, never a program).</summary>
        private static void OpenDir(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            using (Process.Start(new ProcessStartInfo(dir.TrimEnd('\\') + "\\") { UseShellExecute = true })) { }
        }

        // ------------------------------------------------------------ test runs: pictures of what would be on screen

        /// <summary>The folder a picture run saves into (null in other runs: then nothing is drawn).</summary>
        public static string ShotFolder { get { return TestArgs.Active ? TestArgs.Get("snapshot") : null; } }

        /// <summary>
        /// Draws an element that is never put on the screen (the overlay, the editor) into a PNG of the test run, at
        /// the given scale, on the same dark backdrop as the island's pictures when <paramref name="pad"/> is set.
        /// </summary>
        public static void Picture(FrameworkElement root, double w, double h, double scale, string name, bool pad)
        {
            string dir = ShotFolder;
            if (dir == null || root == null) return;
            try
            {
                root.Measure(new Size(w, h));
                root.Arrange(new Rect(0, 0, w, h));
                root.UpdateLayout();
                double p = pad ? 26 : 0;
                var dv = new DrawingVisual();
                using (DrawingContext dc = dv.RenderOpen())
                {
                    if (pad) dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x24, 0x28, 0x2C), Color.FromRgb(0x12, 0x14, 0x16), 90), null, new Rect(0, 0, w + p * 2, h + p * 2));
                    var vb = new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h) };
                    dc.DrawRectangle(vb, null, new Rect(p, p, w, h));
                }
                var rtb = new RenderTargetBitmap((int)Math.Ceiling((w + p * 2) * scale), (int)Math.Ceiling((h + p * 2) * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                rtb.Render(dv);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var fs = new FileStream(Path.Combine(dir, name + ".png"), FileMode.Create, FileAccess.Write)) enc.Save(fs);
                Log("grab picture " + name + ".png");
            }
            catch (Exception ex) { Log("grab picture " + name + " FAILED " + ex.Message); }
        }
    }

    /// <summary>
    /// The window that carries the overlay (the whole virtual screen, on top) or the markup editor (a window of its
    /// own in the taskbar). Placed in physical pixels, like the island. Never made in a test run.
    /// </summary>
    internal sealed class GrabHost : Window
    {
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        private static readonly IntPtr HwndTop = new IntPtr(-1);
        private const uint NoZOrder = 0x0004, NoActivate = 0x0010;
        private readonly GrabBox _px;
        private readonly bool _overlay;
        private bool _drawn;               // the editor has been drawn once (from then on its place is the owner's)

        public GrabHost(GrabBox px, double scale, bool overlay)
        {
            _px = px;
            _overlay = overlay;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = !overlay;
            Topmost = overlay;
            AllowsTransparency = !overlay;
            Title = overlay ? "Forest Focus" : "Screenshot - Forest Focus";
            UseLayoutRounding = true;
            if (overlay) SetResourceReference(BackgroundProperty, "IslandBrush");
            else Background = Brushes.Transparent;
            if (scale <= 0) scale = 1;
            // created on its monitor, so Windows gives it that monitor's scale from the start
            Left = px.X / scale;
            Top = px.Y / scale;
            Width = px.W / scale;
            Height = px.H / scale;
            SourceInitialized += (s, e) =>
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                HwndSource src = HwndSource.FromHwnd(h);
                if (src != null) src.AddHook(Hook);
                SetWindowPos(h, overlay ? HwndTop : IntPtr.Zero, px.X, px.Y, px.W, px.H, overlay ? 0 : NoZOrder);
            };
            if (!overlay)
            {
                // Made on another monitor than its own, the editor first gets that monitor's scale; once Windows has given
                // it its own monitor's scale it is put back on its exact pixels. Only before it is first drawn: a later
                // move to another monitor is the owner's.
                ContentRendered += (s, e) => _drawn = true;
                DpiChanged += (s, e) =>
                {
                    if (_drawn) return;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        IntPtr h = new WindowInteropHelper(this).Handle;
                        if (h != IntPtr.Zero) SetWindowPos(h, IntPtr.Zero, _px.X, _px.Y, _px.W, _px.H, NoZOrder | NoActivate);
                    }));
                };
            }
        }

        private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_DPICHANGED = 0x02E0;
            // The overlay spans monitors with different settings: it keeps its size and place in pixels (it maps the
            // pointer from pixels itself), so Windows' suggestion to resize it is not taken.
            if (msg == WM_DPICHANGED && _overlay)
            {
                handled = true;
                SetWindowPos(hwnd, HwndTop, _px.X, _px.Y, _px.W, _px.H, NoActivate);
            }
            return IntPtr.Zero;
        }
    }
}
