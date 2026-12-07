using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using ForestFocus.Audio;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// One Dynamic-Island-style view of the shared timer, living on ONE display. It is a small window sized to its
    /// content (never fullscreen), never activates or takes keyboard focus, and hides while a fullscreen app is in
    /// front on its display. All islands render the same TimerEngine; each has its own position and dashboard.
    /// </summary>
    internal sealed partial class IslandWindow : Window, IIslandView
    {
        // No transparent margin: the window is exactly the visible capsule, so it never blocks clicks around it
        // (browser tabs, title bars). It is only larger while morphing to/from the card or dashboard.
        private const double M = 0;
        private static readonly Size DashSize = new Size(372, 512);
        // dashboard tabs
        private static readonly string[] TabNames = { "Focus", "Today", "Calendar", "Progress", "Music", "Duet", "Tools", "Game", "Settings" };
        private static readonly string[] TabIcons = { "\uE916", "\uE787", "\uEC92", "\uE9D2", "\uE8D6", "\uE8F2", "\uEC7A", "\uE7FC", "\uE713" };
        public const int TabFocus = 0, TabToday = 1, TabCalendar = 2, TabProgress = 3, TabMusic = 4, TabDuet = 5, TabTools = 6, TabGame = 7, TabSettings = 8;
        // Width of an icon-only tab: 38 while the open name has room. Nine tabs on the 324 wide strip make it narrower,
        // so the open tab keeps TabOpenRoom for "Calendar", "Progress" or "Settings" (the Duet tab's wider strip gives 38 again).
        private const double TabOpenRoom = 94;
        private double TabCell { get { return Math.Min(38, Math.Floor((TabStripWidth - TabOpenRoom) / (TabNames.Length - 1))); } }

        public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register("Radius", typeof(double), typeof(IslandWindow),
            new PropertyMetadata(15.0, (d, e) => ((IslandWindow)d).ApplyRadius()));
        public double Radius { get { return (double)GetValue(RadiusProperty); } set { SetValue(RadiusProperty, value); } }

        private readonly Controller _c;
        private readonly IslandManager _mgr;
        private readonly IslandState _state = new IslandState();
        private DisplayInfo _display;
        private Anchor _anchor;
        private bool _customPlacement;
        private IntPtr _hwnd;
        private bool _allowClose;
        private bool _hiddenForFullscreen, _userOverrideVisible;
        private PxRect _shellPx;
        private Size _shellDip;
        private bool _hasShell;
        private int _morphVersion;
        private IslandMode _shownMode = IslandMode.Pill;
        private bool _shownInSession;
        private string _shownPillDisplay;

        private Grid _host;
        private Border _bgBlack, _bgTheme, _rim;
        private Grid _clip;
        private ScaleTransform _hostScale;
        private Grid _pillView, _cardView, _dashView;

        // compact pill: just a leaf (no text, no idle animation)
        private LeafMark _leaf;
        private ScaleTransform _sproutScale;
        private bool _peeked;             // edge-peek: tucked into a sliver at the top edge

        // volume: scrolling on the small island changes the PC volume and shows a liquid level across the capsule
        private Border _volFill;
        private DispatcherTimer _volTimer;
        private static readonly Color VolGreen = Color.FromRgb(0x2B, 0xFF, 0x7A);
        private DateTime _morphEndsUtc = DateTime.MinValue;

        // card
        private Ring _cardRing;
        private Ellipse _cardHalo;
        private TextBlock _cardBig, _cardBigSub, _cardGlyph, _cardTitle, _cardSub, _cardEnc;
        private StackPanel _cardButtons, _cardStack;
        private Plant _cardPlant;
        private Button _cardPause;
        private Size _cardSize = new Size(300, 300);

        // dashboard
        private Grid _dashHeader;
        private Plant _plant;
        private TextBlock _dashSubtitle;
        private string _dashSubtitleExtra;
        private Border _tabIndicator;
        private Canvas _tabCanvas;
        private TextBlock[] _tabLabels;
        private System.Windows.Shapes.Ellipse[] _tabDots;   // the small gold "look here" dot on a tab's icon (see TabAttention)
        private string[] _tabWhy;                           // why it shows (null = no dot)
        private Grid[] _panels;
        private RadioButton[] _tabButtons;
        private int _tab;
        private Ring _focusRing;
        private TextBlock _focusLabel, _focusClock, _focusNext, _focusToday, _primaryIcon, _primaryText;
        private Button _btnBreak, _btnReset, _btnSkip, _btnEnd, _primaryBtn;
        private TextBlock _todayBig, _todayGoalText, _todayNote, _tBreaks, _tIntervals, _tSession, _tLongest;
        private Border _goalFill;
        private Grid _goalTrack;
        private TextBlock _pWeek, _pMonth, _pAll, _pBreaks, _pLongest, _pSessions;
        private BarChart _chart;
        private Border _settingsHost;

        // input
        private bool _mouseDown, _dragging;
        private Native.POINT _downCursor;
        private Anchor _downAnchor;
        private DateTime _mouseLeftUtc = DateTime.UtcNow;
        private DateTime _lastSlowRefreshUtc = DateTime.MinValue;

        public IslandWindow(Controller c, IslandManager mgr, DisplayInfo display)
        {
            _c = c;
            _mgr = mgr;
            _display = display;
            Title = "Forest Focus";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Manual;
            Focusable = false;
            UseLayoutRounding = true;
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            // place the (not yet shown) window on its display right away so WPF creates it at that display's DPI
            Left = display.Bounds.L / display.Scale;
            Top = display.Bounds.T / display.Scale;
            Width = 80;
            Height = 40;

            BuildShell();
            BuildPill();
            BuildCard();
            BuildDash();
            BuildShelfDrop();
            ShowView(_pillView);
            ApplyThemeBrushes();

            SourceInitialized += OnSourceInitialized;
            DpiChanged += (s, e) => Dispatcher.BeginInvoke(new Action(() => { _hasShell = false; ApplyMode(false); }));
            MouseEnter += (s, e) => { _mouseLeftUtc = DateTime.MaxValue; };
            MouseLeave += (s, e) => { _mouseLeftUtc = DateTime.UtcNow; };
        }

        // =====================================================================================
        // IIslandView
        // =====================================================================================

        public string DisplayKey { get { return _display.Key; } }
        public IslandState State { get { return _state; } }
        public DisplayInfo Display { get { return _display; } }
        public bool HiddenForFullscreen { get { return _hiddenForFullscreen && !_userOverrideVisible; } }
        public bool IsDashOpen { get { return _state.Mode == IslandMode.Dash; } }
        public PxRect WindowPx { get { Native.RECT r; Native.GetWindowRect(_hwnd, out r); int o = _c.Offscreen ? Controller.OffscreenShift : 0; return new PxRect(r.Left - o, r.Top, r.Right - o, r.Bottom); } }
        public IntPtr Handle { get { return _hwnd; } }

        public void ShowBreak()
        {
            _cardGlyph.Visibility = Visibility.Collapsed;
            _cardPlant.Visibility = Visibility.Collapsed;
            _cardBig.Visibility = Visibility.Visible;
            _cardBigSub.Visibility = Visibility.Visible;
            _cardButtons.Visibility = Visibility.Visible;
            _cardRing.SetResourceReference(Ring.FillProperty, "RingBrush");
            _cardTitle.Text = "A little rest for your eyes \U0001F33F";
            _cardSub.Text = "Look 20 feet away.";
            string enc = _c.Hub.BreakEncouragement;
            _cardEnc.Text = enc ?? "";
            _cardEnc.Visibility = string.IsNullOrEmpty(enc) ? Visibility.Collapsed : Visibility.Visible;
            NoteCardParts();
            _cardSize = MeasureCard();
            _state.ShowBreak();
            CardLineFor(0);
            ApplyMode(true);
            StartHalo();
        }

        public void ShowMessage(CardKind kind, string title, string sub, double seconds)
        {
            _cardBig.Visibility = Visibility.Collapsed;
            _cardBigSub.Visibility = Visibility.Collapsed;
            _cardButtons.Visibility = Visibility.Collapsed;
            _cardEnc.Visibility = Visibility.Collapsed;
            _cardGlyph.Visibility = kind == CardKind.Closing ? Visibility.Collapsed : Visibility.Visible;
            _cardPlant.Visibility = kind == CardKind.Closing ? Visibility.Visible : Visibility.Collapsed;
            _cardGlyph.Text = kind == CardKind.Done ? "\uE73E" : "\uE734";
            _cardGlyph.SetResourceReference(TextBlock.ForegroundProperty, kind == CardKind.Milestone ? "Gold" : "Sage");
            _cardRing.SetResourceReference(Ring.FillProperty, kind == CardKind.Milestone ? "GoldRingBrush" : "RingBrush");
            _cardRing.Progress = 1;
            _cardTitle.Text = title;
            _cardSub.Text = sub;
            NoteCardParts();
            _cardSize = MeasureCard();
            _state.ShowMessage(kind, DateTime.UtcNow.AddSeconds(seconds));
            CardLineFor(seconds);
            StopHalo();
            ApplyMode(true);
            Bounce();
        }

        public void EndBreakCard()
        {
            if (_state.Mode == IslandMode.Card && _state.CardIsBreak && _state.EndCard()) { StopHalo(); ApplyMode(true); }
        }

        // =====================================================================================
        // Win32 setup and placement
        // =====================================================================================

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
            ex |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
            ex &= ~Native.WS_EX_APPWINDOW;
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex);
            HwndSource src = HwndSource.FromHwnd(_hwnd);
            if (src != null) src.AddHook(WndProc);
            InitAnchor();
            ApplyMode(false);
            DisplayPlacement p;
            if (_c.Settings.Displays.TryGetValue(_display.Key, out p) && p.Expanded && !_c.Settings.AutoCollapse)
                Dispatcher.BeginInvoke(new Action(OpenDash));
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;
            if (msg == WM_MOUSEACTIVATE)
            {
                handled = true;
                return new IntPtr(MA_NOACTIVATE); // clicks work, but the window never takes focus
            }
            return IntPtr.Zero;
        }

        /// <summary>Saved per-display position if the user placed it; otherwise beside HeyClicky / top centre.</summary>
        private void InitAnchor()
        {
            DisplayPlacement p;
            if (_c.Settings.Displays.TryGetValue(_display.Key, out p) && p.Custom)
            {
                _customPlacement = true;
                _anchor = IslandLayout.ClampAnchor(_display, IslandLayout.FromPlacement(_display, p), PillSize().Width, PillSize().Height);
                return;
            }
            _customPlacement = false;
            PxRect? island = _mgr.IslandFor(_display);
            if (!island.HasValue && p != null && _mgr.HeyClickyOn(_display))
            {
                // HeyClicky is here but its island could not be identified right now: keep the last good position (no drift)
                _anchor = IslandLayout.ClampAnchor(_display, IslandLayout.FromPlacement(_display, p), PillSize().Width, PillSize().Height);
                return;
            }
            if (!island.HasValue && _mgr.NotchRectFor(_display).HasValue)
            {
                // HeyClicky is on this display but its island can't be identified: stay clear of its whole notch area
                _anchor = IslandLayout.ClearOfNotchAnchor(_display, _mgr.NotchRectFor(_display).Value);
                return; // not saved: a later successful detection will move it right beside the island
            }
            _anchor = IslandLayout.DefaultAnchor(_display, island, PillHeight);
            SavePlacement(false);
        }

        /// <summary>The display changed (resolution, scale, position) or HeyClicky moved: re-place without animation.</summary>
        public void UpdateDisplay(DisplayInfo d)
        {
            _display = d;
            if (_hwnd == IntPtr.Zero) return;
            InitAnchor();
            _hasShell = false;
            ApplyMode(false);
        }

        public void PlaceBesideHeyClicky()
        {
            DisplayPlacement keep = Placement();
            if (keep != null) keep.Custom = false; // automatic placement again; a saved home is kept
            _customPlacement = false;
            _mgr.ReprobeHeyClicky();
            PxRect? isl = _mgr.IslandFor(_display);
            PxRect? notch = _mgr.NotchRectFor(_display);
            _anchor = !isl.HasValue && notch.HasValue ? IslandLayout.ClearOfNotchAnchor(_display, notch.Value) : IslandLayout.DefaultAnchor(_display, isl, PillHeight);
            if (isl.HasValue || !notch.HasValue) SavePlacement(false);
            _hasShell = false;
            ApplyMode(false);
        }

        private void SavePlacement(bool custom)
        {
            DisplayPlacement p = IslandLayout.ToPlacement(_display, _anchor, custom);
            DisplayPlacement old;
            if (_c.Settings.Displays.TryGetValue(_display.Key, out old))
            {
                p.Expanded = old.Expanded;
                p.HasHome = old.HasHome; p.HomeOffsetX = old.HomeOffsetX; p.HomeOffsetY = old.HomeOffsetY; p.HomeAlign = old.HomeAlign;
            }
            _c.Settings.Displays[_display.Key] = p;
            _c.SaveSettings();
        }

        private void SaveExpanded(bool expanded)
        {
            DisplayPlacement p;
            if (!_c.Settings.Displays.TryGetValue(_display.Key, out p)) { p = IslandLayout.ToPlacement(_display, _anchor, _customPlacement); _c.Settings.Displays[_display.Key] = p; }
            if (p.Expanded == expanded) return;
            p.Expanded = expanded;
            _c.SaveSettings();
        }

        private PxRect? Avoid { get { PxRect? i = _mgr.IslandFor(_display); return i.HasValue ? i : (_customPlacement ? null : _mgr.NotchRectFor(_display)); } }

        private void SetWindowPx(PxRect r)
        {
            if (_hwnd == IntPtr.Zero) return;
            IntPtr below = _mgr.ZOrderBelow(_display);
            uint flags = Native.SWP_NOACTIVATE | (below == IntPtr.Zero ? Native.SWP_NOZORDER : 0);
            Native.SetWindowPos(_hwnd, below, r.L + (_c.Offscreen ? Controller.OffscreenShift : 0), r.T, r.W, r.H, flags);
        }

        /// <summary>Keep this island just beneath HeyClicky in the always-on-top band so HeyClicky is never covered.</summary>
        public void ReassertZOrder()
        {
            IntPtr below = _mgr.ZOrderBelow(_display);
            if (_hwnd != IntPtr.Zero && below != IntPtr.Zero && IsVisible)
                Native.SetWindowPos(_hwnd, below, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        public void SetHiddenForFullscreen(bool hidden)
        {
            if (hidden == _hiddenForFullscreen) return;
            _hiddenForFullscreen = hidden;
            if (hidden && !_userOverrideVisible)
            {
                Topmost = false;
                Visibility = Visibility.Hidden;
            }
            else if (!hidden)
            {
                _userOverrideVisible = false;
                Visibility = Visibility.Visible; // ShowActivated=false + WS_EX_NOACTIVATE: never takes focus
                Topmost = true;
                _hasShell = false;
                ApplyMode(false);
            }
            SyncPane();
        }

        public void CloseForExit()
        {
            DisposeExtras();
            _allowClose = true;
            Close();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (!_allowClose) { e.Cancel = true; return; }
            base.OnClosing(e);
        }

        // =====================================================================================
        // UI helpers
        // =====================================================================================

        private static TextBlock Text(string text, double size, string brushKey, FontWeight weight, string fontKey)
        {
            var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.NoWrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            t.SetResourceReference(TextBlock.FontFamilyProperty, fontKey ?? "UiFont");
            return t;
        }

        private static TextBlock Num(double size, string brushKey, FontWeight weight)
        {
            TextBlock t = Text("", size, brushKey, weight, "DisplayFont");
            Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            return t;
        }

        private static TextBlock Glyph(string glyph, double size, string brushKey)
        {
            TextBlock t = Text(glyph, size, brushKey, FontWeights.Normal, "IconFont");
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        private static Button Btn(string styleKey, object content, string tip, RoutedEventHandler click)
        {
            var b = new Button { Content = content };
            b.SetResourceReference(StyleProperty, styleKey);
            if (tip != null) { b.ToolTip = tip; System.Windows.Automation.AutomationProperties.SetName(b, tip); }
            b.Click += click;
            return b;
        }

        private static Border Tile(string label, out TextBlock value)
        {
            var b = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 10, 14, 11), BorderThickness = new Thickness(1) };
            b.SetResourceReference(Border.BackgroundProperty, "Surface");
            b.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            var sp = new StackPanel();
            value = Num(19, "Cream", FontWeights.SemiBold);
            TextBlock l = Text(label, 11.5, "Muted", FontWeights.Normal, null);
            l.TextWrapping = TextWrapping.Wrap;
            sp.Children.Add(value);
            sp.Children.Add(l);
            b.Child = sp;
            return b;
        }

        private static Grid Columns(params UIElement[] items)
        {
            var g = new Grid();
            for (int i = 0; i < items.Length; i++)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var fe = items[i] as FrameworkElement;
                if (fe != null) fe.Margin = new Thickness(i == 0 ? 0 : 5, 0, i == items.Length - 1 ? 0 : 5, 0);
                Grid.SetColumn(items[i], i);
                g.Children.Add(items[i]);
            }
            return g;
        }

        private bool Reduced { get { return _c.ReducedMotion; } }

        // =====================================================================================
        // Shell: near-black capsule that morphs into the card / dashboard
        // =====================================================================================

        private void BuildShell()
        {
            var root = new Grid();
            _host = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(M) };
            _hostScale = new ScaleTransform(1, 1);
            _host.RenderTransformOrigin = new Point(0.5, 0.5);
            _host.RenderTransform = _hostScale;

            _bgBlack = new Border { SnapsToDevicePixels = false };
            _bgBlack.SetResourceReference(Border.BackgroundProperty, "IslandBrush");
            _bgTheme = new Border { Opacity = 0, SnapsToDevicePixels = false };
            _bgTheme.SetResourceReference(Border.BackgroundProperty, "ShellBrush");
            _rim = new Border { BorderThickness = new Thickness(1), IsHitTestVisible = false, SnapsToDevicePixels = false };
            _rim.SetResourceReference(Border.BorderBrushProperty, "IslandRim");
            _clip = new Grid();
            _clip.SizeChanged += (s, e) => ApplyRadius();
            _host.Children.Add(_bgBlack);
            _host.Children.Add(_bgTheme);
            _host.Children.Add(_clip);
            _host.Children.Add(_rim);

            _host.PreviewMouseLeftButtonDown += OnHostMouseDown;
            _host.PreviewMouseMove += OnHostMouseMove;
            _host.PreviewMouseLeftButtonUp += OnHostMouseUp;
            _host.LostMouseCapture += (s, e) => { _mouseDown = false; _dragging = false; };
            _host.MouseEnter += (s, e) => { if (_state.Mode == IslandMode.Pill) { Hover(true); if (_peeked) { _peeked = false; ApplyMode(true); } } };
            _host.MouseLeave += (s, e) => Hover(false);
            _host.PreviewMouseRightButtonDown += (s, e) => { if (_state.Mode == IslandMode.Pill) e.Handled = true; };
            _host.PreviewMouseRightButtonUp += OnHostRightClick;
            _host.Cursor = Cursors.Hand;

            root.Children.Add(_host);
            Content = root;
            ApplyRadius();
        }

        private void ApplyRadius()
        {
            if (_bgBlack == null) return;
            double r = Radius;
            var cr = new CornerRadius(r);
            _bgBlack.CornerRadius = cr;
            _bgTheme.CornerRadius = cr;
            _rim.CornerRadius = cr;
            double w = _clip.ActualWidth, h = _clip.ActualHeight;
            double rr = Math.Min(r, Math.Min(w, h) / 2);
            _clip.Clip = new RectangleGeometry(new Rect(0, 0, w, h), rr, rr);
        }

        /// <summary>Hover feedback without growing the window: the capsule just lightens a touch.</summary>
        private void Hover(bool on)
        {
            _bgBlack.SetResourceReference(Border.BackgroundProperty, on && _state.Mode == IslandMode.Pill ? "IslandHover" : "IslandBrush");
        }

        private double PillHeight { get { return CompactIsland.HeightDip(_display.Scale); } }

        /// <summary>Compact island size: fixed PHYSICAL pixels (like HeyClicky), expressed in DIPs for this display.</summary>
        private Size PillSize()
        {
            double w = CompactIsland.WidthDip(_display.Scale), h = CompactIsland.HeightDip(_display.Scale);
            return new Size(w, h);
        }


        private Size SizeOf(IslandMode m)
        {
            if (m == IslandMode.Pill) return ShelfPillSize(PillShownSize());
            if (m == IslandMode.Card) return _cardSize;
            return DashNow();
        }

        private Grid ViewOf(IslandMode m) { return m == IslandMode.Pill ? _pillView : (m == IslandMode.Card ? _cardView : _dashView); }

        private void ShowView(Grid v)
        {
            foreach (Grid g in new[] { _pillView, _cardView, _dashView })
            {
                g.BeginAnimation(OpacityProperty, null);
                g.Opacity = g == v ? 1 : 0;
                g.Visibility = g == v ? Visibility.Visible : Visibility.Collapsed;
                g.IsHitTestVisible = g == v;
            }
        }

        private static PxRect Union(PxRect a, PxRect b) { return new PxRect(Math.Min(a.L, b.L), Math.Min(a.T, b.T), Math.Max(a.R, b.R), Math.Max(a.B, b.B)); }

        /// <summary>
        /// Brings the window to the current state's mode/size. The capsule morphs (size, position, corner radius,
        /// background) with a restrained spring; content cross-fades. Nothing renders while idle.
        /// </summary>
        private void ApplyMode(bool animate)
        {
            if (_hwnd == IntPtr.Zero) return;
            IslandMode mode = _state.Mode;
            if (mode == IslandMode.Dash) FitDash();
            Size target = SizeOf(mode);
            PxRect to = IslandLayout.ShellRect(_display, _anchor, target.Width, target.Height, Avoid);
            double s = _display.Scale;
            if (mode != IslandMode.Pill || !_c.Settings.EdgePeek) _peeked = false;
            bool peek = mode == IslandMode.Pill && _peeked;
            if (peek)
            {
                to = CompactIsland.PeekRect(_display, to);
                target = new Size(to.W / s, to.H / s);
            }
            if (_leaf != null) _leaf.Visibility = peek ? Visibility.Hidden : Visibility.Visible;
            Grid oldView = ViewOf(_shownMode), newView = ViewOf(mode);
            bool modeChanged = mode != _shownMode;
            if (modeChanged && (mode == IslandMode.Dash || _shownMode == IslandMode.Dash)) SaveExpanded(mode == IslandMode.Dash);
            _shownMode = mode;
            _shownInSession = _c.Engine.InSession;
            _shownPillDisplay = _c.Settings.PillDisplay;
            if (mode != IslandMode.Pill) Hover(false);
            _host.Cursor = mode == IslandMode.Pill ? Cursors.Hand : Cursors.Arrow;
            double radius = mode == IslandMode.Pill ? target.Height / 2 : (mode == IslandMode.Card ? 32 : 30);
            double themeOpacity = mode == IslandMode.Dash ? 1 : 0;
            UpdateTitle();
            if (modeChanged) OnModeChanged(mode);
            int version = ++_morphVersion;

            bool same = _hasShell && to.L == _shellPx.L && to.T == _shellPx.T && to.R == _shellPx.R && to.B == _shellPx.B && !modeChanged;
            if (same) return;
            bool liquidWasRunning = StopLiquid();
            _morphEndsUtc = DateTime.UtcNow;

            if (!animate || Reduced || !_hasShell || !IsVisible)
            {
                _host.BeginAnimation(WidthProperty, null);
                _host.BeginAnimation(HeightProperty, null);
                _host.BeginAnimation(MarginProperty, null);
                BeginAnimation(RadiusProperty, null);
                _bgTheme.BeginAnimation(OpacityProperty, null);
                _host.Width = target.Width;
                _host.Height = target.Height;
                _host.Margin = new Thickness(M);
                Radius = radius;
                _bgTheme.Opacity = themeOpacity;
                SetWindowPx(IslandLayout.WindowRect(to, M, s));
                ShowView(newView);
                _shellPx = to;
                _shellDip = target;
                _hasShell = true;
                Refresh();
                return;
            }

            if (_c.Settings.LiquidMotion)
            {
                StartLiquid(liquidWasRunning, target, to, radius, themeOpacity, version, oldView, newView); // IslandWindow.Liquid.cs
                Refresh();
                return;
            }

            PxRect from = _shellPx;
            Size fromDip = new Size(_host.ActualWidth > 0 ? _host.ActualWidth : _shellDip.Width, _host.ActualHeight > 0 ? _host.ActualHeight : _shellDip.Height);
            PxRect win = IslandLayout.WindowRect(Union(from, to), M, s);
            SetWindowPx(win);
            var mFrom = new Thickness(_host.Margin.Left, _host.Margin.Top, 0, 0);
            if (_host.HasAnimatedProperties == false) mFrom = new Thickness((from.L - win.L) / s, (from.T - win.T) / s, 0, 0);
            else mFrom = new Thickness((from.L - win.L) / s, (from.T - win.T) / s, 0, 0);
            var mTo = new Thickness((to.L - win.L) / s, (to.T - win.T) / s, 0, 0);

            bool growing = target.Width * target.Height >= fromDip.Width * fromDip.Height;
            TimeSpan dur = TimeSpan.FromMilliseconds(growing ? 480 : 320);
            _morphEndsUtc = DateTime.UtcNow + dur + TimeSpan.FromMilliseconds(150);
            IEasingFunction ease = growing ? (IEasingFunction)new SpringEase() : new CubicEase { EasingMode = EasingMode.EaseInOut };
            var aw = new DoubleAnimation(fromDip.Width, target.Width, dur) { EasingFunction = ease };
            var ah = new DoubleAnimation(fromDip.Height, target.Height, dur) { EasingFunction = ease };
            var am = new ThicknessAnimation(mFrom, mTo, dur) { EasingFunction = ease };
            var ar = new DoubleAnimation(Radius, radius, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            ah.Completed += (sn, ev) =>
            {
                if (version != _morphVersion) return;
                _host.BeginAnimation(WidthProperty, null);
                _host.BeginAnimation(HeightProperty, null);
                _host.BeginAnimation(MarginProperty, null);
                _host.Width = target.Width;
                _host.Height = target.Height;
                _host.Margin = new Thickness(M);
                SetWindowPx(IslandLayout.WindowRect(to, M, s));
            };
            _host.BeginAnimation(WidthProperty, aw);
            _host.BeginAnimation(HeightProperty, ah);
            _host.BeginAnimation(MarginProperty, am);
            BeginAnimation(RadiusProperty, ar);
            _bgTheme.BeginAnimation(OpacityProperty, new DoubleAnimation(themeOpacity, TimeSpan.FromMilliseconds(growing ? 360 : 220)));
            _shellPx = to;
            _shellDip = target;

            if (oldView != newView)
            {
                oldView.IsHitTestVisible = false;
                var fo = new DoubleAnimation(0, TimeSpan.FromMilliseconds(110));
                fo.Completed += (sn, ev) => { if (ViewOf(_shownMode) != oldView) oldView.Visibility = Visibility.Collapsed; };
                oldView.BeginAnimation(OpacityProperty, fo);
                newView.Visibility = Visibility.Visible;
                newView.IsHitTestVisible = true;
                TimeSpan delay = TimeSpan.FromMilliseconds(growing ? 130 : 60);
                newView.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = delay });
                var tt = new TranslateTransform(0, growing ? 8 : -3);
                newView.RenderTransform = tt;
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(320)) { BeginTime = delay, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
            Refresh();
        }

        private void UpdateTitle()
        {
            // Never shown (no chrome/taskbar entry); doubles as a read-only probe for the automated UI tests.
            Title = "Forest Focus|mode=" + _state.Mode + "|phase=" + _c.Engine.Phase + (_c.Engine.IsPaused ? "|paused" : "") + (_peeked ? "|peek" : "") + "|display=" + _display.Name;
        }

        // =====================================================================================
        // Pill
        // =====================================================================================

        private void BuildPill()
        {
            _pillView = new Grid();
            // The leaf fills ~64 % of the capsule height; the capsule is ~1.6 x as wide as tall.
            _leaf = new LeafMark { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5), IsHitTestVisible = false };
            _sproutScale = new ScaleTransform(1, 1);
            _leaf.RenderTransform = _sproutScale;
            BuildPillExtras();
            _pillView.Children.Add(_leaf);
            _pillView.SizeChanged += (s, e) => { double d = Math.Max(4, e.NewSize.Height * 0.66); _leaf.Width = d; _leaf.Height = d; };
            System.Windows.Automation.AutomationProperties.SetName(_pillView, "Forest Focus");
            _clip.Children.Add(_pillView);
        }

        // ---------------------------------------------------------------- island extras: volume wheel, music
        private ScaleTransform _lfScale;
        private RotateTransform _lfSway;
        private bool _swaying;

        private void BuildPillExtras()
        {
            // volume: a liquid level across the whole capsule (behind the leaf)
            _volFill = new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Opacity = 0, IsHitTestVisible = false,
                Background = new LinearGradientBrush(Color.FromArgb(0x10, 0x2B, 0xFF, 0x7A), Color.FromArgb(0x60, 0x2B, 0xFF, 0x7A), 0),
                BorderBrush = new SolidColorBrush(VolGreen), BorderThickness = new Thickness(0, 0, 1.5, 0) };
            _pillView.Children.Add(_volFill);
            _volTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
            _volTimer.Tick += (s, e) => { _volTimer.Stop(); EndVolume(); };
            _host.PreviewMouseDown += (s, e) =>
            {
                // middle click on the small island: play / pause whatever is playing
                if (e.ChangedButton != MouseButton.Middle || _state.Mode != IslandMode.Pill || !_c.Settings.PillVolumeWheel) return;
                e.Handled = true;
                _c.Media.PlayPause();
            };
            _host.PreviewMouseWheel += (s, e) =>
            {
                if (_state.Mode != IslandMode.Pill || !_c.Settings.PillVolumeWheel) return;
                e.Handled = true;
                bool muted;
                double level = _c.Volume.Nudge(e.Delta, out muted);
                if (level >= 0) foreach (IslandWindow w in _mgr.Windows) w.ShowVolume(level, muted);
            };
            EnsureLeafFx();
        }

        // The sprout itself shows what is going on: it pops when the volume changes and sways gently while music
        // plays. At rest it is exactly the plain Forest Focus leaf, with nothing animating.
        private void EnsureLeafFx()
        {
            if (_lfScale != null) return;
            _lfScale = new ScaleTransform(1, 1);
            _lfSway = new RotateTransform(0);
            var g = new TransformGroup();
            g.Children.Add(_sproutScale);
            g.Children.Add(_lfScale);
            g.Children.Add(_lfSway);
            _leaf.RenderTransform = g;
            _leaf.SizeChanged += (s, e) => { _lfSway.CenterX = e.NewSize.Width / 2; _lfSway.CenterY = e.NewSize.Height * 0.92; };  // sway from the stem
            _lfSway.CenterX = _leaf.ActualWidth / 2; _lfSway.CenterY = _leaf.ActualHeight * 0.92;
        }

        /// <summary>The PC volume was changed from an island: liquid level across the pill and the sprout pops.</summary>
        public void ShowVolume(double level, bool muted)
        {
            if (_state.Mode != IslandMode.Pill || !IsVisible) return;
            EnsureLeafFx();
            muted = muted || level <= 0;
            double full = _pillView.ActualWidth > 0 ? _pillView.ActualWidth : PillSize().Width;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _volFill.BorderBrush = new SolidColorBrush(muted ? Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF) : VolGreen);
            _volFill.BeginAnimation(WidthProperty, new DoubleAnimation(full * level, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            _volFill.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)));
            var pop = new DoubleAnimation(1.22, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease };
            _lfScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            _lfScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            _volTimer.Stop(); _volTimer.Start();
        }

        private void EndVolume()
        {
            _volFill.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)));
        }

        /// <summary>
        /// While music plays the sprout sways with its loudness (optional; never while idle, in a game or with reduced
        /// motion), and the music looks of the small island follow the song: IslandWindow.Pill.cs.
        /// </summary>
        private void UpdateSway()
        {
            UpdatePillMusic();
        }

        /// <summary>Small spring "grow" of the leaf on state changes only (skipped with reduced motion; never while idle).</summary>
        public void Bounce()
        {
            if (Reduced || !IsVisible) return;
            var a = new DoubleAnimation(0.72, 1, TimeSpan.FromMilliseconds(560)) { EasingFunction = new SpringEase() };
            _sproutScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            _sproutScale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        // =====================================================================================
        // Eye-break / message card
        // =====================================================================================

        private void BuildCard()
        {
            _cardView = new Grid { VerticalAlignment = VerticalAlignment.Top, Width = 300 };
            var sp = new StackPanel { Margin = new Thickness(22, 24, 22, 22), HorizontalAlignment = HorizontalAlignment.Center };
            _cardStack = sp;
            var ringGrid = new Grid { Width = 128, Height = 128, HorizontalAlignment = HorizontalAlignment.Center };
            var halo = new RadialGradientBrush();
            halo.GradientStops.Add(new GradientStop(Color.FromArgb(0x55, 0xA7, 0xD3, 0x9F), 0.55));
            halo.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xA7, 0xD3, 0x9F), 1.0));
            halo.Freeze();
            _cardHalo = new Ellipse { Width = 150, Height = 150, Fill = halo, Opacity = 0, Margin = new Thickness(-11), IsHitTestVisible = false };
            ringGrid.Children.Add(_cardHalo);
            _cardRing = new Ring { Thickness = 6 };
            _cardRing.SetResourceReference(Ring.FillProperty, "RingBrush");
            _cardRing.SetResourceReference(Ring.TrackProperty, "IslandTrack");
            ringGrid.Children.Add(_cardRing);
            var center = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _cardBig = Num(42, "PillText", FontWeights.Light);
            _cardBig.HorizontalAlignment = HorizontalAlignment.Center;
            _cardBigSub = Text("seconds", 11, "IslandMuted", FontWeights.Normal, null);
            _cardBigSub.HorizontalAlignment = HorizontalAlignment.Center;
            _cardBigSub.Margin = new Thickness(0, -4, 0, 0);
            _cardGlyph = Glyph("", 34, "Sage");
            _cardGlyph.HorizontalAlignment = HorizontalAlignment.Center;
            _cardPlant = new Plant { Width = 52, Height = 52, Growth = 0.75, Bloom = true, Visibility = Visibility.Collapsed };
            center.Children.Add(_cardPlant);
            center.Children.Add(_cardGlyph);
            center.Children.Add(_cardBig);
            center.Children.Add(_cardBigSub);
            ringGrid.Children.Add(center);
            sp.Children.Add(ringGrid);

            _cardEnc = Text("", 12, "Gold", FontWeights.Normal, null);
            _cardEnc.HorizontalAlignment = HorizontalAlignment.Center;
            _cardEnc.Margin = new Thickness(0, 14, 0, 0);
            _cardTitle = Text("", 16.5, "IslandText", FontWeights.SemiBold, null);
            _cardTitle.TextWrapping = TextWrapping.Wrap;
            _cardTitle.TextAlignment = TextAlignment.Center;
            _cardTitle.Margin = new Thickness(0, 12, 0, 0);
            _cardSub = Text("", 13, "IslandMuted", FontWeights.Normal, null);
            _cardSub.TextWrapping = TextWrapping.Wrap;
            _cardSub.TextAlignment = TextAlignment.Center;
            _cardSub.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(_cardEnc);
            sp.Children.Add(_cardTitle);
            sp.Children.Add(_cardSub);

            _cardButtons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
            _cardPause = Btn("Soft", "Pause", "Pause the eye break", (s, e) => _c.PrimaryAction());
            _cardPause.Margin = new Thickness(0, 0, 8, 0);
            Button skip = Btn("Soft", "Skip", "Skip this eye break", (s, e) => _c.SkipBreak());
            foreach (Button b in new[] { _cardPause, skip })
            {
                b.SetResourceReference(BackgroundProperty, "IslandSurface");
                b.SetResourceReference(ForegroundProperty, "IslandText");
                _cardButtons.Children.Add(b);
            }
            sp.Children.Add(_cardButtons);
            AddNoteButtons(sp);
            _cardView.Children.Add(sp);
            AddCardLine();
            _clip.Children.Add(_cardView);
        }

        private Size MeasureCard()
        {
            _cardStack.Measure(new Size(300, double.PositiveInfinity));
            return new Size(300, Math.Ceiling(_cardStack.DesiredSize.Height));
        }

        /// <summary>Gentle green "breathing" glow behind the countdown, only while the break card is up.</summary>
        private void StartHalo()
        {
            if (Reduced) { _cardHalo.Opacity = 0.45; return; }
            var a = new DoubleAnimation(0.2, 0.7, TimeSpan.FromMilliseconds(2400)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            Timeline.SetDesiredFrameRate(a, 24);
            _cardHalo.BeginAnimation(OpacityProperty, a);
        }

        private void StopHalo()
        {
            _cardHalo.BeginAnimation(OpacityProperty, null);
            _cardHalo.Opacity = 0;
        }

        // =====================================================================================
        // Dashboard
        // =====================================================================================

        private void BuildDash()
        {
            _dashView = new Grid { Width = DashSize.Width, Height = DashSize.Height, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
            var g = new Grid { Margin = new Thickness(20, 14, 20, 18) };
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _dashHeader = new Grid { Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
            _dashHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _dashHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _dashHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _plant = new Plant { Width = 40, Height = 40, Margin = new Thickness(-4, 0, 8, 0) };
            _dashHeader.Children.Add(_plant);
            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titles.Children.Add(Text("Forest Focus", 16, "Cream", FontWeights.SemiBold, "DisplayFont"));
            _dashSubtitle = Text("", 12, "Muted", FontWeights.Normal, null);
            _dashSubtitle.TextTrimming = TextTrimming.CharacterEllipsis;
            titles.Children.Add(_dashSubtitle);
            Grid.SetColumn(titles, 1);
            _dashHeader.Children.Add(titles);
            Button collapse = Btn("Bare", "\uE70E", "Collapse", (s, e) => Collapse());
            collapse.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(collapse, 2);
            _dashHeader.Children.Add(collapse);
            AddDashPins(collapse);
            g.Children.Add(_dashHeader);

            var tabsBorder = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(3), Margin = new Thickness(0, 12, 0, 0), BorderThickness = new Thickness(1) };
            tabsBorder.SetResourceReference(Border.BackgroundProperty, "Surface");
            tabsBorder.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            Grid.SetRow(tabsBorder, 1);
            _tabCanvas = new Canvas { Width = TabStripWidth, Height = 30, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left };
            _tabIndicator = new Border { CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1), Height = 30 };
            _tabIndicator.SetResourceReference(Border.BackgroundProperty, "SurfaceHover");
            _tabIndicator.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            _tabCanvas.Children.Add(_tabIndicator);
            _tabButtons = new RadioButton[TabNames.Length];
            _tabLabels = new TextBlock[TabNames.Length];
            _tabDots = new System.Windows.Shapes.Ellipse[TabNames.Length];
            _tabWhy = new string[TabNames.Length];
            string group = "tabs" + Guid.NewGuid().ToString("N");
            for (int i = 0; i < TabNames.Length; i++)
            {
                int idx = i;
                var tabContent = new StackPanel { Orientation = Orientation.Horizontal };
                var icon = new TextBlock { Text = TabIcons[i], FontSize = 14, FontWeight = FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
                icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
                var label = new TextBlock { Text = TabNames[i], Margin = new Thickness(7, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center,
                    Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed };
                var dot = new System.Windows.Shapes.Ellipse { Width = 5, Height = 5, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -1, -5, 0), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
                dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Gold");
                var iconBox = new Grid { VerticalAlignment = VerticalAlignment.Center };
                iconBox.Children.Add(icon);
                iconBox.Children.Add(dot);
                _tabDots[i] = dot;
                tabContent.Children.Add(iconBox);
                tabContent.Children.Add(label);
                var rb = new RadioButton { Content = tabContent, GroupName = group, IsChecked = i == 0, Height = 30, ClipToBounds = true, ToolTip = TabNames[i] };
                rb.SetResourceReference(StyleProperty, "Tab");
                System.Windows.Automation.AutomationProperties.SetName(rb, TabNames[i]);
                rb.Checked += (s, e) => SelectTab(idx);
                _tabCanvas.Children.Add(rb);
                _tabButtons[i] = rb;
                _tabLabels[i] = label;
            }
            LayoutTabs(0, false);
            tabsBorder.Child = _tabCanvas;
            g.Children.Add(tabsBorder);

            var content = new Grid { Margin = new Thickness(0, 16, 0, 0) };
            Grid.SetRow(content, 2);
            _panels = new[] { BuildFocusPanel(), BuildTodayPanel(), BuildCalendarTab(), BuildProgressPanel(), BuildMusicPanel(), BuildDuetPanel(), BuildToolsPanel(), BuildGameTab(), BuildSettingsPanel() };
            for (int i = 0; i < _panels.Length; i++)
            {
                _panels[i].Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
                content.Children.Add(_panels[i]);
            }
            g.Children.Add(content);
            _dashView.Children.Add(g);
            _clip.Children.Add(_dashView);
        }

        private void SelectTab(int idx)
        {
            if (_panels == null || idx == _tab) return;
            Grid oldP = _panels[_tab], newP = _panels[idx];
            int dir = idx > _tab ? 1 : -1;
            int was = _tab;
            _tab = idx;
            _lastSlowRefreshUtc = DateTime.MinValue;
            if (idx == TabSettings) FillSettings(); // always show the current shared settings (another display may have changed them)
            LayoutTabs(idx, !Reduced);
            OnTabChanged(was, idx);
            Refresh();
            if (Reduced)
            {
                oldP.Visibility = Visibility.Collapsed;
                newP.Visibility = Visibility.Visible;
                newP.Opacity = 1;
                return;
            }
            oldP.Visibility = Visibility.Collapsed;
            newP.Visibility = Visibility.Visible;
            newP.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
            var tt = new TranslateTransform(14 * dir, 0);
            newP.RenderTransform = tt;
            tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        /// <summary>Opens the dashboard on a given tab (used by the tray, second launches and tests).</summary>
        public void ShowTab(int idx)
        {
            if (idx < 0 || idx >= TabNames.Length) return;
            OpenDash();
            if (_tabButtons != null && _tabButtons[idx].IsChecked != true) _tabButtons[idx].IsChecked = true;
        }

        /// <summary>
        /// The tab strip: eight tabs do not fit as words, so every tab is an icon and the selected one opens up to show
        /// its name. All slots slide together on the same spring as the highlight.
        /// </summary>
        private void LayoutTabs(int selected, bool animate)
        {
            _laidStrip = TabStripWidth;
            double wide = _laidStrip - TabCell * (TabNames.Length - 1);
            double x = 0;
            for (int i = 0; i < _tabButtons.Length; i++)
            {
                double w = i == selected ? wide : TabCell;
                SetTabSlot(_tabButtons[i], x, w, animate);
                if (i == selected) SetTabSlot(_tabIndicator, x, w, animate);
                TextBlock label = _tabLabels[i];
                label.BeginAnimation(OpacityProperty, null);
                if (i == selected)
                {
                    label.Visibility = Visibility.Visible;
                    if (animate) label.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { BeginTime = TimeSpan.FromMilliseconds(90) });
                    else label.Opacity = 1;
                }
                else label.Visibility = Visibility.Collapsed;
                if (_tabDots != null) _tabDots[i].Visibility = _tabWhy[i] != null && i != selected ? Visibility.Visible : Visibility.Collapsed;
                x += w;
            }
        }

        /// <summary>
        /// Shows or hides the small gold dot on a tab's icon: something there wants a look (a calendar to connect
        /// again). <paramref name="why"/> is added to the tab's tooltip, so the dot is never colour alone. It is not
        /// drawn while that tab is open. Cheap to call again with the same values.
        /// </summary>
        private void TabAttention(int idx, bool on, string why)
        {
            if (_tabDots == null || idx < 0 || idx >= _tabDots.Length) return;
            string w = on ? (why ?? "") : null;
            if (_tabWhy[idx] == w) return;
            _tabWhy[idx] = w;
            _tabDots[idx].Visibility = w != null && idx != _tab ? Visibility.Visible : Visibility.Collapsed;
            _tabButtons[idx].ToolTip = w != null && w.Length > 0 ? TabNames[idx] + " · " + w : TabNames[idx];
        }

        private static void SetTabSlot(FrameworkElement el, double left, double width, bool animate)
        {
            if (!animate)
            {
                el.BeginAnimation(Canvas.LeftProperty, null);
                el.BeginAnimation(WidthProperty, null);
                Canvas.SetLeft(el, left);
                el.Width = width;
                return;
            }
            // start from where the slot is right now (it may still be moving), then let the animation hold the new place
            double fromLeft = Canvas.GetLeft(el), fromWidth = el.Width;
            if (double.IsNaN(fromLeft)) fromLeft = left;
            if (double.IsNaN(fromWidth)) fromWidth = width;
            Canvas.SetLeft(el, left);
            el.Width = width;
            TimeSpan d = TimeSpan.FromMilliseconds(380);
            el.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(fromLeft, left, d) { EasingFunction = new SpringEase(), FillBehavior = FillBehavior.Stop });
            el.BeginAnimation(WidthProperty, new DoubleAnimation(fromWidth, width, d) { EasingFunction = new SpringEase(), FillBehavior = FillBehavior.Stop });
        }

        private Grid BuildFocusPanel()
        {
            var p = new Grid();
            var sp = new StackPanel();
            var ringGrid = new Grid { Width = 222, Height = 222, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
            _focusRing = new Ring { Thickness = 9 };
            _focusRing.SetResourceReference(Ring.FillProperty, "RingBrush");
            _focusRing.SetResourceReference(Ring.TrackProperty, "Track");
            ringGrid.Children.Add(_focusRing);
            var center = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _focusLabel = Text("STUDIED THIS SESSION", 10, "Muted", FontWeights.SemiBold, null);
            _focusLabel.HorizontalAlignment = HorizontalAlignment.Center;
            _focusClock = Num(38, "Cream", FontWeights.Light);
            _focusClock.HorizontalAlignment = HorizontalAlignment.Center;
            _focusNext = Text("", 12.5, "Sage", FontWeights.Normal, null);
            _focusNext.HorizontalAlignment = HorizontalAlignment.Center;
            Typography.SetNumeralAlignment(_focusNext, FontNumeralAlignment.Tabular);
            center.Children.Add(_focusLabel);
            center.Children.Add(_focusClock);
            center.Children.Add(_focusNext);
            ringGrid.Children.Add(center);
            sp.Children.Add(ringGrid);

            var prim = new StackPanel { Orientation = Orientation.Horizontal };
            _primaryIcon = Glyph("\uE768", 12, "OnAccent");
            _primaryIcon.Margin = new Thickness(0, 1, 8, 0);
            _primaryText = new TextBlock { Text = "Start studying" };
            prim.Children.Add(_primaryIcon);
            prim.Children.Add(_primaryText);
            _primaryBtn = Btn("Primary", prim, null, (s, e) => _c.PrimaryAction());
            _primaryBtn.MinWidth = 168;
            _primaryBtn.HorizontalAlignment = HorizontalAlignment.Center;
            _primaryBtn.Margin = new Thickness(0, 16, 0, 0);
            sp.Children.Add(_primaryBtn);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
            _btnBreak = Btn("Icon", "\uE890", "Eye break now", (s, e) => _c.BreakNow());
            _btnReset = Btn("Icon", "\uE72C", "Reset this 20-minute interval (study time is kept)", (s, e) => _c.ResetInterval());
            _btnSkip = Btn("Icon", "\uE893", "Skip eye break", (s, e) => _c.SkipBreak());
            _btnEnd = Btn("Icon", "\uE71A", "End session", (s, e) => _c.EndSession());
            foreach (Button b in new[] { _btnBreak, _btnReset, _btnSkip, _btnEnd }) { b.Margin = new Thickness(5, 0, 5, 0); row.Children.Add(b); }
            sp.Children.Add(row);

            _focusToday = Text("", 12.5, "Muted", FontWeights.Normal, null);
            _focusToday.HorizontalAlignment = HorizontalAlignment.Center;
            _focusToday.Margin = new Thickness(0, 14, 0, 0);
            sp.Children.Add(_focusToday);
            p.Children.Add(sp);
            AddTimeCorner(p, sp);
            return p;
        }

        private Grid BuildTodayPanel()
        {
            var p = new Grid();
            var sp = new StackPanel();
            _todayBig = Num(40, "Cream", FontWeights.Light);
            sp.Children.Add(_todayBig);
            sp.Children.Add(Text("of focused study today", 13, "Muted", FontWeights.Normal, null));
            var goal = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
            _todayGoalText = Text("", 12, "Muted", FontWeights.Normal, null);
            goal.Children.Add(_todayGoalText);
            _goalTrack = new Grid { Height = 8, Margin = new Thickness(0, 6, 0, 0) };
            var tr = new Border { CornerRadius = new CornerRadius(4) };
            tr.SetResourceReference(Border.BackgroundProperty, "Track");
            _goalFill = new Border { CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            _goalFill.SetResourceReference(Border.BackgroundProperty, "GoldRingBrush");
            _goalTrack.Children.Add(tr);
            _goalTrack.Children.Add(_goalFill);
            goal.Children.Add(_goalTrack);
            sp.Children.Add(goal);
            Grid r1 = Columns(Tile("eye breaks today", out _tBreaks), Tile("20-minute intervals", out _tIntervals)); r1.Margin = new Thickness(0, 18, 0, 0);
            Grid r2 = Columns(Tile("this session", out _tSession), Tile("longest session", out _tLongest)); r2.Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(r1);
            sp.Children.Add(r2);
            _todayNote = Text("", 12.5, "Gold", FontWeights.Normal, null);
            _todayNote.FontStyle = FontStyles.Italic;
            _todayNote.TextWrapping = TextWrapping.Wrap;
            _todayNote.Margin = new Thickness(0, 18, 0, 0);
            sp.Children.Add(_todayNote);
            p.Children.Add(sp);
            return p;
        }

        private Grid BuildProgressPanel()
        {
            var p = new Grid();
            var sp = new StackPanel();
            sp.Children.Add(Columns(Tile("this week", out _pWeek), Tile("this month", out _pMonth), Tile("all time", out _pAll)));
            TextBlock lbl = Text("Last 7 days", 12, "Muted", FontWeights.Normal, null);
            lbl.Margin = new Thickness(2, 16, 0, 6);
            sp.Children.Add(lbl);
            _chart = new BarChart { Height = 140 };
            sp.Children.Add(_chart);
            Grid r = Columns(Tile("eye breaks, all time", out _pBreaks), Tile("longest session", out _pLongest), Tile("sessions", out _pSessions));
            r.Margin = new Thickness(0, 14, 0, 0);
            sp.Children.Add(r);
            p.Children.Add(sp);
            return p;
        }

        // ---------------------------------------------------------------- typing
        // The dashboard never takes the keyboard by itself. It does only when you click into one of its text boxes
        // (a music link, your notes, the player key); a click anywhere else hands the keyboard back as usual.

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);

        private void TakeKeyboard(Control target)
        {
            if (_hwnd == IntPtr.Zero) return;
            if (Native.GetForegroundWindowSafe() != _hwnd) { SetForegroundWindow(_hwnd); Activate(); }
            Dispatcher.BeginInvoke(new Action(() => { target.Focus(); Keyboard.Focus(target); }), DispatcherPriority.Input);
        }

        /// <summary>True while you are typing in the dashboard or using the Duet page: it must not fold away under you.</summary>
        private bool InputEngaged
        {
            get
            {
                if (_state.Mode != IslandMode.Dash) return false;
                if (HeldOpen) return true;
                var f = Keyboard.FocusedElement as DependencyObject;
                if (f != null && (f is TextBoxBase || f is PasswordBox) && IsWithin(f, _dashView)) return true;
                return PaneEngaged;
            }
        }

        /// <summary>A rounded text field in the dashboard's card style, with a hint shown while it is empty.</summary>
        private Border Field(out TextBox box, string hint, string name)
        {
            var b = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(12, 2, 8, 2) };
            b.SetResourceReference(Border.BackgroundProperty, "Surface");
            b.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            var g = new Grid();
            var t = new TextBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0, 5, 0, 5), MaxLength = 600, ContextMenu = null };
            t.SetResourceReference(TextBox.ForegroundProperty, "Cream");
            t.SetResourceReference(TextBox.CaretBrushProperty, "Sage");
            t.SetResourceReference(TextBox.FontFamilyProperty, "UiFont");
            t.SetResourceReference(TextBox.SelectionBrushProperty, "Sage");
            t.PreviewMouseLeftButtonDown += (s, e) => TakeKeyboard(t);
            TextBlock h = Text(hint, 13, "Muted", FontWeights.Normal, null);
            h.IsHitTestVisible = false;
            h.VerticalAlignment = VerticalAlignment.Center;
            h.Margin = new Thickness(2, 0, 0, 0);
            h.TextTrimming = TextTrimming.CharacterEllipsis;
            t.TextChanged += (s, e) => { h.Visibility = t.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            System.Windows.Automation.AutomationProperties.SetName(t, name);
            g.Children.Add(h);
            g.Children.Add(t);
            b.Child = g;
            box = t;
            return b;
        }

        /// <summary>Puts text on the clipboard without waiting for other clipboard watchers.</summary>
        private static bool CopyText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < 3; i++)
            {
                try { Clipboard.SetDataObject(text, false); return true; }
                catch (Exception) { System.Threading.Thread.Sleep(15); }
            }
            return false;
        }

        // ---------------------------------------------------------------- settings

        private Grid BuildSettingsPanel()
        {
            var p = new Grid();
            _settingsHost = new Border();
            p.Children.Add(_settingsHost);
            FillSettings();
            return p;
        }

        private void FillSettings()
        {
            AppSettings st = _c.Settings;
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, PanningMode = PanningMode.VerticalOnly, Margin = new Thickness(0, 0, -8, 0) };
            var sp = new StackPanel { Margin = new Thickness(0, 0, 10, 4) };
            TextBlock dummy;

            Section(sp, "TIMER");
            sp.Children.Add(Row("Eye-care interval", "Active study before each eye break",
                Stepper(out dummy, () => st.WorkMinutes + " min", d =>
                {
                    int step = st.WorkMinutes + d * (st.WorkMinutes > 10 || (st.WorkMinutes == 10 && d > 0) ? 5 : 1);
                    st.WorkMinutes = Math.Max(1, Math.Min(120, step));
                })));
            sp.Children.Add(Row("Eye break", "How long to look far away",
                Stepper(out dummy, () => st.BreakSeconds + " s", d => { st.BreakSeconds = Math.Max(5, Math.Min(300, st.BreakSeconds + d * 5)); })));
            sp.Children.Add(Row("Daily goal", "Optional and gentle - never blocks breaks",
                Stepper(out dummy, () => st.DailyGoalMinutes == 0 ? "Off" : Fmt.Human(st.DailyGoalMinutes * 60.0),
                    d => { st.DailyGoalMinutes = Math.Max(0, Math.Min(16 * 60, st.DailyGoalMinutes + d * 30)); })));

            Section(sp, "THIS DISPLAY");
            TextBlock where = Text(_display.Name.Replace(@"\\.\", "") + "  \u00B7  " + _display.Bounds.W + "\u00D7" + _display.Bounds.H + " @ " + Math.Round(_display.Scale * 100) + "%", 11.5, "Muted", FontWeights.Normal, null);
            where.TextWrapping = TextWrapping.Wrap;
            sp.Children.Add(where);
            var placeRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            Action<string, Action> addPlace = (label, act) =>
            {
                Button b = Btn("Soft", label, null, (s, e) => { act(); FillSettings(); });
                b.Margin = new Thickness(0, 0, 6, 6);
                b.Padding = new Thickness(11, 6, 11, 6);
                b.FontSize = 12;
                placeRow.Children.Add(b);
            };
            addPlace("Center on this monitor", CenterOnMonitor);
            addPlace("Restore saved position", () => GoHome());
            addPlace("Save current position as home", SaveCurrentAsHome);
            addPlace("Reset positions on all monitors", () => _mgr.ResetAllPositions());
            sp.Children.Add(placeRow);
            DisplayPlacement hp = Placement();
            TextBlock homeInfo = Text(hp != null && hp.HasHome ? "Home: your saved position on this display." : "Home: top centre of this display.", 11, "Muted", FontWeights.Normal, null);
            homeInfo.TextWrapping = TextWrapping.Wrap;
            sp.Children.Add(homeInfo);
            TextBlock dragHint = Text("Drag the island to move it. Right-click the small island to send it home.", 11, "Muted", FontWeights.Normal, null);
            dragHint.TextWrapping = TextWrapping.Wrap;
            sp.Children.Add(dragHint);

            Section(sp, "SOUND");
            sp.Children.Add(Row("Sounds", "One chime per event, never per display", Switch(st.SoundEnabled, v => st.SoundEnabled = v)));
            var vol = new Slider { Minimum = 0, Maximum = 1, Value = st.Volume, Width = 132, SmallChange = 0.05, LargeChange = 0.1 };
            vol.SetResourceReference(StyleProperty, "SoftSlider");
            vol.ValueChanged += (s, e) => { st.Volume = vol.Value; _c.SaveSettings(); };
            vol.PreviewMouseLeftButtonUp += (s, e) => _c.Sound.Play(SoundEvent.BreakComplete, true);
            sp.Children.Add(Row("Volume", null, vol));
            sp.Children.Add(Label("Sound theme"));
            sp.Children.Add(Chips(new[] { "Forest Chimes", "Soft Marimba", "Morning Garden" }, new[] { "ForestChimes", "SoftMarimba", "MorningGarden" },
                st.SoundTheme, v => { st.SoundTheme = v; _c.SaveSettings(); _c.Sound.Play(SoundEvent.BreakComplete, true); }));
            sp.Children.Add(Label("Preview"));
            var prev = new WrapPanel();
            string[] pn = { "Start", "Rest", "Reward", "Hour", "Close" };
            SoundEvent[] pe = { SoundEvent.SessionStart, SoundEvent.IntervalComplete, SoundEvent.BreakComplete, SoundEvent.HourMilestone, SoundEvent.SessionEnd };
            for (int i = 0; i < pn.Length; i++)
            {
                SoundEvent ev = pe[i];
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                TextBlock ic = Glyph("\uE768", 9, "Sage");
                ic.Margin = new Thickness(0, 1, 6, 0);
                content.Children.Add(ic);
                content.Children.Add(new TextBlock { Text = pn[i] });
                Button b = Btn("Soft", content, "Preview " + pn[i], (s, e) => _c.Sound.Play(ev, true));
                b.Padding = new Thickness(10, 5, 11, 5);
                b.FontSize = 12;
                b.Margin = new Thickness(0, 0, 6, 6);
                prev.Children.Add(b);
            }
            sp.Children.Add(prev);
            sp.Children.Add(Row("Hourly celebration", "Melody + message every 60 min of study", Switch(st.MilestoneSounds, v => st.MilestoneSounds = v)));
            sp.Children.Add(Row("Session sounds", "Soft start and closing tones", Switch(st.SessionSounds, v => st.SessionSounds = v)));
            sp.Children.Add(Row("Kind messages", "Occasional encouragement", Switch(st.Encouragement, v => st.Encouragement = v)));

            Section(sp, "MUSIC");
            sp.Children.Add(Row("Light around the screen", "Glows in the album's colours and moves with the beat", Switch(st.EdgeGlow, v => st.EdgeGlow = v)));
            sp.Children.Add(Label("Light strength"));
            sp.Children.Add(Chips(new[] { "Soft", "Normal", "Bright" }, new[] { "1", "2", "3" }, st.EdgeGlowStrength.ToString(CultureInfo.InvariantCulture),
                v => { st.EdgeGlowStrength = int.Parse(v, CultureInfo.InvariantCulture); _c.SaveSettings(); }));
            sp.Children.Add(Row("Lyrics on the desktop", "The line being sung, in a small capsule above the taskbar", Switch(st.DesktopLyrics, v => st.DesktopLyrics = v)));
            sp.Children.Add(Row("Look up lyrics online", "Sends only the song's title and artist to lrclib.net", Switch(st.LyricsOnline, v => st.LyricsOnline = v)));
            sp.Children.Add(Row("Sprout sways to music", "The small island's leaf moves while something plays", Switch(st.SproutDances, v => st.SproutDances = v)));
            AddPillMusicChoice(sp);
            sp.Children.Add(Row("Scroll the island for volume", "Mouse wheel on the small island; middle-click plays or pauses", Switch(st.PillVolumeWheel, v => st.PillVolumeWheel = v)));

            Section(sp, "LOOK & FEEL");
            AddLookSettings(sp);
            sp.Children.Add(Label("Reduced motion"));
            sp.Children.Add(Chips(new[] { "Follow Windows", "On", "Off" }, new[] { "System", "On", "Off" }, st.ReducedMotion, v => { st.ReducedMotion = v; _c.SaveSettings(); }));
            sp.Children.Add(Row("Liquid open and close", "The island pours open and folds back up like a drop of water", Switch(st.LiquidMotion, v => st.LiquidMotion = v)));
            sp.Children.Add(Row("Progress hint", "A faint ring around the leaf", Switch(st.ProgressHint, v => st.ProgressHint = v)));
            sp.Children.Add(Row("Edge peek", "Tuck the small island into the top edge until you point at it", Switch(st.EdgePeek, v => st.EdgePeek = v)));
            sp.Children.Add(Row("Auto-collapse", "Fold back up after " + st.AutoCollapseSeconds + " s away", Switch(st.AutoCollapse, v => st.AutoCollapse = v)));

            Section(sp, "BEHAVIOUR");
            sp.Children.Add(Label("After sleep or lock"));
            sp.Children.Add(Chips(new[] { "Resume on unlock", "Stay paused" }, new[] { "1", "0" }, st.ResumeAfterLock ? "1" : "0", v => { st.ResumeAfterLock = v == "1"; _c.SaveSettings(); }));
            sp.Children.Add(Label("Pause when I'm away (idle)"));
            sp.Children.Add(Chips(new[] { "Off", "3 min", "5 min", "10 min" }, new[] { "0", "3", "5", "10" }, st.IdlePauseMinutes.ToString(CultureInfo.InvariantCulture),
                v => { st.IdlePauseMinutes = int.Parse(v, CultureInfo.InvariantCulture); _c.SaveSettings(); }));
            sp.Children.Add(Row("Quiet during fullscreen", "Hide that display's island + wait during games/videos", Switch(st.QuietInFullscreen, v => st.QuietInFullscreen = v)));
            sp.Children.Add(Row("Start a session on launch", null, Switch(st.StartSessionOnLaunch, v => st.StartSessionOnLaunch = v)));
            sp.Children.Add(Row("Launch at Windows sign-in", "Off by default", Switch(st.LaunchAtStartup, v => _c.SetLaunchAtStartup(v))));

            AddCalendarSettings(sp);
            AddBatterySettings(sp);
            AddRulesSettings(sp);
            AddTimeSettings(sp);
            AddSoundSettings(sp);
            AddClipSettings(sp);
            AddPcSettings(sp);
            AddKeysSettings(sp);
            AddPillSettings(sp);
            AddDownloadsSettings(sp);
            AddComfortsSettings(sp);
            AddGrabSettings(sp);

            Section(sp, "DATA");
            var btns = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            Button restore = Btn("Soft", "Restore defaults", null, (s, e) =>
            {
                _c.Settings = _c.Settings.DefaultsKeepingPlacement();
                _c.SaveSettings();
                _mgr.ApplyThemeAll();
                FillSettings();
                _mgr.RefreshAll();
            });
            restore.Margin = new Thickness(0, 0, 8, 8);
            Button folder = Btn("Soft", "Open data folder", null, (s, e) => { try { Process.Start("explorer.exe", "\"" + _c.DataDir + "\""); } catch { } });
            folder.Margin = new Thickness(0, 0, 8, 8);
            btns.Children.Add(restore);
            btns.Children.Add(folder);
            sp.Children.Add(btns);
            AddQuitRow(sp);
            TextBlock foot = Text("Your study time and notes stay on this PC. Music, lyrics and Claude go online only when you use them. v2.0", 11, "Muted", FontWeights.Normal, null);
            foot.TextWrapping = TextWrapping.Wrap;
            foot.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(foot);

            sv.Content = sp;
            var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            fade.GradientStops.Add(new GradientStop(Colors.Black, 0));
            fade.GradientStops.Add(new GradientStop(Colors.Black, 0.93));
            fade.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            fade.Freeze();
            sv.OpacityMask = fade;
            _settingsHost.Child = sv;
        }

        private static void Section(StackPanel sp, string title)
        {
            TextBlock t = Text(title, 10.5, "Gold", FontWeights.SemiBold, null);
            t.Margin = new Thickness(0, sp.Children.Count == 0 ? 0 : 18, 0, 4);
            sp.Children.Add(t);
        }

        private static TextBlock Label(string s)
        {
            TextBlock t = Text(s, 13, "Cream", FontWeights.Normal, null);
            t.Margin = new Thickness(0, 8, 0, 6);
            return t;
        }

        private static Grid Row(string title, string desc, UIElement control)
        {
            var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Text(title, 13, "Cream", FontWeights.Normal, null));
            if (desc != null)
            {
                TextBlock d = Text(desc, 11, "Muted", FontWeights.Normal, null);
                d.TextWrapping = TextWrapping.Wrap;
                sp.Children.Add(d);
            }
            g.Children.Add(sp);
            var fe = control as FrameworkElement;
            if (fe != null) { fe.VerticalAlignment = VerticalAlignment.Center; fe.Margin = new Thickness(10, 0, 0, 0); }
            // a switch is announced (to screen readers and the automated checks) by the row's title
            if (control is ToggleButton && string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(control)))
                System.Windows.Automation.AutomationProperties.SetName(control, title);
            Grid.SetColumn(control, 1);
            g.Children.Add(control);
            return g;
        }

        private UIElement Switch(bool value, Action<bool> set)
        {
            var cb = new CheckBox { IsChecked = value };
            cb.SetResourceReference(StyleProperty, "Switch");
            cb.Click += (s, e) => { set(cb.IsChecked == true); _c.SaveSettings(); _mgr.RefreshAll(); };
            return cb;
        }

        private UIElement Chips(string[] labels, string[] values, string current, Action<string> set)
        {
            var wp = new WrapPanel();
            string group = "g" + Guid.NewGuid().ToString("N");
            for (int i = 0; i < labels.Length; i++)
            {
                string v = values[i];
                var rb = new RadioButton { Content = labels[i], GroupName = group, IsChecked = v == current };
                rb.SetResourceReference(StyleProperty, "Chip");
                rb.Checked += (s, e) => set(v);
                wp.Children.Add(rb);
            }
            return wp;
        }

        private UIElement Stepper(out TextBlock valueText, Func<string> display, Action<int> step)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock val = Num(13, "Cream", FontWeights.SemiBold);
            val.Width = 66;
            val.TextAlignment = TextAlignment.Center;
            val.VerticalAlignment = VerticalAlignment.Center;
            val.Text = display();
            Button minus = Btn("Icon", "\uE738", "Less", (s, e) => { step(-1); val.Text = display(); _c.SaveSettings(); _mgr.RefreshAll(); });
            Button plus = Btn("Icon", "\uE710", "More", (s, e) => { step(1); val.Text = display(); _c.SaveSettings(); _mgr.RefreshAll(); });
            minus.Width = minus.Height = plus.Width = plus.Height = 30;
            minus.FontSize = plus.FontSize = 11;
            sp.Children.Add(minus);
            sp.Children.Add(val);
            sp.Children.Add(plus);
            valueText = val;
            return sp;
        }

        public void ApplyThemeBrushes()
        {
            var r = Application.Current.Resources;
            foreach (Plant p in new[] { _plant, _cardPlant })
            {
                if (p == null) continue;
                p.Leaf = (Brush)r["Sage"];
                p.Leaf2 = (Brush)r["Mint"];
                p.Stem = (Brush)r["Muted"];
                p.Bud = (Brush)r["Gold"];
                p.InvalidateVisual();
            }
            if (_leaf != null)
            {
                _leaf.Leaf = (Brush)r["PillText"];
                _leaf.Leaf2 = (Brush)r["PillLeaf2"];
                _leaf.Stem = (Brush)r["PillStem"];
                _leaf.Track = (Brush)r["LeafTrack"];
                _leaf.Arc = (Brush)r["LeafArc"];
                _leaf.InvalidateVisual();
            }
            if (_chart != null)
            {
                _chart.Bar = (Brush)r["Sage"];
                _chart.BarHighlight = (Brush)r["Gold"];
                _chart.Text = (Brush)r["Muted"];
                _chart.TrackBrush = (Brush)r["Track"];
                _chart.InvalidateVisual();
            }
            ApplyExtraTheme();
            LooksChanged();
        }

        // =====================================================================================
        // Mode commands (this island only)
        // =====================================================================================

        public void OpenDash()
        {
            if (_hiddenForFullscreen) { _userOverrideVisible = true; Visibility = Visibility.Visible; }
            _mouseLeftUtc = IsMouseOver ? DateTime.MaxValue : DateTime.UtcNow;
            if (_state.Mode == IslandMode.Dash) return;
            _dashSubtitleExtra = null;
            var rnd = new Random();
            // (not in a test run: its pictures are compared pixel by pixel and must not differ by chance)
            if (_c.Settings.Encouragement && !TestArgs.Active && rnd.Next(3) == 0) _dashSubtitleExtra = IslandHub.Encouragements[rnd.Next(IslandHub.Encouragements.Length)];
            if (_state.OpenDash()) ApplyMode(true);
        }

        public void Collapse()
        {
            PinOnFold(FoldWhy.Owner);
            if (_state.Collapse()) ApplyMode(true);
            if (_hiddenForFullscreen && _userOverrideVisible) { _userOverrideVisible = false; _hiddenForFullscreen = false; SetHiddenForFullscreen(true); }
        }

        public void ToggleDash()
        {
            if (_state.Mode == IslandMode.Dash) Collapse(); else OpenDash();
        }

        private void OnShellClick()
        {
            if (NoteCardClicked()) return;
            if (_state.Mode == IslandMode.Pill) OpenDash();
            else if (_state.Mode == IslandMode.Card && !_state.CardIsBreak) { if (_state.EndCard()) ApplyMode(true); }
        }

        // ---------------------------------------------------------------- drag / click

        private static bool IsInteractive(DependencyObject d, DependencyObject stopAt)
        {
            while (d != null && d != stopAt)
            {
                if (d is ButtonBase || d is Slider || d is Thumb || d is ScrollBar || d is TextBox || d is PasswordBox) return true;
                d = (d is Visual || d is System.Windows.Media.Media3D.Visual3D) ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        private static bool IsWithin(DependencyObject d, DependencyObject ancestor)
        {
            while (d != null)
            {
                if (d == ancestor) return true;
                d = (d is Visual) ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        private void OnHostMouseDown(object sender, MouseButtonEventArgs e)
        {
            var src = e.OriginalSource as DependencyObject;
            if (IsInteractive(src, _host)) return;
            if (_state.Mode == IslandMode.Dash && !IsWithin(src, _dashHeader)) return;
            Native.GetCursorPos(out _downCursor);
            _downAnchor = _anchor;
            _mouseDown = true;
            _dragging = false;
            _host.CaptureMouse();
            e.Handled = true;
        }

        private void OnHostMouseMove(object sender, MouseEventArgs e)
        {
            if (!_mouseDown) return;
            Native.POINT p;
            Native.GetCursorPos(out p);
            int dx = p.X - _downCursor.X, dy = p.Y - _downCursor.Y;
            if (!_dragging && (Math.Abs(dx) > 4 || Math.Abs(dy) > 4)) _dragging = true;
            if (_dragging)
            {
                // the island stays on its own display; ShellRect keeps it inside the usable area and clear of HeyClicky
                _anchor = new Anchor(_downAnchor.X + dx, Math.Max(_display.Bounds.T, _downAnchor.Y + dy), _downAnchor.Align);
                _hasShell = false;
                ApplyMode(false);
            }
        }

        private void OnHostMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_mouseDown) return;
            bool dragged = _dragging;
            _mouseDown = false;
            _dragging = false;
            _host.ReleaseMouseCapture();
            e.Handled = true;
            if (dragged)
            {
                Size ps = PillShownSize();
                _anchor = IslandLayout.ClampAnchor(_display, _anchor, ps.Width, ps.Height);
                _customPlacement = true;
                SavePlacement(true);
            }
            else OnShellClick();
        }

        // =====================================================================================
        // Ticking / refresh
        // =====================================================================================

        public bool WantsFastTicks
        {
            get
            {
                TimerEngine e = _c.Engine;
                if (Reduced || !IsVisible || !e.IsRunning || e.Phase != Phase.Break) return false;
                return _state.Mode == IslandMode.Card || (_state.Mode == IslandMode.Dash && _tab == TabFocus);
            }
        }

        public void Tick()
        {
            DateTime now = DateTime.UtcNow;
            bool wasBreakCard = _state.Mode == IslandMode.Card && _state.CardIsBreak;
            if (_state.Tick(now, _c.Engine.Phase == Phase.Break, IsMouseOver || _mouseDown || InputEngaged, _c.Settings.AutoCollapse && MayFold(FoldWhy.AutoCollapse), _c.Settings.AutoCollapseSeconds, _mouseLeftUtc))
            {
                if (wasBreakCard) StopHalo();
                ApplyMode(true);
            }
            if (_state.Mode == IslandMode.Pill && _shownInSession != _c.Engine.InSession)
            {
                bool started = !_shownInSession && _c.Engine.InSession;
                _shownInSession = _c.Engine.InSession;
                if (started) Bounce();
            }
            // Edge-peek (optional): tuck into a sliver at the top edge 1.5 s after the mouse leaves.
            if (_c.Settings.EdgePeek && _state.Mode == IslandMode.Pill && !_peeked && !IsMouseOver && !_mouseDown
                && _mouseLeftUtc != DateTime.MaxValue && (now - _mouseLeftUtc).TotalSeconds > 1.5)
            {
                _peeked = true;
                ApplyMode(true);
            }
            else if (!_c.Settings.EdgePeek && _peeked) { _peeked = false; ApplyMode(true); }
            EnforceTightBounds(now);
            TickExtras(now);
            TickComforts();
            Refresh();
        }

        public void Refresh()
        {
            if (_hwnd == IntPtr.Zero) return;
            TimerEngine e = _c.Engine;
            UpdateTitle();
            double today = _c.TodayStudy();
            double growth = Math.Min(1.0, today / (4 * 3600.0));
            bool bloom = (_c.Settings.DailyGoalMinutes > 0 && today >= _c.Settings.DailyGoalMinutes * 60) || today >= 4 * 3600;
            if (_state.Mode == IslandMode.Pill) RefreshPill(e, growth, bloom);
            else if (_state.Mode == IslandMode.Card) RefreshCard(e);
            else RefreshDash(e, today, growth, bloom);
        }

        private void RefreshPill(TimerEngine e, double growth, bool bloom)
        {
            // No digits on the compact island. The leaf alone says the state: bright while studying, dimmed when
            // paused or idle, gold while an eye break is waiting for a fullscreen app to close.
            double opacity = !e.InSession ? 0.62 : (e.IsPaused ? 0.42 : 1.0);
            if (Math.Abs(_leaf.Opacity - opacity) > 0.001) _leaf.Opacity = opacity;
            Brush leaf = (Brush)FindResource(e.BreakPending || _c.Time.Waiting ? "Gold" : "PillText");
            bool repaint = !ReferenceEquals(_leaf.Leaf, leaf);
            _leaf.Leaf = leaf;
            double hint = _c.Settings.ProgressHint && e.InSession ? (e.Phase == Phase.Work ? Math.Round(e.Progress() * 60) / 60 : 1) : -1;
            hint = TimeRing(hint);
            if (Math.Abs(_leaf.Progress - hint) > 0.0001) { _leaf.Progress = hint; repaint = true; }
            if (repaint) _leaf.InvalidateVisual();
            string tip = !e.InSession ? "Forest Focus \u00B7 click to start, right-click to return home"
                : e.Phase == Phase.Break ? "Eye break"
                : (e.IsPaused ? "Paused \u00B7 " : "Next eye break in " + Fmt.Countdown(e.Remaining()) + " \u00B7 ") + "studied " + Fmt.Human(e.StudyTime().TotalSeconds);
            System.Windows.Automation.AutomationProperties.SetHelpText(_pillView, tip);
        }

        /// <summary>
        /// Safety net: once a morph has finished, the window must be exactly the visible shell (no leftover large
        /// transparent window that could swallow clicks meant for browser tabs or title bars).
        /// </summary>
        private void EnforceTightBounds(DateTime nowUtc)
        {
            if (_hwnd == IntPtr.Zero || !_hasShell || !IsVisible || nowUtc < _morphEndsUtc) return;
            PxRect want = IslandLayout.WindowRect(_shellPx, M, _display.Scale);
            PxRect have = WindowPx;
            if (have.L != want.L || have.T != want.T || have.R != want.R || have.B != want.B)
            {
                _host.BeginAnimation(WidthProperty, null);
                _host.BeginAnimation(HeightProperty, null);
                _host.BeginAnimation(MarginProperty, null);
                _host.Width = _shellDip.Width;
                _host.Height = _shellDip.Height;
                _host.Margin = new Thickness(M);
                SetWindowPx(want);
            }
        }

        // ---------------------------------------------------------------- positioning (this display only)

        /// <summary>Right-click on the compact island: return home on THIS display. Never touches the timer or other displays.</summary>
        private void OnHostRightClick(object sender, MouseButtonEventArgs e)
        {
            if (_state.Mode != IslandMode.Pill) return;
            e.Handled = true;
            if (_mouseDown) { _mouseDown = false; _dragging = false; _host.ReleaseMouseCapture(); }
            GoHome();
        }

        private DisplayPlacement Placement()
        {
            DisplayPlacement p;
            _c.Settings.Displays.TryGetValue(_display.Key, out p);
            return p;
        }

        public HomeKind GoHome()
        {
            _mgr.ReprobeHeyClicky();
            HomeKind kind;
            Anchor a = CompactIsland.Home(_display, Placement(), _mgr.IslandFor(_display), _mgr.NotchRectFor(_display), out kind);
            _anchor = IslandLayout.ClampAnchor(_display, a, PillSize().Width, PillSize().Height);
            // A saved home stays put; an automatic home keeps following HeyClicky.
            _customPlacement = kind == HomeKind.Saved;
            if (kind != HomeKind.ClearOfNotch) SavePlacement(_customPlacement);
            _peeked = false;
            _hasShell = false;
            ApplyMode(false);
            Bounce();
            return kind;
        }

        public void SnapBesideHeyClicky() { PlaceBesideHeyClicky(); }

        public void CenterOnMonitor()
        {
            _anchor = CompactIsland.Centre(_display);
            _customPlacement = true;
            SavePlacement(true);
            _hasShell = false;
            ApplyMode(false);
        }

        public void SaveCurrentAsHome()
        {
            DisplayPlacement p = Placement();
            if (p == null) { p = IslandLayout.ToPlacement(_display, _anchor, _customPlacement); _c.Settings.Displays[_display.Key] = p; }
            CompactIsland.SaveHome(_display, p, _anchor);
            _c.SaveSettings();
        }

        /// <summary>Forget this display's saved position and home (used by "Reset positions on all monitors").</summary>
        public void ResetPlacement()
        {
            _c.Settings.Displays.Remove(_display.Key);
            _customPlacement = false;
            _hasShell = false;
            InitAnchor();
            ApplyMode(false);
        }

        private static string ShortStudy(TimeSpan t)
        {
            long s = (long)Math.Max(0, t.TotalSeconds);
            if (s >= 3600) return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", s / 3600, (s / 60) % 60, s % 60);
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", s / 60, s % 60);
        }

        private void RefreshCard(TimerEngine e)
        {
            if (!_state.CardIsBreak) return;
            if (e.Phase == Phase.Break)
            {
                TimeSpan rem = e.Remaining();
                _cardBig.Text = ((long)Math.Ceiling(rem.TotalSeconds - 0.0005)).ToString(CultureInfo.InvariantCulture);
                _cardRing.Progress = e.BreakDuration.TotalMilliseconds <= 0 ? 0 : rem.TotalMilliseconds / e.BreakDuration.TotalMilliseconds;
                _cardPause.Content = e.IsPaused ? "Resume" : "Pause";
                _cardSub.Text = e.IsPaused ? "Paused - take all the time you need." : "Look 20 feet away.";
            }
        }

        private void RefreshDash(TimerEngine e, double today, double growth, bool bloom)
        {
            if (Math.Abs(_plant.Growth - growth) > 0.002) _plant.Growth = growth;
            if (_plant.Bloom != bloom) { _plant.Bloom = bloom; _plant.InvalidateVisual(); }

            string sub;
            if (!e.InSession) sub = today >= 60 ? Fmt.Human(today) + " studied today" : "Ready when you are \U0001F33F";
            else if (e.IsPaused) sub = "Paused \u00B7 no rush";
            else if (e.Phase == Phase.Break) sub = "Resting your eyes";
            else sub = "Growing \u00B7 " + Fmt.Human(today) + " today";
            if (_dashSubtitleExtra != null && !(e.InSession && e.Phase == Phase.Break)) sub = _dashSubtitleExtra;
            _dashSubtitle.Text = sub;

            if (_tab == TabFocus)
            {
                RefreshTime();
                // Pomodoro-style: the ring empties as the next eye break approaches; the big number is the countdown,
                // the line below is how long you've studied this session.
                string studied = "studied " + Fmt.Stopwatch(e.StudyTime());
                if (!e.InSession)
                {
                    _focusRing.Progress = 1;
                    _focusLabel.Text = e.StudyTime().TotalSeconds >= 1 ? "LAST SESSION" : "READY WHEN YOU ARE";
                    _focusClock.Text = e.StudyTime().TotalSeconds >= 1 ? Fmt.Stopwatch(e.StudyTime()) : Fmt.Countdown(TimeSpan.FromMinutes(_c.Settings.WorkMinutes));
                    _focusNext.Text = "eye break every " + _c.Settings.WorkMinutes + " min";
                }
                else if (e.Phase == Phase.Break)
                {
                    TimeSpan rem = e.Remaining();
                    _focusRing.Progress = rem.TotalMilliseconds / Math.Max(1, e.BreakDuration.TotalMilliseconds);
                    _focusLabel.Text = "EYE BREAK";
                    _focusClock.Text = (long)Math.Ceiling(rem.TotalSeconds - 0.0005) + " s";
                    _focusNext.Text = "look 20 feet away";
                }
                else if (e.BreakPending)
                {
                    _focusRing.Progress = 0;
                    _focusLabel.Text = "EYE BREAK WAITING";
                    _focusClock.Text = "0:00";
                    _focusNext.Text = "after your fullscreen app \u00B7 " + studied;
                }
                else
                {
                    _focusRing.Progress = 1 - e.Progress();
                    _focusLabel.Text = e.IsPaused ? "PAUSED \u00B7 NEXT EYE BREAK" : "NEXT EYE BREAK";
                    _focusClock.Text = Fmt.Countdown(e.Remaining());
                    _focusNext.Text = studied;
                }
                _focusRing.SetResourceReference(Ring.FillProperty, e.Phase == Phase.Break ? "GoldRingBrush" : "RingBrush");
                _primaryText.Text = !e.InSession ? "Start studying" : (e.IsPaused ? "Resume" : "Pause");
                System.Windows.Automation.AutomationProperties.SetName(_primaryBtn, _primaryText.Text);
                _primaryIcon.Text = !e.InSession || e.IsPaused ? "\uE768" : "\uE769";
                _btnBreak.IsEnabled = e.InSession && e.Phase == Phase.Work;
                _btnReset.IsEnabled = e.InSession;
                _btnSkip.IsEnabled = e.Phase == Phase.Break || e.BreakPending;
                _btnEnd.IsEnabled = e.InSession;
                int breaks = _c.TodayBreaks();
                _focusToday.Text = "Today " + Fmt.Human(today) + " \u00B7 " + breaks + " eye break" + (breaks == 1 ? "" : "s");
                return;
            }

            DateTime nowUtc = DateTime.UtcNow;
            if ((nowUtc - _lastSlowRefreshUtc).TotalMilliseconds < 900) return;
            _lastSlowRefreshUtc = nowUtc;
            if (_tab == TabMusic || _tab == TabDuet || _tab == TabTools || _tab == TabGame) { RefreshExtraTab(); return; }
            double pending = _c.Pending();
            double session = e.StudyTime().TotalSeconds;

            if (_tab == TabToday)
            {
                _todayBig.Text = Fmt.Human(today);
                int goal = _c.Settings.DailyGoalMinutes;
                if (goal > 0)
                {
                    double frac = Math.Min(1, today / (goal * 60.0));
                    _todayGoalText.Text = frac >= 1 ? "Daily goal reached \u2728 Anything more is a bonus." : (int)(frac * 100) + "% of your " + Fmt.Human(goal * 60.0) + " goal";
                    _goalTrack.Visibility = Visibility.Visible;
                    _goalFill.Width = Math.Max(0, (DashSize.Width - 40) * frac);
                }
                else
                {
                    _todayGoalText.Text = "No daily goal set - every minute counts.";
                    _goalTrack.Visibility = Visibility.Collapsed;
                }
                _tBreaks.Text = _c.TodayBreaks().ToString(CultureInfo.InvariantCulture);
                _tIntervals.Text = _c.TodayIntervals().ToString(CultureInfo.InvariantCulture);
                _tSession.Text = Fmt.Human(session);
                _tLongest.Text = Fmt.Human(_c.Stats.Longest(e.InSession ? session : 0));
                _todayNote.Text = today >= 3600 ? "An hour or more of focused effort today. Nicely done."
                                : today >= 60 ? "You've made time for yourself today."
                                : "No pressure. Begin whenever it feels right \U0001F331";
            }
            else if (_tab == TabProgress)
            {
                _pWeek.Text = Fmt.Human(_c.Stats.WeekStudy(pending));
                _pMonth.Text = Fmt.Human(_c.Stats.MonthStudy(pending));
                _pAll.Text = Fmt.Human(_c.Stats.AllTime(pending));
                _pBreaks.Text = (_c.Stats.Data.AllTimeBreaks + (e.InSession ? _c.Stats.PendingBreaks(_c.Totals()) : 0)).ToString(CultureInfo.InvariantCulture);
                _pLongest.Text = Fmt.Human(_c.Stats.Longest(e.InSession ? session : 0));
                _pSessions.Text = _c.Stats.SessionCount.ToString(CultureInfo.InvariantCulture);
                double[] secs = _c.Stats.LastDays(7, pending);
                var mins = new double[7];
                var labels = new string[7];
                for (int i = 0; i < 7; i++)
                {
                    mins[i] = secs[i] / 60.0;
                    labels[i] = DateTime.Now.Date.AddDays(i - 6).ToString("ddd", CultureInfo.CurrentCulture);
                }
                labels[6] = "Today";
                _chart.Set(mins, labels, 6);
            }
        }
    }
}
