using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Web.Script.Serialization;

namespace OtpTool
{
    public sealed class UpdateItem
    {
        public string Tag { get; set; }
        public string Name { get; set; }
        public string Body { get; set; }
        public string Url { get; set; }
        public string SetupUrl { get; set; }   // 安装包（setup.exe）直链，供程序内下载
        public string Date { get; set; }
        public Version Ver { get; set; }

        // 绑定用的计算属性：是否仓库最高版本（标「最新」）、日期短格式、有无更新说明
        public bool IsLatest
        {
            get
            {
                // 仅当确实发现比当前更新的版本时，才给列表第一条标「最新」；
                // 无新版本时不标，避免与「当前版本」重复。
                return UpdateService.HasNew && UpdateService.Items.Count > 0
                    && object.ReferenceEquals(this, UpdateService.Items[0]);
            }
        }
        public string DateShort
        {
            get
            {
                DateTime dt;
                if (!string.IsNullOrEmpty(Date) && DateTime.TryParse(Date, out dt))
                    return dt.ToString("yyyy-MM-dd");
                return "";
            }
        }
        public bool HasBody { get { return !string.IsNullOrEmpty(Body); } }
        public bool NoBody { get { return string.IsNullOrEmpty(Body); } }
        // 是否是当前正在运行的版本（用于关于页标「当前版本」）
        public bool IsCurrent { get; set; }
    }

    /// <summary>
    /// 更新检查服务。程序启动后后台静默检查一次，结果缓存供主界面状态栏与设置页关于页共用。
    /// 默认读取 GitHub Releases 列表（含新版本与历史版本），同时兼容自定义 updateUrl 返回单个版本对象。
    /// </summary>
    public static class UpdateService
    {
        public const string DefaultApi = "https://api.github.com/repos/Hxv1999/OTP-Lite/releases";
        public const string ReleasesPage = "https://github.com/Hxv1999/OTP-Lite/releases";

        // 缓存的检查结果
        public static bool Checked;      // 已完成一次检查（成功或失败）
        public static bool Checking;     // 正在检查
        public static bool HasNew;       // 有新版本
        public static string LatestTag;  // 最新版本 tag
        public static string LatestUrl;  // 最新版本下载地址（Releases 页面）
        public static string LatestSetupUrl;  // 最新版本 setup.exe 直链（程序内下载用）
        public static string Error;      // 失败原因，null = 成功
        public static bool HasRemote;    // 是否成功拿到了远端版本（决定是否显示「最新」标记）
        public static readonly List<UpdateItem> Items = new List<UpdateItem>();

        private static readonly object Sync = new object();

        /// <summary>
        /// 内置更新日志：远端不可用（离线 / 限流 / 仓库未公开）时的兜底数据，
        /// 保证关于页始终能看到当前版本与历史版本的更新内容。远端成功时会与远端的合并去重。
        /// </summary>
        private static List<UpdateItem> BuiltIn()
        {
            var list = new List<UpdateItem>();
            list.Add(new UpdateItem {
                Tag = "v0.1.2.6", Date = "2026-12-18", IsCurrent = true, Ver = new Version(0, 1, 2, 6),
                Url = ReleasesPage,
                SetupUrl = "https://github.com/Hxv1999/OTP-Lite/releases/download/v0.1.2.6/OTP-Lite-0.1.2.6-setup.exe",
                Body = "下载体验优化：发现新版本后点「立即下载安装」会在程序内直接下载安装包并启动安装，不再跳转到网页；下载失败时自动回退到浏览器下载。"
            });
            list.Add(new UpdateItem {
                Tag = "v0.1.2.5", Date = "2026-12-18", Ver = new Version(0, 1, 2, 5),
                Url = ReleasesPage,
                SetupUrl = "https://github.com/Hxv1999/OTP-Lite/releases/download/v0.1.2.5/OTP-Lite-0.1.2.5-setup.exe",
                Body = "修复倒计时圆环静止的问题：上一版改用虚线绘制后圆环不再走动，现已恢复正常，倒计时圈会随剩余时间平滑变化。"
            });
            list.Add(new UpdateItem {
                Tag = "v0.1.2.4", Date = "2026-12-16", Ver = new Version(0, 1, 2, 4),
                Url = ReleasesPage,
                SetupUrl = "https://github.com/Hxv1999/OTP-Lite/releases/download/v0.1.2.4/OTP-Lite-0.1.2.4-setup.exe",
                Body = "启动提速：解密密钥改为多核并行派生、并缓存解密结果避免重复解密，加密账号的启动时间从约 5 秒降到约 1.7 秒；数据格式不变，旧数据照常打开。"
            });
            list.Add(new UpdateItem {
                Tag = "v0.1.2.3", Date = "2026-12-16", Ver = new Version(0, 1, 2, 3),
                Url = ReleasesPage,
                SetupUrl = "https://github.com/Hxv1999/OTP-Lite/releases/download/v0.1.2.3/OTP-Lite-0.1.2.3-setup.exe",
                Body = "性能优化：倒计时刷新从 30fps 降到 10fps 并改用轻量虚线绘制，窗口隐藏 / 最小化时停表；搜索输入防抖、列表卡片复用、头像解码缓存，账号多或打字时明显更跟手。"
            });
            list.Add(new UpdateItem {
                Tag = "v0.1.2.2", Date = "2026-12-15", Ver = new Version(0, 1, 2, 2),
                Url = ReleasesPage,
                SetupUrl = "https://github.com/Hxv1999/OTP-Lite/releases/download/v0.1.2.2/OTP-Lite-0.1.2.2-setup.exe",
                Body = "安装程序优化：电脑上已安装 OTP Lite 时，重新安装 / 升级默认定位到上次的安装目录，不再回到默认路径。"
            });
            list.Add(new UpdateItem {
                Tag = "v0.1.2.1", Date = "2026-12-15", Ver = new Version(0, 1, 2, 1),
                Url = ReleasesPage,
                SetupUrl = "https://github.com/Hxv1999/OTP-Lite/releases/download/v0.1.2.1/OTP-Lite-0.1.2.1-setup.exe",
                Body = "更新日志改进：没有新版本、检查失败或离线时，也会显示当前版本与历史版本的更新内容；远端可用时与服务器版本合并去重，并标注数据来源。"
            });
            list.Add(new UpdateItem {
                Tag = "v0.1.2.0", Date = "2026-12-15", Ver = new Version(0, 1, 2, 0), Url = ReleasesPage,
                SetupUrl = "https://github.com/Hxv1999/OTP-Lite/releases/download/v0.1.2.0/OTP-Lite-0.1.2.0-setup.exe",
                Body = "初始版本，包含此前全部功能：\n" +
                       "· 关于页新增「检查更新」与更新日志，启动时后台自动检查最新版本；主界面右下角版本号可点击直达关于页；设置里的开关加入滑动动画。\n" +
                       "· 自绘提示 / 确认弹窗，与主界面同一套主题；恢复窗口原生开关动画；文字对比度按强调色自动切黑 / 白；新增自绘取色器与自定义色块回显。\n" +
                       "· 新增 Win11 亚克力材质皮肤（系统背景模糊取色，Win10 自动回退）；工具条按钮统一、隐藏说明更明确、搜索栏左移；关于页加入作者 / 主页 / 反馈链接。\n" +
                       "· 设置窗口按 Win11 重画：圆角导航、分段按钮、圆形主题色块、细滚动条；字体 / 缩放下拉即时生效。\n" +
                       "· WPF 重写版首发：本地 TOTP、二维码导入导出、密钥 / JSON 备份、数据加密、本地与 WebDAV 同步、明暗主题。"
            });
            return list;
        }

        /// <summary>按发布命名规则拼出 setup.exe 直链（离线 / 远端未提供 assets 时使用）。</summary>
        private static string BuildSetupUrl(string tag)
        {
            string t = string.IsNullOrEmpty(tag) ? "" : tag.Trim();
            if (t.Length == 0) return ReleasesPage;
            string ver = t.TrimStart('v', 'V');
            return "https://github.com/Hxv1999/OTP-Lite/releases/download/" + t
                + "/OTP-Lite-" + ver + "-setup.exe";
        }

        private static string NormTag(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return "";
            string s = tag.Trim().TrimStart('v', 'V');
            int dash = s.IndexOf('-');
            if (dash > 0) s = s.Substring(0, dash);
            return s;
        }

        /// <summary>把内置日志合并进显示列表：远端优先，内置补缺失版本；按版本降序；标记当前版本。</summary>
        private static void MergeBuiltIn(List<UpdateItem> parsed)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (UpdateItem it in parsed) seen.Add(NormTag(it.Tag));
            foreach (UpdateItem b in BuiltIn())
                if (seen.Add(NormTag(b.Tag))) parsed.Add(b);

            // 远端条目此时也补上 Ver（此前 Normalize 过的直接用），确保与内置条目一起正确排序
            parsed.Sort(delegate(UpdateItem a, UpdateItem b)
            {
                if (a.Ver == null && b.Ver == null) return 0;
                if (a.Ver == null) return 1;
                if (b.Ver == null) return -1;
                return b.Ver.CompareTo(a.Ver);
            });

            // 用完整版本号（含 Revision）精确标记「当前版本」，避免 ParseVersion 归一化后丢掉 Revision
            string curTag = NormTag("v" + CurrentVersion());
            foreach (UpdateItem it in parsed)
                if (string.Equals(NormTag(it.Tag), curTag, StringComparison.OrdinalIgnoreCase))
                    it.IsCurrent = true;
        }

        /// <summary>更新源：优先 ui.json 的 updateUrl，否则用默认 GitHub Releases 列表。</summary>
        public static string ApiUrl()
        {
            try
            {
                if (File.Exists(Theme.UiPath))
                {
                    Dictionary<string, object> d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(
                        File.ReadAllText(Theme.UiPath, Encoding.UTF8));
                    object v;
                    if (d != null && d.TryGetValue("updateUrl", out v) && v != null)
                    {
                        string s = Convert.ToString(v);
                        if (Uri.IsWellFormedUriString(s, UriKind.Absolute)) return s;
                    }
                }
            }
            catch { }
            return DefaultApi;
        }

        /// <summary>当前程序集版本（保留 Revision，供显示用）</summary>
        public static Version CurrentVersion()
        {
            return Assembly.GetExecutingAssembly().GetName().Version;
        }

        // 统一补齐到四段：避免 Version(0,1,2) 的 Revision=-1 与 Version(0,1,2,0) 的 Revision=0 比较异常；
        // 同时保留第四位，让 v0.1.2.1 与 v0.1.2.0 能正确区分并排序。
        private static Version Normalize(Version v)
        {
            if (v == null) return new Version(0, 0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
        }

        private static Version ParseVersion(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return null;
            string s = tag.Trim().TrimStart('v', 'V');
            int dash = s.IndexOf('-');
            if (dash > 0) s = s.Substring(0, dash);
            Version v;
            return Version.TryParse(s, out v) ? Normalize(v) : null;
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return null;
        }

        private static Task<string> HttpGet(string url)
        {
            return Task.Run(() =>
            {
                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }
                catch { }
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = "OTP-Lite-WPF/" + Assembly.GetExecutingAssembly().GetName().Version;
                req.Accept = "application/vnd.github+json, application/json";
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return sr.ReadToEnd();
            });
        }

        /// <summary>
        /// 后台检查。force=true 忽略缓存重新拉取。done 在 UI 线程回调，供界面刷新。
        /// 启动检查和手动检查共用，避免重复请求。
        /// </summary>
        public static async void Check(bool force, Action done)
        {
            lock (Sync)
            {
                if (Checking) { Notify(done); return; }
                if (Checked && !force) { Notify(done); return; }
                Checking = true;
            }

            try
            {
                string json = await HttpGet(ApiUrl()).ConfigureAwait(false);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 8 * 1024 * 1024;
                object root = ser.DeserializeObject(json);

                var raw = new List<Dictionary<string, object>>();
                object[] arr = root as object[];
                if (arr != null)
                {
                    foreach (object o in arr)
                    {
                        Dictionary<string, object> d = o as Dictionary<string, object>;
                        if (d != null) raw.Add(d);
                    }
                }
                else
                {
                    Dictionary<string, object> d = root as Dictionary<string, object>;
                    if (d != null) raw.Add(d);   // 兼容单个版本对象（旧版 updateUrl）
                }

                var parsed = new List<UpdateItem>();
                foreach (Dictionary<string, object> d in raw)
                {
                    string tag = Str(d, "tag_name");
                    if (string.IsNullOrEmpty(tag)) continue;
                    object dv;
                    if (d.TryGetValue("draft", out dv) && Convert.ToString(dv) == "True") continue;
                    string body = Str(d, "body") ?? "";
                    body = body.TrimEnd('\r', '\n', ' ', '\t');
                    string setupUrl = null;
                    object oAssets;
                    if (d.TryGetValue("assets", out oAssets))
                    {
                        object[] assetArr = oAssets as object[];
                        if (assetArr != null)
                        {
                            foreach (object ao in assetArr)
                            {
                                Dictionary<string, object> ad = ao as Dictionary<string, object>;
                                if (ad == null) continue;
                                string an = Str(ad, "name") ?? "";
                                if (an.EndsWith("setup.exe", StringComparison.OrdinalIgnoreCase))
                                {
                                    setupUrl = Str(ad, "browser_download_url");
                                    if (string.IsNullOrEmpty(setupUrl)) setupUrl = Str(ad, "url");
                                    break;
                                }
                            }
                        }
                    }
                    parsed.Add(new UpdateItem
                    {
                        Tag = tag,
                        Name = Str(d, "name"),
                        Body = body,
                        Url = Str(d, "html_url"),
                        SetupUrl = setupUrl,
                        Date = Str(d, "published_at"),
                        Ver = ParseVersion(tag)
                    });
                }

                // 按版本号降序；无法解析版本的排末尾
                parsed.Sort(delegate(UpdateItem a, UpdateItem b)
                {
                    if (a.Ver == null && b.Ver == null) return 0;
                    if (a.Ver == null) return 1;
                    if (b.Ver == null) return -1;
                    return b.Ver.CompareTo(a.Ver);
                });

                lock (Sync)
                {
                    // 「有新版本」只看远端最新，内置历史版本不参与比较
                    Version cur = Normalize(CurrentVersion());
                    HasNew = parsed.Count > 0 && parsed[0].Ver != null && parsed[0].Ver > cur;
                    LatestTag = parsed.Count > 0 ? parsed[0].Tag : null;
                    LatestUrl = parsed.Count > 0 ? parsed[0].Url : null;
                    LatestSetupUrl = parsed.Count > 0 ? parsed[0].SetupUrl : null;
                    if (!string.IsNullOrEmpty(LatestTag) && string.IsNullOrEmpty(LatestSetupUrl))
                        LatestSetupUrl = BuildSetupUrl(LatestTag);   // 远端没给 assets 时按命名规则兜底
                    HasRemote = parsed.Count > 0;

                    // 无论有没有新版本，更新日志都要有内容：远端版本 + 内置版本合并
                    MergeBuiltIn(parsed);
                    Items.Clear();
                    Items.AddRange(parsed);

                    Error = null;
                    Checked = true;
                }
            }
            catch (WebException ex)
            {
                lock (Sync) { Error = WebError(ex); Checked = true; EnsureVisibleFallback(); }
            }
            catch (Exception ex)
            {
                lock (Sync) { Error = "检查失败：" + ex.Message; Checked = true; EnsureVisibleFallback(); }
            }
            finally
            {
                lock (Sync) { Checking = false; }
                Notify(done);
            }
        }

        /// <summary>远端检查失败时的兜底：Items 为空则填入内置更新日志，保证关于页有内容可显示。</summary>
        public static void EnsureVisibleFallback()
        {
            lock (Sync)
            {
                HasRemote = false;
                if (Items.Count > 0) return;   // 之前成功拿到的日志保留，不覆盖
                Items.Clear();
                Items.AddRange(BuiltIn());
            }
        }

        private static void Notify(Action done)
        {
            if (done == null) return;
            try
            {
                if (Application.Current != null && Application.Current.Dispatcher != null)
                    Application.Current.Dispatcher.BeginInvoke(done);
                else
                    done();
            }
            catch { }
        }

        private static string WebError(WebException ex)
        {
            HttpWebResponse resp = ex.Response as HttpWebResponse;
            if (resp != null)
            {
                if (resp.StatusCode == HttpStatusCode.NotFound) return "仓库还没有发布版本，或仓库尚未公开。";
                if (resp.StatusCode == HttpStatusCode.Forbidden) return "GitHub 接口暂时限流，请稍后再试，也可以手动打开 Releases 页面。";
                return "检查失败（HTTP " + (int)resp.StatusCode + "）。";
            }
            if (ex.Status == WebExceptionStatus.Timeout) return "连接超时，请检查网络后重试。";
            return "无法连接更新服务器，请检查网络后重试。";
        }
    }
}
