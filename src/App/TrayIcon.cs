using System;
using System.Drawing;
using System.Windows.Forms;
using ForestFocus.Core;

namespace ForestFocus.App
{
    internal sealed class TrayIcon : IDisposable
    {
        private readonly Controller _c;
        private readonly NotifyIcon _icon;
        private readonly ToolStripMenuItem _show, _primary, _breakNow, _skip, _end;
        private string _lastTip;

        public TrayIcon(Controller c)
        {
            _c = c;
            _icon = new NotifyIcon();
            try { _icon.Icon = Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location); }
            catch { _icon.Icon = SystemIcons.Application; }
            var menu = new ContextMenuStrip();
            _show = new ToolStripMenuItem("Show Forest Focus", null, (s, e) => _c.Manager.Nearest().ToggleDash());
            _primary = new ToolStripMenuItem("Start", null, (s, e) => _c.PrimaryAction());
            _breakNow = new ToolStripMenuItem("Eye break now", null, (s, e) => _c.BreakNow());
            _skip = new ToolStripMenuItem("Skip break", null, (s, e) => _c.SkipBreak());
            _end = new ToolStripMenuItem("End session", null, (s, e) => _c.EndSession());
            menu.Items.Add(_show);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_primary);
            menu.Items.Add(_breakNow);
            menu.Items.Add(_skip);
            menu.Items.Add(_end);
            menu.Items.Add(new ToolStripSeparator());
            // Positioning acts on the island of the display under the mouse; "Reset" acts on all of them.
            var pos = new ToolStripMenuItem("Island position");
            pos.DropDownItems.Add(new ToolStripMenuItem("Snap beside HeyClicky", null, (s, e) => _c.Manager.Nearest().SnapBesideHeyClicky()));
            pos.DropDownItems.Add(new ToolStripMenuItem("Center on this monitor", null, (s, e) => _c.Manager.Nearest().CenterOnMonitor()));
            pos.DropDownItems.Add(new ToolStripMenuItem("Restore saved position", null, (s, e) => _c.Manager.Nearest().GoHome()));
            pos.DropDownItems.Add(new ToolStripMenuItem("Save current position as home", null, (s, e) => _c.Manager.Nearest().SaveCurrentAsHome()));
            pos.DropDownItems.Add(new ToolStripSeparator());
            pos.DropDownItems.Add(new ToolStripMenuItem("Reset positions on all monitors", null, (s, e) => _c.Manager.ResetAllPositions()));
            menu.Items.Add(pos);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Exit", null, (s, e) => _c.Exit()));
            _show.Font = new Font(_show.Font, System.Drawing.FontStyle.Bold);
            menu.Opening += (s, e) => UpdateMenu();
            _icon.ContextMenuStrip = menu;
            _icon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) _c.Manager.Nearest().ToggleDash();
            };
            _icon.Text = "Forest Focus";
            _icon.Visible = true;
        }

        private void UpdateMenu()
        {
            TimerEngine e = _c.Engine;
            _primary.Text = !e.InSession ? "Start studying" : (e.IsPaused ? "Resume" : "Pause");
            _breakNow.Enabled = e.InSession && e.Phase == Phase.Work;
            _skip.Enabled = e.Phase == Phase.Break || e.BreakPending;
            _end.Enabled = e.InSession;
            IslandWindow w = _c.Manager.Nearest();
            _show.Text = w != null && w.IsDashOpen ? "Collapse Forest Focus" : "Show Forest Focus";
        }

        public void Update()
        {
            TimerEngine e = _c.Engine;
            string tip;
            if (!e.InSession) tip = "Forest Focus · today " + Fmt.Human(_c.TodayStudy());
            else if (e.Phase == Phase.Break) tip = "Eye break · " + Fmt.Countdown(e.Remaining());
            else tip = (e.IsPaused ? "Paused · " : "Next eye break " + Fmt.Countdown(e.Remaining()) + " · ") + "studied " + Fmt.Human(e.StudyTime().TotalSeconds);
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            if (tip != _lastTip) { _lastTip = tip; _icon.Text = tip; }
        }

        public void Dispose()
        {
            _icon.Visible = false;
            _icon.Dispose();
        }
    }
}
