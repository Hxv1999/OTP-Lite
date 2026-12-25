using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using WinForms = System.Windows.Forms;

namespace OtpTool
{
    public partial class AccountWindow : Window
    {
        public Account Result { get; private set; }
        private readonly Account source;
        private string avatarImage;

        public AccountWindow(Account a, IEnumerable<string> groups = null)
        {
            InitializeComponent();
            source = a;
            FontFamily = Theme.AppFont;

            string[] algos = { "SHA-1", "SHA-256", "SHA-512" };
            string[] digits = { "6", "8" };
            string[] periods = { "30", "60", "15", "45", "90" };
            cbAlgo.ItemsSource = algos;
            cbDigits.ItemsSource = digits;
            cbPeriod.ItemsSource = periods;
            BuildGroupChips(groups);

            if (a != null)
            {
                Title = "编辑账号";
                titleBar.Title = "编辑账号";
                txtName.Text = a.Name ?? "";
                txtSecret.Text = a.Secret ?? "";
                txtNote.Text = a.Note ?? "";
                txtAvatar.Text = a.Avatar ?? "";
                txtGroup.Text = (a.Group ?? "").Trim();
                chkPinned.IsChecked = a.Pinned;
                avatarImage = a.AvatarImage;
                cbAlgo.SelectedItem = NormalizeAlgo(a.Algo);
                cbDigits.SelectedItem = (a.Digits == 8 ? "8" : "6");
                cbPeriod.SelectedItem = periods.Contains(a.Period.ToString()) ? a.Period.ToString() : "30";
                UpdateAvatarPreview();
            }
            else
            {
                Title = "添加账号";
                titleBar.Title = "添加账号";
                cbAlgo.SelectedItem = "SHA-1";
                cbDigits.SelectedItem = "6";
                cbPeriod.SelectedItem = "30";
            }
        }

        /// <summary>把已有分组做成快捷小按钮，点一下直接填入分组输入框（也可以手输新分组名）</summary>
        private void BuildGroupChips(IEnumerable<string> groups)
        {
            if (groupChips == null) return;
            groupChips.Children.Clear();
            List<string> list = new List<string>();
            if (groups != null)
                foreach (string g in groups)
                {
                    string t = (g ?? "").Trim();
                    if (t.Length > 0 && !list.Any(x => string.Equals(x, t, StringComparison.OrdinalIgnoreCase))) list.Add(t);
                }
            foreach (string g in list)
            {
                string name = g;
                Button b = new Button
                {
                    Content = name,
                    Style = (Style)FindResource("SoftBtn"),
                    Height = 24,
                    FontSize = 10.5,
                    Padding = new Thickness(10, 0, 10, 0),
                    Margin = new Thickness(0, 0, 6, 6),
                    ToolTip = "使用分组「" + name + "」"
                };
                b.Click += delegate { txtGroup.Text = name; txtGroup.CaretIndex = name.Length; };
                groupChips.Children.Add(b);
            }
            groupChips.Visibility = list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string NormalizeAlgo(string a)
        {
            string u = (a ?? "").ToUpperInvariant().Replace("-", "");
            if (u == "SHA256") return "SHA-256";
            if (u == "SHA512") return "SHA-512";
            return "SHA-1";
        }

        private void AvatarPick_Click(object sender, RoutedEventArgs e)
        {
            WinForms.OpenFileDialog d = new WinForms.OpenFileDialog();
            d.Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp";
            if (d.ShowDialog() != WinForms.DialogResult.OK) return;
            try
            {
                using (Bitmap src = new Bitmap(d.FileName))
                {
                    int s = Math.Min(src.Width, src.Height);
                    using (Bitmap square = new Bitmap(96, 96))
                    using (Graphics g = Graphics.FromImage(square))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.DrawImage(src, new Rectangle(0, 0, 96, 96), new Rectangle((src.Width - s) / 2, (src.Height - s) / 2, s, s), GraphicsUnit.Pixel);
                        using (MemoryStream ms = new MemoryStream())
                        {
                            square.Save(ms, ImageFormat.Png);
                            avatarImage = Convert.ToBase64String(ms.ToArray());
                        }
                    }
                }
                UpdateAvatarPreview();
            }
            catch (Exception ex) { Msg.Show("读取图片失败：" + ex.Message, "OTP Lite"); }
        }

        private void AvatarClear_Click(object sender, RoutedEventArgs e)
        {
            avatarImage = null;
            UpdateAvatarPreview();
        }

        private void UpdateAvatarPreview()
        {
            avatarPreview.Child = null;
            if (!string.IsNullOrEmpty(avatarImage))
            {
                try
                {
                    byte[] b = Convert.FromBase64String(avatarImage);
                    using (MemoryStream ms = new MemoryStream(b))
                    {
                        BitmapImage bi = new BitmapImage();
                        bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = ms; bi.EndInit();
                        avatarImageBox.Source = bi;
                    }
                }
                catch { avatarImageBox.Source = null; }
            }
            else avatarImageBox.Source = null;
        }

        private void QrImport_Click(object sender, RoutedEventArgs e)
        {
            WinForms.OpenFileDialog d = new WinForms.OpenFileDialog();
            d.Filter = "二维码图片 (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp";
            if (d.ShowDialog() != WinForms.DialogResult.OK) return;
            try
            {
                using (Bitmap bmp = new Bitmap(d.FileName))
                {
                    string text = QrDecode.Decode(bmp);
                    if (string.IsNullOrEmpty(text)) { Msg.Show("没识别出二维码，请换一张更清晰的图片。", "OTP Lite"); return; }
                    ApplyQrText(text);
                }
            }
            catch (Exception ex) { Msg.Show("识别失败：" + ex.Message, "OTP Lite"); }
        }

        private void ApplyQrText(string text)
        {
            text = text.Trim();
            int idx = text.ToLowerInvariant().IndexOf("otpauth://");
            if (idx < 0) { Msg.Show("二维码内容不是 otpauth:// 链接。", "OTP Lite"); return; }
            Account a = Totp.ParseOtpAuth(text.Substring(idx));
            if (a == null || string.IsNullOrEmpty(a.Secret)) { Msg.Show("无法解析该链接。", "OTP Lite"); return; }
            txtName.Text = a.Name;
            txtSecret.Text = a.Secret;
            txtNote.Text = a.Note;
            cbAlgo.SelectedItem = NormalizeAlgo(a.Algo);
            cbDigits.SelectedItem = a.Digits == 8 ? "8" : "6";
            cbPeriod.ItemsSource = new[] { "30", "60", "15", "45", "90", a.Period.ToString() };
            cbPeriod.SelectedItem = a.Period.ToString();
            Msg.Show("已识别：" + a.Name, "OTP Lite");
        }

        private void OK_Click(object sender, RoutedEventArgs e)
        {
            string name = txtName.Text.Trim();
            string secret = txtSecret.Text.Trim();
            if (string.IsNullOrEmpty(name)) { Msg.Show("请填写名称。", "OTP Lite"); return; }
            if (string.IsNullOrEmpty(secret)) { Msg.Show("请填写密钥。", "OTP Lite"); return; }
            // 校验密钥
            try { Totp.Base32Decode(secret); }
            catch (Exception ex) { Msg.Show("密钥无效：" + ex.Message, "OTP Lite"); return; }

            Result = new Account
            {
                Id = source != null ? source.Id : Guid.NewGuid().ToString("N"),
                Name = name,
                Secret = secret,
                Algo = (string)cbAlgo.SelectedItem,
                Digits = int.Parse((string)cbDigits.SelectedItem),
                Period = int.Parse((string)cbPeriod.SelectedItem),
                Note = txtNote.Text.Trim(),
                Avatar = txtAvatar.Text.Trim(),
                AvatarImage = avatarImage,
                Group = (txtGroup.Text ?? "").Trim(),
                Pinned = chkPinned.IsChecked == true
            };
            DialogResult = true;
            Close();
        }

        private void TitleClose(object sender, EventArgs e)
        {
            try { DialogResult = false; } catch { }
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Escape) { DialogResult = false; Close(); }
        }
    }
}
