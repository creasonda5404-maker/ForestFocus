using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// The Tools tab's Automations view: the list of rules ("when this happens, do that") and, as a second page, the
    /// editor of one rule. Nothing here runs while the view is closed.
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private const string RuAdd = "", RuLess = "", RuRun = "", RuBack = "", RuPaste = "";

        private sealed class RuleRow
        {
            public Rule Rule;
            public string Does;
            public RuleState State;
            public TextBlock Second;
            public Button Edit;
        }

        // the list
        private Grid _ruList, _ruEdit;
        private TextBlock _ruCaption, _ruNone;
        private Button _ruNew;
        private StackPanel _ruStack;
        private readonly List<RuleRow> _ruRows = new List<RuleRow>();
        private string _ruSig = "\n";
        private int _ruEnv = -1, _ruSettingsSeen;
        private DateTime _ruFlashUtc = DateTime.MaxValue;   // when the first short-lived text on screen ("Done", a reason) ends; MaxValue = none
        private DateTime _ruIdeaUtc = DateTime.MinValue;

        // the editor
        private Rule _ruDraft, _ruOriginal;                 // the rule being edited, and as it was when the editor opened (null = a new rule)
        private bool _ruDoActive;                           // which slot the choices belong to: WHEN (false) or DO (true)
        private string _ruWhenSubject, _ruDoSubject;
        private Border _ruWhenSlot, _ruDoSlot;
        private TextBlock _ruWhenText, _ruDoText, _ruHint, _ruOpenLine;
        private Button _ruSave, _ruDelete, _ruRunBtn;
        private StackPanel _ruChoices, _ruOptions, _ruExtras;
        private DateTime _ruDeleteUtc = DateTime.MinValue, _ruBackUtc = DateTime.MinValue, _ruOpenedUtc = DateTime.MinValue;
        private string _ruDiskPath;                         // the path the disk was last asked about
        private bool _ruDiskKnown, _ruDiskThere;
        private List<KeyValuePair<string, string>> _ruPrograms; // mixer key and name of the programs that have sound; null = not read yet
        private bool _ruProgramsAsked;
        private string _ruFirstKey = "", _ruFirstName = ""; // the program the rule had when the editor opened: listed first

        private Grid BuildRulesView()
        {
            var g = new Grid();
            _ruList = BuildRulesList();
            _ruEdit = new Grid { Visibility = Visibility.Collapsed };
            g.Children.Add(_ruList);
            g.Children.Add(_ruEdit);
            FillRulesList();
            return g;
        }

        // ================================================================================ the list

        private Grid BuildRulesList()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var head = new Grid { Height = 30, Margin = new Thickness(0, 0, 0, 4) };
            _ruCaption = Caption("YOUR RULES");
            _ruCaption.VerticalAlignment = VerticalAlignment.Center;
            _ruNone = Text("No rules yet", 13, "Cream", FontWeights.Normal, null);
            _ruNone.VerticalAlignment = VerticalAlignment.Center;
            _ruNew = Small(IconText(RuAdd, "New rule", "Make a new rule", (s, e) => OpenRuleEditor(null)));
            _ruNew.Margin = new Thickness(0);
            _ruNew.HorizontalAlignment = HorizontalAlignment.Right;
            _ruNew.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(_ruNew, "New rule");
            ToolTipService.SetShowOnDisabled(_ruNew, true);
            head.Children.Add(_ruCaption);
            head.Children.Add(_ruNone);
            head.Children.Add(_ruNew);
            g.Children.Add(head);

            _ruStack = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            ScrollViewer sv = ScrollerSmart(_ruStack);
            Grid.SetRow(sv, 1);
            g.Children.Add(sv);
            return g;
        }

        /// <summary>Everything the rows are made from. The list is rebuilt only when this changes.</summary>
        private string RulesSig()
        {
            var sb = new System.Text.StringBuilder();
            foreach (Rule r in _c.Auto.Rules)
                sb.Append(r.Id).Append('\t').Append(r.On ? '1' : '0').Append(r.When).Append('\t').Append(r.WhenArg).Append('\t').Append(r.Do).Append('\t').Append(r.DoArg).Append('\n');
            return sb.ToString();
        }

        /// <summary>What the rows depend on besides the rules: are the rules paused, is a calendar connected, are battery levels read.</summary>
        private int RulesEnv()
        {
            Automations a = _c.Auto;
            return (a.Paused ? 1 : 0) | (a.CalendarConnected ? 2 : 0) | (a.BatteryOn ? 4 : 0);
        }

        private void FillRulesList()
        {
            Automations a = _c.Auto;
            List<Rule> rules = a.Rules;
            CultureInfo cu = CultureInfo.CurrentCulture;
            _ruSig = RulesSig();
            _ruEnv = RulesEnv();

            bool paused = a.Paused;
            _ruCaption.Text = paused ? "PAUSED UNTIL " + a.PausedUntilLocal.ToString("t", cu).ToUpper(cu) : "YOUR RULES";
            _ruCaption.ToolTip = paused ? RuleText.PausedTip : null;
            _ruCaption.Visibility = rules.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _ruNone.Visibility = rules.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            bool room = rules.Count < RuleCheck.MaxRules;
            _ruNew.IsEnabled = room;
            _ruNew.ToolTip = room ? "Make a new rule" : "40 rules is the most. Delete one first.";

            _ruStack.Children.Clear();
            _ruRows.Clear();
            if (rules.Count == 0)
            {
                TextBlock note = Note("A rule does one small thing for you when something happens. Click an idea to add it.", 12.5, "Muted");
                note.Margin = new Thickness(0, 0, 0, 8);
                _ruStack.Children.Add(note);
            }
            foreach (Rule rule in rules) _ruStack.Children.Add(NewRuleRow(rule, cu));

            List<Rule> ideas = RuleIdeas.For(rules);
            if (ideas.Count > 0)
            {
                TextBlock cap = Caption("IDEAS");
                cap.Margin = new Thickness(0, rules.Count == 0 ? 2 : 12, 0, 6);
                _ruStack.Children.Add(cap);
                foreach (Rule idea in ideas) _ruStack.Children.Add(NewIdeaRow(idea, cu));
            }
            PaintRuleRows();
        }

        private static StackPanel RuleTexts(string first, string firstBrush, string second, out TextBlock secondText)
        {
            var texts = new StackPanel();
            TextBlock a = Text(first, 13, firstBrush, FontWeights.Normal, null);
            a.TextTrimming = TextTrimming.CharacterEllipsis;
            secondText = Text(second, 11, "Muted", FontWeights.Normal, null);
            secondText.TextTrimming = TextTrimming.CharacterEllipsis;
            texts.Children.Add(a);
            texts.Children.Add(secondText);
            return texts;
        }

        private Grid NewRuleRow(Rule rule, CultureInfo cu)
        {
            Rule r = rule;
            string when = RuleText.When(r.When, r.WhenArg, cu), does = RuleText.Does(r.When, r.Do, r.DoArg);
            if (when.Length == 0) when = RuleText.WhenPlaceholder;
            if (does.Length == 0) does = RuleText.DoPlaceholder;
            var row = new RuleRow { Rule = r, Does = does, State = RuleCheck.State(r) };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // a rule that is switched off stays readable: its first line is drawn quieter, nothing is faded
            row.Edit = Btn("RowButton", RuleTexts(when, r.On ? "Cream" : "Muted", does, out row.Second), "Edit this rule", (s, e) => OpenRuleEditor(r.Id));
            row.Edit.Margin = new Thickness(-10, 0, 0, 0);
            AutomationProperties.SetName(row.Edit, "Edit · " + when + " · " + does);
            grid.Children.Add(row.Edit);

            Button run = Btn("Bare", RuRun, "Run it now", (s, e) => _c.Auto.RunNow(r, r.Id));
            run.Margin = new Thickness(6, 0, 0, 0);
            run.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(run, "Run now · " + when + " · " + does);
            Grid.SetColumn(run, 1);
            grid.Children.Add(run);

            var on = new CheckBox { IsChecked = r.On, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            on.SetResourceReference(StyleProperty, "Switch");
            AutomationProperties.SetName(on, when + " · " + does);
            on.Click += (s, e) => _c.Auto.SetOn(r.Id, on.IsChecked == true);
            Grid.SetColumn(on, 2);
            grid.Children.Add(on);

            if (row.State != RuleState.Ready)
            {
                // it cannot run: nothing to switch and nothing to try, but a click still opens it (to finish or delete it)
                on.IsEnabled = false;
                on.Opacity = 0.45;
                run.Visibility = Visibility.Hidden;
            }
            _ruRows.Add(row);
            return grid;
        }

        private Button NewIdeaRow(Rule idea, CultureInfo cu)
        {
            string when = RuleText.When(idea.When, idea.WhenArg, cu), does = RuleText.Does(idea.When, idea.Do, idea.DoArg);
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock second;
            grid.Children.Add(RuleTexts(when, "Cream", does, out second));
            TextBlock plus = Glyph(RuAdd, 12, "Muted");
            plus.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(plus, 1);
            grid.Children.Add(plus);
            Button b = Btn("RowButton", grid, "Add this rule", (s, e) =>
            {
                // the next idea slides up under the pointer: a double click must not add that one too
                DateTime now = DateTime.UtcNow;
                if ((now - _ruIdeaUtc).TotalMilliseconds < 500) return;
                _ruIdeaUtc = now;
                _c.Auto.Add(idea.Copy());
            });
            b.Margin = new Thickness(-10, 0, 0, 0);
            b.Padding = new Thickness(10, 7, 14, 7); // the plus sits under the middle of the switches above
            AutomationProperties.SetName(b, "Add idea · " + when + " · " + does);
            return b;
        }

        /// <summary>The second line and the tooltip of every row: what the rule does, or what the owner should know about it right now.</summary>
        private void PaintRuleRows()
        {
            Automations a = _c.Auto;
            DateTime now = DateTime.UtcNow;
            CultureInfo cu = CultureInfo.CurrentCulture;
            DateTime ends = DateTime.MaxValue;
            foreach (RuleRow row in _ruRows)
            {
                Rule r = row.Rule;
                RuleResult res = a.Result(r.Id);
                string text = row.Does, brush = "Muted";
                FontWeight weight = FontWeights.Normal;
                double ran = res == null ? -1 : (now - res.ManualUtc).TotalSeconds;
                if (res != null && ran >= 0 && ran < (res.ManualReason == null ? 1.5 : 5))
                {
                    // "Run now" just answered
                    DateTime end = res.ManualUtc.AddSeconds(res.ManualReason == null ? 1.5 : 5);
                    if (end < ends) ends = end;
                    if (res.ManualReason == null) { text = RuleText.Done; brush = "Sage"; weight = FontWeights.SemiBold; }
                    else { text = res.ManualReason; brush = "Gold"; }
                }
                else if (row.State == RuleState.NotComplete) { text = RuleText.NotComplete; brush = "Gold"; }
                else if (row.State == RuleState.OtherVersion) { text = RuleText.OtherVersion; brush = "Gold"; }
                else if (r.On && r.When == TriggerKind.EventSoon.ToString() && !a.CalendarConnected) { text = RuleText.NeedsCalendar; brush = "Gold"; }
                else if (r.On && r.When == TriggerKind.BatteryLow.ToString() && !a.BatteryOn) { text = RuleText.NeedsBattery; brush = "Gold"; }
                else if (res != null && res.Problem != null && res.ProblemWasItsOwn && res.Problem != RuleText.GameInFront) { text = "Last time: " + res.Problem; brush = "Gold"; }

                if (row.Second.Text != text) row.Second.Text = text;
                if (!Equals(row.Second.Tag, brush)) { row.Second.Tag = brush; row.Second.SetResourceReference(TextBlock.ForegroundProperty, brush); }
                if (row.Second.FontWeight != weight) row.Second.FontWeight = weight;

                string tip = "Edit this rule";
                if (res != null && res.Problem != null) tip += " · last time it could not: " + res.Problem.TrimEnd('.');
                else if (res != null && res.LastRanLocal != DateTime.MinValue)
                    tip += " · last ran " + (res.LastRanLocal.Date == TestArgs.LocalNow.Date ? "today" : "on " + res.LastRanLocal.ToString("d MMM", cu)) + " at " + res.LastRanLocal.ToString("t", cu);
                if (!Equals(row.Edit.ToolTip, tip)) row.Edit.ToolTip = tip;
            }
            _ruFlashUtc = ends;
        }

        /// <summary>About once a second while the view is on screen, and at once when it opens. Short-lived texts time out here (no timer of their own).</summary>
        private void RefreshRules()
        {
            if (_ruStack == null) return;
            if (_ruDraft != null)
            {
                if (_ruDeleteUtc != DateTime.MinValue && (DateTime.UtcNow - _ruDeleteUtc).TotalSeconds >= 5) DisarmRuleDelete();
                if (_ruFlashUtc <= DateTime.UtcNow) PaintRuleEditor();
                return;
            }
            if (RulesEnv() != _ruEnv) FillRulesList();
            else if (_ruFlashUtc <= DateTime.UtcNow) PaintRuleRows();
        }

        /// <summary>The view came on screen / left it. It has no timers and reads nothing by itself: there is nothing to start or stop.</summary>
        private void RulesActive(bool on) { }

        /// <summary>The list of rules changed (here or on another island), or a rule just ran.</summary>
        public void RulesChanged()
        {
            if (_ruStack == null) return;
            Automations a = _c.Auto;
            if (_ruDraft != null && _ruOriginal != null)
            {
                // the rule in the editor was changed or removed elsewhere: back to the list, nothing is saved over it
                Rule now = a.Find(_ruOriginal.Id);
                if (now == null || !now.SameAs(_ruOriginal)) CloseRuleEditor(false);
            }
            if (RulesSig() != _ruSig || RulesEnv() != _ruEnv) FillRulesList();
            else PaintRuleRows();
            if (_ruDraft != null) PaintRuleEditor();
            if (a.SettingsTouched != _ruSettingsSeen)
            {
                // a rule switched the light, the lyrics or the theme: an open Settings tab is filled again, as it is
                // whenever it is opened, and stays where it was scrolled to
                _ruSettingsSeen = a.SettingsTouched;
                if (_tab == TabSettings && _settingsHost != null)
                {
                    var sv = _settingsHost.Child as ScrollViewer;
                    double y = sv == null ? 0 : sv.VerticalOffset;
                    FillSettings();
                    sv = _settingsHost.Child as ScrollViewer;
                    if (sv != null && y > 0) sv.ScrollToVerticalOffset(y);
                }
            }
        }

        /// <summary>Rows for the Settings tab: none. Every rule has its own switch in the list.</summary>
        private void AddRulesSettings(StackPanel sp) { }

        // ================================================================================ the editor

        /// <summary>The list and the editor are two pages of the same area; one replaces the other, with the tabs' own motion.</summary>
        private void ShowRulePage(bool editor, bool animate)
        {
            Grid show = editor ? _ruEdit : _ruList, hide = editor ? _ruList : _ruEdit;
            hide.Visibility = Visibility.Collapsed;
            show.Visibility = Visibility.Visible;
            show.BeginAnimation(OpacityProperty, null);
            show.RenderTransform = null;
            if (!animate || Reduced || !Showing(TabTools)) return;
            show.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
            var slide = new TranslateTransform(editor ? 14 : -14, 0);
            show.RenderTransform = slide;
            slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        private static string RuleWhenSubject(string when)
        {
            TriggerKind k;
            if (!RuleCheck.TryTrigger(when, out k)) return null;
            switch (k)
            {
                case TriggerKind.SessionStart: case TriggerKind.SessionEnd: return "Focus";
                case TriggerKind.BreakStart: case TriggerKind.BreakEnd: return "Eye break";
                case TriggerKind.GameStart: case TriggerKind.GameEnd: return "Game";
                case TriggerKind.Lock: case TriggerKind.Unlock: return "PC lock";
                case TriggerKind.MusicStart: case TriggerKind.MusicStop: return "Music";
                case TriggerKind.DailyTime: return "Time";
                case TriggerKind.BatteryLow: return "Battery";
                case TriggerKind.EventSoon: return "Calendar";
                case TriggerKind.TimerEnd: return "Timer";
            }
            return null;
        }

        private static string RuleDoSubject(string does)
        {
            ActionKind k;
            if (!RuleCheck.TryAction(does, out k)) return null;
            switch (k)
            {
                case ActionKind.MusicPause: case ActionKind.MusicPlay: case ActionKind.MusicNext: return "Music";
                case ActionKind.VolumeSet: case ActionKind.VolumeMute: case ActionKind.VolumeUnmute: return "Volume";
                case ActionKind.AppMute: case ActionKind.AppUnmute: return "Program sound";
                case ActionKind.FocusStart: case ActionKind.FocusPause: case ActionKind.FocusEnd: return "Focus";
                case ActionKind.TimerStart: return "Timer";
                case ActionKind.Message: return "Message";
                case ActionKind.Open: return "Open";
                case ActionKind.LightOn: case ActionKind.LightOff: return "Light";
                case ActionKind.LyricsOn: case ActionKind.LyricsOff: return "Lyrics";
                case ActionKind.Style: return "Theme";
                case ActionKind.BrightnessSet: return "Brightness";
            }
            return null;
        }

        /// <summary>Opens the editor: on a rule of the list (by its id), or empty for a new rule (null).</summary>
        private void OpenRuleEditor(string id)
        {
            Rule source = id == null ? null : _c.Auto.Find(id);
            if (id != null && source == null) return;
            _ruOriginal = source == null ? null : source.Copy();
            _ruDraft = source == null ? new Rule { Id = "", On = true, When = "", WhenArg = "", Do = "", DoArg = "" } : source.Copy();
            _ruDoActive = false;
            _ruWhenSubject = RuleWhenSubject(_ruDraft.When);
            _ruDoSubject = RuleDoSubject(_ruDraft.Do);
            _ruDeleteUtc = _ruBackUtc = DateTime.MinValue;
            _ruOpenedUtc = DateTime.UtcNow;
            _ruDiskPath = null;
            _ruDiskKnown = false;
            _ruPrograms = null;
            _ruProgramsAsked = false;
            RuleCheck.SplitApp(_ruDoSubject == "Program sound" ? _ruDraft.DoArg : "", out _ruFirstKey, out _ruFirstName);
            _ruEdit.Children.Clear();
            _ruEdit.Children.Add(BuildRuleEditor());
            FillRuleChoices(false);
            AskRuleDisk();
            PaintRuleEditor();
            ShowRulePage(true, true);
        }

        private void CloseRuleEditor(bool animate)
        {
            _ruDraft = null;
            _ruOriginal = null;
            _ruEdit.Children.Clear();
            _ruSave = null;
            _ruOpenLine = null;
            _ruDeleteUtc = DateTime.MinValue;
            ShowRulePage(false, animate);
            if (RulesEnv() != _ruEnv) FillRulesList(); else PaintRuleRows();
        }

        private Grid BuildRuleEditor()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });

            // ---- header: back, title, delete (an existing rule only), save
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Button back = Btn("Bare", RuBack, "Back without saving", (s, e) => RuleBackClicked());
            back.Margin = new Thickness(-7, 0, 3, 0);
            back.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(back);
            TextBlock title = Text(_ruOriginal == null ? "New rule" : "Edit rule", 14, "Cream", FontWeights.SemiBold, "DisplayFont");
            title.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(title, 1);
            head.Children.Add(title);
            _ruDelete = Small(Btn("Soft", "Delete", "Delete this rule", (s, e) => RuleDeleteClicked()));
            _ruDelete.Margin = new Thickness(0);
            _ruDelete.VerticalAlignment = VerticalAlignment.Center;
            _ruDelete.Visibility = _ruOriginal == null ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetColumn(_ruDelete, 2);
            head.Children.Add(_ruDelete);
            _ruSave = Btn("Primary", "Save", "Save this rule", (s, e) => RuleSaveClicked());
            _ruSave.Padding = new Thickness(14, 6, 14, 6);
            _ruSave.FontSize = 12.5;
            _ruSave.Margin = new Thickness(6, 0, 0, 0);
            _ruSave.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(_ruSave, "Save");
            ToolTipService.SetShowOnDisabled(_ruSave, true);
            Grid.SetColumn(_ruSave, 3);
            head.Children.Add(_ruSave);
            g.Children.Add(head);

            // ---- the sentence being built: what starts it, and what happens
            _ruWhenSlot = RuleSlot("WHEN", "When", out _ruWhenText, (s, e) => RuleSlotClicked(false));
            _ruWhenSlot.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(_ruWhenSlot, 1);
            g.Children.Add(_ruWhenSlot);
            _ruDoSlot = RuleSlot("DO", "Do", out _ruDoText, (s, e) => RuleSlotClicked(true));
            _ruDoSlot.Margin = new Thickness(0, 6, 0, 0);
            Grid.SetRow(_ruDoSlot, 2);
            g.Children.Add(_ruDoSlot);

            // ---- the choices for the slot that is active
            _ruChoices = new StackPanel { Margin = new Thickness(0, 0, 8, -6) }; // -6: the last row of chips brings its own gap
            ScrollViewer sv = ScrollerSmart(_ruChoices);
            sv.Margin = new Thickness(0, 8, -8, 0);
            Grid.SetRow(sv, 3);
            g.Children.Add(sv);

            // ---- footer: try it, and one line that says what is still missing
            var foot = new Grid();
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _ruRunBtn = Small(IconText(RuRun, "Run now", "Try the action now", (s, e) =>
            {
                if (_ruDraft != null) _c.Auto.RunNow(_ruDraft.Copy(), Automations.DraftKey);
            }));
            _ruRunBtn.Margin = new Thickness(0, 6, 0, 0);
            AutomationProperties.SetName(_ruRunBtn, "Run now");
            foot.Children.Add(_ruRunBtn);
            _ruHint = Text("", 11.5, "Muted", FontWeights.Normal, null);
            _ruHint.TextTrimming = TextTrimming.CharacterEllipsis;
            _ruHint.HorizontalAlignment = HorizontalAlignment.Right;
            _ruHint.VerticalAlignment = VerticalAlignment.Center;
            _ruHint.Margin = new Thickness(10, 6, 0, 0);
            Grid.SetColumn(_ruHint, 1);
            foot.Children.Add(_ruHint);
            Grid.SetRow(foot, 4);
            g.Children.Add(foot);
            return g;
        }

        /// <summary>One half of the sentence: a caption (WHEN / DO) and the words chosen so far. A click makes it the active one.</summary>
        private static Border RuleSlot(string caption, string name, out TextBlock sentence, RoutedEventHandler click)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock cap = Caption(caption);
            cap.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(cap);
            sentence = Text("", 13, "Cream", FontWeights.Normal, null);
            sentence.TextTrimming = TextTrimming.CharacterEllipsis;
            sentence.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(sentence, 1);
            row.Children.Add(sentence);
            Button b = Btn("RowButton", row, null, click);
            b.Padding = new Thickness(14, 0, 14, 0);
            AutomationProperties.SetName(b, name);
            return new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Height = 37, Child = b, Background = Brushes.Transparent };
        }

        private static void PaintRuleSlot(Border slot, TextBlock sentence, bool active, string text, bool complete)
        {
            // resting: only an outline, so the row's own hover shows; active: filled, with the accent as its outline
            if (active) slot.SetResourceReference(Border.BackgroundProperty, "Surface");
            else slot.Background = Brushes.Transparent;
            slot.SetResourceReference(Border.BorderBrushProperty, active ? "Sage" : "Hairline");
            if (sentence.Text != text) sentence.Text = text;
            sentence.SetResourceReference(TextBlock.ForegroundProperty, complete ? "Cream" : "Muted");
        }

        private void RuleSlotClicked(bool doSlot)
        {
            if (_ruDraft == null || _ruDoActive == doSlot) return;
            _ruDoActive = doSlot;
            FillRuleChoices(true);
            PaintRuleEditor();
        }

        private RadioButton RuleChip(string label, string name, string group, bool chosen, Action choose)
        {
            var rb = new RadioButton { Content = label, GroupName = group, IsChecked = chosen };
            rb.SetResourceReference(StyleProperty, "Chip");
            AutomationProperties.SetName(rb, name);
            // a chosen chip is drawn in a heavier weight: every chip has that width from the start, so choosing one never moves its neighbours
            var probe = new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold, FontFamily = (FontFamily)FindResource("UiFont") };
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            rb.MinWidth = Math.Ceiling(probe.DesiredSize.Width) + 24;
            rb.Checked += (s, e) => choose();
            return rb;
        }

        /// <summary>The subjects of the active slot, in two fixed rows (a row that wraps would move chips away from under the pointer).</summary>
        private void FillRuleChoices(bool fade)
        {
            _ruChoices.Children.Clear();
            bool forDo = _ruDoActive;
            string[][] rows = forDo
                ? new[] { new[] { "Music", "Volume", "Program sound", "Focus" }, new[] { "Message", "Open", "Light", "Lyrics", "Theme" }, new[] { "Brightness" } }
                : new[] { new[] { "Focus", "Eye break", "Game", "PC lock" }, new[] { "Music", "Time", "Battery", "Calendar" } };
            rows = RuleTimerSubject(rows, forDo);
            string current = forDo ? _ruDoSubject : _ruWhenSubject;
            string group = "ru" + Guid.NewGuid().ToString("N");
            foreach (string[] row in rows)
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (string subject in row)
                {
                    string s = subject;
                    line.Children.Add(RuleChip(s, (forDo ? "Do: " : "When: ") + s, group, s == current, () => RuleSubjectChosen(forDo, s)));
                }
                _ruChoices.Children.Add(line);
            }
            _ruOptions = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            _ruExtras = new StackPanel();
            _ruChoices.Children.Add(_ruOptions);
            _ruChoices.Children.Add(_ruExtras);
            FillRuleOptions();
            _ruChoices.BeginAnimation(OpacityProperty, null);
            if (fade && !Reduced)
                _ruChoices.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        /// <summary>A subject was chosen: its first option is taken at once, so the sentence is as complete as one click can make it.</summary>
        private void RuleSubjectChosen(bool forDo, string subject)
        {
            Rule d = _ruDraft;
            if (d == null) return;
            if (forDo)
            {
                if (_ruDoSubject == subject) return;
                _ruDoSubject = subject;
                d.DoArg = "";
                switch (subject)
                {
                    case "Music": d.Do = "MusicPause"; break;
                    case "Volume": d.Do = "VolumeSet"; d.DoArg = "30"; break;
                    case "Program sound": d.Do = "AppMute"; _ruPrograms = null; _ruProgramsAsked = false; _ruFirstKey = _ruFirstName = ""; break;
                    case "Focus": d.Do = "FocusStart"; break;
                    case "Timer": d.Do = "TimerStart"; d.DoArg = TimeWords.JoinRule(25, ""); break;
                    case "Message": d.Do = "Message"; break;
                    case "Open": d.Do = "Open"; break;
                    case "Light": d.Do = "LightOn"; break;
                    case "Lyrics": d.Do = "LyricsOn"; break;
                    default: d.Do = "Style"; break;
                    case "Brightness": d.Do = "BrightnessSet"; d.DoArg = "40"; break;
                }
            }
            else
            {
                if (_ruWhenSubject == subject) return;
                _ruWhenSubject = subject;
                d.WhenArg = "";
                switch (subject)
                {
                    case "Focus": d.When = "SessionStart"; break;
                    case "Eye break": d.When = "BreakStart"; break;
                    case "Game": d.When = "GameStart"; break;
                    case "PC lock": d.When = "Lock"; break;
                    case "Music": d.When = "MusicStart"; break;
                    case "Time": d.When = "DailyTime"; d.WhenArg = "22:00"; break;
                    case "Battery": d.When = "BatteryLow"; break;
                    case "Timer": d.When = "TimerEnd"; break;
                    default: d.When = "EventSoon"; d.WhenArg = "10"; break;
                }
                // a calendar reminder shows the event's own name: it keeps no text of the owner's
                if (d.Do == "Message" && d.When == "EventSoon") d.DoArg = "";
            }
            FillRuleOptions();
            PaintRuleEditor();
        }

        private void AddRuleOptionRow(StackPanel into, string group, string[] labels, string[] names, string[] tips, int chosen, Action<int> choose)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                RadioButton chip = RuleChip(labels[i], names[i], group, i == chosen, () => choose(index));
                if (tips != null && tips[i] != null) chip.ToolTip = tips[i];
                line.Children.Add(chip);
            }
            into.Children.Add(line);
        }

        /// <summary>The options of the chosen subject (Starts / Ends, Pause / Play / Next track ...).</summary>
        private void FillRuleOptions()
        {
            _ruOptions.Children.Clear();
            Rule d = _ruDraft;
            if (d == null) return;
            CultureInfo cu = CultureInfo.CurrentCulture;
            string group = "ro" + Guid.NewGuid().ToString("N");
            string[] kinds = null, labels = null, names = null, tips = null;

            if (!_ruDoActive)
            {
                switch (_ruWhenSubject)
                {
                    case "Focus": kinds = new[] { "SessionStart", "SessionEnd" }; labels = new[] { "Starts", "Ends" }; break;
                    case "Eye break": kinds = new[] { "BreakStart", "BreakEnd" }; labels = new[] { "Starts", "Ends" }; break;
                    case "Game": kinds = new[] { "GameStart", "GameEnd" }; labels = new[] { "Opens", "Closes" }; break;
                    case "PC lock": kinds = new[] { "Lock", "Unlock" }; labels = new[] { "Locks", "Unlocks" }; break;
                    case "Music": kinds = new[] { "MusicStart", "MusicStop" }; labels = new[] { "Starts", "Stops" }; break;
                    case "Calendar":
                        // six chips, always as four and two
                        for (int from = 0; from < RuleCheck.Leads.Length; from += 4)
                        {
                            int first = from, count = Math.Min(4, RuleCheck.Leads.Length - from);
                            var l = new string[count];
                            var n = new string[count];
                            int at = -1;
                            for (int i = 0; i < count; i++)
                            {
                                int lead = RuleCheck.Leads[first + i];
                                l[i] = lead == 0 ? "At the start" : (lead == 60 ? "1 hour" : lead + " min");
                                n[i] = RuleText.Lead(lead);
                                if (d.WhenArg == lead.ToString(CultureInfo.InvariantCulture)) at = i;
                            }
                            AddRuleOptionRow(_ruOptions, group, l, n, null, at, i =>
                            {
                                _ruDraft.WhenArg = RuleCheck.Leads[first + i].ToString(CultureInfo.InvariantCulture);
                                PaintRuleEditor();
                            });
                        }
                        break;
                }
                if (kinds != null)
                {
                    names = new string[kinds.Length];
                    for (int i = 0; i < kinds.Length; i++) names[i] = RuleText.When(kinds[i], "", cu);
                    string[] k = kinds;
                    AddRuleOptionRow(_ruOptions, group, labels, names, null, Array.IndexOf(kinds, d.When), i =>
                    {
                        _ruDraft.When = k[i];
                        _ruDraft.WhenArg = "";
                        FillRuleExtras();
                        PaintRuleEditor();
                    });
                }
            }
            else
            {
                switch (_ruDoSubject)
                {
                    case "Music": kinds = new[] { "MusicPause", "MusicPlay", "MusicNext" }; labels = new[] { "Pause", "Play", "Next track" }; break;
                    case "Volume":
                        kinds = new[] { "VolumeSet", "VolumeMute", "VolumeUnmute" };
                        labels = new[] { "Set to", "Mute", "Unmute" };
                        names = new[] { "Set the PC volume", "Mute the PC", "Unmute the PC" };
                        break;
                    case "Program sound":
                        kinds = new[] { "AppMute", "AppUnmute" };
                        labels = new[] { "Mute", "Unmute" };
                        names = new[] { "Mute a program", "Unmute a program" };
                        break;
                    case "Focus":
                        kinds = new[] { "FocusStart", "FocusPause", "FocusEnd" };
                        labels = new[] { "Start", "Pause", "End" };
                        tips = new[] { "Starts a session or continues a paused one", null, null };
                        break;
                    case "Light": kinds = new[] { "LightOn", "LightOff" }; labels = new[] { "On", "Off" }; break;
                    case "Lyrics": kinds = new[] { "LyricsOn", "LyricsOff" }; labels = new[] { "Show", "Hide" }; break;
                    case "Theme":
                        // one chip per theme the app has, always in rows of three
                        string[] styles = Looks.Styles;
                        for (int from = 0; from < styles.Length; from += 3)
                        {
                            int first = from, count = Math.Min(3, styles.Length - from);
                            var l = new string[count];
                            var n = new string[count];
                            int at = -1;
                            for (int i = 0; i < count; i++)
                            {
                                l[i] = styles[first + i];
                                n[i] = RuleText.Does("", "Style", styles[first + i]);
                                if (d.DoArg == styles[first + i]) at = i;
                            }
                            AddRuleOptionRow(_ruOptions, group, l, n, null, at, i =>
                            {
                                _ruDraft.DoArg = styles[first + i];
                                PaintRuleEditor();
                            });
                        }
                        break;
                }
                if (kinds != null)
                {
                    if (names == null)
                    {
                        names = new string[kinds.Length];
                        for (int i = 0; i < kinds.Length; i++) names[i] = RuleText.Does("", kinds[i], "");
                    }
                    string[] k = kinds;
                    AddRuleOptionRow(_ruOptions, group, labels, names, tips, Array.IndexOf(kinds, d.Do), i =>
                    {
                        Rule r = _ruDraft;
                        int percent;
                        bool program = (r.Do == "AppMute" || r.Do == "AppUnmute") && (k[i] == "AppMute" || k[i] == "AppUnmute");
                        r.Do = k[i];
                        if (k[i] == "VolumeSet") r.DoArg = RuleCheck.TryPercent(r.DoArg, out percent) ? r.DoArg : "30";
                        else if (!program) r.DoArg = "";    // Mute and Unmute keep the program that was chosen
                        FillRuleExtras();
                        PaintRuleEditor();
                    });
                }
            }
            FillRuleExtras();
        }

        private void AddRuleNote(string text, string brush)
        {
            TextBlock t = Note(text, 11, brush);
            t.Margin = new Thickness(1, _ruExtras.Children.Count == 0 ? 0 : 6, 0, 0);
            _ruExtras.Children.Add(t);
        }

        /// <summary>What the chosen option still needs (a time, a level, a program, a text), and a line that explains it.</summary>
        private void FillRuleExtras()
        {
            _ruExtras.Children.Clear();
            _ruOpenLine = null;
            Rule d = _ruDraft;
            if (d == null) return;
            Automations a = _c.Auto;
            if (!_ruDoActive)
            {
                switch (_ruWhenSubject)
                {
                    case "Game":
                        AddRuleNote(d.When == "GameEnd"
                            ? "The game counts as closed after 30 seconds away, so a short switch to another window does not count."
                            : "A game is a program that fills the whole screen. Browsers and video players do not count.", "Muted");
                        break;
                    case "Time":
                        AddRuleTime();
                        break;
                    case "Battery":
                        AddRuleNote("Any wireless device that drops to " + _c.Settings.BatteryLowPercent + "% or less. Only once until it is charged again.", "Muted");
                        if (!a.BatteryOn) AddRuleNote("Battery levels are switched off in Settings.", "Gold");
                        break;
                    case "Calendar":
                        if (a.CalendarConnected) AddRuleNote("All-day events are skipped.", "Muted");
                        else AddRuleNote("Connect a calendar in the Calendar tab first.", "Gold");
                        break;
                    case "Timer":
                        AddRuleNote("The timer on the Focus tab. A timer that a rule started does not count, so rules cannot go round in a circle.", "Muted");
                        break;
                }
                return;
            }
            switch (_ruDoSubject)
            {
                case "Volume":
                    if (d.Do == "VolumeSet") AddRuleLevel();
                    break;
                case "Program sound":
                    AddRulePrograms();
                    break;
                case "Timer":
                    AddRuleTimer();
                    break;
                case "Message":
                    if (d.When == "EventSoon") { AddRuleNote("The card shows the event's name and when it starts.", "Muted"); break; }
                    TextBox message;
                    _ruExtras.Children.Add(Field(out message, "Your message", "Message text"));
                    message.MaxLength = RuleCheck.MaxMessage;
                    message.Text = d.DoArg ?? "";
                    message.TextChanged += (s, e) =>
                    {
                        if (_ruDraft == null) return;
                        _ruDraft.DoArg = message.Text;
                        PaintRuleEditor();
                    };
                    AddRuleNote("A small card on the island. It waits while you are in a game.", "Muted");
                    break;
                case "Open":
                    AddRuleOpen();
                    break;
                case "Brightness":
                    AddRuleBrightness();
                    break;
            }
        }

        /// <summary>Hour and minute of "every day at". The stepper looks like the ones in Settings but changes only this rule.</summary>
        private void AddRuleTime()
        {
            CultureInfo cu = CultureInfo.CurrentCulture;
            int hour, minute;
            if (!RuleCheck.TryTime(_ruDraft.WhenArg, out hour, out minute)) { hour = 22; minute = 0; }

            var stepper = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock value = Num(13, "Cream", FontWeights.SemiBold);
            value.Width = 66;
            value.TextAlignment = TextAlignment.Center;
            value.VerticalAlignment = VerticalAlignment.Center;
            value.Text = RuleText.Hour(hour, cu);
            Action<int> step = by =>
            {
                if (_ruDraft == null) return;
                int h, m;
                if (!RuleCheck.TryTime(_ruDraft.WhenArg, out h, out m)) { h = 22; m = 0; }
                h = (h + by + 24) % 24;
                _ruDraft.WhenArg = RuleCheck.Time(h, m);
                value.Text = RuleText.Hour(h, cu);
                PaintRuleEditor();
            };
            Button earlier = Btn("Icon", RuLess, "Hour earlier", (s, e) => step(-1));
            Button later = Btn("Icon", RuAdd, "Hour later", (s, e) => step(1));
            earlier.Width = earlier.Height = later.Width = later.Height = 30;
            earlier.FontSize = later.FontSize = 11;
            stepper.Children.Add(earlier);
            stepper.Children.Add(value);
            stepper.Children.Add(later);
            _ruExtras.Children.Add(Row("Hour", null, stepper));

            var minutes = new StackPanel { Orientation = Orientation.Horizontal };
            string group = "rm" + Guid.NewGuid().ToString("N");
            for (int q = 0; q < 60; q += 15)
            {
                int quarter = q;
                string two = quarter.ToString("00", CultureInfo.InvariantCulture);
                RadioButton chip = RuleChip(":" + two, "Minute " + two, group, minute == quarter, () =>
                {
                    if (_ruDraft == null) return;
                    int h, m;
                    if (!RuleCheck.TryTime(_ruDraft.WhenArg, out h, out m)) h = 22;
                    _ruDraft.WhenArg = RuleCheck.Time(h, quarter);
                    PaintRuleEditor();
                });
                chip.Margin = new Thickness(quarter == 0 ? 0 : 6, 0, 0, 0);
                chip.MinWidth = Math.Max(40, chip.MinWidth);
                minutes.Children.Add(chip);
            }
            _ruExtras.Children.Add(Row("Minute", null, minutes));
        }

        private void AddRuleLevel()
        {
            int percent;
            if (!RuleCheck.TryPercent(_ruDraft.DoArg, out percent)) percent = 30;
            var level = new Slider { Minimum = 0, Maximum = 100, Width = 132, SmallChange = 5, LargeChange = 10, TickFrequency = 5, IsSnapToTickEnabled = true, Value = percent };
            level.SetResourceReference(StyleProperty, "SoftSlider");
            AutomationProperties.SetName(level, "Volume level");
            level.ValueChanged += (s, e) =>
            {
                if (_ruDraft == null || _ruDraft.Do != "VolumeSet") return;
                _ruDraft.DoArg = ((int)Math.Round(level.Value / 5.0) * 5).ToString(CultureInfo.InvariantCulture);
                PaintRuleEditor();
            };
            _ruExtras.Children.Add(Row("Level", null, level));
        }

        /// <summary>
        /// One chip per program that has sound (the Mixer's list). The program the rule had when the editor opened comes
        /// first, also when it is not running; choosing another one never changes the order.
        /// </summary>
        private void AddRulePrograms()
        {
            string key, name;
            RuleCheck.SplitApp(_ruDraft.DoArg, out key, out name);
            AskRulePrograms();
            var list = new List<KeyValuePair<string, string>>();
            if (_ruFirstKey.Length > 0) list.Add(new KeyValuePair<string, string>(_ruFirstKey, _ruFirstName));
            if (_ruPrograms != null)
                foreach (KeyValuePair<string, string> p in _ruPrograms)
                    if (p.Key != _ruFirstKey) list.Add(p);
            if (list.Count == 0)
            {
                if (_ruPrograms != null) AddRuleNote("No program is making sound right now. Start the program, then choose it here.", "Muted");
                return;
            }
            var wrap = new WrapPanel();
            string group = "rp" + Guid.NewGuid().ToString("N");
            foreach (KeyValuePair<string, string> program in list)
            {
                KeyValuePair<string, string> p = program;
                string label = RuleText.Cut(p.Value, 18);
                RadioButton chip = RuleChip(label, "Program: " + p.Value, group, p.Key == key, () =>
                {
                    if (_ruDraft == null) return;
                    _ruDraft.DoArg = RuleCheck.JoinApp(p.Key, p.Value);
                    PaintRuleEditor();
                });
                if (label != p.Value) chip.ToolTip = p.Value;
                wrap.Children.Add(chip);
            }
            _ruExtras.Children.Add(wrap);
        }

        /// <summary>
        /// Reads the Mixer's list of programs once per visit, a moment after the click (the same short call the Mixer
        /// view makes every second, on the same thread: it is not safe to make from two threads at once).
        /// </summary>
        private void AskRulePrograms()
        {
            if (_ruProgramsAsked) return;
            _ruProgramsAsked = true;
            List<KeyValuePair<string, string>> sample = _c.Auto.TestPrograms();
            if (sample != null) { _ruPrograms = sample; return; } // a test run shows sample names, never the owner's programs
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var list = new List<KeyValuePair<string, string>>();
                try
                {
                    List<AppSound> apps = AudioMixer.Apps();
                    if (apps != null) foreach (AppSound s in apps) list.Add(new KeyValuePair<string, string>(s.Key, s.Name));
                }
                catch (Exception) { }
                _ruPrograms = list;
                if (_ruDraft != null && _ruDoActive && _ruDoSubject == "Program sound") FillRuleExtras();
            }), DispatcherPriority.Background);
        }

        private void AddRuleOpen()
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBox box;
            row.Children.Add(Field(out box, "Paste a link or a path", "Link or path"));
            box.MaxLength = RuleCheck.MaxDoArg;
            box.Text = _ruDraft.DoArg ?? "";
            box.TextChanged += (s, e) =>
            {
                if (_ruDraft == null) return;
                _ruDraft.DoArg = box.Text;
                AskRuleDisk();
                PaintRuleEditor();
            };
            Button paste = Btn("Icon", RuPaste, "Paste what you copied", (s, e) =>
            {
                string text = "";
                if (TestArgs.Active) text = TestArgs.Get("rules-paste") ?? ""; // a test run never looks at what the owner copied
                else
                {
                    try { if (Clipboard.ContainsText()) text = Clipboard.GetText() ?? ""; } catch (Exception) { }
                }
                text = OpenTarget.Clean(text);
                if (text.Length > 0) box.Text = text.Length > RuleCheck.MaxDoArg ? text.Substring(0, RuleCheck.MaxDoArg) : text;
            });
            paste.Width = paste.Height = 34;
            paste.FontSize = 12;
            paste.Margin = new Thickness(7, 0, 0, 0);
            AutomationProperties.SetName(paste, "Paste link or path");
            Grid.SetColumn(paste, 1);
            row.Children.Add(paste);
            _ruExtras.Children.Add(row);
            _ruOpenLine = Note("", 11, "Gold");
            _ruOpenLine.Margin = new Thickness(1, 6, 0, 0);
            _ruOpenLine.Visibility = Visibility.Collapsed;
            _ruExtras.Children.Add(_ruOpenLine);
            AddRuleNote("Skipped while a game fills the screen.", "Muted");
        }

        /// <summary>Asks the disk, off the UI thread, whether the path in the Open field exists (a drive that is asleep can take seconds).</summary>
        private async void AskRuleDisk()
        {
            Rule d = _ruDraft;
            if (d == null || d.Do != "Open") return;
            string path = OpenTarget.Clean(d.DoArg);
            if (OpenTarget.IsLink(path) || OpenTarget.Check(path, null) != OpenProblem.None || path == _ruDiskPath) return;
            _ruDiskPath = path;
            _ruDiskKnown = false;
            bool there = await Task.Run(() =>
            {
                try { return System.IO.File.Exists(path) || System.IO.Directory.Exists(path); }
                catch (Exception) { return false; }
            });
            if (_ruDiskPath != path) return; // the text has changed meanwhile
            _ruDiskKnown = true;
            _ruDiskThere = there;
            if (_ruDraft != null) PaintRuleEditor();
        }

        /// <summary>The Gold line under the Open field (null = none), and whether the target can be saved.</summary>
        private string RuleOpenProblem(out bool ok)
        {
            ok = false;
            string target = OpenTarget.Clean(_ruDraft.DoArg);
            switch (OpenTarget.Check(target, null))
            {
                case OpenProblem.Empty: return null;
                case OpenProblem.NotHttps: return OpenTarget.LinkProblem;
                case OpenProblem.NotFound: return OpenTarget.PathProblem;
            }
            if (OpenTarget.IsLink(target)) { ok = true; return null; }
            if (_ruDiskPath != target || !_ruDiskKnown) return null; // the disk has not answered yet
            ok = _ruDiskThere;
            return ok ? null : OpenTarget.PathProblem;
        }

        /// <summary>Shows the editor as the rule is now: both sentences, which slot is active, Save, Run now and the hint.</summary>
        private void PaintRuleEditor()
        {
            Rule d = _ruDraft;
            if (d == null || _ruSave == null) return;
            CultureInfo cu = CultureInfo.CurrentCulture;
            bool whenOk = RuleCheck.TriggerState(d.When, d.WhenArg) == RuleState.Ready;
            bool doOk = RuleCheck.ActionState(d.When, d.Do, d.DoArg) == RuleState.Ready;
            if (d.Do == "Open")
            {
                bool openOk;
                string problem = RuleOpenProblem(out openOk);
                doOk = doOk && openOk;
                if (_ruOpenLine != null)
                {
                    _ruOpenLine.Text = problem ?? "";
                    _ruOpenLine.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
                }
            }

            string when = RuleText.When(d.When, d.WhenArg, cu), does = RuleText.Does(d.When, d.Do, d.DoArg);
            PaintRuleSlot(_ruWhenSlot, _ruWhenText, !_ruDoActive, when.Length == 0 ? RuleText.WhenPlaceholder : when, whenOk);
            PaintRuleSlot(_ruDoSlot, _ruDoText, _ruDoActive, does.Length == 0 ? RuleText.DoPlaceholder : does, doOk);

            // a new rule cannot be saved once the list is full (it filled up on another island while this one was open)
            bool full = _ruOriginal == null && _c.Auto.Rules.Count >= RuleCheck.MaxRules;
            bool ready = whenOk && doOk && !full;
            _ruSave.IsEnabled = ready;
            _ruSave.ToolTip = ready ? "Save this rule" : (full && whenOk && doOk ? "40 rules is the most. Delete one first." : "Finish both parts first");
            _ruRunBtn.IsEnabled = doOk;

            // the hint: an answer of a moment ago first, otherwise what to do next
            DateTime now = DateTime.UtcNow;
            RuleResult res = _c.Auto.Result(Automations.DraftKey);
            double back = (now - _ruBackUtc).TotalSeconds;
            double ran = res == null || res.ManualUtc < _ruOpenedUtc ? -1 : (now - res.ManualUtc).TotalSeconds;
            bool answered = ran >= 0 && ran < (res.ManualReason == null ? 1.5 : 5);
            string hint, brush = "Muted";
            FontWeight weight = FontWeights.Normal;
            DateTime ends = back >= 0 && back < 5 ? _ruBackUtc.AddSeconds(5) : DateTime.MaxValue;
            if (answered)
            {
                DateTime end = res.ManualUtc.AddSeconds(res.ManualReason == null ? 1.5 : 5);
                if (end < ends) ends = end;
            }
            _ruFlashUtc = ends;
            if (back >= 0 && back < 5 && !(answered && res.ManualUtc > _ruBackUtc)) { hint = "Not saved. Click Back again to leave."; brush = "Gold"; }
            else if (answered && res.ManualReason == null) { hint = RuleText.Done; brush = "Sage"; weight = FontWeights.SemiBold; }
            else if (answered) { hint = res.ManualReason; brush = "Gold"; }
            else
            {
                if (!whenOk && !_ruDoActive) hint = "Choose what starts it.";
                else if (string.IsNullOrEmpty(d.Do)) hint = _ruDoActive ? "Choose what happens." : "Now click DO and choose what happens.";
                else if (!doOk)
                {
                    switch (_ruDoSubject)
                    {
                        case "Program sound": hint = "Choose a program."; break;
                        case "Message": hint = "Write the message."; break;
                        case "Open": hint = "Paste a link or a path."; break;
                        case "Theme": hint = "Choose a theme."; break;
                        default: hint = "Choose what happens."; break;
                    }
                }
                else if (!whenOk) hint = "Choose what starts it.";
                else hint = "Ready to save.";
            }
            if (_ruHint.Text != hint) _ruHint.Text = hint;
            _ruHint.SetResourceReference(TextBlock.ForegroundProperty, brush);
            _ruHint.FontWeight = weight;
        }

        private void RuleSaveClicked()
        {
            if (_ruDraft == null) return;
            Rule r = _ruDraft.Copy();
            bool isNew = _ruOriginal == null;
            CloseRuleEditor(true);
            if (isNew) _c.Auto.Add(r);
            else _c.Auto.Replace(r); // by its id; if it was removed meanwhile there is nothing to save over
        }

        /// <summary>Back leaves at once when nothing was changed. Otherwise the first click warns, and a second one leaves.</summary>
        private void RuleBackClicked()
        {
            Rule d = _ruDraft;
            if (d == null) return;
            bool changed = _ruOriginal == null ? ((d.When ?? "") + (d.Do ?? "")).Length > 0 : !d.SameAs(_ruOriginal);
            if (changed)
            {
                DateTime now = DateTime.UtcNow;
                double since = (now - _ruBackUtc).TotalSeconds;
                if (since < 0 || since > 5)
                {
                    _ruBackUtc = now;
                    PaintRuleEditor();
                    return;
                }
                if (since < 0.5) return; // the second half of a double click
            }
            CloseRuleEditor(true);
        }

        /// <summary>Two clicks, so a slip of the mouse deletes nothing: the first arms the button for five seconds.</summary>
        private void RuleDeleteClicked()
        {
            if (_ruDraft == null || _ruOriginal == null) return;
            DateTime now = DateTime.UtcNow;
            double since = (now - _ruDeleteUtc).TotalSeconds;
            if (since < 0 || since > 5)
            {
                _ruDeleteUtc = now;
                _ruDelete.Content = "Click again to delete";
                _ruDelete.SetResourceReference(ForegroundProperty, "Gold");
                return;
            }
            if (since < 0.5) return; // the second half of a double click
            string id = _ruOriginal.Id;
            CloseRuleEditor(true);
            _c.Auto.Remove(id);
        }

        private void DisarmRuleDelete()
        {
            _ruDeleteUtc = DateTime.MinValue;
            if (_ruDelete == null) return;
            _ruDelete.Content = "Delete";
            _ruDelete.ClearValue(ForegroundProperty);
        }
    }
}
