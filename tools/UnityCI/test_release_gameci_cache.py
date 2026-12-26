"""回归三端 GameCI 缓存的精确键、兼容前缀和旧键迁移。"""

import subprocess
import tempfile
import unittest
from pathlib import Path

import gameci_cache


def commit_fixture(repo, files):
    """把指定测试文件写入临时 Git 检出并提交，模拟 Actions 的 HEAD。"""
    for relative, content in files.items():
        path = repo / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(content)
    subprocess.run(["git", "add", "--all"], cwd=repo, check=True)
    subprocess.run(
        ["git", "-c", "user.name=RevGame Test", "-c", "user.email=test@example.invalid",
         "-c", "commit.gpgsign=false", "commit", "-qm", "Update cache fixture"],
        cwd=repo, check=True,
    )


class GameCiCacheTests(unittest.TestCase):
    """使用独立的 Git 对象验证三平台工作流共用的缓存规则。"""

    def test_v4_import_scope_and_rollback(self):
        """用实际 Git 树区分脚本正文、脚本身份、导入工具、旧格式与手动代次。"""
        with tempfile.TemporaryDirectory() as directory:
            repo = Path(directory)
            subprocess.run(["git", "init", "-q"], cwd=repo, check=True)
            root = f"{gameci_cache.PROJECT}/Assets"
            script = f"{root}/GameScripts/UI/Card.cs"
            commit_fixture(repo, {script: b"first", script + ".meta": b"guid: a",
                                  gameci_cache.PLAYER_SETTINGS: b"PlayerSettings:",
                                  "tools/UnityCI/RevGameGameCiRelease.cs": b"entry"})

            def keys(**options):
                """Android 离线入口也必须服从手动换代和 v3 回退。"""
                return gameci_cache.import_cache_keys(
                    repo, "android", "image-offline-v1", "Linux", "X64", "player", "old", **options)

            original = keys()
            previous = keys(version="v3")
            self.assertTrue(original["key"].startswith("revgame-import-v4-"))
            self.assertEqual(original["v3-prefix"], previous["prefix"])
            reset = keys(epoch="refresh-1")
            self.assertNotEqual(reset["prefix"], original["prefix"])
            self.assertEqual(reset, keys(epoch="refresh-1"))
            for field in ("v3-prefix", "offline-prefix", "legacy-prefix", "migration-prefix"):
                self.assertFalse(reset[field])
            commit_fixture(repo, {script: b"second"})
            self.assertEqual(original, keys())
            self.assertNotEqual(previous["key"], keys(version="v3")["key"])
            for path in (script + ".meta", f"{root}/Editor/Importer.cs", f"{root}/GameScripts/Generated/Table.cs",
                         f"{root}/GameScripts/UI/Editor/Rules.cs", f"{root}/GameScripts/UI/Card.asmdef",
                         f"{root}/GameScripts/UI/Another.cs"):
                commit_fixture(repo, {path: b"first"})
                before = keys()
                commit_fixture(repo, {path: b"second"})
                self.assertEqual(before == keys(), path.endswith("/Another.cs"), path)
            before = keys()
            (repo / script).rename(repo / script.replace("Card.cs", "Renamed.cs"))
            commit_fixture(repo, {})
            self.assertNotEqual(before, keys())

    def test_promotion_keeps_keys_and_other_changes_keep_their_invalidation(self):
        """切换 ProMotion 后复用同键，资产与项目设置按各自范围使缓存失效。"""
        with tempfile.TemporaryDirectory() as directory:
            repo = Path(directory)
            subprocess.run(["git", "init", "-q"], cwd=repo, check=True)
            subprocess.run(["git", "config", "core.autocrlf", "false"], cwd=repo, check=True)
            # 模拟项目里的平台无关设置、包配置、资产和构建入口。
            settings = gameci_cache.PLAYER_SETTINGS
            project = gameci_cache.PROJECT
            manifest = f"{project}/Packages/manifest.json"
            asset = f"{project}/Assets/Example.txt"
            entry = "tools/UnityCI/RevGameGameCiRelease.cs"
            commit_fixture(repo, {
                settings: b"PlayerSettings:\n  appleEnableProMotion: 0\n  colorSpace: 0\n",
                manifest: b'{"dependencies":{}}',
                asset: b"original",
                entry: b"original entry",
            })
            # 每个平台的 Player 与 AB 共享兼容范围，精确键各自辨认构建入口。
            cases = [(platform, runner, f"editor@sha256:{platform}") for platform, runner in
                     (("windows", "Windows"), ("android", "Linux"), ("webgl", "Linux"))]
            before = {}
            for platform, runner, image in cases:
                player = gameci_cache.import_cache_keys(repo, platform, image, runner, "X64", "player", "old")
                ab = gameci_cache.import_cache_keys(repo, platform, image, runner, "X64", "ab", "old")
                self.assertEqual(player["prefix"], ab["prefix"])
                self.assertEqual(player["offline-prefix"], "")
                if platform == "android":
                    # 正式包、测试包和导入预热共用精确键，保留旧离线缓存迁移路径。
                    offline = gameci_cache.import_cache_keys(
                        repo, platform, image + "-offline-v1", runner, "X64", "player", "old")
                    self.assertEqual(offline["key"], player["key"])
                    self.assertTrue(ab["key"].startswith(offline["same-assets"]))
                    self.assertIn("-offline-v1-", offline["offline-prefix"])
                self.assertEqual(player["legacy-prefix"], f"revgame-import-v2-{runner}-X64-{platform}-{platform}-old-")
                before[platform] = player
            self.assertEqual(len({keys["prefix"] for keys in before.values()}), 3)

            # 只切换 Apple 刷新率时，三端精确键和兼容键都应稳定。
            commit_fixture(repo, {settings: b"PlayerSettings:\n  appleEnableProMotion: 1\n  colorSpace: 0\n"})
            for platform, runner, image in cases:
                with self.subTest(platform=platform):
                    self.assertEqual(
                        before[platform],
                        gameci_cache.import_cache_keys(repo, platform, image, runner, "X64", "player", "old"),
                    )

            # 普通资产改动仍使用同一个兼容范围，Unity 负责检查增量导入。
            commit_fixture(repo, {asset: b"updated"})
            webgl = before["webgl"]
            after = gameci_cache.import_cache_keys(repo, "webgl", "editor@sha256:webgl", "Linux", "X64", "player", "old")
            self.assertEqual(webgl["prefix"], after["prefix"])
            self.assertNotEqual(webgl["key"], after["key"])

            # Unity 的其它设置和包依赖独立变化时各自切换兼容范围。
            compatibility = gameci_cache.import_compatibility(repo)
            commit_fixture(repo, {settings: b"PlayerSettings:\n  appleEnableProMotion: 1\n  colorSpace: 1\n"})
            changed_settings = gameci_cache.import_compatibility(repo)
            self.assertNotEqual(compatibility, changed_settings)
            commit_fixture(repo, {manifest: b'{"dependencies":{"example":"1.0.0"}}'})
            self.assertNotEqual(changed_settings, gameci_cache.import_compatibility(repo))

    def test_compile_inputs_and_player_boundaries(self):
        """比较纯素材、资源回写、编译输入和平台切换，确认旧键复用范围。"""
        with tempfile.TemporaryDirectory() as directory:
            repo = Path(directory)
            subprocess.run(["git", "init", "-q"], cwd=repo, check=True)
            project = gameci_cache.PROJECT
            asset = f"{project}/Assets"
            script = f"{asset}/GameScripts/Board.cs"
            commit_fixture(repo, {script: b"v1", gameci_cache.PLAYER_SETTINGS: b"initial",
                                  "tools/UnityCI/RevGameGameCiRelease.cs": b"entry"})

            def keys(flavor="official", **options):
                """固定镜像和平台，让每一轮只改变一个待考察的输入。"""
                return gameci_cache.compile_keys(repo, "android", "image", "Linux", "X64", flavor, **options)

            baseline = keys()
            warm = keys("import")
            self.assertEqual(baseline["seed"], warm["bee"])
            for other in (warm, keys("test"), keys(offline=True)):
                self.assertEqual(baseline["scripts"], other["scripts"])
                self.assertFalse(other["bee"].startswith(baseline["bee-prefix"]))
                self.assertNotEqual(baseline["machine"], other["machine"])
            for other in (keys(epoch="reset"),
                          gameci_cache.compile_keys(repo, "webgl", "image", "Linux", "X64", "official"),
                          gameci_cache.compile_keys(repo, "android", "new-image", "Linux", "X64", "official")):
                self.assertNotEqual(baseline["scripts"], other["scripts"])
                self.assertNotEqual(baseline["bee-prefix"], other["bee-prefix"])

            commit_fixture(repo, {f"{asset}/GameRes/UI/Card.png": b"new",
                                  f"{asset}/StreamingAssets/PC/BuildManifest.json": b"updated"})
            self.assertEqual(keys(), baseline)

            def import_key():
                """按 Android 压缩包的真实调用方式读取导入键。"""
                return gameci_cache.import_cache_keys(
                    repo, "android", "image-offline-v1", "Linux", "X64", "player", "")["key"]

            prepared = import_key()
            commit_fixture(repo, {f"{asset}/StreamingAssets/{name}/BuildManifest.json": b"bot"
                                  for name in ("PC", "Android", "WebGL")})
            self.assertEqual(prepared, import_key())
            commit_fixture(repo, {f"{asset}/StreamingAssets/common.json": b"config"})
            self.assertNotEqual(prepared, import_key())
            previous_import = import_key()
            commit_fixture(repo, {f"{asset}/GameRes/UI/Card.png": b"replacement"})
            self.assertNotEqual(previous_import, import_key())
            for path in (script, script + ".meta", f"{asset}/Rules.asmdef", f"{asset}/csc.rsp",
                         f"{asset}/Plugins/Dependency.dll.meta"):
                previous = keys()
                commit_fixture(repo, {path: b"changed"})
                self.assertNotEqual(previous["scripts"], keys()["scripts"])
                self.assertNotEqual(previous["bee"], keys()["bee"])
                self.assertEqual(previous["bee-prefix"], keys()["bee-prefix"])
            previous = keys()
            commit_fixture(repo, {f"{asset}/Native/Engine.cpp": b"code"})
            self.assertNotEqual(previous["machine"], keys()["machine"])
            self.assertNotEqual(previous["bee"], keys()["bee"])
            commit_fixture(repo, {gameci_cache.PLAYER_SETTINGS: b"new settings"})
            self.assertNotEqual(previous["bee-prefix"], keys()["bee-prefix"])
