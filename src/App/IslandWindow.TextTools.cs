using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Text tools for the note: a small "Aa" button in the row above it opens a panel (the same inline panel as the
    /// right-click one) with letter case and line tools and a count line. A tool works on the selection, or on the
    /// whole note when nothing is selected, as one step that Ctrl+Z undoes.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private Button _ttButton;
        private Border _ttPanel;
        private TextBlock _ttScope, _ttCount;
        private readonly List<Button> _ttItems = new List<Button>();
        private bool _ttHooked, _ttTestSelected;
        private DispatcherTimer _ttSaid;
        private const double TextToolsWidth = 232;

        /// <summary>The "Aa" button of the row above the note.</summary>
        private Button TextToolsButton()
        {
            var aa = new TextBlock { Text = "Aa", FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 1) };
            aa.SetResourceReference(TextBlock.FontFamilyProperty, "UiFont");
            _ttButton = Btn("Bare", aa, "Text tools", (s, e) => { if (_ttPanel != null) CloseTextTools(); else OpenTextTools(); });
            return _ttButton;
        }

        /// <summary>Opens the panel under the row (a test run's way in too: the "Text tools" button is pressed).</summary>
        private void OpenTextTools()
        {
            Canvas layer;
            if (_noBox == null || _ttButton == null || !_tmLayers.TryGetValue(_noBox, out layer)) return;
            HookTextTools(layer);
            CloseTextMenu();
            CloseTextTools();
            if (TestArgs.Active && !_ttTestSelected) TextToolsTestSelect();

            var list = new StackPanel();
            _ttScope = Caption("");
            _ttScope.Margin = new Thickness(10, 6, 10, 0);
            list.Children.Add(_ttScope);
            _ttCount = Text("", 10.5, "Muted", FontWeights.Normal, null);
            _ttCount.Margin = new Thickness(10, 3, 10, 6);
            _ttCount.TextTrimming = TextTrimming.CharacterEllipsis;
            list.Children.Add(_ttCount);
            list.Children.Add(TextToolsLine());
            foreach (TextTool t in TextTools.CaseTools) list.Children.Add(TextToolItem(t));
            list.Children.Add(TextToolsLine());
            foreach (TextTool t in TextTools.LineTools) list.Children.Add(TextToolItem(t));

            var panel = new Border { Child = list, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(4), Width = TextToolsWidth };
            panel.SetResourceReference(Border.BackgroundProperty, "SurfaceHover");
            panel.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            System.Windows.Automation.AutomationProperties.SetName(panel, "Text tools panel");
            panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            // under the row, its right edge on the note's right edge
            Point under = _ttButton.TranslatePoint(new Point(0, _ttButton.ActualHeight + 2), layer);
            Canvas.SetLeft(panel, Math.Max(0, layer.ActualWidth - TextToolsWidth));
            Canvas.SetTop(panel, Math.Max(0, Math.Min(under.Y, layer.ActualHeight - panel.DesiredSize.Height)));
            layer.Children.Add(panel);
            _ttPanel = panel;
            UpdateTextTools();
            if (!Reduced)
            {
                panel.Opacity = 0;
                panel.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
            }
        }

        /// <summary>The panel closes like the right-click one: a click elsewhere in the view, Esc, the view going away.</summary>
        private void HookTextTools(Canvas layer)
        {
            if (_ttHooked) return;
            _ttHooked = true;
            var view = layer.Parent as Grid;
            if (view != null)
            {
                view.PreviewMouseLeftButtonDown += (s, e) => { if (_ttPanel != null && !_ttPanel.IsMouseOver && !_ttButton.IsMouseOver) CloseTextTools(); };
                view.IsVisibleChanged += (s, e) => { if (!view.IsVisible) CloseTextTools(); };
            }
            _noBox.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && _ttPanel != null) { CloseTextTools(); e.Handled = true; } };
            _noBox.PreviewMouseRightButtonUp += (s, e) => CloseTextTools();
            _noBox.SelectionChanged += (s, e) => UpdateTextTools();
        }

        private void CloseTextTools()
        {
            if (_ttSaid != null) _ttSaid.Stop();
            if (_ttPanel == null) return;
            var layer = _ttPanel.Parent as Canvas;
            if (layer != null) layer.Children.Remove(_ttPanel);
            _ttPanel = null;
            _ttItems.Clear();
        }

        private Border TextToolsLine()
        {
            var b = new Border { Height = 1, Margin = new Thickness(10, 3, 10, 3) };
            b.SetResourceReference(Border.BackgroundProperty, "Hairline");
            return b;
        }

        private Button TextToolItem(TextTool t)
        {
            string label = TextTools.Label(t);
            Button b = Btn("RowButton", Text(label, 12.5, "Cream", FontWeights.Normal, null), label, (s, e) => UseTextTool(t));
            b.Padding = new Thickness(10, 4, 10, 5);
            _ttItems.Add(b);
            return b;
        }

        /// <summary>What the tools would work on (the selection or the whole note), and how much of it there is.</summary>
        private void UpdateTextTools()
        {
            if (_ttPanel == null || _noBox == null) return;
            if (_ttSaid != null && _ttSaid.IsEnabled) return; // "Already like that" stays its moment
            bool selected = _noBox.SelectionLength > 0;
            string text = selected ? _noBox.SelectedText : _noBox.Text;
            _ttScope.Text = selected ? "SELECTION" : "WHOLE NOTE";
            _ttCount.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            _ttCount.Text = TextTools.CountLine(text);
            foreach (Button b in _ttItems) b.IsEnabled = text.Length > 0;
        }

        /// <summary>
        /// Uses one tool. The text is replaced through the box's own selection, so the box keeps it as one step of
        /// its own: Ctrl+Z gives the text back as it was. The note saves itself as after any typing.
        /// </summary>
        private void UseTextTool(TextTool t)
        {
            if (_noBox == null) return;
            bool selected = _noBox.SelectionLength > 0;
            int start = selected ? _noBox.SelectionStart : 0, length = selected ? _noBox.SelectionLength : _noBox.Text.Length;
            string before = _noBox.Text.Substring(start, length);
            string after = TextTools.Apply(t, before, CultureInfo.CurrentCulture);
            if (after == before) { TextToolsSay("Already like that"); return; }
            if (_noBox.MaxLength > 0 && _noBox.Text.Length - length + after.Length > _noBox.MaxLength) { TextToolsSay("Too long for the note"); return; }
            string whole = _noBox.Text;
            int caret = _noBox.CaretIndex;
            _noBox.Select(start, length);
            _noBox.SelectedText = after;
            if (TestArgs.Active) TextToolsUndoCheck(t, selected, whole); // before the selection is set: redo selects again
            if (selected) _noBox.Select(start, after.Length);
            else _noBox.Select(Math.Min(caret, _noBox.Text.Length), 0);
            if (!TestArgs.Active) TakeKeyboard(_noBox); // so that Ctrl+Z works right away
            UpdateTextTools();
        }

        /// <summary>The count line says a word for a moment instead ("Already like that").</summary>
        private void TextToolsSay(string words)
        {
            if (_ttCount == null) return;
            _ttCount.Text = words;
            _ttCount.SetResourceReference(TextBlock.ForegroundProperty, "Gold");
            if (_ttSaid == null)
            {
                _ttSaid = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
                _ttSaid.Tick += (s, e) => { _ttSaid.Stop(); UpdateTextTools(); };
            }
            _ttSaid.Stop();
            _ttSaid.Start();
        }

        /// <summary>Test runs only: --text-select=START;LENGTH selects part of the note before the panel opens.</summary>
        private void TextToolsTestSelect()
        {
            _ttTestSelected = true;
            string v = TestArgs.Get("text-select");
            if (v == null) return;
            string[] p = v.Split(';');
            int a, n;
            if (p.Length == 2 && int.TryParse(p[0], out a) && int.TryParse(p[1], out n) && a >= 0 && n >= 0 && a + n <= _noBox.Text.Length) _noBox.Select(a, n);
        }

        /// <summary>
        /// Test runs only, with --text-undo=1: the box's own undo is asked right after the tool, then its redo, and
        /// what came back is written to snapshots.txt. The note ends as the tool left it.
        /// </summary>
        private void TextToolsUndoCheck(TextTool t, bool selected, string whole)
        {
            if (TestArgs.Get("text-undo") != "1") return;
            string done = _noBox.Text;
            bool undo = _noBox.Undo() && _noBox.Text == whole;
            bool redo = _noBox.Redo() && _noBox.Text == done;
            ShelfService.Dry("text tools " + TextTools.Label(t) + " on the " + (selected ? "selection" : "whole note") + ": one undo gives the note back as it was: "
                + (undo ? "yes" : "NO") + "; redo: " + (redo ? "yes" : "NO") + "; saved note now equals the box: " + (_c.Notes == _noBox.Text ? "yes" : "NO"));
        }
    }
}
