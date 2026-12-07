using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>
    /// Hotkeys and commands for the running app: the SHORTCUTS section in Settings with its five recorders, and
    /// "Ask Claude". The recorder reads keys only from the key events of its own field while that field has the
    /// keyboard (no hook, no reading of the keyboard from elsewhere).
    /// </summary>
    internal sealed partial class IslandWindow
    {
        private static readonly string[] KeyDescs =
        {
            "The dashboard nearest the mouse", "Like the big button on Focus", "With the length used last",
            "Press again to turn it back on", "Opens the Claude tab",
        };

        private const string KeyClearGlyph = "";
        // one command, broken by hand at its space (left to itself, the text would break inside the path)
        private const string FlowExample = "> %LOCALAPPDATA%\\Programs\\ForestFocus\\ForestFocus.exe\n--timer=25 Report";

        private Button[] _keyFields;
        private TextBlock[] _keyTexts, _keyLines;
        private Button[] _keyClears;
        private TextBlock _keyRest;
        private int _keyRecording = -1;
        private bool _keyRightAlt;
        private string _keyPartial;
        private readonly string[] _keyRefusal = new string[ShortcutPlan.Count];
        private bool _keyTestDone;

        /// <summary>The part's section in Settings: five shortcuts (none set by default) and one help line.</summary>
        private void AddKeysSettings(StackPanel sp)
        {
            if (_c.Keys == null) return;
            Section(sp, "SHORTCUTS");
            _keyFields = new Button[ShortcutPlan.Count];
            _keyTexts = new TextBlock[ShortcutPlan.Count];
            _keyLines = new TextBlock[ShortcutPlan.Count];
            _keyClears = new Button[ShortcutPlan.Count];
            for (int i = 0; i < ShortcutPlan.Count; i++)
            {
                sp.Children.Add(Row(ShortcutPlan.Titles[i], KeyDescs[i], KeyField(i)));
                TextBlock line = Note("", 11, "Gold");
                line.Margin = new Thickness(0, -2, 0, 6);
                line.Visibility = Visibility.Collapsed;
                _keyLines[i] = line;
                sp.Children.Add(line);
            }
            _keyRest = Note("", 11, "Muted");
            _keyRest.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(_keyRest);
            TextBlock help = Note("Flow Launcher can send commands too, for example:", 11, "Muted");
            help.Margin = new Thickness(0, 8, 0, 2);
            sp.Children.Add(help);
            TextBlock example = Text(FlowExample, 11, "Cream", FontWeights.Normal, null);
            example.TextTrimming = TextTrimming.CharacterEllipsis;
            sp.Children.Add(example);
            PaintKeys();
            if (!_keyTestDone && _display.Primary && TestArgs.Get("keys-press") != null)
            {
                _keyTestDone = true;
                Dispatcher.BeginInvoke(new Action(KeyTestPress), DispatcherPriority.Background);
            }
        }

        /// <summary>One recorder: a field in the card style that shows the combination, with a small "x" to clear it.</summary>
        private FrameworkElement KeyField(int slot)
        {
            var g = new Grid { Width = 140, Height = 30 };
            TextBlock t = Text("", 12.5, "Muted", FontWeights.Normal, null);
            t.VerticalAlignment = VerticalAlignment.Center;
            // a long combination shrinks a little to fit instead of being cut off
            var fit = new Viewbox { Stretch = System.Windows.Media.Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = t };
            Button field = Btn("Soft", fit, null, (s, e) => KeyStartRecording(slot));
            field.ToolTip = "Click, then press the keys";
            AutomationProperties.SetName(field, "Shortcut: " + ShortcutPlan.Titles[slot]);
            field.Focusable = true;
            field.FocusVisualStyle = null;
            field.Padding = new Thickness(10, 0, 10, 0);
            field.PreviewKeyDown += (s, e) => KeyDownIn(slot, e);
            field.PreviewKeyUp += (s, e) =>
            {
                if (_keyRecording != slot) return;
                e.Handled = true;
                if (RealKey(e) == Key.RightAlt) _keyRightAlt = false;
            };
            field.LostKeyboardFocus += (s, e) => { if (_keyRecording == slot) KeyStopRecording(true); };
            // the dashboard folded or another tab opened before the field ever had the keyboard: stop listening too
            field.IsVisibleChanged += (s, e) => { if (!(bool)e.NewValue && _keyRecording == slot) KeyStopRecording(true); };
            Button x = Btn("Bare", KeyClearGlyph, "Clear this shortcut", (s, e) => KeySet(slot, 0));
            x.Width = x.Height = 28; // the app's smallest hit target; the glyph stays small
            x.FontSize = 9;
            x.HorizontalAlignment = HorizontalAlignment.Right;
            x.VerticalAlignment = VerticalAlignment.Center;
            x.Margin = new Thickness(0, 0, 1, 0);
            AutomationProperties.SetName(x, "Clear: " + ShortcutPlan.Titles[slot]);
            g.Children.Add(field);
            g.Children.Add(x);
            _keyFields[slot] = field;
            _keyTexts[slot] = t;
            _keyClears[slot] = x;
            return g;
        }

        private static Key RealKey(KeyEventArgs e)
        {
            Key k = e.Key == Key.System ? e.SystemKey : e.Key; // with Alt held the real key comes as SystemKey
            if (k == Key.ImeProcessed) k = e.ImeProcessedKey;
            if (k == Key.DeadCharProcessed) k = e.DeadCharProcessedKey;
            return k;
        }

        private void KeyStartRecording(int slot)
        {
            if (_c.Keys == null || slot < 0 || slot >= ShortcutPlan.Count) return;
            _keyRecording = slot;
            _keyRightAlt = false;
            _keyPartial = null;
            for (int i = 0; i < ShortcutPlan.Count; i++) _keyRefusal[i] = null;
            _c.Keys.Recording = slot; // all our shortcuts are given back while the recorder listens
            if (!_c.Offscreen && _keyFields != null) TakeKeyboard(_keyFields[slot]); // a test run never takes the keyboard
            PaintKeys();
        }

        private void KeyStopRecording(bool clearLine)
        {
            int was = _keyRecording;
            _keyRecording = -1;
            _keyPartial = null;
            if (clearLine && was >= 0) _keyRefusal[was] = null;
            if (_c.Keys != null) _c.Keys.Recording = -1;
            PaintKeys();
        }

        private void KeySet(int slot, int code)
        {
            _keyRecording = -1;
            _keyPartial = null;
            _keyRefusal[slot] = null;
            _c.Keys.Set(slot, code); // also ends the recorder's listening and tries the new keys with Windows at once
            PaintKeys();
        }

        private void KeyDownIn(int slot, KeyEventArgs e)
        {
            if (_keyRecording != slot) return;
            e.Handled = true; // nothing typed into the field reaches anything else
            Key k = RealKey(e);
            if (k == Key.RightAlt) _keyRightAlt = true;
            KeyPress(slot, (int)e.KeyboardDevice.Modifiers, KeyInterop.VirtualKeyFromKey(k), _keyRightAlt);
        }

        /// <summary>One key press while a field records: from its key event, or from --keys-press in a test run.</summary>
        private void KeyPress(int slot, int mods, int vk, bool rightAlt)
        {
            int code;
            string why;
            switch (KeyCombo.Press(mods, vk, rightAlt, out code, out why))
            {
                case KeyStep.Waiting:
                    _keyPartial = KeyCombo.Partial(mods);
                    break;
                case KeyStep.Cancel:
                    KeyStopRecording(true);
                    return;
                case KeyStep.Clear:
                    KeySet(slot, 0);
                    return;
                case KeyStep.Refused:
                    _keyPartial = null;
                    _keyRefusal[slot] = why;
                    break;
                case KeyStep.Taken:
                    int other = ShortcutPlan.Duplicate(code, _c.Keys.Codes(), slot);
                    if (other >= 0) { _keyPartial = null; _keyRefusal[slot] = ShortcutPlan.UsedBy(other); break; }
                    KeySet(slot, code);
                    return;
            }
            PaintKeys();
        }

        /// <summary>The section's fields, lines and the resting line as things are now.</summary>
        private void PaintKeys()
        {
            if (_keyFields == null || _c.Keys == null) return;
            int[] codes = _c.Keys.Codes();
            for (int i = 0; i < ShortcutPlan.Count; i++)
            {
                bool rec = i == _keyRecording;
                bool set = codes[i] != 0 && !rec;
                TextBlock t = _keyTexts[i];
                string combo = set ? KeyCombo.Text(codes[i]) : "";
                // a long one ("Ctrl + Alt + Shift + F24") is shown without the spaces so it fits; the tooltip has it in full
                string partial = _keyPartial != null && _keyPartial.Length > 19 ? _keyPartial.Replace(" + ", "+") : _keyPartial;
                t.Text = rec ? (string.IsNullOrEmpty(partial) ? "Press the keys" : partial) : (set ? (combo.Length > 19 ? KeyCombo.Store(codes[i]) : combo) : "Not set");
                _keyFields[i].ToolTip = set ? combo + ". Click to change it." : "Click, then press the keys";
                t.SetResourceReference(TextBlock.ForegroundProperty, rec ? "Sage" : (set ? "Cream" : "Muted"));
                _keyFields[i].Padding = set ? new Thickness(10, 0, 24, 0) : new Thickness(10, 0, 10, 0);
                _keyFields[i].SetResourceReference(BackgroundProperty, rec ? "SurfaceHover" : "Surface");
                _keyClears[i].Visibility = set ? Visibility.Visible : Visibility.Collapsed;
                string line = _keyRefusal[i] ?? _c.Keys.Problems[i];
                _keyLines[i].Text = line ?? "";
                _keyLines[i].Visibility = string.IsNullOrEmpty(line) ? Visibility.Collapsed : Visibility.Visible;
            }
            bool resting = _c.Keys.Resting;
            _keyRest.Text = resting ? ShortcutPlan.RestingNow : ShortcutPlan.Resting;
            _keyRest.SetResourceReference(TextBlock.ForegroundProperty, resting ? "Gold" : "Muted");
        }

        /// <summary>The shortcuts' state changed (a game opened or closed, Windows refused a combination).</summary>
        public void KeysChanged() { PaintKeys(); }

        /// <summary>The shortcut "Ask Claude": the Claude tab, with the keyboard in its page once the page is on screen.</summary>
        public void AskClaude()
        {
            ShowTab(TabDuet);
            if (_c.Offscreen) return; // a test run never takes the keyboard
            int tries = 0;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            t.Tick += (s, e) =>
            {
                if (++tries > 40 || !Showing(TabDuet)) { t.Stop(); return; }
                if (_pane == null || !_pane.OnScreen) return;
                t.Stop();
                HwndSource src = HwndSource.FromHwnd(_pane.Handle);
                var win = src != null ? src.RootVisual as Window : null;
                if (win == null) return;
                win.Activate();
                var page = win.Content as UIElement;
                if (page != null) page.Focus();
            };
            t.Start();
        }

        /// <summary>
        /// Test runs only: --keys-press=SLOT:KEYS[;KEYS...][|SLOT:KEYS...] starts the recorder on that field and feeds it
        /// key presses ("Ctrl+Alt+T", "Ctrl+Alt" = modifiers held, "AltGr+Q" = the right Alt that reports Ctrl+Alt,
        /// "Esc"). Several groups leave each field's line standing, so one picture can show several kinds of line.
        /// </summary>
        private void KeyTestPress()
        {
            foreach (string group in TestArgs.Get("keys-press").Split('|'))
            {
                int colon = group.IndexOf(':');
                int slot;
                if (colon < 1 || !int.TryParse(group.Substring(0, colon), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out slot) || slot >= ShortcutPlan.Count) continue;
                _keyRecording = slot;
                _keyRightAlt = false;
                _keyPartial = null;
                _keyRefusal[slot] = null;
                _c.Keys.Recording = slot;
                foreach (string raw in group.Substring(colon + 1).Split(';'))
                {
                    string s = raw.Trim();
                    if (s.Length == 0 || _keyRecording != slot) continue;
                    bool altGr = s.StartsWith("AltGr+", StringComparison.OrdinalIgnoreCase);
                    int code = KeyCombo.Read(altGr ? "Ctrl+Alt+" + s.Substring(6) : s);
                    int mods = KeyCombo.Mods(code), vk = KeyCombo.Vk(code);
                    if (code == 0)
                    {
                        foreach (string m in s.Split('+'))
                        {
                            string w = m.Trim().ToLowerInvariant();
                            mods |= w == "ctrl" ? KeyCombo.Ctrl : w == "alt" ? KeyCombo.Alt : w == "shift" ? KeyCombo.Shift : w == "win" ? KeyCombo.Win : 0;
                        }
                        vk = 0xA2; // the left Ctrl key: modifiers alone
                    }
                    Hotkeys.Log("keys test press " + slot + " " + s);
                    KeyPress(slot, mods, vk, altGr);
                }
            }
            PaintKeys();
        }
    }
}
