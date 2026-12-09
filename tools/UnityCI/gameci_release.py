"""准备 GameCI 云端检出，并复用 RevGame 的正式包字节验收。"""

import argparse
import json
import os
import re
import shutil
from pathlib import Path

import release


# 隔离目录和 StreamingAssets 在同一检出盘，且位于 Unity 的 Assets 之外。
STASH = release.PROJECT.parent / ".revgame-gameci-streaming"
# 记录启动 Unity 前的目标包摘要，供最终验包认领本次检出的输入。
INVENTORY_NAME = ".prebuilt-ab.json"
# GameCI 入口与项目资源构建脚本使用同一个程序集，沿用它对 Revolution.Editor 的显式引用。
ENTRY = release.PROJECT / "Assets/Editor/RevGame/ResourceBuild/RevGameGameCiRelease.cs"
# 本轮生成的密钥库由 GameCI 放在项目根目录。
KEYSTORE = release.PROJECT / "revgame-gameci-release.keystore"
# 临时脚本在正式出包和预热检出中使用同一个导入身份。
ENTRY_GUID = "232dc2162f4b4fcfa502fa5ea0ec9c9b"
# 网页复用云端 Runner 的 WebGL 工具链，原本的本地正式出包入口仍有自己的目标表。
GAMECI_TARGETS = {**release.TARGETS, "webgl": ("WebGL", "WebGL", "WebGL")}
# Android 使用同时支持 16 KiB 页的 Unity Player 和 IL2CPP；各目标保留自己的导入版本。
ANDROID_EDITOR = ("2022.3.62f3", "96770f904ca7")
DEFAULT_EDITOR = ("2022.3.15f1", "b58023a2b463")
# Burst 1.8.21 补齐 ARM64 AOT 库的 16 KiB 对齐。只在 Android 云端检出固定这一版本。
ANDROID_BURST_VERSION = "1.8.21"
ANDROID_PACKAGE_FILES = ("manifest.json", "packages-lock.json")


def editor_release(build_target):
    """返回导入和最终 BuildReport 必须使用的同一编辑器版本与修订。"""
    return ANDROID_EDITOR if build_target == "Android" else DEFAULT_EDITOR


def require_checkout():
    """限定路径改动发生在 Actions 传入的本轮工作区。"""
    workspace = os.environ.get("GITHUB_WORKSPACE")
    if os.environ.get("GITHUB_ACTIONS") != "true" or not workspace or Path(workspace).resolve() != release.REPO:
        raise ValueError("请在 RevGame 的 GitHub Actions 检出中执行。")


def streaming_root():
    """校验资源根和暂存位置均为本次工作区中的真实路径。"""
    streaming = release.PROJECT / "Assets/StreamingAssets"
    if streaming.resolve() != streaming or not streaming.is_dir() or release.is_link(streaming):
        raise ValueError("StreamingAssets 必须是本轮检出的真实目录。")
    if STASH.resolve() != STASH or STASH.parent != release.PROJECT.parent or (
        (STASH.exists() or STASH.is_symlink()) and (not STASH.is_dir() or release.is_link(STASH))
    ):
        raise ValueError("本次 StreamingAssets 暂存路径异常。")
    return streaming


def pin_android_burst():
    """仅提升已经由项目依赖的 registry Burst，备份 Unity 将读写的两个文件。"""
    packages = release.PROJECT / "Packages"
    manifest, lock = (packages / name for name in ANDROID_PACKAGE_FILES)
    before = json.loads(lock.read_text(encoding="utf-8"))["dependencies"].get("com.unity.burst", {})
    if before.get("source") != "registry":
        raise ValueError("Android 构建需要当前已锁定的 registry Burst 依赖。")
    data = json.loads(manifest.read_text(encoding="utf-8"))
    for path in (manifest, lock):
        shutil.copyfile(path, STASH / f"android-{path.name}")
    data["dependencies"]["com.unity.burst"] = ANDROID_BURST_VERSION
    manifest.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def prepare(build_target, platform):
    """验收检出里的目标 AB，记录摘要，再隔离其它平台并安装本次 Editor 入口。"""
    streaming = streaming_root()
    selected = streaming / platform
    if not selected.is_dir() or release.is_link(selected):
        raise ValueError(f"缺少目标 AB 目录 {platform}。")
    entry_meta = ENTRY.with_suffix(".cs.meta")
    if any(path.exists() or path.is_symlink() for path in (ENTRY, entry_meta, KEYSTORE)):
        raise ValueError("GameCI 临时入口或密钥库路径已经存在。")
    expected = release.bundle_inventory(streaming, build_target, platform)
    STASH.mkdir(exist_ok=False)
    if build_target == "Android":
        pin_android_burst()
    for item in sorted(streaming.iterdir()):
        folder = release.platform_entry(item.name)
        if folder in release.PLATFORM_FOLDERS and folder != platform.casefold():
            saved = STASH / item.name
            if release.is_link(item) or item.resolve().parent != streaming or saved.resolve().parent != STASH:
                raise ValueError(f"非目标 StreamingAssets 路径异常 {item.name}。")
            item.rename(saved)
    release.assert_selected_streaming(streaming, platform)
    with (STASH / INVENTORY_NAME).open("x", encoding="utf-8") as receipt:
        json.dump({"target": build_target, "files": expected}, receipt)
    print(f"本轮直接使用检出中的 {platform} AB，已核对 {len(expected)} 个清单文件。")
    version = release.PROJECT / "ProjectSettings/ProjectVersion.txt"
    editor, revision = editor_release(build_target)
    version.write_text(f"m_EditorVersion: {editor}\nm_EditorVersionWithRevision: {editor} ({revision})\n",
                       encoding="utf-8")
    shutil.copyfile(Path(__file__).with_name(ENTRY.name), ENTRY)
    entry_meta.write_text(f"fileFormatVersion: 2\nguid: {ENTRY_GUID}\n", encoding="utf-8")


def restore():
    """归还其它平台资源和 .meta，并清除本轮验包回执、临时入口与签名文件。"""
    streaming = streaming_root()
    if not STASH.is_dir():
        return
    KEYSTORE.unlink(missing_ok=True)
    ENTRY.unlink(missing_ok=True)
    ENTRY.with_suffix(".cs.meta").unlink(missing_ok=True)
    (STASH / INVENTORY_NAME).unlink(missing_ok=True)
    for name in ANDROID_PACKAGE_FILES:
        backup = STASH / f"android-{name}"
        if backup.is_file():
            backup.replace(release.PROJECT / "Packages" / name)
    for item in sorted(STASH.iterdir()):
        destination = streaming / item.name
        if (release.platform_entry(item.name) not in release.PLATFORM_FOLDERS or release.is_link(item)
                or item.resolve().parent != STASH or destination.resolve().parent != streaming
                or destination.exists() or destination.is_symlink()):
            raise ValueError(f"无法安全恢复 {item.name}，原资源保留在 {STASH}。")
        item.rename(destination)
    STASH.rmdir()


def verify(target, build_target, platform, test_package=False):
    """核验本轮 BuildReport、实际资源和原生库，同时检查 Android 成品的应用身份与签名。"""
    streaming = streaming_root()
    release.assert_selected_streaming(streaming, platform)
    receipt = json.loads((STASH / INVENTORY_NAME).read_text(encoding="utf-8"))
    expected = receipt["files"]
    if receipt["target"] != build_target or release.bundle_inventory(streaming, build_target, platform) != expected:
        raise ValueError("目标 AB 在 Player 构建期间发生变化，请检查本次出包检出。")
    output = release.REPO / "build" / build_target
    report = json.loads((output / "rev-build.json").read_text(encoding="utf-8-sig"))
    # WebGL 正式包也编入按需页内桥，其他正式 Player 沿用自己的发布配置。
    automation = test_package or target == "webgl"
    if (report["result"] != "Succeeded" or report["errors"] != 0 or report["backend"] != "IL2CPP"
            or report["target"] != build_target or report["unityVersion"] != editor_release(build_target)[0]
            or report["development"] or report["automation"] != automation or report["frameTiming"] != test_package):
        raise ValueError("Unity BuildReport 与本轮 IL2CPP 包的测试能力配置不匹配。")
    product_name = "围棋大作战test" if test_package else "围棋大作战"
    if target == "windows":
        release.check_windows(output, expected)
        if test_package:
            # Windows 独立 Player 的 app.info 第二行是 Unity 写入成品的实际产品名。
            identity = (output / "RevGame_Data/app.info").read_text(encoding="utf-8-sig").splitlines()
            if identity[1:2] != [product_name]:
                raise ValueError("Windows Player 的实际产品名与测试包配置不符。")
    elif target == "webgl":
        release.check_webgl(output / "RevGame", expected, product_name)
        index = (output / "RevGame/index.html").read_text(encoding="utf-8-sig")
        if '<meta name="revgame-automation" content="available">' not in index:
            raise ValueError("WebGL 入口缺少生成独立 Pages 测试页的模板标记。")
    else:
        # 检查实际解析进入 Player 的 Burst 版本，防止复用旧 AOT 构建缓存。
        lock = json.loads((release.PROJECT / "Packages/packages-lock.json").read_text(encoding="utf-8"))
        if lock["dependencies"]["com.unity.burst"]["version"] != ANDROID_BURST_VERSION:
            raise ValueError("Android Player 未解析到本次要求的 Burst 版本。")
        apk = output / "RevGame.apk"
        release.check_android(apk, expected)
        sdk = os.environ.get("ANDROID_HOME") or os.environ.get("ANDROID_SDK_ROOT")
        tools = sorted((Path(sdk) / "build-tools").glob("*/apksigner"), reverse=True) if sdk else []
        if not tools:
            raise ValueError("GitHub runner 没有可用于验签的 Android apksigner。")
        # 从最终 APK 读取实际桌面名称和应用 ID，校验构建阶段设置确实进入产物。
        badging = release.run_tool([str(tools[0].with_name("aapt")), "dump", "badging", str(apk)],
                                   "Android APK 应用身份校验", output, 180)
        package = re.search(r"^package: name='([^']+)'", badging, re.MULTILINE)
        label = re.search(r"^application-label:'([^']+)'$", badging, re.MULTILINE)
        application_id = "com.Tangmen.RevGameTest" if test_package else "com.Tangmen.RevGame"
        if not package or not label or (package.group(1), label.group(1)) != (application_id, product_name):
            raise ValueError("Android APK 的应用 ID 或桌面名称与本轮出包配置不符。")
        print(f"Android 应用 {label.group(1)} ({package.group(1)})")
        signature = release.run_tool([str(tools[0]), "verify", "--print-certs", str(apk)],
                                     "Android APK 签名校验", output, 180)
        cert = re.search(r"certificate SHA-256 digest:\s*([0-9a-fA-F]{64})", signature)
        if not cert:
            raise ValueError("Android APK 缺少可核对的签名证书。")
        print(f"签名证书 SHA-256 {cert.group(1)}")
    print(f"{target} IL2CPP 验包通过，核对 {len(expected)} 个 {platform} AB 清单文件。")


def main():
    """从 Actions 运行 prepare、verify 或 restore，错误消息不含凭据。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("operation", choices=("prepare", "verify", "restore"))
    parser.add_argument("--target", choices=GAMECI_TARGETS, required=True)
    parser.add_argument("--test-package", action="store_true", help="按带自动化和帧时采样的测试包验收")
    args = parser.parse_args()
    require_checkout()
    _, build_target, platform = GAMECI_TARGETS[args.target]
    if args.operation == "prepare":
        prepare(build_target, platform)
    elif args.operation == "verify":
        verify(args.target, build_target, platform, args.test_package)
    else:
        restore()


if __name__ == "__main__":
    main()
