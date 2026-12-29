"""覆盖正式出包最容易漏掉的资源隔离、恢复与产物验包。"""

from io import BytesIO
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZipFile

import gameci_release
import release


class ReleaseTests(unittest.TestCase):
    """在临时工程模拟同一个检出里存在三平台 AB 和各自的 GUID 元文件。"""

    def test_complete_android_toolchain(self):
        """缺少 aapt 的新版 SDK 不可用于验包，回退目录按数字版本选取。"""
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            with patch.dict(os.environ, {"ANDROID_HOME": str(root / "empty"), "ANDROID_SDK_ROOT": directory}):
                with self.assertRaisesRegex(ValueError, "aapt"):
                    gameci_release.android_tools()
                for version in ("9.0.0", "34.0.0", "35.0.0", "36.0.0-rc1"):
                    folder = root / "build-tools" / version
                    folder.mkdir(parents=True)
                    for name in ("aapt", "apksigner"):
                        if version == "35.0.0" and name == "aapt":
                            continue
                        (folder / name).touch()
                        (folder / name).chmod(0o755)
                self.assertEqual(gameci_release.android_tools().name, "34.0.0")

    def setUp(self):
        """每个测试各自持有临时工程，避免读写打开的 RevGame。"""
        self.context = tempfile.TemporaryDirectory()
        self.addCleanup(self.context.cleanup)
        self.project = Path(self.context.name).resolve() / "project"
        self.streaming = self.project / "Assets/StreamingAssets"
        for platform in ("PC", "Android", "WebGL"):
            folder = self.streaming / platform
            folder.mkdir(parents=True)
            (folder / platform).write_bytes(b"UnityFS\0" + platform.encode())
            folder.with_suffix(".meta").write_text("guid: " + platform, encoding="utf-8")
        (self.streaming / "common.txt").write_text("shared", encoding="utf-8")

    def test_releases_only_selected_platform_and_restores_on_failure(self):
        """目标 AB 和公共文件仍在，异常退出后原目录和 .meta 原样回位。"""
        for selected in ("PC", "Android", "WebGL"):
            with self.subTest(selected=selected):
                before = sorted(path.name for path in self.streaming.iterdir())
                with self.assertRaisesRegex(RuntimeError, "构建失败"):
                    with release.isolate_streaming(self.project, selected) as streaming:
                        self.assertEqual({path.name for path in streaming.iterdir()}, {selected, selected + ".meta", "common.txt"})
                        raise RuntimeError("构建失败")
                self.assertEqual(sorted(path.name for path in self.streaming.iterdir()), before)
                self.assertFalse(list(self.project.parent.glob("revgame-ab-*")))

    def test_rejects_foreign_ab_in_unexpected_directory(self):
        """即使目录名不在平台表中，也会用 Unity AB 文件头找出意外混入。"""
        folder = self.streaming / "Unknown"
        folder.mkdir()
        (folder / "bundle").write_bytes(b"UnityFS\0...")
        with self.assertRaisesRegex(ValueError, "目录之外存在 AB"):
            with release.isolate_streaming(self.project, "PC"):
                pass
        self.assertTrue((self.streaming / "Android/Android").is_file())

    def write_pc_bundle_manifest(self):
        """构造一个能通过预检的 PC 主包和资源包，供坏文件与构建期替换用例复用。"""
        folder = self.streaming / "PC"
        for name in ("PC.manifest", "ui", "ui.manifest"):
            (folder / name).write_bytes(name.encode())
        manifest = {
            "platform": "StandaloneWindows64",
            "integrityVersion": 1,
            "mainSha256": release.file_hash(folder / "PC"),
            "mainManifestSha256": release.file_hash(folder / "PC.manifest"),
            "bundles": [{"name": "ui", "sha256": release.file_hash(folder / "ui"),
                         "manifestSha256": release.file_hash(folder / "ui.manifest")}],
        }
        (folder / "BuildManifest.json").write_text(json.dumps(manifest), encoding="utf-8")
        return folder, manifest

    def test_checks_manifest_identity_and_bundle_hashes(self):
        """清单描述 Windows 也须逐个验实际文件，一处内容变动就拒绝出包。"""
        folder, _ = self.write_pc_bundle_manifest()
        expected = release.bundle_inventory(self.streaming, "StandaloneWindows64", "PC")
        self.assertEqual(len(expected), 5)
        (folder / "ui").write_text("changed", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "资源文件校验失败"):
            release.bundle_inventory(self.streaming, "StandaloneWindows64", "PC")

    def test_gameci_rejects_replaced_bundle_even_with_a_matching_manifest(self):
        """即使换入的 AB 与其新清单相符，也须用出包前记录的那批资源；失败后归还其它平台。"""
        folder, manifest = self.write_pc_bundle_manifest()
        entry = self.project / "Assets/Editor/RevGameGameCiRelease.cs"
        entry.parent.mkdir(parents=True)
        (self.project / "ProjectSettings").mkdir()
        stash = self.project.parent / ".revgame-gameci-streaming"
        key = self.project / "revgame-gameci-release.keystore"
        with patch.object(release, "PROJECT", self.project), patch.multiple(gameci_release, STASH=stash, ENTRY=entry, KEYSTORE=key):
            gameci_release.prepare("StandaloneWindows64", "PC")
            try:
                self.assertFalse((self.streaming / "Android").exists())
                (folder / "ui").write_bytes(b"fresh valid replacement")
                manifest["bundles"][0]["sha256"] = release.file_hash(folder / "ui")
                (folder / "BuildManifest.json").write_text(json.dumps(manifest), encoding="utf-8")
                self.assertEqual(len(release.bundle_inventory(self.streaming, "StandaloneWindows64", "PC")), 5)
                with self.assertRaisesRegex(ValueError, "目标 AB 在 Player 构建期间发生变化"):
                    gameci_release.verify("windows", "StandaloneWindows64", "PC")
            finally:
                gameci_release.restore()
        self.assertTrue((self.streaming / "Android/Android").is_file())
        self.assertFalse(stash.exists())

    def test_android_package_checks_abi_and_cross_platform_files(self):
        """读取真实 ZIP 名单验证 Android AB 和 ARM64 IL2CPP，拒绝额外 PC 目录。"""
        apk = self.project / "release.apk"
        ab_bytes = b"sample"
        expected = {"Android": release.sha256(BytesIO(ab_bytes))}
        with ZipFile(apk, "w") as package:
            for library in ("libil2cpp.so", "libunity.so", "libRevGameCore.so"):
                package.writestr("lib/arm64-v8a/" + library, b"so")
            package.writestr("assets/Android/Android", ab_bytes)
        release.check_android(apk, expected)
        with self.assertRaisesRegex(ValueError, "armeabi-v7a"):
            release.check_android(apk, expected, "armeabi-v7a")
        arm32 = self.project / "32bit.apk"
        with ZipFile(arm32, "w") as package:
            for library in ("libil2cpp.so", "libunity.so", "libRevGameCore.so"):
                package.writestr("lib/armeabi-v7a/" + library, b"so")
            package.writestr("assets/Android/Android", ab_bytes)
        release.check_android(arm32, expected, "armeabi-v7a")
        with ZipFile(apk, "a") as package:
            package.writestr("assets/PC/PC", b"foreign")
        with self.assertRaisesRegex(ValueError, "混入非目标平台资源"):
            release.check_android(apk, expected)

    def test_windows_debug_files_are_separate(self):
        """两种包型共用分离入口，保留嵌套源码、符号与回执，玩家 DLL 留在原位。"""
        output = self.project / "StandaloneWindows64"
        backup = output / "RevGame_BackUpThisFolder_ButDontShipItWithYourGame"
        (backup / "il2cppOutput").mkdir(parents=True)
        (backup / "il2cppOutput/Game.cpp").write_bytes(b"source")
        (backup / "GameAssembly.pdb").write_bytes(b"symbols")
        (output / "GameAssembly.dll").write_bytes(b"runtime")
        (output / "rev-build.json").write_bytes(b"{}")
        release.separate_windows_symbols(output)
        symbols = self.project / "StandaloneWindows64-symbols"
        self.assertFalse(backup.exists())
        self.assertEqual((symbols / backup.name / "GameAssembly.pdb").read_bytes(), b"symbols")
        self.assertEqual((symbols / backup.name / "il2cppOutput/Game.cpp").read_bytes(), b"source")
        self.assertEqual((symbols / "rev-build.json").read_bytes(), b"{}")
        self.assertEqual((output / "GameAssembly.dll").read_bytes(), b"runtime")

    def test_windows_checks_il2cpp_and_actual_pc_files(self):
        """完整 Windows 包的二进制与资源都需要存在，串平台目录会被拦截。"""
        player = self.project / "player"
        for name in ("RevGame.exe", "GameAssembly.dll", "UnityPlayer.dll", "RevGame_Data/Plugins/x86_64/RevGameCore.dll",
                     "RevGame_Data/StreamingAssets/PC/PC"):
            path = player / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(b"verified")
        expected = {"PC": release.sha256(BytesIO(b"verified"))}
        release.check_windows(player, expected)
        extra = player / "RevGame_Data/StreamingAssets/WebGL/WebGL"
        extra.parent.mkdir()
        extra.write_bytes(b"foreign")
        with self.assertRaisesRegex(ValueError, "混入非目标平台资源"):
            release.check_windows(player, expected)

    def test_only_android_requires_signing_configuration(self):
        """Windows 构建门禁只检查 Unity 授权，Android 另外要求正式签名。"""
        licensing = {key: "fixture" for key in release.UNITY_SECRETS}
        self.assertEqual(release.missing_secrets("windows", licensing), [])
        self.assertEqual(release.missing_secrets("android", licensing), list(release.ANDROID_SECRETS))

    def test_webgl_checks_actual_page_identity_wasm_and_target_bundles(self):
        """验包走入口引用的实际文件，并拒绝串包、错误产品名和其它平台的资源。"""
        output = self.project / "web"
        build = output / "Build"
        build.mkdir(parents=True)
        for name in ("RevGame.loader.js", "RevGame.framework.js", "RevGame.data"):
            (build / name).write_bytes(b"content")
        wasm = build / "RevGame.wasm"
        wasm.write_bytes(b"\0asm\x01\0\0\0")
        (output / "index.html").write_text('''
            const buildUrl = "Build/";
            const streamingAssetsUrl = "StreamingAssets";
            loader.src = buildUrl + "RevGame.loader.js";
            const config = {
                productName: "围棋大作战test",
                dataUrl: buildUrl + "RevGame.data",
                frameworkUrl: buildUrl + "RevGame.framework.js",
                codeUrl: buildUrl + "RevGame.wasm",
            };
        ''', encoding="utf-8")
        streaming = output / "StreamingAssets"
        ab = streaming / "WebGL/WebGL"
        ab.parent.mkdir(parents=True)
        ab.write_bytes(b"web-asset")
        expected = {"WebGL": release.file_hash(ab)}
        release.check_webgl(output, expected, "围棋大作战test")
        with self.assertRaisesRegex(ValueError, "实际产品名"):
            release.check_webgl(output, expected, "围棋大作战")
        other = streaming / "Android/Android"
        other.parent.mkdir()
        other.write_bytes(b"foreign")
        with self.assertRaisesRegex(ValueError, "混入非目标平台资源"):
            release.check_webgl(output, expected, "围棋大作战test")
        other.unlink()
        wasm.write_bytes(b"not-wasm")
        with self.assertRaisesRegex(ValueError, "Wasm 文件头"):
            release.check_webgl(output, expected, "围棋大作战test")

    def test_gameci_separates_test_capabilities_and_checks_windows_product_name(self):
        """带自动化与帧时统计的 Windows 包须用测试名称，并且无法冒充正式包。"""
        # 验包先从内置清单核对 Full 包型，再检查测试能力与产品名。
        self.write_pc_bundle_manifest()
        inventory = release.bundle_inventory(self.streaming, "StandaloneWindows64", "PC")
        output = self.project / "build/StandaloneWindows64"
        data = output / "RevGame_Data"
        data.mkdir(parents=True)
        app_info = data / "app.info"
        app_info.write_text("DefaultCompany\n围棋大作战test\n", encoding="utf-8")
        build_report = {
            "buildId": "a" * 32,
            "result": "Succeeded", "errors": 0, "backend": "IL2CPP", "target": "StandaloneWindows64",
            "unityVersion": "2022.3.15f1", "development": False, "automation": True, "frameTiming": True,
        }
        (output / "rev-build.json").write_text(json.dumps(build_report), encoding="utf-8")
        stash = self.project / "stash"
        stash.mkdir()
        (stash / gameci_release.INVENTORY_NAME).write_text(
            json.dumps({"target": "StandaloneWindows64", "files": inventory}), encoding="utf-8")
        with patch.object(gameci_release, "STASH", stash), patch.object(
            gameci_release, "streaming_root", return_value=self.streaming
        ), patch.multiple(
            release, REPO=self.project, assert_selected_streaming=lambda *_: None,
            check_windows=lambda *_: None,
        ):
            gameci_release.verify("windows", "StandaloneWindows64", "PC", test_package=True)
            with self.assertRaisesRegex(ValueError, "测试能力配置不匹配"):
                gameci_release.verify("windows", "StandaloneWindows64", "PC")
            app_info.write_text("DefaultCompany\n围棋大作战\n", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "实际产品名"):
                gameci_release.verify("windows", "StandaloneWindows64", "PC", test_package=True)
            # 回执缺少构建标识时，单个平台就应拒绝交给下游汇总。
            del build_report["buildId"]
            (output / "rev-build.json").write_text(json.dumps(build_report), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "Build ID"):
                gameci_release.verify("windows", "StandaloneWindows64", "PC", test_package=True)


if __name__ == "__main__":
    unittest.main()
