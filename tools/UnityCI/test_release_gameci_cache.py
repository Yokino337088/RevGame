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
                self.assertNotEqual(player["key"], ab["key"])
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
