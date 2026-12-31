"""暂存和核对 Android 两个 ABI 与 WebGL 的同版决斗库，独立保留 Windows 回执。"""

import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil
import struct

import native_windows


# 既有游戏插件的目录和文件名不变，它们由 Unity 的 .meta 声明目标平台。
ASSETS = "RevGame_Client/UnityProject/RevGame.Unity/Assets"
# 三份成品的工程路径和 CI 候选文件名一一对齐，两个 Android 归档分别放在各自目录。
PRODUCTS = {
    f"{ASSETS}/Plugins/Android/libs/arm64-v8a/libRevGameCore.so": "arm64-v8a/libRevGameCore.so",
    f"{ASSETS}/Plugins/Android/libs/armeabi-v7a/libRevGameCore.so": "armeabi-v7a/libRevGameCore.so",
    f"{ASSETS}/Plugins/RevGameCore/WebGL/libRevGameCore.a": "WebGL/libRevGameCore.a",
}
# 客户端附加平台的回执随 Windows DLL 原子回写，Unity 资产目录不读取该回执。
RECEIPT = f"{native_windows.CORE}/ClientBuild.json"
# 安装流程、WebGL 工具和 OS 之间共用的构建工作流都影响候选身份。
BUILD_INPUTS = (
    f"{native_windows.CORE}/BuildWebGL.py",
    ".github/workflows/revgame-native-windows.yml",
    "tools/UnityCI/native_clients.py",
)
# Android 64 和 32 位共享库在当前项目都使用 16 KiB 的 ELF LOAD 对齐。
PAGE_ALIGNMENT = 0x4000


def input_digest():
    """按当前 Git 真源和构建方式生成平台库指纹，不读取待同步的旧二进制。"""
    records = native_windows.git("ls-tree", "-r", "-z", "HEAD", "--", *BUILD_INPUTS)
    source = native_windows.input_digest().encode("ascii")
    return hashlib.sha256(b"RevGame Native Clients 1\0" + source + b"\0" + records).hexdigest()


def verify_android(file, bits, machine):
    """拒绝错误 ABI、无可加载段、错误 ELF 类型和未按 16 KiB 对齐的共享库。"""
    data = file.read_bytes()
    # ELF64 与 ELF32 有不同的程序头字段位置。只接受原项目所用的小端动态库。
    expected = ((b"\x7fELF", 2 if bits == 64 else 1, 1), (3, machine))
    if len(data) < 64 or (struct.unpack_from("<4sBB", data), struct.unpack_from("<HH", data, 16)) != expected:
        raise ValueError(f"Android 决斗库的 ELF 类型或架构不符：{file}")
    header = "<IIQQQQQQ" if bits == 64 else "<IIIIIIII"
    offset = struct.unpack_from("<Q" if bits == 64 else "<I", data, 32 if bits == 64 else 28)[0]
    stride, count = struct.unpack_from("<HH", data, 54 if bits == 64 else 42)
    if stride != struct.calcsize(header) or count == 0 or offset + stride * count > len(data):
        raise ValueError(f"Android 决斗库的 ELF 程序头不可读：{file}")
    # 同时核对内存地址和磁盘偏移的模数，避免只有 p_align 声称使用大页。
    loads = [entry for entry in struct.iter_unpack(header, data[offset:offset + stride * count]) if entry[0] == 1]
    disk, address = (2, 3) if bits == 64 else (1, 2)
    if not loads or any(segment[-1] < PAGE_ALIGNMENT or
                        (segment[address] - segment[disk]) % PAGE_ALIGNMENT != 0 for segment in loads):
        raise ValueError(f"Android 决斗库的可加载段没有 16 KiB 对齐：{file}")


def verify_wasm_archive(file):
    """只接受实际装有 wasm32 目标文件的静态归档，完整链接和重演由构建 job 执行。"""
    data = file.read_bytes()
    if not data.startswith(b"!<arch>\n") or b"\x00asm\x01\x00\x00\x00" not in data:
        raise ValueError(f"WebGL 决斗库缺少 wasm32 目标文件：{file}")


def identify(files):
    """逐个按目标平台 ABI 核对三份成品，并返回可复查的原始文件摘要。"""
    arm64, arm32, webgl = (files[product] for product in PRODUCTS)
    verify_android(arm64, 64, 183)
    verify_android(arm32, 32, 40)
    verify_wasm_archive(webgl)
    return {product: native_windows.file_digest(path) for product, path in files.items()}


def stage(folder, wasm_replay):
    """对候选目录里三份库生成回执，记录本次实际 wasm32 回放的指纹。"""
    receipt = folder / Path(RECEIPT).name
    replay = wasm_replay.read_text(encoding="utf-8-sig").strip()
    if not re.fullmatch(r"[0-9a-f]{8}", replay):
        raise ValueError("WebGL 构建回放指纹无效")
    files = identify({product: folder / candidate for product, candidate in PRODUCTS.items()})
    data = {"version": 1, "sourceCommit": native_windows.git("rev-parse", "HEAD").decode().strip(),
            "inputSha256": input_digest(), "replayFingerprint": replay, "files": files}
    receipt.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")


def validate(directory=None, windows=None):
    """按主分支真源、文件摘要和 Windows 回放记录校验候选或在库文件。"""
    root = native_windows.ROOT
    receipt = directory / Path(RECEIPT).name if directory else root / RECEIPT
    files = {p: directory / candidate if directory else root / p for p, candidate in PRODUCTS.items()}
    data = json.loads(receipt.read_text(encoding="utf-8"))
    # 写回前 Windows 候选还在临时目录，正式放行时则读取同一 Git 树内的 Windows 回执。
    if windows is None:
        windows = native_windows.validate(root / native_windows.RECEIPT)
    if (data["version"] != 1 or data["inputSha256"] != input_digest()
            or data["sourceCommit"] != windows["sourceCommit"]
            or data["replayFingerprint"] != windows["replayFingerprint"]):
        raise ValueError("Android 或 WebGL 决斗库的真源、源码提交或 wasm 回放指纹不一致")
    if data["files"] != identify(files):
        raise ValueError("Android 或 WebGL 决斗库文件与回执不符")
    return data


def install(directory, windows_directory):
    """在当前 main 上重新验证三份候选和 Windows 回执，以原路径交付插件。"""
    root = native_windows.ROOT
    windows = native_windows.validate(windows_directory / Path(native_windows.RECEIPT).name, windows_directory)
    validate(directory, windows)
    for product, candidate in PRODUCTS.items():
        shutil.copyfile(directory / candidate, root / product)
    shutil.copyfile(directory / Path(RECEIPT).name, root / RECEIPT)
    validate(windows=windows)


def main():
    """供流水线生成候选回执、原子提交前安装和正式出包前验收。"""
    parser = argparse.ArgumentParser(description=__doc__)
    stages = parser.add_subparsers(dest="action", required=True)
    stages.add_parser("check", help="核对仓库中的三份成品与 Windows 回执")
    stage_parser = stages.add_parser("stage", help="在候选目录生成回执")
    stage_parser.add_argument("directory", type=Path)
    stage_parser.add_argument("wasm_replay", type=Path)
    install_parser = stages.add_parser("install", help="核对当前源码并写入候选")
    install_parser.add_argument("directory", type=Path)
    install_parser.add_argument("windows_directory", type=Path)
    args = parser.parse_args()
    try:
        if args.action == "stage":
            stage(args.directory, args.wasm_replay)
        elif args.action == "install":
            install(args.directory, args.windows_directory)
        else:
            validate()
        print("Android ARM64、ARMv7 及 WebGL 决斗库与本轮构建记录一致。")
    except (OSError, ValueError, KeyError, TypeError) as error:
        raise SystemExit(f"决斗客户端原生库尚未同步：{error}") from error


if __name__ == "__main__":
    main()
