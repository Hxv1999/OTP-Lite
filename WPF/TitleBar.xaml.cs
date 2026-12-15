// OTP Lite WPF - 对话框共用标题栏（应用图标 + 标题 + 关闭钮，整条可拖拽）
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OtpTool
{
    public partial class TitleBar : UserControl
    {
        public static readonly DependencyProperty TitleProperty =
            DependencyProperty.Register("Title", typeof(string), typeof(TitleBar),
                new PropertyMetadata("", OnTitleChanged));

        public string Title
        {
            get { return (string)GetValue(TitleProperty); }
            set { SetValue(TitleProperty, value); }
        }

        private static void OnTitleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            TitleBar tb = d as TitleBar;
            if (tb != null && tb.titleText != null) tb.titleText.Text = Convert.ToString(e.NewValue);
        }

        /// <summary>点右上角关闭钮时触发，由宿主窗口决定怎么关</summary>
        public event EventHandler CloseRequested;

        public TitleBar()
        {
            InitializeComponent();
            Loaded += OnLoaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            titleText.Text = Title;

            ImageSource src = AppIcon.Source;
            if (src != null)
            {
                iconImage.Source = src;
                iconImage.Visibility = Visibility.Visible;
                iconImage.Margin = new Thickness(0, 0, 10, 0);
            }
            else
            {
                // 取不到图标时用主题色小方块兜底，至少不会空一块
                Border bd = new Border
                {
                    Width = 18,
                    Height = 18,
                    CornerRadius = new CornerRadius(5),
                    Background = Theme.WBrush(Theme.Accent),
                    Margin = new Thickness(0, 0, 10, 0)
                };
                ((StackPanel)iconImage.Parent).Children.Insert(0, bd);
            }

            Window w = Window.GetWindow(this);
            if (w != null)
            {
                Ui.UseCustomCaption(w, 44, w.ResizeMode != ResizeMode.NoResize);
                try { Ui.Round(new System.Windows.Interop.WindowInteropHelper(w).Handle); } catch { }
                try { Ui.ApplyMaterial(w); } catch { }
                try { if (w.Icon == null && src != null) w.Icon = src; } catch { }
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            if (CloseRequested != null) CloseRequested(this, EventArgs.Empty);
            else
            {
                Window w = Window.GetWindow(this);
                if (w != null) w.Close();
            }
        }
    }
}
