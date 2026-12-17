"""把 Agent 的统一调用接到三个真实执行入口。

Editor 走 Revolution.RevCLI 的本机桥；游戏走相同注册表（Editor 转发或
Player 本机 HTTP）；外部工具走人工登记的可执行文件。这里只适配传输，不实现
背包、战斗等玩法。网络成功/进程退出不等于业务正确，后置断言交给 workflow。
"""
from __future__ import annotations
import datetime as dt
from contextvars import ContextVar
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

from revautomation.client import RevClient, RevError, RevCancelled, read_json
from revautomation.cli import editor_outcome, validate_action
from .schema import validate, check_schema, object_schema
from . import wiki_media
from .activity import Activity, ActivityPublisher, safe_text
from .reporting import check_output_path, workspace_for
from revautomation import frame, memory_transport, player
from revautomation.media import consume_runtime_capture, MAX_PNG_BYTES


class RuntimeClient:
    """读取 Unity 产生的凭据连接一个 session；不自动重试已提交的变更。"""
    def __init__(self, endpoint_file, timeout=120, activity_context=None):
        """绑定本机端点。安卓接线器用可选上下文显示实际 MCP 工具与计划步骤。"""
        self.endpoint_file, self.timeout = Path(endpoint_file), timeout
        self.endpoint = read_json(self.endpoint_file)
        url = urllib.parse.urlsplit(self.endpoint["url"])
        if url.scheme != "http" or url.hostname not in ("127.0.0.1", "localhost", "::1") or url.username or url.password or url.path not in ("", "/") or url.query or url.fragment:
            raise RevError("Runtime URL must be a loopback HTTP origin; use device port forwarding")
        if self.endpoint.get("protocol") != 1 or not self.endpoint.get("token") or not self.endpoint.get("sessionId"):
            raise RevError("Invalid runtime endpoint file")
        self.opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())
        # 元数据只用于声明支持的接线器，普通 Unity Player 继续使用原有 HTTP 协议。
        self.activity_context = activity_context or {}

    def request(self, method, path, data=None, *, png=False):
        """发送同一会话的请求。截图单独读固定大小的二进制流，其余结果仍用 JSON。"""
        body = json.dumps(data, ensure_ascii=False, allow_nan=False).encode("utf-8") if data is not None else None
        headers = {"Authorization": "Bearer " + self.endpoint["token"], "X-Rev-Session": self.endpoint["sessionId"],
                   "Content-Type": "application/json"}
        if method == "POST" and path == "/call" and self.endpoint.get("companionActivity") is True:
            metadata = {name: self.activity_context[key][:64] for name, key in (
                ("tool", "mcpTool"), ("plan", "plan"), ("phase", "phase"), ("step", "step"))
                if isinstance(self.activity_context.get(key), str)}
            if metadata:
                headers["X-Rev-MCP"] = urllib.parse.quote(
                    json.dumps(metadata, ensure_ascii=False, separators=(",", ":")), errors="replace")
            # 分开承载意图，保留老接线器对既有 MCP 上下文头的读取能力。
            intent = self.activity_context.get("intent")
            if isinstance(data, dict) and data.get("action") == "gm.exec" and isinstance(intent, str) and intent.strip():
                headers["X-Rev-Intent"] = urllib.parse.quote(safe_text(intent.strip(), 256), safe="", errors="replace")
        req = urllib.request.Request(self.endpoint["url"].rstrip("/") + path, body, method=method, headers=headers)
        try:
            with self.opener.open(req, timeout=min(5, self.timeout)) as response:
                raw = response.read((MAX_PNG_BYTES if png else 24 * 1024 * 1024) + 1)
            if png:
                return raw
            if len(raw) > 24 * 1024 * 1024:
                raise RevError("Runtime response exceeds 24 MiB")
            return json.loads(raw)
        except urllib.error.HTTPError as exc:
            message = exc.read(4096).decode("utf-8", errors="replace")
            raise RevError(f"Runtime HTTP {exc.code}: {message}") from None

    def call(self, action, payload=None, confirm=False, cancel=None):
        """提交一次动作，等待或取消同一工单，领到结果后按端点协议确认。"""
        # POST 只接单，后续 GET 才读取最终结果。取消时 DELETE 同一个 id，
        # 不重新 POST 一个新 id；否则网络抖动可能让业务动作执行两次。
        if cancel is not None and cancel.is_set():
            raise RevCancelled("Runtime request cancelled before submission")
        request_id = uuid.uuid4().hex
        memory = self.endpoint.get("memoryJobs", False)
        body = dict(id=request_id, action=action, payload=payload or {}, confirm=confirm, timeoutSeconds=min(self.timeout, 3600))
        # 手机和电脑的壁钟可能有偏差。Android 端点继续 ACK，作业期限从手机收件时算。
        if memory and self.endpoint.get("relativeDeadlines") is not True:
            body["deadlineUtc"] = (dt.datetime.now(dt.timezone.utc) + dt.timedelta(seconds=min(self.timeout, 3600))).isoformat()
        self.request("POST", "/call", body)
        started = time.monotonic()
        deadline = started + self.timeout
        wait_supported = self.endpoint.get("completionWait") is True
        polls = 0
        try:
            while True:
                if cancel is not None and cancel.is_set():
                    raise RevCancelled("Runtime request cancelled: " + request_id)
                polling = time.monotonic()
                path = memory_transport.result_path("/jobs/" + request_id, wait_supported, deadline - polling, cancel is not None)
                try:
                    response = self.request("GET", path)
                except OSError:
                    if not wait_supported or time.monotonic() >= deadline:
                        raise
                    time.sleep(.02)
                    continue
                if not response.get("pending"):
                    if response.get("id") != request_id or response.get("sessionId") != self.endpoint["sessionId"]:
                        raise RevError("Runtime response identity mismatch")
                    if action == "runtime.screenshot":
                        consume_runtime_capture(response, self.request)
                    if memory:
                        try:
                            self.request("POST", "/jobs/" + request_id + "/ack", {})
                        except (OSError, RevError):
                            pass
                    return response
                if time.monotonic() >= deadline:
                    raise TimeoutError("Runtime timeout; inspect job " + request_id)
                if wait_supported and time.monotonic() - polling >= .02:
                    continue
                # 短操作不白等固定80ms；长作业退让到50ms，仍只GET原工单。
                polls += 1
                cadence = .005 if polls == 1 else .02 if time.monotonic() - started < .3 else .05
                time.sleep(min(cadence, max(0, deadline - time.monotonic())))
        except (RevCancelled, TimeoutError, KeyboardInterrupt):
            try:
                self.request("DELETE", "/jobs/" + request_id)
            except (OSError, RevError):
                pass
            raise


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise RevError("Runtime redirects are refused")


def external_specs(path):
    """校验显式清单。脚本路径和固定启动参数由项目登记，AI 只提供 JSON 数据。"""
    if path is None:
        return []
    document = read_json(Path(path))
    if not isinstance(document, dict) or set(document) != {"version", "tools"} or document["version"] != 1 or not isinstance(document["tools"], list):
        raise RevError("External manifest requires version=1 and tools[]")
    result, names = [], set()
    for spec in document["tools"]:
        if set(spec) - {"name", "description", "command", "cwd", "inputSchema", "timeoutSeconds", "readOnly", "confirm", "output"}:
            raise RevError("Unknown external tool manifest field")
        name = spec.get("name")
        if not isinstance(name, str) or not re.fullmatch(r"[A-Za-z0-9_.-]{1,64}", name) or name in names:
            raise RevError("External tool names must be unique ASCII identifiers")
        names.add(name)
        command = spec.get("command")
        if not isinstance(command, list) or not command or any(not isinstance(x, str) for x in command):
            raise RevError("command must be an argument array")
        executable = Path(command[0])
        if not executable.is_absolute() or not executable.is_file() or executable.suffix.lower() in (".cmd", ".bat", ".ps1"):
            raise RevError("Use an absolute executable (Python for .py); shell scripts are not supported")
        cwd = Path(spec.get("cwd", Path(path).resolve().parent))
        if not cwd.is_absolute() or not cwd.is_dir():
            raise RevError("cwd must be an existing absolute directory")
        schema = spec.get("inputSchema")
        check_schema(schema)
        if schema["type"] != "object":
            raise RevError("External inputSchema root must be object")
        timeout = spec.get("timeoutSeconds", 120)
        if type(timeout) not in (int, float) or not 0 < timeout <= 3600:
            raise RevError("External timeoutSeconds must be 0..3600")
        if spec.get("output", "json") not in ("json", "text"):
            raise RevError("output must be json/text")
        if any(type(spec[k]) is not bool for k in ("readOnly", "confirm") if k in spec):
            raise RevError("readOnly/confirm must be boolean")
        # Fixed trusted arguments; all AI-controlled data goes over JSON stdin.
        result.append(dict(spec, cwd=str(cwd), inputSchema=schema, target="cli", id=name))
    return result


def call_external(spec, arguments, confirm, cancel, limit=4 * 1024 * 1024):
    """把参数写入 stdin，以 shell=False 启动登记程序，再读取有大小限制的输出。

    不把模型生成的文字拼成 PowerShell/cmd 命令。已有 CLI 如只接受 argv，
    应提供一个固定包装脚本读取 JSON、校验后调用它，而不是开放任意 shell。
    """
    validate(arguments, spec["inputSchema"])
    if spec.get("confirm") and not confirm:
        raise RevError("External tool requires confirm=true")
    # Temporary files avoid pipe deadlocks and unbounded in-memory buffering.
    with tempfile.TemporaryFile() as stdin, tempfile.TemporaryFile() as stdout, tempfile.TemporaryFile() as stderr:
        stdin.write(json.dumps(arguments, ensure_ascii=False, allow_nan=False).encode("utf-8")); stdin.seek(0)
        # 外部 Python 在 Windows 重定向 stdin 时可能按系统代码页读中文；协议统一 UTF-8。
        environment = dict(os.environ, PYTHONUTF8="1", PYTHONIOENCODING="utf-8")
        process = subprocess.Popen(spec["command"], cwd=spec["cwd"], stdin=stdin, stdout=stdout, stderr=stderr, shell=False, env=environment)
        deadline = time.monotonic() + spec.get("timeoutSeconds", 120)
        try:
            while process.poll() is None:
                if cancel is not None and cancel.is_set():
                    raise RevCancelled("External tool cancelled; inspect its side effects")
                if time.monotonic() >= deadline:
                    raise TimeoutError("External tool timed out")
                if os.fstat(stdout.fileno()).st_size + os.fstat(stderr.fileno()).st_size > limit:
                    raise RevError("External output exceeds 4 MiB")
                time.sleep(.05)
        finally:
            if process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=2)
                except subprocess.TimeoutExpired:
                    process.kill(); process.wait(timeout=2)
        stdout.seek(0); stderr.seek(0)
        out, err = stdout.read(limit + 1), stderr.read(limit + 1)
    if len(out) + len(err) > limit:
        raise RevError("External output exceeds 4 MiB")
    text, errors = out.decode("utf-8-sig"), err.decode("utf-8-sig", errors="replace")
    data = json.loads(text) if spec.get("output", "json") == "json" and text.strip() else text
    success = process.returncode == 0 and not (isinstance(data, dict) and data.get("success") is False)
    return dict(success=success, exitCode=process.returncode, data=data, stderr=errors)


def gm_line(command, arguments):
    schema = command["inputSchema"]
    validate(arguments, schema)
    if "args" in schema["properties"]:
        values = arguments.get("args", [])
    else:
        count = len(schema["properties"])
        present = [i for i in range(count) if "arg" + str(i) in arguments]
        last = max(present, default=-1)
        values = []
        for i in range(last + 1):
            key = "arg" + str(i)
            if key not in arguments:
                raise RevError("GM positional arguments cannot contain holes; supply earlier optional arguments")
            value = arguments[key]
            values.append(("true" if value else "false") if isinstance(value, bool) else str(value))
    if any('"' in v or any(c in v for c in "\r\n\0") for v in values):
        raise RevError("GM parser cannot represent quote/newline/NUL in an argument")
    return command["name"] + "".join(' "' + v + '"' for v in values)


# 仅一个同步 GM 的两层活动回调和目录预检可以共享心跳。真正提交时 RevClient 仍独立核验。
single_heartbeat = ContextVar("rev_single_heartbeat", default=None)



class _PlanCatalog(dict):
    """单份计划的签名索引。只持有本计划的节点引用，不在连接之间共享业务结果。"""

    def __init__(self, catalog):
        """按目标和名称建立唯一索引，重复注册直接拒绝以免预检和执行选中不同实现。"""
        super().__init__(catalog)
        # 索引属于该计划，字典序列化时仍只有公开字段。
        self.by_key = {}
        for item in self["actions"]:
            self.by_key[(item["target"], item["id"])] = item
        for item in self["commands"]:
            self.by_key[("gm", item["name"])] = item
        if len(self.by_key) != len(self["actions"]) + len(self["commands"]):
            raise RevError("计划目录存在重复注册，请核对目标实例")



class Hub:
    """统一目录与调度器。先 discover 查实际接口，再按 target/action 精确调用。"""
    def __init__(self, project=None, runtime_endpoint=None, cli_root=None, external_manifest=None, reports=None, timeout=120):
        """绑定实际项目和活动日志。旧 reports 参数仅校验兼容路径。"""
        self.timeout = timeout
        self.editor = RevClient(project, mode="live", timeout=timeout, require_http=True) if project else None
        self.runtime_endpoint = Path(runtime_endpoint) if runtime_endpoint else None
        self.external_manifest = external_manifest
        self.workspace = workspace_for(self.editor.project if self.editor else Path.cwd())
        if reports is not None:
            check_output_path(reports)
        self.manifest = read_json(Path(cli_root) / "commands.json")
        self.known = {s["id"]: s for s in self.manifest["actions"]}
        # 活动窗口负责消费。关闭时跳过 Agent 日志，也不会退回逐进程 JSONL。
        self.activity = Activity(enabled=self._activity_subscription,
                                 dispatcher=ActivityPublisher(self._publish_activity, memory_transport.close_connection))
        self._editor_catalog = None
        self._editor_catalog_key = None
        self._editor_catalog_until = 0.0
        self._runtime_catalog = None

    def _observed_endpoint(self):
        """只在单次命令的预检期间复用，计划内的每次操作和后台活动都查看当前域。"""
        bucket = single_heartbeat.get()
        if bucket is None:
            return self.editor.endpoint() if self.editor else None
        if "endpoint" not in bucket:
            started = time.perf_counter() if memory_transport.metrics.get() is not None else None
            bucket["endpoint"] = self.editor.endpoint() if self.editor else None
            if started is not None:
                memory_transport.record("heartbeat", started)
        return bucket["endpoint"]

    def _activity_subscription(self):
        """未订阅时只读活动标记，避免为日志重复检查 Unity 进程锁。实际提交仍独立核验。"""
        if single_heartbeat.get() is None and isinstance(self.editor, RevClient):
            endpoint = self.editor.activity_endpoint()
        else:
            endpoint = self._observed_endpoint()
        if not endpoint or endpoint.get("activityRecording") is not True or not endpoint.get("sessionId"):
            return None
        return endpoint["sessionId"], endpoint.get("domainId"), endpoint.get("activityGeneration")

    def _publish_activity(self, subscription, rows):
        """仅后台线程使用，向仍订阅的同一 Editor 批量发送，兼容单条 HTTP 上报的旧桥。"""
        if self._activity_subscription() != subscription:
            return
        info = memory_transport.credentials(self.editor)
        session, domain, generation = subscription
        if info.get("sessionId") != session:
            return
        if info.get("activityBatch") and domain is not None and generation is not None:
            memory_transport.request(info, "POST", "/activity/batch",
                                     dict(domainId=domain, generation=generation, entries=rows), timeout=.25)
            return
        for row in rows:
            memory_transport.request(info, "POST", "/activity", row, timeout=.25)

    @staticmethod
    def _editor_key(endpoint):
        """使用同一次在线确认的进程、域、状态和目录代际，不另读第二份心跳。"""
        if not endpoint:
            return None
        return tuple(endpoint.get(key) for key in
                     ("sessionId", "domainId", "playing", "paused", "compiling", "updating", "compilationFailed", "runtimeCatalogRevision"))

    def _catalog(self, target, cancel=None, *, fresh=False):
        """先选单一真实目录。Editor Play 的游戏和 GM 共用带注册代际的签名快照。"""
        if cancel is not None and cancel.is_set():
            raise RevCancelled("Capability lookup cancelled")
        if target == "cli":
            return dict(success=True, actions=player.specs() + frame.specs() + wiki_media.specs() + external_specs(self.external_manifest), commands=[], unavailable=[])
        # 显式发现必须访问现场。先丢弃同类旧目录，失败时也不能让下一次操作沿用它。
        if fresh:
            if target == "editor":
                self._editor_catalog = None
            elif target in ("game", "gm"):
                self._runtime_catalog = None
        endpoint = self._observed_endpoint()
        key = self._editor_key(endpoint)
        if target in ("game", "gm"):
            cacheable = not self.runtime_endpoint and key is not None and key[2] is True and bool(key[-1])
            if cacheable and self._runtime_catalog is not None:
                previous, expiry, result, stamp = self._runtime_catalog
                if previous == key:
                    now = time.monotonic()
                    if now < expiry:
                        return result
                    # 两秒后只接受本会话新发布的、明确带版本的心跳。Unity 在执行前仍逐次核对注册版本。
                    observed = endpoint.get("heartbeatUnix")
                    if (key[0] and key[1] and not any(key[3:7]) and isinstance(stamp, (float, int))
                            and isinstance(observed, (float, int)) and observed > stamp
                            and 0 <= time.time() - observed < 2):
                        self._runtime_catalog = key, now + 2, result, observed
                        return result
            self._runtime_catalog = None
            result = self._fetch_catalog("game", cancel)
            if cacheable and not result["unavailable"] and result.get("runtimeCatalogRevision") == key[-1]:
                self._runtime_catalog = key, time.monotonic() + 2.0, result, endpoint.get("heartbeatUnix")
            return result
        if target != "editor":
            return self._fetch_catalog(target, cancel)
        if key is not None:
            key = key[:-1]
        if self._editor_catalog is not None and key is not None and key == self._editor_catalog_key and time.monotonic() < self._editor_catalog_until:
            return self._editor_catalog
        result = self._fetch_catalog("editor", cancel)
        if key is not None and not result["unavailable"]:
            self._editor_catalog, self._editor_catalog_key = result, key
            self._editor_catalog_until = time.monotonic() + 2.0
        else:
            self._editor_catalog = None
        return result

    def game_call(self, action, arguments, confirm=False, cancel=None, revision=None):
        """向已绑定的 Player 或 Editor 转交动作，并保留实际 MCP 来源。"""
        if self.runtime_endpoint:
            runtime = RuntimeClient(self.runtime_endpoint, self.timeout, getattr(self.activity.context, "values", {}))
            project = runtime.endpoint.get("project")
            if self.editor and project and Path(project).resolve() != self.editor.project:
                raise RevError("Runtime endpoint belongs to another Unity project")
            return runtime.call(action, arguments, confirm, cancel)
        if not self.editor:
            raise RevError("Configure --project or --runtime-endpoint")
        if action == "gm.exec":
            editor_action, payload = action, dict(arguments)
        else:
            editor_action = "runtime.call"
            payload = {"runtimeAction": action, "argumentsJson": json.dumps(arguments, ensure_ascii=False)}
        if revision:
            payload["catalogRevision"] = revision
        return self.editor.call(editor_action, payload, confirm, cancel=cancel)

    def report_android_plan(self, result):
        """向安卓接线器补充实际入口、断言和收尾状态，旁路失败不修改测试结果。"""
        if not self.runtime_endpoint:
            return
        try:
            runtime = RuntimeClient(self.runtime_endpoint, min(2, self.timeout))
            if runtime.endpoint.get("companionActivity") is not True:
                return
            steps = result.get("steps", [])
            cleanup = result.get("cleanup", [])
            failed = next((row.get("response", row) for row in [*steps, *cleanup]
                           if row.get("response", row).get("success") is False or row.get("error")), {})
            tool = getattr(self.activity.context, "values", {}).get("mcpTool", "")
            runtime.request("POST", "/mcp/activity", {"name": result.get("name", ""), "success": result.get("success") is True,
                            "tool": tool, "steps": len(steps), "cleanup": len(cleanup),
                            "failure": failed.get("error") or result.get("error") or failed.get("message") or ""})
        except (OSError, RevError, ValueError, TypeError, AttributeError):
            pass

    def discover(self, cancel=None, editor_only=False):
        """显式完整发现保留旧入口，按需要可单独发现某一目标。"""
        return self.discover_target("editor" if editor_only else None, cancel)

    def discover_target(self, target, cancel=None):
        """显式发现强制刷新。成功后短时复用完整目标目录，分页只改变返回视图。"""
        if target in ("editor", "game", "gm"):
            return self._catalog(target, cancel, fresh=True)
        if target is None:
            self._editor_catalog = self._runtime_catalog = None
        return self._fetch_catalog(target, cancel)

    def _fetch_catalog(self, target, cancel=None):
        """只读取目标涉及的实时目录。游戏和 GM 同源，CLI 能力无需往返 Unity。"""
        # 编辑模式没有游戏能力时仍可返回 Editor 能力，并把缺项放进 unavailable。
        # 不能拿 commands.json 里的离线说明冒充目标工程已经安装的工具。
        result = dict(success=True, actions=[], commands=[], unavailable=[])
        if target in (None, "cli"):
            result["actions"].extend(player.specs() + frame.specs() + wiki_media.specs() + external_specs(self.external_manifest))
        if self.editor and target in (None, "editor"):
            try:
                response = self.editor.call("editor.capabilities", {}, cancel=cancel)
                if not response.get("success"):
                    raise RevError(str(response))
                if response["data"].get("errors"):
                    raise RevError("Editor registry errors: " + str(response["data"]["errors"]))
                for action in response["data"]["actions"]:
                    from revautomation.contracts import merge_editor_action
                    spec = merge_editor_action(action, self.known.get(action["id"], {}))
                    result["actions"].append(dict(spec, target="editor"))
            except (OSError, RevError, TimeoutError) as exc:
                if isinstance(exc, RevCancelled):
                    raise
                result["unavailable"].append(dict(target="editor", reason=str(exc)))
        if target not in (None, "game", "gm"):
            return result
        try:
            response = self.game_call("runtime.capabilities", {}, cancel=cancel)
            if not response.get("success"):
                raise RevError(str(response.get("message", response)))
            data = response["data"]
            result["actions"].extend(dict(a, target="game") for a in data["actions"])
            result["commands"] = data["commands"] if data.get("gmEnabled") else []
            if not self.runtime_endpoint and isinstance(data.get("catalogRevision"), str):
                result["runtimeCatalogRevision"] = data["catalogRevision"]
        except (OSError, RevError, TimeoutError) as exc:
            if isinstance(exc, RevCancelled):
                raise
            result["unavailable"].append(dict(target="game", reason=str(exc)))
        return result

    def discover_for_plan(self, targets, cancel=None):
        """只合并计划所需的签名和注册版本。每一步仍由目标运行时核对。"""
        selected = set("game" if target == "gm" else target for target in targets)
        result = dict(success=True, actions=[], commands=[], unavailable=[])
        for target in ("editor", "game", "cli"):
            if target in selected:
                catalog = self._catalog(target, cancel)
                # 运行时继续核对预检时的注册版本，避免合并目录后失去旧签名保护。
                if target == "game" and catalog.get("runtimeCatalogRevision"):
                    result["runtimeCatalogRevision"] = catalog["runtimeCatalogRevision"]
                for field in ("actions", "commands", "unavailable"):
                    result[field].extend(catalog[field])
        return _PlanCatalog(result)

    @staticmethod
    def _lookup(catalog, target, action):
        """在本次目录内按目标和动作查签名，换页或重新发现后自然使用新表。"""
        if isinstance(catalog, _PlanCatalog):
            return catalog.by_key.get((target, action))
        if target == "gm":
            return next((c for c in catalog["commands"] if c["name"] == action), None)
        return next((s for s in catalog["actions"] if s["target"] == target and s["id"] == action), None)

    def call(self, target, action, arguments=None, confirm=False, cancel=None, catalog=None):
        """记录活动和执行真实命令，失败时令缓存失效，不重放请求。"""
        # 用实时注册说明解释操作用途；intent 来自 Agent 明确提供的元数据，不从业务参数猜测。
        with self.activity.scope(description=self.known.get(action, {}).get("description", "")):
            ticket = self.activity.start(target, action, arguments)
        try:
            started = time.perf_counter() if memory_transport.metrics.get() is not None else None
            catalog = catalog if catalog is not None else self._catalog(target, cancel)
            if started is not None:
                memory_transport.record("catalog", started)
            spec = self._lookup(catalog, target, action) or {}
            if ticket is not None:
                ticket[0]["description"] = spec.get("description", "")
            response = self._call(target, action, arguments, confirm, cancel, catalog)
        except (Exception, KeyboardInterrupt) as exc:
            self._editor_catalog = None
            self._runtime_catalog = None
            self.activity.finish(ticket, error=exc)
            raise
        if not spec.get("readOnly") or not response.get("success"):
            self._editor_catalog = None
        if not response.get("success"):
            self._runtime_catalog = None
        self.activity.finish(ticket, response)
        return response

    def _call(self, target, action, arguments=None, confirm=False, cancel=None, catalog=None):
        """从当前目录解析能力，按原通道传递参数、取消信号和注册版本。"""
        arguments = arguments or {}
        catalog = catalog if catalog is not None else self._catalog(target, cancel)
        if target == "gm":
            command = self._lookup(catalog, target, action)
            if command is None:
                raise RevError("GM is not currently registered: " + action)
            if command.get("highRisk") and not confirm:
                raise RevError("High-risk GM requires confirm=true")
            revision = catalog.get("runtimeCatalogRevision")
            return self.game_call("gm.exec", {"command": gm_line(command, arguments)}, confirm, cancel,
                                  **({"revision": revision} if revision else {}))
        spec = self._lookup(catalog, target, action)
        if spec is None:
            raise RevError(f"Capability not currently available: {target}/{action}")
        if target == "editor":
            if not self.editor:
                raise RevError("Editor is not configured")
            if spec.get("keys") is not None and set(arguments) - set(spec["keys"]):
                raise RevError("Unknown editor arguments")
            validate_action(action, arguments)
            return editor_outcome(action, self.editor.call(action, arguments, confirm, cancel=cancel))
        validate(arguments, spec["inputSchema"])
        if target == "game":
            revision = catalog.get("runtimeCatalogRevision")
            return self.game_call(action, arguments, confirm, cancel, **({"revision": revision} if revision else {}))
        if target == "cli":
            if action == "wiki.screenshot":
                return wiki_media.screenshot(self, arguments, cancel, catalog)
            if action == "wiki.gif":
                return wiki_media.encode_gif(self, arguments)
            if action in ("player.launch", "player.status", "player.stop"):
                return player.execute(action, arguments, cancel)
            if action in ("frame.inspect", "frame.compare"):
                return frame.execute(action, arguments, cancel)
            return call_external(spec, arguments, confirm, cancel)
        raise RevError("Unknown target")

    def validate_call(self, target, action, arguments, confirm, catalog):
        """利用同一目录检查参数与确认权限，执行时仍重新校验真实调用。"""
        if target == "gm":
            spec = self._lookup(catalog, target, action)
            if spec is None:
                raise RevError("GM unavailable: " + action)
            gm_line(spec, arguments)
            if spec.get("highRisk") and not confirm:
                raise RevError("High-risk GM requires confirm=true")
            return
        spec = self._lookup(catalog, target, action)
        if spec is None:
            raise RevError("Capability unavailable: " + action)
        if spec.get("confirm") and not confirm:
            raise RevError("Capability requires confirm=true: " + action)
        if target == "editor" and "inputSchema" not in spec:
            validate_action(action, arguments)
        else:
            validate(arguments, spec["inputSchema"])
