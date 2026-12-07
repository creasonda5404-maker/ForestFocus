using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Small comforts: the pin and the gear in the dashboard's header, the time line on cards, "Quit Forest Focus"
    /// in Settings, "Remind me" for a line of a note, and the calendar's eye and event links. The registration that
    /// brings the app back after a crash is in Comeback.cs.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private const string PinGlyph = "\uE718", PinFillGlyph = "\uE841", GearGlyph = "\uE713";
        private const string LinkGlyph = "\uE8A7", EyeGlyph = "\uE890", EyeOffGlyph = "\uED1A";

        /// <summary>The part's section in Settings: none (the Quit row sits at the end of DATA, see AddQuitRow).</summary>
        private void AddComfortsSettings(StackPanel sp)
        {
        }

        // ================================================================================ pin and gear (dashboard header)

        private Button _pinBtn, _gearBtn;
        private bool _pinned;
        private bool _comfortsTestDone;

        /// <summary>Pinned open: a click elsewhere and "Auto-collapse" do not fold it.</summary>
        public bool Pinned { get { return _pinned && _state.Mode == IslandMode.Dash; } }

        /// <summary>May this island's dashboard fold for this reason (the pin's rule)?</summary>
        public bool MayFold(FoldWhy why) { return DashPin.MayFold(Pinned, why); }

        /// <summary>The gear and the pin, left of the fold button. The fold button keeps its place at the right edge.</summary>
        private void AddDashPins(Button collapse)
        {
            _dashHeader.ColumnDefinitions.Insert(2, new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(collapse, 3);
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _gearBtn = Btn("Bare", GearGlyph, "Settings", (s, e) => GearClicked());
            _gearBtn.Visibility = Visibility.Collapsed;
            AutomationProperties.SetName(_gearBtn, "Settings for this tab");
            _pinBtn = Btn("Bare", PinGlyph, null, (s, e) => SetPinned(!_pinned));
            AutomationProperties.SetName(_pinBtn, "Pin");
            sp.Children.Add(_gearBtn);
            sp.Children.Add(_pinBtn);
            Grid.SetColumn(sp, 2);
            _dashHeader.Children.Add(sp);
            PaintPin();
            // a tab or a Tools view was chosen (both are radio buttons inside the dashboard): the gear follows
            _dashView.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((s, e) => UpdateGear()));
        }

        private void SetPinned(bool on)
        {
            if (_pinned == on) return;
            _pinned = on;
            // let go: "Auto-collapse" counts from now, not from when the mouse last left
            if (!on) _mouseLeftUtc = IsMouseOver ? DateTime.MaxValue : DateTime.UtcNow;
            PaintPin();
        }

        private void PaintPin()
        {
            if (_pinBtn == null) return;
            _pinBtn.Content = _pinned ? PinnedLook() : (object)PinGlyph;
            _pinBtn.ToolTip = _pinned ? "Pinned open. Click to let it fold again" : "Keep open";
            if (_pinned) _pinBtn.SetResourceReference(ForegroundProperty, "Sage");
            else _pinBtn.ClearValue(ForegroundProperty);
        }

        /// <summary>Pinned: the same pin, filled (the font's fill layer under its outline), so on and off differ by shape, not only by colour.</summary>
        private static Grid PinnedLook()
        {
            var g = new Grid();
            g.Children.Add(new TextBlock { Text = PinFillGlyph });
            g.Children.Add(new TextBlock { Text = PinGlyph });
            return g;
        }

        /// <summary>Something folds the dashboard (or puts a card in front): the pin follows its rule.</summary>
        private void PinOnFold(FoldWhy why)
        {
            if (_pinned && !DashPin.PinnedAfter(true, why)) SetPinned(false);
        }

        private string GearSection()
        {
            string tab = _tab == TabMusic ? "Music" : (_tab == TabTools ? "Tools" : (_tab == TabCalendar ? "Calendar" : ""));
            return GearTarget.Section(tab, _c.Settings.ToolsView);
        }

        private void UpdateGear()
        {
            if (_gearBtn == null) return;
            string section = GearSection();
            _gearBtn.Visibility = section == null ? Visibility.Collapsed : Visibility.Visible;
            if (section != null) _gearBtn.ToolTip = GearTarget.Tip(section);
        }

        /// <summary>Opens Settings scrolled to the section of the tab (and Tools view) that is showing.</summary>
        private void GearClicked()
        {
            string section = GearSection();
            if (section == null) return;
            ShowTab(TabSettings);
            Dispatcher.BeginInvoke(new Action(() => ScrollSettingsTo(section)), DispatcherPriority.Loaded);
        }

        /// <summary>Every tick: a game in front lets go of the pin and folds the dashboard; the card's line follows the mouse.</summary>
        private void TickComforts()
        {
            if (!_comfortsTestDone) ComfortsTestSteps();
            if (DashPin.GameLetsGo(_pinned, _c.GameOpen, _c.Exclusive || _c.FullscreenDisplay != null))
            {
                PinOnFold(FoldWhy.Game);
                Collapse();
            }
            CardLineHover();
        }

        /// <summary>Test runs only: --calendar-hidden=NAME hides that calendar (it stays connected).</summary>
        private void ComfortsTestSteps()
        {
            _comfortsTestDone = true;
            string hide = TestArgs.Get("calendar-hidden");
            if (!string.IsNullOrEmpty(hide)) _c.Calendar.SetHidden(hide, true);
        }

        // ================================================================================ the time line on a card

        private Border _cardLine;
        private ScaleTransform _cardLineScale;
        private CardClock _cardClock;
        private bool _cardLineHeld;

        /// <summary>A thin line at the card's bottom edge, hidden unless a card with a time of its own is up.</summary>
        private void AddCardLine()
        {
            _cardLineScale = new ScaleTransform(1, 1);
            _cardLine = new Border
            {
                Height = 2, CornerRadius = new CornerRadius(1), Margin = new Thickness(44, 0, 44, 10), VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false, Opacity = 0.6, Visibility = Visibility.Collapsed, RenderTransform = _cardLineScale, RenderTransformOrigin = new Point(0.5, 0.5),
            };
            _cardView.Children.Add(_cardLine);
            MouseEnter += (s, e) => CardLineHover();
            MouseLeave += (s, e) => CardLineHover();
        }

        /// <summary>A card was put up for so many seconds (0 = the eye break, or a card that stays until it is answered).</summary>
        private void CardLineFor(double seconds)
        {
            CardLineStop();
            bool stays = _notePending != null && _notePending.Sticky;
            var clock = new CardClock(DateTime.UtcNow, stays ? 0 : seconds);
            if (!clock.HasLine || Reduced) return;
            _cardClock = clock;
            _cardLineHeld = false;
            _cardLine.SetResourceReference(Border.BackgroundProperty, _state.Card == CardKind.Milestone ? "Gold" : "Sage");
            _cardLine.Visibility = Visibility.Visible;
            CardLineRun(DateTime.UtcNow);
        }

        private void CardLineRun(DateTime now)
        {
            double f = _cardClock.Fraction(now), left = _cardClock.SecondsLeft(now);
            _cardLineScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _cardLineScale.ScaleX = f;
            if (left <= 0) return;
            var a = new DoubleAnimation(f, 0, TimeSpan.FromSeconds(left));
            Timeline.SetDesiredFrameRate(a, 30);
            _cardLineScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        }

        private void CardLineStop()
        {
            _cardClock = null;
            if (_cardLine == null) return;
            _cardLineScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _cardLine.Visibility = Visibility.Collapsed;
        }

        /// <summary>
        /// The mouse on the card holds the line, and the card waits with it; when the mouse leaves, the line runs on
        /// and the card stays the time that was left. (--card-hold=1 in a test run: as if the mouse stayed on it.)
        /// </summary>
        private void CardLineHover()
        {
            if (_cardClock == null) return;
            if (_state.Mode != IslandMode.Card || _state.CardIsBreak) { CardLineStop(); return; }
            bool held = IsMouseOver || _mouseDown || TestArgs.Get("card-hold") == "1";
            if (held == _cardLineHeld) return;
            _cardLineHeld = held;
            DateTime now = DateTime.UtcNow;
            if (held)
            {
                _cardClock.Pause(now);
                _cardLineScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _cardLineScale.ScaleX = _cardClock.Fraction(now);
                return;
            }
            _cardClock.Resume(now);
            _state.ShowMessage(_state.Card, _cardClock.EndUtc);
            CardLineRun(now);
        }

        // ================================================================================ "Quit Forest Focus" (end of Settings)

        /// <summary>The last row of Settings: Quit, then an inline "Quit? Your timer stops." with Yes and No.</summary>
        private void AddQuitRow(StackPanel sp)
        {
            var host = new Border();
            Action ask = null, idle = null;
            idle = () =>
            {
                Button quit = Btn("Soft", "Quit", "Quit Forest Focus", (s, e) => ask());
                quit.Padding = new Thickness(14, 6, 14, 6);
                quit.FontSize = 12.5;
                host.Child = Row("Quit Forest Focus", "Closes it on every screen until you start it again", quit);
            };
            ask = () =>
            {
                var buttons = new StackPanel { Orientation = Orientation.Horizontal };
                Button yes = Small(Btn("Soft", "Yes", "Yes, quit", (s, e) => _c.Exit()));
                Button no = Small(Btn("Soft", "No", "No, keep it running", (s, e) => idle()));
                AutomationProperties.SetName(yes, "Quit now");
                AutomationProperties.SetName(no, "Keep running");
                yes.Margin = new Thickness(0, 0, 6, 0);
                no.Margin = new Thickness(0);
                buttons.Children.Add(yes);
                buttons.Children.Add(no);
                host.Child = Row("Quit? Your timer stops.", null, buttons);
            };
            idle();
            sp.Children.Add(host);
        }

        // ================================================================================ "Remind me" in Notes

        private Grid _noRemind;
        private TextBlock _noRemindLine;
        private string _noRemindText;
        private bool _noSaid, _noSayHooked;
        private string _noSaidText;

        /// <summary>The bell beside rename and delete: a reminder from the line the cursor is in.</summary>
        private Button NotesBellButton()
        {
            Button b = Btn("Bare", TimeService.BellGlyph, "Remind me of this line", (s, e) => NotesRemindOpen());
            AutomationProperties.SetName(b, "Remind me");
            return b;
        }

        private void NotesRemindOpen()
        {
            NotesRenameClose();
            NotesAskClose();
            string line = NoteLine.At(_noBox.Text, _noBox.CaretIndex);
            if (line.Length == 0)
            {
                NotesSay("Click into a line with words first", "Gold");
                return;
            }
            if (_noRemind == null) BuildNotesRemind();
            _noRemindText = line;
            _noRemindLine.Text = "Remind me: " + line;
            _noRemindLine.ToolTip = line;
            _noBar.Visibility = Visibility.Collapsed;
            _noRemind.Visibility = Visibility.Visible;
            if (_noSaid) NotesSay("Saved on this PC", "Muted");
        }

        /// <summary>A word of "Remind me" in the line under the note. Whatever the line says next gets its usual colour back.</summary>
        private void NotesSay(string text, string brush)
        {
            if (!_noSayHooked)
            {
                _noSayHooked = true;
                var prop = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
                TextBlock line = _noState;
                EventHandler changed = (s, e) =>
                {
                    if (!_noSaid || line.Text == _noSaidText) return;
                    _noSaid = false;
                    line.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                };
                prop.AddValueChanged(line, changed);
                Closed += (s, e) => prop.RemoveValueChanged(line, changed); // the descriptor would keep this window alive
            }
            _noSaid = false;
            _noState.Text = text;
            _noState.SetResourceReference(TextBlock.ForegroundProperty, brush);
            _noSaidText = text;
            _noSaid = brush != "Muted";
        }

        /// <summary>In place of the row of notes, like rename and delete: the line, and the reminders page's quick choices.</summary>
        private void BuildNotesRemind()
        {
            CultureInfo cu = CultureInfo.CurrentCulture;
            _noRemind = new Grid { Visibility = Visibility.Collapsed, Margin = new Thickness(2, 0, 0, 6) };
            _noRemind.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _noRemind.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _noRemind.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _noRemind.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _noRemindLine = Text("", 13, "Cream", FontWeights.Normal, null);
            _noRemindLine.TextTrimming = TextTrimming.CharacterEllipsis;
            _noRemindLine.VerticalAlignment = VerticalAlignment.Center;
            _noRemind.Children.Add(_noRemindLine);
            Button close = Btn("Bare", "\uE711", "No reminder", (s, e) => NotesRemindClose());
            close.Margin = new Thickness(4, 0, -6, 0);
            Grid.SetColumn(close, 1);
            _noRemind.Children.Add(close);
            var quick = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, -2, 0, 0) };
            quick.Children.Add(RemQuick("In 10 min", () => NotesRemindAt(_c.Time.LocalNow.AddMinutes(10))));
            quick.Children.Add(RemQuick("In 1 hour", () => NotesRemindAt(_c.Time.LocalNow.AddHours(1))));
            quick.Children.Add(RemQuick("Tomorrow " + RuleText.Clock(9, 0, cu), () => NotesRemindAt(_c.Time.LocalNow.Date.AddDays(1).AddHours(9))));
            Grid.SetRow(quick, 1);
            Grid.SetColumnSpan(quick, 2);
            _noRemind.Children.Add(quick);
            var top = _noBar.Parent as Panel;
            if (top != null) top.Children.Add(_noRemind);
        }

        private void NotesRemindAt(DateTime local)
        {
            var r = new Reminder { Id = "", Text = _noRemindText ?? "", On = true, Days = 0, At = ReminderPlan.OnceText(local) };
            bool ok = _c.Time.AddReminder(r);
            NotesRemindClose();
            if (ok) NotesSay("Reminder set. " + ReminderWords.Sentence(r, _c.Time.LocalNow, CultureInfo.CurrentCulture), "Sage");
            else NotesSay("50 reminders is the most. Delete one first.", "Gold");
        }

        private void NotesRemindClose()
        {
            if (_noRemind == null || _noRemind.Visibility != Visibility.Visible) return;
            _noRemind.Visibility = Visibility.Collapsed;
            _noBar.Visibility = Visibility.Visible;
        }

        // ================================================================================ calendar: hide one, open an event's link

        /// <summary>The eye beside a calendar on the Calendars page: shows or hides its events; it stays connected.</summary>
        private Button CalEyeButton(CalendarInfo c)
        {
            string name = c.Name;
            bool hidden = c.Hidden;
            Button eye = Btn("Icon", hidden ? EyeOffGlyph : EyeGlyph, (hidden ? "Show " : "Hide ") + name, (s, e) =>
            {
                _c.Calendar.SetHidden(name, !hidden);
                _c.SaveSettings();
                CalRenderList();
            });
            eye.Width = eye.Height = 30;
            eye.FontSize = 11;
            eye.VerticalAlignment = VerticalAlignment.Center;
            eye.Margin = new Thickness(10, 0, 0, 0);
            return eye;
        }

        /// <summary>An event that carries a link gets a small button at the end of its row. The tooltip shows the whole link.</summary>
        private void CalAddLink(Grid row, CalendarEvent ev)
        {
            string link = ev.Link ?? "";
            if (!EventLink.Check(link)) return;
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var tip = new TextBlock { Text = EventLink.Tip(link), TextWrapping = TextWrapping.Wrap, MaxWidth = 300 };
            Button b = Btn("Bare", LinkGlyph, null, (s, e) => { e.Handled = true; CalOpenLink(link, s as Button); });
            b.ToolTip = tip;
            b.VerticalAlignment = VerticalAlignment.Top;
            b.Margin = new Thickness(4, -6, -8, -6);
            AutomationProperties.SetName(b, "Open link");
            Grid.SetColumn(b, row.ColumnDefinitions.Count - 1);
            row.Children.Add(b);
        }

        /// <summary>Only on the owner's click, only a checked http(s) link, never while a game is open. A test run opens nothing.</summary>
        private void CalOpenLink(string link, Button from)
        {
            if (!EventLink.Check(link)) return;
            if (_c.GameOpen || _c.Exclusive)
            {
                if (from != null) from.ToolTip = "Not while a game is open";
                return;
            }
            if (TestArgs.Active) { _c.Calendar.Log("open link (dry): " + new Uri(link).Host); return; }
            try { Process.Start(new ProcessStartInfo(link) { UseShellExecute = true }); } catch (Exception) { }
        }
    }
}
