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
    /// The Tools tab: how busy the PC is, how loud each program is, your automations, the last things you copied,
    /// and a notepad that saves itself (the calendar has a tab of its own since 2026-12-05). This file holds the row of views and what they share; every
    /// view has a file of its own (IslandWindow.ToolsPc.cs, .ToolsMixer.cs, .ToolsClipboard.cs, .ToolsNotes.cs,
    /// .Rules.cs).
    /// </summary>
    internal sealed partial class IslandWindow
    {
        /// <summary>
        /// One view of the Tools tab. It is listed once, in ToolViewList(); its Id is the name on its chip and the
        /// value kept in the settings (AppSettings.ToolViewIds).
        /// </summary>
        private sealed class ToolView
        {
            public string Id, Glyph;
            public Func<Grid> Build;
            public Action Refresh;          // about once a second while the view is on screen, and at once when it opens
            public Action<bool> Active;     // optional: the view came on screen / left it
            public Grid Root;
            public RadioButton Chip;
            public TextBlock Label;
            public string Tip;              // what the icon means, for a first look ("Mixer: how loud each program is")
            public System.Windows.Shapes.Ellipse Dot; // the small gold "look here" dot at the icon's corner
            public bool Attention;
        }
        private ToolView[] _tools;
        private string _toolShown;          // the view that was last told it is on screen (null = none)

        private ToolView[] ToolViewList()
        {
            return new[]
            {
                new ToolView { Id = "PC", Tip = "PC: how busy it is", Glyph = "", Build = BuildPcView, Refresh = RefreshPc, Active = PcActive },
                new ToolView { Id = "Mixer", Tip = "Mixer: how loud each program is", Glyph = "", Build = BuildMixerView, Refresh = RefreshMixer, Active = MixerActive },
                new ToolView { Id = "Clipboard", Tip = "Clipboard: what you copied", Glyph = "", Build = BuildClipboardView, Refresh = RefreshClipboard, Active = ClipboardActive },
                new ToolView { Id = "Notes", Tip = "Notes: a notepad that saves itself", Glyph = "", Build = BuildNotesView, Refresh = RefreshNotes },
                new ToolView { Id = "Automations", Tip = "Automations: when this happens, do that", Glyph = "", Build = BuildRulesView, Refresh = RefreshRules, Active = RulesActive },
            };
        }

        private Grid BuildToolsPanel()
        {
            var p = new Grid();
            p.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            p.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            // Five views do not fit as words. Like the tabs above them, each is an icon and the chosen one shows its name.
            var chips = new StackPanel { Orientation = Orientation.Horizontal };
            var host = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            _tools = ToolViewList();
            string group = "tv" + Guid.NewGuid().ToString("N");
            foreach (ToolView view in _tools)
            {
                ToolView t = view;
                var content = new StackPanel { Orientation = Orientation.Horizontal, Height = 16 };
                var icon = new TextBlock { Text = t.Glyph, FontSize = 12.5, FontWeight = FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
                icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
                // a small gold dot at the icon's corner: something in that view wants a look (see ToolAttention)
                t.Dot = new System.Windows.Shapes.Ellipse { Width = 5, Height = 5, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -2, -5, 0), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
                t.Dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Gold");
                var iconBox = new Grid { VerticalAlignment = VerticalAlignment.Center };
                iconBox.Children.Add(icon);
                iconBox.Children.Add(t.Dot);
                // 83 = the room an open name has when all six chips are in the row (332 - 6 x 36.5 - 5 x 6): never wider
                t.Label = new TextBlock { Text = t.Id, Padding = new Thickness(6, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, MaxWidth = 83, TextTrimming = TextTrimming.CharacterEllipsis };
                content.Children.Add(iconBox);
                content.Children.Add(t.Label);
                t.Chip = new RadioButton { Content = content, GroupName = group, ToolTip = t.Tip ?? t.Id };
                t.Chip.SetResourceReference(StyleProperty, "Chip");
                System.Windows.Automation.AutomationProperties.SetName(t.Chip, t.Id);
                t.Chip.Checked += (s, e) =>
                {
                    if (_c.Settings.ToolsView == t.Id) return;
                    _c.Settings.ToolsView = t.Id;
                    _c.SaveSettings();
                    ShowToolsView(true);
                };
                chips.Children.Add(t.Chip);
                t.Root = t.Build();
                host.Children.Add(t.Root);
            }
            p.Children.Add(chips);
            Grid.SetRow(host, 1);
            p.Children.Add(host);
            ShowToolsView(false);
            return p;
        }

        /// <summary>
        /// Shows or hides the small gold dot on a view's icon: something in that view wants a look (a low battery, a
        /// calendar that must be connected again). The dot is not drawn while that view is the open one.
        /// <paramref name="why"/> is added to the chip's tooltip while the dot is on ("Mouse battery is low"), so the
        /// dot is never colour alone. Cheap to call again with the same values.
        /// </summary>
        private void ToolAttention(string id, bool on, string why = null)
        {
            ToolView t = Tool(id);
            if (t == null || t.Dot == null) return;
            t.Attention = on;
            Visibility v = on && t.Chip.IsChecked != true ? Visibility.Visible : Visibility.Collapsed;
            if (t.Dot.Visibility != v) t.Dot.Visibility = v;
            string tip = t.Tip ?? t.Id;
            if (on && !string.IsNullOrEmpty(why)) tip = tip + " · " + why;
            if (!Equals(t.Chip.ToolTip, tip)) t.Chip.ToolTip = tip;
        }

        private ToolView Tool(string id)
        {
            if (_tools == null || id == null) return null;
            foreach (ToolView t in _tools) if (t.Id == id) return t;
            return null;
        }

        /// <summary>Tells the views which of them is on screen now (none while the Tools tab is closed).</summary>
        private void SyncToolView()
        {
            if (_tools == null) return;
            string now = Showing(TabTools) ? _c.Settings.ToolsView : null;
            if (now == _toolShown) return;
            ToolView was = Tool(_toolShown), next = Tool(now);
            _toolShown = now;
            if (was != null && was.Active != null) was.Active(false);
            if (next != null && next.Active != null) next.Active(true);
        }

        private void ToolsActive(bool on)
        {
            SyncToolView();
            if (on) RefreshTools();
        }

        private void PcActive(bool on) { BatteryActive(on); PcMoreActive(on); ControlActive(on); }

        private void MixerActive(bool on)
        {
            if (on) { _mxSig = "\n"; AudioMixer.Forget(); }
            else FlushMixer(); // a volume you were still dragging is not lost when the view closes
        }

        private void ClipboardActive(bool on) { if (on) _clSig = "\n"; }

        private void ShowToolsView() { ShowToolsView(false); }

        private void ShowToolsView(bool animate)
        {
            if (_tools == null) return;
            string v = _c.Settings.ToolsView;
            foreach (ToolView t in _tools)
            {
                bool sel = t.Id == v;
                if (t.Chip.IsChecked != sel) t.Chip.IsChecked = sel;
                t.Root.Visibility = sel ? Visibility.Visible : Visibility.Collapsed;
                ShowChipLabel(t.Label, sel, animate && !Reduced);
                if (t.Dot != null) t.Dot.Visibility = t.Attention && !sel ? Visibility.Visible : Visibility.Collapsed;
            }
            SyncToolView();
            RefreshTools();
        }

        /// <summary>Opens or closes the name on a view's chip. The chips beside it slide; they do not jump.</summary>
        private static void ShowChipLabel(TextBlock label, bool show, bool animate)
        {
            bool shown = label.Visibility == Visibility.Visible && !Equals(label.Tag, "closing");
            label.BeginAnimation(MaxWidthProperty, null);
            label.BeginAnimation(OpacityProperty, null);
            label.Tag = null;
            if (!animate || show == shown)
            {
                label.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                return;
            }
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            if (show)
            {
                label.Visibility = Visibility.Visible;
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double w = label.DesiredSize.Width;
                label.BeginAnimation(MaxWidthProperty, new DoubleAnimation(0, w, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
                label.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { FillBehavior = FillBehavior.Stop });
            }
            else
            {
                label.Tag = "closing";
                var shrink = new DoubleAnimation(label.ActualWidth, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
                shrink.Completed += (s, e) =>
                {
                    if (!Equals(label.Tag, "closing")) return; // it was opened again in the meantime
                    label.Tag = null;
                    label.Visibility = Visibility.Collapsed;
                    label.BeginAnimation(MaxWidthProperty, null);
                    label.BeginAnimation(OpacityProperty, null);
                };
                label.BeginAnimation(MaxWidthProperty, shrink);
                label.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(140)));
            }
        }

        /// <summary>About once a second while the Tools tab is open (and at once when it opens).</summary>
        private void RefreshTools()
        {
            if (_tools == null || !Showing(TabTools)) return;
            ToolView t = Tool(_c.Settings.ToolsView);
            if (t != null && t.Refresh != null) t.Refresh();
        }
    }
}
