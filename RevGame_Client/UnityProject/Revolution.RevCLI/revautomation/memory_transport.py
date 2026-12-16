"""Editor 本机 HTTP 内存请求：一次 POST，重载只重新连接 GET，绝不重发业务变更。"""
import atexit
from contextvars import ContextVar
from functools import lru_cache
import hashlib
import http.client
import json
import os
from pathlib import Path
import select
import tempfile
import threading
import time
import urllib.error
import urllib.parse
import urllib.request

from .errors import RevError, RevCancelled

# 业务与活动日志各在自己的工作线程占用一个回环连接，避免两个通道争抢同一响应流。
_connections = threading.local()
_MAX_RESPONSE = 24 * 1024 * 1024


# 单次受控 MCP 调用的轻量计时。活动发布线程不继承请求上下文。
metrics = ContextVar("rev_http_metrics", default=None)
# 只由测试用 stdio 服务显式启用，限定一个真实 GM 的首个终态响应。
drop_gm_reply = ContextVar("rev_drop_gm_reply", default=False)


def record(key, started):
    """只记录分段时长和次数，绝不保留请求参数、凭据和业务数据。"""
    sample = metrics.get()
    if sample is not None:
        sample[key + "Ms"] = round(sample.get(key + "Ms", 0) + (time.perf_counter() - started) * 1000, 3)
        sample[key + "Count"] = sample.get(key + "Count", 0) + 1



@atexit.register
def close_connection():
    """释放当前线程拥有的回环连接，其他工作线程的连接由各自的生命周期回收。"""
    connection = getattr(_connections, "connection", None)
    if connection is not None:
        _connections.connection = None
        connection.close()


class NoRedirect(urllib.request.HTTPRedirectHandler):
    """保证携带 Editor 会话凭据的请求始终留在原回环地址。"""

    def redirect_request(self, *args, **kwargs):
        raise RevError("Editor HTTP 不接受重定向")


@lru_cache(maxsize=1)
def opener():
    """首次访问时创建，之后复用处理器。地址、凭据和超时仍按请求传入。"""
    return urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())


class EditorHttpError(RevError):
    def __init__(self, status, detail):
        super().__init__("Editor HTTP %s: %s" % (status, detail))
        self.status = status


def credentials(client):
    """每次向桥接提交前核对回环地址、项目路径与凭据。"""
    from .client import read_json_settled, same_project
    info = read_json_settled(client.root / "editor-http.json", attempts=3)
    url = urllib.parse.urlsplit(info.get("url", ""))
    if info.get("protocol") != 1 or not same_project(info.get("project", ""), client.project) or not info.get("token") \
            or url.scheme != "http" or url.hostname != "127.0.0.1" or url.path not in ("", "/") or url.query or url.fragment or url.username:
        raise RevError("Editor HTTP 凭据身份或本机地址无效")
    return info


def persistent_request(info, method, path, body, headers, timeout):
    """同一线程只复用同一回环会话。读完响应才下发下一条，断线只丢连接，不重发请求。"""
    url = urllib.parse.urlsplit(info["url"])
    if (url.scheme != "http" or url.hostname != "127.0.0.1" or url.username is not None or url.query
            or url.fragment or url.path not in ("", "/") or not path.startswith("/") or path.startswith("//")):
        raise RevError("Editor HTTP 长连接需要已核对的回环地址")
    key = (url.port or 80, info["sessionId"], info["token"])
    connection = getattr(_connections, "connection", None)
    if connection is None or getattr(_connections, "key", None) != key:
        if connection is not None:
            connection.close()
        connection = http.client.HTTPConnection("127.0.0.1", key[0], timeout=timeout)
        _connections.key, _connections.connection = key, connection
    connection.timeout = timeout
    try:
        if connection.sock is not None:
            # 上一条响应已读完，空闲连接可读表示对端关闭或流里出现意外数据。发 POST 前安全重连。
            if select.select([connection.sock], [], [], 0)[0]:
                connection.close()
            else:
                connection.sock.settimeout(timeout)
        connection.request(method, path, body=body, headers=headers)
        with connection.getresponse() as response:
            status = response.status
            raw = response.read(_MAX_RESPONSE + 1)
        if len(raw) > _MAX_RESPONSE:
            connection.close()
            raise RevError("Editor HTTP 响应超过 24 MiB")
        if not 200 <= status < 300:
            raise EditorHttpError(status, raw[:2048].decode("utf-8", errors="replace"))
        return json.loads(raw)
    except (OSError, http.client.HTTPException, ValueError) as exc:
        connection.close()
        # 不确定提交是否已经执行，交给上层按照同一工单 ID 查询。
        raise OSError("Editor HTTP 长连接响应中断") from exc


def request(info, method, path, data=None, timeout=5):
    """区分提交等待、查询原 ID 和确认领取。断线演练只在接到真实终态后断开。"""
    sample = metrics.get()
    if sample is None and not drop_gm_reply.get():
        return _request(info, method, path, data, timeout)
    started = time.perf_counter()
    kind = "ack" if path.endswith("/ack") else "submit" if path.startswith("/call") else "poll"
    try:
        response = _request(info, method, path, data, timeout)
        if (drop_gm_reply.get() and kind == "submit" and data.get("action") == "gm.exec"
                and response.get("protocol") == 1 and response.get("id") == data.get("id")):
            # 终态尚未确认领取。关闭当前连接，让正式恢复路径用 GET 取回同一份结果。
            drop_gm_reply.set(False)
            close_connection()
            if sample is not None:
                sample["lostReplyId"] = response["id"]
            raise ConnectionResetError("演练丢弃已执行 GM 的终态响应")
        return response
    finally:
        record(kind, started)


def _request(info, method, path, data=None, timeout=5):
    """向已核对的 Editor 发一次 HTTP 请求，读取并关闭本次响应。"""
    raw = json.dumps(data, ensure_ascii=False, allow_nan=False).encode("utf-8") if data is not None else None
    headers = {"Authorization": "Bearer " + info["token"], "X-Rev-Session": info["sessionId"], "Content-Type": "application/json"}
    if info.get("persistentConnections") is True:
        return persistent_request(info, method, path, raw, headers, timeout)
    call = urllib.request.Request(info["url"] + path, raw, method=method, headers=headers)
    try:
        with opener().open(call, timeout=timeout) as response:
            body = response.read(_MAX_RESPONSE + 1)
        if len(body) > _MAX_RESPONSE:
            raise RevError("Editor HTTP 响应超过 24 MiB")
        return json.loads(body)
    except urllib.error.HTTPError as exc:
        raise EditorHttpError(exc.code, exc.read(2048).decode("utf-8", errors="replace")) from None


def ready(client, session, deadline, cancel):
    # 重载期间凭据或 listener 可能还未就绪。只轮询 GET，确认同一 Editor 会话后再提交。
    while time.monotonic() < deadline:
        if cancel is not None and cancel.is_set():
            raise RevCancelled("等待 Editor HTTP 时取消，未提交动作")
        try:
            info = credentials(client)
            if info["sessionId"] != session:
                raise RevError("Editor 会话已变化，请重新发起请求")
            if not info.get("completionWait"):
                request(info, "GET", "/health")
            return info
        except OSError:
            time.sleep(.1)
    raise TimeoutError("等待 Editor HTTP 就绪超时，动作未提交")


def outside_project(client, path):
    """核对临时路径在工程和所属 Git 工作区之外，解析链接后再比较。"""
    checkout = next((parent for parent in (client.project, *client.project.parents)
                     if (parent / ".git").exists()), client.project)
    return not path.resolve().is_relative_to(checkout.resolve())


def receipt_path(client, ident):
    """按工程隔离系统临时身份回执，供另一个进程继续查询同一个请求。"""
    project_key = hashlib.sha256(os.fsencode(os.path.normcase(str(client.project)))).hexdigest()
    return Path(tempfile.gettempdir()) / "RevolutionAutomation" / "receipts" / project_key / (ident + ".json")


def write_receipt(client, payload):
    """只保存请求身份，终态由 HTTP 读取，临时目录不可用时在提交前报错。"""
    from .client import atomic_json
    receipt = receipt_path(client, payload["id"])
    if not outside_project(client, receipt):
        raise RevError("HTTP 后台回执需要工程外的系统临时目录")
    atomic_json(receipt, {key: payload[key] for key in ("id", "sessionId", "action", "deadlineUtc")})
    return receipt


def existing_receipt(client, ident):
    """优先读取新位置，兼容升级前已经提交且仍待领取的工程内回执。"""
    path = receipt_path(client, ident)
    if path.is_file() and outside_project(client, path):
        return path
    legacy = client.root / "detached-jobs" / (ident + ".json")
    return legacy if legacy.is_file() else None


def acknowledge(info, ident):
    """通知 Editor 已读终态。若断线，仍返回已收到的结果，由服务回收内存。"""
    try:
        request(info, "POST", "/jobs/" + ident + "/ack", {})
    except (OSError, RevError):
        pass


def consume_receipt(path, result):
    """永久删除已消费的后台身份文件，删除受阻时把原因放进响应。"""
    from .client import unlink_job_file
    try:
        unlink_job_file(path)
    except OSError as error:
        result["jobCleanupError"] = str(error)
    return result


def decode_result(client, ident, response, info, action=None):
    """解析同一请求的回执，并定位该 Editor 在工程外保存的临时产物。"""
    if response.get("id") != ident:
        raise RevError("Editor HTTP 响应身份不匹配")
    # 过期回执只有工单身份，没有完整的业务协议字段。
    if not response.get("pending") and response.get("error") != "ResultExpired" and response.get("protocol") != 1:
        raise RevError("Editor HTTP 响应协议不匹配")
    if response.get("dataJson"):
        response["data"] = json.loads(response.pop("dataJson"))
    response["transport"] = "http-memory"
    # GM 只有结构化结果，运行时截图另有独立校验路径。两者都不接收外部工单目录。
    if action in ("gm.exec", "runtime.call"):
        response.pop("jobDirectory", None)
        return response
    work_root = info.get("workRoot")
    if work_root:
        root = Path(work_root)
        if (not root.is_absolute() or root.name != "jobs" or root.parent.name != info["sessionId"]
                or root.parent.parent.name != "RevolutionAutomation" or not outside_project(client, root / ident)):
            raise RevError("Editor HTTP 临时目录身份无效")
        response["jobDirectory"] = str(root / ident)
    return response


def result_path(path, wait_supported, remaining, cancellable=False):
    """保留精确的工单路径。分段等待让客户端能及时检查取消与整个调用的截止时间。"""
    if not wait_supported:
        return path
    wait = max(0, min(250 if cancellable else 1000, int(remaining * 1000)))
    return f"{path}?waitMs={wait}"


def collect_result(client, ident, response, info, action=None):
    """校验首个收到的终态，确认成功领取后才允许服务端释放大响应。"""
    started = time.perf_counter() if metrics.get() is not None else None
    response = decode_result(client, ident, response, info, action)
    if started is not None:
        record("decode", started)
    if response.get("error") == "ResultExpired":
        raise RevError(response.get("message"))
    acknowledge(info, ident)
    return response


def call(client, payload, cancel=None, *, detach=False):
    """普通请求通过内存领取结果，后台请求仅在跨进程查询必要时创建身份回执。"""
    ident = payload["id"]
    deadline = time.monotonic() + client.timeout
    started = time.perf_counter() if metrics.get() is not None else None
    info = ready(client, payload["sessionId"], deadline, cancel)
    if started is not None:
        record("credentials", started)
    if cancel is not None and cancel.is_set():
        raise RevCancelled("请求提交前已取消")
    receipt = None
    if detach:
        # 先保存身份，哪怕 POST 回执断线也能查询原工单；不保存凭据、正文和动作结果。
        receipt = write_receipt(client, payload)
    path = "/jobs/" + ident
    submission_uncertain = False
    missing_until = None
    submit_path = result_path("/call", not detach and info.get("submitWait"), deadline - time.monotonic(), cancel is not None)
    # POST 出错时业务状态可能未知；不转文件桥、不再次 POST，以免动作执行两遍。
    try:
        accepted = request(info, "POST", submit_path, payload)
    except EditorHttpError as exc:
        # 服务明确拒绝这次提交时，没有待查询的请求，可以清理提前写入的身份。
        failure = consume_receipt(receipt, {}) if receipt is not None else {}
        if failure:
            raise RevError(f"{exc}，临时回执清理失败：{failure['jobCleanupError']}") from exc
        raise
    except OSError as exc:
        if detach or not info.get("completionWait"):
            raise RevError(f"内存请求提交结果未知：{ident}；可查询原请求，工具未重发。{exc}") from None
        # 提交响应断线时可能已被 Unity 接收。只查原 ID；找不到时报告未知而不再提交。
        submission_uncertain = True
    if not submission_uncertain:
        if not detach and ("protocol" in accepted or accepted.get("error") == "ResultExpired"):
            return collect_result(client, ident, accepted, info, payload["action"])
        if not accepted.get("success") or accepted.get("id") != ident:
            raise RevError(f"Editor HTTP 提交回执不匹配：{ident}；请查询原工单。")
    if detach:
        return dict(success=True, accepted=True, pending=True, id=ident, transport="http-memory", receipt=str(receipt))
    try:
        while True:
            if cancel is not None and cancel.is_set():
                raise RevCancelled("请求取消：" + ident)
            if submission_uncertain and time.monotonic() >= (missing_until or deadline):
                raise RevError(f"内存请求提交结果未知：{ident}；可查询原请求，工具未重发。")
            if time.monotonic() >= deadline:
                if payload["action"] == "build.player":
                    # BuildPipeline 在主线程同步运行。等待已过期时保留可查询的身份，
                    # 避免将一次仍在运行或刚完成的构建当成已取消后再次提交。
                    write_receipt(client, payload)
                    return dict(success=False, error="WaitTimeout", id=ident, accepted=True, pending=True,
                                transport="http-memory",
                                message=f"Player 构建未在等待时间内返回。用 job {ident} --wait 查询原工单。")
                raise TimeoutError("内存工单超时：" + ident + "；未自动重放")
            try:
                current = credentials(client)
                if current["sessionId"] != info["sessionId"]:
                    raise RevError("Editor 已重新启动，原内存结果不可恢复；未自动重放：" + ident)
                info = current
                started = time.monotonic()
                until = missing_until or deadline
                remaining = until - started
                get_path = result_path(path, info.get("completionWait"), remaining, cancel is not None)
                response = request(info, "GET", get_path, timeout=max(.05, min(5, remaining + .25)))
                submission_uncertain = False
                missing_until = None
                if not response.get("pending"):
                    return collect_result(client, ident, response, info, payload["action"])
                if info.get("completionWait") and time.monotonic() - started >= .02:
                    continue
            except EditorHttpError as exc:
                if exc.status == 404:
                    # 域重载时监听器可能早于原账本就绪。同一 ID 短暂查不到时也只等原结果。
                    submission_uncertain = True
                    missing_until = missing_until or min(deadline, time.monotonic() + 2)
                elif exc.status != 503:
                    raise
            except OSError:
                # Unity 重载短暂关闭 listener：只等待同一个请求的 GET，不能重新提交。
                pass
            time.sleep(.02)
    except (RevCancelled, TimeoutError, KeyboardInterrupt):
        try:
            request(info, "DELETE", path, timeout=.5)
        except (OSError, RevError):
            pass
        raise


def detached_job(client, ident, receipt_file, cancel=False, wait=False):
    """等待读取或取消同一后台请求，首次领取终态后立即移除身份回执。"""
    from .client import read_json
    receipt = read_json(receipt_file)
    if receipt.get("id") != ident or not isinstance(receipt.get("sessionId"), str):
        raise RevError("后台工单回执身份无效：" + ident)
    deadline = time.monotonic() + client.timeout
    path = "/jobs/" + ident
    missing_since = None
    while True:
        waited = False
        try:
            info = credentials(client)
            if info["sessionId"] != receipt["sessionId"]:
                failure = consume_receipt(receipt_file, {})
                if failure:
                    raise RevError(f"Editor 会话已更换，临时回执清理失败：{failure['jobCleanupError']}")
                raise RevError("Editor 会话已更换，无法在新会话查询旧工单：" + ident)
            remaining = max(.05, min(5, deadline - time.monotonic()))
            started = time.monotonic()
            get_path = result_path(path, wait and not cancel and info.get("completionWait"), remaining)
            result = decode_result(client, ident, request(info, "GET", get_path, timeout=remaining + .25), info)
            missing_since = None
            result["action"] = receipt.get("action")
            if cancel and result.get("pending"):
                cancelled = request(info, "DELETE", path, timeout=remaining)
                return dict(success=bool(cancelled.get("success")), id=ident, cancelRequested=bool(cancelled.get("success")),
                            pending=True, transport="http-memory")
            if not result.get("pending"):
                acknowledge(info, ident)
                return consume_receipt(receipt_file, result)
            if not wait:
                return result
            waited = bool(info.get("completionWait")) and time.monotonic() - started >= .02
        except EditorHttpError as exc:
            if exc.status == 404:
                # 新监听器先恢复，账本可能稍后可见。等待查询给同一身份短暂宽限，绝不重新提交。
                if missing_since is None:
                    missing_since = time.monotonic()
                if not wait or cancel or time.monotonic() - missing_since >= 2:
                    return consume_receipt(receipt_file, dict(success=False, error="JobNotFound", id=ident,
                        action=receipt.get("action"), transport="http-memory", message="编辑器没有保留该请求。请核对业务状态。"))
            elif exc.status != 503 or not wait or cancel:
                raise
        except OSError as exc:
            if cancel:
                raise RevError(f"取消回执未知：{ident}；请先查询原工单。{exc}") from None
            if not wait:
                raise
            # 临时断线只重读当前会话；等待超时让任务继续运行。
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            return dict(success=False, error="WaitTimeout", id=ident, pending=True, transport="http-memory",
                        message="等待期限已到。可继续查询原工单。")
        if not waited:
            time.sleep(min(.2, remaining))
