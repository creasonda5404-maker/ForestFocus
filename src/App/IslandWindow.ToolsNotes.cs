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
    /// <summary>Tools > Notes: up to twelve named notes that save themselves, with a word count.</summary>
    internal sealed partial class IslandWindow
    {
        private TextBox _noBox;
        private TextBlock _noState;
        private bool _noSetting;
        private TextBlock _noCount;
        private WrapPanel _noChips;
        private Grid _noBar, _noRename, _noAsk;
        private Button _noAdd, _noRenameBtn, _noDeleteBtn, _noNameOk;
        private TextBox _noName;
        private TextBlock _noAskTitle, _noAskLine;
        private string _noChipSig;
        private NotePage _noShown;          // the note the box shows
        private bool _noTestDone;

        private Grid BuildNotesView()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // the row of notes, and in its place the rename field or the delete question while they are open
            var top = new Grid();
            _noBar = new Grid();
            _noBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _noBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _noChips = new WrapPanel();
            _noBar.Children.Add(_noChips);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4, 0, -6, 0) };
            _noRenameBtn = Btn("Bare", "", "Rename this note", (s, e) => NotesRenameOpen());
            _noDeleteBtn = Btn("Bare", "", "Delete this note", (s, e) => NotesAskOpen());
            tools.Children.Add(NotesBellButton());
            tools.Children.Add(TextToolsButton());
            tools.Children.Add(_noRenameBtn);
            tools.Children.Add(_noDeleteBtn);
            Grid.SetColumn(tools, 1);
            _noBar.Children.Add(tools);
            top.Children.Add(_noBar);
            top.Children.Add(BuildNotesRename());
            top.Children.Add(BuildNotesAsk());
            g.Children.Add(top);

            var card = new Border { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Padding = new Thickness(12, 8, 6, 8), Margin = new Thickness(0, 2, 0, 0) };
            card.SetResourceReference(Border.BackgroundProperty, "Surface");
            card.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            var inner = new Grid();
            _noBox = new TextBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 13, AcceptsReturn = true, AcceptsTab = false,
                TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxLength = 100000, ContextMenu = null, Padding = new Thickness(0, 0, 6, 0) };
            _noBox.SetResourceReference(TextBox.ForegroundProperty, "Cream");
            _noBox.SetResourceReference(TextBox.CaretBrushProperty, "Sage");
            _noBox.SetResourceReference(TextBox.FontFamilyProperty, "UiFont");
            _noBox.SetResourceReference(TextBox.SelectionBrushProperty, "Sage");
            System.Windows.Automation.AutomationProperties.SetName(_noBox, "Notes");
            _noBox.PreviewMouseLeftButtonDown += (s, e) => TakeKeyboard(_noBox);
            TextBlock hint = Note("Write anything. It saves itself.", 13, "Muted");
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(2, 0, 0, 0);
            _noBox.TextChanged += (s, e) =>
            {
                hint.Visibility = _noBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                _noCount.Text = NoteCount.Line(_noBox.Text);
                if (_noSetting) return;
                // the box shows another note than the open one: show the open one, never write over it
                if (!ReferenceEquals(_noShown, _c.Book.Current)) { RefreshNotes(); return; }
                _c.SetNotes(_noBox.Text, this);
                _noState.Text = "Saving…";
            };
            inner.Children.Add(hint);
            inner.Children.Add(_noBox);
            card.Child = inner;
            Grid.SetRow(card, 1);
            g.Children.Add(card);

            var foot = new Grid();
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _noState = Text("Saved on this PC", 10.5, "Muted", FontWeights.Normal, null);
            _noState.Margin = new Thickness(4, 7, 0, 0);
            _noState.TextTrimming = TextTrimming.CharacterEllipsis;
            foot.Children.Add(_noState);
            _noCount = Text(NoteCount.Line(""), 10.5, "Muted", FontWeights.Normal, null);
            _noCount.Margin = new Thickness(10, 7, 4, 0);
            Grid.SetColumn(_noCount, 1);
            foot.Children.Add(_noCount);
            Grid.SetRow(foot, 2);
            g.Children.Add(foot);
            TextMenu(_noBox, g);
            return g;
        }

        private Grid BuildNotesRename()
        {
            _noRename = new Grid { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 6) };
            _noRename.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _noRename.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Border field = Field(out _noName, "Name of this note", "Name of this note");
            _noName.MaxLength = 40;
            _noName.TextChanged += (s, e) => NotesNameCheck();
            _noName.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; NotesRenameSave(); }
                else if (e.Key == Key.Escape) { e.Handled = true; NotesRenameClose(); }
            };
            _noRename.Children.Add(field);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, -6, 0) };
            _noNameOk = Btn("Bare", "", "Save the name", (s, e) => NotesRenameSave());
            buttons.Children.Add(_noNameOk);
            buttons.Children.Add(Btn("Bare", "", "Keep the old name", (s, e) => NotesRenameClose()));
            Grid.SetColumn(buttons, 1);
            _noRename.Children.Add(buttons);
            return _noRename;
        }

        private Grid BuildNotesAsk()
        {
            _noAsk = new Grid { Visibility = Visibility.Collapsed, Margin = new Thickness(2, 0, 0, 8) };
            _noAsk.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _noAsk.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _noAskTitle = Text("", 13, "Cream", FontWeights.Normal, null);
            _noAskTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            _noAskLine = Text("", 11, "Muted", FontWeights.Normal, null);
            _noAskLine.TextTrimming = TextTrimming.CharacterEllipsis;
            words.Children.Add(_noAskTitle);
            words.Children.Add(_noAskLine);
            _noAsk.Children.Add(words);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Button keep = Small(Btn("Soft", "Keep", "Keep this note", (s, e) => NotesAskClose()));
            Button del = Small(Btn("Soft", "Delete", "Delete it for good", (s, e) => NotesDelete()));
            del.SetResourceReference(ForegroundProperty, "Gold");
            keep.Margin = new Thickness(8, 0, 6, 0);
            del.Margin = new Thickness(0);
            buttons.Children.Add(keep);
            buttons.Children.Add(del);
            Grid.SetColumn(buttons, 1);
            _noAsk.Children.Add(buttons);
            return _noAsk;
        }

        /// <summary>Another island changed the notes, or they were just written to disk.</summary>
        public void NotesChanged(bool saved)
        {
            if (_noBox == null) return;
            if (saved) { _noState.Text = "Saved on this PC"; return; }
            RefreshNotes();
        }

        private void RefreshNotes()
        {
            if (_noBox == null) return;
            Notebook book = _c.Book;
            NotesChips(book);
            // never rewrite the text under your cursor, unless another note was opened
            // (told apart by the note itself, not its place: deleting the first note puts another one in its place)
            if (_noBox.IsKeyboardFocused && ReferenceEquals(_noShown, book.Current)) return;
            string text = book.Current.Text ?? "";
            _noShown = book.Current;
            if (_noBox.Text != text)
            {
                _noSetting = true;
                _noBox.Text = text;
                _noSetting = false;
            }
            if (!_noTestDone && TestArgs.Active && _noBox.ActualWidth > 0) NotesTestSteps();
        }

        private void NotesChips(Notebook book)
        {
            var names = new List<string>();
            foreach (NotePage p in book.Pages) names.Add(p.Name);
            string sig = string.Join("\n", names) + "\n" + book.Open;
            if (sig == _noChipSig) return;
            _noChipSig = sig;
            _noChips.Children.Clear();
            string group = "nb" + Guid.NewGuid().ToString("N");
            for (int i = 0; i < book.Pages.Count; i++)
            {
                int at = i;
                string name = book.Pages[i].Name;
                // quiet tabs (the accent stays with the Tools row above): the open note sits on a soft pill
                var label = new TextBlock { Text = name, MaxWidth = 104, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(11, 0, 11, 0) };
                var rb = new RadioButton { Content = label, GroupName = group, IsChecked = i == book.Open, ToolTip = name };
                rb.SetResourceReference(StyleProperty, "Tab");
                System.Windows.Automation.AutomationProperties.SetName(rb, "Open note " + name);
                var pill = new Border { Child = rb, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 4, 6) };
                if (i == book.Open)
                {
                    pill.SetResourceReference(Border.BackgroundProperty, "Surface");
                    pill.SetResourceReference(Border.BorderBrushProperty, "Hairline");
                }
                rb.Checked += (s, e) =>
                {
                    if (!_c.Book.OpenAt(at)) return;
                    NotesRenameClose();
                    NotesAskClose();
                    _c.NotebookChanged(this);
                    RefreshNotes();
                };
                _noChips.Children.Add(pill);
            }
            _noAdd = Btn("Bare", "", book.CanAdd ? "New note" : "Twelve notes is the most", (s, e) => NotesAdd());
            _noAdd.Margin = new Thickness(0, 0, 0, 6);
            _noAdd.IsEnabled = book.CanAdd;
            _noAdd.Opacity = book.CanAdd ? 1 : 0.35;
            _noChips.Children.Add(_noAdd);
            bool several = book.Pages.Count > 1;
            _noDeleteBtn.IsEnabled = several;
            _noDeleteBtn.Opacity = several ? 1 : 0.35;
            _noDeleteBtn.ToolTip = several ? "Delete this note" : "The last note cannot be deleted";
        }

        private void NotesAdd()
        {
            if (!_c.Book.Add()) return;
            NotesRenameClose();
            NotesAskClose();
            _c.NotebookChanged(this);
            RefreshNotes();
        }

        // ------------------------------------------------------------ rename

        private void NotesRenameOpen()
        {
            NotesAskClose();
            _noName.Text = _c.Book.Current.Name;
            _noBar.Visibility = Visibility.Collapsed;
            _noRename.Visibility = Visibility.Visible;
            NotesNameCheck();
            if (TestArgs.Active) return; // a test run never takes the keyboard
            TakeKeyboard(_noName);
            _noName.SelectAll();
        }

        private void NotesNameCheck()
        {
            if (_noRename.Visibility != Visibility.Visible) return;
            string problem = _c.Book.NameProblem(_c.Book.Open, _noName.Text);
            _noNameOk.IsEnabled = problem == null;
            _noNameOk.Opacity = problem == null ? 1 : 0.35;
            _noState.Text = problem ?? "Enter saves · Esc keeps the old name";
            _noState.SetResourceReference(TextBlock.ForegroundProperty, problem == null ? "Muted" : "Gold");
        }

        private void NotesRenameSave()
        {
            if (!_c.Book.Rename(_c.Book.Open, _noName.Text)) { NotesNameCheck(); return; }
            NotesRenameClose();
            _c.NotebookChanged(this);
            RefreshNotes();
        }

        private void NotesRenameClose()
        {
            if (_noRename == null || _noRename.Visibility != Visibility.Visible) return;
            _noRename.Visibility = Visibility.Collapsed;
            _noBar.Visibility = Visibility.Visible;
            _noState.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            _noState.Text = "Saved on this PC";
        }

        // ------------------------------------------------------------ delete

        private void NotesAskOpen()
        {
            if (_c.Book.Pages.Count <= 1) return;
            NotesRenameClose();
            NotePage p = _c.Book.Current;
            int words = NoteCount.Words(p.Text);
            _noAskTitle.Text = "Delete “" + p.Name + "”?";
            _noAskLine.Text = words == 0 ? "It is empty." : (words == 1 ? "Its one word is gone for good." : "Its " + words.ToString("N0", CultureInfo.InvariantCulture) + " words are gone for good.");
            _noBar.Visibility = Visibility.Collapsed;
            _noAsk.Visibility = Visibility.Visible;
        }

        private void NotesAskClose()
        {
            if (_noAsk == null || _noAsk.Visibility != Visibility.Visible) return;
            _noAsk.Visibility = Visibility.Collapsed;
            _noBar.Visibility = Visibility.Visible;
        }

        private void NotesDelete()
        {
            NotesAskClose();
            if (!_c.Book.Delete(_c.Book.Open)) return;
            _c.NotebookChanged(this);
            RefreshNotes();
        }

        /// <summary>Test runs only: --notes-step=rename|ask|name:TEXT, --text-menu=Notes (the right-click panel).</summary>
        private void NotesTestSteps()
        {
            _noTestDone = true;
            string step = TestArgs.Get("notes-step");
            if (step == "rename") NotesRenameOpen();
            else if (step == "ask") NotesAskOpen();
            else if (step != null && step.StartsWith("name:", StringComparison.Ordinal)) { NotesRenameOpen(); _noName.Text = step.Substring(5); }
            if (TestArgs.Get("text-menu") == "Notes") { _noBox.Select(0, Math.Min(5, _noBox.Text.Length)); OpenTextMenu(_noBox, new Point(150, 60)); }
        }
    }
}
