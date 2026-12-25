using System;
using System.Windows;

namespace OtpTool
{
    public partial class PasswordWindow : Window
    {
        private readonly bool setMode;
        private readonly bool anyLength;
        public string Password { get; private set; }

        public PasswordWindow(bool setNew, string title) : this(setNew, title, null, false) { }

        /// <summary>自定义提示语的密码输入框。anyLength=true 时不校验长度（如 2FAS 备份密码可能为空或很短）。</summary>
        public PasswordWindow(bool setNew, string title, string hint, bool anyLength)
        {
            InitializeComponent();
            setMode = setNew;
            this.anyLength = anyLength;
            Title = title;
            titleBar.Title = title;
            FontFamily = Theme.AppFont;
            if (hint == null)
            {
                label1.Text = setNew ? "设置一个主密码（至少 4 位，与飞牛端可共用）" : "输入主密码";
                okBtn.Content = setNew ? "设置" : "解锁";
                Height = setNew ? 294 : 224;
            }
            else
            {
                label1.Text = hint;
                okBtn.Content = "确定";
                Height = setNew ? 300 : 248;
            }
            rowConfirm.Visibility = setNew ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OK_Click(object sender, RoutedEventArgs e)
        {
            string p = box1.Password;
            if (!anyLength && p.Length < 4) { errText.Text = "密码至少 4 位"; return; }
            if (setMode && p != box2.Password) { errText.Text = "两次输入不一致"; return; }
            Password = p;
            DialogResult = true;
            Close();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void TitleClose(object sender, EventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
