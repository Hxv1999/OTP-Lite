using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace OtpTool
{
    public partial class OtpCard : UserControl
    {
        public Account Acc { get; private set; }
        public event EventHandler<Account> EditRequested;
        public event EventHandler<Account> DeleteRequested;
        public event EventHandler<Account> QrRequested;
        public event EventHandler<Account> PinRequested;

        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private string code = "";
        private bool masked;

        // 倒计时环：几何只建一次，刷新时只改弧线端点（不要改用 StrokeDashArray，
        // 实测在 WPF 中虚线方式画不出圆弧，会导致倒计时圈完全静止）
        private const double RingSize = 38;
        private const double RingRadius = 15;
        private const double RingThick = 3;
        private Ellipse ringTrack;
        private Path ringArc;
        private PathFigure arcFig;
        private ArcSegment arcSeg;

        // 头像解码缓存：同一张头像只在首次解码，搜索/重建卡片时直接复用
        private static readonly Dictionary<string, ImageSource> AvatarCache = new Dictionary<string, ImageSource>();
        private static readonly Geometry AvatarClip = CreateAvatarClip();

        private static Geometry CreateAvatarClip()
        {
            Geometry g = new EllipseGeometry(new Rect(0, 0, 100, 100));
            g.Freeze();
            return g;
        }

        private long lastSlot = long.MinValue;
        private int lastRemain = int.MinValue;
        private bool lastWarn;

        public OtpCard()
        {
            InitializeComponent();
            // 验证码颜色跟随强调色（换主题色时自动生效）
            codeText.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
            BuildRing();
        }

        public string CurrentCode { get { return (code != "错误") ? code : null; } }

        private void BuildRing()
        {
            double cx = RingSize / 2, cy = RingSize / 2;

            ringTrack = new Ellipse { Width = RingRadius * 2, Height = RingRadius * 2, StrokeThickness = RingThick };
            ringTrack.SetResourceReference(Shape.StrokeProperty, "TrackBrush");
            Canvas.SetLeft(ringTrack, cx - RingRadius);
            Canvas.SetTop(ringTrack, cy - RingRadius);
            ringCanvas.Children.Add(ringTrack);

            // 几何只建一次；起点在正上方，顺时针画到剩余比例对应的角度
            arcSeg = new ArcSegment
            {
                Size = new Size(RingRadius, RingRadius),
                SweepDirection = SweepDirection.Clockwise,
                IsLargeArc = false,
                Point = PointOn(cx, cy, RingRadius, -90)
            };
            arcFig = new PathFigure { StartPoint = PointOn(cx, cy, RingRadius, -90), IsClosed = false };
            arcFig.Segments.Add(arcSeg);
            PathGeometry geo = new PathGeometry();
            geo.Figures.Add(arcFig);

            ringArc = new Path
            {
                Data = geo,
                StrokeThickness = RingThick,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            ringArc.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
            ringCanvas.Children.Add(ringArc);
        }

        public void Set(Account a)
        {
            Acc = a;
            nameText.Text = a.Name ?? "";
            badgeText.Text = (a.Algo ?? "SHA-1") + " · " + a.Digits + "位 · " + a.Period + "s";
            noteText.Text = string.IsNullOrEmpty(a.Note) ? "" : a.Note;
            noteText.Visibility = string.IsNullOrEmpty(a.Note) ? Visibility.Collapsed : Visibility.Visible;
            // 置顶状态：图标换成取消置顶样式 + 强调色，卡片边框也跟着高亮
            bool pinned = a.Pinned;
            pinIcon.Text = pinned ? "\uE77A" : "\uE718";
            pinIcon.SetResourceReference(TextBlock.ForegroundProperty, pinned ? "AccentTextBrush" : "SubBrush");
            pinBtn.ToolTip = pinned ? "取消置顶" : "置顶显示";
            cardBorder.SetResourceReference(Border.BorderBrushProperty, pinned ? "AccentBrush" : "BorderBrush");
            RenderAvatar();
            lastSlot = long.MinValue;
            Update(DateTime.UtcNow);
        }

        public void SetMasked(bool m)
        {
            if (masked == m) return;    // 状态没变就不重算验证码
            masked = m;
            lastSlot = long.MinValue;   // 强制重刷文本
            Update(DateTime.UtcNow);
        }

        private void RenderAvatar()
        {
            avatarRing.Child = null;
            if (Acc == null) return;

            string initial = !string.IsNullOrEmpty(Acc.Name) ? Acc.Name.Substring(0, 1) : "?";
            string text = string.IsNullOrEmpty(Acc.Avatar) ? initial : Acc.Avatar;

            Image img = null;
            string b64 = Acc.AvatarImage;
            if (!string.IsNullOrEmpty(b64))
            {
                ImageSource cached;
                lock (AvatarCache) AvatarCache.TryGetValue(b64, out cached);
                if (cached == null)
                {
                    try
                    {
                        byte[] b = Convert.FromBase64String(b64);
                        using (System.IO.MemoryStream ms = new System.IO.MemoryStream(b))
                        {
                            BitmapImage bi = new BitmapImage();
                            bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = ms; bi.EndInit();
                            bi.Freeze();
                            cached = bi;
                        }
                        lock (AvatarCache)
                        {
                            if (AvatarCache.Count >= 80) AvatarCache.Clear();
                            AvatarCache[b64] = cached;
                        }
                    }
                    catch { cached = null; }
                }
                if (cached != null)
                {
                    img = new Image { Source = cached, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    img.Clip = AvatarClip;
                }
            }

            if (img != null)
            {
                avatarRing.Child = img;
            }
            else
            {
                TextBlock tb = new TextBlock
                {
                    Text = text,
                    FontSize = text.Length > 2 ? 12 : (text.Length > 1 ? 14 : 18),
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    FontWeight = FontWeights.SemiBold
                };
                avatarRing.Child = tb;
            }
        }

        /// <summary>每帧刷新：倒计时环连续走，验证码只在周期切换时重算。</summary>
        public void Update(DateTime utcNow)
        {
            if (Acc == null) return;
            int period = Acc.Period > 0 ? Acc.Period : 30;

            // 用带小数的总秒数算，避免整秒取模导致每秒回跳（原来一顿一顿就是这里）
            double total = (utcNow - Epoch).TotalSeconds;
            long sec = (long)Math.Floor(total);
            long slot = (long)Math.Floor(total / period);
            double inPeriod = total - slot * (double)period;
            double remainF = period - inPeriod;
            if (remainF < 0) remainF = 0;
            if (remainF > period) remainF = period;
            int remain = (int)Math.Ceiling(remainF - 1e-9);
            if (remain < 0) remain = 0;

            if (slot != lastSlot)
            {
                lastSlot = slot;
                try
                {
                    code = Totp.Compute(Acc.Secret, Acc.Algo, Acc.Digits, Acc.Period, sec);
                    ToolTip = null;
                }
                catch (Exception ex)
                {
                    code = "错误";
                    ToolTip = ex.Message;
                }
                codeText.Text = masked ? new string('•', code.Length) : Group(code);
            }

            if (remain != lastRemain)
            {
                lastRemain = remain;
                secText.Text = remain.ToString(CultureInfo.InvariantCulture);
            }

            bool warn = remain <= 5;
            if (warn != lastWarn)
            {
                lastWarn = warn;
                secText.SetResourceReference(TextBlock.ForegroundProperty, warn ? "WarnBrush" : "FaintBrush");
                ringArc.SetResourceReference(Shape.StrokeProperty, warn ? "WarnBrush" : "AccentBrush");
            }

            DrawRing(remainF / period);
        }

        private void DrawRing(double frac)
        {
            if (frac < 0) frac = 0; if (frac > 1) frac = 1;
            double sweep = frac * 359.95;          // 留一点缝，避免首尾重合看不见
            double cx = RingSize / 2, cy = RingSize / 2;

            // 只改端点，不重建图形
            arcSeg.IsLargeArc = sweep > 180;
            arcSeg.Point = PointOn(cx, cy, RingRadius, -90 + sweep);
            ringArc.Visibility = sweep < 0.3 ? Visibility.Hidden : Visibility.Visible;
        }

        private static Point PointOn(double cx, double cy, double r, double angleDeg)
        {
            double a = angleDeg * Math.PI / 180.0;
            return new Point(cx + r * Math.Cos(a), cy + r * Math.Sin(a));
        }

        private static string Group(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= 3) return s;
            int split = s.Length == 8 ? 4 : 3;
            return s.Substring(0, split) + " " + s.Substring(split);
        }

        private void Card_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (string.IsNullOrEmpty(code) || code == "错误") return;
            bool ok = ClipUtil.SetText(code);
            MainWindow mw = Window.GetWindow(this) as MainWindow;
            if (mw != null)
                mw.SetStatus(ok ? "已复制到剪贴板" : "复制失败，请再点一次");
        }

        private void Edit_Click(object sender, RoutedEventArgs e) { if (Acc != null) EditRequested?.Invoke(this, Acc); }
        private void Delete_Click(object sender, RoutedEventArgs e) { if (Acc != null) DeleteRequested?.Invoke(this, Acc); }
        private void Qr_Click(object sender, RoutedEventArgs e) { if (Acc != null) QrRequested?.Invoke(this, Acc); }
        private void Pin_Click(object sender, RoutedEventArgs e) { if (Acc != null) PinRequested?.Invoke(this, Acc); }
    }
}
