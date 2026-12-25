#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""OTP Lite · 飞牛 fnOS 原生应用后端（零第三方依赖，Python 标准库）。

鉴权（符合飞牛统一网关方案）：
  - 正常安装在 fnOS 上时由 cmd/main 设置 OTP_SOCKET，只监听 Unix Socket，不开放 TCP 端口；
  - 网关转发请求带有 X-Trim-Userid / X-Trim-Username，校验通过后才处理；
  - 所有数据按 sha256(uid)[:24] 隔离：每个飞牛账号有自己的 settings.json 和数据文件，
    B 无法查看 A 的账号、设置、加密状态或自选目录；
  - 独立端口模式（仅本地调试 / Docker 备用，需显式设置 OTP_PORT）使用访问密钥 + HttpOnly Cookie。

数据格式与 Windows 桌面端完全兼容：
  - 未加密 accounts.json / 加密 accounts.dat（OTPENC01，与 Windows CryptoBox 逐字节兼容）；
  - 用户自选数据目录后实际写入 <所选目录>/users/<账号哈希>/，与飞牛同步配合，
    Windows 端把数据目录指向同一个同步后的子目录即可双向共用。
"""
import os
import io
import re
import sys
import json
import gzip
import time
import base64
import hmac
import secrets
import hashlib
import socket
import socketserver
import threading
import urllib.request
from datetime import datetime
from http.server import ThreadingHTTPServer, BaseHTTPRequestHandler
from urllib.parse import urlparse, parse_qs

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from otpcrypto import (MAGIC, encrypt_blob, decrypt_blob, totp, random_secret,
                       base32_decode, parse_otpauth, otpauth_url, parse_2fas_services,
                       decrypt_2fas_services)

VERSION = "1.0.3"
APP_NAME = "OTP Lite"
ROOT_DIR = os.environ.get("OTP_DATA_DIR", "/data")
os.makedirs(ROOT_DIR, exist_ok=True)
STATIC_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "static")

GATEWAY_SOCKET = os.environ.get("OTP_SOCKET", "").strip()
SOCKET_MODE = bool(GATEWAY_SOCKET)
# 鉴权模式：正常安装走 Unix Socket 网关；本地调试可用 OTP_EMULATE_GATEWAY=1 在 TCP 上模拟网关头。
GATEWAY_MODE = SOCKET_MODE or os.environ.get("OTP_EMULATE_GATEWAY") == "1"
GATEWAY_PREFIX = os.environ.get("OTP_GATEWAY_PREFIX", "/app/hx-otp-lite").rstrip("/")
USER_RE = re.compile(r"^[\w.\-@]{1,64}$")
# 全局可重入锁：所有写操作（保存设置、账号、密码校验器、数据迁移）串行执行，
# 避免并发请求争用同一个 .tmp 文件或丢失设置字段。
LOCK = threading.RLock()
_CTX = threading.local()

SESSION_COOKIE = "otp_session"
SESSION_TTL = 30 * 24 * 3600
SESSIONS = {}
ACCESS_TOKEN = ""
if not GATEWAY_MODE:
    ACCESS_TOKEN = os.environ.get("OTP_ACCESS_TOKEN", "").strip()
    if not ACCESS_TOKEN:
        token_file = os.path.join(ROOT_DIR, "access_token.txt")
        try:
            if os.path.isfile(token_file):
                ACCESS_TOKEN = open(token_file, "r", encoding="utf-8").read().strip()
            if not ACCESS_TOKEN:
                ACCESS_TOKEN = secrets.token_hex(24)
                with open(token_file, "w", encoding="utf-8") as f:
                    f.write(ACCESS_TOKEN + "\n")
                os.chmod(token_file, 0o600)
            print("OTP Lite 访问密钥已保存至: %s" % token_file, flush=True)
        except OSError as ex:
            print("警告：无法写入访问密钥文件：%s" % ex, flush=True)

DEFAULT_SETTINGS = {
    "theme": "system",       # light / dark / system
    "scale": 100,            # 90 / 100 / 110 / 125
    "font": "",              # 空 = 系统默认
    "hideCodes": False,      # 隐藏验证码
    "data_path": "",         # 自选数据存放目录（授权目录下）；空 = 应用私有目录
    "encrypt": False,        # 是否与 Windows 端一样使用主密码加密
    "mode": "pwd",           # 飞牛端仅支持主密码；DPAPI 为 Windows 专属
    "syncOnStart": True,     # 打开时检测飞牛同步带来的文件变化
    "minToTray": True,       # 与 Windows 设置字段兼容
    "updateUrl": "",         # 可选自定义更新源
}

CHANGELOG = [
    {"tag": "1.0.3", "date": "2026-12-25",
     "body": "1.0.3 更新内容：\n"
             "· 账号分组与置顶：编辑账号时可填写或点选已有分组，列表按分组显示，点分组标题可展开 / 收起（带平滑过渡动画，收起状态按飞牛账号分别记住）；点卡片上的图钉在各自分组内置顶、排到该组最前面（不单独另起置顶分组，取消置顶回到组内原顺序）；搜索同时匹配分组名。\n"
             "· 设置 → 关于新增「Windows 桌面端下载」入口：可直接打开 GitHub 最新 Release 页面或一键复制下载地址。\n"
             "· Windows 端二维码导出支持 QR 版本 1–40，长备注 / 长密钥也能正常生成。\n"
             "· 2FAS 备份导入：设置 → 数据与备份 → 导入备份可直接选择 .2fas 文件（明文或开启密码保护的均可，加密备份弹窗输入备份密码本地解密），发行方与账号合并写入备注，HOTP / Steam 跳过。\n"
             "· 手机界面适配：卡片、工具条、弹窗与设置页针对小屏重新排版，底部弹层、安全区留白、触控按钮加大。\n"
             "· 与 Windows 端同步加密数据：自动识别飞牛同步过来的加密 accounts.dat（OTPENC01）并弹出解锁页，输入同一个主密码解锁后自动采用加密模式写回；全链路与 Windows 端共用同一份数据文件与分组 / 置顶字段。\n"
             "· 飞牛 fnOS 原生版正式签名发布：通过飞牛统一网关鉴权、每个飞牛账号的数据与设置完全隔离、支持自选同步目录；修复并发保存设置偶发失败、修复选择共享目录后下拉框未回显。"},
    {"tag": "v0.1.2.4", "date": "2026-12-16",
     "body": "启动提速：解密密钥改为多核并行派生、并缓存解密结果避免重复解密，加密账号的启动时间从约 5 秒降到约 1.7 秒；数据格式不变，旧数据照常打开。"},
    {"tag": "v0.1.2.3", "date": "2026-12-16",
     "body": "性能优化：倒计时刷新从 30fps 降到 10fps，窗口隐藏 / 最小化时停表；搜索输入防抖、列表卡片复用、头像解码缓存。"},
    {"tag": "v0.1.2.2", "date": "2026-12-15",
     "body": "安装程序优化：电脑上已安装 OTP Lite 时，重新安装 / 升级默认定位到上次的安装目录。"},
    {"tag": "v0.1.2.1", "date": "2026-12-15",
     "body": "更新日志改进：没有新版本、检查失败或离线时，也会显示当前版本与历史版本的更新内容。"},
    {"tag": "v0.1.2.0", "date": "2026-12-15",
     "body": "初始版本：本地 TOTP、二维码导入导出、密钥 / JSON 备份、数据加密、同步、明暗主题与更新日志。"},
]

MIME = {
    ".html": "text/html; charset=utf-8", ".css": "text/css; charset=utf-8",
    ".js": "application/javascript; charset=utf-8", ".png": "image/png",
    ".ico": "image/x-icon", ".svg": "image/svg+xml", ".json": "application/json; charset=utf-8",
}

# 密码与明文缓存（按账号哈希隔离；服务重启后需重新解锁）
_PASSWORDS = {}   # key -> (pwd, last_ts)
_DATA_CACHE = {}  # key -> (sig, json_text)
VERIFIER_PLAIN = "OTP-LITE-VERIFIER-v1"


class LockedError(Exception):
    """已加密且当前会话尚未解锁。"""
PASSWORD_TTL = 12 * 3600


# ---------------- 账号隔离与路径 ----------------
def current_user():
    return getattr(_CTX, "user", "") or ""


def current_user_name():
    return getattr(_CTX, "user_name", "") or ""


def uid_hash(uid=None):
    u = uid if uid is not None else current_user()
    if not u:
        return "local"
    return hashlib.sha256(u.encode("utf-8")).hexdigest()[:24]


def _key():
    return "u_" + uid_hash()


def user_root():
    p = os.path.join(ROOT_DIR, "users", uid_hash())
    os.makedirs(p, exist_ok=True)
    return p


def safe_name(name):
    s = re.sub(r'[\\/:*?"<>|\x00-\x1f]+', "_", (name or "local").strip())
    return s.strip(". ") or "local"


def is_under(path, base):
    try:
        p = os.path.realpath(path)
        b = os.path.realpath(base)
        return p == b or p.startswith(b.rstrip(os.sep) + os.sep)
    except Exception:
        return False


def authorized_dirs():
    """飞牛注入的用户授权目录 / 数据共享目录（冒号分隔）。"""
    out = []
    for key in ("OTP_ACCESSIBLE_DIRS", "OTP_DATA_SHARE_PATHS"):
        raw = os.environ.get(key, "") or ""
        for p in raw.split(os.pathsep):
            p = p.strip()
            if not p:
                continue
            p = os.path.abspath(p)
            if os.path.isdir(p) and p not in out:
                out.append(p)
    return out


def available_dirs():
    """设置页可列出的目录：授权目录 + 其一级子目录 + 应用私有数据目录的子目录。"""
    out = []

    def add(p):
        if p and p not in out:
            out.append(p)

    for p in authorized_dirs():
        add(p)
        try:
            for name in sorted(os.listdir(p)):
                fp = os.path.join(p, name)
                if os.path.isdir(fp) and not name.startswith(".") and name != "users":
                    add(fp)
        except Exception:
            pass
    try:
        for name in sorted(os.listdir(ROOT_DIR)):
            if name == "users" or name.startswith("."):
                continue
            fp = os.path.join(ROOT_DIR, name)
            if os.path.isdir(fp):
                add(fp)
    except Exception:
        pass
    return out


def validate_data_path(p):
    """校验所选目录是否落在飞牛已授权的共享目录或应用私有目录下。"""
    if not p:
        return ""
    ap = os.path.abspath(str(p).strip())
    if os.environ.get("OTP_ALLOW_ANY_DIR") == "1":
        return ap
    allowed = authorized_dirs() + [ROOT_DIR] + [os.path.join(ROOT_DIR, "users", uid_hash())]
    if any(is_under(ap, a) for a in allowed):
        return ap
    raise ValueError("该目录未授权，请先在飞牛「应用中心 → 应用设置 → 访问权限」中授权共享文件夹")


def _is_scoped_path(p):
    parts = os.path.normpath(p).replace("\\", "/").split("/")
    for i in range(len(parts) - 1):
        if parts[i] == "users" and re.match(r"^[0-9a-f]{24}$", parts[i + 1] or ""):
            return True
    return False


def settings_path():
    return os.path.join(user_root(), "settings.json")


def load_settings():
    try:
        with open(settings_path(), "r", encoding="utf-8") as f:
            d = json.load(f)
        if isinstance(d, dict):
            s = dict(DEFAULT_SETTINGS)
            s.update(d)
            return s
    except Exception:
        pass
    return dict(DEFAULT_SETTINGS)


def save_settings(s):
    p = settings_path()
    tmp = p + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(s, f, ensure_ascii=False, indent=2)
        f.write("\n")
    os.replace(tmp, p)


def data_dir():
    """实际数据目录。网关模式永远按账号哈希隔离，保证 B 看不到 A。"""
    s = load_settings()
    base = s.get("data_path") or ""
    if GATEWAY_MODE:
        if base and not _is_scoped_path(base):
            try:
                return validate_data_path(os.path.join(base, "users", uid_hash()))
            except ValueError:
                pass
        return user_root()
    if base:
        try:
            return validate_data_path(base)
        except ValueError:
            pass
    return ROOT_DIR


def data_file():
    """当前实际数据文件。

    飞牛同步可能从 Windows 端带来 accounts.dat（加密）或 accounts.json（明文），
    与本端设置里的加密开关不一致时，以数据目录里实际存在的文件为准，
    否则会出现「同步过来了但应用里看不到」的问题。
    """
    s = load_settings()
    d = data_dir()
    dat = os.path.join(d, "accounts.dat")
    js = os.path.join(d, "accounts.json")
    ex_dat, ex_js = os.path.isfile(dat), os.path.isfile(js)
    if ex_dat and ex_js:
        # 两个文件并存（少见）：设置优先，否则用较新的那个
        if s.get("encrypt"):
            return dat
        try:
            return dat if os.path.getmtime(dat) > os.path.getmtime(js) else js
        except OSError:
            return js
    if ex_dat:
        return dat
    if ex_js:
        return js
    return dat if s.get("encrypt") else js


def file_is_encrypted(path):
    """文件头是否为 OTPENC01 加密容器。"""
    try:
        with open(path, "rb") as fp:
            return fp.read(8) == MAGIC
    except OSError:
        return False


def data_is_encrypted():
    return file_is_encrypted(data_file())


def verifier_path():
    return os.path.join(user_root(), "pwd_verifier.bin")


def get_password():
    k = _key()
    hit = _PASSWORDS.get(k)
    if hit and hit[1] + PASSWORD_TTL > time.time():
        _PASSWORDS[k] = (hit[0], time.time())
        return hit[0]
    _PASSWORDS.pop(k, None)
    return ""


def set_password(pwd):
    _PASSWORDS[_key()] = (pwd, time.time())


def clear_password():
    _PASSWORDS.pop(_key(), None)
    _DATA_CACHE.pop(_key(), None)


def is_locked():
    """已加密且本次会话尚未解锁。

    只要本端开启了加密，或数据目录里的实际文件是加密的 accounts.dat（例如飞牛同步自 Windows 端），
    未解锁时都视为锁定，由前端弹出主密码解锁页。
    """
    if get_password():
        return False
    return bool(load_settings().get("encrypt")) or data_is_encrypted()


def _verifier_matches(pwd):
    vp = verifier_path()
    if not os.path.isfile(vp):
        return False
    try:
        return decrypt_blob(open(vp, "rb").read(), pwd) == VERIFIER_PLAIN
    except Exception:
        return False


def verify_password(pwd):
    """校验主密码。

    以实际数据文件能否解密为准（Windows 端换了主密码后同步过来，本端旧校验文件会过期）；
    本端还没有数据文件时才退回校验文件。
    """
    if not pwd:
        return False
    f = data_file()
    if os.path.isfile(f) and file_is_encrypted(f):
        try:
            decrypt_blob(open(f, "rb").read(), pwd)
            return True
        except Exception:
            return False
    return _verifier_matches(pwd)


def check_password(pwd):
    """校验主密码：任何解密失败都视为密码错误，不向上抛 400。"""
    try:
        return bool(pwd) and verify_password(pwd)
    except Exception:
        return False


def write_verifier(pwd):
    vp = verifier_path()
    tmp = vp + ".tmp"
    with open(tmp, "wb") as f:
        f.write(encrypt_blob(VERIFIER_PLAIN, pwd))
    os.replace(tmp, vp)


def read_accounts_text(force=False):
    """读取并缓存解密后的账号 JSON；飞牛同步覆盖文件后通过 mtime/size 自动失效。"""
    f = data_file()
    k = _key()
    if not os.path.isfile(f):
        _DATA_CACHE.pop(k, None)
        return "[]"
    try:
        st = os.stat(f)
        sig = (f, st.st_mtime_ns, st.st_size)
    except OSError:
        return "[]"
    hit = _DATA_CACHE.get(k)
    if not force and hit and hit[0] == sig:
        return hit[1]
    raw = open(f, "rb").read()
    if raw[:len(MAGIC)] == MAGIC:
        pwd = get_password()
        if not pwd:
            raise LockedError("数据文件已加密，请先输入主密码解锁")
        try:
            text = decrypt_blob(raw, pwd)
        except Exception:
            # 会话里的密码与当前数据文件不匹配（例如同步覆盖成了别的主密码加密的文件）
            clear_password()
            raise LockedError("主密码不正确或数据文件已更新，请重新输入主密码解锁")
    else:
        text = raw.decode("utf-8-sig")
    json.loads(text)  # 校验 JSON 合法
    _DATA_CACHE[k] = (sig, text)
    return text


def write_accounts(accounts, path=None):
    text = json.dumps(accounts, ensure_ascii=False, separators=(",", ":"))
    s = load_settings()
    f = path or data_file()
    encrypted = bool(s.get("encrypt")) or file_is_encrypted(f)
    d = os.path.dirname(f)
    os.makedirs(d, exist_ok=True)
    if encrypted:
        pwd = get_password()
        if not pwd:
            raise LockedError("已加密，请先输入主密码解锁")
        payload = encrypt_blob(text, pwd)
    else:
        payload = text.encode("utf-8")
    tmp = f + ".tmp"
    with open(tmp, "wb") as out:
        out.write(payload)
    os.replace(tmp, f)
    st = os.stat(f)
    _DATA_CACHE[_key()] = ((f, st.st_mtime_ns, st.st_size), text)
    return f


def normalize_account(a):
    if not isinstance(a, dict):
        return None
    secret = str(a.get("Secret") or "").strip()
    if not secret:
        return None
    try:
        base32_decode(secret)
    except Exception:
        return None
    algo = str(a.get("Algo") or "SHA-1").upper().replace("-", "")
    algo = {"SHA256": "SHA-256", "SHA512": "SHA-512"}.get(algo, "SHA-1")
    try:
        digits = int(a.get("Digits") or 6)
    except (TypeError, ValueError):
        digits = 6
    try:
        period = int(a.get("Period") or 30)
    except (TypeError, ValueError):
        period = 30
    return {
        "Id": str(a.get("Id") or secrets.token_hex(8)),
        "Name": str(a.get("Name") or "未命名").strip() or "未命名",
        "Secret": secret,
        "Algo": algo,
        "Digits": digits if digits in (6, 8) else 6,
        "Period": period if period > 0 else 30,
        "Note": str(a.get("Note") or ""),
        "Avatar": str(a.get("Avatar") or ""),
        "AvatarImage": str(a.get("AvatarImage") or ""),
        "Group": str(a.get("Group") or "").strip()[:40],
        "Pinned": bool(a.get("Pinned")) if not isinstance(a.get("Pinned"), str)
                  else a.get("Pinned").strip().lower() in ("1", "true", "yes"),
    }


def load_accounts(force=False):
    # read_accounts_text 抛出的 LockedError（423）和 ValueError（400）必须向上传递，
    # 不能吞成空列表，否则已加密数据会被误显示为「还没有账号」。
    text = read_accounts_text(force=force)
    try:
        data = json.loads(text)
    except Exception:
        return []
    if not isinstance(data, list):
        return []
    return [n for n in (normalize_account(a) for a in data) if n]


def with_codes(accounts):
    now = int(time.time())
    out = []
    for a in accounts:
        item = dict(a)
        period = a["Period"]
        try:
            item["code"] = totp(a["Secret"], a["Algo"], a["Digits"], period, now)
            item["error"] = ""
        except Exception as ex:
            item["code"] = "------"
            item["error"] = str(ex)
        item["remaining"] = period - (now % period)
        item["period"] = period
        out.append(item)
    return out


# ---------------- 独立端口模式的访问密钥登录 ----------------
LOGIN_HTML = """<!DOCTYPE html>
<html lang="zh-CN"><head><meta charset="UTF-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>OTP Lite · 访问验证</title>
<style>
*{box-sizing:border-box}body{margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;
font-family:"Microsoft YaHei UI",system-ui,sans-serif;background:#f4f7fb;color:#1f2d3d}
.card{width:min(92vw,360px);background:#fff;border-radius:18px;padding:28px 26px;box-shadow:0 12px 36px rgba(31,45,61,.10)}
h1{margin:0 0 6px;font-size:19px}p{margin:0 0 18px;font-size:13px;color:#64748b;line-height:1.6}
input{width:100%;padding:11px 13px;border:1px solid #d8e1ec;border-radius:10px;font-size:14px;outline:none}
input:focus{border-color:#3b82f6}button{width:100%;margin-top:14px;padding:11px;border:0;border-radius:10px;
background:#2563eb;color:#fff;font-size:14px;font-weight:600;cursor:pointer}
#err{margin-top:10px;font-size:12px;color:#d64545;min-height:16px}
</style></head><body><div class="card">
<h1>OTP Lite · 访问验证</h1>
<p>该服务已启用访问鉴权。请输入访问密钥（位于数据目录的 <code>access_token.txt</code>）。</p>
<input id="tok" type="password" placeholder="访问密钥" autocomplete="current-password">
<button id="btn" type="button">进入</button><div id="err"></div>
</div><script>
function login(){
 var t=document.getElementById('tok').value.trim(),e=document.getElementById('err');
 if(!t){e.textContent='请输入访问密钥';return}
 fetch('api/login',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({token:t})})
 .then(function(r){return r.json().then(function(d){return {ok:r.ok,d:d}})})
 .then(function(x){if(x.ok&&x.d.ok){location.reload()}else{e.textContent='访问密钥不正确'}})
 .catch(function(){e.textContent='请求失败，请稍后重试'});
}
document.getElementById('btn').onclick=login;
document.getElementById('tok').onkeydown=function(ev){if(ev.key==='Enter')login()};
</script></body></html>"""


# ---------------- HTTP 处理 ----------------
class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, fmt, *args):
        if os.environ.get("OTP_VERBOSE") == "1":
            sys.stderr.write("[OTP] " + (fmt % args) + "\n")

    def _send(self, code, body, content_type="application/json; charset=utf-8", extra=None):
        if isinstance(body, (dict, list)):
            body = json.dumps(body, ensure_ascii=False).encode("utf-8")
        elif isinstance(body, str):
            body = body.encode("utf-8")
        headers = dict(extra or {})
        headers.setdefault("Content-Type", content_type)
        headers.setdefault("Cache-Control", "no-store")
        if ("Content-Encoding" not in headers
                and "gzip" in (self.headers.get("Accept-Encoding") or "")
                and len(body) > 1024):
            body = gzip.compress(body)
            headers["Content-Encoding"] = "gzip"
            headers["Vary"] = "Accept-Encoding"
        headers["Content-Length"] = str(len(body))
        self.send_response(code)
        for k, v in headers.items():
            self.send_header(k, v)
        self.end_headers()
        try:
            self.wfile.write(body)
        except (BrokenPipeError, ConnectionResetError):
            pass

    def _body(self):
        try:
            n = int(self.headers.get("Content-Length") or 0)
            if n <= 0:
                return {}
            raw = self.rfile.read(n)
            return json.loads(raw.decode("utf-8"))
        except Exception:
            return {}

    def _route(self):
        parsed = urlparse(self.path)
        path = parsed.path
        # 网关前缀不能带点号（fnOS 统一网关会返回 Not Found），新前缀为 /app/hx-otp-lite；
        # 同时兼容旧前缀 /app/HX.OTP-Lite 与网关剥离前缀后的直接路径。
        for prefix in sorted({GATEWAY_PREFIX, "/app/hx-otp-lite", "/app/HX.OTP-Lite"}, key=len, reverse=True):
            if prefix and (path == prefix or path.startswith(prefix + "/")):
                path = path[len(prefix):] or "/"
                break
        return parsed, path

    def _cookie(self, name):
        for part in (self.headers.get("Cookie") or "").split(";"):
            k, sep, v = part.strip().partition("=")
            if sep and k == name:
                return v
        return ""

    def _gateway_user(self):
        uid = (self.headers.get("X-Trim-Userid") or "").strip()
        uname = (self.headers.get("X-Trim-Username") or "").strip()
        if USER_RE.match(uid) and USER_RE.match(uname):
            return uid, uname
        return "", ""

    def _session_ok(self):
        sid = self._cookie(SESSION_COOKIE)
        exp = SESSIONS.get(sid) if sid else 0
        if exp and exp > time.time():
            return True
        if sid:
            SESSIONS.pop(sid, None)
        return False

    def _authorized(self, path):
        if path == "/api/health":
            return True
        if GATEWAY_MODE:
            uid, uname = self._gateway_user()
            return bool(uid and uname)
        if path == "/api/login":
            return True
        return self._session_ok()

    def _deny(self, path):
        if GATEWAY_MODE:
            return self._send(403, {"error": "forbidden: NAS login required"})
        if path.startswith("/api/"):
            return self._send(401, {"error": "unauthorized"})
        return self._send(401, LOGIN_HTML, "text/html; charset=utf-8")

    def _setup_ctx(self):
        if GATEWAY_MODE:
            uid, uname = self._gateway_user()
            _CTX.user = uid
            _CTX.user_name = uname
        else:
            _CTX.user = ""
            _CTX.user_name = "local"

    def _error(self, ex):
        if isinstance(ex, LockedError):
            return self._send(423, {"error": str(ex), "locked": True})
        if isinstance(ex, ValueError):
            return self._send(400, {"error": str(ex)})
        return self._send(500, {"error": str(ex)})

    def do_GET(self):
        parsed, path = self._route()
        self._setup_ctx()
        if not self._authorized(path):
            return self._deny(path)
        try:
            return self._get(parsed, path)
        except Exception as ex:
            return self._error(ex)

    def do_POST(self):
        parsed, path = self._route()
        self._setup_ctx()
        if not self._authorized(path):
            return self._deny(path)
        try:
            with LOCK:
                return self._post(parsed, path)
        except Exception as ex:
            return self._error(ex)

    # ---------- GET ----------
    def _get(self, parsed, path):
        q = parse_qs(parsed.query, keep_blank_values=True)
        if path == "/api/health":
            return self._send(200, {"ok": True, "version": VERSION})

        if path == "/api/login":
            return self._send(200, {"ok": True})

        if path == "/api/me":
            return self._send(200, {
                "user": current_user(), "user_name": current_user_name(),
                "uid_hash": uid_hash(), "gateway": GATEWAY_MODE,
                "version": VERSION,
            })

        if path == "/api/settings":
            s = load_settings()
            df = data_file()
            dsize, dmtime = 0, 0
            try:
                if os.path.isfile(df):
                    st = os.stat(df)
                    dsize, dmtime = st.st_size, int(st.st_mtime)
            except OSError:
                pass
            return self._send(200, {
                "settings": s,
                "data_dir": data_dir(),
                "data_file": df,
                "data_exists": os.path.isfile(df),
                "data_size": dsize,
                "data_mtime": dmtime,
                "data_path": s.get("data_path", ""),
                "authorized": authorized_dirs(),
                "dirs": available_dirs(),
                "locked": is_locked(),
                "scoped": bool(GATEWAY_MODE or current_user()),
                "private_dir": user_root(),
                "creator": safe_name(current_user_name() or current_user() or "local"),
                "changelog": CHANGELOG,
            })

        if path == "/api/accounts":
            force = (q.get("reload", ["0"])[0] in ("1", "true"))
            if is_locked():
                return self._send(423, {"error": "已加密，请先输入主密码解锁", "locked": True})
            accounts = load_accounts(force=force)
            return self._send(200, {"accounts": with_codes(accounts), "ts": int(time.time())})

        if path == "/api/codes":
            if is_locked():
                return self._send(423, {"error": "已加密，请先输入主密码解锁", "locked": True})
            accounts = load_accounts(force=True)
            return self._send(200, {"accounts": with_codes(accounts), "ts": int(time.time())})

        if path == "/api/export":
            kind = q.get("type", ["backup"])[0]
            if kind == "secrets":
                if is_locked():
                    return self._send(423, {"error": "已加密，请先输入主密码解锁", "locked": True})
                accounts = load_accounts()
                lines = [(a["Name"] or "OTP") + "\t" + otpauth_url(a) for a in accounts]
                body = "\n".join(lines) + ("\n" if lines else "")
                name = "otp-secrets-" + datetime.now().strftime("%Y%m%d") + ".txt"
                return self._send(200, body.encode("utf-8"), "text/plain; charset=utf-8",
                                  {"Content-Disposition": 'attachment; filename="%s"' % name})
            f = data_file()
            if not os.path.isfile(f):
                return self._send(404, {"error": "还没有数据"})
            raw = open(f, "rb").read()
            ext = "dat" if raw[:8] == MAGIC else "json"
            name = "otp-backup-" + datetime.now().strftime("%Y%m%d") + "." + ext
            return self._send(200, raw, "application/octet-stream",
                              {"Content-Disposition": 'attachment; filename="%s"' % name})

        if path == "/api/changelog":
            return self._send(200, {"version": VERSION, "changelog": CHANGELOG})

        if path == "/api/check-update":
            try:
                req = urllib.request.Request(
                    "https://api.github.com/repos/Hxv1999/OTP-Lite/releases/latest",
                    headers={"Accept": "application/vnd.github+json", "User-Agent": "OTP-Lite-FnOS"})
                with urllib.request.urlopen(req, timeout=6) as r:
                    d = json.load(r)
                return self._send(200, {"ok": True, "tag": d.get("tag_name", ""),
                                        "url": d.get("html_url", ""), "body": d.get("body", "")})
            except Exception as ex:
                return self._send(200, {"ok": False, "error": str(ex)})

        if path.startswith("/api/"):
            return self._send(404, {"error": "unknown api"})

        # 静态资源
        rel = path.lstrip("/") or "index.html"
        target = os.path.realpath(os.path.join(STATIC_DIR, rel))
        if not is_under(target, STATIC_DIR) or not os.path.isfile(target):
            target = os.path.join(STATIC_DIR, "index.html")
        ext = os.path.splitext(target)[1].lower()
        return self._send(200, open(target, "rb").read(), MIME.get(ext, "application/octet-stream"))

    # ---------- POST ----------
    def _post(self, parsed, path):
        d = self._body()
        if path == "/api/login" and not GATEWAY_MODE:
            if not hmac.compare_digest(str(d.get("token") or ""), ACCESS_TOKEN):
                return self._send(401, {"ok": False, "error": "访问密钥不正确"})
            sid = secrets.token_hex(24)
            SESSIONS[sid] = time.time() + SESSION_TTL
            return self._send(200, {"ok": True}, extra={
                "Set-Cookie": "%s=%s; Path=/; HttpOnly; SameSite=Lax; Max-Age=%d" % (
                    SESSION_COOKIE, sid, SESSION_TTL)})

        if path == "/api/logout" and not GATEWAY_MODE:
            sid = self._cookie(SESSION_COOKIE)
            if sid:
                SESSIONS.pop(sid, None)
            return self._send(200, {"ok": True})

        if path == "/api/settings":
            s = load_settings()
            for k in ("theme", "scale", "font", "hideCodes", "syncOnStart"):
                if k in d:
                    s[k] = d[k]
            if "theme" in d and s["theme"] not in ("light", "dark", "system"):
                s["theme"] = "system"
            try:
                s["scale"] = int(s["scale"])
                if s["scale"] not in (90, 100, 110, 125):
                    s["scale"] = 100
            except (TypeError, ValueError):
                s["scale"] = 100
            s["hideCodes"] = bool(s["hideCodes"])
            s["syncOnStart"] = bool(s["syncOnStart"])
            save_settings(s)
            return self._send(200, {"ok": True, "settings": s})

        if path == "/api/data-dir":
            old = data_dir()
            old_actual = data_file()
            p = validate_data_path(d.get("path") or "")
            # 目标实际目录：选择共享目录时自动落到 users/<账号哈希>/，保证多账号互不可见
            if p and not _is_scoped_path(p):
                new = os.path.join(p, "users", uid_hash())
            else:
                new = p or user_root()
            if GATEWAY_MODE is False and p:
                new = p
            try:
                os.makedirs(new, exist_ok=True)
                if not os.access(new, os.W_OK):
                    raise OSError("目录不可写")
            except OSError as ex:
                return self._send(400, {"error": "无法使用该目录：" + str(ex)})
            s = load_settings()
            s["data_path"] = p
            save_settings(s)
            if old != new:
                # 目标目录里已经有数据文件（例如飞牛同步从 Windows 带来的 accounts.dat）时，
                # 直接沿用目标里的数据，不再把本端旧数据拷进去，避免两种格式并存互相干扰。
                dest_has = any(os.path.isfile(os.path.join(new, n)) for n in ("accounts.json", "accounts.dat"))
                if not dest_has and os.path.isfile(old_actual):
                    dst = os.path.join(new, os.path.basename(old_actual))
                    try:
                        with open(old_actual, "rb") as f:
                            data = f.read()
                        with open(dst, "wb") as f:
                            f.write(data)
                        # 迁移成功后旧文件改名归档（不再作为数据文件），避免以后切回旧目录时读到过期数据
                        bak = old_actual + ".migrated.bak"
                        if not os.path.exists(bak):
                            os.replace(old_actual, bak)
                        else:
                            os.remove(old_actual)
                    except OSError:
                        pass
            _DATA_CACHE.pop(_key(), None)
            return self._send(200, {"ok": True, "data_dir": new, "data_path": p,
                                    "data_file": data_file(), "dirs": available_dirs()})

        if path == "/api/unlock":
            pwd = str(d.get("password") or "")
            if not check_password(pwd):
                return self._send(401, {"error": "主密码不正确，请重试"})
            set_password(pwd)
            # 数据目录里是飞牛同步过来的加密 accounts.dat：自动采用加密模式，
            # 之后本端写入继续使用同一个密文文件与主密码，和 Windows 端保持一致。
            s = load_settings()
            if not s.get("encrypt") and data_is_encrypted():
                s["encrypt"] = True
                s["mode"] = "pwd"
                save_settings(s)
            # 校验文件与本端记录的主密码保持一致（数据文件自带验证，校验文件仅是便捷缓存）
            if not _verifier_matches(pwd):
                try:
                    write_verifier(pwd)
                except OSError:
                    pass
            return self._send(200, {"ok": True, "accounts": with_codes(load_accounts(force=True))})

        if path == "/api/lock":
            clear_password()
            return self._send(200, {"ok": True})

        if path == "/api/encrypt":
            want = bool(d.get("encrypt"))
            s = load_settings()
            if want == bool(s.get("encrypt")):
                return self._send(200, {"ok": True, "encrypt": want})
            pwd = str(d.get("password") or "")
            if len(pwd) < 4:
                return self._send(400, {"error": "主密码至少需要 4 位"})
            if want:
                # 读取现有明文数据，改用 OTPENC01 加密写入 accounts.dat
                old_file = data_file()
                plain = open(old_file, "rb").read() if os.path.isfile(old_file) else b"[]"
                if plain[:8] == MAGIC:
                    return self._send(400, {"error": "当前数据已经是加密格式"})
                accounts = json.loads(plain.decode("utf-8-sig") or "[]")
                if not isinstance(accounts, list):
                    accounts = []
                set_password(pwd)
                write_verifier(pwd)
                s["encrypt"] = True
                s["mode"] = "pwd"
                save_settings(s)
                target = os.path.join(data_dir(), "accounts.dat")
                write_accounts(accounts, target)
                # 明文备份改名归档（与 Windows 行为一致）
                try:
                    if old_file != target and os.path.isfile(old_file) and not os.path.exists(old_file + ".bak"):
                        os.replace(old_file, old_file + ".bak")
                except OSError:
                    pass
            else:
                if not check_password(pwd):
                    return self._send(401, {"error": "主密码不正确"})
                f = data_file()
                accounts = load_accounts(force=True)
                # 先把加密文件归档，再写明文 accounts.json，避免新逻辑又把明文写回 accounts.dat
                try:
                    if os.path.isfile(f) and not os.path.exists(f + ".bak"):
                        os.replace(f, f + ".bak")
                except OSError:
                    pass
                s["encrypt"] = False
                save_settings(s)
                write_accounts(accounts, os.path.join(data_dir(), "accounts.json"))
                try:
                    os.remove(verifier_path())
                except OSError:
                    pass
                clear_password()
            return self._send(200, {"ok": True, "encrypt": want, "data_file": data_file()})

        if path == "/api/password":
            old_pwd = str(d.get("oldPassword") or "")
            new_pwd = str(d.get("newPassword") or "")
            if len(new_pwd) < 4:
                return self._send(400, {"error": "新主密码至少需要 4 位"})
            if not check_password(old_pwd):
                return self._send(401, {"error": "原主密码不正确"})
            accounts = load_accounts(force=True)
            write_verifier(new_pwd)
            set_password(new_pwd)
            write_accounts(accounts)
            return self._send(200, {"ok": True})

        if path == "/api/accounts":
            if is_locked():
                return self._send(423, {"error": "已加密，请先输入主密码解锁", "locked": True})
            a = normalize_account(d)
            if not a:
                return self._send(400, {"error": "密钥为空或不是合法的 Base32 密钥"})
            accounts = load_accounts()
            accounts.insert(0, a)
            write_accounts(accounts)
            return self._send(200, {"ok": True, "account": a, "accounts": with_codes(accounts)})

        if path == "/api/accounts/update":
            if is_locked():
                return self._send(423, {"error": "已加密，请先输入主密码解锁", "locked": True})
            a = normalize_account(d)
            if not a:
                return self._send(400, {"error": "密钥为空或不是合法的 Base32 密钥"})
            accounts = load_accounts()
            found = False
            for i, old in enumerate(accounts):
                if old["Id"] == a["Id"]:
                    accounts[i] = a
                    found = True
                    break
            if not found:
                return self._send(404, {"error": "账号不存在"})
            write_accounts(accounts)
            return self._send(200, {"ok": True, "accounts": with_codes(accounts)})

        if path == "/api/accounts/delete":
            if is_locked():
                return self._send(423, {"error": "已加密，请先输入主密码解锁", "locked": True})
            target = str(d.get("id") or "")
            accounts = load_accounts()
            left = [a for a in accounts if a["Id"] != target]
            if len(left) == len(accounts):
                return self._send(404, {"error": "账号不存在"})
            write_accounts(left)
            return self._send(200, {"ok": True, "accounts": with_codes(left)})

        if path == "/api/import":
            if is_locked():
                return self._send(423, {"error": "已加密，请先输入主密码解锁", "locked": True})
            pwd = str(d.get("password") or "") or get_password()
            text = ""
            if d.get("base64"):
                try:
                    raw = base64.b64decode(str(d.get("base64")))
                except Exception:
                    return self._send(400, {"error": "备份内容无法解析"})
                if raw[:8] == MAGIC:
                    try:
                        text = decrypt_blob(raw, pwd)
                    except Exception:
                        return self._send(401, {"error": "备份文件密码不正确"})
                else:
                    text = raw.decode("utf-8-sig", "replace")
            else:
                text = str(d.get("text") or "")
                if text.startswith("OTPENC01"):
                    try:
                        text = decrypt_blob(text.encode("ascii", "ignore"), pwd)
                    except Exception:
                        return self._send(401, {"error": "备份文件密码不正确"})
            parsed_items = []
            stripped = text.lstrip()
            handled = False
            if stripped.startswith("{"):
                try:
                    obj = json.loads(stripped)
                except Exception:
                    obj = None
                if isinstance(obj, dict) and ("services" in obj or "servicesEncrypted" in obj):
                    handled = True
                    enc_fas = obj.get("servicesEncrypted")
                    if not obj.get("services") and isinstance(enc_fas, str) and enc_fas.strip():
                        # 2FAS 密码保护的备份：用请求里的 password 解密（返回需要密码 / 密码错误的标记供前端弹框）
                        try:
                            obj = dict(obj)
                            obj["services"] = decrypt_2fas_services(obj, str(d.get("password") or ""))
                        except ValueError as ex:
                            msg = str(ex)
                            if "格式" in msg or "解析" in msg:
                                return self._send(400, {"error": msg})
                            wrong = ("密码" in msg) and bool(str(d.get("password") or ""))
                            return self._send(400, {
                                "error": ("2FAS 备份密码不正确，请重试。" if wrong
                                          else "该 2FAS 备份开启了密码保护，请输入导出时设置的备份密码。"),
                                "code": "2fas_password", "wrong": wrong})
                    parsed_items = parse_2fas_services(obj)
                    if not parsed_items:
                        return self._send(400, {"error": "没有识别到可导入的 TOTP 账号（2FAS 中的 HOTP / Steam 令牌暂不支持）"})
            if not handled and "otpauth://" in text.lower():
                for line in re.split(r"[\r\n]+", text):
                    i = line.lower().find("otpauth://")
                    if i < 0:
                        continue
                    a = parse_otpauth(line[i:].strip())
                    if a and a["Secret"]:
                        parsed_items.append(a)
            elif not handled and text.lstrip().startswith("["):
                try:
                    arr = json.loads(text)
                    if isinstance(arr, list):
                        parsed_items = [x for x in arr if isinstance(x, dict)]
                except Exception:
                    pass
            added = [n for n in (normalize_account(x) for x in parsed_items) if n]
            if not added:
                return self._send(400, {"error": "没有识别到可导入的账号"})
            accounts = load_accounts()
            accounts.extend(added)
            write_accounts(accounts)
            return self._send(200, {"ok": True, "added": len(added),
                                    "accounts": with_codes(accounts)})

        return self._send(404, {"error": "unknown api"})


class _UnixStreamServer(socketserver.TCPServer):
    # Windows 的 Python 没有 AF_UNIX，仅在 Linux/fnOS 上使用；此处的回退只为本地导入不报错
    address_family = getattr(socket, "AF_UNIX", socket.AF_INET)
    allow_reuse_address = True

    def server_bind(self):
        self.socket.bind(self.server_address)
        self.server_name = "unix-socket"
        self.server_port = 0

    def get_request(self):
        request, _addr = self.socket.accept()
        return request, ("unix", 0)


class UnixSocketServer(socketserver.ThreadingMixIn, _UnixStreamServer):
    daemon_threads = True


def main():
    if SOCKET_MODE:
        if not hasattr(socket, "AF_UNIX"):
            print("当前 Python 不支持 AF_UNIX，无法以网关模式启动", flush=True)
            sys.exit(1)
        try:
            os.unlink(GATEWAY_SOCKET)
        except OSError:
            pass
        parent = os.path.dirname(GATEWAY_SOCKET)
        if parent:
            os.makedirs(parent, exist_ok=True)
        httpd = UnixSocketServer(GATEWAY_SOCKET, Handler)
        try:
            os.chmod(GATEWAY_SOCKET, 0o660)
        except OSError:
            pass
        print("OTP Lite gateway listening on %s (prefix %s)" % (GATEWAY_SOCKET, GATEWAY_PREFIX), flush=True)
    else:
        port = int(os.environ.get("OTP_PORT", "8765"))
        httpd = ThreadingHTTPServer(("127.0.0.1", port), Handler)
        print("OTP Lite standalone listening on 127.0.0.1:%d (emulate_gateway=%s)" % (port, GATEWAY_MODE), flush=True)
    try:
        httpd.serve_forever(poll_interval=0.5)
    except KeyboardInterrupt:
        pass
    finally:
        httpd.server_close()
        if SOCKET_MODE:
            try:
                os.unlink(GATEWAY_SOCKET)
            except OSError:
                pass


if __name__ == "__main__":
    main()

