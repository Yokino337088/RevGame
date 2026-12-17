"""用临时 Git 仓库验证自动补包的检测、三端汇集与失败边界。"""

import gzip
import hashlib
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
            # 模拟同一工程产出的平台包，允许坏包场景单独构造缺少公共文件的清单。
            if (self.assets / ab.READABLE_MAP).is_file():
                manifest[ab.GENERATED_FIELD] = ab.generated_digest(self.assets)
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

    def test_reuses_locally_published_android_and_only_installs_missing_platforms(self):
        """本机包与源码同推后，云端只补 PC/WebGL，且保留 Android 和已入库公共映射原字节。"""
        shader = self.assets / "GameShader/portal.shader"
        shader.parent.mkdir()
        shader.write_text("Shader", encoding="utf-8")
        ab.git(self.repo, "add", "--", shader.relative_to(self.repo).as_posix())
        fingerprint = ab.staged_resource_input(self.repo)
        self.assertNotEqual(fingerprint, ab.resource_input(self.repo))
        self.write_platform(self.streaming, "Android", b"local android")
        built = self.assets.parent / "AssetBundles/Android"
        built.mkdir(parents=True)
        (built / "BuildManifest.json").write_bytes((self.streaming / "Android/BuildManifest.json").read_bytes())
        text = b"ui/card|ui|card\n"
        for relative in ab.GENERATED:
            path = self.assets / relative
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(self.pack_map(text, 0) if relative == ab.PACKED_MAP else text)

        shader.write_text("Changed while building", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "未暂存"):
            ab.stamp_local(self.repo, "Android", fingerprint)
        ab.git(self.repo, "add", "--", shader.relative_to(self.repo).as_posix())
        with self.assertRaisesRegex(ValueError, "资源版本不同"):
            ab.stamp_local(self.repo, "Android", fingerprint)
        shader.write_text("Shader", encoding="utf-8")
        ab.git(self.repo, "add", "--", shader.relative_to(self.repo).as_posix())
        ab.stamp_local(self.repo, "Android", fingerprint)
        ab.stamp_local(self.repo, "Android", fingerprint)
        self.commit("本机发布 Android 与新 Shader")
        pending = ab.missing_platforms(self.repo)
        self.assertEqual(pending, ["PC", "WebGL"])

        source = ab.git(self.repo, "rev-parse", "HEAD").decode().strip()
        candidates = {}
        for platform in pending:
            candidate = self.artifacts / f"RevGame-AB-{platform}-{source}"
            self.write_platform(candidate / "StreamingAssets", platform, b"cloud bundle", fingerprint)
            (candidate / ab.SOURCE_FILE).write_text(source, encoding="utf-8")
            for relative in ab.GENERATED:
                path = candidate / relative
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(self.pack_map(text, 1) if relative == ab.PACKED_MAP else text.replace(b"\n", b"\r\n"))
            candidates[platform] = candidate

        # 合验失败时，已经入库的资源和仍待替换的平台都保留原样。
        readable_map = candidates["WebGL"] / ab.READABLE_MAP
        readable_map.write_bytes(b"other resource")
        with self.assertRaisesRegex(ValueError, "公共资源映射或路径常量不一致"):
            ab.install(self.repo, self.artifacts, source, pending)
        self.assertIn(b"old pack", (self.streaming / "PC/ui").read_bytes())
        readable_map.write_bytes(text)
        ab.install(self.repo, self.artifacts, source, pending)

        self.assertEqual(ab.missing_platforms(self.repo), [])
        staged = ab.git(self.repo, "diff", "--cached", "--name-only").decode().splitlines()
        self.assertTrue(staged)
        self.assertTrue(all("/StreamingAssets/PC/" in path or "/StreamingAssets/WebGL/" in path for path in staged))
        self.assertIn(b"local android", (self.streaming / "Android/ui").read_bytes())
        self.assertEqual((self.assets / ab.PACKED_MAP).read_bytes(), self.pack_map(text, 0))

    def test_single_download_at_root_installs_only_android(self):
        """单份 Android 产物落在下载根目录时，仍验证源码回执并原样复用 PC 和 WebGL。"""
        self.resource.write_bytes(b"new card")
        self.commit("修改资源")
        fingerprint = ab.resource_input(self.repo)
        map_text = b"ui/card|ui|card\n"
        for relative in ab.GENERATED:
            path = self.assets / relative
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(self.pack_map(map_text, 0) if relative == ab.PACKED_MAP else map_text)
        for platform in ("PC", "WebGL"):
            self.write_platform(self.streaming, platform, b"locally verified pack", fingerprint)
        self.commit("提交新版 PC、WebGL 及公共映射")
        source = ab.git(self.repo, "rev-parse", "HEAD").decode().strip()
        self.assertEqual(ab.missing_platforms(self.repo), ["Android"])
        self.write_platform(self.artifacts / "StreamingAssets", "Android", b"cloud pack", fingerprint)
        for relative in ab.GENERATED:
            path = self.artifacts / relative
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes((self.assets / relative).read_bytes())
        receipt = self.artifacts / ab.SOURCE_FILE
        receipt.write_text("wrong commit", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "源码回执不一致"):
            ab.install(self.repo, self.artifacts, source, ["Android"])
        self.assertIn(b"old pack", (self.streaming / "Android/ui").read_bytes())

        receipt.write_text(source, encoding="utf-8")
        ab.install(self.repo, self.artifacts, source, ["Android"])
        self.assertEqual(ab.missing_platforms(self.repo), [])
        staged = ab.git(self.repo, "diff", "--cached", "--name-only").decode().splitlines()
        self.assertTrue(staged)
        self.assertTrue(all("/StreamingAssets/Android/" in path for path in staged))

    def test_rebuild_when_generated_files_are_left_behind(self):
        """源资源指纹相同，旧清单未绑定映射或漏交路径常量时也要补建。"""
        fingerprint = ab.resource_input(self.repo)
        self.write_platform(self.streaming, "PC", b"old stamp", fingerprint)
        text = b"ui/card|ui|card\n"
        for relative in ab.GENERATED:
            path = self.assets / relative
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(self.pack_map(text, 0) if relative == ab.PACKED_MAP else text)
        self.write_platform(self.streaming, "Android", b"new stamp", fingerprint)
        self.assertCountEqual(ab.missing_platforms(self.repo), ["PC"])
        # 出包和自动补包共用同一份公共文件校验，不能只看包体摘要。
        ab.check_player(self.repo, "android")
        with self.assertRaisesRegex(ValueError, "公共文件摘要"):
            ab.check_player(self.repo, "windows")
        (self.assets / "Revolution/Generation/RevResPath.cs").write_bytes(b"old paths")
        self.assertCountEqual(ab.missing_platforms(self.repo), ["PC", "Android"])
        with self.assertRaisesRegex(ValueError, "公共文件摘要"):
            ab.check_player(self.repo, "android")
        self.resource.write_bytes(b"new resource")
        self.commit("源资源已更新，但尚未补包")
        with self.assertRaisesRegex(ValueError, "资源版本已落后"):
            ab.check_player(self.repo, "android")

    def test_stage_and_install_require_three_matching_outputs(self):
        """模拟 Unity 刚完成发布，验收只有三端同源、公共映射一致时才允许整批替换。"""
        source = ab.git(self.repo, "rev-parse", "HEAD").decode().strip()
        fingerprint = ab.resource_input(self.repo)
        map_text = b"ui/card|ui|card\n"
        for relative in ab.GENERATED:
            path = self.assets / relative
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(self.pack_map(map_text, 0) if relative == ab.PACKED_MAP else map_text)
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

        # 压缩头和可读文件换行可以不同，解压后须为同一份实际映射。
        (candidates["PC"] / ab.READABLE_MAP).write_bytes(map_text.replace(b"\n", b"\r\n"))
        (candidates["PC"] / ab.PACKED_MAP).write_bytes(self.pack_map(map_text, 1))
        receipt = candidates["WebGL"] / ab.SOURCE_FILE
        receipt.write_bytes(b"different commit\n")
        old_bundle = self.streaming / "PC/obsolete"
        old_bundle.write_bytes(b"obsolete")
        with self.assertRaisesRegex(ValueError, "源码回执不一致"):
            ab.install(self.repo, self.artifacts, source)
        self.assertTrue(old_bundle.exists())
        receipt.write_text(source, encoding="utf-8")
        binary_map = candidates["Android"] / ab.PACKED_MAP
        binary_map.write_bytes(self.pack_map(b"ui/other|ui|other\n", 0))
        with self.assertRaisesRegex(ValueError, "压缩资源映射与公共资源映射正文不一致"):
            ab.install(self.repo, self.artifacts, source)
        self.assertTrue(old_bundle.exists())
        packed = self.pack_map(map_text, 0)
        binary_map.write_bytes(packed[:-1] + bytes((packed[-1] ^ 1,)))
        with self.assertRaisesRegex(ValueError, "压缩资源映射格式、长度或摘要无效"):
            ab.install(self.repo, self.artifacts, source)
        self.assertTrue(old_bundle.exists())
        binary_map.write_bytes(packed)
        ab.install(self.repo, self.artifacts, source)
        self.assertFalse(old_bundle.exists())
        self.assertEqual(ab.missing_platforms(self.repo), [])
        for platform in ab.TARGETS:
            manifest = json.loads((self.streaming / platform / "BuildManifest.json").read_text(encoding="utf-8"))
            self.assertEqual(manifest[ab.INPUT_FIELD], fingerprint)
        self.assertFalse(ab.git(self.repo, "diff", "--cached", "--name-only", "--", *ab.RESOURCE_INPUTS))

    @staticmethod
    def pack_map(contents, mtime):
        """按运行时映射格式组装测试数据，时间字段用于模拟不同的 gzip 封装。"""
        compressed = gzip.compress(contents, mtime=mtime)
        return ab.MAP_HEADER.pack(b"RVMP", 1, len(contents), len(compressed), hashlib.sha256(compressed).digest()) + compressed


if __name__ == "__main__":
    unittest.main()
