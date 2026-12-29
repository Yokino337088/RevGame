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


def install_entry():
    """让编译探针和实际构建使用同一路径、同一程序集及同一 GUID，不调用出包方法。"""
    meta = ENTRY.with_suffix(".cs.meta")
    if any(path.exists() or path.is_symlink() for path in (ENTRY, meta)):
        raise ValueError("GameCI 临时入口或其 .meta 已存在，拒绝覆盖。")
    shutil.copyfile(Path(__file__).with_name(ENTRY.name), ENTRY)
    meta.write_text(f"fileFormatVersion: 2\nguid: {ENTRY_GUID}\n", encoding="utf-8")


def prepare(build_target, platform, offline=False, package_mode="Full", patch_folder=None, test_package=False):
    """先确定原始 AB 和 Lite 缺省范围，再注入补丁信任根，最后完成 Android 离线压缩。"""
    streaming = streaming_root()
    selected = streaming / platform
    if not selected.is_dir() or release.is_link(selected):
        raise ValueError(f"缺少目标 AB 目录 {platform}。")
    entry_meta = ENTRY.with_suffix(".cs.meta")
    if any(path.exists() or path.is_symlink() for path in (ENTRY, entry_meta, KEYSTORE)):
        raise ValueError("GameCI 临时入口或密钥库路径已经存在。")
    expected = release.bundle_inventory(streaming, build_target, platform)
    # 先加载离线工具，检出缺失时不要创建暂存目录或移动其它平台的包。
    if offline and platform == "Android":
        import offline_delivery

    STASH.mkdir(exist_ok=False)
    for item in sorted(streaming.iterdir()):
        folder = release.platform_entry(item.name)
        if folder in release.PLATFORM_FOLDERS and folder != platform.casefold():
            saved = STASH / item.name
            if release.is_link(item) or item.resolve().parent != streaming or saved.resolve().parent != STASH:
                raise ValueError(f"非目标 StreamingAssets 路径异常 {item.name}。")
            item.rename(saved)
    release.assert_selected_streaming(streaming, platform)
    inventory = {"target": build_target, "files": expected, "packageMode": package_mode}
    if package_mode == "Lite":
        import resource_groups
        inventory["originalFiles"] = expected
        expected = resource_groups.stage(streaming, STASH, platform, preview=test_package, patch_folder=patch_folder)
        inventory["files"] = expected
    if patch_folder is not None:
        import revpatch
        inventory["revPatch"] = revpatch.stage_player(patch_folder, STASH, platform, package_mode == "Lite", test_package)
    if offline and platform == "Android":
        delivery = offline_delivery.stage(streaming, STASH, expected)
        if delivery is not None:
            inventory.update(sourceFiles=expected, files=delivery)
    with (STASH / INVENTORY_NAME).open("x", encoding="utf-8") as receipt:
        json.dump(inventory, receipt)
    print(f"已核对检出中的 {platform} AB，共 {len(expected)} 个清单文件。")
    version = release.PROJECT / "ProjectSettings/ProjectVersion.txt"
    version.write_text("m_EditorVersion: 2022.3.15f1\nm_EditorVersionWithRevision: 2022.3.15f1 (b58023a2b463)\n",
                       encoding="utf-8")
    install_entry()


def restore():
    """归还其它平台资源和 .meta，并清除本轮验包回执、临时入口与签名文件。"""
    streaming = streaming_root()
    if not STASH.is_dir():
        return
    KEYSTORE.unlink(missing_ok=True)
    ENTRY.unlink(missing_ok=True)
    ENTRY.with_suffix(".cs.meta").unlink(missing_ok=True)
    if (STASH / "offline").exists():
        import offline_delivery
        offline_delivery.restore(streaming, STASH)
    if (STASH / "lite").exists():
        import resource_groups
        resource_groups.restore(streaming, STASH)
    import revpatch
    revpatch.restore_player(STASH)
    (STASH / INVENTORY_NAME).unlink(missing_ok=True)
    for item in sorted(STASH.iterdir()):
        destination = streaming / item.name
        if (release.platform_entry(item.name) not in release.PLATFORM_FOLDERS or release.is_link(item)
                or item.resolve().parent != STASH or destination.resolve().parent != streaming
                or destination.exists() or destination.is_symlink()):
            raise ValueError(f"无法安全恢复 {item.name}，原资源保留在 {STASH}。")
        item.rename(destination)
    STASH.rmdir()


def android_tools():
    """按数字版本从两个 SDK 环境变量中选出同时具备可执行 aapt、apksigner 的稳定版本。"""
    for key in ("ANDROID_HOME", "ANDROID_SDK_ROOT"):
        sdk = os.environ.get(key)
        if not sdk:
            continue
        candidates = []
        for folder in (Path(sdk) / "build-tools").glob("*"):
            if not re.fullmatch(r"\d+(?:\.\d+)+", folder.name):
                continue
            if all((folder / tool).is_file() and os.access(folder / tool, os.X_OK)
                   for tool in ("aapt", "apksigner")):
                candidates.append(folder)
        if candidates:
            return max(candidates, key=lambda path: tuple(map(int, path.name.split("."))))
    raise ValueError("Android SDK 缺少同版本可执行的 aapt 和 apksigner，请检查 Runner 的 build-tools。")


def verify(target, build_target, platform, test_package=False, *, apk_only=False, arch="64bit"):
    """核验实包与构建回执。仅交付 APK 时只读取回执，供 Runner 完成同样的校验。"""
    streaming = streaming_root()
    release.assert_selected_streaming(streaming, platform)
    receipt = json.loads((STASH / INVENTORY_NAME).read_text(encoding="utf-8"))
    expected = receipt["files"]
    if receipt.get("packageMode") == "Lite":
        if release.bundle_inventory(STASH / "lite", build_target, platform) != receipt["originalFiles"]:
            raise ValueError("精简前原件发生变化")
    if receipt["target"] != build_target or release.bundle_inventory(streaming, build_target, platform) != expected:
        raise ValueError("目标 AB 在 Player 构建期间发生变化，请检查本次出包检出。")
    if "sourceFiles" in receipt:
        if target != "android":
            raise ValueError("离线封装只支持 Android")
        import offline_delivery
        saved_bytes = offline_delivery.verify(streaming, STASH, receipt)
    if "revPatch" in receipt:
        import revpatch
        revpatch.verify_player(STASH, receipt["revPatch"])
        if (receipt["revPatch"]["platform"] != platform
                or receipt["revPatch"]["channel"] != ("preview" if test_package else "release")):
            raise ValueError("RevPatch 基线与当前 Player 平台或发布渠道不一致")
    elif target != "webgl" and os.environ.get("REVGAME_FLAVOR") in ("test", "official"):
        raise ValueError("原生 Player 缺少 RevPatch 基线回执")
    output = release.REPO / "build" / build_target
    report = json.loads((output / "rev-build.json").read_text(encoding="utf-8-sig"))
    if target != "webgl":
        manifest = json.loads((streaming / platform / "BuildManifest.json").read_text(encoding="utf-8-sig"))
        mode = receipt.get("packageMode", "Full")
        if bool(manifest.get("delivery")) != (mode == "Lite"):
            raise ValueError("包型与安装包内置清单不一致")
        # 总出包依赖回执中的包型和资源版本，独立 APK 下载只需在内存中完成检查。
        if not apk_only:
            report.update(packageMode=mode, resourceVersion=manifest.get("delivery", {}).get("version"))
            if "revPatch" in receipt:
                report.update(revPatch=receipt["revPatch"], resourceVersion=receipt["revPatch"]["resourceVersion"])
            (output / "rev-build.json").write_text(json.dumps(report, ensure_ascii=False), encoding="utf-8")
    # 总发布和 Pages 都按 32 位十六进制 Build ID 认领产物，上传前就拦截无效回执。
    build_id = report.get("buildId")
    if not isinstance(build_id, str) or not re.fullmatch(r"[0-9a-fA-F]{32}", build_id):
        raise ValueError("Unity BuildReport 缺少有效的 Build ID，不能上传该 Player。")
    # WebGL 正式包也编入按需页内桥，其他正式 Player 沿用自己的发布配置。
    automation = test_package or target == "webgl"
    if (report["result"] != "Succeeded" or report["errors"] != 0 or report["backend"] != "IL2CPP"
            or report["target"] != build_target or report["unityVersion"] != "2022.3.15f1"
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
        release.separate_windows_symbols(output)
    elif target == "webgl":
        release.check_webgl(output / "RevGame", expected, product_name)
        index = (output / "RevGame/index.html").read_text(encoding="utf-8-sig")
        if '<meta name="revgame-automation" content="available">' not in index:
            raise ValueError("WebGL 入口缺少生成独立 Pages 测试页的模板标记。")
    else:
        apk = output / "RevGame.apk"
        release.check_android(apk, expected, {"32bit": "armeabi-v7a", "64bit": "arm64-v8a"}[arch])
        tools = android_tools()
        # 从最终 APK 读取实际桌面名称和应用 ID，校验构建阶段设置确实进入产物。
        badging = release.run_tool([str(tools / "aapt"), "dump", "badging", str(apk)],
                                   "Android APK 应用身份校验", output, 180)
        package = re.search(r"^package: name='([^']+)'", badging, re.MULTILINE)
        label = re.search(r"^application-label:'([^']+)'$", badging, re.MULTILINE)
        application_id = "com.Tangmen.RevGameTest" if test_package else "com.Tangmen.RevGame"
        if not package or not label or (package.group(1), label.group(1)) != (application_id, product_name):
            raise ValueError("Android APK 的应用 ID 或桌面名称与本轮出包配置不符。")
        print(f"Android 应用 {label.group(1)} ({package.group(1)})")
        signature = release.run_tool([str(tools / "apksigner"), "verify", "--print-certs", str(apk)],
                                     "Android APK 签名校验", output, 180)
        cert = re.search(r"certificate SHA-256 digest:\s*([0-9a-fA-F]{64})", signature)
        if not cert:
            raise ValueError("Android APK 缺少可核对的签名证书。")
        print(f"签名证书 SHA-256 {cert.group(1)}")
        if "sourceFiles" in receipt:
            # 包体预算不改变原有版本、签名和验包门禁；分别公开资源节省量与最终 APK 大小。
            size = apk.stat().st_size
            label = "测试包" if test_package else "正式包"
            result = (f"Android 离线{label}签名 APK {size:,} 字节（{size / 1_000_000:.2f} MB），"
                      f"业务 AB 共节省 {saved_bytes:,} 字节。")
            print(result)
            if size >= 100_000_000:
                print("::warning::完整离线包尚未达到 100 MB 目标，未删减任何资源。")
            if os.environ.get("GITHUB_STEP_SUMMARY"):
                with Path(os.environ["GITHUB_STEP_SUMMARY"]).open("a", encoding="utf-8") as summary:
                    print(result, file=summary)
    print(f"{target} IL2CPP 验包通过，核对 {len(expected)} 个 {platform} AB 清单文件。")


def main():
    """从 Actions 运行 prepare、verify 或 restore，错误消息不含凭据。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("operation", choices=("prepare", "verify", "restore", "compile-entry"))
    parser.add_argument("--target", choices=GAMECI_TARGETS, required=True)
    parser.add_argument("--test-package", action="store_true", help="按带自动化和帧时采样的测试包验收")
    parser.add_argument("--revpatch", type=Path, help="只在原生 Player 出包时挂载同一提交生成的补丁基线")
    parser.add_argument("--package-mode", choices=("Full", "Lite"), default="Full")
    parser.add_argument("--offline", action="store_true", help="仅 Android 手动出包启用完整离线封装")
    parser.add_argument("--arch", choices=("native", "32bit", "64bit"), default="64bit")
    parser.add_argument("--apk-only", action="store_true", help="独立 Android 验包只读构建回执")
    args = parser.parse_args()
    if args.apk_only and (args.operation != "verify" or args.target != "android"):
        parser.error("--apk-only 仅适用于 Android verify")
    require_checkout()
    _, build_target, platform = GAMECI_TARGETS[args.target]
    if args.operation == "compile-entry":
        install_entry()
    elif args.operation == "prepare":
        # 预热不产出 APK，只有真实出包需要在移动资源前确认验包工具齐备。
        if args.target == "android" and os.environ.get("REVGAME_FLAVOR") in ("official", "test"):
            print(f"Android 验包工具：{android_tools()}")
        native = args.target != "webgl" and os.environ.get("REVGAME_FLAVOR") in ("test", "official")
        if native != bool(args.revpatch) or (native and args.test_package != (os.environ["REVGAME_FLAVOR"] == "test")):
            parser.error("原生 Player 需提供同版 --revpatch，并按实际渠道指定 --test-package")
        prepare(build_target, platform, args.offline, args.package_mode, args.revpatch, args.test_package)
    elif args.operation == "verify":
        verify(args.target, build_target, platform, args.test_package, apk_only=args.apk_only, arch=args.arch)
    else:
        restore()


if __name__ == "__main__":
    main()
