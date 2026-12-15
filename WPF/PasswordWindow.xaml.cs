using System;
using System.Windows;

namespace OtpTool
{
    public partial class PasswordWindow : Window
    {
        private readonly bool setMode;
        public string Password { get; private set; }

        public PasswordWindow(bool setNew, string title)
        {
            InitializeComponent();
            setMode = setNew;
            Title = title;
            titleBar.Title = title;
            FontFamily = Theme.AppFont;
            label1.Text = setNew ? "设置一个主密码（至少 6 位）" : "输入主密码";
            rowConfirm.Visibility = setNew ? Visibility.Visible : Visibility.Collapsed;
            okBtn.Content = setNew ? "设置" : "解锁";
            Height = setNew ? 294 : 224;
        }

        private void OK_Click(object sender, RoutedEventArgs e)
        {
            string p = box1.Password;
            if (p.Length < 6) { errText.Text = "密码至少 6 位"; return; }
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
