"""用临时 Git 仓库验证自动补包的检测、三端汇集与失败边界。"""

import json
from pathlib import Path
import tempfile
import unittest

import release
import release_asset_bundles as ab


class AssetBundleSyncTests(unittest.TestCase):
    """每个场景自行构造 GameRes 提交和可验的三端产物，随后清理临时仓库。"""

    def setUp(self):
        """根提交包含一份资源和三个旧格式清单，既能模拟原有 main，也能继续推入新资源。"""
        storage = tempfile.TemporaryDirectory()
        self.addCleanup(storage.cleanup)
        self.repo = Path(storage.name).resolve() / "work"
        self.repo.mkdir()
        self.artifacts = self.repo.parent / "artifacts"
        self.assets = self.repo / ab.ASSETS
        self.streaming = self.assets / "StreamingAssets"
        self.resource = self.assets / "GameRes/card.txt"
        self.resource.parent.mkdir(parents=True)
        self.resource.write_bytes(b"old card")
        self.resource.parent.with_suffix(".meta").write_bytes(b"guid: original-folder\n")
        ab.git(self.repo, "init", "--quiet")
        ab.git(self.repo, "config", "user.name", "RevGame AB fixture")
        ab.git(self.repo, "config", "user.email", "revgame@example.invalid")
        ab.git(self.repo, "config", "core.autocrlf", "false")
        for platform in ab.TARGETS:
            self.write_platform(self.streaming, platform, b"old pack")
        self.commit("入库首批资源和 AB")

    def commit(self, message):
        """保存一轮素材或产物，供历史检测比较前后的 Git 树。"""
        ab.git(self.repo, "add", "-A")
        ab.git(self.repo, "commit", "--quiet", "-m", message)

    def write_platform(self, streaming, platform, contents, fingerprint=None):
        """写一组含真实格式文件头、摘要与配对标记的最小验包样本。"""
        folder = streaming / platform
        folder.mkdir(parents=True, exist_ok=True)
        folder.with_suffix(".meta").write_bytes(b"guid: platform\n")
        for name in (platform, "ui"):
            (folder / name).write_bytes(b"UnityFS\0" + contents)
            (folder / f"{name}.manifest").write_bytes(b"report\n")
        manifest = {
            "platform": ab.TARGETS[platform],
            "integrityVersion": 1,
            "mainSha256": release.file_hash(folder / platform),
            "mainManifestSha256": release.file_hash(folder / f"{platform}.manifest"),
            "bundles": [{"name": "ui", "sha256": release.file_hash(folder / "ui"),
                         "manifestSha256": release.file_hash(folder / "ui.manifest")}],
        }
        if fingerprint:
            manifest[ab.INPUT_FIELD] = fingerprint
        (folder / "BuildManifest.json").write_text(json.dumps(manifest), encoding="utf-8")
        for file in folder.iterdir():
            if file.suffix != ".meta":
                file.with_name(file.name + ".meta").write_bytes(b"guid: asset\n")

    def test_detects_each_missing_platform_across_consecutive_pushes(self):
        """素材单独推送要补三端，补两端后识别漏网平台，材料齐备后跳过。"""
        self.assertEqual(ab.missing_platforms(self.repo), [])
        self.resource.write_bytes(b"new card")
        self.commit("先推素材")
        self.assertEqual(ab.missing_platforms(self.repo), list(ab.TARGETS))
        for platform in ("Android", "WebGL"):
            self.write_platform(self.streaming, platform, b"updated pack")
        self.commit("手工交两端")
        self.assertEqual(ab.missing_platforms(self.repo), ["PC"])
        self.write_platform(self.streaming, "PC", b"updated pack")
        self.commit("补交 Windows")
        self.assertEqual(ab.missing_platforms(self.repo), [])

    def test_manifest_or_meta_only_changes_do_not_count_as_new_payload(self):
        """更新清单日期或 Unity GUID，仍须发现实际包内容没变。"""
        self.resource.write_bytes(b"new card")
        with (self.streaming / "Android/BuildManifest.json").open("a", encoding="utf-8") as manifest:
            manifest.write("\n")
        (self.streaming / "Android/ui.meta").write_bytes(b"guid: changed\n")
        self.commit("只改了资源和旧包的清单")
        self.assertEqual(ab.missing_platforms(self.repo), list(ab.TARGETS))

    def test_rejects_corrupt_or_stale_bundles_even_when_other_files_changed(self):
        """当前指纹遇到坏包或漏 .meta 仍触发，包内容变化也救不了落后的指纹。"""
        old_input = ab.resource_input(self.repo)
        self.resource.parent.with_suffix(".meta").write_bytes(b"guid: new-folder\n")
        self.commit("修改 GameRes 的目录标记")
        fresh_input = ab.resource_input(self.repo)
        self.assertNotEqual(fresh_input, old_input)
        self.write_platform(self.streaming, "PC", b"new pack", old_input)
        self.write_platform(self.streaming, "Android", b"old pack", fresh_input)
        self.write_platform(self.streaming, "WebGL", b"old pack", fresh_input)
        (self.streaming / "Android/ui.meta").unlink()
        (self.streaming / "WebGL/ui").write_bytes(b"damaged")
        self.commit("提交三种不完整产物")
        self.assertEqual(ab.missing_platforms(self.repo), list(ab.TARGETS))

    def test_stage_and_install_require_three_matching_outputs(self):
        """模拟 Unity 刚完成发布，验收只有三端同源、公共映射一致时才允许整批替换。"""
        source = ab.git(self.repo, "rev-parse", "HEAD").decode().strip()
        fingerprint = ab.resource_input(self.repo)
        for relative in ab.GENERATED:
            path = self.assets / relative
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(b"mapping\n")
        candidates = {}
        for platform in ab.TARGETS:
            self.write_platform(self.streaming, platform, b"new pack")
            folder = self.streaming / platform
            built = self.assets.parent / "AssetBundles" / platform
            built.mkdir(parents=True)
            (built / "BuildManifest.json").write_bytes((folder / "BuildManifest.json").read_bytes())
            candidate = self.artifacts / f"RevGame-AB-{platform}-{source}"
            ab.stage(self.repo, platform, candidate)
            candidates[platform] = candidate

        # Windows 和 Linux 的可读文件允许使用各自换行，运行时映射须字节一致。
        (candidates["PC"] / ab.GENERATED[0]).write_bytes(b"mapping\r\n")
        receipt = candidates["WebGL"] / ab.SOURCE_FILE
        receipt.write_bytes(b"different commit\n")
        old_bundle = self.streaming / "PC/obsolete"
        old_bundle.write_bytes(b"obsolete")
        with self.assertRaisesRegex(ValueError, "源码回执不一致"):
            ab.install(self.repo, self.artifacts, source)
        self.assertTrue(old_bundle.exists())
        receipt.write_text(source, encoding="utf-8")
        binary_map = candidates["Android"] / ab.GENERATED[1]
        binary_map.write_bytes(b"different map")
        with self.assertRaisesRegex(ValueError, "公共资源映射或路径常量不一致"):
            ab.install(self.repo, self.artifacts, source)
        self.assertTrue(old_bundle.exists())
        binary_map.write_bytes(b"mapping\n")
        ab.install(self.repo, self.artifacts, source)
        self.assertFalse(old_bundle.exists())
        self.assertEqual(ab.missing_platforms(self.repo), [])
        for platform in ab.TARGETS:
            manifest = json.loads((self.streaming / platform / "BuildManifest.json").read_text(encoding="utf-8"))
            self.assertEqual(manifest[ab.INPUT_FIELD], fingerprint)
        self.assertFalse(ab.git(self.repo, "diff", "--cached", "--name-only", "--", *ab.RESOURCE_INPUTS))


if __name__ == "__main__":
    unittest.main()
