# OTP Lite

一个运行在 Windows 桌面与飞牛 fnOS NAS 上的本地 TOTP（RFC 6238）动态口令工具。Windows 端使用 WPF 编写，单 exe、无第三方依赖、不联网，密钥只存在本机。

## 界面预览

### Windows 桌面端

![Windows 桌面端：账号分组、组内置顶与浅色主题](界面预览.png)

Windows 深色模式见 [`store-screenshots/windows/windows-02-dark.png`](store-screenshots/windows/windows-02-dark.png)。

### 飞牛 fnOS 端

| 桌面窗口 | 手机 | 平板 |
| --- | --- | --- |
| ![飞牛桌面窗口：账号分组与组内置顶](store-screenshots/desktop/desktop-01-groups.png) | ![飞牛手机：账号分组与组内置顶](store-screenshots/phone/phone-01-groups.png) | ![飞牛平板：账号分组与组内置顶](store-screenshots/tablet/tablet-01-groups.png) |

更多飞牛端截图（分组收起、深色模式、Windows 端下载入口）见 [`store-screenshots/README.md`](store-screenshots/README.md)。截图中的账号均为虚构演示数据。

## 下载

- 最新发布：[GitHub Releases](https://github.com/Hxv1999/OTP-Lite/releases/latest)
- Windows 安装版：`OTP-Lite-0.1.2-11-setup.exe`（安装向导、开始菜单快捷方式、卸载程序）
- Windows 便携版：`OTP-Lite-0.1.2-11-portable.zip`（解压后直接运行 `OTP Lite.exe`）
- 飞牛 fnOS 原生版：`hx-otp-lite_0.1.2-11.fpk`（包名 `hx-otp-lite`，已由飞牛开发者证书签名）

## 飞牛 fnOS 原生版

仓库 [`FnOS/`](FnOS/) 目录提供飞牛 fnOS 原生应用（`.fpk`，非 Docker，零第三方依赖）：通过飞牛统一网关鉴权、不开放独立端口；每个飞牛账号的账号、验证码、设置与自选目录完全隔离；数据文件与 Windows 端同名同格式（含 `OTPENC01` 加密），可放进飞牛同步目录与电脑端双向同步。最新飞牛版为 **`0.1.2-11`**（fnOS 规范 `x.y.z-N`），包名 `hx-otp-lite`，产物 `FnOS/hx-otp-lite_0.1.2-11.fpk`，已由飞牛开发者证书签名。详见 [FnOS/README.md](FnOS/README.md)。

## 特点

- **本地生成，不联网**：没有账号、没有云同步服务器、没有遥测，断网可用。
- **点卡片即复制**：点一下账号卡片，验证码直接进剪贴板。
- **二维码图片导入**：截图、拍照、下载的二维码图片直接丢进来就能识别，不需要摄像头。内置自研解码器（灰度 + Otsu 多阈值二值化 → run-length 定位 → 采样 → 格式信息 BCH 校验 → Reed-Solomon 伴随式全零校验 → 解析 numeric/alnum/byte/ECI），宁可拒绝导入也不导入错误密钥。
- **2FAS 备份导入**：设置 → 数据与备份 → 导入备份可直接选择 2FAS 导出的 `.2fas` 文件（明文或开启密码保护的均可），自动映射名称、密钥、算法、位数、周期，发行方与账号合并写入备注；加密备份会弹窗要求输入导出时设置的备份密码，解密只在本地完成。
- **导出**：单个账号或全部账号，可导出 JSON、`otpauth://` 链接、二维码 PNG（内置二维码编码器支持 QR 版本 1–40，长备注 / 长密钥也能正常生成）。
- **深浅双主题 + 跟随系统**：浅色 / 深色 / 跟随系统三态，系统切换时程序实时跟着变。
- **平滑倒计时**：倒计时环按 30fps 连续转，最后 5 秒变警示色。
- **Win11 界面**：自绘标题栏、圆角控件、原生窗口动画、自绘提示弹窗；字体与强调色跟随系统。
- **4K / 高 DPI 自适应**：Per-Monitor V2 感知，界面随显示器缩放自动调整，也可在设置里手动指定 100%–200%。
- **自定义头像**：每个账号可用文字（≤4 字）或本地图片作为头像。
- **账号分组与置顶**：编辑账号时填写或点选已有分组，主界面按「分组 → 未分组」显示，点分组标题可展开 / 收起（收起状态自动记住）；常用账号点卡片上的图钉即在**原分组内**置顶，排到该组最前面（不单独另起分组，取消置顶后回到组内原顺序）；搜索同时匹配分组名。分组与置顶写入账号文件，飞牛端（0.1.2-11 起）共用同一格式、双向同步保留。
- **窗口尺寸记忆**：关闭时记住主窗口大小与最大化状态，下次打开保持上次尺寸（超出当前屏幕时自动收回屏幕内）。
- **设置中心**：左侧导航（外观 / 数据与备份 / 同步 / 关于），主题、缩放、数据位置、加密、同步集中在一处。
- **数据加密**：可选 AES-256-CBC + HMAC-SHA256（PBKDF2-SHA1 12 万次派生），主密码解锁或绑定 Windows 账户（DPAPI）。
- **同步（可选）**：任意网盘的本地同步文件夹，或 WebDAV（坚果云 / Nextcloud），手动上传下载，可设置启动时自动拉取。
- **检查更新**：启动时后台静默检查，关于页可手动检查并查看当前版本与历史更新日志；离线时显示内置日志。
- **零依赖**：只用 .NET Framework 自带的库和系统字体，不需要 NuGet。

## 编译

需要 .NET Framework 4.8 开发工具包（`dotnet build`）。源码在 [`WPF/`](WPF/) 目录：

```bat
cd WPF
dotnet build "OTP Lite.csproj" -c Release
```

也可以双击 `WPF\重新编译.bat`。产物为 `WPF\bin\Release\net48\OTP Lite.exe`（单 exe，无第三方 DLL 依赖）。

程序集版本：FileVersion `0.1.2.11`（四段数字），对外显示版本 `0.1.2-11`（与飞牛端版本号格式 `x.y.z-N` 统一；安装包 / 便携包文件名均为 `OTP-Lite-0.1.2-11-*`）。

## 数据存放

| 文件 | 内容 |
| --- | --- |
| `%APPDATA%\OtpTool\accounts.json` | 未加密时的账号列表（名称、Base32 密钥、算法、位数、周期、备注、头像、分组 `Group`、置顶 `Pinned`） |
| `%APPDATA%\OtpTool\accounts.dat` | 开启加密后的账号密文 |
| `%APPDATA%\OtpTool\settings.json` | 数据目录、加密开关、解锁方式、同步配置 |
| `%APPDATA%\OtpTool\ui.json` | 主题（`mode`：light / dark / auto）、界面缩放（`scale`，0 = 跟随显示器）、已收起分组（`collapsedGroups`）、窗口尺寸（`winW` / `winH` / `winMax`） |

数据目录可以在「设置 → 数据与备份」里改到任意位置（比如同步盘里的目录），换位置时会连同账号文件一起迁移。

> **注意**：未开启加密时 `accounts.json` 里是**明文密钥**。任何能读到这个文件的人都能生成你的验证码。请不要把它提交到仓库、不要随手发到聊天工具里。

## 加密与「Windows 账户」保护

- **主密码**：AES-256-CBC 加密正文 + HMAC-SHA256 校验，密钥由 PBKDF2-SHA1（12 万次迭代、16 字节随机盐）派生。密码错或文件被改过会直接拒绝解密。
- **Windows 账户**：由 DPAPI（CurrentUser）保管一把随机主密钥，只有当前 Windows 登录用户能解开。
- 要与飞牛端共用同一份加密数据时，解锁方式必须选「主密码」并在两端输入同一个主密码（至少 4 位）；「Windows 账户」模式的数据只能在本机解密，飞牛端无法打开。
- 主密码忘了无法找回，务必自己留一份导出备份。

## 同步

- **本地文件夹**：把数据文件放进 OneDrive / 坚果云 / 百度网盘 的任意同步目录，交给网盘客户端同步。
- **WebDAV**：填写服务器地址、账号、应用密码，可「测试连接」，再「立即上传 / 从网盘下载」。
- 下载前会先校验能否解开，通过后才覆盖本机，并留一份 `.bak`。
- 没有自动合并，多台机器请约定好「以哪台为准」。

## 已知限制

- 只支持 TOTP（时间型），不支持 HOTP（计数器型）。
- 只支持 SHA-1 / SHA-256 / SHA-512 + 6/8 位 + 自定义周期。
- 同步以「整个文件」为单位，不做逐条冲突合并。
- 关窗默认最小化到托盘，可在「设置 → 外观」里关掉（关掉后点关闭直接退出）。
- 检查更新需要仓库 Release 可公开访问；否则在 `ui.json` 里配置 `updateUrl` 指向自己的版本 JSON。

## 许可证

MIT，见 [LICENSE](LICENSE)。
