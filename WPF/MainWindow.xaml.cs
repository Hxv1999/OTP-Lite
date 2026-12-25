using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
        // 卡片复用池：同一个账号对象始终复用同一张卡片（收起分组/搜索时只是从界面上摘下来）
        private Dictionary<Account, OtpCard> cardPool = new Dictionary<Account, OtpCard>();
        private const string UngroupedName = "未分组";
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
            ApplySavedWindowSize();
            SourceInitialized += MainWindow_SourceInitialized;
            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
            SizeChanged += MainWindow_SizeChanged;

            ApplyTheme();
            SetupWindowChrome();
            SetVersion();
            SetupClock();
            SetupTray();
            LoadAccounts();
            Rebuild();
        }

        #region 窗口尺寸记忆
        private DispatcherTimer sizeSaveTimer;

        /// <summary>启动时套用上次关闭时的窗口尺寸（0 / 过小则保持 XAML 默认 540×620）</summary>
        private void ApplySavedWindowSize()
        {
            double w = Theme.WinW, h = Theme.WinH;
            if (w < MinWidth || h < MinHeight) { w = Width; h = Height; }
            // 超过当前屏幕工作区时收回到屏幕内（例如上次在更大的显示器上用过大尺寸）
            Rect wa = SystemParameters.WorkArea;
            if (wa.Width > 0 && w > wa.Width) w = Math.Max(MinWidth, Math.Floor(wa.Width * 0.92));
            if (wa.Height > 0 && h > wa.Height) h = Math.Max(MinHeight, Math.Floor(wa.Height * 0.92));
            Width = w;
            Height = h;
        }

        /// <summary>记住当前窗口尺寸与最大化状态（最大化 / 最小化时取还原后的尺寸写入 ui.json）</summary>
        private void SaveWindowSize()
        {
            try
            {
                Rect b = RestoreBounds;
                if (!b.IsEmpty && b.Width >= MinWidth && b.Height >= MinHeight)
                {
                    Theme.WinW = Math.Round(b.Width);
                    Theme.WinH = Math.Round(b.Height);
                }
                Theme.WinMax = WindowState == WindowState.Maximized;
                Theme.Save();
            }
            catch { }
        }

        // 拖动改尺寸时防抖保存，停手 500ms 后落盘一次，不会边拖边写
        private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (!IsLoaded) return;
            if (sizeSaveTimer == null)
            {
                sizeSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                sizeSaveTimer.Tick += delegate { sizeSaveTimer.Stop(); SaveWindowSize(); };
            }
            sizeSaveTimer.Stop();
            sizeSaveTimer.Start();
        }
        #endregion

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
            // 上次关闭时是最大化，这次也最大化打开（还原尺寸已在构造函数里套用）
            if (Theme.WinMax && WindowState == WindowState.Normal) WindowState = WindowState.Maximized;
            SearchBox.Focus();
        }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            SaveWindowSize();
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
            SaveWindowSize();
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
            c.PinRequested += delegate(object s, Account acc) { TogglePin(acc); };
            return c;
        }

        /// <summary>取账号对应的卡片：没有就新建，账号对象换了（编辑后）就刷新内容</summary>
        private OtpCard GetCard(Account a)
        {
            OtpCard c;
            if (!cardPool.TryGetValue(a, out c))
            {
                c = CreateCard(a);
                cardPool[a] = c;
            }
            else if (!ReferenceEquals(c.Acc, a))
            {
                c.Set(a);
            }
            c.SetMasked(masked);
            c.Update(DateTime.UtcNow);   // 收起期间没跟时钟，展开时先补一帧避免旧验证码闪一下
            return c;
        }

        private static string GroupKey(string groupName)
        {
            return "g:" + (groupName ?? "").Trim().ToLowerInvariant();
        }

        /// <summary>当前所有账号里出现过的具名分组（保留首次出现的写法，忽略大小写去重）</summary>
        private List<string> ExistingGroupNames()
        {
            List<string> list = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Account a in accounts)
            {
                string g = (a.Group ?? "").Trim();
                if (g.Length > 0 && seen.Add(g)) list.Add(g);
            }
            return list;
        }

        /// <summary>分组标题栏：折叠箭头 + 分组名 + 数量胶囊</summary>
        private Button BuildGroupHeader(string key, string title, int count, bool collapsed, bool searching)
        {
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            TextBlock chev = new TextBlock
            {
                Text = collapsed ? "\uE76C" : "\uE70D",      // ChevronRight / ChevronDown
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 7, 0)
            };
            chev.SetResourceReference(TextBlock.ForegroundProperty, "SubBrush");
            sp.Children.Add(chev);

            TextBlock name = new TextBlock
            {
                Text = title,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            name.SetResourceReference(TextBlock.ForegroundProperty, "SubBrush");
            sp.Children.Add(name);

            Border pill = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 1, 7, 2),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            pill.SetResourceReference(Border.BackgroundProperty, "NavSelBrush");
            TextBlock cnt = new TextBlock { Text = count.ToString(), FontSize = 10.5, FontWeight = FontWeights.SemiBold };
            cnt.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
            pill.Child = cnt;
            sp.Children.Add(pill);

            Button btn = new Button
            {
                Style = (Style)FindResource("GroupHeaderBtn"),
                Content = sp,
                ToolTip = searching ? "搜索时自动展开全部分组" : (collapsed ? "点击展开分组" : "点击收起分组")
            };
            // 搜索时强制展开，不响应折叠点击，避免改了收起状态却看不出效果
            if (!searching)
            {
                btn.Tag = key;
                btn.Click += GroupHeader_Click;
            }
            return btn;
        }

        private void GroupHeader_Click(object sender, RoutedEventArgs e)
        {
            Button b = sender as Button;
            string key = b == null ? null : b.Tag as string;
            if (string.IsNullOrEmpty(key)) return;
            if (animatingGroupKey == key) return;      // 同一组动画进行中忽略连点
            FinishGroupAnimation();                    // 其他组若还在动画，先立即收尾
            bool collapse = !Theme.CollapsedGroups.Contains(key);
            if (collapse) Theme.CollapsedGroups.Add(key);
            else Theme.CollapsedGroups.Remove(key);
            Theme.Save();
            UpdateGroupHeaderState(b, collapse);
            if (collapse) AnimateCollapseGroup(b, key);
            else AnimateExpandGroup(b, key);
        }

        // ==================== 分组展开 / 收起动画 ====================
        private const int GroupAnimMs = 200;
        private DispatcherTimer groupAnimTimer;
        private string animatingGroupKey;
        private bool animatingCollapse;
        private List<OtpCard> animatingCards = new List<OtpCard>();

        private void UpdateGroupHeaderState(Button header, bool collapsed)
        {
            StackPanel sp = header.Content as StackPanel;
            if (sp != null && sp.Children.Count > 0)
            {
                TextBlock chev = sp.Children[0] as TextBlock;
                if (chev != null) chev.Text = collapsed ? "\uE76C" : "\uE70D";
            }
            header.ToolTip = collapsed ? "点击展开分组" : "点击收起分组";
        }

        /// <summary>该分组 key 下应显示的账号（置顶在前，其余保持原顺序，与 Rebuild 的分桶/排序一致）</summary>
        private List<Account> AccountsInGroup(string key)
        {
            bool ungrouped = string.Equals(key, GroupKey(UngroupedName), StringComparison.OrdinalIgnoreCase);
            List<Account> res = new List<Account>();
            foreach (Account a in accounts)
            {
                string g = (a.Group ?? "").Trim();
                if (g.Length == 0) { if (ungrouped) res.Add(a); }
                else if (string.Equals(GroupKey(g), key, StringComparison.OrdinalIgnoreCase)) res.Add(a);
            }
            return res.OrderByDescending(x => x.Pinned).ToList();
        }

        private void StartGroupAnimTimer()
        {
            if (groupAnimTimer == null)
            {
                groupAnimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(GroupAnimMs + 25) };
                groupAnimTimer.Tick += delegate { FinishGroupAnimation(); };
            }
            groupAnimTimer.Stop();
            groupAnimTimer.Start();
        }

        /// <summary>结束当前分组动画：收起动画把卡片彻底摘掉，展开动画把临时动画值还原成正常布局</summary>
        private void FinishGroupAnimation()
        {
            if (groupAnimTimer != null) { groupAnimTimer.Stop(); groupAnimTimer = null; }
            if (string.IsNullOrEmpty(animatingGroupKey)) return;
            foreach (OtpCard c in animatingCards)
            {
                c.BeginAnimation(OpacityProperty, null);
                c.BeginAnimation(HeightProperty, null);
                c.BeginAnimation(MarginProperty, null);
                if (animatingCollapse)
                {
                    if (c.Parent == CardList) CardList.Children.Remove(c);
                    cards.Remove(c);
                }
            }
            animatingGroupKey = null;
            animatingCollapse = false;
            animatingCards.Clear();
        }

        private void AnimateCollapseGroup(Button header, string key)
        {
            int idx = CardList.Children.IndexOf(header);
            if (idx < 0) return;
            List<OtpCard> groupCards = new List<OtpCard>();
            for (int i = idx + 1; i < CardList.Children.Count; i++)
            {
                OtpCard card = CardList.Children[i] as OtpCard;
                if (card == null) break;   // 遇到下一个分组标题就停
                groupCards.Add(card);
            }
            if (groupCards.Count == 0) return;

            animatingGroupKey = key;
            animatingCollapse = true;
            animatingCards = groupCards;
            Duration dur = new Duration(TimeSpan.FromMilliseconds(GroupAnimMs));
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
            foreach (OtpCard c in groupCards)
            {
                double fromH = c.ActualHeight > 0 ? c.ActualHeight : (double.IsNaN(c.Height) ? 76 : c.Height);
                Thickness m = c.Margin;
                c.BeginAnimation(HeightProperty, new DoubleAnimation(fromH, 0, dur)
                {
                    EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd
                });
                c.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, dur)
                {
                    EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd
                });
                c.BeginAnimation(MarginProperty, new ThicknessAnimation(m, new Thickness(m.Left, m.Top, m.Right, 0), dur)
                {
                    EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd
                });
            }
            StartGroupAnimTimer();
        }

        private void AnimateExpandGroup(Button header, string key)
        {
            int idx = CardList.Children.IndexOf(header);
            if (idx < 0) return;
            List<Account> list = AccountsInGroup(key);
            if (list.Count == 0) return;

            animatingGroupKey = key;
            animatingCollapse = false;
            animatingCards = new List<OtpCard>();
            Duration dur = new Duration(TimeSpan.FromMilliseconds(GroupAnimMs));
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
            int insertAt = idx + 1;
            foreach (Account a in list)
            {
                OtpCard c = GetCard(a);
                if (c.Parent != null) continue;
                CardList.Children.Insert(insertAt++, c);
                cards.Add(c);
                animatingCards.Add(c);
                double toH = (double.IsNaN(c.Height) || c.Height <= 0) ? 76 : c.Height;
                Thickness m = c.Margin;
                c.BeginAnimation(HeightProperty, new DoubleAnimation(0, toH, dur)
                {
                    EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd
                });
                c.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur)
                {
                    EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd
                });
                c.BeginAnimation(MarginProperty, new ThicknessAnimation(new Thickness(m.Left, m.Top, m.Right, 0), m, dur)
                {
                    EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd
                });
            }
            if (animatingCards.Count > 0) StartGroupAnimTimer();
            else { animatingGroupKey = null; }
        }

        /// <summary>把一组账号的卡片挂到列表里（复用的卡片先确保不在别的父容器里）</summary>
        private void AddCards(IEnumerable<Account> list)
        {
            foreach (Account a in list)
            {
                OtpCard c = GetCard(a);
                if (c.Parent != null) continue;
                CardList.Children.Add(c);
                cards.Add(c);
            }
        }

        private void Rebuild()
        {
            FinishGroupAnimation();
            string q = SearchBox.Text == null ? "" : SearchBox.Text.Trim().ToLowerInvariant();
            bool searching = q.Length > 0;
            List<Account> shownList = new List<Account>();
            foreach (Account a in accounts)
            {
                if (searching)
                {
                    string hay = ((a.Name ?? "") + " " + (a.Note ?? "") + " " + (a.Group ?? "")).ToLowerInvariant();
                    if (hay.IndexOf(q) < 0) continue;
                }
                shownList.Add(a);
            }

            // 清理已删除 / 被替换账号留下的卡片
            List<Account> stale = null;
            foreach (Account k in cardPool.Keys)
                if (!accounts.Contains(k)) { if (stale == null) stale = new List<Account>(); stale.Add(k); }
            if (stale != null) foreach (Account k in stale) cardPool.Remove(k);

            // 分桶：具名分组（按首次出现顺序）+ 未分组；置顶不单独成组，只在各自分组内部排到最前
            bool anyNamed = false;
            foreach (Account a in accounts)
                if (((a.Group ?? "").Trim()).Length > 0) { anyNamed = true; break; }
            List<Account> ungrouped = new List<Account>();
            List<string> groupOrder = new List<string>();
            Dictionary<string, List<Account>> buckets = new Dictionary<string, List<Account>>(StringComparer.OrdinalIgnoreCase);
            foreach (Account a in shownList)
            {
                string g = (a.Group ?? "").Trim();
                if (g.Length == 0) { ungrouped.Add(a); continue; }
                List<Account> bucket;
                if (!buckets.TryGetValue(g, out bucket))
                {
                    bucket = new List<Account>();
                    buckets[g] = bucket;
                    groupOrder.Add(g);
                }
                bucket.Add(a);
            }
            // 组内排序：置顶的排最前，其余保持原有先后（OrderByDescending 是稳定排序，不会打乱未置顶账号的顺序）
            foreach (string g in groupOrder) buckets[g] = buckets[g].OrderByDescending(x => x.Pinned).ToList();
            ungrouped = ungrouped.OrderByDescending(x => x.Pinned).ToList();

            // 先整体摘下来再按新顺序挂回去（卡片实例复用，不重建、不重新解码头像）
            CardList.Children.Clear();
            cards.Clear();

            if (anyNamed)
            {
                foreach (string g in groupOrder)
                {
                    List<Account> list = buckets[g];
                    string key = GroupKey(g);
                    bool collapsed = !searching && Theme.CollapsedGroups.Contains(key);
                    CardList.Children.Add(BuildGroupHeader(key, g, list.Count, collapsed, searching));
                    if (!collapsed) AddCards(list);
                }
                if (ungrouped.Count > 0)
                {
                    string key = GroupKey(UngroupedName);
                    bool collapsed = !searching && Theme.CollapsedGroups.Contains(key);
                    CardList.Children.Add(BuildGroupHeader(key, UngroupedName, ungrouped.Count, collapsed, searching));
                    if (!collapsed) AddCards(ungrouped);
                }
            }
            else
            {
                AddCards(ungrouped);   // 没人用分组：平铺列表，置顶账号排最上面
            }

            // 空状态：没有账号 vs 搜索无结果
            bool empty = accounts.Count == 0 || shownList.Count == 0;
            EmptyHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            if (empty && emptyTitle != null)
            {
                emptyTitle.Text = accounts.Count == 0 ? "还没有账号" : "没有匹配的账号";
                emptySub.Text = accounts.Count == 0
                    ? "点右上角「+ 添加」新建，或在设置里导入备份"
                    : "换个关键词试试，或清空搜索框";
            }

            int pinnedCount = 0;
            HashSet<string> groupSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Account a in accounts)
            {
                if (a.Pinned) pinnedCount++;
                string g = (a.Group ?? "").Trim();
                if (g.Length > 0) groupSeen.Add(g);
            }
            string status = accounts.Count + " 个账号";
            if (groupSeen.Count > 0) status += " · " + groupSeen.Count + " 个分组";
            if (pinnedCount > 0) status += " · " + pinnedCount + " 个置顶";
            SetBaseStatus(status + " · 本地离线生成");
            RefreshClockInterval();
        }

        private void TogglePin(Account a)
        {
            if (a == null) return;
            a.Pinned = !a.Pinned;
            SaveAccounts();
            OtpCard c;
            if (cardPool.TryGetValue(a, out c)) c.Set(a);
            Rebuild();
            SetStatus(a.Pinned ? "已置顶：" + a.Name : "已取消置顶：" + a.Name);
        }

        private void SetVersion()
        {
            try
            {
                if (verText != null) verText.Content = "v" + UpdateService.DisplayVersion();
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
            AccountWindow w = new AccountWindow(null, ExistingGroupNames());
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
            AccountWindow w = new AccountWindow(a, ExistingGroupNames());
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
            if (IsLoaded) SaveWindowSize();
        }
    }

}
