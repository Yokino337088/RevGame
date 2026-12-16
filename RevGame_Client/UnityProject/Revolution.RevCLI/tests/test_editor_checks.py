"""CI 验证组合操作的失败边界，不启动 Unity。"""
import sys
import unittest
from pathlib import Path
from unittest.mock import Mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from revautomation.editor_checks import read_batch, verify_compilation
from revautomation.errors import RevError


class EditorChecks(unittest.TestCase):
    """用固定回执模拟同会话域重载、过期诊断和错误动作。"""

    def client(self, **diagnostic):
        """生成目标编辑器和本轮重编响应，各用例仅覆盖待查字段。"""
        client = Mock(project=Path.cwd())
        endpoint = dict(playing=False, sessionId="current")
        client.endpoint.return_value = endpoint
        client.wait_ready.return_value = dict(success=True, endpoint=endpoint)
        status = dict(project=str(Path.cwd()), playing=False, compiling=False, updating=False)
        data = dict(sessionId="current", requestId="new", finished=True, failed=False, compiling=False, messages=[])
        data.update(diagnostic)
        client.call.side_effect = [dict(success=True, data=status), dict(success=True),
                                   dict(success=True, id="new"), dict(success=True, data=data)]
        return client

    def test_receipt(self):
        """只有两个等待和同一工单的最终诊断都成功才允许交付。"""
        client = self.client()
        result = verify_compilation(client)
        self.assertTrue(result["success"])
        self.assertEqual(client.wait_ready.call_count, 2)
        self.assertEqual([s["action"] for s in result["steps"]],
                         ["editor.status", "editor.refresh", "editor.wait", "editor.recompile",
                          "editor.wait", "editor.compilation"])

    def test_fail_closed(self):
        """过期、未结束、缺诊断和携带错误的回执都要保留详情。"""
        for change in (dict(requestId="old"), dict(sessionId="old"), dict(finished=False),
                       dict(compiling=True), dict(messages=None), dict(messages=[dict(type="Error")])):
            result = verify_compilation(self.client(**change))
            self.assertFalse(result["success"])
            self.assertEqual(result["diagnostic"]["data"]["sessionId"], change.get("sessionId", "current"))
        client = self.client()
        client.wait_ready.side_effect = TimeoutError("busy")
        self.assertFalse(verify_compilation(client)["success"])
        self.assertEqual(client.call.call_count, 2)

    def test_read_batch(self):
        """预检拒绝写入、构建和超限步骤，已执行批次不得丢项。"""
        client = Mock()
        action = "editor.status"
        manifest = dict(actions=[dict(id=action, readOnly=True, keys=[])])
        for actions in (["editor.refresh"], ["build.settings"], [action] * 65):
            with self.assertRaises(RevError):
                read_batch(client, actions, manifest)
        client.call.assert_not_called()
        data = dict(success=True, validateOnly=False, failed=0, results=[])
        client.call.return_value = dict(success=True, data=data)
        self.assertFalse(read_batch(client, [action], manifest)["success"])
        data["results"].append(dict(success=True, id="q0", action=action, dataJson="{}"))
        self.assertTrue(read_batch(client, [action], manifest)["success"])
