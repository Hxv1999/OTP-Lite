// OTP Lite WPF - 主题系统
// 用 Application.Resources 里的画刷 + DynamicResource，做到换肤即时生效
using System;
using System.Collections.Generic;
using DColor = System.Drawing.Color;
using DFontFamily = System.Drawing.FontFamily;
using DFontStyle = System.Drawing.FontStyle;
using System.Drawing.Text;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Web.Script.Serialization;

namespace OtpTool
{
    public static class Theme
    {
        // ---- 对外状态（与原版 Skin 对齐）----
        public static bool Dark;
        public static string Mode = "light";       // light / dark / auto
        public static string AccentHex = "";       // "" = 自动；#RRGGBB
        public static string FontName = "";        // "" = 系统默认
        public static float ScaleOverride = 0f;    // 0 = 跟随系统
        public static float U = 1f;                // 手动缩放系数
        public static bool Acrylic;                // 窗口材质：true = Win11 亚克力模糊
        // 主界面里已收起的分组（键："g:" + 小写分组名），存到 ui.json
        public static List<string> CollapsedGroups = new List<string>();
        // 主窗口尺寸记忆（0 = 没有记录，用默认 540×620）；WinMax 记录关闭时是否最大化
        public static double WinW = 0;
        public static double WinH = 0;
        public static bool WinMax;

        /// <summary>实际生效的材质：选了亚克力、且系统「透明效果」没关。关掉透明时半透明会漏底，按默认不透明画</summary>
        public static bool EffectiveAcrylic { get { return Acrylic && Ui.TransparencyEnabled; } }

        // ---- 颜色 ----
        public static DColor Bg, CardBg, CardBgHover, Field, Border, BorderHover, Text, Sub, Faint;
        public static DColor Accent, Accent2, CodeColor, Warn, Danger, HeaderTop, HeaderBottom, Track;
        public static DColor NavSel, NavHover, BtnHover;
        // 强调色背景上的文字色（黑 / 白自适应），以及在浅色/深色表面上仍清晰可读的强调色文字
        public static DColor OnAccent, AccentText;

        public static string UiPath
        {
            get { return Path.Combine(AppCfg.Dir, "ui.json"); }
        }

        // 系统强调色（注册表 DWM AccentColor，ABGR）
        private static DColor SystemAccent()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\DWM"))
                {
                    object v = k == null ? null : k.GetValue("AccentColor");
                    if (v is int)
                    {
                        // 注意：DWM\AccentColor 是 ABGR（低字节是 R），不是 RGB
                        int n = (int)v;
                        int r = n & 0xFF, g = (n >> 8) & 0xFF, b = (n >> 16) & 0xFF;
                        return DColor.FromArgb(r, g, b);
                    }
                    object c = k == null ? null : k.GetValue("ColorizationColor");
                    if (c is int)
                    {
                        int n = (int)c;
                        return DColor.FromArgb((n >> 16) & 0xFF, (n >> 8) & 0xFF, n & 0xFF);
                    }
                }
            }
            catch { }
            return DColor.FromArgb(15, 123, 224);
        }

        /// <summary>当前系统强调色（供设置页「自动」色块预览）</summary>
        public static DColor SystemAccentColor
        {
            get { return SystemAccent(); }
        }

        public static bool SystemIsDark()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("SystemUsesLightTheme");
                    if (v is int) return ((int)v) == 0;
                }
            }
            catch { }
            return false;
        }

        public static bool ResolveDark()
        {
            return Mode == "auto" ? SystemIsDark() : Mode == "dark";
        }

        public static string HexOf(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return "";
            string s = hex.Trim();
            if (s == "auto") return "";
            if (s.StartsWith("#")) s = s.Substring(1);
            if (s.Length == 6) return "#" + s.ToUpperInvariant();
            return "";
        }

        private static DColor Tint(DColor c, int d)
        {
            return DColor.FromArgb(
                Math.Min(255, Math.Max(0, c.R + d)),
                Math.Min(255, Math.Max(0, c.G + d)),
                Math.Min(255, Math.Max(0, c.B + d)));
        }

        private static DColor FromHex(string hex, DColor def)
        {
            try
            {
                string s = hex.Trim().TrimStart('#');
                if (s.Length == 6)
                    return DColor.FromArgb(Convert.ToInt32(s.Substring(0, 2), 16),
                                          Convert.ToInt32(s.Substring(2, 2), 16),
                                          Convert.ToInt32(s.Substring(4, 2), 16));
            }
            catch { }
            return def;
        }

        /// <summary>相对亮度（sRGB 线性化，用于挑对比色）</summary>
        private static double Lum(DColor c)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            Func<double, double> f = v => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b);
        }

        private static double Contrast(DColor a, DColor b)
        {
            double la = Lum(a), lb = Lum(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        /// <summary>给定底色，返回对比度更高的墨黑或白色文字</summary>
        public static DColor InkOn(DColor bg)
        {
            DColor ink = DColor.FromArgb(15, 23, 42);
            return Contrast(ink, bg) >= Contrast(DColor.White, bg) ? ink : DColor.White;
        }

        /// <summary>把强调色文字调到在给定表面上至少 4.5:1 的对比度</summary>
        private static DColor Readable(DColor c, DColor surface)
        {
            if (Contrast(c, surface) >= 4.5) return c;
            DColor target = Lum(surface) > 0.5 ? DColor.FromArgb(0, 0, 0) : DColor.White;
            for (int i = 1; i <= 20; i++)
            {
                DColor t = Blend(c, target, i / 20.0);
                if (Contrast(t, surface) >= 4.5) return t;
            }
            return target;
        }

        // 计算全部颜色并刷新资源（供 App 启动与设置切换调用）
        public static void Apply(bool dark)
        {
            Dark = dark;
            DColor sys = SystemAccent();
            Accent = string.IsNullOrEmpty(AccentHex) ? sys : FromHex(AccentHex, sys);
            Accent2 = dark ? Tint(Accent, 30) : Tint(Accent, -24);

            if (dark)
            {
                Bg = DColor.FromArgb(8, 13, 21);
                CardBg = DColor.FromArgb(15, 24, 38);
                CardBgHover = DColor.FromArgb(19, 31, 49);
                Field = DColor.FromArgb(21, 33, 51);
                Border = DColor.FromArgb(30, 45, 68);
                BorderHover = DColor.FromArgb(59, 130, 246);
                Text = DColor.FromArgb(232, 238, 247);
                Sub = DColor.FromArgb(129, 148, 176);
                Faint = DColor.FromArgb(85, 104, 133);
                CodeColor = DColor.FromArgb(126, 178, 255);
                Warn = DColor.FromArgb(250, 176, 62);
                Danger = DColor.FromArgb(248, 113, 113);
                HeaderTop = DColor.FromArgb(17, 30, 50);
                HeaderBottom = DColor.FromArgb(8, 13, 21);
                Track = DColor.FromArgb(32, 52, 80);
                NavSel = DColor.FromArgb(26, 45, 76);
                NavHover = DColor.FromArgb(24, 38, 58);
                BtnHover = DColor.FromArgb(28, 46, 74);
            }
            else
            {
                Bg = DColor.FromArgb(244, 247, 252);
                CardBg = DColor.White;
                CardBgHover = DColor.FromArgb(250, 252, 255);
                Field = DColor.White;
                Border = DColor.FromArgb(223, 230, 241);
                BorderHover = DColor.FromArgb(37, 99, 235);
                Text = DColor.FromArgb(15, 23, 42);
                Sub = DColor.FromArgb(100, 116, 139);
                Faint = DColor.FromArgb(148, 163, 184);
                CodeColor = DColor.FromArgb(29, 78, 216);
                Warn = DColor.FromArgb(217, 119, 6);
                Danger = DColor.FromArgb(220, 38, 38);
                HeaderTop = DColor.White;
                HeaderBottom = DColor.FromArgb(244, 247, 252);
                Track = DColor.FromArgb(232, 238, 247);
                NavSel = DColor.FromArgb(222, 233, 252);
                NavHover = DColor.FromArgb(238, 243, 251);
                BtnHover = DColor.FromArgb(238, 243, 251);
            }

            // 强调色底色用自动对比文字；强调色文字按所在表面加深/提亮，避免浅黄等颜色在白底上没法看
            OnAccent = InkOn(Accent);
            AccentText = Readable(Accent, CardBg);

            PushResources();
            Ui.RefreshMaterials();
        }

        public static DColor Blend(DColor c, DColor bg, double t)
        {
            if (t < 0) t = 0; if (t > 1) t = 1;
            return DColor.FromArgb(
                (int)Math.Round(c.R * t + bg.R * (1 - t)),
                (int)Math.Round(c.G * t + bg.G * (1 - t)),
                (int)Math.Round(c.B * t + bg.B * (1 - t)));
        }

        public static SolidColorBrush WBrush(DColor c) { return new SolidColorBrush(ToWpf(c)); }

        public static DColor ToWpfColor(System.Windows.Media.Color c)
        {
            return DColor.FromArgb(c.A, c.R, c.G, c.B);
        }

        private static System.Windows.Media.Color ToWpf(DColor c)
        {
            return System.Windows.Media.Color.FromArgb(c.A, c.R, c.G, c.B);
        }

        private static void SetBrush(string key, DColor c)
        {
            Application.Current.Resources[key] = new SolidColorBrush(ToWpf(c));
        }

        private static DColor Alpha(DColor c, int a)
        {
            return DColor.FromArgb(a, c.R, c.G, c.B);
        }

        private static void PushResources()
        {
            if (Application.Current == null) return;

            // 亚克力材质下把窗口表面调成半透明，让 DWM 的模糊底色透上来；
            // 文字类颜色保持不透明，保证可读性。
            bool ac = EffectiveAcrylic;
            // 亚克力下的分层：底层留一点点彩色透出来（取色感），越靠近内容越实。
            // 底色用高一点的 alpha 压住背景，避免纯色区域过于鲜艳、灰字对比不足。
            SetBrush("BgBrush", ac ? Alpha(Bg, Dark ? 0x8C : 0x66) : Bg);
            SetBrush("CardBrush", ac ? Alpha(CardBg, Dark ? 0xD2 : 0xC4) : CardBg);
            SetBrush("CardHoverBrush", ac ? Alpha(CardBgHover, Dark ? 0xDD : 0xD2) : CardBgHover);
            SetBrush("FieldBrush", ac ? Alpha(Field, Dark ? 0xDC : 0xD8) : Field);
            SetBrush("BorderBrush", ac ? Alpha(Border, Dark ? 0xB0 : 0xB0) : Border);
            SetBrush("BorderHoverBrush", BorderHover);
            SetBrush("TextBrush", Text);
            SetBrush("SubBrush", Sub);
            SetBrush("FaintBrush", Faint);
            SetBrush("AccentBrush", Accent);
            SetBrush("Accent2Brush", Accent2);
            SetBrush("OnAccentBrush", OnAccent);
            SetBrush("AccentTextBrush", AccentText);
            SetBrush("CodeBrush", CodeColor);
            SetBrush("WarnBrush", Warn);
            SetBrush("DangerBrush", Danger);
            SetBrush("HeaderBrush", ac ? Alpha(HeaderTop, Dark ? 0x8C : 0x66) : HeaderTop);
            SetBrush("TrackBrush", ac ? Alpha(Track, Dark ? 0xAA : 0xAA) : Track);
            SetBrush("NavSelBrush", ac ? Alpha(NavSel, Dark ? 0xC8 : 0xC0) : NavSel);
            SetBrush("NavHoverBrush", ac ? Alpha(NavHover, Dark ? 0x98 : 0x8C) : NavHover);
            SetBrush("BtnHoverBrush", ac ? Alpha(BtnHover, Dark ? 0xA4 : 0x96) : BtnHover);
        }

        public static FontFamily AppFont
        {
            get
            {
                string fam = string.IsNullOrEmpty(FontName) ? "Microsoft YaHei UI" : FontName;
                return new FontFamily(fam);
            }
        }

        // 换字体：更新资源 + 所有已打开窗口
        public static void ApplyFont()
        {
            if (Application.Current == null) return;
            Application.Current.Resources["AppFont"] = AppFont;
            foreach (Window w in Application.Current.Windows)
            {
                try { w.FontFamily = AppFont; } catch { }
            }
        }

        public static string[] InstalledFonts()
        {
            List<string> all = new List<string>();
            try
            {
                using (InstalledFontCollection col = new InstalledFontCollection())
                    foreach (DFontFamily ff in col.Families)
                    {
                        try { if (ff.IsStyleAvailable(DFontStyle.Regular)) all.Add(ff.Name); }
                        catch { }
                    }
            }
            catch { }
            all.Sort(StringComparer.CurrentCulture);
            return all.ToArray();
        }

        public static void Load()
        {
            Mode = "light"; AccentHex = ""; FontName = ""; ScaleOverride = 0f; Acrylic = false;
            CollapsedGroups = new List<string>();
            WinW = 0; WinH = 0; WinMax = false;
            try
            {
                if (File.Exists(UiPath))
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> d = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(UiPath, Encoding.UTF8));
                    object v;
                    if (d != null)
                    {
                        if (d.TryGetValue("mode", out v) && v != null) Mode = Convert.ToString(v);
                        else if (d.TryGetValue("dark", out v) && v != null) Mode = Convert.ToBoolean(v) ? "dark" : "light";
                        if (d.TryGetValue("accent", out v) && v != null) AccentHex = Convert.ToString(v);
                        if (d.TryGetValue("font", out v) && v != null) FontName = Convert.ToString(v);
                        if (d.TryGetValue("scale", out v) && v != null)
                        {
                            double s = Convert.ToDouble(v);
                            if (s >= 0.8 && s <= 3.0) ScaleOverride = (float)s;
                        }
                        if (d.TryGetValue("acrylic", out v) && v != null) Acrylic = Convert.ToBoolean(v);
                        if (d.TryGetValue("winW", out v) && v != null) { try { WinW = Convert.ToDouble(v); } catch { WinW = 0; } }
                        if (d.TryGetValue("winH", out v) && v != null) { try { WinH = Convert.ToDouble(v); } catch { WinH = 0; } }
                        if (d.TryGetValue("winMax", out v) && v != null) { try { WinMax = Convert.ToBoolean(v); } catch { WinMax = false; } }
                        if (d.TryGetValue("collapsedGroups", out v) && v != null)
                        {
                            System.Collections.IEnumerable arr = v as System.Collections.IEnumerable;
                            if (arr != null && !(v is string))
                                foreach (object o in arr)
                                {
                                    string k = Convert.ToString(o);
                                    if (!string.IsNullOrEmpty(k) && !CollapsedGroups.Contains(k)) CollapsedGroups.Add(k);
                                }
                        }
                    }
                }
            }
            catch { }
            if (Mode != "dark" && Mode != "light" && Mode != "auto") Mode = "light";
            if (AccentHex == "auto") AccentHex = "";
            AccentHex = HexOf(AccentHex);
            U = ScaleOverride > 0 ? ScaleOverride : 1f;
            Apply(ResolveDark());
            ApplyFont();
        }

        public static void Save()
        {
            try
            {
                string dir = AppCfg.Dir;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["dark"] = Dark;
                d["mode"] = Mode;
                d["style"] = 0;
                d["scale"] = ScaleOverride;
                d["accent"] = HexOf(AccentHex);
                d["font"] = FontName == null ? "" : FontName;
                d["acrylic"] = Acrylic;
                d["collapsedGroups"] = new List<string>(CollapsedGroups);
                if (WinW > 0 && WinH > 0) { d["winW"] = WinW; d["winH"] = WinH; }
                d["winMax"] = WinMax;
                File.WriteAllText(UiPath, js.Serialize(d), new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
