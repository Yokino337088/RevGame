"""使用随仓库交付的平台清单检查远征分组，避免依赖变化使章节重新进入首包。"""
import unittest

import resource_groups as groups


class ChapterDeliveryTests(unittest.TestCase):
    """按物理文件核对首章保留、顺序下载和无尽共享。"""

    def test_lite_gate(self):
        """安装和签名更新共用入口，只接受完整提交、版本和两端平台名。"""
        commit, version = "3" * 40, "a" * 64
        for platform in ("PC", "Android"):
            self.assertEqual(groups.bundle_root(commit, platform, version),
                             f"https://revgame-quota-yokino.pages.dev/lite/{version}/{commit}/{platform}/bundles/")
        for values in ((commit, "WebGL", version), ("main", "PC", version), (commit, "Android", "../")):
            with self.assertRaises(ValueError):
                groups.bundle_root(*values)

    def test_chapter_boundaries(self):
        """两端都要保留第一章，其他章节不能把远征背景带入无尽。"""
        for platform in groups.TARGETS:
            with self.subTest(platform=platform):
                folder = groups.release.PROJECT / "Assets/StreamingAssets" / platform
                files = groups.catalog(folder)["files"]
                for chapter in range(1, 7):
                    number = f"{chapter:02d}"
                    key = "Chapter" + number
                    for prefix in ("background_chapter", "audio_bgm_chapter", "audio_boss_chapter", "atlas_bosschapter"):
                        matching = [item for item in files if item["name"].startswith(prefix + number)]
                        self.assertTrue(matching, (platform, prefix, number))
                        for item in matching:
                            if chapter == 1:
                                self.assertFalse(item["groups"])
                            else:
                                self.assertIn(key, item["groups"])
                                shared = prefix in ("audio_boss_chapter", "atlas_bosschapter")
                                self.assertEqual("Endless" in item["groups"], shared)
                self.assertEqual(len(files), len({item["name"] for item in files}))
