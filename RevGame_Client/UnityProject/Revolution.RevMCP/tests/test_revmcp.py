"""Behavioral regression tests for registration, real processes and MCP transport."""
import io
import json
import os
from pathlib import Path
import queue
import subprocess
import sys
import tempfile
import threading
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT), str(ROOT.parent / "Revolution.RevCLI")]
from revmcp.backends import Hub, call_external, external_specs, gm_line
from revmcp.schema import object_schema, validate
from revmcp.server import action_schema
from revmcp.workflow import run
from revautomation.client import RevError, RevCancelled


class FakeHub:
    timeout = .1
    def __init__(self):
        self.count = 0
        self.calls = []
    def discover(self, cancel=None):
        return dict(commands=[], actions=[dict(target="game", id=action, readOnly=readonly, inputSchema=object_schema()) for action, readonly in (("state", True), ("add", False), ("reset", False))])
    def validate_call(self, target, action, arguments, confirm, catalog):
        validate(arguments, object_schema())
    def call(self, target, action, arguments, confirm=False, cancel=None, catalog=None):
        self.calls.append(action)
        if action == "add":
            self.count += 1
        elif action == "reset":
            self.count = 0
        return dict(success=True, data={"count": self.count})


class RevMCPTests(unittest.TestCase):
    def test_mcp_summary_and_full_override_use_same_response_without_file(self):
        """摘要和 full 都就地返回，长响应也无需写工单。"""
        from revmcp.server import Server
        hub = FakeHub()
        original = {"success": True, "data": {"requestId": "build", "log": "x" * 9000}}
        hub.call = lambda *args: original
        saved = []
        hub.save = saved.append
        server = Server(hub, compact_tools=True)
        args = {"target": "game", "action": "state"}
        result = server._call({"name": "rev_call", "arguments": args}, None)
        summary = result["structuredContent"]
        self.assertTrue(summary["detailsTruncated"])
        self.assertEqual(summary["data"]["requestId"], "build")
        self.assertNotIn("reportPath", summary)
        self.assertEqual(saved, [])
        self.assertNotIn("xxxx", result["content"][0]["text"])
        full = server._call({"name": "rev_call", "arguments": dict(args, full=True)}, None)
        self.assertEqual(full["structuredContent"]["data"]["log"], original["data"]["log"])

    def test_schema_distinguishes_bool_and_number(self):
        with self.assertRaises(ValueError):
            validate(True, {"type": "integer"})
        with self.assertRaises(ValueError):
            validate({"typo": 2}, object_schema())

    def test_gm_parameters_preserve_unicode_and_argument_boundaries(self):
        command = dict(name="测试/文本", inputSchema=object_schema({"arg0": {"type": "string"}}, ["arg0"]))
        self.assertEqual(gm_line(command, {"arg0": "中文 空格"}), '测试/文本 "中文 空格"')
        with self.assertRaises(RevError):
            gm_line(command, {"arg0": 'has " quote'})

    def test_gm_positional_holes_are_rejected(self):
        command = dict(name="test", inputSchema=object_schema({"arg0": {"type": "integer"}, "arg1": {"type": "integer"}}))
        with self.assertRaises(RevError):
            gm_line(command, {"arg1": 4})

    def test_plan_checks_entire_contract_before_mutation(self):
        hub = FakeHub()
        with self.assertRaises(ValueError):
            run(hub, {"steps": [dict(target="game", action="add"), dict(target="game", action="state", arguments={"typo": 1})]})
        self.assertEqual(hub.calls, [])

    def test_plan_asserts_business_state_and_cleans_up(self):
        hub = FakeHub()
        report = run(hub, {"steps": [dict(target="game", action="add"), dict(target="game", action="state", expect=[dict(path="/data/count", equals=1)])], "finally": [dict(target="game", action="reset")]})
        self.assertTrue(report["success"])
        self.assertEqual(hub.count, 0)

    def test_plan_passes_native_batch_payload_reference_to_editor(self):
        hub = FakeHub()
        hub.discover = lambda *args: {"commands": [], "actions": [
            dict(target="editor", id="batch.call", readOnly=False, keys=["steps"])]}
        args = {"steps": [
            {"id": "mesh", "action": "gameobject.find", "payload": {"query": "Canvas"}},
            {"action": "ui.layout", "payload": {"id": {"$ref": "mesh#/data/items/0/id"}}}]}
        seen = []
        hub.validate_call = lambda target, action, data, *_: self.assertEqual(data, args)
        hub.call = lambda target, action, data, *_: seen.append(data) or {"success": True}
        report = run(hub, {"steps": [dict(target="editor", action="batch.call", arguments=args)]})
        self.assertTrue(report["success"])
        self.assertEqual(seen, [args])

    def test_editor_batch_action_propagates_inner_failure(self):
        class Editor:
            def call(self, action, arguments, confirm, cancel=None):
                return {"success": True, "data": {"success": False, "failed": 1}}

        hub = Hub.__new__(Hub)
        hub.editor = Editor()
        spec = dict(target="editor", id="batch.call", keys=["steps"])
        result = hub._call("editor", "batch.call", {"steps": [{"action": "editor.status"}]}, catalog={"actions": [spec]})
        self.assertFalse(result["success"])
        self.assertEqual(result["error"], "BatchStepFailed")
        self.assertEqual(result["data"]["failed"], 1)

    def test_failed_assertion_still_cleans_up(self):
        hub = FakeHub()
        report = run(hub, {"steps": [dict(target="game", action="add", expect=[dict(path="/data/count", equals=9)])], "finally": [dict(target="game", action="reset")]})
        self.assertFalse(report["success"])
        failure = report["steps"][0]["response"]
        self.assertEqual(failure["error"], "AssertionFailed")
        self.assertEqual(failure["assertion"], {"path": "/data/count", "equals": 9})
        self.assertEqual(failure["data"]["count"], 1)
        self.assertEqual(hub.count, 0)

    def test_backend_failure_keeps_original_error_and_runs_cleanup(self):
        class FailingHub(FakeHub):
            def call(self, target, action, arguments, confirm=False, cancel=None, catalog=None):
                response = super().call(target, action, arguments, confirm, cancel, catalog)
                if action == "add":
                    response.update(success=False, error="BackendRejected", message="Fixture unavailable")
                return response

        hub = FailingHub()
        report = run(hub, {
            "steps": [dict(target="game", action="add", expect=[dict(path="/data/count", equals=2)])],
            "finally": [dict(target="game", action="reset")],
        })
        self.assertFalse(report["success"])
        self.assertEqual(report["steps"][0]["response"]["error"], "BackendRejected")
        self.assertEqual(report["steps"][0]["response"]["message"], "Fixture unavailable")
        self.assertTrue(report["cleanup"][0]["response"]["success"])
        self.assertEqual(hub.calls, ["add", "reset"])

    def test_until_timeout_keeps_last_observation_and_runs_cleanup(self):
        hub = FakeHub()
        condition = {"path": "/data/count", "equals": 2}
        report = run(hub, {
            "steps": [dict(target="game", action="add"),
                      dict(target="game", action="state", until=dict(condition, timeoutSeconds=.01), expect=[condition])],
            "finally": [dict(target="game", action="reset")],
        })
        self.assertFalse(report["success"])
        failure = report["steps"][1]["response"]
        self.assertEqual(failure["error"], "ConditionTimeout")
        self.assertEqual(failure["data"]["count"], 1)
        self.assertTrue(report["cleanup"][0]["response"]["success"])
        self.assertEqual(hub.count, 0)

    def test_readiness_binding_and_adjacent_reuse(self):
        """宿主声明的只读就绪动作只执行一次；相邻复用仍独立判断，不能跨写入或清理。"""
        class WaitHub(FakeHub):
            """以实际目录约定模拟同一份就绪回执。"""
            timeout = 60

            def discover(self, cancel=None):
                """同一目标同时登记快照和带等待的入口。"""
                catalog = super().discover(cancel)
                catalog["actions"][0]["readyWait"] = "observe"
                catalog["actions"].append(dict(target="game", id="observe", readOnly=True))
                return catalog

            def call(self, target, action, arguments, confirm=False, cancel=None, catalog=None):
                """记录真实选择的命令，返回可供两次断言的同一快照。"""
                self.calls.append(action)
                return dict(success=True, data={"ready": True, "count": 3})

        first = dict(id="a", target="game", action="state", until=dict(path="/data/ready", equals=True))
        reuse = dict(target="game", action="state", reuse="a", expect=[dict(path="/data/count", equals=4)])
        hub = WaitHub()
        result = run(hub, {"steps": [first, reuse], "finally": [dict(target="game", action="reset")]})
        self.assertEqual(hub.calls, ["observe", "reset"])
        self.assertEqual(result["steps"][0]["waitAction"], "observe")
        self.assertEqual(result["steps"][1]["polls"], 0)
        self.assertEqual(result["steps"][1]["response"]["error"], "AssertionFailed")
        self.assertTrue(result["steps"][0]["response"]["success"])
        with self.assertRaises(RevError):
            run(hub, {"steps": [first, dict(target="game", action="add"), reuse]})
        with self.assertRaises(RevError):
            run(hub, {"steps": [first], "finally": [reuse]})

    def test_adaptive_backoff_and_progress(self):
        """慢任务退避，真实进度变化后缩短等待，显式固定间隔保持不变。"""
        from revmcp.workflow import next_interval
        until = dict(path="/data/ready", equals=True)
        result = dict(data=dict(ready=False, progress=0))
        marker, delay = next_interval(until, result, None, 0)
        self.assertEqual(delay, .04)
        self.assertEqual(next_interval(until, result, marker, delay)[1], .08)
        result["data"]["progress"] = .5
        self.assertEqual(next_interval(until, result, marker, .2)[1], .04)
        self.assertEqual(next_interval(dict(until, intervalSeconds=.12), result, None, 0)[1], .12)


    def test_mutation_cannot_be_retried_by_until(self):
        hub = FakeHub()
        with self.assertRaises(RevError):
            run(hub, {"steps": [dict(target="game", action="add", until=dict(path="/data/count", equals=2))]})
        self.assertEqual(hub.calls, [])

    def test_cancellation_runs_cleanup_without_cancelled_token(self):
        class CancelHub(FakeHub):
            def call(self, target, action, arguments, confirm=False, cancel=None, catalog=None):
                if action == "add":
                    raise RevCancelled("cancelled")
                if cancel is not None:
                    raise AssertionError("Cleanup received cancelled token")
                return super().call(target, action, arguments, confirm, cancel, catalog)
        hub = CancelHub()
        report = run(hub, {"steps": [dict(target="game", action="add")], "finally": [dict(target="game", action="reset")]})
        self.assertFalse(report["success"])
        self.assertTrue(report["cancelled"])
        self.assertEqual(hub.calls, ["reset"])

    def test_dynamic_editor_schema_keeps_arrays_as_arrays(self):
        schema = action_schema(dict(keys=["changes", "steps", "repeat"]), {"parameterTypes": {"changes": "array"}})
        validate({"changes": [], "steps": [], "repeat": 3}, schema)

    def test_actual_python_tool_receives_json_stdin_not_shell(self):
        with tempfile.TemporaryDirectory() as folder:
            script = Path(folder) / "echo.py"
            script.write_text("import json,sys\nprint(json.dumps(json.load(sys.stdin),ensure_ascii=False))", encoding="utf-8")
            spec = dict(name="echo", command=[sys.executable, str(script)], cwd=folder, inputSchema=object_schema({"text": {"type": "string"}}, ["text"]))
            manifest = Path(folder) / "tools.json"
            manifest.write_text(json.dumps(dict(version=1, tools=[spec])), encoding="utf-8")
            specs = external_specs(manifest)
            result = call_external(specs[0], {"text": "中文 $(secret) & | >"}, False, None)
            self.assertTrue(result["success"])
            self.assertEqual(result["data"]["text"], "中文 $(secret) & | >")

    def test_external_nonzero_exit_and_explicit_failure_are_failures(self):
        with tempfile.TemporaryDirectory() as folder:
            spec = dict(command=[sys.executable, "-c", "print('{\"success\":false}')"], cwd=folder, inputSchema=object_schema())
            self.assertFalse(call_external(spec, {}, False, None)["success"])
            spec["command"] = [sys.executable, "-c", "import sys; print('{}');sys.exit(3)"]
            self.assertEqual(call_external(spec, {}, False, None)["exitCode"], 3)

    def test_external_confirmation_happens_before_starting_process(self):
        spec = dict(command=["missing-executable"], inputSchema=object_schema(), confirm=True)
        with self.assertRaises(RevError):
            call_external(spec, {}, False, None)

    def test_mcp_stdio_real_initialize_discovery_call_and_cancellation(self):
        """实际 stdio 调用及取消都不创建旧配置指定的工单目录。"""
        with tempfile.TemporaryDirectory() as folder:
            script = Path(folder) / "tool.py"
            script.write_text("import sys,json,time\na=json.load(sys.stdin)\ntime.sleep(a.get('seconds',0))\nprint(json.dumps(a))", encoding="utf-8")
            manifest = Path(folder) / "tools.json"
            manifest.write_text(json.dumps(dict(version=1, tools=[dict(name="echo", description="Echo test fixture", command=[sys.executable, str(script)], cwd=folder, inputSchema=object_schema({"seconds": {"type": "number"}}))])), encoding="utf-8")
            process = subprocess.Popen([sys.executable, str(ROOT / "rev_mcp.py"), "--external-manifest", str(manifest), "--reports", str(Path(folder) / "reports"), "serve"], cwd=folder, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
            output = queue.Queue()
            reader = threading.Thread(target=lambda: [output.put(line) for line in iter(process.stdout.readline, b"")], daemon=True); reader.start()
            def send(value):
                process.stdin.write(json.dumps(value).encode() + b"\n"); process.stdin.flush()
            def receive():
                return json.loads(output.get(timeout=10))
            try:
                send(dict(jsonrpc="2.0", id=1, method="initialize", params=dict(protocolVersion="2025-11-25", capabilities={}, clientInfo=dict(name="test", version="1"))))
                self.assertEqual(receive()["result"]["serverInfo"]["name"], "Revolution.RevMCP")
                send(dict(jsonrpc="2.0", method="notifications/initialized"))
                send(dict(jsonrpc="2.0", id=2, method="tools/list"))
                tools = receive()["result"]["tools"]
                # 可发现的浏览器和项目工具会随连接扩展。验证 stdio 的固定入口和工具名唯一性。
                names = {tool["name"] for tool in tools}
                self.assertEqual(len(names), len(tools))
                self.assertTrue({"rev_discover", "rev_call", "rev_run"} <= names)
                self.assertEqual(sum(t["name"].startswith("cli_player_") for t in tools), 3)
                tool = next(t for t in tools if t["name"].startswith("cli_echo_"))
                send(dict(jsonrpc="2.0", id=3, method="tools/call", params=dict(name=tool["name"], arguments=dict(arguments={"seconds": 0}))))
                result = receive()["result"]
                self.assertFalse(result["isError"])
                self.assertEqual(result["structuredContent"]["data"]["seconds"], 0)
                send(dict(jsonrpc="2.0", id=4, method="tools/call", params=dict(name=tool["name"], arguments=dict(arguments={"seconds": 30}))))
                send(dict(jsonrpc="2.0", method="notifications/cancelled", params=dict(requestId=4, reason="test")))
                self.assertTrue(receive()["result"]["isError"])
                self.assertFalse((Path(folder) / "reports").exists())
            finally:
                process.stdin.close(); process.wait(timeout=15)
                errors = process.stderr.read().decode(errors="replace")
                process.stdout.close(); process.stderr.close()
                self.assertEqual(process.returncode, 0, errors)


if __name__ == "__main__":
    unittest.main()
