"""把同轮已验收的客户端和服务端产物整理成一份 Release，并回读远端附件摘要。"""

import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
from zipfile import ZIP_DEFLATED, ZipFile

from native_windows import PLUGIN, RECEIPT, ROOT


# 与共用 GameCI 工作流的 Unity 构建目标一一对应。
TARGETS = {"windows": "StandaloneWindows64", "android": "Android", "webgl": "WebGL"}
# GitHub Releases 要求单个附件小于 2 GiB。
MAX_ASSET_SIZE = 2 * 1024**3


def sha256(path):
    """流式摘要文件，避免把大包全读进内存。"""
    with path.open("rb") as file:
        return hashlib.file_digest(file, "sha256").hexdigest()


def require_files(root, *names):
    """检查包入口和构建报告确实存在且非空。"""
    for name in names:
        path = root / name
        if not path.is_file() or path.stat().st_size == 0:
            raise ValueError(f"{root.name} 缺少 {name}")


def zip_folder(root, destination):
    """在压缩包根保持玩家原有启动结构，兼容 UTF-8 路径及大文件。"""
    with ZipFile(destination, "x", ZIP_DEFLATED, compresslevel=3) as archive:
        for file in sorted(root.rglob("*")):
            if file.is_symlink():
                raise ValueError(f"出包产物不允许链接：{file}")
            if file.is_file():
                archive.write(file, file.relative_to(root).as_posix())


def check_windows_zip(destination):
    """回读实际下载包，拒绝构建备份和跨平台资源，按 ZIP 目录统计压缩占用。"""
    prefix = "RevGame_Data/StreamingAssets/"
    resources = 0
    others = 0
    with ZipFile(destination) as archive:
        archive.getinfo(prefix + "PC/BuildManifest.json")
        for entry in archive.infolist():
            name = entry.filename
            if "_backupthisfolder_butdontshipitwithyourgame" in name.casefold():
                raise ValueError(f"Windows ZIP 混入调试备份 {name}")
            if name.casefold().startswith(("revgame_data/streamingassets/android/", "revgame_data/streamingassets/webgl/")):
                raise ValueError(f"Windows ZIP 混入非目标平台资源 {name}")
            if name.startswith(prefix + "PC/"):
                resources += entry.compress_size
            else:
                others += entry.compress_size
    if os.environ.get("GITHUB_STEP_SUMMARY"):
        with Path(os.environ["GITHUB_STEP_SUMMARY"]).open("a", encoding="utf-8") as summary:
            print(f"\n**{destination.name}** 共 {destination.stat().st_size / 2**20:.2f} MiB，"
                  f"PC 资源 {resources / 2**20:.2f} MiB，其余文件 {others / 2**20:.2f} MiB，另含 ZIP 目录开销。", file=summary)


def require_core(binary, expected):
    """核对下载的 Windows 客户端或服务端确实带上同一提交的 DLL。"""
    if sha256(binary) != expected:
        raise ValueError(f"Windows 包的决斗内核与当前提交不一致：{binary}")


def client_asset(artifacts, output, sha, platform, test, dll_hash, mode=None, arch=""):
    """检查 IL2CPP 构建报告和包型。Android 上传 APK，其它客户端保留成品目录结构。"""
    flavor = "test" if test else "release"
    suffix = "-" + mode if mode else ""
    artifact = artifacts / f"RevGame-gameci-{platform}{arch}{suffix}{'-test' if test else ''}-il2cpp-{sha}"
    require_files(artifact, "rev-build.json")
    report = json.loads((artifact / "rev-build.json").read_text(encoding="utf-8-sig"))
    automation = test or platform == "webgl"
    if (report["result"] != "Succeeded" or report["errors"] != 0 or report["target"] != TARGETS[platform]
            or report["backend"] != "IL2CPP" or report["development"] is not False
            or report["automation"] is not automation or report["frameTiming"] is not test
            or re.fullmatch(r"[0-9a-fA-F]{32}", report["buildId"]) is None):
        raise ValueError(f"{artifact.name} 的平台、正式或测试身份与构建回执不符。")

    if mode and (report.get("packageMode") != mode or
                 (mode == "Lite" and not re.fullmatch("[0-9a-f]{64}", report.get("resourceVersion") or ""))):
        raise ValueError("客户端资源包型或分包版本与构建回执不匹配")
    # 只有原生 Player 按 Full/Lite 分类。总出包需把代码身份同对应附件一起交给复验者。
    baseline = report.get("revPatch")
    if mode and (not isinstance(baseline, dict) or baseline.get("source") != sha or baseline.get("resourceSchema") != 2
                 or baseline.get("platform") != ("PC" if platform == "windows" else "Android")
                 or baseline.get("channel") != ("preview" if test else "release")
                 or baseline.get("resourceVersion") != report.get("resourceVersion")
                 or any(not re.fullmatch("[0-9a-f]{64}", baseline.get(field) or "")
                        for field in ("host", "contract", "codeVersion", "resourceVersion", "sha256", "aotSha256"))):
        raise ValueError(f"{artifact.name} 的 RevPatch 版本与本次出包不符")
    name = f"RevGame-{platform}-{flavor}{suffix}"
    if platform == "android":
        destination = output / (name + arch + ".apk")
        require_files(artifact, destination.name)
        shutil.copyfile(artifact / destination.name, destination)
    else:
        if platform == "windows":
            core = "RevGame_Data/Plugins/x86_64/RevGameCore.dll"
            require_files(artifact, "RevGame.exe", "GameAssembly.dll", core)
            require_core(artifact / core, dll_hash)
        else:
            require_files(artifact, "RevGame/index.html", "RevGame/StreamingAssets/WebGL/BuildManifest.json")
        destination = output / (name + ".zip")
        zip_folder(artifact, destination)
        if platform == "windows":
            check_windows_zip(destination)

    return {"name": destination.name, "platform": platform, "kind": flavor,
            "packageMode": mode, "resourceVersion": report.get("resourceVersion"), "revPatch": baseline,
            "buildId": report["buildId"], "unityVersion": report["unityVersion"]}


def server_assets(artifacts, output, sha, dll_hash):
    """整理服务端矩阵的两个验收产物，Linux 保留原归档和可执行位。"""
    windows = artifacts / f"RevGame-Server-win-x64-{sha}"
    linux = artifacts / f"RevGame-Server-linux-x64-{sha}"
    require_files(windows, "Main.exe", "Fantasy.config", "Hotfix.dll", "RevGameCore.dll")
    require_core(windows / "RevGameCore.dll", dll_hash)
    zip_folder(windows, output / "RevGame-Server-win-x64.zip")
    linux_name = "RevGame-Server-linux-x64.tar.gz"
    require_files(linux, linux_name)
    shutil.copyfile(linux / linux_name, output / linux_name)
    return [{"name": "RevGame-Server-win-x64.zip", "platform": "win-x64", "kind": "server"},
            {"name": linux_name, "platform": "linux-x64", "kind": "server"}]


def prepare(artifacts, output, sha, run_url, native, package_mode=None):
    """准备所选包型、附件摘要和人可读的 Release 说明。任一缺失时，后续无发布权限操作。"""
    if re.fullmatch(r"[0-9a-f]{40}", sha) is None:
        raise ValueError("总发布需要使用本轮的完整提交 SHA。")
    output.mkdir()
    dll_hash = native["files"][PLUGIN]
    modes = ["Full", "Lite"] if package_mode == "Both" else [package_mode]
    packages = [client_asset(artifacts, output, sha, platform, test, dll_hash, mode, arch)
                for platform in TARGETS for test in (False, True)
                for arch in (("-64bit", "-32bit") if platform == "android" else ("",))
                for mode in ([None] if platform == "webgl" else modes)]
    if package_mode:
        # 各平台有独立资源与宿主，同一提交的纯 C# 方法签名和字节码却必须完全相同。
        bases = [package["revPatch"] for package in packages if package["packageMode"]]
        if len({(item["contract"], item["codeVersion"], item["aotSha256"]) for item in bases}) != 1:
            raise ValueError("原生平台的 RevPatch 方法契约、逻辑版本或 AOT 代码不一致")
        for target in ("PC", "Android"):
            if len({(item["host"], item["resourceVersion"]) for item in bases if item["platform"] == target}) != 1:
                raise ValueError(f"{target} 的测试包、正式包或资源包型使用了不同的基础版本")
    packages.extend(server_assets(artifacts, output, sha, dll_hash))
    # 单文件网桥只允许带上已验收的 EXE，避免将其他构建输出一起公开。
    bridge = artifacts / "RevGame-LAN-Bridge-win-x64"
    require_files(bridge, "RevGameLanBridge.exe")
    if set(bridge.iterdir()) != {bridge / "RevGameLanBridge.exe"}:
        raise ValueError("局域网桥产物包含非预期文件")
    destination = output / (bridge.name + ".zip")
    zip_folder(bridge, destination)
    packages.append({"name": destination.name, "platform": "win-x64", "kind": "lan-bridge"})
    for package in packages:
        file = output / package["name"]
        size = file.stat().st_size
        if not 0 < size < MAX_ASSET_SIZE:
            raise ValueError(f"附件为空或超出 Releases 单文件限制：{file.name}")
        package.update(sizeBytes=size, sha256=sha256(file))
    manifest = {"sourceCommit": sha, "runUrl": run_url, "nativeWindows": native, "packages": packages}
    metadata = output / "release-manifest.json"
    metadata.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    checksums = [f"{package['sha256']}  {package['name']}" for package in packages]
    checksums.append(f"{sha256(metadata)}  {metadata.name}")
    (output / "SHA256SUMS.txt").write_text("\n".join(checksums) + "\n", encoding="utf-8", newline="\n")
    notes = [f"源码提交 `{sha}`", "", f"[本轮构建与验收]({run_url})", "",
             "| 下载附件 | 包型 | Unity Build ID |", "| --- | --- | --- |"]
    kinds = {"release": "正式包", "test": "测试包", "server": "自包含服务端", "lan-bridge": "WebGL 局域网桥"}
    notes.extend(f"| `{package['name']}` | {kinds[package['kind']]} | {package.get('buildId', '不适用')} |"
                 for package in packages)
    if package_mode:
        notes.extend(["", "Full 内置全部资源，适合离线安装。Lite 内置大厅、主线与远征第一章，第二至六章可在设置下载，备战时自动预取下一章。",
                      "Windows 请解压到有写权限的目录，可选资源存放在游戏目录的 HotUpdate/PC 下。"])
    notes.extend(["", "Windows 客户端解压后运行 RevGame.exe。",
                  "Android 请按手机运行的系统位数选择 APK。32 位系统选 32bit（ARMv7），64 位系统选 64bit（ARM64）。即使处理器支持 64 位，运行 32 位系统也要选 32bit。普通玩家请选择 release，test 仅供测试。",
                  "WebGL 解压后从 HTTP 静态服务启动 RevGame/index.html。",
                  "网页局域网联机请解压 RevGame-LAN-Bridge-win-x64.zip，在同网一台 Windows 电脑上运行 RevGameLanBridge.exe，保持窗口打开，按提示打开网页链接。",
                  "服务端解压后，在目录中运行 Main.exe --m Release --pid 1 或 ./Main --m Release --pid 1。",
                  "下载后可使用 SHA256SUMS.txt 核对文件。", ""])
    (output / "release-notes.md").write_text("\n".join(notes), encoding="utf-8")


def verify_remote(output, uploaded):
    """在公开前回读所有附件的摘要和大小。缺失、额外或未上传完的文件会阻断公开。"""
    expected = {file.name: (file.stat().st_size, "sha256:" + sha256(file))
                for file in output.iterdir() if file.name != "release-notes.md"}
    remote = json.loads(uploaded.read_text(encoding="utf-8"))
    actual = {file["name"]: (file["size"], file["digest"]) for file in remote if file["state"] == "uploaded"}
    if actual != expected or len(remote) != len(expected):
        raise ValueError("GitHub Release 附件集合、大小或 SHA-256 与本轮验收不一致。")


def main():
    """通过 Actions 环境绑定本轮提交，命令只操作明确指定的下载及输出目录。"""
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="action", required=True)
    packaging = commands.add_parser("prepare")
    packaging.add_argument("--package-mode", choices=("Full", "Lite", "Both"))
    packaging.add_argument("artifacts", type=Path)
    packaging.add_argument("output", type=Path)
    verifying = commands.add_parser("verify")
    verifying.add_argument("output", type=Path)
    verifying.add_argument("uploaded", type=Path)
    args = parser.parse_args()
    if args.action == "prepare":
        repo_url = f"{os.environ['GITHUB_SERVER_URL']}/{os.environ['GITHUB_REPOSITORY']}"
        run_url = f"{repo_url}/actions/runs/{os.environ['GITHUB_RUN_ID']}"
        native = json.loads((ROOT / RECEIPT).read_text(encoding="utf-8"))
        prepare(args.artifacts, args.output, os.environ["GITHUB_SHA"], run_url, native, args.package_mode)
    else:
        verify_remote(args.output, args.uploaded)


if __name__ == "__main__":
    main()
