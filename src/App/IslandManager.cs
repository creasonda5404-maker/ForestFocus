using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Keeps exactly one island window per active display, all bound to the controller's single TimerEngine via the
    /// IslandHub. Reacts to monitors being connected / disconnected / re-arranged / re-scaled, and finds HeyClicky's
    /// island (read-only) so the island on that display can sit right beside it.
    /// </summary>
    internal sealed class IslandManager
    {
        private readonly Controller _c;
        private readonly Dictionary<string, IslandWindow> _windows = new Dictionary<string, IslandWindow>();
        private List<DisplayInfo> _displays = new List<DisplayInfo>();
        private readonly DispatcherTimer _debounce;

        private IntPtr _notchHwnd;
        private PxRect _notchRect;
        private PxRect? _island;
        private string _islandDisplayKey;
        private DateTime _lastPollUtc = DateTime.MinValue, _lastProbeUtc = DateTime.MinValue;
        private int _probeAttempts;

        /// <summary>Place our islands directly beneath HeyClicky in the topmost band so HeyClicky is never covered.</summary>
        public bool BelowHeyClicky = true;
        public string HeyClickyStatus { get; private set; }
        public int ReconcileCount { get; private set; }

        public IslandManager(Controller c)
        {
            _c = c;
            HeyClickyStatus = "not checked";
            _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _debounce.Tick += (s, e) => { _debounce.Stop(); Reconcile(); };
            _outside = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _outside.Tick += (s, e) => CheckOutsideClick();
        }

        // ------------------------------------------------------------------ click outside -> collapse
        // Our windows never take focus, so they get no "deactivated" signal. While (and only while) a dashboard is
        // open, the mouse buttons are polled; a press outside that island's own window collapses it.
        private readonly DispatcherTimer _outside;
        private bool _wasDown;

        private void UpdateOutsideWatch()
        {
            bool any = _windows.Values.Any(w => w.IsDashOpen && w.IsVisible);
            if (any && !_outside.IsEnabled) { _wasDown = Native.MouseButtonDown(); _outside.Start(); }
            else if (!any && _outside.IsEnabled) _outside.Stop();
        }

        private void CheckOutsideClick()
        {
            bool down = Native.MouseButtonDown();
            bool pressed = down && !_wasDown;
            _wasDown = down;
            if (!pressed) return;
            Native.POINT p;
            Native.GetCursorPos(out p);
            foreach (IslandWindow w in _windows.Values.ToList())
            {
                if (!w.IsDashOpen || !w.IsVisible) continue;
                if (!w.WindowPx.Contains(p.X, p.Y)) w.Collapse();
            }
            UpdateOutsideWatch();
        }

        /// <summary>"Reset positions on all monitors": every island forgets its saved spot and home.</summary>
        public void ResetAllPositions()
        {
            foreach (IslandWindow w in _windows.Values.ToList()) w.ResetPlacement();
            _c.Settings.Displays.Clear();
            _c.SaveSettings();
        }

        public IEnumerable<IslandWindow> Windows { get { return _windows.Values; } }
        public IList<DisplayInfo> DisplaysNow { get { return _displays; } }

        /// <summary>Display configuration changed (dock/undock, connect/disconnect, resolution, scaling): debounce, then reconcile.</summary>
        public void ScheduleReconcile()
        {
            _debounce.Stop();
            _debounce.Start();
        }

        public void Reconcile()
        {
            List<DisplayInfo> displays = Displays.Enumerate();
            if (displays.Count == 0) return; // transient state while Windows reconfigures; keep what we have
            _displays = displays;
            ProbeHeyClicky();
            List<DisplayInfo> add, keep;
            List<string> remove;
            IslandLayout.Reconcile(_windows.Keys, displays, out add, out remove, out keep);
            foreach (string k in remove)
            {
                IslandWindow w = _windows[k];
                _windows.Remove(k);
                _c.Hub.RemoveView(w);
                w.CloseForExit();
            }
            foreach (DisplayInfo d in keep) _windows[d.Key].UpdateDisplay(d);
            foreach (DisplayInfo d in add)
            {
                var w = new IslandWindow(_c, this, d);
                _windows[d.Key] = w;
                _c.Hub.AddView(w);
                w.Show();
                if (_c.Engine.Phase == Phase.Break) w.ShowBreak(); // a newly connected screen joins the current state
                w.Refresh();
            }
            ReconcileCount++;
            WriteDiagnostics();
        }

        /// <summary>Plain-text snapshot of what was detected (displays, scaling, HeyClicky) for troubleshooting.</summary>
        private void WriteDiagnostics()
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("Forest Focus display snapshot " + DateTime.Now.ToString("s"));
                foreach (DisplayInfo d in _displays)
                {
                    IslandWindow w;
                    _windows.TryGetValue(d.Key, out w);
                    sb.AppendLine((d.Primary ? "* " : "  ") + d + "  work=" + d.Work + "  island window=" + (w != null ? w.WindowPx.ToString() : "-"));
                    sb.AppendLine("    key=" + d.Key);
                }
                sb.AppendLine("HeyClicky: " + HeyClickyStatus);
                if (_notchHwnd != IntPtr.Zero) sb.AppendLine("HeyClicky notch window " + _notchRect);
                System.IO.File.WriteAllText(System.IO.Path.Combine(_c.DataDir, "displays.txt"), sb.ToString());
            }
            catch { }
        }

        // ------------------------------------------------------------------ HeyClicky

        private void ProbeHeyClicky()
        {
            _lastProbeUtc = DateTime.UtcNow;
            Native.RECT n;
            IntPtr hwnd;
            if (!Native.TryFindHeyClickyNotch(out n, out hwnd))
            {
                _notchHwnd = IntPtr.Zero;
                _island = null;
                _islandDisplayKey = null;
                HeyClickyStatus = "HeyClicky not running - islands use top-centre placement";
                return;
            }
            var notch = new PxRect(n.Left, n.Top, n.Right, n.Bottom);
            bool notchMoved = _notchHwnd != hwnd || notch.L != _notchRect.L || notch.T != _notchRect.T || notch.R != _notchRect.R || notch.B != _notchRect.B;
            _notchHwnd = hwnd;
            _notchRect = notch;
            var own = _windows.Values.Where(w => w.IsVisible).Select(w => w.WindowPx).ToList();
            PxRect dummy;
            string how;
            PxRect? found = Displays.FindHeyClickyIsland(own, out dummy, out how);
            if (found.HasValue)
            {
                _island = found;
                DisplayInfo d = IslandLayout.DisplayAt(_displays, found.Value.CenterX, found.Value.CenterY);
                _islandDisplayKey = d != null ? d.Key : null;
                _probeAttempts = 0;
                HeyClickyStatus = "HeyClicky island at " + found.Value + " (" + how + ")";
            }
            else
            {
                if (notchMoved) { _island = null; _islandDisplayKey = null; } // stale - don't trust the old rectangle
                _probeAttempts++;
                HeyClickyStatus = "HeyClicky notch window found, island " + how + (_island.HasValue ? "; using last known position" : "; using saved/clear-of-notch position");
            }
        }

        public void ReprobeHeyClicky() { ProbeHeyClicky(); }

        public PxRect? IslandFor(DisplayInfo d)
        {
            if (_island.HasValue && _islandDisplayKey == d.Key) return _island;
            if (!_island.HasValue && HeyClickyOn(d)) return null;
            return null;
        }

        public bool HeyClickyOn(DisplayInfo d)
        {
            return _notchHwnd != IntPtr.Zero && d.Bounds.Contains(_notchRect.CenterX, Math.Max(_notchRect.T, d.Bounds.T) + 2);
        }

        /// <summary>HeyClicky's whole notch window (its maximum expansion area) when it is on this display.</summary>
        public PxRect? NotchRectFor(DisplayInfo d) { return HeyClickyOn(d) ? (PxRect?)_notchRect : null; }

        public IntPtr ZOrderBelow(DisplayInfo d)
        {
            return BelowHeyClicky && HeyClickyOn(d) ? _notchHwnd : IntPtr.Zero;
        }

        // ------------------------------------------------------------------ fan-out helpers

        public void Tick()
        {
            DateTime now = DateTime.UtcNow;
            if ((now - _lastPollUtc).TotalSeconds >= 3)
            {
                _lastPollUtc = now;
                Native.RECT n;
                IntPtr hwnd;
                bool present = Native.TryFindHeyClickyNotch(out n, out hwnd);
                bool changed = present != (_notchHwnd != IntPtr.Zero) || (present && (hwnd != _notchHwnd || n.Left != _notchRect.L || n.Top != _notchRect.T || n.Right != _notchRect.R || n.Bottom != _notchRect.B));
                // keep looking (gently) until HeyClicky's island can be identified, e.g. after a fullscreen app closes
                bool retry = present && !_island.HasValue && (now - _lastProbeUtc).TotalSeconds >= (_probeAttempts < 4 ? 3 : _probeAttempts < 12 ? 20 : 60);
                // HeyClicky's island changes size (e.g. while it is listening); re-check now and then so the compact
                // island follows it back to its normal spot.
                if (present && _island.HasValue && (now - _lastProbeUtc).TotalSeconds >= 30) retry = true;
                if (changed || retry)
                {
                    PxRect? before = _island;
                    ProbeHeyClicky();
                    bool islandChanged = before.HasValue != _island.HasValue || (before.HasValue && _island.HasValue &&
                        (before.Value.L != _island.Value.L || before.Value.T != _island.Value.T || before.Value.R != _island.Value.R));
                    if (changed || islandChanged) foreach (DisplayInfo d in _displays) { IslandWindow w; if (_windows.TryGetValue(d.Key, out w)) w.UpdateDisplay(d); }
                }
                foreach (IslandWindow w in _windows.Values) w.ReassertZOrder();
            }
            foreach (IslandWindow w in _windows.Values.ToList()) w.Tick();
            UpdateOutsideWatch();
        }

        public bool AnyVisible { get { return _windows.Values.Any(w => !w.HiddenForFullscreen); } }

        public bool WantsFastTicks { get { return _windows.Values.Any(w => w.WantsFastTicks); } }

        public void RefreshAll() { foreach (IslandWindow w in _windows.Values) w.Refresh(); }

        public void ApplyThemeAll()
        {
            Theme.Apply(Application.Current.Resources, _c.Settings.Theme, _c.Settings.Glass);
            foreach (IslandWindow w in _windows.Values) w.ApplyThemeBrushes();
        }

        /// <summary>Hide only the island on the display showing a fullscreen app (or all, for exclusive D3D / presentations).</summary>
        public void SetFullscreen(string displayName, bool all)
        {
            foreach (IslandWindow w in _windows.Values) w.SetHiddenForFullscreen(all || (displayName != null && w.Display.Name == displayName));
        }

        /// <summary>The island on the display under the mouse (for tray / second-launch "show").</summary>
        public IslandWindow Nearest()
        {
            Native.POINT p;
            Native.GetCursorPos(out p);
            DisplayInfo d = IslandLayout.DisplayAt(_displays, p.X, p.Y);
            IslandWindow w;
            if (d != null && _windows.TryGetValue(d.Key, out w)) return w;
            DisplayInfo prim = _displays.FirstOrDefault(x => x.Primary);
            if (prim != null && _windows.TryGetValue(prim.Key, out w)) return w;
            return _windows.Values.FirstOrDefault();
        }

        public void CloseAll()
        {
            foreach (IslandWindow w in _windows.Values.ToList()) { _c.Hub.RemoveView(w); w.CloseForExit(); }
            _windows.Clear();
        }
    }
}
