using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Navigation;
using DColor = System.Drawing.Color;
using WinForms = System.Windows.Forms;

namespace OtpTool
{
    public partial class SettingsWindow : Window
    {
        private string[] fontItems;
        private bool loading = true;

        // 主题色预设
        private static readonly string[] AccentPresets = {
            "", "#0F6CBD", "#5B5BD6", "#0E9BA8", "#16A34A", "#EA8C1A", "#DC2626", "#9333EA", "#D926A8"
        };
        private static readonly string[] AccentNames = {
            "自动", "蓝色", "靛蓝", "青色", "绿色", "橙色", "红色", "紫色", "洋红"
        };

        public SettingsWindow()
        {
            InitializeComponent();
            FontFamily = Theme.AppFont;
            Owner = Application.Current.MainWindow;

            // 主题
            rbLight.IsChecked = Theme.Mode == "light";
            rbDark.IsChecked = Theme.Mode == "dark";
            rbAuto.IsChecked = Theme.Mode == "auto";
            chkTray.IsChecked = AppCfg.MinToTray;
            rbMatDefault.IsChecked = !Theme.Acrylic;
            rbMatAcrylic.IsChecked = Theme.Acrylic;
            materialHint.Visibility = Theme.Acrylic ? Visibility.Visible : Visibility.Collapsed;

            // 主题色（圆形色块，选中自动打勾）
            Style swatch = (Style)FindResource("SwatchRadio");
            for (int i = 0; i < AccentPresets.Length; i++)
            {
                RadioButton b = new RadioButton
                {
                    Style = swatch,
                    GroupName = "accent",
                    ToolTip = AccentNames[i],
                    Tag = AccentPresets[i],
                    IsChecked = string.Equals(Theme.AccentHex, AccentPresets[i], StringComparison.OrdinalIgnoreCase)
                };
                if (string.IsNullOrEmpty(AccentPresets[i]))
                {
                    // 「自动」用系统强调色的实际颜色做预览，避免色块与实际不一致
                    DColor sys = Theme.SystemAccentColor;
                    b.Background = new SolidColorBrush(Color.FromRgb(sys.R, sys.G, sys.B));
                }
                else
                    b.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(AccentPresets[i]));
                b.Checked += AccentPreset_Click;
                accentWrap.Children.Add(b);
            }

            // 自定义色块：当前主题色不在预设里时，显示为自定义色并选中
            bool isPreset = false;
            foreach (string hex in AccentPresets)
                if (string.Equals(hex, Theme.AccentHex, StringComparison.OrdinalIgnoreCase)) { isPreset = true; break; }
            if (!string.IsNullOrEmpty(Theme.AccentHex) && !isPreset)
            {
                try
                {
                    DColor c = System.Drawing.ColorTranslator.FromHtml(Theme.AccentHex);
                    rbCustom.Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
                    rbCustom.Foreground = Theme.WBrush(Theme.InkOn(c));
                    rbCustom.IsChecked = true;
                }
                catch { }
            }
            else
            {
                rbCustom.SetResourceReference(BackgroundProperty, "FieldBrush");
                rbCustom.SetResourceReference(ForegroundProperty, "TextBrush");
            }

            // 字体下拉框（枚举系统字体只做一次）
            string[] installed = Theme.InstalledFonts();
            fontItems = new string[installed.Length + 1];
            fontItems[0] = "系统默认";
            for (int i = 0; i < installed.Length; i++) fontItems[i + 1] = installed[i];
            cbFont.ItemsSource = fontItems;
            string cur = string.IsNullOrEmpty(Theme.FontName) ? fontItems[0] : Theme.FontName;
            cbFont.SelectedItem = cur;

            // 缩放下拉框
            string[] scales = { "跟随系统", "100%", "110%", "125%", "150%", "175%", "200%" };
            cbScale.ItemsSource = scales;
            cbScale.SelectedIndex = Theme.ScaleOverride <= 0 ? 0 : ScaleToIndex(Theme.ScaleOverride);

            // 数据页
            txtDataDir.Text = AppCfg.DataDir;
            chkEncrypt.IsChecked = AppCfg.Encrypt;
            selMode.SelectedIndex = AppCfg.Mode == "win" ? 1 : 0;

            // 同步页
            selSync.SelectedIndex = AppCfg.SyncMode == "folder" ? 1 : (AppCfg.SyncMode == "webdav" ? 2 : 0);
            txtSyncFolder.Text = AppCfg.SyncFolder ?? "";
            txtDavUrl.Text = AppCfg.DavUrl ?? "";
            txtDavUser.Text = AppCfg.DavUser ?? "";
            chkAutoPull.IsChecked = AppCfg.SyncOnStart;
            RefreshSyncVisibility();

            // 关于页
            aboutIcon.Source = AppIcon.Source;
            exportHint.Text = (AppCfg.Encrypt
                ? "备份 = 原样复制当前数据文件（已加密，仍是密文）；密钥文本是明文 otpauth 链接，注意保管。"
                : "备份 = 原样复制当前数据文件（明文 JSON）；密钥文本是明文 otpauth 链接，注意保管。")
                + "\n导入支持 2FAS 备份（.2fas，开启密码保护的会提示输入备份密码解密）/ JSON / 密钥文本。";
            aboutVersion.Text = "版本 " + UpdateService.DisplayVersion() + " · TOTP / RFC 6238 · WPF";

            loading = false;

            // 更新结果：启动时已后台检查过则直接显示缓存；否则检查一次
            if (UpdateService.Checked || UpdateService.Checking)
                ShowUpdateResult();
            else
                UpdateService.Check(false, ShowUpdateResult);
        }

        private int ScaleToIndex(float s)
        {
            float[] vals = { 1f, 1.1f, 1.25f, 1.5f, 1.75f, 2f };
            int best = 0; double min = 999;
            for (int i = 0; i < vals.Length; i++)
            {
                double d = Math.Abs(vals[i] - s);
                if (d < min) { min = d; best = i + 1; }
            }
            return best;
        }
        private float IndexToScale(int i)
        {
            float[] vals = { 1f, 1.1f, 1.25f, 1.5f, 1.75f, 2f };
            return i <= 0 ? 0f : vals[Math.Min(i - 1, vals.Length - 1)];
        }

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (loading) return;
            pageAppearance.Visibility = navAppearance.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            pageData.Visibility = navData.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            pageSync.Visibility = navSync.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            pageAbout.Visibility = navAbout.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        }

        private void AccentPreset_Click(object sender, RoutedEventArgs e)
        {
            if (loading) return;
            RadioButton b = sender as RadioButton;
            if (b == null) return;
            Theme.AccentHex = (string)b.Tag;
            Theme.Apply(Theme.ResolveDark());
            appliedText.Text = "主题色已切换";
        }

        private void CustomColor_Click(object sender, RoutedEventArgs e)
        {
            if (loading) return;

            // 记下点之前的预设色，取消取色时恢复选中状态
            RadioButton previous = null;
            foreach (UIElement el in accentWrap.Children)
            {
                RadioButton r = el as RadioButton;
                if (r != null && r.IsChecked == true) { previous = r; break; }
            }

            DColor current = string.IsNullOrEmpty(Theme.AccentHex)
                ? DColor.FromArgb(Theme.Accent.R, Theme.Accent.G, Theme.Accent.B)
                : System.Drawing.ColorTranslator.FromHtml(Theme.AccentHex);
            ColorWindow w = new ColorWindow(current) { Owner = this };
            if (w.ShowDialog() != true)
            {
                rbCustom.IsChecked = false;
                if (previous != null) previous.IsChecked = true;
                return;
            }

            DColor c = w.SelectedColor;
            Theme.AccentHex = "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
            rbCustom.Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
            rbCustom.Foreground = Theme.WBrush(Theme.InkOn(c));
            rbCustom.IsChecked = true;
            Theme.Apply(Theme.ResolveDark());
            appliedText.Text = "主题色已自定义";
        }

        private void ThemeRadio_Changed(object sender, RoutedEventArgs e)
        {
            if (loading) return;
            if (rbLight.IsChecked == true) Theme.Mode = "light";
            else if (rbDark.IsChecked == true) Theme.Mode = "dark";
            else Theme.Mode = "auto";
            Theme.Apply(Theme.ResolveDark());
        }

        private void Material_Changed(object sender, RoutedEventArgs e)
        {
            if (loading) return;
            Theme.Acrylic = rbMatAcrylic.IsChecked == true;
            materialHint.Visibility = Theme.Acrylic ? Visibility.Visible : Visibility.Collapsed;
            Theme.Apply(Theme.ResolveDark());
            if (Theme.Acrylic && !Ui.TransparencyEnabled)
                appliedText.Text = "已选亚克力，但系统「透明效果」是关的，需在 个性化 → 颜色 里打开";
            else
                appliedText.Text = Theme.Acrylic ? "已切换为亚克力材质" : "已切换为默认材质";
        }

        private void FontCombo_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (loading) return;
            string sel = cbFont.SelectedItem as string;
            if (string.IsNullOrEmpty(sel)) return;
            Theme.FontName = sel == fontItems[0] ? "" : sel;
            Theme.ApplyFont();
        }

        private void Encrypt_Changed(object sender, RoutedEventArgs e)
        {
            if (loading) return;
            selMode.IsEnabled = chkEncrypt.IsChecked == true;
            btnChangePwd.IsEnabled = chkEncrypt.IsChecked == true;
        }

        private void SelSync_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (loading) return;
            RefreshSyncVisibility();
        }

        private void RefreshSyncVisibility()
        {
            int i = selSync.SelectedIndex;
            folderPanel.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
            davPanel.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
            syncActions.Visibility = i > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void PickDataDir_Click(object sender, RoutedEventArgs e)
        {
            WinForms.FolderBrowserDialog d = new WinForms.FolderBrowserDialog();
            d.Description = "选择存放账号数据的文件夹";
            d.SelectedPath = AppCfg.DataDir;
            if (d.ShowDialog() != WinForms.DialogResult.OK) return;
            string target = d.SelectedPath;
            // 飞牛版为了账号隔离，会把数据写在所选共享目录的 users\<账号哈希>\ 子目录里。
            // 如果用户选的是飞牛同步目录的根（或 users 这一层），且里面恰好只有一个账号子目录，
            // 自动定位到该子目录，避免两端「选了同一地址」却各写各的文件导致不同步。
            string autoNote = "";
            try
            {
                bool hasData = File.Exists(Path.Combine(target, "accounts.json"))
                    || File.Exists(Path.Combine(target, "accounts.dat"));
                if (!hasData)
                {
                    string users = Path.Combine(target, "users");
                    if (!Directory.Exists(users)
                        && string.Equals(Path.GetFileName(target.TrimEnd('\\', '/')), "users", StringComparison.OrdinalIgnoreCase))
                        users = target;   // 用户直接选了 users 这一层
                    if (Directory.Exists(users))
                    {
                        string[] subs = Directory.GetDirectories(users);
                        if (subs.Length == 1)
                        {
                            target = subs[0];
                            autoNote = "\n\n（已自动定位到飞牛版隔离目录 users\\" + Path.GetFileName(target) + "）";
                        }
                    }
                }
            }
            catch { }
            if (string.Equals(target, AppCfg.DataDir, StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                if (!Directory.Exists(target)) Directory.CreateDirectory(target);
                string[] names = { "accounts.json", "accounts.dat" };
                foreach (string n in names)
                {
                    string src = Path.Combine(AppCfg.DataDir, n);
                    string dst = Path.Combine(target, n);
                    // 目标目录里已有同步下来的数据文件时不覆盖，避免把飞牛端的数据冲掉
                    if (File.Exists(src) && !File.Exists(dst)) File.Copy(src, dst, true);
                }
                AppCfg.DataDir = target;
                txtDataDir.Text = target;
                Msg.Show("数据目录已设为：" + target + autoNote + "\n\n建议重启程序确认无误。", "OTP Lite");
            }
            catch (Exception ex) { Msg.Show("迁移失败：" + ex.Message, "OTP Lite"); }
        }

        // ========== 检查更新（逻辑在 UpdateService，供启动与设置页共用） ==========
        private void ShowUpdateResult()
        {
            checkUpdateBtn.IsEnabled = !UpdateService.Checking;
            if (UpdateService.Checking)
            {
                updateStatus.SetResourceReference(TextBlock.ForegroundProperty, "SubBrush");
                updateStatus.Text = "正在检查…";
                return;
            }
            if (UpdateService.Error != null)
            {
                updateStatus.SetResourceReference(TextBlock.ForegroundProperty, "SubBrush");
                updateStatus.Text = UpdateService.Error;
                string fallbackSetup = UpdateService.LatestSetupUrl;
                if (string.IsNullOrEmpty(fallbackSetup) && UpdateService.Items.Count > 0)
                    fallbackSetup = UpdateService.Items[0].SetupUrl;
                SetUpdateLink(string.IsNullOrEmpty(fallbackSetup) ? UpdateService.ReleasesPage : fallbackSetup, "立即下载安装");
                // 检查失败也显示内置的当前版本与历史更新内容
                RenderChangelog();
                return;
            }
            if (UpdateService.HasNew)
            {
                updateStatus.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
                updateStatus.Text = "发现新版本 " + UpdateService.LatestTag
                    + "（当前 v" + UpdateService.DisplayVersion() + "）";
                string setup = UpdateService.LatestSetupUrl;
                if (string.IsNullOrEmpty(setup) && UpdateService.Items.Count > 0)
                    setup = UpdateService.Items[0].SetupUrl;   // Items 已按版本降序，首项即最新
                SetUpdateLink(string.IsNullOrEmpty(setup)
                    ? (string.IsNullOrEmpty(UpdateService.LatestUrl) ? UpdateService.ReleasesPage : UpdateService.LatestUrl)
                    : setup, "立即下载安装");
            }
            else
            {
                updateStatus.SetResourceReference(TextBlock.ForegroundProperty, "SubBrush");
                updateStatus.Text = "当前已是最新版本（v" + UpdateService.DisplayVersion() + "）";
                updateLink.Visibility = Visibility.Collapsed;
            }
            RenderChangelog();
        }

        private void RenderChangelog()
        {
            // 检查失败时 UpdateService 会用内置日志兜底，这里理论上不会为空；
            // 再兜一层，保证关于页始终能看到当前版本与历史内容。
            if (UpdateService.Items.Count == 0)
                UpdateService.EnsureVisibleFallback();

            changelogNote.Text = UpdateService.HasRemote
                ? "来自更新服务器，含最新版本与历史记录"
                : "内置更新记录（当前网络不可用，显示本地版本历史）";

            // 同一 List 实例直接绑定，ItemsControl 会读取每个条目的计算属性
            changelogList.ItemsSource = null;
            changelogList.ItemsSource = UpdateService.Items;
            changelogPanel.Visibility = Visibility.Visible;
        }

        private void SetUpdateLink(string url, string text)
        {
            try { updateHyperlink.NavigateUri = new Uri(url); }
            catch { updateHyperlink.NavigateUri = new Uri(UpdateService.ReleasesPage); }
            updateLinkText.Text = text;
            updateLink.Visibility = Visibility.Visible;
        }

        private void CheckUpdate_Click(object sender, RoutedEventArgs e)
        {
            updateStatus.SetResourceReference(TextBlock.ForegroundProperty, "SubBrush");
            updateStatus.Text = "正在检查…";
            checkUpdateBtn.IsEnabled = false;
            UpdateService.Check(true, ShowUpdateResult);
        }

        /// <summary>供主界面状态栏版本号点击时调用，直接定位到关于页</summary>
        public void ShowAboutPage()
        {
            navAbout.IsChecked = true;
            Nav_Checked(null, null);
            ShowUpdateResult();
        }

        private void Link_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
                e.Handled = true;
            }
            catch
            {
                appliedText.Text = "无法打开链接：" + e.Uri.AbsoluteUri;
            }
        }

        // 更新链接：点击后弹出选择框，让用户选「浏览器下载」或「软件内下载并安装」
        private bool downloading;
        private void UpdateLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            e.Handled = true;
            if (downloading) return;
            string url = e.Uri == null ? null : e.Uri.AbsoluteUri;
            if (string.IsNullOrEmpty(url)) return;
            // 非 setup.exe 直链（如 Releases 页面）仍直接用浏览器打开
            if (url.IndexOf("setup.exe", StringComparison.OrdinalIgnoreCase) < 0)
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch { appliedText.Text = "无法打开链接：" + url; }
                return;
            }

            bool? choice = Msg.ShowChoice(
                "选择下载方式：\n\n「软件下载」由程序直接下载安装包并自动启动安装；\n「浏览器下载」用默认浏览器打开下载链接。",
                "下载安装", "软件下载", "浏览器下载");
            if (choice == null) return;   // 取消
            if (choice == true) DownloadAndInstall(url);
            else
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch { Msg.Show("无法打开链接，请手动复制地址下载：" + url, "OTP Lite"); }
            }
        }

        private async void DownloadAndInstall(string url)
        {
            downloading = true;
            updateHyperlink.IsEnabled = false;
            string oldText = updateLinkText.Text;
            try
            {
                updateStatus.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
                updateStatus.Text = "正在下载安装包…";
                updateLinkText.Text = "正在下载 0%";

                string tag = string.IsNullOrEmpty(UpdateService.LatestTag) ? "latest" : UpdateService.LatestTag;
                string temp = Path.Combine(Path.GetTempPath(), "OTP-Lite-" + tag + "-setup.exe");
                if (File.Exists(temp))
                {
                    try { File.Delete(temp); } catch { }
                }

                using (WebClient wc = new WebClient())
                {
                    try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
                    wc.Headers.Add("User-Agent", "OTP-Lite-WPF");
                    wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs args)
                    {
                        updateLinkText.Text = "正在下载 " + args.ProgressPercentage + "%";
                        updateStatus.Text = "正在下载安装包… " + (args.BytesReceived / 1024) + " / " + (args.TotalBytesToReceive / 1024) + " KB";
                    };
                    await wc.DownloadFileTaskAsync(new Uri(url), temp);
                }

                FileInfo fi = new FileInfo(temp);
                if (!fi.Exists || fi.Length < 500000)
                    throw new Exception("下载文件不完整，请检查网络后重试。");

                updateLinkText.Text = "下载完成，正在启动安装…";
                updateStatus.Text = "下载完成，正在启动安装程序…";
                // /CLOSEAPPLICATIONS 让安装程序先关闭正在运行的本程序，避免占用文件导致升级失败
                Process.Start(new ProcessStartInfo(temp, "/CLOSEAPPLICATIONS /RESTARTAPPLICATIONS")
                {
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                // 下载失败：回退到浏览器打开该直链（浏览器通常有更好的代理/网络配置）
                updateStatus.Text = "自动下载失败（" + ex.Message + "），已改为在浏览器下载。";
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch { Msg.Show("无法下载安装包，请手动打开 GitHub Releases 页面下载。", "OTP Lite"); }
                updateLinkText.Text = oldText;
            }
            finally
            {
                downloading = false;
                updateHyperlink.IsEnabled = true;
            }
        }

        private void OpenDataDir_Click(object sender, RoutedEventArgs e)
        {
            try { System.Diagnostics.Process.Start("explorer.exe", AppCfg.DataDir); }
            catch (Exception ex) { Msg.Show("打开失败：" + ex.Message, "OTP Lite"); }
        }

        private bool ConfirmWinMode()
        {
            return Msg.Show(
                "「Windows 账户（跟随系统登录）」只在这台电脑上自动解锁：解密密钥受当前 Windows 账户保护，换电脑或换系统账户就打不开。\r\n\r\n" +
                "这种模式加密的数据无法在飞牛端（NAS）或其他设备上解锁，不能和飞牛端共用同一份加密数据。\r\n\r\n" +
                "如果要和飞牛端同步，请选「否」，把解锁方式改成「主密码」，并在两端使用同一个主密码。\r\n\r\n确定仍要使用 Windows 账户模式吗？",
                "OTP Lite", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
        }

        private void ChangePwd_Click(object sender, RoutedEventArgs e)
        {
            if (!AppCfg.Encrypt) { Msg.Show("请先开启数据加密。", "OTP Lite"); return; }
            bool fromWin = AppCfg.Mode == "win" || selMode.SelectedIndex == 1;
            PasswordWindow f = new PasswordWindow(true, fromWin ? "设置主密码" : "修改主密码");
            if (f.ShowDialog() != true) return;
            try
            {
                string current = Vault.ReadJson();
                if (string.IsNullOrEmpty(current)) current = "[]";
                Vault.Password = f.Password;
                if (fromWin)
                {
                    // 从「Windows 账户」切到「主密码」：用新主密码重新加密数据
                    AppCfg.Mode = "pwd";
                    AppCfg.WinBlob = null;
                    selMode.SelectedIndex = 0;
                }
                Vault.WriteJson(current);
                AppCfg.Save();
                Msg.Show(fromWin
                    ? "已设置主密码并改用主密码解锁。飞牛端输入同一个主密码即可解锁这份数据。"
                    : "主密码已更新。飞牛端如已记住旧主密码，请锁定后用新主密码重新解锁。", "OTP Lite");
            }
            catch (Exception ex) { Msg.Show("修改失败：" + ex.Message, "OTP Lite"); }
        }

        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            // 外观即时变化已生效，这里落盘
            AppCfg.SyncMode = selSync.SelectedIndex == 1 ? "folder" : (selSync.SelectedIndex == 2 ? "webdav" : "none");
            AppCfg.SyncFolder = txtSyncFolder.Text.Trim();
            AppCfg.DavUrl = txtDavUrl.Text.Trim();
            AppCfg.DavUser = txtDavUser.Text.Trim();
            if (txtDavPass.Password.Length > 0)
            {
                try { AppCfg.DavPass = CryptoBox.Protect(txtDavPass.Password); } catch { }
            }
            AppCfg.SyncOnStart = chkAutoPull.IsChecked == true;
            AppCfg.MinToTray = chkTray.IsChecked == true;

            // 加密开关 / 解锁方式变化：
            // 只要密码或解锁方式变了，就必须用新密码把现有数据重新加密一遍，
            // 否则数据还是旧密钥加密的，下次启动会要求一个用户不知道的密码。
            bool wantEncrypt = chkEncrypt.IsChecked == true;
            string oldMode = AppCfg.Mode;
            bool oldEncrypt = AppCfg.Encrypt;
            string newMode = selMode.SelectedIndex == 1 ? "win" : "pwd";
            string newPassword = null;
            string newWinBlob = AppCfg.WinBlob;
            bool reencrypt = false;

            if (wantEncrypt)
            {
                if (!oldEncrypt)
                {
                    // 明文 → 加密
                    if (newMode == "win")
                    {
                        if (!ConfirmWinMode()) return;
                        newWinBlob = CryptoBox.Protect(CryptoBox.RandomPassword());
                        newPassword = CryptoBox.Unprotect(newWinBlob);
                    }
                    else
                    {
                        PasswordWindow pw = new PasswordWindow(true, "设置主密码");
                        if (pw.ShowDialog() != true) return;
                        newPassword = pw.Password;
                        newWinBlob = null;
                    }
                    reencrypt = true;
                }
                else if (newMode != oldMode)
                {
                    if (newMode == "pwd")
                    {
                        // Windows 账户 → 主密码：请用户设置一个飞牛端也能用的主密码
                        PasswordWindow pw = new PasswordWindow(true, "设置主密码");
                        if (pw.ShowDialog() != true) return;
                        newPassword = pw.Password;
                        newWinBlob = null;
                    }
                    else
                    {
                        if (!ConfirmWinMode()) return;
                        newWinBlob = CryptoBox.Protect(CryptoBox.RandomPassword());
                        newPassword = CryptoBox.Unprotect(newWinBlob);
                    }
                    reencrypt = true;
                }
                else if (newMode == "win" && string.IsNullOrEmpty(AppCfg.WinBlob))
                {
                    newWinBlob = CryptoBox.Protect(CryptoBox.RandomPassword());
                    newPassword = CryptoBox.Unprotect(newWinBlob);
                    reencrypt = true;
                }
            }

            if (reencrypt || wantEncrypt != oldEncrypt)
            {
                try
                {
                    // 先用旧密码解出明文，再按新的加密方式 / 新密码写回
                    string current = Vault.ReadJson();
                    if (string.IsNullOrEmpty(current)) current = "[]";
                    AppCfg.Encrypt = wantEncrypt;
                    AppCfg.Mode = newMode;
                    AppCfg.WinBlob = newWinBlob;
                    Vault.Password = wantEncrypt ? newPassword : null;
                    Vault.WriteJson(current);
                }
                catch (Exception ex) { Msg.Show("切换加密失败：" + ex.Message, "OTP Lite"); return; }
            }
            else
            {
                AppCfg.Mode = newMode;
            }

            AppCfg.Save();

            // 缩放持久化
            Theme.ScaleOverride = IndexToScale(cbScale.SelectedIndex);

            Theme.Save();
            string msg = "设置已保存";
            if (AppCfg.SyncMode != "none")
            {
                try { SyncEngine.Push(); msg += " · 已同步 " + DateTime.Now.ToString("HH:mm:ss"); }
                catch (Exception ex) { msg += " · 同步失败：" + ex.Message; }
            }
            appliedText.Text = msg;
            Msg.Show("设置已保存。若字体 / 缩放未完全生效，请重启程序。", "OTP Lite", MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }

        private void TitleBar_Close(object sender, EventArgs e)
        {
            try { DialogResult = false; } catch { }
            Close();
        }

        private void ExportBackup_Click(object sender, RoutedEventArgs e)
        {
            DataPort.ExportJson();
            appliedText.Text = "备份已导出";
        }

        private void ExportSecrets_Click(object sender, RoutedEventArgs e)
        {
            DataPort.ExportSecrets();
            appliedText.Text = "密钥文本已导出";
        }

        private void Import_Click(object sender, RoutedEventArgs e)
        {
            int added = DataPort.Import();
            if (added <= 0) return;
            appliedText.Text = "已导入 " + added + " 个账号";
            MainWindow mw = Owner as MainWindow;
            if (mw != null) mw.ReloadAccounts();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void PickSyncFolder_Click(object sender, RoutedEventArgs e)
        {
            WinForms.FolderBrowserDialog d = new WinForms.FolderBrowserDialog();
            d.Description = "选择网盘的同步文件夹";
            if (d.ShowDialog() != WinForms.DialogResult.OK) return;
            txtSyncFolder.Text = d.SelectedPath;
        }

        private void TestDav_Click(object sender, RoutedEventArgs e)
        {
            testText.Text = "测试中…";
            try
            {
                WebDavClient c = new WebDavClient();
                c.BaseUrl = txtDavUrl.Text.Trim();
                c.User = txtDavUser.Text.Trim();
                c.Pass = txtDavPass.Password;
                if (string.IsNullOrEmpty(c.Pass) && !string.IsNullOrEmpty(AppCfg.DavPass))
                {
                    try { c.Pass = CryptoBox.Unprotect(AppCfg.DavPass); } catch { }
                }
                c.Test();
                testText.Text = "连接正常";
            }
            catch (Exception ex) { testText.Text = "连接失败：" + ex.Message; }
        }

        private void SyncUpload_Click(object sender, RoutedEventArgs e)
        {
            try { Msg.Show(SyncEngine.Push(), "OTP Lite"); }
            catch (Exception ex) { Msg.Show("同步失败：" + ex.Message, "OTP Lite"); }
        }

        private void SyncDownload_Click(object sender, RoutedEventArgs e)
        {
            try { Msg.Show(SyncEngine.Pull() + "\n\n请重启程序后生效。", "OTP Lite"); }
            catch (Exception ex) { Msg.Show("同步失败：" + ex.Message, "OTP Lite"); }
        }
    }
}
