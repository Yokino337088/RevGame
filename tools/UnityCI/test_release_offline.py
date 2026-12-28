"""Actions 离线分发回归，隔离目录、模拟签名包的成员和清单，无需启动 Unity。"""

import json
import resource_groups
from pathlib import Path
import struct
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZipFile
import zlib

import gameci_release
import offline_delivery
import release
import resource_catalog as v2
from test_catalog_v2 import packed_map


class OfflineDeliveryTests(unittest.TestCase):
    """用独立的临时检出覆盖普通、离线、回退、损坏和提前终止。"""

    def setUp(self):
        """源包带原生 CRC 和加载页依赖，测试结束由临时目录统一回收。"""
        root = tempfile.TemporaryDirectory()
        self.addCleanup(root.cleanup)
        self.root = Path(root.name).resolve()
        project = self.root / "project"
        self.streaming = project / "Assets/StreamingAssets"
        self.folder = self.streaming / "Android"
        self.folder.mkdir(parents=True)
        (self.streaming / "PC").mkdir()
        (self.streaming / "PC/PC").write_bytes(b"UnityFS\0pc")
        (self.streaming / "PC.meta").write_bytes(b"guid: pc")
        (project / "ProjectSettings").mkdir()
        (project / "Assets/Editor").mkdir()
        self.stash = self.root / ".revgame-gameci-streaming"
        entry = project / "Assets/Editor/RevGameGameCiRelease.cs"
        for context in (patch.object(release, "PROJECT", project),
                        patch.multiple(gameci_release, STASH=self.stash, ENTRY=entry, KEYSTORE=project / "temp.keystore")):
            context.start()
            self.addCleanup(context.stop)
        doc = dict(platform="Android", integrityVersion=1, bundles=[])
        for name in ("Android", "ui_loading", "font", "arena"):
            body = name.encode() * 20000
            file = self.folder / name
            file.write_bytes(self.bundle(body))
            deps = "\n- /cloud/Android/font" if name == "ui_loading" else " []"
            meta = self.folder / (name + ".manifest")
            meta.write_text(f"CRC: {zlib.crc32(body)}\nDependencies:{deps}\n", encoding="utf-8")
            if name == "Android":
                doc.update(mainSha256=release.file_hash(file), mainManifestSha256=release.file_hash(meta))
            else:
                doc["bundles"].append(dict(name=name, sha256=release.file_hash(file),
                                           manifestSha256=release.file_hash(meta), size=file.stat().st_size))
        (self.folder / "BuildManifest.json").write_text(json.dumps(doc), encoding="utf-8")
        self.before = release.bundle_inventory(self.streaming, "Android", "Android")

    @staticmethod
    def bundle(body):
        """生成一个原始块和一个序列化节点，大小足以经过离线压缩。"""
        header = b"UnityFS\0\0\0\0\x085.x.x\0" + b"2022.3.15f1\0"
        info = bytes(16) + struct.pack(">IIIHIQQI", 1, len(body), len(body), 0, 1, 0, len(body), 4) + b"CAB-test\0"
        return (header + struct.pack(">QIII", 128 + len(body), len(info), len(info), 0x240)).ljust(64, b"\0") + info.ljust(64, b"\0") + body

    def restored(self):
        """每条用例都核对其它平台和原始 Android 目录恢复。"""
        gameci_release.restore()
        self.assertEqual(self.before, release.bundle_inventory(self.streaming, "Android", "Android"))
        self.assertEqual((self.streaming / "PC/PC").read_bytes(), b"UnityFS\0pc")
        self.assertTrue((self.streaming / "PC.meta").exists())
        self.assertFalse(self.stash.exists())

    def test_lite_before_offline_and_restore(self):
        """模拟签名目录的网络读取，确认剥离顺序、保留主包和失败收尾。"""
        source = json.loads((self.folder / "BuildManifest.json").read_bytes())
        files = [dict(name=row["name"], size=row["size"], sha256=row["sha256"],
                      groups=["Endless"] if row["name"] == "arena" else [],
                      dependencies=["font"] if row["name"] == "ui_loading" else [])
                 for row in sorted(source["bundles"], key=lambda item: item["name"])]
        plan = dict(schema=2, platform="Android", compatibility=v2.compatibility("Android", ["Endless"]),
                    map=packed_map("UI/Start|ui_loading|start\nCombat/Area|arena|arena\n"), files=files)
        # 签名由 test_revpatch 的隔离 Git 发布回归验证，这里验证物理剥离与离线转换不丢元数据。
        delivery = dict(plan, version=v2.digest(resource_groups.encode(plan)), generation=1)
        with patch.object(resource_groups, "catalog", return_value=plan), \
             patch.object(resource_groups, "published_commit", return_value="a" * 40), \
             patch.object(resource_groups, "published_delivery", return_value=delivery):
            gameci_release.prepare("Android", "Android", offline=True, package_mode="Lite")
        self.assertFalse((self.folder / "arena").exists())
        self.assertTrue((self.folder / "Android").exists())
        self.assertTrue((self.folder / "ui_loading").exists())
        self.assertEqual(json.loads((self.folder / "BuildManifest.json").read_bytes())["delivery"], delivery)
        gameci_release.restore()
        self.assertEqual(self.before, release.bundle_inventory(self.streaming, "Android", "Android"))

    def test_default_does_not_compress(self):
        """默认 Android 入口仍为入库原文件。"""
        with patch.object(offline_delivery, "stage", side_effect=AssertionError):
            gameci_release.prepare("Android", "Android")
        self.assertEqual(self.before, release.bundle_inventory(self.streaming, "Android", "Android"))
        self.restored()

    def test_optional_candidate_and_apk(self):
        """成品必须只带正确版本，加载页及其依赖仍为原格式。"""
        gameci_release.prepare("Android", "Android", offline=True)
        receipt = json.loads((self.stash / gameci_release.INVENTORY_NAME).read_text(encoding="utf-8"))
        self.assertEqual(receipt["sourceFiles"], self.before)
        self.assertEqual({k for k in self.before if receipt["files"][k] != self.before[k]}, {"arena", "BuildManifest.json"})
        offline_delivery.verify(self.streaming, self.stash, receipt)
        apk = self.root / "fixture.zip"
        with ZipFile(apk, "w") as package:
            for library in ("libil2cpp.so", "libunity.so", "libRevGameCore.so"):
                package.writestr("lib/arm64-v8a/" + library, b"fixture")
            for file in self.folder.iterdir():
                package.write(file, "assets/Android/" + file.name)
        release.check_android(apk, receipt["files"])
        with self.assertRaises(ValueError):
            release.check_android(apk, self.before)
        (self.folder / "arena").write_bytes(b"corrupt")
        with self.assertRaises(ValueError):
            offline_delivery.verify(self.streaming, self.stash, receipt)
        self.restored()

    def test_failure_uses_verified_source(self):
        """压缩不可用时使用原包，源字节不符则绝不放行。"""
        with patch.object(offline_delivery.offline_bundle, "prepare", side_effect=OSError("full")):
            gameci_release.prepare("Android", "Android", offline=True)
        self.assertEqual(self.before, release.bundle_inventory(self.streaming, "Android", "Android"))
        self.restored()
        (self.folder / "arena").write_bytes(b"invalid")
        with self.assertRaises(ValueError):
            gameci_release.prepare("Android", "Android", offline=True)

    def test_interrupted_swap(self):
        """首个目录改名后中断，恢复入口仍能找回原包。"""
        backup = self.stash / "offline/original"
        backup.mkdir(parents=True)
        self.folder.rename(backup / "Android")
        self.restored()
