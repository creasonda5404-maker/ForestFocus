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
        private readonly ToolStripMenuItem _show, _primary, _breakNow, _skip, _end, _cross;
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
            // the Game tab's crosshair: on/off in one click, the quick picks in its submenu
            _cross = new ToolStripMenuItem("Crosshair");
            menu.Items.Add(_cross);
            menu.Items.Add(new ToolStripSeparator());
            // Positioning acts on the island of the display under the mouse; "Reset" acts on all of them.
            var pos = new ToolStripMenuItem("Island position");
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
            BuildCrossMenu();
        }

        /// <summary>The Crosshair submenu, built fresh each time the menu opens so the ticks match the settings.</summary>
        private void BuildCrossMenu()
        {
            AppSettings s = _c.Settings;
            _cross.DropDownItems.Clear();
            _cross.Checked = s.CrosshairOn;
            _cross.Text = s.CrosshairOn ? "Crosshair: on" : "Crosshair: off";
            _cross.DropDownItems.Add(new ToolStripMenuItem(s.CrosshairOn ? "Turn off" : "Turn on", null, (o, e) => { s.CrosshairOn = !s.CrosshairOn; _c.CrosshairChanged(false); }) { Font = new Font(_cross.Font, System.Drawing.FontStyle.Bold) });
            _cross.DropDownItems.Add(new ToolStripMenuItem("Adjust in the Game tab…", null, (o, e) => _c.ShowCrosshairTab()));
            _cross.DropDownItems.Add(new ToolStripSeparator());
            Pick("Shows", Crosshair.WhenNames, Crosshair.Whens, Crosshair.CleanWhen(s.CrosshairWhen), v => s.CrosshairWhen = v);
            Pick("Style", Crosshair.StyleNames, Crosshair.Styles, s.CrosshairStyle, v => s.CrosshairStyle = v);
            Pick("Colour", Crosshair.ColorNames, Crosshair.Colors, s.CrosshairColor, v => s.CrosshairColor = v);
            var size = new ToolStripMenuItem("Size  (" + s.CrosshairLength + " px)");
            size.DropDownItems.Add(new ToolStripMenuItem("Bigger", null, (o, e) => { s.CrosshairLength += 1; _c.CrosshairChanged(true); }));
            size.DropDownItems.Add(new ToolStripMenuItem("Smaller", null, (o, e) => { s.CrosshairLength -= 1; _c.CrosshairChanged(true); }));
            _cross.DropDownItems.Add(size);
        }

        private void Pick(string title, string[] names, string[] values, string current, Action<string> set)
        {
            var m = new ToolStripMenuItem(title);
            for (int i = 0; i < names.Length; i++)
            {
                string v = values[i];
                m.DropDownItems.Add(new ToolStripMenuItem(names[i], null, (o, e) => { set(v); _c.CrosshairChanged(true); }) { Checked = v == current });
            }
            _cross.DropDownItems.Add(m);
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
