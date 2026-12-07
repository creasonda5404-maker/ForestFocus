using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Clipboard and notes upgrade: the part's rows in Settings and the small right-click panel of its text boxes
    /// (Cut, Copy, Paste, Select all). The panel is a part of the dashboard itself, not a popup: popups misbehave in
    /// a window that never takes the keyboard by itself.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private Border _tmPanel;
        private Canvas _tmLayer;
        private readonly System.Collections.Generic.Dictionary<TextBox, Canvas> _tmLayers = new System.Collections.Generic.Dictionary<TextBox, Canvas>();

        /// <summary>The part's section in Settings.</summary>
        private void AddClipSettings(StackPanel sp)
        {
            AppSettings st = _c.Settings;
            Section(sp, "CLIPBOARD & NOTES");
            sp.Children.Add(Row("Click pastes", "A click on a copied text pastes it where you were typing. Never into a game.",
                Switch(st.ClickPastes, v => { st.ClickPastes = v; _clSig = "\n"; })));
        }

        /// <summary>Gives a text box of this part the right-click panel. <paramref name="view"/> is the view's root grid.</summary>
        private void TextMenu(TextBox box, Grid view)
        {
            var layer = new Canvas { ClipToBounds = false };
            Grid.SetRowSpan(layer, Math.Max(1, view.RowDefinitions.Count));
            Panel.SetZIndex(layer, 50);
            view.Children.Add(layer);
            _tmLayers[box] = layer;
            box.PreviewMouseRightButtonDown += (s, e) => e.Handled = true; // no default menu, no caret jump
            box.PreviewMouseRightButtonUp += (s, e) =>
            {
                e.Handled = true;
                NoteKeyboardOwner();
                TakeKeyboard(box);
                OpenTextMenu(box, e.GetPosition(layer), layer);
            };
            box.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && _tmPanel != null) { CloseTextMenu(); e.Handled = true; } };
            view.PreviewMouseLeftButtonDown += (s, e) => { if (_tmPanel != null && !_tmPanel.IsMouseOver) CloseTextMenu(); };
            view.IsVisibleChanged += (s, e) => { if (!view.IsVisible) CloseTextMenu(); };
        }

        /// <summary>Opens the panel of a text box at a point of the box (the test runs' way in).</summary>
        private void OpenTextMenu(TextBox box, Point at)
        {
            Canvas layer;
            if (_tmLayers.TryGetValue(box, out layer)) OpenTextMenu(box, box.TranslatePoint(at, layer), layer);
        }

        private void OpenTextMenu(TextBox box, Point at, Canvas layer)
        {
            CloseTextMenu();
            ClipHands hands = _c.ClipHands;
            if (hands == null) return;
            bool selected = box.SelectionLength > 0;
            bool canPaste = !box.IsReadOnly; // the clipboard is read only when you click Paste, never just to open the panel
            var list = new StackPanel();
            list.Children.Add(TextMenuItem("", "Cut", selected && !box.IsReadOnly, () => { if (hands.Copy(box.SelectedText)) box.SelectedText = ""; }));
            list.Children.Add(TextMenuItem("", "Copy", selected, () => hands.Copy(box.SelectedText)));
            list.Children.Add(TextMenuItem("", "Paste", canPaste, () =>
            {
                string t = hands.Read();
                if (t.Length == 0) return;
                int room = box.MaxLength > 0 ? box.MaxLength - (box.Text.Length - box.SelectionLength) : t.Length;
                if (room < t.Length) t = t.Substring(0, Math.Max(0, room));
                int start = box.SelectionStart;
                box.SelectedText = t;
                box.Select(start + t.Length, 0);
            }));
            list.Children.Add(TextMenuItem("", "Select all", box.Text.Length > 0, () => box.SelectAll()));
            var panel = new Border { Child = list, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(4), Width = 148 };
            panel.SetResourceReference(Border.BackgroundProperty, "SurfaceHover");
            panel.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            System.Windows.Automation.AutomationProperties.SetName(panel, "Text menu");
            panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = panel.DesiredSize.Width, h = panel.DesiredSize.Height;
            double maxX = Math.Max(0, layer.ActualWidth - w), maxY = Math.Max(0, layer.ActualHeight - h);
            Canvas.SetLeft(panel, Math.Max(0, Math.Min(at.X, maxX)));
            Canvas.SetTop(panel, Math.Max(0, Math.Min(at.Y, maxY)));
            layer.Children.Add(panel);
            _tmPanel = panel;
            _tmLayer = layer;
            if (!Reduced)
            {
                panel.Opacity = 0;
                panel.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
            }
        }

        private Button TextMenuItem(string glyph, string label, bool enabled, Action act)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock g = Glyph(glyph, 12, "Muted");
            g.Width = 22;
            sp.Children.Add(g);
            sp.Children.Add(Text(label, 12.5, "Cream", FontWeights.Normal, null));
            Button b = Btn("RowButton", sp, label, (s, e) => { CloseTextMenu(); act(); });
            b.Padding = new Thickness(10, 6, 10, 6);
            b.IsEnabled = enabled;
            return b;
        }

        private void CloseTextMenu()
        {
            if (_tmPanel == null) return;
            if (_tmLayer != null) _tmLayer.Children.Remove(_tmPanel);
            _tmPanel = null;
            _tmLayer = null;
        }
    }
}
