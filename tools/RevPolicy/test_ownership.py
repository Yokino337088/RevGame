"""用小型序列化资源树复现公共图集、嵌套引用和平台依赖回流。"""
import json
import unittest
from unittest.mock import patch

import ownership


RULES = {"roots": {"Pvp": ["pvp_"], "Endless": ["endless_"]}, "core": ["base", "common"],
         "paths": {"Pvp": ["Art/Pvp/"]}, "coreExceptions": [], "implicitOwners": {}, "required": {}}


class OwnershipTests(unittest.TestCase):
    """在 Actions 里验证正反例，消息必须能指向原始引用。"""

    def test_platform_chain(self):
        """找出间接回流，先报告离专属资源最近的内置包。"""
        doc = {"bundles": [{"name": value} for value in ("base", "common", "pvp_art")]}
        manifest = "Name: base\nDependency_0: common\nName: common\nDependency_0: pvp_art\nName: pvp_art"
        errors = list(ownership.platform_errors(RULES, doc, manifest))
        self.assertEqual(errors, [("REV142", "首包依赖可选资源：common → pvp_art")])
        self.assertFalse(list(ownership.platform_errors(RULES, doc, manifest.replace("Dependency_0: pvp_art", ""))))

    def test_unknown_bundle(self):
        """未命中前缀的新包必须由作者明确判断。"""
        doc = {"bundles": [{"name": "new_mode"}]}
        self.assertEqual(next(ownership.platform_errors(RULES, doc, "Name: new_mode"))[0], "REV141")

    def test_scene_and_nested_reference(self):
        """只允许制作场景中构建时会移除的 Duel 子树持有专属依赖。"""
        sample = (b"--- !u!1 &1\n  m_Name: Duel\n  - component: {fileID: 2}\n"
                  b"--- !u!4 &2\n  m_GameObject: {fileID: 1}\n  m_Father: {fileID: 0}\n  guid: " + b"a"*32 +
                  b"\n--- !u!1 &3\n  m_Name: Camera\n  guid: " + b"b"*32)
        self.assertEqual(ownership.scene_guids("Scenes/PvpDuelScene.unity", sample), {b"b"*32})
        self.assertEqual(len(ownership.scene_guids("Scenes/Menu.unity", sample)), 2)

    def test_public_atlas_and_prefab(self):
        """图集、映射、场景及未标记中间材质都要接受检查。"""
        root = "Game/Assets/"
        files = {ownership.RULES: json.dumps(RULES),
                 "Game/ProjectSettings/EditorBuildSettings.asset": "- enabled: 1\n    path: Assets/Scenes/Lobby.unity",
                 root + ownership.APP: "Art/Pvp/Icon|common|Icon\nAtlas|common|Atlas\nMenu|pvp_menu|Menu"}
        for index, (asset, bundle, ref) in enumerate([
                ("GameRes/Art/Pvp/Icon.png", "common", ""),
                ("GameRes/Atlas.spriteatlasv2", "common", "1"),
                ("GameRes/Menu.prefab", "pvp_menu", "1"),
                ("GameRes/Mid.mat", "", "3"),
                ("Scenes/Lobby.unity", "", "4")], 1):
            files[root + asset] = "guid: " + ref * 32
            files[root + asset + ".meta"] = f"guid: {str(index)*32}\n  assetBundleName: {bundle}\n"

        class Snapshot:
            """提供与索引相同的文件内容接口。"""

            def read(self, path, old=False):
                """测试所有文件都在内存中。"""
                return files[path].encode()

        snapshot = Snapshot()
        snapshot.files = set(files)
        with patch.object(ownership, "documents", lambda view, paths: ((p, view.read(p)) for p in paths)):
            issues = list(ownership.inspect_ownership(snapshot, "Game", [], force=True))
        self.assertEqual({row[1] for row in issues}, {"REV143", "REV145", "REV146"})
        self.assertTrue(any("Lobby.unity → GameRes/Mid.mat → GameRes/Menu.prefab" in row[2] for row in issues))
