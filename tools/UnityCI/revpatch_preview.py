"""从指定私网地址提供只读签名补丁。没有远程构建、任意路径下载、文件上传或游戏控制端口。"""
import argparse
import hashlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import ipaddress
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import threading
import time

import revpatch


# 与测试包 PreviewUrl 使用同一私网范围，不对公网地址通配监听。
NETWORKS = tuple(ipaddress.ip_network(network) for network in (
    "127.0.0.0/8", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16"))
# 下载文件只由平台和程序内部的摘要决定。用户不能通过查询串重定向到工程文件。
RESOURCE = re.compile(r"/(PC|Android)/(updates/preview/latest\.json|patches/[0-9a-f]{64}\.rvp)")
# 断点只接受从一个指定字节读到结尾，匹配 RevPatchTransfer 的请求。
RANGE = re.compile(r"bytes=([0-9]{1,9})-")


def read_windows_key():
    """只解密当前 Windows 用户的预览私钥。明文只通过 stdin 发给本次签名进程。"""
    if sys.platform != "win32":
        raise RuntimeError("非 Windows 机器请指定仓库之外的 --key-file")
    import ctypes
    from ctypes import wintypes

    class Blob(ctypes.Structure):
        """DPAPI 的长度与指针由调用方保管，返回缓冲区须交给 LocalFree。"""
        _fields_ = [("length", wintypes.DWORD), ("data", ctypes.c_void_p)]

    key = Path(os.environ["LOCALAPPDATA"]) / "Revolution" / "RevPatch" / "Yokino337088.RevGame" / "preview.dpapi"
    if not key.is_file() or not 0 < key.stat().st_size < 65536:
        raise ValueError("未找到本用户的预览签名身份，请指定配套的 --key-file，不要使用正式发布私钥")
    raw = key.read_bytes()
    buffer = ctypes.create_string_buffer(raw)
    source = Blob(len(raw), ctypes.addressof(buffer))
    result = Blob()
    if not ctypes.windll.crypt32.CryptUnprotectData(
            ctypes.byref(source), None, None, None, None, 1, ctypes.byref(result)):
        raise ctypes.WinError()
    try:
        return ctypes.string_at(result.data, result.length)
    finally:
        ctypes.memset(result.data, 0, result.length)
        ctypes.windll.kernel32.LocalFree(ctypes.c_void_p(result.data))


class Directory(ThreadingHTTPServer):
    """每次启动只服务一个平台的临时目录，Ctrl+C 后释放套接字和本次全部临时文件。"""
    # 退出时等待已接收的下载完成，避免 Windows 仍持有文件。
    daemon_threads = False
    # 在请求解析前限制慢速连接占用的线程数。
    request_queue_size = 8

    def __init__(self, ip, port, platform, root):
        """地址必须通过签发工具的私网规则，绝不自动调整防火墙。"""
        # CI 在回环地址由系统分配空闲端口。用户启动仍须明确非零端口并提前验签。
        if ip != "127.0.0.1" or port != 0:
            revpatch.preview_origin(f"http://{ip}:{port}")
        self.platform = platform
        self.root = root.resolve()
        self.slots = threading.BoundedSemaphore(8)
        super().__init__((ip, port), Files)

    def verify_request(self, request, client_address):
        """公网来源和超出并发上限的连接在建立处理线程前拒绝。"""
        peer = ipaddress.ip_address(client_address[0])
        request.settimeout(10)
        return any(peer in net for net in NETWORKS) and self.slots.acquire(blocking=False)

    def process_request_thread(self, request, client_address):
        """无论客户端主动取消、超时或正常读取都归还一个并发槽。"""
        try:
            super().process_request_thread(request, client_address)
        finally:
            self.slots.release()


class Files(BaseHTTPRequestHandler):
    """下载器只接受 GET 和 HEAD，禁止重定向、目录索引和非摘要文件。"""

    def do_GET(self):
        """按实际文件长度返回 200、206 或 416。读取同一份内存快照，不跨发布批次拼接内容。"""
        match = RESOURCE.fullmatch(self.path)
        if not match or match[1] != self.server.platform:
            self.send_error(404)
            return
        path = self.server.root / match[1] / match[2]
        try:
            if (not path.is_file() or path.resolve() != path or path.stat().st_size > revpatch.MAX_ENVELOPE):
                self.send_error(404)
                return
            raw = path.read_bytes()
        except OSError:
            self.send_error(503)
            return
        offset = 0
        supplied = self.headers.get("Range")
        if supplied is not None:
            item = RANGE.fullmatch(supplied)
            if not item or int(item[1]) >= len(raw):
                self.send_response(416)
                self.send_header("Content-Range", "bytes */" + str(len(raw)))
                self.end_headers()
                return
            offset = int(item[1])
        self.send_response(206 if supplied else 200)
        self.send_header("Content-Type", "application/json" if path.suffix == ".json" else "application/octet-stream")
        self.send_header("Cache-Control", "no-store")
        self.send_header("Accept-Ranges", "bytes")
        self.send_header("Content-Length", str(len(raw) - offset))
        if supplied:
            self.send_header("Content-Range", f"bytes {offset}-{len(raw)-1}/{len(raw)}")
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(raw[offset:])

    def do_HEAD(self):
        """只返回与同一次 GET 一致的元信息。"""
        self.do_GET()


def fingerprint():
    """只观察独立纯规则目录，其他文件变动仍需从正常交付链生成新客户端。"""
    root = revpatch.release.REPO / revpatch.RULES
    digest = hashlib.sha256()
    for path in sorted(root.rglob("*.cs")):
        digest.update(path.relative_to(root).as_posix().encode())
        digest.update(hashlib.sha256(path.read_bytes()).digest())
    return digest.hexdigest()


def build(args, origin, output):
    """在服务线程之外编译并签名。编译失败保留上一份完整索引，不向客户端发布半成品。"""
    command = [sys.executable, "-B", str(Path(revpatch.__file__).resolve()), "lan", "--platform", args.platform,
               "--origin", origin, "--out", str(output), "--key-file", str(args.key_file or "-"),
               "--notes", args.notes]
    if args.key_file:
        subprocess.run(command, check=True, stdin=subprocess.DEVNULL)
    else:
        subprocess.run(command, check=True, input=read_windows_key())


def serve(args):
    """先构建再开启服务。按保存事件合并编译，服务器端不提供任何可触发构建的 HTTP 接口。"""
    origin = revpatch.preview_origin(f"http://{args.host}:{args.port}")
    with tempfile.TemporaryDirectory(prefix="RevPatchPreview-") as folder:
        output = Path(folder)
        last = fingerprint()
        build(args, origin, output)
        with Directory(args.host, args.port, args.platform, output) as server:
            thread = threading.Thread(target=server.serve_forever, name="RevPatchPreview", daemon=True)
            thread.start()
            print(f"请在{args.platform}测试包空闲大厅执行 热更新/快速预览 {args.host} {args.port}", flush=True)
            print("保存规则后自动编译，按 Ctrl+C 停止本次预览。", flush=True)
            try:
                while True:
                    time.sleep(1)
                    try:
                        current = fingerprint()
                        if current == last:
                            continue
                        time.sleep(.35)
                        if fingerprint() != current:
                            continue
                        last = current
                        build(args, origin, output)
                    except (OSError, ValueError, subprocess.CalledProcessError) as error:
                        print("本次未发布，请修正后重新保存。", error, file=sys.stderr)
            except KeyboardInterrupt:
                print("停止预览。")
            finally:
                server.shutdown()
                thread.join()


def main():
    """默认只绑定回环。手机预览由开发者明确选择电脑的同网 IPv4，不收集设备信息。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--platform", choices=("PC", "Android"), required=True)
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--notes", default="局域网预览，仅替换本次编译的游戏规则。")
    parser.add_argument("--key-file", type=Path, help="仓库外的独立 LAN 私钥 PEM。Windows 默认使用当前用户的 DPAPI 预览密钥")
    serve(parser.parse_args())


if __name__ == "__main__":
    main()
