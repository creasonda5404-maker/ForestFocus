using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ForestFocus.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ForestFocus.App
{
    /// <summary>
    /// The Duet tab: Claude's own page (claude.ai is where Claude Duet lives on a computer) inside the dashboard.
    ///
    /// The island is a see-through window that never takes the keyboard, and a web page cannot live in one of those.
    /// So the page is a small ordinary window of its own that is laid exactly over a slot in this tab: it follows the
    /// island, is only on screen while this tab is, and is put away for good after a while unseen. Forest Focus never
    /// reads the page, your password or your chats; signing in happens on Claude's page itself.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private static readonly Size DuetDash = new Size(460, 700); // this tab is a bigger window, so Claude has room

        private Border _duetSlot, _duetDot, _duetBusyHost;
        private StackPanel _duetCover;
        private TextBlock _duetCoverTitle, _duetCoverNote, _duetStatus;
        private Button _duetRetry, _duetOpen, _duetBack;
        private int _duetCoverState = -1;           // 0 page on screen, 1 opening, 2 could not start, 3 no connection
        private WebPane _pane;
        private string _paneError;                  // why the page could not be opened here (null = fine)
        private DateTime _paneAfterUtc = DateTime.MinValue, _paneHiddenUtc = DateTime.MinValue;
        private DispatcherTimer _paneTimer;
        private double _laidStrip;

        // ---------------------------------------------------------------- the dashboard's size depends on the tab

        private Size DashNow()
        {
            if (_tab != TabDuet) return DashSize;
            double s = _display.Scale <= 0 ? 1 : _display.Scale;
            double maxW = _display.Work.W / s - 16, maxH = _display.Work.H / s - 16;
            return new Size(Math.Max(DashSize.Width, Math.Min(DuetDash.Width, maxW)), Math.Max(DashSize.Height, Math.Min(DuetDash.Height, maxH)));
        }

        /// <summary>Inner width of the tab strip (the dashboard minus its margins and the strip's own frame).</summary>
        private double TabStripWidth { get { return DashNow().Width - 48; } }

        /// <summary>Gives the dashboard's content the size the current tab asks for (the capsule then morphs to it).</summary>
        private void FitDash()
        {
            Size s = DashNow();
            if (_dashView.Width != s.Width) _dashView.Width = s.Width;
            if (_dashView.Height != s.Height) _dashView.Height = s.Height;
            double strip = TabStripWidth;
            if (_tabCanvas.Width != strip) _tabCanvas.Width = strip;
            if (_laidStrip != strip) LayoutTabs(_tab, false);
        }

        private bool DashFits { get { Size s = DashNow(); return _dashView.Width == s.Width && _dashView.Height == s.Height; } }

        // ---------------------------------------------------------------- the tab

        private Grid BuildDuetPanel()
        {
            var p = new Grid();
            p.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            p.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var bar = new Grid { Margin = new Thickness(3, -7, -4, 5) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _duetDot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            _duetDot.SetResourceReference(Border.BackgroundProperty, "Muted");
            bar.Children.Add(_duetDot);
            _duetStatus = Text("Claude", 12.5, "Muted", FontWeights.Normal, null);
            _duetStatus.TextTrimming = TextTrimming.CharacterEllipsis;
            _duetStatus.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_duetStatus, 1);
            bar.Children.Add(_duetStatus);
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            _duetBack = Btn("Bare", "", "Back", (s, e) => { try { if (_pane != null) _pane.Back(); } catch (Exception) { } });
            tools.Children.Add(_duetBack);
            tools.Children.Add(Btn("Bare", "", "Claude home", (s, e) => { try { if (_pane != null) _pane.Go(AppSettings.DefaultDuetUrl); else RetryPane(); } catch (Exception) { } }));
            tools.Children.Add(Btn("Bare", "", "Reload", (s, e) => RetryPane()));
            tools.Children.Add(Btn("Bare", "", "Open in your browser", (s, e) => OpenDuetInBrowser()));
            Grid.SetColumn(tools, 2);
            bar.Children.Add(tools);
            p.Children.Add(bar);

            _duetSlot = new Border { CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1) };
            _duetSlot.SetResourceReference(Border.BackgroundProperty, "Surface");
            _duetSlot.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            Grid.SetRow(_duetSlot, 1);
            _duetCover = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 270, Margin = new Thickness(18, 0, 18, 18) };
            TextBlock mark = Glyph(TabIcons[TabDuet], 24, "Sage");
            mark.HorizontalAlignment = HorizontalAlignment.Center;
            _duetCover.Children.Add(mark);
            _duetCoverTitle = Text("Opening Claude", 15, "Cream", FontWeights.SemiBold, "DisplayFont");
            _duetCoverTitle.HorizontalAlignment = HorizontalAlignment.Center;
            _duetCoverTitle.Margin = new Thickness(0, 12, 0, 0);
            _duetCover.Children.Add(_duetCoverTitle);
            _duetCoverNote = Note("", 12.5, "Muted");
            _duetCoverNote.TextAlignment = TextAlignment.Center;
            _duetCoverNote.Margin = new Thickness(0, 6, 0, 0);
            _duetCover.Children.Add(_duetCoverNote);
            _duetBusyHost = new Border { Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
            _duetCover.Children.Add(_duetBusyHost);
            var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(6, 14, 0, 0) };
            _duetRetry = Small(IconText("", "Try again", "Try to open Claude here again", (s, e) => RetryPane()));
            _duetOpen = Small(IconText("", "Open in browser", "Open claude.ai in your normal browser", (s, e) => OpenDuetInBrowser()));
            actions.Children.Add(_duetRetry);
            actions.Children.Add(_duetOpen);
            _duetCover.Children.Add(actions);
            _duetSlot.Child = _duetCover;
            p.Children.Add(_duetSlot);

            LocationChanged += (s, e) => { if (_pane != null && _pane.OnScreen) SyncPane(); }; // the page follows the island when you drag it
            SetCover(1);
            return p;
        }

        private void SetCover(int state)
        {
            if (_duetCoverTitle == null) return;
            if (state != _duetCoverState)
            {
                _duetCoverState = state;
                _duetCover.Visibility = state == 0 ? Visibility.Hidden : Visibility.Visible;
                _duetCoverTitle.Text = state == 2 ? "Claude could not open here" : (state == 3 ? "No connection to Claude" : "Opening Claude");
                _duetRetry.Visibility = state >= 2 ? Visibility.Visible : Visibility.Collapsed;
                _duetOpen.Visibility = state >= 2 ? Visibility.Visible : Visibility.Collapsed;
                _duetBusyHost.Child = null;
                if (state == 1)
                {
                    FrameworkElement busy = Busy();
                    busy.Width = 132;
                    _duetBusyHost.Child = busy;
                }
            }
            string note = state == 2 ? (_paneError ?? "") : (state == 3 ? "Check the internet connection, then try again." : "Sign in once on Claude's page. It stays signed in here.");
            if (_duetCoverNote.Text != note) _duetCoverNote.Text = note;

            WebPane p = _pane;
            bool live = state == 0 && p != null;
            string status = live ? (string.IsNullOrEmpty(p.Title) ? "claude.ai" : p.Title) : (state == 2 ? "Not open" : (state == 3 ? "Offline" : "Opening…"));
            if (_duetStatus.Text != status) { _duetStatus.Text = status; _duetStatus.ToolTip = live ? status : null; }
            _duetDot.SetResourceReference(Border.BackgroundProperty, live ? (p.Loading ? "Gold" : "Sage") : "Muted");
            bool back = false;
            try { back = live && p.CanGoBack; } catch (Exception) { }
            if (_duetBack.IsEnabled != back) { _duetBack.IsEnabled = back; _duetBack.Opacity = back ? 1 : 0.35; }
        }

        private void RetryPane()
        {
            try
            {
                if (_paneError != null || _pane == null) { _paneError = null; DisposePane(); }
                else _pane.Reload();
            }
            catch (Exception) { }
            SyncPane();
        }

        private void OpenDuetInBrowser()
        {
            string url = _pane != null && AppSettings.IsClaudeUrl(_pane.Url) ? _pane.Url : AppSettings.DefaultDuetUrl;
            OpenUrl(url);
        }

        /// <summary>Called while the theme changes: the page follows light / dark.</summary>
        private void ThemePane()
        {
            if (_pane == null) return;
            try { _pane.SetTheme(_c.Settings.Theme != "Meadow", SurfaceColour()); } catch (Exception) { }
        }

        private static Color SurfaceColour()
        {
            var b = Application.Current.Resources["Surface"] as SolidColorBrush;
            return b != null ? b.Color : Color.FromRgb(0x20, 0x3D, 0x31);
        }

        // ---------------------------------------------------------------- the page window

        private void CreatePane()
        {
            _paneHiddenUtc = DateTime.UtcNow;
            try
            {
                if (!WebPane.FilesPresent()) { _paneError = "This copy of Forest Focus is missing its web view files (they sit beside ForestFocus.exe)."; return; }
                if (WebPane.RuntimeVersion() == null) { _paneError = "Claude opens with Microsoft's WebView2, which is not on this PC. It comes with Microsoft Edge."; return; }
                var p = new WebPane(this, Path.Combine(_c.DataDir, "WebView2"), _c.Settings.DuetUrl, _c.Settings.Theme != "Meadow", SurfaceColour(), AppSettings.IsClaudeUrl);
                p.Changed += OnPaneChanged;
                p.CloseAsked += Collapse;
                _pane = p;
            }
            catch (Exception ex) { _paneError = "The page could not be started (" + ex.GetType().Name + ")."; }
        }

        private void OnPaneChanged()
        {
            WebPane p = _pane;
            if (p == null) return;
            // remember where you were so the tab reopens there (Claude's own pages only, never a sign-in step)
            string keep = p.Ready ? AppSettings.DuetPageToRemember(p.Url) : null;
            if (keep != null && keep != _c.Settings.DuetUrl) { _c.Settings.DuetUrl = keep; _c.SaveSettings(); }
            SyncPane();
        }

        /// <summary>Where the page goes, in screen pixels: just inside the slot's hairline frame.</summary>
        private bool SlotRect(out PxRect r)
        {
            r = new PxRect();
            try
            {
                if (_duetSlot == null || !_duetSlot.IsVisible || _duetSlot.ActualWidth < 80 || _duetSlot.ActualHeight < 80) return false;
                if (PresentationSource.FromVisual(_duetSlot) == null) return false;
                Point a = _duetSlot.PointToScreen(new Point(1, 1));
                Point b = _duetSlot.PointToScreen(new Point(_duetSlot.ActualWidth - 1, _duetSlot.ActualHeight - 1));
                r = new PxRect((int)Math.Round(a.X), (int)Math.Round(a.Y), (int)Math.Round(b.X), (int)Math.Round(b.Y));
                return r.W >= 80 && r.H >= 80;
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// Puts the page where it belongs right now: on its slot while this tab is open and has stopped moving, away
        /// otherwise. Cheap to call often (it does nothing when nothing changed).
        /// </summary>
        private void SyncPane()
        {
            if (_duetSlot == null) return;
            DateTime now = DateTime.UtcNow;
            if (_hwnd == IntPtr.Zero || !Showing(TabDuet))
            {
                if (_paneTimer != null) _paneTimer.Stop();
                if (_pane == null) return;
                if (_pane.OnScreen) { _pane.Park(); _paneHiddenUtc = now; }
                double away = (now - _paneHiddenUtc).TotalSeconds;
                // an unseen page is kept for a while so a half-written message survives a trip elsewhere; less long while a game or film fills the screen
                if (away > 600 || (away > 120 && _c.FullscreenDisplay != null)) DisposePane();
                return;
            }
            if (_pane == null && _paneError == null) CreatePane();
            if (_pane != null && _pane.Error != null) { _paneError = _pane.Error; DisposePane(); }
            if (_pane == null) { SetCover(_paneError != null ? 2 : 1); return; }

            DateTime ready = _morphEndsUtc > _paneAfterUtc ? _morphEndsUtc : _paneAfterUtc;
            PxRect r = new PxRect();
            if (!_pane.Ready || now < ready || !SlotRect(out r))
            {
                if (_pane.OnScreen) { _pane.Park(); _paneHiddenUtc = now; }
                SetCover(_pane.Offline ? 3 : 1);
                if (now < ready) SyncPaneAt(ready);
                return;
            }
            _pane.Place(r);
            SetCover(0);
        }

        private void SyncPaneAt(DateTime utc)
        {
            if (_paneTimer == null)
            {
                _paneTimer = new DispatcherTimer();
                _paneTimer.Tick += (s, e) => { _paneTimer.Stop(); SyncPane(); };
            }
            _paneTimer.Stop();
            _paneTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(15, (utc - DateTime.UtcNow).TotalMilliseconds + 20));
            _paneTimer.Start();
        }

        /// <summary>True while you are using the page (typing in it, or the mouse is on it): the dashboard stays open.</summary>
        private bool PaneEngaged
        {
            get
            {
                if (_pane == null || !_pane.OnScreen) return false;
                IntPtr fg = Native.GetForegroundWindowSafe();
                if (fg != IntPtr.Zero && fg != _hwnd && Native.RootOwner(fg) == _hwnd) return true; // the page, or a little window it opened
                Native.POINT p;
                Native.GetCursorPos(out p);
                return _pane.Rect.Contains(p.X, p.Y);
            }
        }

        /// <summary>The page (and anything it opened, like a menu) counts as part of this island for "click outside closes it".</summary>
        public bool OwnsPoint(Native.POINT p)
        {
            return _hwnd != IntPtr.Zero && _pane != null && _pane.OnScreen && Native.RootOwnerAt(p) == _hwnd;
        }

        private void DisposePane()
        {
            if (_paneTimer != null) _paneTimer.Stop();
            WebPane p = _pane;
            _pane = null;
            if (p == null) return;
            p.Changed -= OnPaneChanged;
            p.CloseAsked -= Collapse;
            try { p.Dispose(); } catch (Exception) { }
        }
    }

    /// <summary>
    /// One web page in a small frameless window of its own (Microsoft's WebView2, the engine of Edge that Windows 11
    /// already has). It keeps its own sign-in in Forest Focus's data folder, separate from your browsers.
    /// </summary>
    internal sealed class WebPane : IDisposable
    {
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private static Task<CoreWebView2Environment> _env;
        private static bool _loaderSet;

        private readonly Window _win;
        private readonly WebView2 _view;
        private readonly Func<string, bool> _isHome;
        private readonly DispatcherTimer _rest;
        private readonly string _start;
        private IntPtr _hwnd;
        private PxRect _rect;
        private bool _disposed, _started;

        /// <summary>The first page has begun to draw: worth showing.</summary>
        public bool Ready { get; private set; }
        public bool Offline { get; private set; }
        public bool Loading { get; private set; }
        /// <summary>Not null once the page engine has given up (the pane must be made again).</summary>
        public string Error { get; private set; }
        public bool OnScreen { get; private set; }
        public string Url { get; private set; }
        public string Title { get; private set; }
        public PxRect Rect { get { return _rect; } }
        public IntPtr Handle { get { return _hwnd; } }
        public event Action Changed;
        public event Action CloseAsked;

        private static string AppDir { get { return Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location) ?? ""; } }

        /// <summary>The three files of Microsoft's web view that travel with the app.</summary>
        public static bool FilesPresent()
        {
            string d = AppDir;
            return File.Exists(Path.Combine(d, "Microsoft.Web.WebView2.Core.dll")) && File.Exists(Path.Combine(d, "Microsoft.Web.WebView2.Wpf.dll")) && File.Exists(Path.Combine(d, "WebView2Loader.dll"));
        }

        private static void EnsureLoader()
        {
            if (_loaderSet) return;
            _loaderSet = true;
            try { CoreWebView2Environment.SetLoaderDllFolderPath(AppDir); } catch (Exception) { }
        }

        /// <summary>Version of the WebView2 runtime on this PC, or null when it is not installed.</summary>
        public static string RuntimeVersion()
        {
            try
            {
                EnsureLoader();
                string v = CoreWebView2Environment.GetAvailableBrowserVersionString();
                return string.IsNullOrEmpty(v) ? null : v;
            }
            catch (Exception) { return null; }
        }

        private static Task<CoreWebView2Environment> Env(string dir)
        {
            if (_env == null || _env.IsFaulted || _env.IsCanceled)
            {
                EnsureLoader();
                Directory.CreateDirectory(dir);
                // A small chat page does not need the graphics card. Drawing it on the processor keeps the web engine
                // out of video memory (and out of a game's way) and saves it a whole helper program; the spare page
                // process the engine normally keeps warm is not needed for one page either.
                var opt = new CoreWebView2EnvironmentOptions();
                opt.AdditionalBrowserArguments = "--disable-gpu --in-process-gpu --disable-features=SpareRendererForSitePerProcess";
                _env = CoreWebView2Environment.CreateAsync(null, dir, opt);
            }
            return _env;
        }

        public WebPane(Window owner, string userDataDir, string startUrl, bool dark, Color back, Func<string, bool> isHome)
        {
            _isHome = isHome;
            _start = startUrl;
            Url = startUrl;
            Title = "";
            _rest = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            _rest.Tick += (s, e) => Rest();
            _view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, back.R, back.G, back.B) };
            _win = new Window
            {
                Title = "Claude · Forest Focus",
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20000, Top = -20000, Width = 420, Height = 520, // made out of sight; Place() brings it over its slot
                Background = new SolidColorBrush(back),
                Content = _view,
            };
            _win.SourceInitialized += (s, e) =>
            {
                _hwnd = new WindowInteropHelper(_win).Handle;
                int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
                ex |= Native.WS_EX_TOOLWINDOW;          // no taskbar button, not in Alt+Tab
                ex &= ~Native.WS_EX_APPWINDOW;
                Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex);
                try
                {
                    int round = 2;                       // rounded corners, drawn smoothly by Windows 11
                    DwmSetWindowAttribute(_hwnd, 33, ref round, 4);
                    int none = unchecked((int)0xFFFFFFFE); // no extra border line: the slot draws the hairline
                    DwmSetWindowAttribute(_hwnd, 34, ref none, 4);
                }
                catch (Exception) { }
            };
            // Alt+F4 on the page folds the dashboard instead of leaving a dead tab behind
            _win.Closing += (s, e) =>
            {
                if (_disposed) return;
                e.Cancel = true;
                Action h = CloseAsked;
                if (h != null) _win.Dispatcher.BeginInvoke(h);
            };
            try { if (owner != null && new WindowInteropHelper(owner).Handle != IntPtr.Zero) _win.Owner = owner; } catch (Exception) { }
            _win.Show(); // the engine only starts once its window exists (it is still out of sight)
            Begin(userDataDir, dark);
        }

        private async void Begin(string dir, bool dark)
        {
            try
            {
                CoreWebView2Environment env = await Env(dir);
                if (_disposed) return;
                await _view.EnsureCoreWebView2Async(env);
                if (_disposed) return;
                CoreWebView2 core = _view.CoreWebView2;
                CoreWebView2Settings st = core.Settings;
                st.AreDevToolsEnabled = false;
                st.IsStatusBarEnabled = false;
                st.IsBuiltInErrorPageEnabled = false;   // "no connection" is said in the dashboard's own words
                st.IsSwipeNavigationEnabled = false;
                st.IsPasswordAutosaveEnabled = false;
                try { st.IsReputationCheckingRequired = false; } catch (Exception) { }
                ApplyScheme(dark);
                core.NewWindowRequested += OnNewWindow;
                core.DocumentTitleChanged += (s, e) => { Title = Clean(core.DocumentTitle); Raise(); };
                core.SourceChanged += (s, e) => { Url = core.Source; Raise(); };
                core.NavigationStarting += (s, e) => { Loading = true; Raise(); };
                core.ContentLoading += (s, e) => { if (!Ready && !Offline) { Ready = true; Raise(); } };
                core.NavigationCompleted += OnNavigated;
                core.ProcessFailed += OnProcessFailed;
                _started = true;
                if (!OnScreen) { _win.Hide(); _rest.Start(); }
                core.Navigate(_start);
            }
            catch (Exception ex)
            {
                Error = "The page engine did not start (" + ex.GetType().Name + ").";
                Raise();
            }
        }

        private static string Clean(string title)
        {
            title = (title ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
            return title.Length > 80 ? title.Substring(0, 80) : title;
        }

        private void ApplyScheme(bool dark)
        {
            try { _view.CoreWebView2.Profile.PreferredColorScheme = dark ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light; }
            catch (Exception) { }
        }

        public void SetTheme(bool dark, Color back)
        {
            if (_disposed) return;
            _win.Background = new SolidColorBrush(back);
            _view.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, back.R, back.G, back.B);
            if (_started) ApplyScheme(dark);
        }

        private void OnNavigated(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            Loading = false;
            CoreWebView2WebErrorStatus st = e.WebErrorStatus;
            bool noLine = !e.IsSuccess && (st == CoreWebView2WebErrorStatus.CannotConnect || st == CoreWebView2WebErrorStatus.HostNameNotResolved
                || st == CoreWebView2WebErrorStatus.Disconnected || st == CoreWebView2WebErrorStatus.Timeout || st == CoreWebView2WebErrorStatus.ServerUnreachable
                || st == CoreWebView2WebErrorStatus.ConnectionAborted || st == CoreWebView2WebErrorStatus.ConnectionReset);
            if (noLine) { Offline = true; Ready = false; }
            else { Offline = false; Ready = true; }
            Raise();
        }

        private void OnProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
        {
            try
            {
                if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                {
                    Error = "The page engine stopped.";
                    Raise();
                }
                else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited || e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                {
                    _view.CoreWebView2.Reload();
                }
            }
            catch (Exception) { }
        }

        /// <summary>
        /// Links that want a new tab go to your normal browser. Small sign-in windows (Google and the like) are left
        /// alone so signing in works; another Claude page simply opens here.
        /// </summary>
        private void OnNewWindow(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            try
            {
                string uri = e.Uri ?? "";
                if (uri.Length == 0 || uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return;
                CoreWebView2WindowFeatures f = e.WindowFeatures;
                if (f != null && (f.HasSize || f.HasPosition)) return;
                e.Handled = true;
                if (_isHome(uri)) { _view.CoreWebView2.Navigate(uri); return; }
                Uri u;
                if (Uri.TryCreate(uri, UriKind.Absolute, out u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp))
                    Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception) { }
        }

        private void Raise()
        {
            if (_disposed) return;
            Action h = Changed;
            if (h != null) { try { h(); } catch (Exception) { } }
        }

        public bool CanGoBack { get { return _started && !_disposed && _view.CoreWebView2.CanGoBack; } }

        public void Back() { if (CanGoBack) _view.CoreWebView2.GoBack(); }

        public void Go(string url)
        {
            if (!_started || _disposed) return;
            Offline = false;
            _view.CoreWebView2.Navigate(url);
        }

        public void Reload()
        {
            if (!_started || _disposed) return;
            if (Offline || !Ready) { Offline = false; _view.CoreWebView2.Navigate(string.IsNullOrEmpty(Url) ? _start : Url); }
            else _view.CoreWebView2.Reload();
        }

        /// <summary>Shows the page exactly on the given screen rectangle (physical pixels), without taking the keyboard.</summary>
        public void Place(PxRect r)
        {
            if (_disposed || _hwnd == IntPtr.Zero) return;
            bool moved = r.L != _rect.L || r.T != _rect.T || r.R != _rect.R || r.B != _rect.B;
            if (OnScreen && !moved && _win.IsVisible) return;
            _rest.Stop();
            _rect = r;
            Native.SetWindowPos(_hwnd, IntPtr.Zero, r.L, r.T, r.W, r.H, Native.SWP_NOACTIVATE | Native.SWP_NOZORDER);
            if (!_win.IsVisible) _win.Show();
            if (!OnScreen)
            {
                OnScreen = true;
                try { if (_started) _view.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal; } catch (Exception) { }
            }
        }

        /// <summary>Takes the page off the screen. It keeps its state, and goes to sleep if it stays away.</summary>
        public void Park()
        {
            if (_disposed) return;
            OnScreen = false;
            if (_win.IsVisible && _started) _win.Hide();
            _rest.Stop();
            _rest.Start();
        }

        /// <summary>Unseen for a little while: let the page rest so it costs next to nothing (it wakes when shown).</summary>
        private async void Rest()
        {
            _rest.Stop();
            try
            {
                if (OnScreen || _disposed || !_started) return;
                CoreWebView2 core = _view.CoreWebView2;
                core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
                if (!core.IsSuspended) await core.TrySuspendAsync();
            }
            catch (Exception) { }
        }

        /// <summary>A picture of the page as it is now (PNG); used by the automated screenshots.</summary>
        public async Task<byte[]> CaptureAsync()
        {
            if (!_started || _disposed) return null;
            using (var ms = new MemoryStream())
            {
                await _view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                return ms.ToArray();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            OnScreen = false;
            _rest.Stop();
            try { _view.Dispose(); } catch (Exception) { }
            try { _win.Close(); } catch (Exception) { }
        }
    }
}
