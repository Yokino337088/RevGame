"""活动订阅、日志上下文、并发、断言失败、取消与脱敏的回归。"""
import json
from pathlib import Path
import sys
import tempfile
import threading
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT), str(ROOT.parent / "Revolution.RevCLI")]
from revmcp.activity import Activity, ActivityPublisher
from revmcp.backends import Hub
from revmcp.workflow import run
from revmcp.schema import object_schema
from revmcp.server import Server
from revautomation.client import RevCancelled, RevError
from test_revmcp import FakeHub


class ActivityTests(unittest.TestCase):
    def test_start_is_visible_before_completion_and_updates_same_identity(self):
        """观察者先收到 Running，再收到相同 ID 的终态。"""
        records = []
        activity = Activity(records.append)
        ticket = activity.start("gm", "测试/加金币", {"arg0": 3})
        self.assertEqual(records[0]["state"], "Running")
        activity.finish(ticket, dict(success=True))
        self.assertEqual(records[0]["id"], records[1]["id"])
        self.assertEqual(records[1]["state"], "Succeeded")
        self.assertEqual(records[1]["action"], "测试/加金币")

    def test_nested_json_credentials_and_image_payload_are_hidden(self):
        """发送给窗口前移除敏感字段和图像正文。"""
        records = []
        activity = Activity(records.append)
        ticket = activity.start("game", "login", {"argumentsJson": json.dumps({"token": "secret-value", "password": "pw-value", "count": 2})})
        activity.finish(ticket, dict(success=True, data={"base64": "large-image-value", "authorization": "credential-value"}))
        raw = json.dumps(records)
        for secret in ("secret-value", "pw-value", "large-image-value", "credential-value"):
            self.assertNotIn(secret, raw)
        self.assertIn("count", raw)

    def test_publish_failure_does_not_change_business_result(self):
        """活动端点掉线后，调用端仍可完成日志收尾。"""
        def offline(_row):
            """模拟已关闭的本机诊断端点。"""
            raise OSError("listener closed")

        activity = Activity(offline)
        ticket = activity.start("cli", "echo")
        activity.finish(ticket, dict(success=True))
        self.assertEqual(activity.last_error, "listener closed")

    def test_blocked_activity_transport_does_not_delay_finish(self):
        """开始事件进入堵塞的发送端时，业务仍能产生终态，并在解除阻塞后按原 ID 发出。"""
        sending, release, finished = threading.Event(), threading.Event(), threading.Event()
        received = []

        def send(subscription, rows):
            """锁住首个 HTTP 批次，保留所有收到的订阅与事件。"""
            sending.set()
            release.wait(3)
            received.extend((subscription, row) for row in rows)

        publisher = ActivityPublisher(send)
        subscription = ("session", "domain", 2)
        activity = Activity(enabled=lambda: subscription, dispatcher=publisher)
        self.addCleanup(activity.close)
        ticket = activity.start("editor", "editor.status")

        def complete():
            """主链路在 HTTP 被卡住时返回。"""
            activity.finish(ticket, dict(success=True))
            finished.set()

        try:
            self.assertTrue(sending.wait(1))
            thread = threading.Thread(target=complete, daemon=True)
            thread.start()
            self.assertTrue(finished.wait(.5))
        finally:
            release.set()
        activity.close()
        self.assertEqual([row["state"] for _, row in received], ["Running", "Succeeded"])
        self.assertEqual({row["id"] for _, row in received}, {ticket[0]["id"]})
        self.assertEqual({owner for owner, _ in received}, {subscription})

    def test_publisher_bounds_queue_and_batches_same_subscription(self):
        """堵塞时最多保留配置数量的待发事件，切换订阅后不会把两批混在一起。"""
        sending, release = threading.Event(), threading.Event()
        received = []

        def send(subscription, rows):
            """第一个批次占用发送线程，后续入队在主线程快速完成。"""
            sending.set()
            release.wait(3)
            received.append((subscription, rows))

        publisher = ActivityPublisher(send)
        publisher.CAPACITY = 4
        self.addCleanup(publisher.close)
        publisher.submit("old", 0)
        try:
            self.assertTrue(sending.wait(1))
            for value in range(1, 6):
                publisher.submit("new" if value >= 3 else "old", value)
            self.assertEqual(publisher.dropped, 1)
        finally:
            release.set()
        publisher.close()
        self.assertEqual(received, [("old", [0]), ("old", [2]), ("new", [3, 4, 5])])

    def test_background_sender_negotiates_batch_and_drops_obsolete_subscription(self):
        """新桥用一次批量 HTTP，旧桥仍用原路由，过期订阅不获取凭据也不发送。"""
        hub = Hub(cli_root=ROOT.parent / "Revolution.RevCLI")
        owner = ("session", "domain", 2)
        rows = [{"state": "Running"}, {"state": "Succeeded"}]
        with patch.object(hub, "_activity_subscription", return_value=owner), patch(
                "revmcp.backends.memory_transport.credentials", return_value={"sessionId": "session", "activityBatch": True}
        ) as credentials, patch("revmcp.backends.memory_transport.request") as request:
            hub._publish_activity(("session", "domain", 1), rows)
            credentials.assert_not_called()
            hub._publish_activity(owner, rows)
            self.assertEqual(request.call_args.args[1:4], ("POST", "/activity/batch",
                {"domainId": "domain", "generation": 2, "entries": rows}))
            credentials.return_value = {"sessionId": "session"}
            request.reset_mock()
            hub._publish_activity(owner, rows)
            self.assertEqual([call.args[2] for call in request.call_args_list], ["/activity", "/activity"])

    def test_failed_batch_is_not_replayed_and_does_not_stop_sender(self):
        """HTTP 结果未知时跳过原批次，下一笔活动仍可被同一发送线程交付。"""
        attempted = threading.Event()
        sends = []

        def send(_subscription, rows):
            """第一次模拟连接中断，后续发送正常返回。"""
            sends.append(rows)
            if len(sends) == 1:
                attempted.set()
                raise ConnectionError("activity listener disconnected")

        publisher = ActivityPublisher(send)
        self.addCleanup(publisher.close)
        publisher.submit("window", 1)
        self.assertTrue(attempted.wait(1))
        publisher.submit("window", 2)
        publisher.close()
        self.assertEqual(sends, [[1], [2]])

    def test_no_activity_files_or_publish_when_console_is_closed(self):
        """无人查看时，实际 Hub 调用跳过活动事件与所有默认文件输出。"""
        with tempfile.TemporaryDirectory() as folder, patch("revmcp.backends.workspace_for", return_value=Path(folder)):
            hub = Hub(cli_root=ROOT.parent / "Revolution.RevCLI")
            with patch.object(hub.activity, "publish") as publish:
                with self.assertRaises(RevError):
                    hub.call("gm", "不存在", {}, catalog=dict(commands=[], actions=[]))
                publish.assert_not_called()
            self.assertIsNone(hub.activity.dispatcher._thread)
            self.assertEqual(list(Path(folder).iterdir()), [])

    def test_concurrent_agents_preserve_independent_activity_ids(self):
        """多个 Agent 发布的每次调用各有一条开始和终态。"""
        records = []
        agents = [Activity(records.append) for _ in range(4)]

        def work(activity):
            """模拟 Agent 连续发布二十个临时诊断事件组。"""
            for _ in range(20):
                activity.finish(activity.start("cli", "echo"), dict(success=True))

        threads = [threading.Thread(target=work, args=(agent,)) for agent in agents]
        for thread in threads:
            thread.start()
        for thread in threads:
            thread.join()
        self.assertEqual(len(records), 160)
        self.assertEqual(len({record["id"] for record in records}), 80)

    def test_plan_records_assertion_failure_and_finally_with_context(self):
        """断言失败和清理仍发送给正在订阅活动的窗口。"""
        records = []
        hub = FakeHub()
        hub.activity = Activity(records.append)
        report = run(hub, {"name": "失败后清理", "steps": [dict(target="game", action="add", expect=[dict(path="/data/count", equals=99)])],
                           "finally": [dict(target="game", action="reset")]})
        self.assertFalse(report["success"])
        self.assertEqual(hub.count, 0)
        completed = [r for r in records if r["state"] != "Running"]
        self.assertEqual(completed[0]["error"], "AssertionFailed")
        self.assertEqual(completed[0]["plan"], "失败后清理")
        self.assertEqual(completed[-1]["phase"], "finally")
        self.assertEqual(completed[-1]["state"], "Succeeded")

    def test_hub_records_rejection_and_cancellation_without_starting_business(self):
        """即使没有工单文件，拒绝和取消仍可在活动流查询。"""
        with tempfile.TemporaryDirectory() as folder, patch("revmcp.backends.workspace_for", return_value=Path(folder)):
            hub = Hub(cli_root=ROOT.parent / "Revolution.RevCLI")
            records = []
            hub.activity = Activity(records.append)
            with self.assertRaises(RevError):
                hub.call("gm", "不存在", {}, catalog=dict(commands=[], actions=[]))
            with patch.object(hub, "_call", side_effect=RevCancelled("cancelled")):
                with self.assertRaises(RevCancelled): hub.call("game", "wait")
            completed = [r for r in records if r["state"] != "Running"]
            self.assertEqual([r["state"] for r in completed], ["Failed", "Cancelled"])

    def test_real_external_python_call_records_exact_arguments_and_result(self):
        """外部脚本在隔离目录实际执行，活动流里能定位本次结果。"""
        with tempfile.TemporaryDirectory() as folder, patch("revmcp.backends.workspace_for", return_value=Path(folder)):
            hub = Hub(cli_root=ROOT.parent / "Revolution.RevCLI")
            records = []
            hub.activity = Activity(records.append)
            spec = dict(target="cli", id="echo", command=[sys.executable, "-c", "import json,sys; print(json.dumps(json.load(sys.stdin)))"], cwd=folder,
                        inputSchema=object_schema({"text": {"type": "string"}}))
            result = hub.call("cli", "echo", {"text": "中文调用"}, catalog=dict(commands=[], actions=[spec]))
            self.assertEqual(result["data"]["text"], "中文调用")
            final = records[-1]
            self.assertEqual(final["state"], "Succeeded")
            self.assertIn("中文调用", final["argumentsJson"])

    def test_mcp_intent_is_logged_separately_from_external_business_arguments(self):
        """客户端意图仍作为活动元数据记录，外部工具只接收业务参数。"""
        with tempfile.TemporaryDirectory() as folder, patch("revmcp.backends.workspace_for", return_value=Path(folder)):
            hub = Hub(cli_root=ROOT.parent / "Revolution.RevCLI")
            records = []
            hub.activity = Activity(records.append)
            spec = dict(target="cli", id="echo", description="回传调用者文本", command=[sys.executable, "-c", "import json,sys; print(json.dumps(json.load(sys.stdin)))"], cwd=folder,
                        inputSchema=object_schema({"text": {"type": "string"}}))
            server = Server(hub)
            with patch("revmcp.backends.external_specs", return_value=[spec]):
                result = server.call({"name": "rev_call", "arguments": {"target": "cli", "action": "echo", "arguments": {"text": "中文"}, "intent": "确认中文输入不会乱码"}}, None)
            self.assertFalse(result["isError"])
            self.assertEqual(result["structuredContent"]["data"], {"text": "中文"})
            command = next(r for r in records if r["target"] == "cli" and r["state"] == "Succeeded")
            self.assertEqual(command["intent"], "确认中文输入不会乱码")
            self.assertEqual(command["description"], "回传调用者文本")

    def test_step_intent_is_validated_before_any_mutation(self):
        hub = FakeHub()
        with self.assertRaises(RevError):
            run(hub, {"steps": [dict(target="game", action="add"), dict(target="game", action="state", intent=4)]})
        self.assertEqual(hub.calls, [])


if __name__ == "__main__":
    unittest.main()
