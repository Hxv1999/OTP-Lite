#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""OTP Lite 核心算法（纯 Python 标准库，与 Windows WPF 版完全兼容）。

包含：
  - OTPENC01 加密容器：AES-256-CBC(PKCS7) + HMAC-SHA256 + PBKDF2-HMAC-SHA1
  - TOTP（RFC 6238）：SHA-1 / SHA-256 / SHA-512，6/8 位，自定义周期
  - otpauth:// 解析与生成
"""
import base64
import hashlib
import hmac
import json
import os
import struct
import time
from urllib.parse import quote, unquote, urlsplit, parse_qsl

MAGIC = b"OTPENC01"
ITERATIONS = 120000
ALPHABET = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"

# ---------------- AES-256（FIPS-197）纯 Python 实现 ----------------
_SBOX = [
    0x63,0x7c,0x77,0x7b,0xf2,0x6b,0x6f,0xc5,0x30,0x01,0x67,0x2b,0xfe,0xd7,0xab,0x76,
    0xca,0x82,0xc9,0x7d,0xfa,0x59,0x47,0xf0,0xad,0xd4,0xa2,0xaf,0x9c,0xa4,0x72,0xc0,
    0xb7,0xfd,0x93,0x26,0x36,0x3f,0xf7,0xcc,0x34,0xa5,0xe5,0xf1,0x71,0xd8,0x31,0x15,
    0x04,0xc7,0x23,0xc3,0x18,0x96,0x05,0x9a,0x07,0x12,0x80,0xe2,0xeb,0x27,0xb2,0x75,
    0x09,0x83,0x2c,0x1a,0x1b,0x6e,0x5a,0xa0,0x52,0x3b,0xd6,0xb3,0x29,0xe3,0x2f,0x84,
    0x53,0xd1,0x00,0xed,0x20,0xfc,0xb1,0x5b,0x6a,0xcb,0xbe,0x39,0x4a,0x4c,0x58,0xcf,
    0xd0,0xef,0xaa,0xfb,0x43,0x4d,0x33,0x85,0x45,0xf9,0x02,0x7f,0x50,0x3c,0x9f,0xa8,
    0x51,0xa3,0x40,0x8f,0x92,0x9d,0x38,0xf5,0xbc,0xb6,0xda,0x21,0x10,0xff,0xf3,0xd2,
    0xcd,0x0c,0x13,0xec,0x5f,0x97,0x44,0x17,0xc4,0xa7,0x7e,0x3d,0x64,0x5d,0x19,0x73,
    0x60,0x81,0x4f,0xdc,0x22,0x2a,0x90,0x88,0x46,0xee,0xb8,0x14,0xde,0x5e,0x0b,0xdb,
    0xe0,0x32,0x3a,0x0a,0x49,0x06,0x24,0x5c,0xc2,0xd3,0xac,0x62,0x91,0x95,0xe4,0x79,
    0xe7,0xc8,0x37,0x6d,0x8d,0xd5,0x4e,0xa9,0x6c,0x56,0xf4,0xea,0x65,0x7a,0xae,0x08,
    0xba,0x78,0x25,0x2e,0x1c,0xa6,0xb4,0xc6,0xe8,0xdd,0x74,0x1f,0x4b,0xbd,0x8b,0x8a,
    0x70,0x3e,0xb5,0x66,0x48,0x03,0xf6,0x0e,0x61,0x35,0x57,0xb9,0x86,0xc1,0x1d,0x9e,
    0xe1,0xf8,0x98,0x11,0x69,0xd9,0x8e,0x94,0x9b,0x1e,0x87,0xe9,0xce,0x55,0x28,0xdf,
    0x8c,0xa1,0x89,0x0d,0xbf,0xe6,0x42,0x68,0x41,0x99,0x2d,0x0f,0xb0,0x54,0xbb,0x16,
]
_INV_SBOX = [0] * 256
for _i, _v in enumerate(_SBOX):
    _INV_SBOX[_v] = _i
_RCON = [0x01,0x02,0x04,0x08,0x10,0x20,0x40,0x80,0x1b,0x36]


def _xtime(a):
    return ((a << 1) ^ 0x1b) & 0xff if a & 0x80 else (a << 1) & 0xff


def _expand_key(key, nk=8, nr=14):
    w = [list(key[i * 4:i * 4 + 4]) for i in range(nk)]
    for i in range(nk, 4 * (nr + 1)):
        temp = list(w[i - 1])
        if i % nk == 0:
            temp = [_SBOX[temp[1]], _SBOX[temp[2]], _SBOX[temp[3]], _SBOX[temp[0]]]
            temp[0] ^= _RCON[i // nk - 1]
        elif nk > 6 and i % nk == 4:
            temp = [_SBOX[b] for b in temp]
        w.append([w[i - nk][j] ^ temp[j] for j in range(4)])
    return w


def _add_round_key(s, w, r):
    for c in range(4):
        for r_idx in range(4):
            s[r_idx + 4 * c] ^= w[4 * r + c][r_idx]


def _encrypt_block(block, w, nr=14):
    s = list(block)
    _add_round_key(s, w, 0)
    for rnd in range(1, nr + 1):
        s = [_SBOX[b] for b in s]
        # ShiftRows（列主序：行 r 的列 c 索引为 r + 4c）
        s = [
            s[0], s[5], s[10], s[15],
            s[4], s[9], s[14], s[3],
            s[8], s[13], s[2], s[7],
            s[12], s[1], s[6], s[11],
        ]
        if rnd < nr:
            for c in range(4):
                i = 4 * c
                a0, a1, a2, a3 = s[i], s[i+1], s[i+2], s[i+3]
                t = a0 ^ a1 ^ a2 ^ a3
                s[i]   = a0 ^ t ^ _xtime(a0 ^ a1)
                s[i+1] = a1 ^ t ^ _xtime(a1 ^ a2)
                s[i+2] = a2 ^ t ^ _xtime(a2 ^ a3)
                s[i+3] = a3 ^ t ^ _xtime(a3 ^ a0)
        _add_round_key(s, w, rnd)
    return bytes(s)


def _gmul(a, b):
    """GF(2^8) 乘法（AES 域，模 x^8+x^4+x^3+x+1）。"""
    res = 0
    for _ in range(8):
        if b & 1:
            res ^= a
        a = _xtime(a)
        b >>= 1
    return res & 0xff


def _inv_mix_column(s, i):
    a0, a1, a2, a3 = s[i], s[i+1], s[i+2], s[i+3]
    s[i]   = _gmul(a0, 14) ^ _gmul(a1, 11) ^ _gmul(a2, 13) ^ _gmul(a3, 9)
    s[i+1] = _gmul(a0, 9)  ^ _gmul(a1, 14) ^ _gmul(a2, 11) ^ _gmul(a3, 13)
    s[i+2] = _gmul(a0, 13) ^ _gmul(a1, 9)  ^ _gmul(a2, 14) ^ _gmul(a3, 11)
    s[i+3] = _gmul(a0, 11) ^ _gmul(a1, 13) ^ _gmul(a2, 9)  ^ _gmul(a3, 14)


def _decrypt_block(block, w, nr=14):
    s = list(block)
    _add_round_key(s, w, nr)
    for rnd in range(nr - 1, -1, -1):
        # InvShiftRows
        s = [
            s[0], s[13], s[10], s[7],
            s[4], s[1], s[14], s[11],
            s[8], s[5], s[2], s[15],
            s[12], s[9], s[6], s[3],
        ]
        s = [_INV_SBOX[b] for b in s]
        _add_round_key(s, w, rnd)
        if rnd > 0:
            for c in range(4):
                _inv_mix_column(s, 4 * c)
    return bytes(s)


def aes_256_cbc_encrypt(key, iv, data):
    if len(key) != 32 or len(iv) != 16:
        raise ValueError("AES-256 需要 32 字节密钥与 16 字节 IV")
    pad = 16 - (len(data) % 16)
    data = data + bytes([pad]) * pad
    w = _expand_key(key)
    out = bytearray()
    prev = iv
    for i in range(0, len(data), 16):
        blk = bytes(data[i + j] ^ prev[j] for j in range(16))
        enc = _encrypt_block(blk, w)
        out.extend(enc)
        prev = enc
    return bytes(out)


def aes_256_cbc_decrypt(key, iv, data):
    if len(key) != 32 or len(iv) != 16 or len(data) % 16:
        raise ValueError("密文长度不合法")
    w = _expand_key(key)
    out = bytearray()
    prev = iv
    for i in range(0, len(data), 16):
        blk = data[i:i + 16]
        dec = _decrypt_block(blk, w)
        out.extend(bytes(dec[j] ^ prev[j] for j in range(16)))
        prev = blk
    pad = out[-1]
    if pad < 1 or pad > 16 or out[-pad:] != bytes([pad]) * pad:
        raise ValueError("PKCS7 填充不合法")
    return bytes(out[:-pad])


# ---------------- AES-256-GCM（2FAS 加密备份用，纯 Python） ----------------
_TWOFAS_ITERS = 10000
_TWOFAS_SALT_LEN = 256
_TWOFAS_IV_LEN = 12
_TWOFAS_TAG_LEN = 16


def _gf_mul128(x, y):
    """GF(2^128) 乘法（GCM 域，模 x^128+x^7+x^2+x+1），按位算法，输入输出为大端整数。"""
    z = 0
    v = y
    for i in range(128):
        if (x >> (127 - i)) & 1:
            z ^= v
        if v & 1:
            v = (v >> 1) ^ (0xE1 << 120)
        else:
            v >>= 1
    return z


def _aes256_gcm_decrypt(key, iv, cipher, tag):
    """AES-256-GCM 解密并校验 16 字节标签（无 AAD）。标签不符抛 ValueError。"""
    if len(key) != 32 or len(iv) != 12 or len(tag) != 16:
        raise ValueError("GCM 参数长度不合法")
    w = _expand_key(key)
    h = int.from_bytes(_encrypt_block(bytes(16), w), "big")
    j0 = iv + b"\x00\x00\x00\x01"
    # CTR 模式：计数器从 inc32(J0) 开始逐块递增
    ctr = bytearray(j0)
    out = bytearray()
    for i in range(0, len(cipher), 16):
        c = ((ctr[15] + 1) & 0xff)
        carry = c == 0
        ctr[15] = c
        if carry:
            c2 = ((ctr[14] + 1) & 0xff)
            ctr[14] = c2
            if c2 == 0:
                c3 = ((ctr[13] + 1) & 0xff)
                ctr[13] = c3
                if c3 == 0:
                    ctr[12] = (ctr[12] + 1) & 0xff
        ks = _encrypt_block(bytes(ctr), w)
        chunk = cipher[i:i + 16]
        out.extend(bytes(chunk[j] ^ ks[j] for j in range(len(chunk))))
    # GHASH：AAD 为空（长度块前 8 字节为 0），随后是密文比特长度
    x = 0
    for i in range(0, len(cipher), 16):
        blk = cipher[i:i + 16].ljust(16, b"\x00")
        x = _gf_mul128(x ^ int.from_bytes(blk, "big"), h)
    len_blk = (len(cipher) * 8).to_bytes(16, "big")
    x = _gf_mul128(x ^ int.from_bytes(len_blk, "big"), h)
    calc = (x ^ int.from_bytes(_encrypt_block(j0, w), "big")).to_bytes(16, "big")
    if not hmac.compare_digest(calc, tag):
        raise ValueError("GCM 认证失败")
    return bytes(out)


def decrypt_2fas_services(obj, password):
    """解密 2FAS 密码保护的备份（servicesEncrypted），返回 services 列表。

    2FAS 导出格式：base64(密文 ‖ 16 字节 GCM 标签) : base64(256 字节盐) : base64(12 字节 IV)，
    密钥为 PBKDF2-HMAC-SHA256(密码, 盐, 10000 轮, 32 字节)，AES-256-GCM。
    密码错误 / 备份损坏抛 ValueError。
    """
    enc = obj.get("servicesEncrypted") if isinstance(obj, dict) else None
    if not isinstance(enc, str) or not enc.strip():
        raise ValueError("不是加密的 2FAS 备份")
    parts = enc.strip().split(":")
    if len(parts) < 3:
        raise ValueError("2FAS 加密备份格式不正确")

    def _b64(s):
        s = s.strip()
        if any(c not in "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/=" for c in s):
            raise ValueError("bad base64")
        s += "=" * (-len(s) % 4)
        return base64.b64decode(s, validate=True)

    try:
        payload = _b64(parts[0])
        salt = _b64(parts[1])
        iv = _b64(parts[2])
    except Exception:
        raise ValueError("2FAS 加密备份格式不正确")
    if (len(payload) <= _TWOFAS_TAG_LEN or len(salt) != _TWOFAS_SALT_LEN
            or len(iv) != _TWOFAS_IV_LEN):
        raise ValueError("2FAS 加密备份格式不正确")
    cipher, tag = payload[:-_TWOFAS_TAG_LEN], payload[-_TWOFAS_TAG_LEN:]
    key = hashlib.pbkdf2_hmac("sha256", (password or "").encode("utf-8"), salt,
                              _TWOFAS_ITERS, 32)
    try:
        plain = _aes256_gcm_decrypt(key, iv, cipher, tag)
    except ValueError:
        raise ValueError("2FAS 备份密码不正确")
    try:
        data = json.loads(plain.decode("utf-8-sig"))
    except Exception:
        raise ValueError("2FAS 加密数据无法解析")
    if isinstance(data, dict):
        data = data.get("services")
    return data if isinstance(data, list) else []


# ---------------- Windows CryptoBox 兼容容器 ----------------
def encrypt_blob(plain, pwd):
    """输出与 Windows Core.cs CryptoBox.Encrypt 逐字节兼容的 OTPENC01 容器。"""
    salt = os.urandom(16)
    iv = os.urandom(16)
    key = hashlib.pbkdf2_hmac("sha1", pwd.encode("utf-8"), salt, ITERATIONS, 64)
    ck, mk = key[:32], key[32:]
    enc = aes_256_cbc_encrypt(ck, iv, plain.encode("utf-8"))
    mac = hmac.new(mk, iv + enc, hashlib.sha256).digest()
    return MAGIC + struct.pack("<I", ITERATIONS) + salt + iv + mac + enc


def decrypt_blob(blob, pwd):
    head = len(MAGIC) + 4 + 16 + 16 + 32
    if not blob or len(blob) < head or blob[:8] != MAGIC:
        raise ValueError("不是 OTP Lite 的数据文件")
    it = struct.unpack_from("<I", blob, 8)[0]
    if it < 1000 or it > 2000000:
        raise ValueError("数据文件已损坏")
    salt = blob[12:28]
    iv = blob[28:44]
    mac = blob[44:76]
    enc = blob[head:]
    key = hashlib.pbkdf2_hmac("sha1", pwd.encode("utf-8"), salt, it, 64)
    ck, mk = key[:32], key[32:]
    calc = hmac.new(mk, iv + enc, hashlib.sha256).digest()
    if not hmac.compare_digest(calc, mac):
        raise ValueError("密码不正确，或数据文件被改动过")
    return aes_256_cbc_decrypt(ck, iv, enc).decode("utf-8")


# ---------------- TOTP（RFC 6238） ----------------
def base32_decode(s):
    if not s:
        raise ValueError("密钥为空")
    clean = "".join(c for c in str(s).upper() if c not in " \t\r\n-_=")
    if not clean:
        raise ValueError("密钥为空")
    bits = 0
    val = 0
    out = bytearray()
    for c in clean:
        idx = ALPHABET.find(c)
        if idx < 0:
            raise ValueError("密钥含非法字符：" + c)
        val = (val << 5) | idx
        bits += 5
        if bits >= 8:
            bits -= 8
            out.append((val >> bits) & 0xff)
            val &= (1 << bits) - 1
    if not out:
        raise ValueError("密钥长度不足")
    return bytes(out)


def totp(secret, algo="SHA-1", digits=6, period=30, unix_seconds=None):
    period = int(period) if int(period) > 0 else 30
    digits = int(digits) if int(digits) > 0 else 6
    when = int(time.time()) if unix_seconds is None else int(unix_seconds)
    counter = when // period
    msg = struct.pack(">Q", counter)
    a = (algo or "SHA-1").upper().replace("-", "")
    digestmod = {"SHA256": hashlib.sha256, "SHA512": hashlib.sha512}.get(a, hashlib.sha1)
    h = hmac.new(base32_decode(secret), msg, digestmod).digest()
    off = h[-1] & 0x0f
    code_num = struct.unpack(">I", h[off:off + 4])[0] & 0x7fffffff
    return str(code_num % (10 ** digits)).zfill(digits)


def random_secret():
    return "".join(ALPHABET[b % 32] for b in os.urandom(20))


def parse_otpauth(uri):
    if not uri or not uri.strip().lower().startswith("otpauth://"):
        return None
    try:
        u = urlsplit(uri.strip())
        label = unquote(u.path.lstrip("/"))
        q = dict(parse_qsl(u.query, keep_blank_values=True))
        issuer = q.get("issuer", "")
        name = label
        if ":" in label:
            parts = label.split(":", 1)
            if not issuer:
                issuer = parts[0].strip()
            name = parts[1].strip()
        algo = (q.get("algorithm") or "SHA1").upper().replace("-", "")
        algo = {"SHA256": "SHA-256", "SHA512": "SHA-512"}.get(algo, "SHA-1")
        try:
            digits = int(q.get("digits") or 6)
        except ValueError:
            digits = 6
        try:
            period = int(q.get("period") or 30)
        except ValueError:
            period = 30
        digits = digits if digits > 0 else 6
        period = period if period > 0 else 30
        return {
            "Name": name or issuer or "未命名",
            "Secret": (q.get("secret") or "").replace(" ", ""),
            "Algo": algo,
            "Digits": digits,
            "Period": period,
            "Note": issuer,
        }
    except Exception:
        return None


def parse_2fas_services(obj):
    """把 2FAS 明文备份（.2fas）对象里的 services 转成 OTP Lite 账号列表。

    2FAS 字段：name / secret / otp{account, issuer, tokenType, algorithm, digits, period, link}。
    仅支持 TOTP（HOTP / Steam 令牌跳过）。返回空列表表示没有可导入项。
    """
    out = []
    services = obj.get("services") if isinstance(obj, dict) else None
    if not isinstance(services, list):
        return out
    for svc in services:
        if not isinstance(svc, dict):
            continue
        otp = svc.get("otp") if isinstance(svc.get("otp"), dict) else {}
        token_type = str(otp.get("tokenType") or "TOTP").upper()
        if token_type != "TOTP":
            continue
        secret = str(svc.get("secret") or "").replace(" ", "").strip().upper()
        if not secret:
            continue
        try:
            base32_decode(secret)
        except Exception:
            continue
        name = str(svc.get("name") or "").strip()
        issuer = str(otp.get("issuer") or "").strip()
        account = str(otp.get("account") or "").strip()
        # 2FAS 的 otp.account 有时为空（如从链接导入时），从 link 的 label 回退
        link = str(otp.get("link") or "").strip()
        if link.lower().startswith("otpauth://"):
            parsed = parse_otpauth(link)
            if parsed:
                pname = parsed.get("Name") or ""
                if not name and pname and pname != "未命名":
                    name = pname
                if not account and pname and pname != "未命名":
                    account = pname
                if not issuer and parsed.get("Note"):
                    issuer = parsed.get("Note")
        if not name:
            name = issuer or account or "未命名"
        algo = str(otp.get("algorithm") or "SHA1").upper().replace("-", "")
        algo = {"SHA256": "SHA-256", "SHA512": "SHA-512"}.get(algo, "SHA-1")
        try:
            digits = int(otp.get("digits") or 6)
        except (TypeError, ValueError):
            digits = 6
        try:
            period = int(otp.get("period") or 30)
        except (TypeError, ValueError):
            period = 30
        if digits not in (6, 8):
            digits = 6
        if period <= 0:
            period = 30
        note_parts = []
        if issuer and issuer != name and issuer != account:
            note_parts.append(issuer)
        if account and account != name and account != issuer:
            note_parts.append(account)
        out.append({
            "Name": name,
            "Secret": secret,
            "Algo": algo,
            "Digits": digits,
            "Period": period,
            "Note": " · ".join(note_parts),
        })
    return out


def otpauth_url(a):
    name = a.get("Name") or "OTP"
    note = a.get("Note") or ""
    label = quote((note + ":" + name) if note else name, safe="")
    algo = (a.get("Algo") or "SHA-1").upper().replace("-", "")
    return ("otpauth://totp/" + label
            + "?secret=" + quote(str(a.get("Secret") or ""), safe="")
            + "&issuer=" + quote(note, safe="")
            + "&algorithm=" + algo
            + "&digits=" + str(int(a.get("Digits") or 6))
            + "&period=" + str(int(a.get("Period") or 30)))
