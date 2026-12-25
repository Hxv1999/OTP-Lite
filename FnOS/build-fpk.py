#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""OTP Lite 飞牛 fnOS 原生应用打包脚本（.fpk）。

用法：
  python build-fpk.py                                   # 用 PATH / FNPACK 指定的 fnpack 打包
  python build-fpk.py --fnpack C:/fd_build/fnpack-1.3.4.exe            # 指定 fnpack（已导入证书则自动签名）
  python build-fpk.py --fnpack ... --key developer.key --cert developer.crt  # 显式指定证书签名

版本说明：
  fnOS 应用中心版本号规范为 x.y.z-N（如 0.1.2-6），fnpack 1.3.x 起只接受 x.y.z 或 x.y.z-N；
  打包前请把 manifest 的 version 与 server.py / app.js / index.html 中的版本号保持一致。

脚本做的事：
  1) 清理 __pycache__ / *.pyc，统一文本文件为 LF 行尾，校验 PNG 图标头；
  2) 从 manifest 读取 appname / version，移除旧的 checksum 行（由 fnpack 计算）；
  3) 以 fnpack build 打包（产物 <appname>.fpk）；fnpack 1.3.x 默认用已导入的开发者证书签名；
  4) 校验包内 manifest.checksum == md5(app.tgz)、关键文件齐全；若为签名包则校验 META-INF 签名三件套；
  5) 复制为 FnOS/<appname>_<version>.fpk，删除中间产物。

fnpack 下载：
  https://static2.fnnas.com/fnpack/fnpack-1.3.4-windows-amd64   （签名必需 1.3.x；1.2.1 不支持证书签名）
  签名材料由用户自备：fnpack cert import -key developer.key -crt developer.crt
"""
import argparse
import hashlib
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tarfile

HERE = os.path.dirname(os.path.abspath(__file__))
BINARY_EXT = (".png", ".jpg", ".jpeg", ".gif", ".webp", ".ico", ".fpk", ".pyc", ".gz", ".tgz", ".zip")


def normalize():
    removed = 0
    for root, dirs, files in os.walk(HERE):
        if "__pycache__" in dirs:
            shutil.rmtree(os.path.join(root, "__pycache__"))
            dirs.remove("__pycache__")
            removed += 1
        for name in files:
            full = os.path.join(root, name)
            if name.endswith(".pyc"):
                os.remove(full)
                removed += 1
                continue
            if name.lower().endswith(BINARY_EXT):
                continue
            data = open(full, "rb").read()
            if b"\r\n" in data:
                open(full, "wb").write(data.replace(b"\r\n", b"\n"))
    # PNG 图标完整性
    for rel in ("ICON.PNG", "ICON_256.PNG", "app/ui/images/icon_64.png",
                "app/ui/images/icon_128.png", "app/ui/images/icon_256.png"):
        full = os.path.join(HERE, rel)
        if not os.path.isfile(full):
            raise RuntimeError("缺少图标: " + rel)
        if open(full, "rb").read(8) != b"\x89PNG\r\n\x1a\n":
            raise RuntimeError("图标文件损坏: " + rel)
    # 必需文件
    for rel in ("manifest", "cmd/main", "config/privilege", "config/resource",
                "app/ui/config", "app/server/server.py", "app/server/otpcrypto.py",
                "app/server/static/index.html", "app/server/static/app.js",
                "app/server/static/style.css", "app/server/static/vendor/jsQR.min.js",
                "app/server/static/vendor/qrcode.js"):
        if not os.path.isfile(os.path.join(HERE, rel)):
            raise RuntimeError("缺少关键文件: " + rel)
    if removed:
        print("已清理临时文件 %d 项" % removed)


def read_manifest():
    path = os.path.join(HERE, "manifest")
    text = open(path, "r", encoding="utf-8").read()
    # 旧 checksum 由 fnpack 重新计算，先移除避免打包进过期值
    cleaned = re.sub(r"(?m)^checksum\s*=.*\n?", "", text).rstrip("\n") + "\n"
    if cleaned != text:
        open(path, "w", encoding="utf-8", newline="\n").write(cleaned)
    appname = re.search(r"(?m)^appname\s*=\s*(\S+)", cleaned).group(1)
    version = re.search(r"(?m)^version\s*=\s*(\S+)", cleaned).group(1)
    return appname, version


def verify(fpk_path, expected_version):
    with tarfile.open(fpk_path, "r:gz") as tar:
        names = tar.getnames()
        manifest = tar.extractfile("manifest").read().decode("utf-8")
        app_tgz = tar.extractfile("app.tgz").read()
        signed = "META-INF/signature.json" in names
        sig_sha = b""
        if signed:
            for need in ("META-INF/signature.json", "META-INF/developer.crt", "META-INF/checksums.json"):
                if need not in names:
                    raise RuntimeError("签名包缺少: " + need)
            sig = json.loads(tar.extractfile("META-INF/signature.json").read().decode("utf-8"))
            if sig.get("algorithm") != "RSA-SHA256" or not sig.get("signature"):
                raise RuntimeError("签名信息异常: " + json.dumps(sig, ensure_ascii=False))
            sums = json.loads(tar.extractfile("META-INF/checksums.json").read().decode("utf-8"))
            files = {f["path"]: f["sha256"] for f in sums.get("files", [])}
            if files.get("app.tgz") != hashlib.sha256(app_tgz).hexdigest():
                raise RuntimeError("META-INF/checksums.json 中 app.tgz 的 sha256 不匹配")
            sig_sha = sig.get("certificate_sha256", "")
    m = re.search(r"(?m)^checksum\s*=\s*([0-9a-f]{32})\s*$", manifest)
    actual = hashlib.md5(app_tgz).hexdigest()
    if not m or m.group(1) != actual:
        raise RuntimeError("manifest.checksum 与 app.tgz 的 md5 不一致")
    version = re.search(r"(?m)^version\s*=\s*(\S+)", manifest).group(1)
    if version != expected_version:
        raise RuntimeError("版本不一致: %s != %s" % (version, expected_version))
    for need in ("app.tgz", "cmd/main", "cmd/apply_open_mode", "config/privilege",
                 "config/resource", "ICON.PNG", "ICON_256.PNG", "manifest"):
        if need not in names:
            raise RuntimeError("包内缺少: " + need)
    # app.tgz 内应包含 server/ ui/ config/
    with tarfile.open(fileobj=io.BytesIO(app_tgz), mode="r:gz") as inner:
        inner_names = set(inner.getnames())
    for need in ("server/server.py", "server/otpcrypto.py", "server/static/index.html",
                 "server/static/app.js", "server/static/style.css", "ui/config",
                 "config/privilege", "config/resource"):
        if need not in inner_names:
            raise RuntimeError("app.tgz 内缺少: " + need)
    return actual, len(app_tgz), len(names), signed, sig_sha


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--fnpack", default=os.environ.get("FNPACK") or shutil.which("fnpack") or "fnpack")
    ap.add_argument("--key", default=os.environ.get("FNPACK_KEY", ""))
    ap.add_argument("--cert", default=os.environ.get("FNPACK_CERT", ""))
    args = ap.parse_args()
    if bool(args.key) != bool(args.cert):
        raise SystemExit("签名需要同时提供 --key 与 --cert")

    normalize()
    appname, version = read_manifest()
    built = os.path.join(HERE, appname + ".fpk")
    if os.path.isfile(built):
        os.remove(built)
    cmd = [args.fnpack, "build", "--directory", HERE]
    if args.key:
        cmd += ["--key", args.key, "--cert", args.cert]
    print("正在打包 %s v%s%s ..." % (appname, version, "（指定证书签名）" if args.key else "（fnpack 1.3.x 已导入证书时自动签名）"))
    proc = subprocess.run(cmd, cwd=HERE, capture_output=True, text=True,
                          encoding="utf-8", errors="replace")
    out_text = ((proc.stdout or "") + (proc.stderr or "")).strip()
    if out_text:
        print(out_text)
    if proc.returncode != 0 or not os.path.isfile(built):
        raise SystemExit("打包失败")

    md5, size_tgz, count, signed, sig_sha = verify(built, version)
    out = os.path.join(HERE, "%s_%s.fpk" % (appname, version))
    shutil.copy2(built, out)
    os.remove(built)
    print("校验通过：checksum=%s (app.tgz %d 字节，外层 %d 个条目)" % (md5, size_tgz, count))
    if signed:
        print("签名校验：已签名（RSA-SHA256，证书指纹 SHA256: %s）" % sig_sha.upper())
    else:
        print("签名校验：未签名（本地调试包，不能上架；请用 fnpack 1.3.x 并导入开发者证书）")
    print("完成：%s（%d 字节）" % (out, os.path.getsize(out)))


if __name__ == "__main__":
    main()
