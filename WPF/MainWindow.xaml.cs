using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using System.Web.Script.Serialization;
using WinForms = System.Windows.Forms;

namespace OtpTool
{
    public partial class MainWindow : Window
    {
        private ObservableCollection<Account> accounts = new ObservableCollection<Account>();
        private List<OtpCard> cards = new List<OtpCard>();
        private DispatcherTimer clock;
        private WinForms.NotifyIcon tray;
        private bool quitting;
        private bool masked;
        private DispatcherTimer statusTimer;
        private DispatcherTimer searchTimer;
        private string baseStatus = "";

        public MainWindow()
        {
            InitializeComponent();
            SourceInitialized += MainWindow_SourceInitialized;
            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;

            ApplyTheme();
            SetupWindowChrome();
            SetVersion();
            SetupClock();
            SetupTray();
            LoadAccounts();
            Rebuild();
        }

        #region 窗口与原生动画
        private void SetupWindowChrome()
        {
            // 自绘标题栏；46px 的 caption 区域交给系统，拖拽 / 双击最大化 / Win11 贴靠全部原生
            Ui.UseCustomCaption(this, 46, true);
        }

        private void MainWindow_SourceInitialized(object sender, EventArgs e)
        {
            // Win11 圆角 + 强制开启系统过渡动画（原生最大化/最小化动画流畅的关键）
            try { Ui.Round(HandleSource()); } catch { }
            // 亚克力材质（默认材质时这里只做普通底色/圆角处理）
            try { Ui.ApplyMaterial(this); } catch { }
        }

        private IntPtr HandleSource()
        {
            return new System.Windows.Interop.WindowInteropHelper(this).Handle;
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            SearchBox.Focus();
        }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (quitting) return;
            if (AppCfg.MinToTray)
            {
                e.Cancel = true;
                HideToTray();
            }
            else
            {
                QuitApp();
            }
        }

        private void TitleMin_Click(object sender, RoutedEventArgs e) { WindowState = WindowState.Minimized; }
        private void TitleMax_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
        private void TitleClose_Click(object sender, RoutedEventArgs e) { Close(); }
        #endregion

        #region 主题
        private void ApplyTheme()
        {
            FontFamily = Theme.AppFont;
            try
            {
                ImageSource icon = AppIcon.Source;
                if (icon != null && appIconImg != null) appIconImg.Source = icon;
            }
            catch { }
            if (maxBtn != null)
                maxBtn.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        }
        #endregion

        #region 时钟
        private void SetupClock()
        {
            // 100ms 足够让倒计时环看起来连续；Background 优先级让输入/点击先响应
            clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
            clock.Tick += delegate
            {
                if (!IsVisible || WindowState == WindowState.Minimized) return;
                DateTime now = DateTime.UtcNow;
                for (int i = 0; i < cards.Count; i++) cards[i].Update(now);
            };
            clock.Start();
            IsVisibleChanged += delegate { SyncClock(); };
        }

        // 窗口隐藏 / 最小化时停表，避免后台空转耗 CPU
        private void SyncClock()
        {
            if (clock == null) return;
            bool run = IsVisible && WindowState != WindowState.Minimized;
            if (run && !clock.IsEnabled) clock.Start();
            else if (!run && clock.IsEnabled) clock.Stop();
        }

        // 账号较多时进一步降频，照顾低配机器
        private void RefreshClockInterval()
        {
            if (clock == null) return;
            double ms = cards.Count > 40 ? 200 : 100;
            if (Math.Abs(clock.Interval.TotalMilliseconds - ms) > 1)
                clock.Interval = TimeSpan.FromMilliseconds(ms);
        }
        #endregion

        #region 托盘
        private void SetupTray()
        {
            tray = new WinForms.NotifyIcon();
            // 从当前 exe 提取图标，避免相对路径依赖；不要用 using 释放，NotifyIcon 会一直持有它
            try
            {
                tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(
                    System.Reflection.Assembly.GetExecutingAssembly().Location);
            }
            catch { }
            if (tray.Icon == null)
            {
                try { tray.Icon = System.Drawing.SystemIcons.Application; } catch { }
            }
            tray.Text = "OTP Lite";
            tray.Visible = true;
            tray.MouseDoubleClick += delegate { RestoreFromTray(); };
            tray.ContextMenuStrip = new WinForms.ContextMenuStrip();
            tray.ContextMenuStrip.Items.Add("打开", null, delegate { RestoreFromTray(); });
            tray.ContextMenuStrip.Items.Add("设置", null, delegate
            {
                RestoreFromTray();
                SettingsBtn_Click(null, null);
            });
            tray.ContextMenuStrip.Items.Add(new WinForms.ToolStripSeparator());
            tray.ContextMenuStrip.Items.Add("退出", null, delegate { QuitApp(); });
        }

        private void HideToTray()
        {
            Hide();
            if (!trayTipShown)
            {
                tray.ShowBalloonTip(1500, "OTP Lite", "程序已最小化到托盘，双击图标恢复", WinForms.ToolTipIcon.Info);
                trayTipShown = true;
            }
        }
        private bool trayTipShown;

        private void RestoreFromTray()
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
        }

        public void QuitApp()
        {
            quitting = true;
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            Application.Current.Shutdown();
        }
        #endregion

        #region 数据
        private void LoadAccounts()
        {
            accounts.Clear();
            try
            {
                string json = Vault.ReadJson();
                if (string.IsNullOrEmpty(json)) return;
                JavaScriptSerializer js = new JavaScriptSerializer();
                List<Account> list = js.Deserialize<List<Account>>(json);
                if (list != null) foreach (Account a in list) accounts.Add(a);
            }
            catch (Exception ex)
            {
                Msg.Show("读取账号失败：" + ex.Message, "OTP Lite", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SaveAccounts()
        {
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                Vault.WriteJson(js.Serialize(accounts));
            }
            catch (Exception ex)
            {
                Msg.Show("保存失败：" + ex.Message, "OTP Lite", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private OtpCard CreateCard(Account a)
        {
            OtpCard c = new OtpCard();
            c.Set(a);
            c.SetMasked(masked);
            c.EditRequested += delegate(object s, Account acc) { EditAccount(acc); };
            c.DeleteRequested += delegate(object s, Account acc) { DeleteAccount(acc); };
            c.QrRequested += delegate(object s, Account acc) { ShowQr(acc); };
            return c;
        }

        private void Rebuild()
        {
            string q = SearchBox.Text == null ? "" : SearchBox.Text.Trim().ToLowerInvariant();
            var shownList = new List<Account>();
            foreach (Account a in accounts)
            {
                if (q.Length > 0)
                {
                    string hay = ((a.Name ?? "") + " " + (a.Note ?? "")).ToLowerInvariant();
                    if (hay.IndexOf(q) < 0) continue;
                }
                shownList.Add(a);
            }

            // 复用已有卡片：只更新账号真的变了的，头像不再重复解码，控件也不反复重建
            int common = Math.Min(cards.Count, shownList.Count);
            for (int i = 0; i < common; i++)
            {
                OtpCard c = cards[i];
                if (!ReferenceEquals(c.Acc, shownList[i]))
                {
                    c.Set(shownList[i]);
                    c.SetMasked(masked);
                }
            }
            for (int i = cards.Count - 1; i >= common; i--)
            {
                CardList.Children.Remove(cards[i]);
                cards.RemoveAt(i);
            }
            for (int i = common; i < shownList.Count; i++)
            {
                OtpCard c = CreateCard(shownList[i]);
                CardList.Children.Add(c);
                cards.Add(c);
            }

            EmptyHint.Visibility = shownList.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            SetBaseStatus(accounts.Count + " 个账号 · 本地离线生成");
            RefreshClockInterval();
        }

        private void SetVersion()
        {
            try
            {
                Version v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
                if (verText != null && v != null)
                {
                    verText.Content = "v" + v.Major + "." + v.Minor + "." + v.Build;
                    if (v.Revision > 0) verText.Content += "." + v.Revision;
                }
            }
            catch { }
        }

        /// <summary>状态栏常驻文案（账号数量等），临时消息淡出后回到它</summary>
        private void SetBaseStatus(string text)
        {
            baseStatus = text ?? "";
            if (statusTimer == null || !statusTimer.IsEnabled)
                if (StatusText != null) StatusText.Text = baseStatus;
        }

        /// <summary>状态栏临时消息：显示 2.5 秒后自动清掉，不留痕</summary>
        public void SetStatus(string text)
        {
            if (StatusText != null) StatusText.Text = text;
            if (statusTimer == null)
            {
                statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
                statusTimer.Tick += delegate
                {
                    statusTimer.Stop();
                    if (StatusText != null) StatusText.Text = baseStatus;
                };
            }
            statusTimer.Stop();
            statusTimer.Start();
        }

        /// <summary>设置页里导入/恢复完备份后，让主界面重新读一遍数据</summary>
        public void ReloadAccounts()
        {
            LoadAccounts();
            Rebuild();
            SetStatus("已重新载入 · " + accounts.Count + " 个账号");
        }
        #endregion

        #region 搜索与工具条
        // 输入防抖：连续打字只重建一次列表，避免每敲一个字符都刷新全部卡片
        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (searchTimer == null)
            {
                searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                searchTimer.Tick += delegate { searchTimer.Stop(); Rebuild(); };
            }
            searchTimer.Stop();
            searchTimer.Start();
        }

        private void MaskBtn_Click(object sender, RoutedEventArgs e)
        {
            masked = !masked;
            MaskBtn.Content = masked ? "显示验证码" : "隐藏验证码";
            MaskBtn.ToolTip = masked ? "点击后重新显示所有验证码数字" : "点击后把所有账号的验证码数字遮成圆点";
            foreach (OtpCard c in cards) c.SetMasked(masked);
        }

        private void AddBtn_Click(object sender, RoutedEventArgs e) { AddAccount(); }

        /// <summary>供托盘菜单与启动测试参数调用</summary>
        public void OpenSettings() { SettingsBtn_Click(null, null); }

        private void SettingsBtn_Click(object sender, RoutedEventArgs e)
        {
            OpenSettingsWindow(false);
        }

        /// <summary>状态栏版本号点击：打开设置并定位到「关于」页</summary>
        private void VerText_Click(object sender, RoutedEventArgs e)
        {
            OpenSettingsWindow(true);
        }

        private void OpenSettingsWindow(bool about)
        {
            SettingsWindow w = new SettingsWindow();
            w.Owner = this;
            if (about) w.ShowAboutPage();
            if (w.ShowDialog() == true)
            {
                ApplyTheme();
                Rebuild();
            }
        }
        #endregion

        #region 账户增删改
        private void AddAccount()
        {
            AccountWindow w = new AccountWindow(null);
            w.Owner = this;
            if (w.ShowDialog() == true)
            {
                accounts.Add(w.Result);
                SaveAccounts();
                Rebuild();
                SetStatus("已添加 " + w.Result.Name);
            }
        }

        private void EditAccount(Account a)
        {
            AccountWindow w = new AccountWindow(a);
            w.Owner = this;
            if (w.ShowDialog() == true)
            {
                int i = accounts.IndexOf(a);
                if (i >= 0) accounts[i] = w.Result;
                SaveAccounts();
                Rebuild();
            }
        }

        private void DeleteAccount(Account a)
        {
            if (Msg.Show("确定删除「" + a.Name + "」？此操作不可撤销。", "OTP Lite",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            accounts.Remove(a);
            SaveAccounts();
            Rebuild();
        }

        private void ShowQr(Account a)
        {
            QrWindow w = new QrWindow(a);
            w.Owner = this;
            w.ShowDialog();
        }
        #endregion

        private void Window_StateChanged(object sender, EventArgs e)
        {
            if (maxBtn != null)
                maxBtn.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
            SyncClock();
        }
    }

}
