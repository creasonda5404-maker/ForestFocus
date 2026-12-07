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
    /// <summary>Tools > PC: how busy the PC is.</summary>
    internal sealed partial class IslandWindow
    {
        private TextBlock _pcCpu, _pcCpuSub, _pcMem, _pcMemSub, _pcGpu, _pcGpuSub, _pcVram, _pcVramSub, _pcDown, _pcUp, _pcGpuLabel;
        private Spark _pcCpuSpark, _pcGpuSpark;
        private Border _pcMemFill, _pcVramFill;
        private Grid _pcMemTrack, _pcVramTrack;

        private static Border MeterTile(out TextBlock label, out TextBlock value, out TextBlock sub, FrameworkElement gauge)
        {
            var b = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 10, 14, 12), BorderThickness = new Thickness(1) };
            b.SetResourceReference(Border.BackgroundProperty, "Surface");
            b.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            var sp = new StackPanel();
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            label = Text("", 11.5, "Muted", FontWeights.Normal, null);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            sub = Num(11, "Muted", FontWeights.Normal);
            sub.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(sub, 1);
            head.Children.Add(label);
            head.Children.Add(sub);
            value = Num(21, "Cream", FontWeights.SemiBold);
            value.Margin = new Thickness(0, 1, 0, 7);
            value.Text = "–";
            sp.Children.Add(head);
            sp.Children.Add(value);
            if (gauge != null) sp.Children.Add(gauge);
            b.Child = sp;
            return b;
        }

        private static Grid BarGauge(out Border fill)
        {
            var g = new Grid { Height = 5, Margin = new Thickness(0, 10, 0, 11) };
            var track = new Border { CornerRadius = new CornerRadius(2.5) };
            track.SetResourceReference(Border.BackgroundProperty, "Track");
            fill = new Border { CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            fill.SetResourceReference(Border.BackgroundProperty, "RingBrush");
            g.Children.Add(track);
            g.Children.Add(fill);
            return g;
        }

        private Grid BuildPcView()
        {
            var g = new Grid();
            var sp = new StackPanel { Margin = new Thickness(0, 0, 8, 12) };
            TextBlock lCpu, lMem, lVram;
            _pcCpuSpark = new Spark { Height = 26 };
            _pcGpuSpark = new Spark { Height = 26 };
            _pcMemTrack = BarGauge(out _pcMemFill);
            _pcVramTrack = BarGauge(out _pcVramFill);
            Border cpu = MeterTile(out lCpu, out _pcCpu, out _pcCpuSub, _pcCpuSpark);
            Border mem = MeterTile(out lMem, out _pcMem, out _pcMemSub, _pcMemTrack);
            Border gpu = MeterTile(out _pcGpuLabel, out _pcGpu, out _pcGpuSub, _pcGpuSpark);
            Border vram = MeterTile(out lVram, out _pcVram, out _pcVramSub, _pcVramTrack);
            lCpu.Text = "Processor";
            lMem.Text = "Memory";
            _pcGpuLabel.Text = "Graphics";
            lVram.Text = "Video memory";
            sp.Children.Add(Columns(cpu, mem));
            Grid r2 = Columns(gpu, vram);
            r2.Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(r2);
            sp.Children.Add(BuildControlSwitches()); // Wi-Fi, Bluetooth, dark mode, the VPN sign (IslandWindow.Control.cs)

            var net = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 11, 14, 12), BorderThickness = new Thickness(1), Margin = new Thickness(0, 10, 0, 0) };
            net.SetResourceReference(Border.BackgroundProperty, "Surface");
            net.SetResourceReference(Border.BorderBrushProperty, "Hairline");
            Grid halves = Columns(NetHalf("", "Download", out _pcDown), NetHalf("", "Upload", out _pcUp));
            net.Child = halves;
            sp.Children.Add(net);
            sp.Children.Add(BuildBatterySection()); // wireless devices; takes no room while there are none
            sp.Children.Add(BuildPcMore());         // brightness, disks, the programs that use the most memory
            sp.Children.Add(BuildControlPower());   // lock, sleep, restart, shut down (IslandWindow.Control.cs)
            g.Children.Add(ScrollerSmart(sp));      // what is below the tiles is reached by scrolling
            SparkBrushes();
            return g;
        }

        private static StackPanel NetHalf(string glyph, string label, out TextBlock value)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock ic = Glyph(glyph, 13, "Sage");
            ic.Margin = new Thickness(0, 0, 10, 0);
            var texts = new StackPanel();
            value = Num(14.5, "Cream", FontWeights.SemiBold);
            value.Text = "–";
            texts.Children.Add(value);
            texts.Children.Add(Text(label, 11, "Muted", FontWeights.Normal, null));
            row.Children.Add(ic);
            row.Children.Add(texts);
            return row;
        }

        /// <summary>The little charts paint with the theme's accent; called again when the theme changes.</summary>
        private void SparkBrushes()
        {
            if (_pcCpuSpark == null) return;
            var sage = Application.Current.Resources["Sage"] as SolidColorBrush;
            if (sage == null) return;
            Color c = sage.Color;
            var fill = new LinearGradientBrush(Color.FromArgb(0x4A, c.R, c.G, c.B), Color.FromArgb(0x00, c.R, c.G, c.B), 90);
            fill.Freeze();
            foreach (Spark s in new[] { _pcCpuSpark, _pcGpuSpark })
            {
                s.Line = sage;
                s.Fill = fill;
                s.InvalidateVisual();
            }
        }

        private static string Gb(double v) { return v.ToString(v >= 100 ? "0" : "0.0", CultureInfo.InvariantCulture) + " GB"; }

        private void RefreshPc()
        {
            SysMon m = _c.Monitor;
            _c.SampleMonitor();
            _pcCpu.Text = m.Cpu < 0 ? "–" : Math.Round(m.Cpu) + "%";
            _pcCpuSpark.Values = m.CpuHistory;
            _pcCpuSpark.InvalidateVisual();
            if (m.MemTotalGb > 0)
            {
                _pcMem.Text = Gb(m.MemUsedGb);
                _pcMemSub.Text = "of " + Math.Round(m.MemTotalGb) + " GB";
                _pcMemFill.Width = Math.Max(0, _pcMemTrack.ActualWidth * Math.Min(1, m.MemUsedGb / m.MemTotalGb));
            }
            if (m.Gpu < 0)
            {
                _pcGpu.Text = "–";
                _pcGpuSub.Text = "";
                _pcVram.Text = "–";
                _pcVramSub.Text = "";
                _pcGpuLabel.ToolTip = "Graphics load is shown for NVIDIA cards.";
            }
            else
            {
                _pcGpu.Text = Math.Round(m.Gpu) + "%";
                _pcGpuSub.Text = m.GpuTemp >= 0 ? Math.Round(m.GpuTemp) + " °C" : "";
                if (!string.IsNullOrEmpty(m.GpuName)) { _pcGpuLabel.Text = m.GpuName; _pcGpuLabel.ToolTip = m.GpuName; }
                _pcGpuSpark.Values = m.GpuHistory;
                _pcGpuSpark.InvalidateVisual();
                if (m.VramTotalGb > 0)
                {
                    _pcVram.Text = Gb(m.VramUsedGb);
                    _pcVramSub.Text = "of " + Math.Round(m.VramTotalGb) + " GB";
                    _pcVramFill.Width = Math.Max(0, _pcVramTrack.ActualWidth * Math.Min(1, m.VramUsedGb / m.VramTotalGb));
                }
            }
            _pcDown.Text = SysMon.Speed(m.DownBps);
            _pcUp.Text = SysMon.Speed(m.UpBps);
            RefreshBattery();
            _c.Pc.Tick();
            RefreshPcMore();
        }
    }
}
