using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace OtpTool
{
    /// <summary>应用内统一提示窗：替代系统 MessageBox，与主界面同一套圆角 / 标题栏 / 主题 / 亚克力材质</summary>
    public partial class MsgWindow : Window
    {
        public MessageBoxResult Result { get; private set; }

        /// <summary>是否由右上角关闭 / Esc 取消（区别于点了左按钮）。</summary>
        internal bool Dismissed { get; private set; }

        private readonly MessageBoxButton buttons;

        public MsgWindow(string text, string caption, MessageBoxButton buttons, MessageBoxImage icon)
        {
            InitializeComponent();
            this.buttons = buttons;
            FontFamily = Theme.AppFont;

            string title = string.IsNullOrEmpty(caption) ? "OTP Lite" : caption;
            Title = title;
            titleBar.Title = title;
            msgText.Text = text ?? "";

            // 图标
            string glyph = null;
            string brushKey = "AccentTextBrush";
            switch (icon)
            {
                case MessageBoxImage.Error:
                    glyph = "\uE783"; brushKey = "DangerBrush"; break;
                case MessageBoxImage.Warning:
                    glyph = "\uE7BA"; brushKey = "WarnBrush"; break;
                case MessageBoxImage.Question:
                    glyph = "\uE897"; brushKey = "AccentTextBrush"; break;
                case MessageBoxImage.Information:
                    glyph = "\uE946"; brushKey = "AccentTextBrush"; break;
            }
            if (glyph != null)
            {
                iconText.Text = glyph;
                iconText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, brushKey);
                iconText.Visibility = Visibility.Visible;
            }
            else
            {
                // 无图标时让正文占满整行
                Grid.SetColumn(msgText, 0);
                Grid.SetColumnSpan(msgText, 2);
            }

            // 按钮
            if (buttons == MessageBoxButton.OK)
            {
                noBtn.Visibility = Visibility.Collapsed;
                okBtn.Content = "确定";
            }
            else if (buttons == MessageBoxButton.YesNo || buttons == MessageBoxButton.YesNoCancel)
            {
                noBtn.Content = "否";
                okBtn.Content = "是";
            }
            else
            {
                noBtn.Content = "取消";
                okBtn.Content = "确定";
            }

            Loaded += delegate
            {
                try { okBtn.Focus(); } catch { }
            };
            PreviewKeyDown += MsgWindow_PreviewKeyDown;
        }

        /// <summary>把两个按钮改成自定义文案（用于二选一场景）。okText 为右按钮（强调色），noText 为左按钮。</summary>
        public void SetChoiceText(string okText, string noText)
        {
            if (!string.IsNullOrEmpty(okText)) { okBtn.Content = okText; okBtn.Width = 148; }
            if (!string.IsNullOrEmpty(noText)) { noBtn.Content = noText; noBtn.Width = 118; }
            noBtn.Visibility = Visibility.Visible;
        }

        private void MsgWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Dismissed = true;
                CancelResult();
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Ok_Click(null, null);
            }
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (buttons == MessageBoxButton.YesNo || buttons == MessageBoxButton.YesNoCancel) Result = MessageBoxResult.Yes;
            else Result = MessageBoxResult.OK;
            try { DialogResult = true; } catch { Close(); }
        }

        private void No_Click(object sender, RoutedEventArgs e)
        {
            CancelResult();
        }

        private void CloseRequested(object sender, EventArgs e)
        {
            Dismissed = true;
            CancelResult();
        }

        private void CancelResult()
        {
            if (buttons == MessageBoxButton.YesNo || buttons == MessageBoxButton.YesNoCancel) Result = MessageBoxResult.No;
            else if (buttons == MessageBoxButton.OKCancel) Result = MessageBoxResult.Cancel;
            else Result = MessageBoxResult.OK;
            try { if (IsVisible && DialogResult == null) DialogResult = false; else Close(); } catch { Close(); }
        }
    }

    /// <summary>MessageBox.Show 的替身：签名保持一致，内部走 MsgWindow（主题 / 圆角 / 亚克力一致）</summary>
    public static class Msg
    {
        public static MessageBoxResult Show(string text)
        {
            return Show(text, "OTP Lite", MessageBoxButton.OK, MessageBoxImage.None);
        }

        public static MessageBoxResult Show(string text, string caption)
        {
            return Show(text, caption, MessageBoxButton.OK, MessageBoxImage.None);
        }

        public static MessageBoxResult Show(string text, string caption, MessageBoxButton buttons)
        {
            return Show(text, caption, buttons, MessageBoxImage.None);
        }

        public static MessageBoxResult Show(string text, string caption, MessageBoxButton buttons, MessageBoxImage icon)
        {
            try
            {
                MsgWindow w = new MsgWindow(text, caption, buttons, icon);
                Window owner = FindOwner();
                if (owner != null)
                {
                    w.Owner = owner;
                    w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                }
                else
                {
                    w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                }
                w.ShowDialog();
                return w.Result;
            }
            catch
            {
                // 极端情况下（如启动最早期的异常）退回系统对话框，保证仍能把话说完
                return MessageBox.Show(text, caption, buttons, icon);
            }
        }

        /// <summary>二选一对话框：返回 true=右按钮(okText)，false=左按钮(secondText)，null=关闭/取消。</summary>
        public static bool? ShowChoice(string text, string caption, string okText, string secondText)
        {
            try
            {
                MsgWindow w = new MsgWindow(text, caption, MessageBoxButton.YesNo, MessageBoxImage.Question);
                w.SetChoiceText(okText, secondText);
                Window owner = FindOwner();
                if (owner != null)
                {
                    w.Owner = owner;
                    w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                }
                else
                {
                    w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                }
                w.ShowDialog();
                if (w.Dismissed) return null;   // 关闭 / Esc = 取消，不触发任何下载
                if (w.Result == MessageBoxResult.Yes) return true;
                if (w.Result == MessageBoxResult.No) return false;
                return null;
            }
            catch
            {
                return null;
            }
        }

        private static Window FindOwner()
        {
            if (Application.Current == null) return null;
            foreach (Window w in Application.Current.Windows)
            {
                if (w.IsActive && w.IsVisible) return w;
            }
            foreach (Window w in Application.Current.Windows)
            {
                if (w.IsVisible) return w;
            }
            return null;
        }
    }
}
