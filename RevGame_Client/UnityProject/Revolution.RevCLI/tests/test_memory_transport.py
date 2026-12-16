"""内存通道回归：真实 HTTP 服务、无工单落盘、单次 POST、Ack、取消与重载断线只重读。"""
import datetime as dt
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
from pathlib import Path
import tempfile
import sys
import threading
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from revautomation.client import RevClient, RevError, RevCancelled, atomic_json
from revautomation import memory_transport
from revautomation.storage import DEFAULT, prune_reports


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    posts = 0
    acknowledgements = 0
    mode = "normal"
    gets = 0
    deletes = 0
    health = 0
    wait_paths = []
    submit_paths = []
    connections = 0
    def setup(self):
        """统计实际 TCP 会话，正常用例允许 HTTP/1.1 持久连接。"""
        super().setup()
        Handler.connections += 1
    def log_message(self, *_): pass
    def send(self, result):
        raw = json.dumps(result).encode()
        self.send_response(200); self.send_header("Content-Length", str(len(raw))); self.end_headers(); self.wfile.write(raw)
    def do_POST(self):
        if self.path.endswith("/ack"):
            Handler.acknowledgements += 1; self.send({"success": True}); return
        Handler.posts += 1
        Handler.submit_paths.append(self.path)
        self.body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        Handler.ident = self.body["id"]
        if Handler.mode == "drop-submit":
            self.close_connection = True
            return
        if Handler.mode == "joined" and "?waitMs=" in self.path:
            self.send({"protocol": 1, "id": Handler.ident, "success": True, "dataJson": '{"count":3}'})
            return
        self.send({"success": True, "id": Handler.ident})
    def do_GET(self):
        if self.path == "/health":
            Handler.health += 1
            self.send({"success": True, "transport": "http-memory"}); return
        Handler.wait_paths.append(self.path)
        Handler.gets += 1
        if Handler.mode == "drop" and Handler.gets == 1:
            self.close_connection = True
            return
        if Handler.mode == "pending":
            self.send({"success": True, "pending": True, "id": Handler.ident}); return
        self.send({"protocol": 1, "id": Handler.ident, "success": True, "dataJson": '{"count":3}'})
    def do_DELETE(self):
        Handler.deletes += 1; self.send({"success": True})


class MemoryTransportTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.scratch = tempfile.TemporaryDirectory()
        self.addCleanup(self.scratch.cleanup)
        temporary = patch.object(memory_transport.tempfile, "gettempdir", return_value=self.scratch.name)
        temporary.start()
        self.addCleanup(temporary.stop)
        self.project = Path(self.temp.name)
        (self.project / "Assets").mkdir(); (self.project / "ProjectSettings").mkdir()
        self.client = RevClient(self.project, "live", timeout=3)
        self.server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True); self.thread.start()
        self.info = dict(protocol=1, url=f"http://127.0.0.1:{self.server.server_port}", token="private", sessionId="session", project=str(self.project))
        atomic_json(self.client.root / "editor-http.json", self.info)
        Handler.posts = Handler.acknowledgements = Handler.gets = Handler.deletes = 0; Handler.mode = "normal"
        Handler.health = 0
        Handler.wait_paths = []
        Handler.submit_paths = []
        Handler.connections = 0
    def tearDown(self):
        memory_transport.close_connection()
        self.server.shutdown(); self.server.server_close(); self.thread.join(); self.temp.cleanup()
    def payload(self):
        return dict(id="a" * 32, action="editor.status", protocol=1, payloadJson="{}", confirm=False, sessionId="session",
                    deadlineUtc=(dt.datetime.now(dt.timezone.utc) + dt.timedelta(seconds=10)).isoformat(), timeoutSeconds=10)
    def test_auto_memory_call_does_not_create_job_directory(self):
        with patch.object(self.client, "ready_endpoint", return_value=dict(memoryUrl=self.info["url"], sessionId="session")):
            result = self.client.call("editor.status")
        self.assertEqual(result["data"]["count"], 3)
        self.assertEqual(result["transport"], "http-memory")
        self.assertFalse((self.client.root / "jobs").exists())
        self.assertEqual((Handler.posts, Handler.acknowledgements), (1, 1))
    def test_get_connection_loss_never_reposts_mutation(self):
        Handler.mode = "drop"
        result = memory_transport.call(self.client, self.payload())
        self.assertTrue(result["success"])
        self.assertEqual(Handler.posts, 1)
        self.assertGreaterEqual(Handler.gets, 2)

    def test_completion_wait_skips_health_and_uses_requested_deadline(self):
        """现代 Editor 提交一次、等待一次、确认一次，取消检查将单次等待限制在 250ms。"""
        atomic_json(self.client.root / "editor-http.json", dict(self.info, completionWait=True))
        result = memory_transport.call(self.client, self.payload(), threading.Event())
        self.assertTrue(result["success"])
        self.assertEqual((Handler.health, Handler.posts, Handler.gets, Handler.acknowledgements), (0, 1, 1, 1))
        self.assertEqual(Handler.wait_paths, ["/jobs/" + self.payload()["id"] + "?waitMs=250"])

    def test_lost_submission_reply_recovers_original_completed_job(self):
        """真实 HTTP 服务器接单后断开 POST，客户端只用已有 ID 查询终态。"""
        atomic_json(self.client.root / "editor-http.json", dict(self.info, completionWait=True))
        Handler.mode = "drop-submit"
        result = memory_transport.call(self.client, self.payload())
        self.assertEqual(result["id"], self.payload()["id"])
        self.assertTrue(result["success"])
        self.assertEqual((Handler.posts, Handler.gets, Handler.acknowledgements), (1, 1, 1))
        self.assertFalse((self.client.root / "jobs").exists())

    def test_discard_one_gm_reply(self):
        """仅丢弃第一份已完成 GM 回包。原 ID 查询成功后第二条命令正常完成。"""
        atomic_json(self.client.root / "editor-http.json",
                    dict(self.info, completionWait=True, submitWait=True, persistentConnections=True))
        Handler.mode = "joined"
        sample = {}
        profile = memory_transport.metrics.set(sample)
        fault = memory_transport.drop_gm_reply.set(True)
        try:
            first = dict(self.payload(), action="gm.exec")
            second = dict(first, id="b" * 32)
            self.assertEqual(memory_transport.call(self.client, first)["id"], first["id"])
            self.assertEqual(sample["lostReplyId"], first["id"])
            self.assertFalse(memory_transport.drop_gm_reply.get())
            self.assertEqual(memory_transport.call(self.client, second)["id"], second["id"])
            self.assertEqual((Handler.posts, Handler.gets, Handler.acknowledgements), (2, 1, 2))
        finally:
            memory_transport.metrics.reset(profile)
            memory_transport.drop_gm_reply.reset(fault)

    def test_joined_submit_reuses_connection_for_ack_and_avoids_result_get(self):
        """短工单随 POST 返回终态，确认使用同一 TCP，项目内不建工单目录。"""
        atomic_json(self.client.root / "editor-http.json",
                    dict(self.info, completionWait=True, submitWait=True, persistentConnections=True))
        Handler.mode = "joined"
        result = memory_transport.call(self.client, self.payload(), threading.Event())
        self.assertEqual((result["data"]["count"], result["transport"]), (3, "http-memory"))
        self.assertEqual(Handler.submit_paths, ["/call?waitMs=250"])
        self.assertEqual((Handler.posts, Handler.gets, Handler.acknowledgements, Handler.connections), (1, 0, 1, 1))
        self.assertFalse((self.client.root / "jobs").exists())

    def test_lost_joined_post_response_reconnects_for_original_result_only(self):
        """服务端接单后断开长连接，客户端新建 TCP 查询原 ID，成功后只确认一次。"""
        atomic_json(self.client.root / "editor-http.json",
                    dict(self.info, completionWait=True, submitWait=True, persistentConnections=True))
        Handler.mode = "drop-submit"
        payload = self.payload()
        result = memory_transport.call(self.client, payload)
        self.assertEqual(result["id"], payload["id"])
        self.assertEqual((Handler.posts, Handler.gets, Handler.acknowledgements, Handler.connections), (1, 1, 1, 2))
        self.assertTrue(Handler.wait_paths[0].startswith("/jobs/" + payload["id"] + "?waitMs="))

    def test_joined_submit_disconnect_keeps_waiting_through_domain_recovery(self):
        """连接尚未恢复时保留调用期限，不能把离线误当作原 ID 不存在。"""
        self.client.timeout = 5
        info = dict(self.info, completionWait=True, submitWait=True)
        payload = self.payload()
        clock = [20.0]
        with patch.object(memory_transport, "credentials", return_value=info), patch.object(
                memory_transport.time, "monotonic", side_effect=lambda: clock[0]), patch.object(
                memory_transport.time, "sleep", side_effect=lambda _: clock.__setitem__(0, 23.0)), patch.object(
                memory_transport, "request", side_effect=[ConnectionError("submit lost"), ConnectionError("domain reload"),
                    {"protocol": 1, "success": True, "id": payload["id"]}, {"success": True}]) as requests:
            result = memory_transport.call(self.client, payload)
        self.assertEqual(result["id"], payload["id"])
        self.assertEqual([call.args[1] for call in requests.call_args_list], ["POST", "GET", "GET", "POST"])

    def test_joined_submission_can_fall_back_to_original_completion_wait(self):
        """较长动作仍可先返回接单回执；后续等待只使用原 ID。"""
        atomic_json(self.client.root / "editor-http.json",
                    dict(self.info, completionWait=True, submitWait=True, persistentConnections=True))
        payload = self.payload()
        result = memory_transport.call(self.client, payload, threading.Event())
        self.assertEqual(result["id"], payload["id"])
        self.assertEqual(Handler.submit_paths, ["/call?waitMs=250"])
        self.assertEqual(Handler.wait_paths, ["/jobs/" + payload["id"] + "?waitMs=250"])
        self.assertEqual((Handler.posts, Handler.gets, Handler.acknowledgements, Handler.connections), (1, 1, 1, 1))
    def test_reload_heartbeat_without_url_waits_for_http_instead_of_writing_jobs(self):
        endpoint = dict(memoryRequired=True, sessionId="session")
        with patch.object(self.client, "ready_endpoint", return_value=endpoint), patch.object(
            memory_transport, "credentials", side_effect=[FileNotFoundError("reload"), self.info, self.info]
        ):
            result = self.client.call("editor.status")
        self.assertEqual(result["transport"], "http-memory")
        self.assertEqual(Handler.posts, 1)
        self.assertFalse((self.client.root / "jobs").exists())
    def test_unavailable_required_http_times_out_without_file_fallback(self):
        self.client.timeout = .3
        with patch.object(self.client, "ready_endpoint", return_value=dict(memoryRequired=True, sessionId="session")), patch.object(
            memory_transport, "credentials", side_effect=FileNotFoundError("reload")
        ):
            with self.assertRaises(TimeoutError):
                self.client.call("editor.status")
        self.assertEqual(Handler.posts, 0)
        self.assertFalse((self.client.root / "jobs").exists())

    def test_http_only_client_refuses_legacy_bridge_before_creating_files(self):
        """MCP 连接旧版文件桥时返回明确错误，避免在项目创建请求和收件箱文件。"""
        client = RevClient(self.project, "live", require_http=True)
        with patch.object(client, "ready_endpoint", return_value={"sessionId": "session"}):
            with self.assertRaisesRegex(RevError, "不支持在线 HTTP"):
                client.call("editor.status")
        self.assertEqual(Handler.posts, 0)
        self.assertFalse((client.root / "jobs").exists())

    def test_sequential_http_requests_reuse_one_opener(self):
        """一笔调用的健康检查、提交、取回与确认只构造一次 HTTP opener。"""
        import urllib.request
        memory_transport.opener.cache_clear()
        self.addCleanup(memory_transport.opener.cache_clear)
        with patch.object(urllib.request, "build_opener", wraps=urllib.request.build_opener) as build:
            self.assertTrue(memory_transport.call(self.client, self.payload())["success"])
            self.assertEqual(build.call_count, 1)
    def test_timeout_cancels_same_identity_without_creating_files(self):
        self.client.timeout = .3
        Handler.mode = "pending"
        with self.assertRaises(TimeoutError): memory_transport.call(self.client, self.payload())
        self.assertEqual(Handler.posts, 1)
        self.assertEqual(Handler.deletes, 1)
        self.assertFalse((self.client.root / "jobs").exists())

    def test_player_wait_timeout_preserves_original_build(self):
        """Player 构建首次等待超时后仍可领取真实结果，且无需重发或取消。"""
        self.client.timeout = .3
        Handler.mode = "pending"
        payload = dict(self.payload(), action="build.player")
        pending = memory_transport.call(self.client, payload)
        self.assertEqual(pending["error"], "WaitTimeout")
        self.assertTrue(pending["accepted"] and pending["pending"])
        ident = pending["id"]
        receipt = memory_transport.receipt_path(self.client, ident)
        self.assertTrue(receipt.is_file())
        self.assertEqual((Handler.posts, Handler.deletes), (1, 0))
        Handler.mode = "normal"
        result = self.client.job(ident, wait=True)
        self.assertTrue(result["success"])
        self.assertFalse(receipt.exists())
        self.assertEqual((Handler.posts, Handler.deletes, Handler.acknowledgements), (1, 0, 1))
    def test_post_unknown_result_does_not_fall_back_to_file_transport(self):
        with patch.object(memory_transport, "request", side_effect=[{"success": True}, ConnectionError("lost")]):
            with self.assertRaises(RevError): memory_transport.call(self.client, self.payload())
        self.assertFalse((self.client.root / "jobs").exists())

    def test_detach_submits_once_and_consumes_terminal_receipt(self):
        """后台等待终态后确认内存结果，并立即删除用来跨进程查询的文件。"""
        with patch.object(self.client, "ready_endpoint", return_value=dict(memoryRequired=True, sessionId="session")):
            accepted = self.client.call("editor.status", detach=True)
        self.assertTrue(accepted["pending"])
        self.assertTrue(accepted["accepted"])
        ident = accepted["id"]
        self.assertEqual((Handler.posts, Handler.gets), (1, 0))
        receipt = Path(accepted["receipt"]).read_text(encoding="utf-8")
        self.assertTrue(Path(accepted["receipt"]).is_relative_to(Path(self.scratch.name)))
        self.assertFalse((self.client.root / "detached-jobs").exists())
        self.assertNotIn("token", receipt)
        self.assertNotIn("payloadJson", receipt)
        result = self.client.job(ident, wait=True)
        self.assertEqual(result["data"], {"count": 3})
        self.assertFalse(Path(accepted["receipt"]).exists())
        with self.assertRaisesRegex(RevError, "请求不存在"):
            self.client.job(ident)
        self.assertEqual((Handler.posts, Handler.acknowledgements), (1, 1))

    def test_detached_wait_timeout_keeps_job_then_explicit_cancel(self):
        """等待超时和发出取消请求都未消费终态，保留原查询身份。"""
        Handler.mode = "pending"
        accepted = memory_transport.call(self.client, self.payload(), detach=True)
        self.client.timeout = .05
        result = self.client.job(accepted["id"], wait=True)
        self.assertEqual(result["error"], "WaitTimeout")
        self.assertTrue(result["pending"])
        self.assertEqual(Handler.deletes, 0)
        result = self.client.job(accepted["id"], cancel=True)
        self.assertTrue(result["cancelRequested"])
        self.assertTrue(Path(accepted["receipt"]).is_file())
        self.assertEqual((Handler.posts, Handler.deletes), (1, 1))

    def test_detached_job_rejects_other_editor_session_before_query(self):
        """确认 Editor 已换会话后，立即回收失效身份文件。"""
        accepted = memory_transport.call(self.client, self.payload(), detach=True)
        atomic_json(self.client.root / "editor-http.json", dict(self.info, sessionId="another"))
        with self.assertRaisesRegex(RevError, "会话已更换"):
            self.client.job(accepted["id"])
        self.assertEqual((Handler.posts, Handler.gets), (1, 0))
        self.assertFalse(Path(accepted["receipt"]).exists())

    def test_detach_retains_original_id_when_submission_disconnects(self):
        with patch.object(memory_transport, "request", side_effect=[{"success": True}, ConnectionError("lost")]):
            with self.assertRaisesRegex(RevError, self.payload()["id"]):
                memory_transport.call(self.client, self.payload(), detach=True)
        self.assertTrue(memory_transport.receipt_path(self.client, self.payload()["id"]).is_file())
        self.assertFalse((self.client.root / "jobs").exists())

    def test_detach_does_not_use_a_temp_directory_inside_checkout(self):
        """系统临时目录误指向工程时，先拒绝后台请求，既不写文件也不提交动作。"""
        with patch.object(memory_transport.tempfile, "gettempdir", return_value=str(self.project)):
            with self.assertRaisesRegex(RevError, "工程外"):
                memory_transport.call(self.client, self.payload(), detach=True)
        self.assertEqual(Handler.posts, 0)
        self.assertFalse((self.project / "RevolutionAutomation").exists())

    def test_http_scenario_consumes_external_job_output(self):
        """接收动作终态后，RevCLI 使用身份匹配的外部目录读取和清理中间文件。"""
        root = Path(self.scratch.name) / "RevolutionAutomation" / "session" / "jobs"
        work = root / self.payload()["id"]
        work.mkdir(parents=True)
        (work / "scenario-result.json").write_text("{}", encoding="utf-8")
        response = memory_transport.decode_result(self.client, work.name,
            {"protocol": 1, "id": work.name, "success": True, "data": {}}, dict(self.info, workRoot=str(root)))
        result = self.client.consume_http_result(response, work.name, "scenario.run")
        self.assertTrue(result["success"])
        self.assertFalse(work.exists())
        self.assertFalse((self.client.root / "jobs").exists())
    def test_reports_keep_active_manual_and_marked_files(self):
        reports = self.project / "reports"; reports.mkdir()
        old = reports / "20260101-000000-aabbccdd.json"; old.write_text("{}")
        keep = reports / "20260101-000000-bbaaccdd.json"; keep.write_text("{}"); keep.with_name(keep.name + ".keep").touch()
        active = reports / "20260101-000000-ccaabbdd"; active.mkdir(); (active / "image.png").write_text("fixture")
        import os, time
        for path in (old, keep, active): os.utime(path, (time.time() - 40 * 86400,) * 2)
        preview = prune_reports(reports, DEFAULT, True)
        self.assertEqual(preview["candidates"], 1)
        self.assertTrue(old.exists())
        result = prune_reports(reports, DEFAULT, False)
        self.assertEqual(result["removed"], 1)
        self.assertTrue(keep.exists() and active.exists())
