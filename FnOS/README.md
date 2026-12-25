# OTP Lite · 飞牛 fnOS 原生应用

OTP Lite 的飞牛 fnOS 原生版本（`.fpk`，**非 Docker**，零第三方依赖）。它在 NAS 上直接运行，通过飞牛统一网关复用 NAS 登录态；每个飞牛账号拥有完全隔离的账号、验证码与设置；数据文件格式与 Windows 桌面端逐字节兼容，借助**飞牛同步**即可在电脑与 NAS 间双向同步。

![主界面](docs/screenshots/cards.png)

![深色设置](docs/screenshots/settings-dark.png)

![锁定页](docs/screenshots/locked.png)

---

## 1. 功能一览（对齐 Windows 端）

| 功能 | 飞牛端 | 说明 |
| --- | --- | --- |
| TOTP 验证码 | ✅ | SHA-1 / SHA-256 / SHA-512，6 / 8 位，自定义周期（1–3600 秒），RFC 6238 标准 |
| 账号卡片与倒计时圆环 | ✅ | 每 100 ms 刷新验证码、圆环进度与剩余秒数，最后 5 秒高亮，到期自动换码 |
| 点击卡片复制验证码 | ✅ | 优先 Clipboard API，HTTP 环境下自动回退 `execCommand('copy')` |
| 隐藏 / 显示验证码 | ✅ | 工具栏一键切换；设置中可默认隐藏（新增账号也会先隐藏） |
| 搜索 | ✅ | 按名称、备注、分组名实时过滤；搜索时全部分组自动展开 |
| 账号分组（可展开 / 收起） | ✅ | 编辑账号时可填写分组或点选已有分组快捷按钮；列表按「分组（按首次出现顺序）→ 未分组」显示，点分组标题原地折叠 / 展开，卡片高度、透明度与间距带平滑过渡动画，收起状态按飞牛账号分别存在浏览器本地（`localStorage: otplite.collapsed.<账号>`），刷新后保持；没人用过分组时保持原平铺列表。分组字段 `Group` 与 Windows 端（0.1.2.11 起）共用同一份 `accounts.json` / `accounts.dat`，两端双向同步保留 |
| 账号置顶（组内置顶） | ✅ | 点卡片上的图钉置顶 / 取消置顶：置顶账号**留在原分组内**，排到该组最前面（不单独另起「置顶」分组；取消置顶后回到组内原顺序）；未使用分组时置顶账号排在平铺列表最上面；编辑弹窗里也有「置顶显示」开关；字段 `Pinned` 与 Windows 端同步 |
| 添加 / 编辑 / 删除账号 | ✅ | 名称、分组、置顶、Base32 密钥、算法、位数、周期、备注、头像；删除有二次确认 |
| 随机密钥 | ✅ | `crypto.getRandomValues` 生成 20 字节 Base32（160 bit） |
| 文字 / 图片头像 | ✅ | 1–2 个文字头像，或上传图片自动居中裁切为 96×96 PNG 存入账号 |
| `otpauth://` 链接解析 | ✅ | 自动识别发行方、算法、位数、周期 |
| 二维码图片识别 | ✅ | 本机 `jsQR` 识别 PNG/JPG/截图中的 `otpauth://` 二维码，不上传 |
| 二维码导出 | ✅ | 本机 `qrcode-generator` 绘制，可复制链接或下载 PNG |
| 备份导入导出 | ✅ | 导出 `.json` 明文备份 / `.dat` 加密备份 / 密钥文本；导入支持 2FAS 备份 `.2fas`（明文或密码保护）、`.json` / `.dat` / `.txt` / otpauth 文本 |
| 2FAS 备份导入 | ✅ | 直接选择 2FAS 导出的 `.2fas`（schemaVersion 4）：读取 `name` / `secret` / `otp.account` / `issuer` / `algorithm` / `digits` / `period`，发行方与账号合并写入备注；HOTP / Steam 跳过。开启密码保护的备份（`servicesEncrypted`）会弹窗输入导出时设置的备份密码，按 2FAS 官方格式解密（`base64(密文‖标签):base64(256 字节盐):base64(12 字节 IV)`，PBKDF2-HMAC-SHA256 10000 轮 → AES-256-GCM），密码错误提示重试，解密全部在 NAS 本地完成 |
| 手机界面适配 | ✅ | 640px 以下切换手机布局：弹窗底部弹层、卡片操作横排、大号触控按钮、表单 16px 防 iOS 放大、刘海与底部安全区留白；桌面宽屏布局不变 |
| 主密码加密（OTPENC01） | ✅ | AES-256-CBC + HMAC-SHA256 + PBKDF2-HMAC-SHA1 120000 轮，与 Windows `Core.cs` 完全一致 |
| 修改主密码 / 关闭加密 | ✅ | 修改后旧密码立即失效；关闭后回退明文 `accounts.json` 并保留 `.bak` |
| 锁定 / 解锁 | ✅ | 手动锁定、服务重启后需重新解锁、加密会话有效期 12 小时；未解锁时接口返回 423，页面不渲染任何账号 |
| 主题（浅色 / 深色 / 跟随系统） | ✅ | CSS 变量驱动，跟随 `prefers-color-scheme` 与飞牛窗口主题 |
| 界面缩放 | ✅ | 90% / 100% / 110% / 125% |
| 界面字体 | ✅ | 自定义字体族，留空使用系统默认 |
| 主题色 / 外观 | ✅ | 与飞牛 / 系统强调色协调的玻璃拟态外观 |
| 数据目录 | ✅ | 默认应用私有目录；可在设置中选择飞牛已授权的共享目录 |
| 检查更新 / 更新日志 / 关于 | ✅ | 读取 GitHub Releases 最新版本并提供跳转；内置完整版本历史；显示作者与主页；设置 → 关于内置「Windows 桌面端下载」区块（打开 GitHub 最新 Release 下载安装包，或一键复制下载地址 `https://github.com/Hxv1999/OTP-Lite/releases/latest`） |
| 同步 | ✅（飞牛同步） | 数据文件与 Windows 端同名同格式，放到飞牛同步目录即可双向同步 |

飞牛端不提供的仅是 Windows 系统专属集成：系统托盘与开机自启、Windows DPAPI 凭据保护、WebDAV / 本地文件夹同步器（由飞牛同步替代）、以及 Windows 安装包的直接下载安装（飞牛应用由应用中心统一更新）。核心的口令生成、账号管理、加密与备份能力两端完全一致。

---

## 2. 安装

产物：`FnOS/hx-otp-lite_0.1.2-11.fpk`（约 273 KB，**已由飞牛开发者证书签名**）。版本号遵循 fnOS 应用中心规范 `x.y.z-N`：`0.1.2` 为版本线、`11` 为修订号（与同期桌面端 `0.1.2.11` 对应）。

1. 打开飞牛 fnOS 桌面 → **应用中心** → 右上角 **手动安装**（或在「我的应用」中选择安装本地应用）。
2. 选择 `hx-otp-lite_0.1.2-11.fpk`，按向导完成安装。
3. 安装后在飞牛桌面出现 **OTP Lite** 图标；点击后以飞牛内嵌窗口（iframe）打开，无需再次登录。
4. 如需把数据放进同步目录，先到 **应用中心 → OTP Lite → 应用设置 → 访问权限** 中授权对应共享文件夹，再进入应用「设置 → 数据与备份」选择。

> **关于签名**：本包由 `fnpack 1.3.4` 使用开发者证书签名，内含 `META-INF/signature.json`（RSA-SHA256）、`META-INF/developer.crt` 与 `META-INF/checksums.json`，证书指纹 SHA256 `9D8416194151DF8D508E14E7480F06F498CD86B28669FD64F4E564F8E9EDE08D`，有效期至 2027-12-23。
> 重新签名打包（证书已在本机 `C://fd_build//fnos_cert//`）：
>
> ```bash
> # 首次需导入证书到 fnpack（本机已导入，可跳过）
> C:/fd_build/fnpack-1.3.4.exe cert import -key C:/fd_build/fnos_cert/developer.key -crt C:/fd_build/fnos_cert/developer.crt
> # 打包（自动使用已导入证书签名）
> python build-fpk.py --fnpack C:/fd_build/fnpack-1.3.4.exe
> ```
>
> 私钥与证书不要提交进仓库或打进包（`META-INF/developer.crt` 是公开证书，不含私钥）。

最低系统版本：`os_min_version = 1.1.3100`；运行时依赖仅需系统自带的 `python3`（标准库）与 `bash`。

---

## 3. 鉴权方案（符合飞牛统一网关）

```text
浏览器 / 飞牛桌面 iframe
        │  HTTPS，携带飞牛登录态
        ▼
飞牛统一网关  ──校验 NAS 登录态──▶  按 ui/config 转发
        │  Unix Domain Socket:  ${TRIM_APPDEST}/app.sock
        │  附带 X-Trim-Userid / X-Trim-Username
        ▼
OTP Lite 后端（server.py，仅监听 Unix Socket，不开放任何 TCP 端口）
```

- `ui/config` 声明 `type=iframe`、`gatewayPrefix=/app/hx-otp-lite`、`gatewaySocket=app.sock`、`url=/app/hx-otp-lite/`、`allUsers=true`，所有飞牛用户都能在桌面看到图标。
- `cmd/main start` 设置 `OTP_SOCKET=${TRIM_APPDEST}/app.sock`，`server.py` 用标准库 `socketserver` 直接监听 `AF_UNIX`（权限 0660），**没有独立 HTTP 端口**，也不做自己的账号密码登录——身份完全来自飞牛网关。
- 每个请求都校验网关头：`X-Trim-Userid` 与 `X-Trim-Username` 必须同时存在且匹配 `^[\w.\-@]{1,64}$`，否则返回 `403`。`/api/health` 为唯一公开接口。
- 兼容保留或剥离 `/app/hx-otp-lite` 前缀；静态资源与 API 使用相对路径，放在网关子路径下无需改配置。
- 独立端口模式（`OTP_PORT`，仅本机调试 / Docker 备用）需显式启用：首次启动生成 48 位访问密钥写入数据目录 `access_token.txt`，登录后发放 HttpOnly 会话 Cookie；默认不开启。

### 飞牛注入的环境变量

| 变量 | 用途 |
| --- | --- |
| `TRIM_APPDEST` | 应用安装目录（`app.tgz` 解包到 `${TRIM_APPDEST}/server`、`${TRIM_APPDEST}/ui`） |
| `TRIM_PKGVAR` | 应用可变数据目录；`data/` 为私有数据根，`app.log` / `app.pid` 也在此 |
| `TRIM_DATA_ACCESSIBLE_PATHS` / `TRIM_DATA_SHARE_PATHS` | 用户在「访问权限」中授权的目录；作为设置页可选的数据存放位置 |
| `TRIM_TEMP_LOGFILE` | 启动失败等提示信息写入此文件，应用中心会展示给用户 |

---

## 4. 账号隔离：B 无法查看 A 的任何内容

所有按账号保存的东西都落在 `sha256(飞牛 uid)[:24]` 命名的目录中：

```text
<私有数据根>/users/<uid_hash>/
  ├─ settings.json        # 主题、缩放、字体、是否加密、自选目录……
  ├─ pwd_verifier.bin     # 主密码校验值（OTPENC01 加密的固定明文，不存密码本身）
  ├─ accounts.json        # 明文账号（未加密时）
  └─ accounts.dat         # OTPENC01 加密账号（开启加密后）
```

- **设置隔离**：`theme / scale / font / hideCodes / data_path / encrypt` 全部读写当前请求头对应账号的 `settings.json`。B 修改主题、开启加密、切换目录，对 A 没有任何影响。
- **数据隔离**：网关模式下 `data_dir()` 永远返回按账号哈希隔离的目录。即使 A、B 在设置页选择了**同一个共享文件夹**，实际写入路径也是：

  ```text
  <所选共享目录>/users/<A 的哈希>/accounts.json
  <所选共享目录>/users/<B 的哈希>/accounts.json
  ```

  A 的哈希由服务端从网关 `X-Trim-Userid` 计算，前端无法传入或伪造。
- **目录穿越 / 越权**：`validate_data_path()` 仅允许飞牛授权目录、应用私有目录及其子目录（`realpath` 前缀校验，`..` 无法逃逸）；未授权路径直接 `400`，且校验失败不会写入脏设置。数据目录切换失败（不可写等）同样不改变现有设置。
- **内存缓存隔离**：解密后的明文与主密码缓存均以账号哈希为键；B 的会话里不存在 A 的密码，A 锁定或未解锁时 B 的请求也拿不到 A 的数据。
- **锁定态**：加密且未解锁时，所有涉及账号 / 验证码 / 导出 / 写入的接口返回 `423 LockedError`，前端整页切换到解锁视图，**不渲染任何卡片或路径**，避免 shoulder surfing 与源码泄露。
- **主密码校验**：`pwd_verifier.bin` 是用主密码加密的固定明文，校验通过才缓存密码；统一把解密失败视为密码错误返回 `401`，不区分「文件损坏」与「密码错误」以防探测。

自动化测试中专门验证了：新账号 B 的列表为空、B 看不到 A 的 `data_path`、B 无法删除或修改 A 的账号、B 改主题不影响 A、B 在共享目录只能看到自己的 `users/<hash>`、A 开启加密后 B 不受影响且无法用错误密码导入 A 的备份。

---

## 5. 选择数据文件存放路径

入口：**设置 → 数据与备份 → 数据存放位置**。

- 首页显示「当前数据文件」完整路径、是否已存在、大小与修改时间，可一键复制。
- 下拉列表来自飞牛注入的授权目录（`OTP_ACCESSIBLE_DIRS` / `OTP_DATA_SHARE_PATHS`）及其一级子目录，加上应用私有数据根下的目录。
- 选择任意授权目录（或保持默认「应用私有目录」）→ 点 **保存**：
  1. 服务端校验该路径确属授权范围、可创建且可写；
  2. 实际写入位置为 `<所选目录>/users/<账号哈希>/`（防多账号互见）；
  3. 自动把旧目录中的 `accounts.json` / `accounts.dat` 迁移到新位置（不覆盖目标已存在的同名文件）；
  4. 清空该账号的数据缓存，设置页立即回显新路径。
- 失败（未授权、不可写）时返回明确中文错误，不改动原设置与数据。

---

## 6. 借助飞牛同步与 Windows 端双向同步

两端使用**同一份数据文件**：未加密为 `accounts.json`，加密为 `accounts.dat`（`OTPENC01`）。字段与 Windows 端完全一致：`Id, Name, Secret, Algo, Digits, Period, Note, Avatar, AvatarImage`。

### 步骤

1. **授权目录**：应用中心 → OTP Lite → 应用设置 → 访问权限，授权一个共享文件夹。推荐用飞牛同步专用的目录，例如共享文件夹 `同步` 下的 `OTP`。
2. **飞牛端选目录**：打开 OTP Lite → 设置 → 数据与备份 → 数据存放位置，选择该 `.../OTP` 目录并保存。此后数据写入：

   ```text
   <共享文件夹>/OTP/users/<你的账号哈希>/accounts.json（或 accounts.dat）
   ```

   可在设置页点「复制本端数据目录」拿到完整路径。
3. **电脑端配置飞牛同步**：在 Windows 上安装飞牛同步客户端，把该共享文件夹（或直接其下的 `users/<哈希>` 子目录）同步到本地，例如 `D:\fnSync\OTP\users\<哈希>`。
4. **Windows 端指向同一目录**：打开 Windows OTP Lite → 设置 → 数据与备份 → 数据目录，选择同步到本地的 `.../users/<哈希>` 文件夹。
5. **开始同步**：任意一端增删改账号、修改后会写入数据文件，飞牛同步检测到变化即同步到另一端。飞牛端重新打开页面或点击「立即重新读取（检测同步改动）」会按文件 `mtime/size` 自动发现新内容并刷新；Windows 端启动或同步后同样重新读取。

### 注意事项

- **加密必须同密码**：如果 Windows 端开启了主密码加密（`accounts.dat`），飞牛端首次打开会进入解锁页，输入**同一个主密码**即可，无需重新录入账号。飞牛端开启加密时也请直接填 Windows 端的主密码。加密格式逐字节兼容：
  `OTPENC01` 魔数 + uint32 小端迭代次数 + 16 字节 salt + 16 字节 IV + 32 字节 HMAC-SHA256 + AES-256-CBC/PKCS7 密文；PBKDF2-HMAC-SHA1 派生 64 字节（前 32 加密密钥、后 32 MAC 密钥），MAC = HMAC-SHA256(MK, IV‖密文)。
- **Windows 端解锁方式必须选「主密码」**：Windows 端「设置 → 数据与备份 → 解锁方式」请选「主密码」，并在两端输入同一个主密码。若选「Windows 账户（跟随系统登录）」，数据由只属于那台电脑的 DPAPI 随机密钥加密，NAS 上没有任何办法解开。Windows 0.1.2.8 起：改成「主密码」时会请你设置新主密码并用它重新加密现有数据；选「Windows 账户」时会明确提醒无法与飞牛端共用。
- **自动识别同步过来的加密文件**：即使飞牛端本端设置还没开启加密，只要数据目录里出现 `accounts.dat`（OTPENC01），0.1.2-8 起会自动进入解锁页；输入 Windows 端主密码解锁后自动转为加密模式，之后写回同一个 `accounts.dat`，不会悄悄显示成「还没有账号」。
- **先解锁再编辑**：加密状态下未解锁的飞牛端不会写入文件，避免把密文覆盖成空数据。
- **避免同时编辑**：两端同时修改同一条账号时，飞牛同步按文件版本保留冲突副本；建议一次只在一端编辑，等同步完成（文件时间更新）后再在另一端操作。只读查看验证码没有任何限制。
- **备份文件可直接互导**：飞牛端「导出备份文件」得到的 `.json`/`.dat` 可拿到 Windows 端导入，反之亦然；`.dat` 跨端导入需输入对应主密码。

---

## 7. 加密与安全细节

- **纯标准库实现 AES-256**：`otpcrypto.py` 按 FIPS-197 实现 S 盒、密钥扩展、ShiftRows / MixColumns 与逆变换，已通过 NIST AES-256-CBC 测试向量；PBKDF2 使用 `hashlib.pbkdf2_hmac("sha1", …)` 120000 轮，C 实现速度快。
- **TOTP**：`hmac` + `struct` 实现 RFC 6238 / 4226，已通过 RFC 测试向量（SHA-1、8 位、T=59 → `94287082`），支持 SHA-256 / SHA-512。
- **常量时间校验**：HMAC 比较使用 `hmac.compare_digest`；解密先验魔数、迭代次数范围（1000–2,000,000）、MAC 再解密去 PKCS7。
- **路径安全**：文件读写均限制在用户根目录 / 已授权目录内，账号 `Id` 用 `secrets.token_hex` 生成；`safe_name` 清洗目录名。
- **离线**：除「检查更新」访问 GitHub API 外，应用不做任何外发请求；`jsQR` 与 `qrcode-generator` 均本地打包（含 LICENSE），不加载任何 CDN。
- **写操作串行化**：后端所有 POST（保存设置、账号、迁移、加解密）由全局可重入锁串行执行，避免并发点击导致 `.tmp` 竞争或设置字段丢失。

---

## 8. 目录结构

```text
FnOS/
├─ manifest                 # 应用元数据（appname=hx-otp-lite, version=0.1.2-11, 打包时由 fnpack 回填 checksum 并签名）
├─ ICON.PNG / ICON_256.PNG  # 应用图标（由图标包钥匙图形改色的蓝底白钥匙，铺满画布）
├─ cmd/                     # 生命周期脚本（main / apply_open_mode / install|upgrade|config|uninstall 回调）
├─ config/
│  ├─ privilege             # 以 package 用户 otplite:otplite 运行
│  └─ resource              # trim.file.sharedAccess + 数据共享
├─ wizard/                  # 空（无可配置安装向导）
├─ app/                     # 打包进 app.tgz
│  ├─ server/
│  │  ├─ server.py          # 网关鉴权 + 隔离后端 + REST API + 静态服务（标准库）
│  │  ├─ otpcrypto.py       # AES-256-CBC / OTPENC01 / PBKDF2 / TOTP / otpauth
│  │  └─ static/
│  │     ├─ index.html      # 页面骨架与 SVG 图标库
│  │     ├─ style.css       # 浅色/深色/跟随系统主题、玻璃拟态、响应式
│  │     ├─ app.js          # 前端逻辑（无框架，无构建步骤）
│  │     ├─ favicon*.png
│  │     └─ vendor/         # jsQR.min.js、qrcode.js（含 LICENSE）
│  └─ ui/
│     ├─ config             # 飞牛桌面入口（iframe + 网关）
│     └─ images/            # icon_64 / icon_128 / icon_256
├─ docs/screenshots/        # 界面截图
├─ build-fpk.py             # 一键规范化 + 打包 + 校验脚本
└─ hx-otp-lite_0.1.2-11.fpk      # 构建产物（开发者证书签名）
```

### 数据目录（运行时）

```text
${TRIM_PKGVAR}/                     # 飞牛分配的应用可变目录
├─ data/users/<uid_hash>/           # 默认私有数据（settings.json、pwd_verifier.bin、accounts.*）
├─ app.log                          # 后端日志
└─ app.pid
${TRIM_APPDEST}/app.sock            # 仅对本机飞牛网关开放的 Unix Socket
```

---

## 9. API 一览

所有接口位于 `/app/hx-otp-lite/api/`（网关转发时可能保留该前缀，服务端两者都兼容）。除 `/api/health` 外均需网关头（或独立模式会话）。

| 方法 | 路径 | 作用 |
| --- | --- | --- |
| GET | `/api/health` | 存活探测（公开） |
| GET | `/api/me` | 当前飞牛账号名、uid 哈希、是否网关模式、版本 |
| GET | `/api/settings` | 当前账号的设置、数据目录、可选目录、锁定状态、更新日志 |
| POST | `/api/settings` | 保存主题 / 缩放 / 字体 / 默认隐藏 / 打开时检测同步 |
| POST | `/api/data-dir` | 校验并切换数据存放目录（自动迁移） |
| GET | `/api/accounts?reload=1` | 读取账号列表（带实时验证码与剩余秒数；`reload=1` 强制重读文件） |
| POST | `/api/accounts` | 新增账号（插入列表最前） |
| POST | `/api/accounts/update` | 修改账号 |
| POST | `/api/accounts/delete` | 删除账号 |
| GET | `/api/codes` | 强制重算全部验证码（跨周期时前端原地刷新） |
| POST | `/api/encrypt` | 开启 / 关闭主密码加密 |
| POST | `/api/password` | 修改主密码（重加密全部数据） |
| POST | `/api/unlock` / `/api/lock` | 解锁 / 立即锁定 |
| GET | `/api/export?type=backup\|secrets` | 导出备份文件 / 密钥文本 |
| POST | `/api/import` | 导入 2FAS `.2fas`（加密备份同时传 `password`；需要/错误密码时返回 `code=2fas_password`）/ JSON / OTPENC01 / otpauth 文本 |
| GET | `/api/changelog` | 内置版本历史与最新版本号 |
| GET | `/api/check-update` | 查询 GitHub 最新 Release（失败返回 `ok:false`，不报错） |
| GET | `/api/login`、POST `/api/login`、`/api/logout` | 仅独立端口调试模式的访问密钥登录 |

---

## 10. 本地开发与测试

无需安装任何 Python 第三方包；Node.js 仅用于浏览器自动化测试脚本。

```bash
# 1a) 独立端口模式（仅本机调试；首次启动生成访问密钥）
cd FnOS/app/server
OTP_PORT=8765 OTP_DATA_DIR=/tmp/otp-dev python3 server.py
# 浏览器打开 http://127.0.0.1:8765/ ，输入 /tmp/otp-dev/access_token.txt 中的访问密钥登录

# 1b) 模拟飞牛网关（校验 X-Trim-Userid / X-Trim-Username 头，最接近真实运行环境）
OTP_PORT=18765 OTP_EMULATE_GATEWAY=1 OTP_ALLOW_ANY_DIR=1 OTP_DATA_DIR=/tmp/otp-dev python3 server.py
# 另开终端运行测试代理注入网关头后访问 http://127.0.0.1:18766/app/hx-otp-lite/
# （脚本见测试目录 gateway_proxy.py；Linux 上可直接用 curl -H "X-Trim-Userid: 1000" ... 调试）

# 2) 重新打包（图标已随仓库提供，无需 Pillow）
#    签名需 fnpack 1.3.x（1.2.1 不支持 cert 命令，只能出未签名包）
python build-fpk.py --fnpack C:/fd_build/fnpack-1.3.4.exe
```

验证记录（本次交付前实际运行）：

- **后端端到端**（`test_server.py`）：83/83 项断言 PASS——网关鉴权 403、双账号隔离、共享目录按哈希隔离、越权目录拒绝、数据迁移、OTPENC01 加解密、锁定 423、错误密码 401、加密备份跨账号导入、改密码旧密码失效、关闭加密；2FAS 导入覆盖真实备份 7 个账号（名称 / 备注 / 密钥 / 算法 / 位数 / 周期 / 验证码逐项核对）、link 回退账号、加密 2FAS 无密码提示 / 错误密码重试 / 正确密码导入（含中文备注、8 位 SHA-256）、空密码加密备份直接导入、2FAS 官方加密夹具解密、密文篡改被拒、格式错误单独提示、失败不写入数据、HOTP / STEAM 跳过、纯数组 JSON 仍走原逻辑、未知 API 404 等。
- **前端真实浏览器**（`ui_smoke2.mjs`，Chrome Headless + DevTools Protocol，经模拟网关代理）：57/57 PASS，覆盖首次空状态、弹窗添加、otpauth 链接导入、与独立 HMAC 实现逐位比对 TOTP（SHA-1/6 位/30s 与 SHA-256/8 位/60s）、圆环逐帧变化、隐藏/显示、搜索、二维码导出、深浅主题与缩放、连续并发保存设置、选择共享目录并迁移、开启加密生成 `accounts.dat`、关于与更新日志、锁定/错误密码/解锁、编辑删除、刷新后数据持久化以及锁定后重开页面不泄露任何卡片，并检查导入入口提示与文件选择框接受 `.2fas`。控制台无异常，无 5xx 响应。
- **加密 2FAS 界面导入实测**（`ui_enc2fas_test.mjs`）：13/13 PASS——真实浏览器选中加密的 `.2fas` 后弹出「2FAS 备份密码」输入框，手机视口 390px 下弹层贴合底部且无横向溢出；错密码时提示「2FAS 备份密码不正确」并清空重试；正确密码后出现 2 张卡片、验证码 6 位 / 8 位正确、HOTP 被跳过、后端持久化 2 个账号，控制台无异常。
- **2FAS 界面导入实测**（`ui_2fas_test.mjs`）：10/10 PASS——在真实浏览器里点「导入备份」选中用户提供的 `Backup_2026-12-24.2fas`，经文件选择框上传后页面出现 7 张卡片，名称顺序、备注（纯账号 / 发行方+账号 / link 回退）、6 位验证码与后端持久化全部核对通过。
- **手机界面**（Chrome Headless 移动端模拟 390×844 / 360×780 / 320×700，`deviceScaleFactor=2`、`mobile=true`）：空状态、列表、添加/编辑、二维码、设置各页逐屏截图检查，页面无横向溢出、无元素越界、控制台无异常。
- **账号分组 / 置顶 / 关于页下载入口**（v0.1.2-11，真实浏览器 Chrome Headless + CDP）：12/12 PASS——具名分组按首次出现排序、未分组最后，没有单独的「置顶」分组；置顶账号留在原分组内并排到该组最前（组内其余账号保持原顺序，取消置顶回到组内原顺序），`accounts.json` 的 `Group` / `Pinned` 落盘正确；点分组标题原地折叠（`.group.collapsed` 类名切换、`grid-template-rows` 1fr↔0fr 高度与透明度平滑过渡、箭头转向、计数胶囊不变，不整表重绘），收起状态写入按账号隔离的 `localStorage` 且刷新后保持；搜索分组名只显示匹配账号且分组强制展开；编辑弹窗回显分组、已有分组快捷按钮、置顶勾选；设置 → 关于显示 `v0.1.2-11` 与「Windows 桌面端下载」区块（按钮与地址均指向 `https://github.com/Hxv1999/OTP-Lite/releases/latest`）；桌面 900px 与手机 390px 截图检查无溢出。
- **打包**：`fnpack 1.3.4` 生成签名包 `hx-otp-lite_0.1.2-11.fpk`（278159 字节），校验 `manifest.checksum == md5(app.tgz) == 7510d3e947549f02d8674b18cadf9912`（`app.tgz` 210063 字节）；`META-INF/signature.json` 为 RSA-SHA256 签名且证书指纹与已导入证书一致。manifest 更新日志同样只保留一条合并后的 `0.1.2-11`。

---

## 11. 已知限制

- 证书有效期至 2027-12-23，到期后需在飞牛开发者中心重新签发并重新签名打包。
- 没有 `wizard/` 安装向导与 `config` 回调页面，安装后即在应用内配置；不需要额外配置项。
- 飞牛端主密码仅缓存在服务进程内存中（有效期 12 小时或直到锁定 / 重启）；重启应用后需重新输入主密码，这是有意设计。
- 飞牛同步冲突由同步客户端处理，应用不提供合并界面；建议避免两端同时编辑同一账号。
- 飞牛端不包含 Windows 的 DPAPI 加密模式（`mode` 固定为 `pwd`）、系统托盘、WebDAV / 文件夹同步器与安装包自更新。


