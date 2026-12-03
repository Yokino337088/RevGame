"""用小型模拟附件覆盖总发布的完整性、包型和远端摘要检查。"""

import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile

from native_windows import PLUGIN
from release_bundle import TARGETS, prepare, sha256, verify_remote


# 所有成品必须属于同一份提交，夹具采用固定 SHA。
COMMIT = "a" * 40
# 两个 Windows 客户端和 Windows 服务端都应携带这份内核字节。
CORE_BYTES = b"test dll from exact commit"


class BundleReleaseTests(unittest.TestCase):
    """构造六份客户端和两份服务端附件，使用与正式工作流一致的相对目录。"""

    def setUp(self):
        """在隔离目录装配最小输入。夹具绕开签名和 Unity 构建，聚焦总发布阶段。"""
        work = TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.root = Path(work.name)
        self.output = self.root / "release"
        for platform, target in TARGETS.items():
            for test in (False, True):
                artifact = f"RevGame-gameci-{platform}{'-test' if test else ''}-il2cpp-{COMMIT}"
                report = {"result": "Succeeded", "target": target, "errors": 0, "backend": "IL2CPP",
                          "buildId": "b" * 32, "unityVersion": "2022.3.15f1", "development": False,
                          "automation": test, "frameTiming": test}
                self.write(f"{artifact}/rev-build.json", json.dumps(report).encode())
                if platform == "android":
                    self.write(f"{artifact}/RevGame.apk")
                elif platform == "windows":
                    self.write(f"{artifact}/RevGame.exe")
                    self.write(f"{artifact}/GameAssembly.dll")
                    self.write(f"{artifact}/RevGame_Data/Plugins/x86_64/RevGameCore.dll", CORE_BYTES)
                else:
                    self.write(f"{artifact}/RevGame/index.html")
                    self.write(f"{artifact}/RevGame/StreamingAssets/WebGL/BuildManifest.json")
        for name in ("Main.exe", "Hotfix.dll", "Fantasy.config", "RevGameCore.dll"):
            self.write(f"RevGame-Server-win-x64-{COMMIT}/{name}", CORE_BYTES)
        self.write(f"RevGame-Server-linux-x64-{COMMIT}/RevGame-Server-linux-x64.tar.gz")
        self.native = {"files": {PLUGIN: sha256(self.root / f"RevGame-Server-win-x64-{COMMIT}/RevGameCore.dll")}}

    def write(self, filename, content=b"fixture bytes"):
        """写入一个编号或角色明确的测试文件并返回其工作路径。"""
        target = self.root / filename
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(content)
        return target

    def prepare(self):
        """走正式组包入口，使测试覆盖同一个包清单。"""
        prepare(self.root, self.output, COMMIT, "https://github.com/owner/repo/actions/runs/1", self.native)

    def test_composes_all_platforms(self):
        """八份包和两份校验数据齐备，压缩包可从约定位置打开。"""
        self.prepare()
        records = json.loads((self.output / "release-manifest.json").read_text(encoding="utf-8"))
        self.assertEqual(records["sourceCommit"], COMMIT)
        self.assertEqual(len(records["packages"]), 8)
        self.assertEqual(len(list(self.output.iterdir())), 11)
        with ZipFile(self.output / "RevGame-webgl-test.zip") as archive:
            self.assertIn("RevGame/index.html", archive.namelist())
        self.assertEqual((self.output / "RevGame-android-release.apk").read_bytes(), b"fixture bytes")

    def test_missing_package(self):
        """缺任何一个平台的任一包型就停止发布准备。"""
        (self.root / f"RevGame-gameci-android-test-il2cpp-{COMMIT}/RevGame.apk").unlink()
        with self.assertRaisesRegex(ValueError, "缺少 RevGame.apk"):
            self.prepare()

    def test_wrong_role(self):
        """包名分对了但 Unity 报告仍是另一个包型时拒绝合并。"""
        artifact = self.root / f"RevGame-gameci-webgl-il2cpp-{COMMIT}"
        report = artifact / "rev-build.json"
        data = json.loads(report.read_text(encoding="utf-8"))
        data["automation"] = True
        report.write_text(json.dumps(data), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "与构建回执不符"):
            self.prepare()

    def test_rejects_old_windows_core(self):
        """Windows 服务端携带旧决斗库时拒绝发布整套包。"""
        self.write(f"RevGame-Server-win-x64-{COMMIT}/RevGameCore.dll", b"stale")
        with self.assertRaisesRegex(ValueError, "内核与当前提交不一致"):
            self.prepare()

    def test_remote_asset_receipt(self):
        """回读草稿时核对附件全集、字节数和 SHA-256，拒绝伪造摘要。"""
        self.prepare()
        remote = [{"name": file.name, "size": file.stat().st_size, "digest": "sha256:" + sha256(file),
                   "state": "uploaded"} for file in self.output.iterdir() if file.name != "release-notes.md"]
        uploaded = self.write("uploaded.json", json.dumps(remote).encode())
        verify_remote(self.output, uploaded)
        remote[0]["digest"] = "sha256:" + "0" * 64
        uploaded.write_text(json.dumps(remote), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "SHA-256"):
            verify_remote(self.output, uploaded)
