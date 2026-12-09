using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Test runs only (--snapshot=DIR): the app runs as usual but with every window kept far off the screen, walks
    /// through its tabs, saves a picture of each and exits. Nothing appears on the desktop while it runs, and it uses
    /// its own data folder, never the real settings.
    /// </summary>
    internal static class Snapshots
    {
        private static readonly string[] All =
        {
            "pill", "focus", "today", "calendar", "progress", "music-lyrics", "duet",
            "tools-pc", "tools-mixer", "tools-automations", "tools-clipboard", "tools-notes", "game", "settings", "settings-music", "settings-look",
        };

        public static async void Run(Controller c, string dir, string only)
        {
            var log = new StringBuilder();
            try
            {
                Directory.CreateDirectory(dir);
                c.Settings.AutoCollapse = false;
                c.Settings.SoundEnabled = false; // test runs never make a sound
                await Task.Delay(1500); // let the island settle and the players report in
                IslandWindow w = null;
                foreach (IslandWindow x in c.Manager.Windows) { if (w == null || x.Display.Primary) w = x; }
                if (w == null) log.AppendLine("no island window");
                else
                {
                    string[] want = string.IsNullOrEmpty(only) ? All : only.Split(',');
                    // each step is a scene name ("music-lyrics"), or wait:MS, click:NAME, text:NAME=VALUE, slide:NAME=0..100, shot:FILE, drag:DX;DY,
                    // note:ICONHEX;TITLE;LINE[;LEVEL 0-100][;plain], break (the eye-break card; use it as the last step of a run)
                    // (NAME may end in * to match by its beginning)
                    foreach (string raw in want)
                    {
                        string step = raw.Trim();
                        if (step.Length == 0) continue;
                        int colon = step.IndexOf(':');
                        string verb = colon > 0 ? step.Substring(0, colon).ToLowerInvariant() : "";
                        string arg = colon > 0 ? step.Substring(colon + 1) : "";
                        try
                        {
                            if (verb == "wait") await Task.Delay(int.Parse(arg, System.Globalization.CultureInfo.InvariantCulture));
                            else if (verb == "click") { log.AppendLine(step + ": " + w.TestClick(arg)); await Task.Delay(400); }
                            else if (verb == "text") { log.AppendLine(step + ": " + w.TestText(arg)); await Task.Delay(200); }
                            else if (verb == "slide") { log.AppendLine(step + ": " + w.TestSlide(arg)); await Task.Delay(300); }
                            else if (verb == "shot") log.AppendLine(step + ": " + await w.Shot(Path.Combine(dir, arg + ".png")));
                            else if (verb == "drag") log.AppendLine(step + ": " + await w.TestDrag(arg));
                            else if (verb == "motion") log.AppendLine(step + ": " + await w.MotionFrames(dir, arg)); // motion:open|close;liquid|spring;FPS
                            else if (verb == "note")
                            {
                                // note:ICONHEX;TITLE;LINE[;LEVEL][;plain] pops the small card out of the island, as a low battery or an
                                // automation does. LEVEL (0-100) fills the ring that far; "plain" = the accent instead of gold.
                                string[] n = arg.Split(';');
                                var note = new ForestFocus.Core.IslandNote { Glyph = ((char)Convert.ToInt32(n[0], 16)).ToString(), Attention = true, Title = n.Length > 1 ? n[1] : "", Line = n.Length > 2 ? n[2] : "", Seconds = 20 };
                                for (int i = 3; i < n.Length; i++)
                                {
                                    double level;
                                    if (n[i] == "plain") note.Attention = false;
                                    else if (double.TryParse(n[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out level)) note.Level = level / 100.0;
                                }
                                c.Notify(note);
                                await Task.Delay(1400);
                                log.AppendLine(step + ": shown");
                            }
                            else if (verb.Length == 0 && step.ToLowerInvariant() == "break")
                            {
                                // The eye-break card with its halo: a session in the test run's own engine, then a break.
                                // Silent (a test run never plays a chime). --reduced=1 keeps the halo steady for comparing.
                                if (!c.Engine.InSession) c.PrimaryAction();
                                await Task.Delay(400);
                                c.BreakNow();
                                await Task.Delay(1500);
                                log.AppendLine("break: " + (c.Engine.Phase == ForestFocus.Core.Phase.Break ? "" : "NO BREAK STARTED ") + await w.Shot(Path.Combine(dir, "break.png")));
                            }
                            else
                            {
                                string scene = step.ToLowerInvariant();
                                string note = await w.Scene(scene);
                                log.AppendLine(scene + ": " + note + await w.Shot(Path.Combine(dir, scene + ".png")));
                            }
                        }
                        catch (Exception ex) { log.AppendLine(step + ": FAILED " + ex); }
                    }
                }
            }
            catch (Exception ex) { log.AppendLine("FAILED " + ex); }
            if (AudioMixer.Trace != null) foreach (string line in AudioMixer.Trace) log.AppendLine("mixer " + line);
            lock (GameBackdropService.DryLog) foreach (string line in GameBackdropService.DryLog) log.AppendLine(line);
            lock (GameResService.DryLog) foreach (string line in GameResService.DryLog) log.AppendLine(line);
            lock (MediaHub.DryLog) foreach (string line in MediaHub.DryLog) log.AppendLine("media dry " + line);
            lock (PcService.DryLog) foreach (string line in PcService.DryLog) log.AppendLine(line);
            lock (ClipSetup.DryLog) foreach (string line in ClipSetup.DryLog) log.AppendLine(line);
            lock (Hotkeys.DryLog) foreach (string line in Hotkeys.DryLog) log.AppendLine(line);
            lock (DownloadService.DryLog) foreach (string line in DownloadService.DryLog) log.AppendLine(line);
            lock (ControlService.DryLog) foreach (string line in ControlService.DryLog) log.AppendLine(line);
            lock (GrabService.DryLog) foreach (string line in GrabService.DryLog) log.AppendLine(line);
            lock (ShelfService.DryLog) foreach (string line in ShelfService.DryLog) log.AppendLine(line);
            try { File.WriteAllText(Path.Combine(dir, "snapshots.txt"), log.ToString()); } catch (Exception) { }
            c.Exit();
        }
    }

    internal sealed partial class IslandWindow
    {
        private static readonly string[] SceneTabs = { "focus", "today", "calendar", "progress", "music", "duet", "tools", "game", "settings" }; // same order as the tabs

        private static string Cap(string s) { return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        /// <summary>Brings the island into one named state ("music-lyrics", "tools-pc", "pill" ...).</summary>
        public async Task<string> Scene(string scene)
        {
            string note = "";
            string[] parts = scene.Split('-');
            if (scene == "pill")
            {
                Collapse();
                await Task.Delay(800);
            }
            else
            {
                int tab = Array.IndexOf(SceneTabs, parts[0]);
                if (tab < 0) return "unknown scene";
                if (tab == TabMusic && parts.Length > 1) _c.Settings.MusicView = Cap(parts[1]);
                if (tab == TabTools && parts.Length > 1)
                {
                    foreach (string id in AppSettings.ToolViewIds)
                        if (string.Equals(id, parts[1], StringComparison.OrdinalIgnoreCase)) _c.Settings.ToolsView = id;
                    if (parts[1] == "clipboard" && _c.Clip.Items.Count == 0)
                    {
                        _c.Clip.Add("Remember to drink water before the next ranked game");
                        _c.Clip.Add("https://open.spotify.com/playlist/37i9dQZF1DX8NTLI2TtZa6");
                        _c.Clip.Add("git commit -m \"tidy the forest\"");
                    }
                    if (parts[1] == "notes" && string.IsNullOrEmpty(_c.Notes))
                        _c.SetNotes("Things to try this week\n- 3 focus sessions before lunch\n- stretch at every eye break\n- new playlist for late study", null);
                }
                if (tab == TabGame && _c.GameRes != null && !File.Exists(_c.GameRes.IniPath))
                {
                    // a stand-in for Fortnite's settings file, inside the test data folder (the real one is never used)
                    Directory.CreateDirectory(Path.GetDirectoryName(_c.GameRes.IniPath));
                    File.WriteAllText(_c.GameRes.IniPath, "[/Script/FortniteGame.FortGameUserSettings]\r\nResolutionSizeX=1680\r\nResolutionSizeY=1050\r\n" +
                        "LastConfirmedFullscreenMode=0\r\nPreferredFullscreenMode=0\r\nFullscreenMode=0\r\n\r\n[ScalabilityGroups]\r\nsg.ResolutionQuality=100\r\n");
                }
                ShowTab(tab);
                if (tab == TabMusic) ShowMusicView();
                if (tab == TabTools) ShowToolsView();
                await Task.Delay(1200);
                if (tab == TabTools) { RefreshTools(); await Task.Delay(1100); RefreshTools(); }
                if (tab == TabTools && parts.Length > 1 && parts[1] == "mixer") note += MixerNote();
                if (tab == TabSettings && parts.Length > 1) { note += ScrollSettingsTo(parts[1].ToUpperInvariant()); await Task.Delay(250); }
                int gameDown;
                if (tab == TabGame && parts.Length > 1 && int.TryParse(parts[1], out gameDown) && _chPreview != null)
                {
                    DependencyObject d = _chPreview;
                    while (d != null && !(d is ScrollViewer)) d = VisualTreeHelper.GetParent(d);
                    var gsv = d as ScrollViewer;
                    if (gsv != null) gsv.ScrollToVerticalOffset(gameDown);
                    await Task.Delay(250);
                }
                if (tab == TabDuet)
                {
                    for (int i = 0; i < 120 && _paneError == null && !(_pane != null && (_pane.OnScreen || _pane.Offline)); i++) await Task.Delay(250);
                    await Task.Delay(4000); // let the page draw
                    note += _pane == null ? "no page (" + _paneError + ") " : "page " + (_pane.OnScreen ? "shown at " + _pane.Rect : "not shown") + " title=\"" + _pane.Title + "\" url=" + _pane.Url + " ";
                }
            }
            return note;
        }

        /// <summary>Saves a picture of the island as it is right now.</summary>
        public async Task<string> Shot(string path)
        {
            string note = "";
            UpdateLayout();
            byte[] web = null;
            if (_state.Mode == IslandMode.Dash && _tab == TabDuet && _pane != null && _pane.OnScreen)
            {
                try { web = await _pane.CaptureAsync(); }
                catch (Exception ex) { note += "capture failed: " + ex.Message + " "; }
            }
            SavePicture(path, web);
            return note + "mode=" + _state.Mode + " " + Math.Round(_host.ActualWidth) + "x" + Math.Round(_host.ActualHeight);
        }

        /// <summary>What the mixer shows right now, as text (names, levels, mute), for the test log.</summary>
        private string MixerNote()
        {
            var sb = new StringBuilder("mixer: This PC [" + _mxMaster.Sub.Text + " slider=" + Math.Round(_mxMaster.Slider.Value) + "]");
            foreach (MixRow r in _mxRows) sb.Append(" | " + r.Name + " <" + (r.Key == AudioMixer.SystemKey ? "system" : r.Key) + "> [" + r.Sub.Text + " slider=" + Math.Round(r.Slider.Value) + "]");
            if (_mxInfo.Visibility == Visibility.Visible) sb.Append(" | note: " + _mxInfo.Text);
            return sb.Append(' ').ToString();
        }

        private const int Buttons = 0, TextBoxes = 1, Sliders = 2;

        /// <summary>A name ending in * matches by its beginning (step lists are split at commas, and some names contain one).</summary>
        private static bool Named(string actual, string wanted)
        {
            if (actual == null) return false;
            return wanted.EndsWith("*", StringComparison.Ordinal) ? actual.StartsWith(wanted.Substring(0, wanted.Length - 1), StringComparison.Ordinal) : actual == wanted;
        }

        private static FrameworkElement FindNamed(DependencyObject root, string name, int kind)
        {
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                DependencyObject ch = VisualTreeHelper.GetChild(root, i);
                var fe = ch as FrameworkElement;
                if (fe != null && !fe.IsVisible) continue;
                if (kind == TextBoxes ? fe is TextBox : (kind == Sliders ? fe is Slider : (fe is System.Windows.Controls.Primitives.ButtonBase || fe is PasswordBox)))
                {
                    var cc = fe as ContentControl;
                    string content = cc != null ? cc.Content as string : null;
                    if (Named(System.Windows.Automation.AutomationProperties.GetName(fe), name) || Named(fe.ToolTip as string, name) || Named(content, name)) return fe;
                }
                FrameworkElement r = FindNamed(ch, name, kind);
                if (r != null) return r;
            }
            return null;
        }

        /// <summary>Presses the visible button / chip / switch with this name, tooltip or label, exactly as a click would.</summary>
        public string TestClick(string name)
        {
            FrameworkElement fe = FindNamed(_host, name, Buttons);
            if (fe == null) return "not found";
            if (!fe.IsEnabled) return "disabled";
            var rb = fe as RadioButton;
            var cb = fe as CheckBox;
            if (rb != null) rb.IsChecked = true;
            else if (cb != null) { cb.IsChecked = cb.IsChecked != true; cb.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
            else if (fe is Button) fe.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            else return "not clickable";
            return "ok";
        }

        public string TestText(string nameAndValue)
        {
            int eq = nameAndValue.IndexOf('=');
            if (eq <= 0) return "use NAME=VALUE";
            var tb = FindNamed(_host, nameAndValue.Substring(0, eq), TextBoxes) as TextBox;
            if (tb == null) return "not found";
            tb.Text = nameAndValue.Substring(eq + 1);
            return "ok";
        }

        /// <summary>Moves the visible slider with this name to a value, as a drag that ends there would.</summary>
        public string TestSlide(string nameAndValue)
        {
            int eq = nameAndValue.LastIndexOf('=');
            if (eq <= 0) return "use NAME=VALUE";
            var sl = FindNamed(_host, nameAndValue.Substring(0, eq), Sliders) as Slider;
            if (sl == null) return "not found";
            if (!sl.IsEnabled) return "disabled";
            double was = sl.Value;
            sl.Value = double.Parse(nameAndValue.Substring(eq + 1), System.Globalization.CultureInfo.InvariantCulture);
            return "ok (" + Math.Round(was) + " -> " + Math.Round(sl.Value) + ")";
        }

        /// <summary>Moves the island the way a drag does, and reports where the web page (a window of its own) went.</summary>
        public async Task<string> TestDrag(string arg)
        {
            string[] p = arg.Split(';');
            int dx = int.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture);
            int dy = p.Length > 1 ? int.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture) : 0;
            Native.RECT i0, i1, p0 = new Native.RECT(), p1 = new Native.RECT();
            Native.GetWindowRect(_hwnd, out i0);
            if (_pane != null) Native.GetWindowRect(_pane.Handle, out p0);
            _anchor = new Anchor(_anchor.X + dx, Math.Max(_display.Bounds.T, _anchor.Y + dy), _anchor.Align);
            _hasShell = false;
            ApplyMode(false);
            await Task.Delay(300);
            Native.GetWindowRect(_hwnd, out i1);
            if (_pane != null) Native.GetWindowRect(_pane.Handle, out p1);
            PxRect slot;
            bool has = SlotRect(out slot);
            return "island moved " + (i1.Left - i0.Left) + "," + (i1.Top - i0.Top) + "; page moved " + (p1.Left - p0.Left) + "," + (p1.Top - p0.Top)
                + "; page at " + p1.Left + "," + p1.Top + " " + (p1.Right - p1.Left) + "x" + (p1.Bottom - p1.Top)
                + (has ? "; slot at " + slot.L + "," + slot.T + " " + slot.W + "x" + slot.H : "; no slot")
                + (_pane != null ? "; on screen=" + _pane.OnScreen : "; no page");
        }

        private string ScrollSettingsTo(string title)
        {
            var sv = _settingsHost != null ? _settingsHost.Child as ScrollViewer : null;
            var sp = sv != null ? sv.Content as StackPanel : null;
            if (sp == null) return "no settings list ";
            foreach (UIElement el in sp.Children)
            {
                var tb = el as TextBlock;
                if (tb == null || tb.Text == null || !tb.Text.StartsWith(title, StringComparison.Ordinal)) continue; // "settings-look" finds LOOK & FEEL
                sv.ScrollToVerticalOffset(Math.Max(0, tb.TranslatePoint(new Point(0, 0), sp).Y - 2));
                return "";
            }
            return "section " + title + " not found ";
        }

        /// <summary>The island exactly as it is drawn now, on a plain dark backdrop (plus the web page, which is a window of its own).</summary>
        private void SavePicture(string path, byte[] web)
        {
            double s = _display.Scale <= 0 ? 1 : _display.Scale;
            double w = _host.ActualWidth, h = _host.ActualHeight;
            const double pad = 26;
            if (w < 1 || h < 1) return;
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                var back = new LinearGradientBrush(Color.FromRgb(0x24, 0x28, 0x2C), Color.FromRgb(0x12, 0x14, 0x16), 90);
                dc.DrawRectangle(back, null, new Rect(0, 0, w + pad * 2, h + pad * 2));
                var vb = new VisualBrush(_host) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, w, h) };
                dc.DrawRectangle(vb, null, new Rect(pad, pad, w, h));
                BitmapSource page = web != null ? Art.Decode(web, 0) : null;
                if (page != null)
                {
                    Point p = _duetSlot.TranslatePoint(new Point(1, 1), _host);
                    var r = new Rect(pad + p.X, pad + p.Y, Math.Max(1, _duetSlot.ActualWidth - 2), Math.Max(1, _duetSlot.ActualHeight - 2));
                    dc.PushClip(new RectangleGeometry(r, 8, 8));
                    dc.DrawImage(page, r);
                    dc.Pop();
                }
            }
            var rtb = new RenderTargetBitmap((int)Math.Ceiling((w + pad * 2) * s), (int)Math.Ceiling((h + pad * 2) * s), 96 * s, 96 * s, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write)) enc.Save(fs);
        }
    }
}
