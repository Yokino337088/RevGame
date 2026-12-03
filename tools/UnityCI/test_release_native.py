"""验证 DLL 构建输入、PE 架构和待回写回执的拒绝分支。"""

import json
from pathlib import Path
import struct
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import native_windows as native


class NativeWindowsTests(unittest.TestCase):
    """用小型夹具测试来源和摘要，真实 DLL 与原生回归由 CMake 任务验证。"""

    def test_generated_header_is_not_a_source(self):
        """回写生成头不会反复触发重建，真实 C++ 输入变化会改变指纹。"""
        source = b"100644 blob a\tRevGame_Client/RevGameCore/Source/DuelWorld.cpp\0"
        header = native.HEADER.encode()
        with patch.object(native, "git", return_value=source + b"100644 blob b\t" + header + b"\0"):
            first = native.input_digest()
        with patch.object(native, "git", return_value=source + b"100644 blob c\t" + header + b"\0"):
            self.assertEqual(native.input_digest(), first)
        with patch.object(native, "git", return_value=source.replace(b"blob a", b"blob d")):
            self.assertNotEqual(native.input_digest(), first)

    def test_candidate_must_match_source_and_bytes(self):
        """候选验证接受本轮的 x64 DLL，并拒绝不同源指纹、内容改写和其它架构。"""
        with TemporaryDirectory() as temporary:
            root = Path(temporary)
            executable = bytearray(88)
            executable[:2] = b"MZ"
            struct.pack_into("<I", executable, 60, 64)
            executable[64:70] = b"PE\x00\x00\x64\x86"
            struct.pack_into("<H", executable, 86, 0x2000)
            dll = root / "RevGameCore.dll"
            dll.write_bytes(executable)
            for product in (native.HEADER, native.MANAGED):
                (root / Path(product).name).write_text("generated\n", encoding="utf-8")
            receipt = root / "WindowsBuild.json"
            data = {"version": 1, "sourceCommit": "c" * 40, "inputSha256": "a" * 64,
                    "replayFingerprint": "7e93f73e",
                    "files": {path: native.file_digest(root / Path(path).name) for path in native.PRODUCTS}}
            receipt.write_text(json.dumps(data), encoding="utf-8")
            with patch.object(native, "input_digest", return_value="b" * 64):
                with self.assertRaisesRegex(ValueError, "当前源码不匹配"):
                    native.validate(receipt, root)
            with patch.object(native, "input_digest", return_value=data["inputSha256"]):
                self.assertEqual(native.validate(receipt, root), data)
                executable[68:70] = b"\x4c\x01"
                dll.write_bytes(executable)
                with self.assertRaisesRegex(ValueError, "文件摘要不匹配"):
                    native.validate(receipt, root)
                data["files"][native.PLUGIN] = native.file_digest(dll)
                receipt.write_text(json.dumps(data), encoding="utf-8")
                with self.assertRaisesRegex(ValueError, "Windows x64 DLL"):
                    native.validate(receipt, root)
