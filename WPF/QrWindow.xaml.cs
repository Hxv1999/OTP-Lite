using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using WinForms = System.Windows.Forms;

namespace OtpTool
{
    public partial class QrWindow : Window
    {
        private readonly Account acc;

        public QrWindow(Account a)
        {
            InitializeComponent();
            acc = a;
            FontFamily = Theme.AppFont;
            Title = "二维码 · " + a.Name;
            titleBar.Title = Title;
            nameText.Text = a.Name;
            urlText.Text = BuildUrl(a);
            RenderQr();
        }

        private string BuildUrl(Account a)
        {
            string name = string.IsNullOrEmpty(a.Name) ? "OTP" : a.Name;
            string label = string.IsNullOrEmpty(a.Note) ? name : a.Note + ":" + name;
            return "otpauth://totp/" + Uri.EscapeDataString(label)
                 + "?secret=" + a.Secret
                 + "&issuer=" + Uri.EscapeDataString(a.Note ?? "")
                 + "&algorithm=" + (a.Algo ?? "SHA-1").Replace("-", "")
                 + "&digits=" + a.Digits + "&period=" + a.Period;
        }

        private void RenderQr()
        {
            try
            {
                System.Drawing.Color dark = System.Drawing.Color.FromArgb(Theme.Text.R, Theme.Text.G, Theme.Text.B);
                System.Drawing.Color light = System.Drawing.Color.FromArgb(Theme.CardBg.R, Theme.CardBg.G, Theme.CardBg.B);
                using (Bitmap bmp = Qr.Render(urlText.Text, 8, 3, dark, light))
                using (MemoryStream ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    ms.Position = 0;
                    BitmapImage bi = new BitmapImage();
                    bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = ms; bi.EndInit();
                    qrImage.Source = bi;
                }
            }
            catch (Exception ex) { Msg.Show("生成二维码失败：" + ex.Message, "OTP Lite"); }
        }

        private void TitleClose(object sender, EventArgs e) { Close(); }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            WinForms.SaveFileDialog d = new WinForms.SaveFileDialog();
            d.Filter = "PNG 图片 (*.png)|*.png";
            d.FileName = "otp-" + acc.Name + ".png";
            if (d.ShowDialog() != WinForms.DialogResult.OK) return;
            try
            {
                System.Drawing.Color dark = System.Drawing.Color.FromArgb(Theme.Text.R, Theme.Text.G, Theme.Text.B);
                System.Drawing.Color light = System.Drawing.Color.FromArgb(Theme.CardBg.R, Theme.CardBg.G, Theme.CardBg.B);
                using (Bitmap bmp = Qr.Render(urlText.Text, 12, 4, dark, light)) bmp.Save(d.FileName, ImageFormat.Png);
                Msg.Show("已保存：" + d.FileName, "OTP Lite");
            }
            catch (Exception ex) { Msg.Show("保存失败：" + ex.Message, "OTP Lite"); }
        }

        private void CopyUrl_Click(object sender, RoutedEventArgs e)
        {
            try { Clipboard.SetText(urlText.Text); Msg.Show("链接已复制。", "OTP Lite"); }
            catch { }
        }
    }
}
