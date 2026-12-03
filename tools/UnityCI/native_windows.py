"""识别 Windows 决斗库的构建输入，并检查、暂存或安装已经验过的候选产物。"""

import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import struct
import subprocess


# 路径都相对 Git 根，供云端检出和本地验证共用。
ROOT = Path(__file__).resolve().parents[2]
# C++ 的编译入口、配置真源和固定回归录像所在目录。
CORE = "RevGame_Client/RevGameCore"
# Unity 与 Windows 服务端共同使用的 DLL 路径。对应 .meta 由工程保管。
PLUGIN = "RevGame_Client/UnityProject/RevGame.Unity/Assets/Plugins/RevGameCore/x86_64/RevGameCore.dll"
# 生成器输出的协议头由下方回执校验，避开将生成物误算作真源。
HEADER = f"{CORE}/Include/DuelProtocol.Generated.h"
# Unity 和服务端直接编译同一份托管配置，必须和头文件一起更新。
MANAGED = "RevGame_Client/UnityProject/RevGame.Unity/Assets/GameScripts/Pvp/Duel/DuelConfig.Generated.cs"
# 构建回执独立于 Unity 资产目录，记录本次二进制及生成文件的内容摘要。
RECEIPT = f"{CORE}/WindowsBuild.json"
# 经过验收的附件按原文件名传递，安装端只接受这一份显式清单。
PRODUCTS = (PLUGIN, HEADER, MANAGED)
# 目前数据生成器还从围棋配置表读取权威选角时限。
INPUTS = (
    f"{CORE}/CMakeLists.txt", f"{CORE}/Source", f"{CORE}/Include", f"{CORE}/Config", f"{CORE}/Tests",
    "RevGame_Client/配置表/九路围棋配置.xlsx",
)


def git(*arguments):
    """从固定工作树取 Git 原始字节，避免命令行编码改变含中文的文件名。"""
    return subprocess.check_output(["git", *arguments], cwd=ROOT)


def input_digest():
    """按 Git 树的路径、文件模式和 blob 摘要计算真源指纹。新增和删除同样会改变输入。"""
    records = git("ls-tree", "-r", "-z", "HEAD", "--", *INPUTS).split(b"\0")
    native_inputs = [row for row in records if row and not row.endswith(b"\t" + HEADER.encode("utf-8"))]
    return hashlib.sha256(b"RevGame Windows x64 1\0" + b"\0".join(native_inputs)).hexdigest()


def file_digest(file):
    """生成文本按 LF 计算摘要，DLL 按二进制精确验收。"""
    data = file.read_bytes()
    if file.suffix in (".h", ".cs"):
        data = data.replace(b"\r\n", b"\n")
    return hashlib.sha256(data).hexdigest()


def verify_pe(dll):
    """确认产物具有 Windows x64 PE DLL 头，防止把其它架构或 CMake 导入库放入 Unity。"""
    with dll.open("rb") as file:
        dos = file.read(64)
        if len(dos) == 64 and dos[:2] == b"MZ":
            file.seek(struct.unpack_from("<I", dos, 60)[0])
            header = file.read(24)
            if (len(header) == 24 and header[:6] == b"PE\x00\x00\x64\x86"
                    and struct.unpack_from("<H", header, 22)[0] & 0x2000):
                return
    raise ValueError("RevGameCore 产物必须是 Windows x64 DLL。")


def validate(receipt, directory=None):
    """比较当前 Git 真源和回执，逐项校验工程文件或下载的候选文件。"""
    data = json.loads(receipt.read_text(encoding="utf-8"))
    if (data["version"] != 1 or data["inputSha256"] != input_digest()
            or re.fullmatch(r"[0-9a-f]{40}", data["sourceCommit"]) is None
            or re.fullmatch(r"[0-9a-f]{8}", data["replayFingerprint"]) is None
            or set(data["files"]) != set(PRODUCTS)):
        raise ValueError("决斗库构建回执与当前源码不匹配。")
    for product in PRODUCTS:
        file = directory / Path(product).name if directory else ROOT / product
        if file_digest(file) != data["files"][product]:
            raise ValueError(f"决斗库文件摘要不匹配：{product}")
        if product == PLUGIN:
            verify_pe(file)
    return data


def probe(executable):
    """让编译出的原生测试执行真实录像，提取其逐帧滚动指纹。"""
    run = subprocess.run([str(executable.resolve())], check=True, capture_output=True, text=True, encoding="utf-8")
    match = re.search(r"^RevGameCore replay fingerprint: ([0-9a-f]{8})$", run.stdout, re.MULTILINE)
    if not match:
        raise ValueError("没有取得原生回归的录像指纹。")
    print(run.stdout, end="")
    return match[1]


def stage(directory, dll, executable):
    """暂存已经生成的两端配置和新 DLL，写入同一批产物的回执。"""
    fingerprint = probe(executable)
    directory.mkdir()
    for product in PRODUCTS:
        source = dll if product == PLUGIN else ROOT / product
        shutil.copyfile(source, directory / Path(product).name)
    data = {"version": 1, "sourceCommit": git("rev-parse", "HEAD").decode().strip(),
            "inputSha256": input_digest(), "replayFingerprint": fingerprint,
            "files": {product: file_digest(directory / Path(product).name) for product in PRODUCTS}}
    receipt = directory / Path(RECEIPT).name
    receipt.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    validate(receipt, directory)


def install(directory, linux_replay):
    """跨 Windows 和 Linux 对同一录像验收后，替换 DLL、两份配置和回执。"""
    receipt = directory / Path(RECEIPT).name
    candidate = validate(receipt, directory)
    if candidate["replayFingerprint"] != linux_replay.read_text(encoding="utf-8-sig").strip():
        raise ValueError("Windows 与 Linux 的决斗录像指纹不同。")
    for product in (*PRODUCTS, RECEIPT):
        shutil.copyfile(directory / Path(product).name, ROOT / product)
    validate(ROOT / RECEIPT)
    print(f"录像对账通过：{candidate['replayFingerprint']}")


def main():
    """供工作流按阶段执行检测、指纹提取、暂存和安装。异常时保留主分支原有文件。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("scan", "check", "replay", "stage", "install"))
    parser.add_argument("paths", nargs="*", type=Path)
    args = parser.parse_args()
    if args.action == "scan":
        try:
            validate(ROOT / RECEIPT)
            needed = "false"
            print("Windows 决斗库与源码指纹一致。")
        except (OSError, ValueError, KeyError, TypeError) as error:
            needed = "true"
            print(f"Windows 决斗库需要刷新：{error}")
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as out:
            out.write(f"needed={needed}\n")
    elif args.action == "check":
        try:
            validate(ROOT / RECEIPT)
        except (OSError, ValueError, KeyError, TypeError) as error:
            raise SystemExit(f"请等待 Windows 决斗库自动同步完成：{error}") from error
    elif args.action == "replay":
        executable, output = args.paths
        output.write_text(probe(executable) + "\n", encoding="utf-8")
    elif args.action == "stage":
        stage(*args.paths)
    else:
        install(*args.paths)


if __name__ == "__main__":
    main()
