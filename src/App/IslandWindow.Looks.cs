using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using ForestFocus.Core;

namespace ForestFocus.App
{
    /// <summary>Settings > LOOK &amp; FEEL: which style the dashboard wears, and its accent colour.</summary>
    internal sealed partial class IslandWindow
    {
        /// <summary>One style in the picker: a small piece of that style's own background with its ring, and its name.</summary>
        private sealed class LookSwatch
        {
            public string Style;
            public Border Box;
            public Ring Ring;
            public TextBlock Name;
            public bool Hover;
        }

        /// <summary>One accent tint in the picker: a disc, and the ring around the chosen one.</summary>
        private sealed class LookTint
        {
            public string Accent;
            public Ellipse Disc, Mark;
        }

        private const double TintRowHeight = 34; // a 28 px button and 6 below, as a row of chips

        // the picker (null until the Settings tab is built)
        private List<LookSwatch> _lookSwatches;
        private List<LookTint> _lookTints;
        private CheckBox _lookAccentSwitch;
        private TextBlock _lookAccentLine;
        private Border _lookTintRow;
        private bool _lookTintsOpen, _lookTintsSlide;
        private string _haloColour;
        private static ControlTemplate _swatchTemplate;

        /// <summary>The first rows of the LOOK &amp; FEEL section: the style, its accent, and how see-through the dashboard is.</summary>
        private void AddLookSettings(StackPanel sp)
        {
            sp.Children.Add(Label("Dashboard theme"));
            var swatches = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            _lookSwatches = new List<LookSwatch>();
            for (int i = 0; i < Looks.Styles.Length; i++)
            {
                string style = Looks.Styles[i];
                var sw = new LookSwatch { Style = style };
                sw.Box = new Border { CornerRadius = new CornerRadius(10) };
                sw.Ring = new Ring { Width = 20, Height = 20, Thickness = 2.5, Glow = false, Progress = 0.7, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var face = new Grid { Width = 49, Height = 38 };
                face.Children.Add(sw.Box);
                face.Children.Add(sw.Ring);
                sw.Name = Text(style, 10.5, "Muted", FontWeights.Normal, null);
                sw.Name.HorizontalAlignment = HorizontalAlignment.Center;
                sw.Name.Margin = new Thickness(0, 4, 0, 0);
                var content = new StackPanel();
                content.Children.Add(face);
                content.Children.Add(sw.Name);
                Button b = Btn("Bare", content, Looks.StyleTip(style), (s, e) => PickStyle(style));
                AutomationProperties.SetName(b, "Style " + style);
                b.Width = 49;
                b.Height = 58;
                b.Margin = new Thickness(0, 0, i == Looks.Styles.Length - 1 ? 0 : 6, 0);
                // Under the mouse only the name lights up. The Bare style's own highlight is a round patch made for a
                // 28 px icon: behind a swatch it would show as a strip above the box and a tab below it.
                b.Template = SwatchTemplate();
                b.MouseEnter += (s, e) => { sw.Hover = true; MarkSwatchName(sw); };
                b.MouseLeave += (s, e) => { sw.Hover = false; MarkSwatchName(sw); };
                swatches.Children.Add(b);
                _lookSwatches.Add(sw);
            }
            sp.Children.Add(swatches);

            _lookAccentSwitch = (CheckBox)Switch(!string.IsNullOrEmpty(_c.Settings.Accent), v =>
            {
                // switching it on picks the tint the style already wears, so nothing changes until a tint is clicked
                _c.Settings.Accent = v ? Looks.OwnAccent(_c.Settings.Theme) : "";
                _lookTintsSlide = true;
                _mgr.ApplyThemeAll();
            });
            Grid accentRow = Row("Choose the accent colour", Looks.AccentLine(_c.Settings.Accent), _lookAccentSwitch);
            _lookAccentLine = (TextBlock)((StackPanel)accentRow.Children[0]).Children[1];
            sp.Children.Add(accentRow);

            var tints = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
            _lookTints = new List<LookTint>();
            for (int i = 0; i < Looks.Accents.Length; i++)
            {
                string accent = Looks.Accents[i];
                var t = new LookTint { Accent = accent };
                t.Mark = new Ellipse { Width = 26, Height = 26, StrokeThickness = 2, Visibility = Visibility.Hidden };
                t.Mark.SetResourceReference(Shape.StrokeProperty, "Cream");
                t.Disc = new Ellipse { Width = 14, Height = 14 };
                var face = new Grid { Width = 28, Height = 28 };
                face.Children.Add(t.Mark);
                face.Children.Add(t.Disc);
                Button b = Btn("Bare", face, accent, (s, e) => PickAccent(accent));
                AutomationProperties.SetName(b, "Accent " + accent);
                b.Margin = new Thickness(0, 0, i == Looks.Accents.Length - 1 ? 0 : 14, 0);
                tints.Children.Add(b);
                _lookTints.Add(t);
            }
            _lookTintsOpen = !string.IsNullOrEmpty(_c.Settings.Accent);
            _lookTintsSlide = false;
            _lookTintRow = new Border { Child = tints, Height = TintRowHeight, ClipToBounds = true, Visibility = _lookTintsOpen ? Visibility.Visible : Visibility.Collapsed };
            sp.Children.Add(_lookTintRow);

            sp.Children.Add(Row("Subtle transparency", "Dashboard only", Switch(_c.Settings.Glass, v => { _c.Settings.Glass = v; _c.SaveSettings(); _mgr.ApplyThemeAll(); })));
            MarkLooks();
        }

        /// <summary>A button that is only its content: nothing is painted behind it, also not under the mouse.</summary>
        private static ControlTemplate SwatchTemplate()
        {
            if (_swatchTemplate == null)
            {
                var back = new FrameworkElementFactory(typeof(Border));
                back.SetValue(Border.BackgroundProperty, Brushes.Transparent); // so the whole 49 x 58 area takes the click
                var content = new FrameworkElementFactory(typeof(ContentPresenter));
                content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
                content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
                back.AppendChild(content);
                var t = new ControlTemplate(typeof(Button)) { VisualTree = back };
                t.Seal();
                _swatchTemplate = t;
            }
            return _swatchTemplate;
        }

        /// <summary>A swatch's name: bright for the chosen style and for the one under the mouse.</summary>
        private void MarkSwatchName(LookSwatch sw)
        {
            bool chosen = sw.Style == _c.Settings.Theme;
            sw.Name.SetResourceReference(TextBlock.ForegroundProperty, chosen || sw.Hover ? "Cream" : "Muted");
            sw.Name.FontWeight = chosen ? FontWeights.SemiBold : FontWeights.Normal;
        }

        private void PickStyle(string style)
        {
            if (_c.Settings.Theme == style) return;
            _c.Settings.Theme = style;
            _c.SaveSettings();
            _mgr.ApplyThemeAll();
        }

        private void PickAccent(string accent)
        {
            if (_c.Settings.Accent == accent) return;
            _c.Settings.Accent = accent;
            _c.SaveSettings();
            _mgr.ApplyThemeAll();
        }

        /// <summary>
        /// The style was applied to this island: at start, and whenever the style or the accent changes, also when an
        /// automation or another island changed it (the last call of ApplyThemeBrushes()). For what does not follow
        /// the brush keys by itself. Parts of the window may not be built yet when this runs (check for null).
        /// </summary>
        private void LooksChanged()
        {
            // The glow behind the eye-break countdown: the accent in use, in its dark-style colour (the card is dark in every style).
            string halo = Looks.HaloColour(_c.Settings.Theme, _c.Settings.Accent);
            if (_cardHalo != null && halo != _haloColour)
            {
                _haloColour = halo;
                Color c = Theme.C(halo);
                var glow = new RadialGradientBrush();
                glow.GradientStops.Add(new GradientStop(Color.FromArgb(0x55, c.R, c.G, c.B), 0.55));
                glow.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, c.R, c.G, c.B), 1.0));
                glow.Freeze();
                _cardHalo.Fill = glow;
            }
            MarkLooks();
        }

        /// <summary>Makes the picker show what is chosen now. Each swatch is painted in its own style, not in the current one.</summary>
        private void MarkLooks()
        {
            if (_lookSwatches == null || _lookTints == null || _lookTintRow == null) return;
            AppSettings st = _c.Settings;
            foreach (LookSwatch sw in _lookSwatches)
            {
                StylePalette p = Looks.PaletteOf(sw.Style, st.Accent);
                bool chosen = sw.Style == st.Theme;
                sw.Box.Background = Theme.Gradient(p.ShellTop, p.ShellBottom, 90);
                sw.Box.BorderThickness = new Thickness(chosen ? 2 : 1);
                sw.Box.SetResourceReference(Border.BorderBrushProperty, chosen ? "Sage" : "Hairline");
                sw.Ring.Fill = Theme.Gradient(p.RingStart, p.RingEnd, 45);
                sw.Ring.Track = Theme.Solid(p.Track);
                MarkSwatchName(sw);
            }
            bool own = !string.IsNullOrEmpty(st.Accent);
            bool light = Looks.PaletteOf(st.Theme, "").Light;
            foreach (LookTint t in _lookTints)
            {
                bool chosen = own && t.Accent == st.Accent;
                t.Disc.Fill = Theme.Solid(Looks.Tint(t.Accent, light));
                t.Disc.Width = t.Disc.Height = chosen ? 18 : 14;
                t.Mark.Visibility = chosen ? Visibility.Visible : Visibility.Hidden;
            }
            if (_lookAccentSwitch.IsChecked != own) _lookAccentSwitch.IsChecked = own;
            _lookAccentLine.Text = Looks.AccentLine(st.Accent);
            bool slide = _lookTintsSlide && !Reduced;
            _lookTintsSlide = false;
            if (own == _lookTintsOpen) return;
            _lookTintsOpen = own;
            Border row = _lookTintRow;
            if (!slide)
            {
                row.BeginAnimation(HeightProperty, null);
                row.BeginAnimation(OpacityProperty, null);
                row.Height = TintRowHeight;
                row.Opacity = 1;
                row.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
                return;
            }
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var height = new DoubleAnimation(own ? 0 : TintRowHeight, own ? TintRowHeight : 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
            var fade = new DoubleAnimation(own ? 0 : 1, own ? 1 : 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
            if (!own) height.Completed += (s, e) => { if (!_lookTintsOpen && ReferenceEquals(row, _lookTintRow)) row.Visibility = Visibility.Collapsed; };
            row.Visibility = Visibility.Visible;
            row.BeginAnimation(HeightProperty, height);
            row.BeginAnimation(OpacityProperty, fade);
        }
    }
}
