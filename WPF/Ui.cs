// OTP Lite WPF - 界面基础设施：应用图标、Win11 窗口圆角 / 原生动画、无边框标题栏
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using DColor = System.Drawing.Color;

namespace OtpTool
{
    /// <summary>程序图标（标题栏 / 关于页统一取 app.ico 里最大的一帧）</summary>
    public static class AppIcon
    {
        private static ImageSource cached;

        public static ImageSource Source
        {
            get
            {
                if (cached == null) cached = Load();
                return cached;
            }
        }

        private static ImageSource Load()
        {
            // 1) 编译进资源里的 app.ico，挑像素最大的一帧，缩放不会糊
            try
            {
                Uri uri = new Uri("pack://application:,,,/app.ico");
                Stream s = Application.GetResourceStream(uri).Stream;
                if (s != null)
                {
                    using (s)
                    {
                        IconBitmapDecoder dec = new IconBitmapDecoder(s,
                            BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                        BitmapFrame best = null;
                        foreach (BitmapFrame f in dec.Frames)
                            if (best == null || f.PixelWidth > best.PixelWidth) best = f;
                        if (best != null) return best;
                    }
                }
            }
            catch { }

            // 2) 退一步：直接从 exe 的资源里取
            try
            {
                using (System.Drawing.Icon ic = System.Drawing.Icon.ExtractAssociatedIcon(
                    Assembly.GetExecutingAssembly().Location))
                {
                    if (ic != null)
                        return Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                }
            }
            catch { }
            return null;
        }
    }

    /// <summary>窗口外观：Win11 圆角 + 系统过渡动画 + 自绘标题栏</summary>
    public static class Ui
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int X, int Y, int cx, int cy, uint uFlags);

        private const int GWL_STYLE = -16;
        private const long WS_CAPTION = 0x00C00000L;
        private const long WS_SYSMENU = 0x00080000L;
        private const long WS_THICKFRAME = 0x00040000L;
        private const long WS_MINIMIZEBOX = 0x00020000L;
        private const long WS_MAXIMIZEBOX = 0x00010000L;

        private static long GetStyle(IntPtr hwnd)
        {
            return IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, GWL_STYLE).ToInt64() : GetWindowLong32(hwnd, GWL_STYLE);
        }

        private static void SetStyle(IntPtr hwnd, long style)
        {
            if (IntPtr.Size == 8) SetWindowLongPtr64(hwnd, GWL_STYLE, new IntPtr(style));
            else SetWindowLong32(hwnd, GWL_STYLE, (int)style);
        }

        /// <summary>
        /// 给 WindowStyle=None 的窗口补回 WS_CAPTION，让 DWM 重新播放原生窗口动画（打开/关闭淡入淡出、最小化/还原/最大化）。
        /// 关键：不能带 WS_SYSMENU —— 带上之后系统会在玻璃区域自己画最小化/最大化/关闭三个按钮，跟自绘的重复。
        /// 必须在窗口创建之后调用（SourceInitialized / Loaded）。
        /// </summary>
        public static void EnableDwmAnimation(Window w, bool resizable)
        {
            if (w == null) return;
            try
            {
                IntPtr hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                long style = GetStyle(hwnd);
                style &= ~WS_SYSMENU;
                style |= WS_CAPTION;
                if (resizable) style |= WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX;
                else style &= ~(WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX);
                if (GetStyle(hwnd) != style)
                {
                    SetStyle(hwnd, style);
                    // SWP_NOSIZE|SWP_NOMOVE|SWP_NOZORDER|SWP_NOACTIVATE|SWP_FRAMECHANGED
                    SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020);
                }
            }
            catch { }
        }

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public int GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        private static int? osBuild;
        /// <summary>系统版本号（Win11 22H2 = 22621，以上才有原生 Acrylic 系统背景）</summary>
        public static int OsBuild
        {
            get
            {
                if (osBuild == null)
                {
                    int b = 0;
                    try
                    {
                        using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                            "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion"))
                        {
                            object v = k == null ? null : k.GetValue("CurrentBuildNumber");
                            if (v != null) int.TryParse(Convert.ToString(v), out b);
                        }
                    }
                    catch { }
                    osBuild = b;
                }
                return osBuild.Value;
            }
        }

        private static bool SystemBackdropSupported { get { return OsBuild >= 22621; } }

        private static bool? transparencyOn;

        /// <summary>系统「透明效果」开关。关掉时系统不给模糊，半透明会变成漏底的脏界面，必须回退不透明</summary>
        public static bool TransparencyEnabled
        {
            get
            {
                if (transparencyOn == null)
                {
                    bool on = true;
                    try
                    {
                        using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                            "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize"))
                        {
                            object v = k == null ? null : k.GetValue("EnableTransparency");
                            if (v != null) on = Convert.ToInt32(v) != 0;
                        }
                    }
                    catch { }
                    transparencyOn = on;
                }
                return transparencyOn.Value;
            }
        }

        /// <summary>按当前 Theme.Acrylic 给窗口套材质：亚克力 = 背景模糊透出后面内容；默认 = 不透明纯色</summary>
        public static void ApplyMaterial(Window w)
        {
            if (w == null) return;
            IntPtr hwnd = new WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero) return;

            bool acrylic = Theme.EffectiveAcrylic;
            bool system = SystemBackdropSupported;

            // 1) 自绘标题栏的玻璃框
            //    亚克力要把 DWM 玻璃铺满客户区（-1），否则只有标题栏一条是模糊的。
            //    前提是窗口本身没有系统标题栏（XAML 里的 WindowStyle="None"）：
            //    WS_CAPTION 窗口一旦铺满玻璃，DWM 会自己再画一遍最小化/最大化/关闭，
            //    跟自绘的那组重复。
            try
            {
                WindowChrome chrome = WindowChrome.GetWindowChrome(w);
                if (chrome != null)
                {
                    if (chrome.IsFrozen) chrome = (WindowChrome)chrome.Clone();
                    double target = acrylic ? -1 : 0;
                    if (Math.Abs(chrome.GlassFrameThickness.Top - target) > 0.01)
                    {
                        chrome.GlassFrameThickness = new Thickness(target);
                        WindowChrome.SetWindowChrome(w, chrome);
                    }
                }
            }
            catch { }

            // 2) 窗口底色：亚克力时要全透明，让 DWM 画在下面
            try
            {
                if (acrylic) w.Background = Brushes.Transparent;
                else w.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "BgBrush");
            }
            catch { }

            // 3) 背景材质
            if (system)
            {
                ApplySystemBackdrop(hwnd, acrylic);
            }
            else
            {
                if (acrylic) ApplyLegacyAcrylic(hwnd, Theme.Dark);
                else ClearLegacyAcrylic(hwnd);
            }

            // 4) 圆角 / 深色框 / 过渡动画
            try { Round(hwnd); } catch { }
        }

        private static void ApplySystemBackdrop(IntPtr hwnd, bool acrylic)
        {
            try
            {
                // DWMWA_SYSTEMBACKDROP_TYPE = 38；3 = DWMSBT_TRANSIENTWINDOW（亚克力），0 = 无
                int type = acrylic ? 3 : 0;
                DwmSetWindowAttribute(hwnd, 38, ref type, 4);
                int dark = Theme.Dark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
            }
            catch { }
        }

        private static void ApplyLegacyAcrylic(IntPtr hwnd, bool dark)
        {
            // Win10 1803+ 的亚克力：ACCENT_ENABLE_ACRYLICBLURBEHIND
            try
            {
                DColor c = dark ? DColor.FromArgb(20, 26, 38) : DColor.FromArgb(244, 247, 252);
                int alpha = dark ? 0xC0 : 0xB8;
                int abgr = (alpha << 24) | (c.B << 16) | (c.G << 8) | c.R;
                AccentPolicy p = new AccentPolicy { AccentState = 4, AccentFlags = 2, GradientColor = abgr, AnimationId = 0 };
                SetAccentPolicy(hwnd, p);
            }
            catch { }
        }

        private static void ClearLegacyAcrylic(IntPtr hwnd)
        {
            try
            {
                AccentPolicy p = new AccentPolicy { AccentState = 0, AccentFlags = 0, GradientColor = 0, AnimationId = 0 };
                SetAccentPolicy(hwnd, p);
            }
            catch { }
        }

        private static void SetAccentPolicy(IntPtr hwnd, AccentPolicy p)
        {
            int size = Marshal.SizeOf(typeof(AccentPolicy));
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(p, ptr, false);
                WindowCompositionAttributeData d = new WindowCompositionAttributeData { Attribute = 19, Data = ptr, SizeOfData = size };
                SetWindowCompositionAttribute(hwnd, ref d);
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }

        /// <summary>主题 / 材质切换后，把已打开的所有窗口刷新一遍</summary>
        public static void RefreshMaterials()
        {
            if (Application.Current == null) return;
            foreach (Window w in Application.Current.Windows)
            {
                try { ApplyMaterial(w); } catch { }
            }
        }

        public static void Round(IntPtr hwnd)
        {
            try
            {
                int corner = 2;                       // DWMWA_WINDOW_CORNER_PREFERENCE = ROUND
                DwmSetWindowAttribute(hwnd, 33, ref corner, 4);
                int tr = 0;                           // DWMWA_TRANSITIONS_FORCEDISABLED = false
                DwmSetWindowAttribute(hwnd, 3, ref tr, 4);
                int dark = Theme.Dark ? 1 : 0;         // DWMWA_USE_IMMERSIVE_DARK_MODE
                DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
            }
            catch { }
        }

        /// <summary>把窗口变成无边框自绘标题栏：captionHeight 区域内走系统拖拽 / 双击最大化</summary>
        public static void UseCustomCaption(Window w, double captionHeight, bool resizable)
        {
            WindowChrome chrome = new WindowChrome
            {
                CaptionHeight = captionHeight,
                ResizeBorderThickness = resizable ? new Thickness(6) : new Thickness(0),
                CornerRadius = new CornerRadius(0),
                GlassFrameThickness = new Thickness(0),
                UseAeroCaptionButtons = false
            };
            WindowChrome.SetWindowChrome(w, chrome);

            // 补回 WS_CAPTION 让 DWM 播放原生窗口动画（打开/关闭/最小化/最大化）
            if (new WindowInteropHelper(w).Handle != IntPtr.Zero)
            {
                EnableDwmAnimation(w, resizable);
            }
            else
            {
                w.SourceInitialized += delegate { EnableDwmAnimation(w, resizable); };
            }
        }

        public static void RefreshDarkFrame(Window w)
        {
            try { Round(new WindowInteropHelper(w).Handle); } catch { }
        }

        /// <summary>标题栏上的图标，取不到就显示一个主题色圆角方块</summary>
        public static FrameworkElement IconOrBlock(double size)
        {
            ImageSource src = AppIcon.Source;
            if (src != null)
            {
                Image img = new Image
                {
                    Source = src,
                    Width = size,
                    Height = size,
                    Stretch = Stretch.Uniform
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                return img;
            }
            return new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(size * 0.28),
                Background = Theme.WBrush(Theme.Accent)
            };
        }
    }
}
