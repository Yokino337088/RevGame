"""用小型模拟附件覆盖总发布的完整性、包型和远端摘要检查。"""

import json
import os
from pathlib import Path
import shutil
import subprocess
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile

from native_windows import PLUGIN
from release_bundle import TARGETS, prepare, sha256, verify_remote


# 所有成品必须属于同一份提交，夹具采用固定 SHA。
COMMIT = "a" * 40
# 两个 Windows 客户端和 Windows 服务端都应携带这份内核字节。
CORE_BYTES = b"test dll from exact commit"
# 发布脚本在 GitHub 的 Linux runner 上执行，本机也可用 Git Bash 跑相同用例。
BASH = shutil.which("bash")


@unittest.skipUnless(BASH, "需要 Bash 才能执行发布脚本")
class BundleTagTests(unittest.TestCase):
    """用本轮标签、另一个提交的标签和缺失标签检查发布入口。"""

    def setUp(self):
        """将 Git 和 GitHub 请求替换成隔离的标签记录。"""
        context = TemporaryDirectory()
        self.addCleanup(context.cleanup)
        root = Path(context.name).resolve()
        self.tag = "revgame-bundle-123"
        self.refs = root / "refs.txt"
        self.calls = root / "calls.txt"
        self.env = {
            **os.environ,
            "GITHUB_RUN_ID": "123",
            "GITHUB_RUN_NUMBER": "4",
            "GITHUB_SHA": COMMIT,
            "GH_REPO": "owner/repo",
            "RUNNER_TEMP": root.as_posix(),
            "TEST_REFS": self.refs.as_posix(),
            "TEST_CALLS": self.calls.as_posix(),
        }

    def run_publish(self, argument):
        """执行真实发布脚本，仅拦截用例会访问的远端命令。"""
        stub = """
git() {
  if [[ -f "$TEST_REFS" ]]; then
    cat "$TEST_REFS"
  fi
}
gh() {
  printf '%s\\n' "$*" >> "$TEST_CALLS"
  if [[ "$1" == api ]]; then
    printf '%s\\trefs/tags/revgame-bundle-123\\n' "$GITHUB_SHA" > "$TEST_REFS"
    return 0
  fi
  if [[ "$1 $2" == 'release view' ]]; then
    return 1
  fi
  return 42
}
source "$1" "$2"
"""
        script = Path(__file__).with_name("publish_bundle.sh").resolve()
        return subprocess.run([BASH, "-c", stub, "--", script.as_posix(), argument], env=self.env,
                              capture_output=True, encoding="utf-8", timeout=15)

    def test_reserves_tag_once(self):
        """重复准备沿用已固定的同一提交，GitHub 只收到一次创建请求。"""
        for _ in range(2):
            result = self.run_publish("--prepare-tag")
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn(COMMIT, self.refs.read_text(encoding="utf-8"))
        self.assertEqual(len(self.calls.read_text(encoding="utf-8").splitlines()), 1)

    def test_rejects_tag_pointing_to_another_commit(self):
        """标签已存在且源码不符时失败，原标签保持原样。"""
        old_ref = "b" * 40 + f"\trefs/tags/{self.tag}\n"
        self.refs.write_text(old_ref, encoding="utf-8")
        result = self.run_publish("--prepare-tag")
        self.assertNotEqual(result.returncode, 0)
        self.assertEqual(self.refs.read_text(encoding="utf-8"), old_ref)
        self.assertFalse(self.calls.exists())

    def test_publish_requires_tag_before_creating_release(self):
        """发布阶段缺标签时停止，避免向 Releases 请求隐式创建历史标签。"""
        result = self.run_publish("artifacts")
        self.assertNotEqual(result.returncode, 0)
        self.assertFalse(self.calls.exists())

    def test_creates_draft_using_anchored_tag(self):
        """草稿创建应要求标签存在，API 参数不再携带旧提交目标。"""
        self.refs.write_text(f"{COMMIT}\trefs/tags/{self.tag}\n", encoding="utf-8")
        result = self.run_publish("artifacts")
        self.assertEqual(result.returncode, 42, result.stdout + result.stderr)
        create = self.calls.read_text(encoding="utf-8").splitlines()[-1]
        self.assertIn(f"release create {self.tag} --draft --verify-tag", create)
        self.assertNotIn("--target", create)


class BundleReleaseTests(unittest.TestCase):
    """构造八份客户端和两份服务端附件，使用与正式工作流一致的相对目录。"""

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
                          "automation": test or platform == "webgl", "frameTiming": test}
                self.write(f"{artifact}/rev-build.json", json.dumps(report).encode())
                if platform == "android":
                    flavor = "test" if test else "release"
                    for bits in ("32bit", "64bit"):
                        folder = artifact.replace("android", f"android-{bits}")
                        shutil.copytree(self.root / artifact, self.root / folder)
                        self.write(f"{folder}/RevGame-android-{flavor}-{bits}.apk")
                elif platform == "windows":
                    self.write(f"{artifact}/RevGame.exe")
                    self.write(f"{artifact}/GameAssembly.dll")
                    self.write(f"{artifact}/RevGame_Data/StreamingAssets/PC/BuildManifest.json")
                    self.write(f"{artifact}/RevGame_Data/Plugins/x86_64/RevGameCore.dll", CORE_BYTES)
                else:
                    self.write(f"{artifact}/RevGame/index.html")
                    self.write(f"{artifact}/RevGame/StreamingAssets/WebGL/BuildManifest.json")
        for name in ("Main.exe", "Hotfix.dll", "Fantasy.config", "RevGameCore.dll"):
            self.write(f"RevGame-Server-win-x64-{COMMIT}/{name}", CORE_BYTES)
        self.write(f"RevGame-Server-linux-x64-{COMMIT}/RevGame-Server-linux-x64.tar.gz")
        self.write("RevGame-LAN-Bridge-win-x64/RevGameLanBridge.exe", b"bridge")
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

    def test_both_keeps_one_webgl_pair(self):
        """正式与测试各两种资源包，网页和服务端只随总发布收集一次。"""
        for platform in ("windows", "android-32bit", "android-64bit"):
            for label in ("", "-test"):
                original = self.root / f"RevGame-gameci-{platform}{label}-il2cpp-{COMMIT}"
                for mode in ("Full", "Lite"):
                    path = self.root / f"RevGame-gameci-{platform}-{mode}{label}-il2cpp-{COMMIT}"
                    shutil.copytree(original, path)
                    if platform.startswith("android-"):
                        apk = next(path.glob("*.apk"))
                        apk.rename(path / apk.name.replace("32bit", f"{mode}-32bit").replace("64bit", f"{mode}-64bit"))
                    report = path / "rev-build.json"
                    metadata = json.loads(report.read_text(encoding="utf-8"))
                    metadata.update(packageMode=mode, resourceVersion="a" * 64,
                                    revPatch=dict(source=COMMIT, resourceSchema=2, sha256="b" * 64, host="c" * 64, contract="d" * 64,
                                                  resourceVersion="a" * 64, codeVersion="e" * 64, aotSha256="f" * 64,
                                                  platform="PC" if platform == "windows" else "Android",
                                                  channel="preview" if label else "release"))
                    report.write_text(json.dumps(metadata), encoding="utf-8")
        prepare(self.root, self.output, COMMIT, "https://github.com/owner/repo/actions/runs/1", self.native, "Both")
        records = json.loads((self.output / "release-manifest.json").read_text(encoding="utf-8"))
        self.assertEqual(len(records["packages"]), 17)
        self.assertEqual(sum(bool(row.get("revPatch")) for row in records["packages"]), 12)
        self.assertEqual(len(list(self.output.glob("RevGame-webgl-*.zip"))), 2)
        self.assertEqual(len(list(self.output.glob("RevGame-android-*.apk"))), 8)
        for bits in ("32bit", "64bit"):
            for mode in ("Full", "Lite"):
                for flavor in ("release", "test"):
                    self.assertTrue((self.output / f"RevGame-android-{flavor}-{mode}-{bits}.apk").is_file())

    def test_composes_all_platforms(self):
        """九份包和两份校验数据齐备，压缩包可从约定位置打开。"""
        self.prepare()
        records = json.loads((self.output / "release-manifest.json").read_text(encoding="utf-8"))
        self.assertEqual(records["sourceCommit"], COMMIT)
        self.assertEqual(len(records["packages"]), 11)
        self.assertEqual(len(list(self.output.iterdir())), 14)
        with ZipFile(self.output / "RevGame-LAN-Bridge-win-x64.zip") as archive:
            self.assertEqual(archive.namelist(), ["RevGameLanBridge.exe"])
            self.assertEqual(archive.read("RevGameLanBridge.exe"), b"bridge")
        with ZipFile(self.output / "RevGame-webgl-test.zip") as archive:
            self.assertIn("RevGame/index.html", archive.namelist())
        self.assertEqual((self.output / "RevGame-android-release-64bit.apk").read_bytes(), b"fixture bytes")

    def test_missing_package(self):
        """缺任何一个平台的任一包型就停止发布准备。"""
        (self.root / f"RevGame-gameci-android-32bit-test-il2cpp-{COMMIT}/RevGame-android-test-32bit.apk").unlink()
        with self.assertRaisesRegex(ValueError, "缺少 RevGame-android-test-32bit.apk"):
            self.prepare()

    def test_wrong_role(self):
        """包名分对了但 Unity 报告仍是另一个包型时拒绝合并。"""
        artifact = self.root / f"RevGame-gameci-webgl-il2cpp-{COMMIT}"
        report = artifact / "rev-build.json"
        data = json.loads(report.read_text(encoding="utf-8"))
        data["frameTiming"] = True
        report.write_text(json.dumps(data), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "与构建回执不符"):
            self.prepare()

    def test_missing_bridge_blocks_release(self):
        """网桥缺失时不得发布不完整的总包。"""
        (self.root / "RevGame-LAN-Bridge-win-x64/RevGameLanBridge.exe").unlink()
        with self.assertRaisesRegex(ValueError, "RevGameLanBridge.exe"):
            self.prepare()

    def test_rejects_windows_backup(self):
        """即使上游遗漏分离，发布入口也要拒绝带符号备份的玩家包。"""
        self.write(f"RevGame-gameci-windows-il2cpp-{COMMIT}/RevGame_BackUpThisFolder_ButDontShipItWithYourGame/GameAssembly.pdb")
        with self.assertRaisesRegex(ValueError, "调试备份"):
            self.prepare()

    def test_rejects_foreign_test_assets(self):
        """测试包同样禁止夹带其他平台资源。"""
        self.write(f"RevGame-gameci-windows-test-il2cpp-{COMMIT}/RevGame_Data/StreamingAssets/Android/Android")
        with self.assertRaisesRegex(ValueError, "非目标平台"):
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
