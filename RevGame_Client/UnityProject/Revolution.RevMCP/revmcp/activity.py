"""只向当前已订阅的活动窗口发送诊断，HTTP 发送在独立线程执行。"""
from collections import deque
from contextlib import contextmanager
import datetime as dt
import json
import re
import threading
import time
import uuid

_SECRET = re.compile(r"token|password|passwd|secret|credential|authorization|api.?key", re.I)
_INLINE_SECRET = re.compile(r'(?i)(Bearer\s+)[^\s"\\]+|((?:token|password|secret|api[_-]?key)\s*[=:]\s*)[^\s,;"\\]+')


def safe_text(value, limit=4096):
    """保留调试必需内容，隐藏常见凭据；自由文本仍请避免传入业务隐私。"""
    text = _INLINE_SECRET.sub(lambda m: (m.group(1) or m.group(2)) + "[已隐藏]", str(value or ""))
    return text if len(text) <= limit else text[:limit] + "…[已截断]"


def safe_value(value, depth=0):
    if depth > 12:
        return "[嵌套已截断]"
    if isinstance(value, dict):
        return {str(k): "[已隐藏]" if _SECRET.search(str(k)) else
                "[图像数据省略]" if str(k).lower() == "base64" else safe_value(v, depth + 1)
                for k, v in list(value.items())[:48]}
    if isinstance(value, (list, tuple)):
        result = [safe_value(v, depth + 1) for v in value[:24]]
        if len(value) > 24:
            result.append(f"…另有 {len(value) - 24} 项")
        return result
    if isinstance(value, str):
        # runtime.call 的 argumentsJson 等字段是 JSON 字符串，仍要递归脱敏。
        if value.lstrip().startswith(("{", "[")):
            try:
                return safe_value(json.loads(value), depth + 1)
            except (ValueError, RecursionError):
                pass
        return safe_text(value)
    return value


class ActivityPublisher:
    """一个 Hub 拥有一个发送线程，按订阅身份顺序分批发送已脱敏的活动事件。"""

    # 待发送上限 128 条，单批最多 8 条。最多等 10 ms 合并刚到的同一订阅事件。
    CAPACITY = 128
    BATCH_SIZE = 8
    BATCH_DELAY = .01

    def __init__(self, send, close_transport=None):
        """保存后台发送与可选收尾入口。没有订阅或事件时不创建线程。"""
        self._send = send
        self._close_transport = close_transport
        self._pending = deque()
        self._ready = threading.Condition()
        self._thread = None
        self._closed = False
        self.dropped = 0
        self.last_error = ""

    def submit(self, subscription, row):
        """只入队，不等待网络。队列满时覆盖最早待发事件，让窗口优先显示最新状态。"""
        with self._ready:
            if self._closed:
                return
            if len(self._pending) >= self.CAPACITY:
                self._pending.popleft()
                self.dropped += 1
            self._pending.append((subscription, row))
            if self._thread is None:
                self._thread = threading.Thread(target=self._run, name="RevMCP.Activity", daemon=True)
                self._thread.start()
            self._ready.notify()

    def _run(self):
        """等待新事件和短合并窗口，在锁外提交 HTTP。发送失败的批次不重放。"""
        while True:
            with self._ready:
                self._ready.wait_for(lambda: self._pending or self._closed)
                if not self._pending:
                    break
                self._ready.wait_for(lambda: self._closed or len(self._pending) >= self.BATCH_SIZE, self.BATCH_DELAY)
                subscription, row = self._pending.popleft()
                rows = [row]
                while (self._pending and len(rows) < self.BATCH_SIZE
                       and self._pending[0][0] == subscription):
                    rows.append(self._pending.popleft()[1])
            try:
                self._send(subscription, rows)
                self.last_error = ""
            except Exception as exc:
                # 诊断发送方的异常也只影响当前批次，不能让线程退出并丢掉后续事件。
                self.last_error = safe_text(str(exc), 512)
        if self._close_transport is not None:
            self._close_transport()

    def close(self, timeout=.5):
        """结束会话后给已排队事件有限的发送时间。普通工具回执无需等待收尾。"""
        with self._ready:
            self._closed = True
            if timeout <= 0:
                self._pending.clear()
            self._ready.notify_all()
            thread = self._thread
        if thread is not None and timeout > 0:
            thread.join(timeout)


class Activity:
    """随当前工程会话发布活动元数据，缺少订阅时调用和收尾均无文件副作用。"""

    def __init__(self, publish=None, enabled=None, *, dispatcher=None):
        """绑定可选的发布方和采集状态查询。单独的 Player 和外部运行入口默认跳过上报。"""
        self.publish = publish
        self.enabled = enabled
        self.dispatcher = dispatcher
        self.context = threading.local()
        self.last_error = ""

    @contextmanager
    def scope(self, **values):
        """计划名/步骤/清理阶段只影响当前线程，退出时还原，避免后一次调用被误归类。"""
        previous = getattr(self.context, "values", {})
        self.context.values = dict(previous, **values)
        try:
            yield
        finally:
            self.context.values = previous

    def start(self, target, action, arguments=None):
        """实时窗口订阅后才构造摘要，普通自动化不分配日志 JSON。"""
        if self.publish is None and self.dispatcher is None:
            return None
        subscription = self.enabled() if self.enabled is not None else True
        if not subscription:
            return None
        row = dict(id=uuid.uuid4().hex, source="Agent", target=target, action=action,
                   argumentsJson=safe_text(json.dumps(safe_value(arguments or {}), ensure_ascii=False), 8192),
                   **getattr(self.context, "values", {}))
        started = time.monotonic()
        self.write(dict(row, state="Running"), subscription)
        return row, started, subscription

    def finish(self, ticket, response=None, error=None):
        """上报一次完成或失败，保留开始时的身份和步骤上下文。"""
        if ticket is None:
            return
        row, started, subscription = ticket
        response = response or {}
        success = not error and bool(response.get("success"))
        cancelled = error and type(error).__name__ in ("RevCancelled", "KeyboardInterrupt", "TimeoutError")
        result = response
        # 活动查询的结果本身包含日志，不能又把整份账本复制进账本，否则递归膨胀。
        if row.get("action") == "editor.activity":
            result = {"success": response.get("success"), "total": response.get("data", {}).get("total")}
        self.write(dict(row, state="Cancelled" if cancelled else "Succeeded" if success else "Failed",
                        elapsedMs=(time.monotonic() - started) * 1000,
                        message=safe_text(str(error) if error else response.get("message", "调用完成"), 512),
                        error=type(error).__name__ if error else response.get("error", ""),
                        jobId=response.get("id", ""),
                        resultJson=safe_text(json.dumps(safe_value(result), ensure_ascii=False, default=str), 8192)), subscription)

    def write(self, row, subscription=True):
        """上报失败只记 last_error，业务结果和原工单不受影响。"""
        try:
            row = dict(row, utc=dt.datetime.now(dt.timezone.utc).isoformat(), schema=1)
            for key in ("source", "action", "plan", "phase", "step", "message", "error", "intent", "description"):
                if key in row:
                    row[key] = safe_text(row[key], 512)
            if self.dispatcher is not None:
                self.dispatcher.submit(subscription, row)
            else:
                self.publish(row)
            self.last_error = ""
        except (OSError, RuntimeError, ValueError, TypeError) as exc:
            self.last_error = str(exc)

    def close(self, timeout=.5):
        """结束此工程的活动发送线程，允许单次命令保留最后的终态。"""
        if self.dispatcher is not None:
            self.dispatcher.close(timeout)
