using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace OtpTool
{
    /// <summary>
    /// 给 SwitchChk 开关加拇指滑动动画。
    /// 用附加属性而非 XAML EventTrigger：窗口构造函数里设置 IsChecked 时，
    /// ControlTemplate 的 NameScope 尚未建立，EventTrigger 的 Storyboard 找不到 TargetName 会抛异常。
    /// 这里等控件 Loaded（模板已应用）后才挂 Checked/Unchecked，构造期的赋值不触发动画。
    /// </summary>
    public static class SwitchAnimation
    {
        public static readonly DependencyProperty EnableProperty =
            DependencyProperty.RegisterAttached("Enable", typeof(bool), typeof(SwitchAnimation),
                new PropertyMetadata(false, OnEnableChanged));

        public static void SetEnable(DependencyObject obj, bool value) { obj.SetValue(EnableProperty, value); }
        public static bool GetEnable(DependencyObject obj) { return (bool)obj.GetValue(EnableProperty); }

        private static void OnEnableChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            CheckBox chk = d as CheckBox;
            if (chk == null) return;
            if ((bool)e.NewValue)
                chk.Loaded += Chk_Loaded;
            else
                chk.Loaded -= Chk_Loaded;
        }

        private static void Chk_Loaded(object sender, RoutedEventArgs e)
        {
            CheckBox chk = (CheckBox)sender;
            chk.Loaded -= Chk_Loaded;
            chk.Checked -= Chk_Changed;
            chk.Unchecked -= Chk_Changed;
            chk.Checked += Chk_Changed;
            chk.Unchecked += Chk_Changed;

            // 初始状态直接定位（不走动画）：选中 X=18，未选中 X=0
            chk.ApplyTemplate();
            Border thumb = FindNamedChild<Border>(chk, "thumb");
            if (thumb == null) return;
            TranslateTransform tt = GetUnfrozenTransform(thumb);
            if (tt != null) tt.X = chk.IsChecked == true ? 18.0 : 0.0;
        }

        private static void Chk_Changed(object sender, RoutedEventArgs e)
        {
            CheckBox chk = (CheckBox)sender;
            chk.ApplyTemplate();
            Border thumb = FindNamedChild<Border>(chk, "thumb");
            if (thumb == null) return;
            TranslateTransform tt = GetUnfrozenTransform(thumb);
            if (tt == null) return;

            double from = tt.X;                                  // 从当前实际位置起步，连续切换不跳
            double to = chk.IsChecked == true ? 18.0 : 0.0;
            tt.X = to;                                           // 先落到终点作为基础值
            DoubleAnimation anim = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(180));
            anim.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            anim.FillBehavior = FillBehavior.Stop;               // 结束后回落到基础值（终点），保持不跳
            tt.BeginAnimation(TranslateTransform.XProperty, anim);
        }

        /// <summary>取出 thumb 的 TranslateTransform，若为 WPF 冻结态则克隆一份可动画的替换上去。</summary>
        private static TranslateTransform GetUnfrozenTransform(Border thumb)
        {
            TranslateTransform tt = thumb.RenderTransform as TranslateTransform;
            if (tt == null) return null;
            if (tt.IsFrozen)
            {
                tt = new TranslateTransform(tt.X, tt.Y);
                thumb.RenderTransform = tt;
            }
            return tt;
        }

        private static T FindNamedChild<T>(DependencyObject parent, string name) where T : FrameworkElement
        {
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                T typed = child as T;
                if (typed != null && typed.Name == name) return typed;
                T nested = FindNamedChild<T>(child, name);
                if (nested != null) return nested;
            }
            return null;
        }
    }
}
