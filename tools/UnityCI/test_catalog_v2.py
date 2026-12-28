"""用隔离的 Unity 文本主清单及真实 RVMP 编码回归 V2，绝不访问网络或改动工程。"""

import base64
import copy
import gzip
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import release_asset_bundles as ab
import resource_catalog as v2
import resource_groups as groups


def packed_map(text):
    """构造与 RevResMapCodec 版本一兼容的二进制映射，保留真实长度与压缩数据摘要。"""
    plain = text.encode("utf-8")
    compressed = gzip.compress(plain, mtime=0)
    head = v2.HEADER.pack(b"RVMP", 1, len(plain), len(compressed), hashlib.sha256(compressed).digest())
    return base64.b64encode(head + compressed).decode("ascii")


def write_paths(assets, directories):
    """为独立测试创建真实目录元数据和与之对应的生成常量，保留其它测试源码。"""
    declarations = []
    for directory in directories:
        field = directory.replace("/", "_")
        declarations.append(f'public const string {field} = "{directory}/";')
        folder = assets / "GameRes" / directory
        folder.mkdir(exist_ok=True, parents=True)
        folder.with_suffix(".meta").write_text("fileFormatVersion: 2\nfolderAsset: yes\n", encoding="utf-8")
    target = assets / v2.CONSTANTS
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_text("\n".join(["namespace Revolution", "{", "public static class RevResPath", "{",
                                *declarations, "}", "}", ""]), encoding="utf-8")


def install_file(name, tags, edges=()):
    """同名模拟包的文件摘要保持可复算，依赖与分组总是显式数组。"""
    return dict(name=name, groups=list(tags), dependencies=list(edges), size=len(name),
                sha256=hashlib.sha256(name.encode()).hexdigest())


class ResourceCatalogTests(unittest.TestCase):
    """单独覆盖资源合同的允许与拒绝边界，不通过修改真实游戏目录来模拟失败。"""

    def setUp(self):
        """装配主包、两组共享文件和单独玩法。"""
        self.tags = ("Endless", "Memories")
        self.plan = dict(schema=2, platform="PC", compatibility=v2.compatibility("PC", self.tags),
                         map=packed_map("UI/Card|cards|card\nUI/Frame|shared|frame\nUI/Start|core|start\n"),
                         files=[install_file("cards", ["Endless"], ["shared"]), install_file("core", []),
                                install_file("shared", self.tags, ["core"])])

    def test_addresses_can_move_without_reducing_coverage(self):
        """允许核心内容及依赖更新、同组改包、包内换名、新逻辑键和扩展可达组。"""
        after = copy.deepcopy(self.plan)
        after["files"][1]["sha256"] = "9" * 64
        after["files"].append(install_file("store", ["Endless"], ["core"]))
        after["map"] = packed_map("UI/Card|store|new/picture\nUI/Frame|shared|frame\n"
                                  "UI/Start|core|start\nUI/New|cards|new\n")
        v2.check_upgrade(self.plan, after, self.tags)
        after["map"] = packed_map("UI/Card|shared|wide\nUI/Frame|core|permanent\nUI/Start|core|start\n")
        v2.check_upgrade(self.plan, after, self.tags)
        self.assertNotEqual(v2.digest(v2.encode(after)), v2.digest(v2.encode(self.plan)))
        self.assertEqual(after["compatibility"], self.plan["compatibility"])

    def test_refuse_address_loss_or_smaller_access_set(self):
        """旧客户端会继续用原有逻辑名，不能删除、从核心赶到可选组或失去共享入口。"""
        for text in ("UI/Card|cards|card\nUI/Start|core|start",
                     "UI/Card|cards|card\nUI/Frame|shared|frame\nUI/Start|cards|start",
                     "UI/Card|cards|card\nUI/Frame|cards|frame\nUI/Start|core|start"):
            with self.subTest(text=text), self.assertRaises(ValueError):
                v2.check_upgrade(self.plan, dict(self.plan, map=packed_map(text)), self.tags)

    def test_reject_invalid_map_and_metadata(self):
        """路径逃逸、大小错误、重复别名、无效提取和未知包都必须在签发之前失败。"""
        for text in ("UI/Card|bad|name", "UI/Card|core|../outside", "UI//Card|core|card",
                     "UI/../Card|core|name", "UI/Card|core|a\nUI/card|core|b", "UI/Card|core|a|other"):
            with self.subTest(text=text), self.assertRaises(ValueError):
                v2.validate(dict(self.plan, map=packed_map(text)), self.tags)
        data = bytearray(base64.b64decode(self.plan["map"]))
        data[-1] ^= 1
        with self.assertRaises(ValueError):
            v2.unpack(data)
        with self.assertRaises(ValueError):
            v2.unpack(b"x" * (v2.MAX_RVMP + 1))
        with self.assertRaises(ValueError):
            v2.validate(dict(self.plan, compatibility="1" * 64), self.tags)
        with self.assertRaises(ValueError):
            v2.validate(self.plan, ["Endless"])

    def test_edges_closure_and_sizes(self):
        """每条直接边都要受分组和闭包限制，不能把共享包反向拖回核心。"""
        for index, changes in ((1, {"groups": list(self.tags)}), (1, {"dependencies": ["cards"]}), (0, {"dependencies": ["missing"]}),
                               (0, {"size": v2.MAX_BUNDLE + 1}), (0, {"groups": ["unknown"]}),
                               (2, {"dependencies": ["cards"]}), (2, {"groups": ["Memories", "Endless"]}),
                               (1, {"dependencies": ["core"]}), (0, {"dependencies": ["core", "core"]})):
            bad = copy.deepcopy(self.plan)
            bad["files"][index].update(changes)
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                v2.validate(bad, self.tags)
        # 单链虽无环，但过长时其全图传递依赖总量同样不受控。
        with self.assertRaisesRegex(ValueError, "传递依赖"):
            v2.closures({str(i): [str(i - 1)] if i else [] for i in range(730)})

    def test_download_grant_does_not_reclassify_core(self):
        """预算端只认许可，用单独的 Core 标签给现网预算入口授权。安装清单仍是空数组。"""
        original = v2.encode(self.plan)
        version = v2.digest(original)
        data = v2.grant(self.plan, version)
        grant = json.loads(data)
        self.assertNotEqual(v2.digest(data), version)
        self.assertEqual(original, v2.encode(self.plan))
        self.assertEqual(self.plan["files"][1]["groups"], [])
        self.assertTrue(all(item["groups"] for item in grant["files"]))
        self.assertEqual(grant["resourceVersion"], version)
        self.assertTrue(any(item["groups"] == ["Core"] for item in grant["files"]))

    def test_true_build_manifest_and_rvmp_contract(self):
        """读取实际格式的 Unity 清单。可选依赖共享且不丢分组，意外引入 Core 切断发布。"""
        folder = self.enterContext(tempfile.TemporaryDirectory())
        assets = Path(folder).resolve() / "Assets"
        target = assets / "StreamingAssets/PC"
        target.mkdir(parents=True)
        write_paths(assets, ["UI"])
        text = "UI/Card|cards|card\nUI/Frame|shared|frame\nUI/Start|ui_loading|start\n"
        for name, data in ((v2.PACKED_MAP, base64.b64decode(packed_map(text))), (v2.READABLE_MAP, text.encode()),
                           (ab.GENERATED[3], b"// fixture")):
            item = assets / name
            item.parent.mkdir(exist_ok=True, parents=True)
            item.write_bytes(data)
        manifest = target / "PC.manifest"
        graph = ("Name: cards\nDependency_0: shared\nName: shared\nDependency_0: font_cjk\n"
                 "Name: font_cjk\nName: ui_loading\nDependency_0: font_cjk\n")
        manifest.write_text(graph, encoding="utf-8")
        files = [dict(install_file(name, []), manifestSha256="b" * 64)
                 for name in ("cards", "shared", "ui_loading", "font_cjk")]
        build = dict(platform="StandaloneWindows64", integrityVersion=1, bundles=files, mainSha256="a" * 64,
                     mainManifestSha256="b" * 64, revGameGeneratedSha256=ab.generated_digest(assets))
        (target / "BuildManifest.json").write_bytes(v2.encode(build))
        with patch.object(groups, "ROOTS", {"Endless": ("cards",), "Memories": ("shared",)}), \
                patch.object(groups, "OWNERSHIP", {"core": ["font_cjk", "ui_loading"]}):
            plan = groups.catalog(target)
            self.assertEqual(plan["files"][0]["dependencies"], ["shared"])
            self.assertEqual(plan["files"][2]["groups"], ["Endless", "Memories"])
            manifest.write_text(graph + "Dependency_1: shared\n", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "回流"):
                groups.catalog(target)
