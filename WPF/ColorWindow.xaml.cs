// OTP Lite WPF - 应用内自定义颜色窗口（替掉 WinForms 那个老式 ColorDialog）
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DColor = System.Drawing.Color;

namespace OtpTool
{
    public partial class ColorWindow : Window
    {
        public DColor SelectedColor { get; private set; }

        private double hue = 210, sat = 0.75, val = 0.75;
        private bool updating;
        private bool draggingSv;
        private bool draggingHue;

        private static readonly string[] Presets = {
            "#0F6CBD", "#2563EB", "#5B5BD6", "#0E9BA8", "#16A34A", "#84CC16", "#EA8C1A",
            "#F59E0B", "#DC2626", "#D926A8", "#9333EA", "#64748B", "#0F172A", "#FFFFFF"
        };

        public ColorWindow(DColor initial)
        {
            InitializeComponent();
            FontFamily = Theme.AppFont;
            Owner = Application.Current.MainWindow;
            BuildPresets();
            SetColor(initial, true);
        }

        private void BuildPresets()
        {
            foreach (string hex in Presets)
            {
                DColor c = FromHex(hex);
                Button b = new Button
                {
                    Style = (Style)FindResource("PresetSwatch"),
                    Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)),
                    ToolTip = hex,
                    Tag = hex
                };
                b.Click += Preset_Click;
                presetWrap.Children.Add(b);
            }
        }

        private void Preset_Click(object sender, RoutedEventArgs e)
        {
            Button b = sender as Button;
            if (b == null) return;
            SetRgb(FromHex((string)b.Tag), true);
        }

        public void SetColor(DColor c, bool syncTexts)
        {
            SetRgb(c, syncTexts);
        }

        private void SetRgb(DColor c, bool syncTexts)
        {
            double h, s, v;
            RgbToHsv(c, out h, out s, out v);
            hue = h; sat = s; val = v;
            Refresh(syncTexts);
        }

        private void Refresh(bool syncTexts)
        {
            updating = true;
            DColor hc = HsvToRgb(hue, 1, 1);
            svBase.Fill = new SolidColorBrush(Color.FromRgb(hc.R, hc.G, hc.B));

            double x = sat * svCanvas.Width, y = (1 - val) * svCanvas.Height;
            Canvas.SetLeft(svRing, x - 7); Canvas.SetTop(svRing, y - 7);
            Canvas.SetLeft(svDot, x - 4); Canvas.SetTop(svDot, y - 4);
            Canvas.SetLeft(hueThumb, hue / 360.0 * hueCanvas.Width - 3);

            DColor c = HsvToRgb(hue, sat, val);
            SelectedColor = c;
            preview.Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
            previewText.Foreground = Theme.WBrush(Theme.InkOn(c));

            if (syncTexts)
            {
                hexBox.Text = "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
                rBox.Text = c.R.ToString();
                gBox.Text = c.G.ToString();
                bBox.Text = c.B.ToString();
            }
            updating = false;
        }

        private void Sv_Mouse(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                draggingSv = true;
                svCanvas.CaptureMouse();
            }
            SvUpdate();
        }

        private void Sv_MouseMove(object sender, MouseEventArgs e)
        {
            SvUpdate();
        }

        private void SvUpdate()
        {
            if (!draggingSv) return;
            Point p = Mouse.GetPosition(svCanvas);
            sat = Clamp(p.X / svCanvas.Width, 0, 1);
            val = Clamp(1 - p.Y / svCanvas.Height, 0, 1);
            Refresh(true);
        }

        private void Sv_MouseUp(object sender, MouseButtonEventArgs e)
        {
            draggingSv = false;
            if (svCanvas.IsMouseCaptured) svCanvas.ReleaseMouseCapture();
        }

        private void Hue_Mouse(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                draggingHue = true;
                hueCanvas.CaptureMouse();
            }
            HueUpdate();
        }

        private void Hue_MouseMove(object sender, MouseEventArgs e)
        {
            HueUpdate();
        }

        private void HueUpdate()
        {
            if (!draggingHue) return;
            Point p = Mouse.GetPosition(hueCanvas);
            hue = Clamp(p.X / hueCanvas.Width, 0, 1) * 360;
            Refresh(true);
        }

        private void Hue_MouseUp(object sender, MouseButtonEventArgs e)
        {
            draggingHue = false;
            if (hueCanvas.IsMouseCaptured) hueCanvas.ReleaseMouseCapture();
        }

        private void Hex_Changed(object sender, TextChangedEventArgs e)
        {
            if (updating) return;
            DColor c;
            if (!TryHex(hexBox.Text, out c)) return;
            SetRgb(c, false);
        }

        private void Rgb_Changed(object sender, TextChangedEventArgs e)
        {
            if (updating) return;
            int r, g, b;
            if (!int.TryParse(rBox.Text, out r) || !int.TryParse(gBox.Text, out g) ||
                !int.TryParse(bBox.Text, out b)) return;
            if (r < 0 || r > 255 || g < 0 || g > 255 || b < 0 || b > 255) return;
            SetRgb(DColor.FromArgb(r, g, b), false);
        }

        private void Ok_Click(object sender, RoutedEventArgs e) { DialogResult = true; }
        private void Cancel_Click(object sender, RoutedEventArgs e) { DialogResult = false; }
        private void TitleBar_Close(object sender, EventArgs e) { DialogResult = false; }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) DialogResult = false;
            else if (e.Key == Key.Enter && !(e.OriginalSource is TextBox)) DialogResult = true;
        }

        private static double Clamp(double v, double lo, double hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }

        private static DColor FromHex(string hex)
        {
            DColor c;
            return TryHex(hex, out c) ? c : DColor.FromArgb(15, 108, 189);
        }

        private static bool TryHex(string text, out DColor c)
        {
            c = DColor.Empty;
            if (string.IsNullOrEmpty(text)) return false;
            string s = text.Trim().TrimStart('#');
            if (s.Length != 6) return false;
            int r, g, b;
            try
            {
                r = Convert.ToInt32(s.Substring(0, 2), 16);
                g = Convert.ToInt32(s.Substring(2, 2), 16);
                b = Convert.ToInt32(s.Substring(4, 2), 16);
            }
            catch { return false; }
            c = DColor.FromArgb(r, g, b);
            return true;
        }

        private static DColor HsvToRgb(double h, double s, double v)
        {
            h = ((h % 360) + 360) % 360 / 60.0;
            int sector = (int)Math.Floor(h);
            double f = h - sector;
            double p = v * (1 - s), q = v * (1 - s * f), t = v * (1 - s * (1 - f));
            double r = 0, g = 0, b = 0;
            switch (sector)
            {
                case 0: r = v; g = t; b = p; break;
                case 1: r = q; g = v; b = p; break;
                case 2: r = p; g = v; b = t; break;
                case 3: r = p; g = q; b = v; break;
                case 4: r = t; g = p; b = v; break;
                default: r = v; g = p; b = q; break;
            }
            return DColor.FromArgb((int)Math.Round(r * 255), (int)Math.Round(g * 255), (int)Math.Round(b * 255));
        }

        private static void RgbToHsv(DColor c, out double h, out double s, out double v)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
            double d = max - min;
            v = max;
            s = max <= 0 ? 0 : d / max;
            if (d <= 0) { h = 0; return; }
            if (max == r) h = 60 * ((g - b) / d % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }
    }
}
