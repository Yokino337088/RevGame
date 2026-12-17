"""用小型日志验证编译数据的统计口径，避免把缓存查询或排队当成执行。"""

import json
from pathlib import Path
import tempfile
import unittest

import compile_metrics as metrics


class CompileMetricsTests(unittest.TestCase):
    """只读取临时日志和无凭据的测试文件，不触发 Unity。"""

    def test_actions_and_trace_use_independent_windows(self):
        """同一动作的多条事件仅计一次，并行耗时按各自持续时间累加。"""
        with tempfile.TemporaryDirectory() as folder:
            bee = Path(folder)
            events = [{"msg": "init", "targets": ["ScriptAssembliesAndTypeDB"]}]
            for kind in ("enqueueNode", "runNodeAction", "noderesult"):
                events.append({"msg": kind, "annotation": "Csc Library/Bee/artifacts/Board.dll"})
            (bee / "tundra.log.json").write_text("\n".join(map(json.dumps, events)), encoding="utf-8")
            trace = [{"name": "Csc", "ph": "X", "dur": 1500000}, {"name": "Csc", "ph": "X", "dur": 500000}]
            (bee / "fullprofile.json").write_text(json.dumps({"traceEvents": trace}), encoding="utf-8")
            self.assertIn("| C# | 1 | 2.000 |", metrics.stage_table(bee))
            (bee / "fullprofile.json").write_text("{", encoding="utf-8")
            self.assertIn("| C# | 1 | — |", metrics.stage_table(bee))
            (bee / "tundra.log.json").unlink()
            self.assertIn("| C# | — | — |", metrics.stage_table(bee))

    def test_empty_machine_cache_and_changed_dll(self):
        """空目录或混入密钥的目录不保存，DLL 内容变化不能计作未触及。"""
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            self.assertFalse(metrics.machine_ready(root))
            dll = root / "Board.dll"
            dll.write_bytes(b"original")
            before = metrics.sample_dlls(root)
            dll.write_bytes(b"modified")
            self.assertNotEqual(before["Board.dll"][1], metrics.sample_dlls(root)["Board.dll"][1])
            self.assertTrue(metrics.machine_ready(root))
            (root / "fixture.keystore").touch()
            self.assertFalse(metrics.machine_ready(root))
