"""在回环地址接通已安装的 Edge 扩展与标准 RevMCP runtime.json。"""
from dataclasses import dataclass
import hmac
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
from math import isfinite
import os
from pathlib import Path
import re
import secrets
from threading import Condition
import time

from .schema import object_schema, validate

# 来自 Plugin/edge/manifest.json 的公开 key。只有这个扩展的浏览器来源能接单。
EXTENSION_ORIGIN = "chrome-extension://alnnlgkcaglikafcogkcidholikeeeaj"
# 发给浏览器的长轮询保持在 MV3 单次请求的时限内。
POLL_SECONDS = 8
# 心跳失效后丢弃租约和在途请求，避免浏览器重开后恢复旧操作。
LEASE_SECONDS = 28
# 与 RuntimeClient 使用同一响应上限；还要给响应信封留出空间。
MAX_RESULT_BYTES = 23 * 1024 * 1024
# 已完成回执只保留短时间，正常客户端收到后会立即 ACK。
RECEIPT_SECONDS = 90


def action(name, description, properties=None, read_only=False):
    """以 RevMCP 的已有 schema 格式声明扩展实际提供的动作。"""
    return dict(id=name, description=description, inputSchema=object_schema(properties), readOnly=read_only)


# 普通网页也可采集。GM 和 Unity 动作仍来自所绑定文档的真实注册表。
PAGE_ACTIONS = (
    action("web.target", "只读当前已绑定的 Edge 标签页、标题和地址", read_only=True),
    action("web.viewport", "只读 Edge 视口和 WebGL 画布的 CSS 像素范围", read_only=True),
    action("web.capture", "采集当前已绑定网页的标题、文字选区、链接、视频入口和资源耗时",
           {"limit": {"type": "integer", "minimum": 1, "maximum": 200}}, read_only=True),
    action("web.dom.snapshot", "只读网页结构、可交互控件、焦点和视口。可按 CSS 选择器缩小范围",
           {"selector": {"type": "string", "minLength": 1, "maxLength": 512},
            "limit": {"type": "integer", "minimum": 1, "maximum": 100}}, read_only=True),
)
# 仅在页内框架公布帧采样接口时提供这三个动作。
FRAME_ACTIONS = (
    action("web.frames.start", "在前台 Edge 标签页开始实际 Unity 帧采样",
           {"capacity": {"type": "integer", "minimum": 2, "maximum": 120000},
            "countTextures": {"type": "boolean"}, "measureGpu": {"type": "boolean"}}),
    action("web.frames.stop", "结束采样并返回 FPS、帧间隔、绘制回调和慢帧"),
    action("web.frames.cancel", "幂等取消采样，恢复正常绘制调度"),
)

# 鼠标与触控共享 CSS 像素坐标，单次输入会在后台窗口内按序执行。
COORDINATE = {"type": "number", "minimum": 0}
# 触点 ID 在一次手势里保持稳定，以免浏览器把移动解释为第二次按下。
TOUCH_POINT = object_schema(
    {"x": COORDINATE, "y": COORDINATE, "id": {"type": "integer", "minimum": 0, "maximum": 31}},
    ("x", "y", "id"))
# 可公开的输入命令杜绝转发任意 CDP 方法名。依类型需要的字段还会在浏览器预检。
INPUT_STEP = object_schema({
    "type": {"type": "string", "enum": ["move", "mouseDown", "mouseUp", "click", "wheel",
             "keyDown", "keyUp", "keyPress", "text", "touchStart", "touchMove", "touchEnd", "touchCancel", "wait"]},
    "x": COORDINATE, "y": COORDINATE,
    "button": {"type": "string", "enum": ["left", "middle", "right", "back", "forward"]},
    "pointerType": {"type": "string", "enum": ["mouse", "pen"]},
    "clickCount": {"type": "integer", "minimum": 1, "maximum": 3},
    "deltaX": {"type": "number", "minimum": -5000, "maximum": 5000},
    "deltaY": {"type": "number", "minimum": -5000, "maximum": 5000},
    "key": {"type": "string", "minLength": 1, "maxLength": 48},
    "code": {"type": "string", "minLength": 1, "maxLength": 48},
    "keyCode": {"type": "integer", "minimum": 0, "maximum": 255},
    "text": {"type": "string", "maxLength": 4000},
    "ms": {"type": "integer", "minimum": 0, "maximum": 10000},
    "points": {"type": "array", "items": TOUCH_POINT, "minItems": 1, "maxItems": 10},
}, ("type",))
# 输入只有在用户授权的绑定上出现在实时目录中。
INPUT_ACTION = dict(id="web.input", description="向已授权的 Edge 标签页顺序发送真实鼠标、键盘、触控和滚轮输入",
                    inputSchema=object_schema({"steps": {"type": "array", "items": INPUT_STEP,
                                                         "minItems": 1, "maxItems": 128}}, ("steps",)), readOnly=False)
# 普通网页控件与游戏画布使用同一个文档授权。DOM 动作采用固定名称，输入值只写入指定的控件。
DOM_ACTION = dict(id="web.dom.act", description="操作已授权网页的指定控件，可点击、聚焦、填写、选择、勾选和滚动",
                  inputSchema=object_schema({
                      "selector": {"type": "string", "minLength": 1, "maxLength": 512},
                      "index": {"type": "integer", "minimum": 0, "maximum": 99},
                      "operation": {"type": "string", "enum": ["click", "focus", "fill", "select", "check", "scroll"]},
                      "text": {"type": "string", "maxLength": 4000}, "checked": {"type": "boolean"},
                  }, ("selector", "operation")), readOnly=False)

# Edge 分配的窗口、标签页标识。文档权限由 worker 按当前会话另外核对。
EDGE_ID = {"type": "integer", "minimum": 0, "maximum": 2 ** 31 - 1}
# 只有普通 HTTP(S) 完整地址才会被 worker 提交给浏览器。
EDGE_URL = {"type": "string", "minLength": 1, "maxLength": 4096}
# 浏览器可选开关，省略时遵照动作声明的默认行为。
EDGE_BOOL = {"type": "boolean"}
# 等待绑定时检验真实浏览器文档或 Unity 主线程桥，二者使用同一个毫秒超时字段。
EDGE_WAIT_FOR = {"type": "string", "enum": ["document", "revolution"]}
EDGE_WAIT_MS = {"type": "integer", "minimum": 1, "maximum": 120000}


def tab_action(name, description, properties=None, required=(), read_only=False):
    """声明由已配对浏览器提供的动作，浏览器级工具可在任何文档加载前发现。"""
    return dict(id=name, description=description, inputSchema=object_schema(properties, required),
                readOnly=read_only, edgeBrowserControl=True)


# 标签动作依赖 Edge 配对会话，结构化回执由真实的 tabs/windows API 填充。
TAB_ACTIONS = (
    tab_action("web.tabs.list", "列出本轮管理或已授权的网站标签页", {"windowId": EDGE_ID}, read_only=True),
    tab_action("web.tab.state", "读取测试标签页的地址、加载状态、前后台及缩放",
               {"tabId": EDGE_ID}, ("tabId",), read_only=True),
    tab_action("web.tab.open", "在当前 Edge 会话内开网页，可指定窗口或新建窗口",
               {"url": EDGE_URL, "windowId": EDGE_ID, "active": EDGE_BOOL, "newWindow": EDGE_BOOL,
                "bind": EDGE_BOOL, "waitFor": EDGE_WAIT_FOR, "timeoutMs": EDGE_WAIT_MS}, ("url",)),
    tab_action("web.tab.bind", "后台绑定已授权的标签，可按 tabId 或原网址选择，也可恢复最近一次目标",
               {"tabId": EDGE_ID, "url": EDGE_URL, "waitFor": EDGE_WAIT_FOR, "timeoutMs": EDGE_WAIT_MS}),
    tab_action("web.tab.release", "归还当前测试标签的调试连接与后台运行权，保留一次认证"),
    tab_action("web.extension.reload", "在已认证的 Edge 中重新加载 Revolution 扩展，完成后自动恢复连接"),
    tab_action("web.tab.activate", "切换到测试标签页，可选是否把所在窗口置于前台",
               {"tabId": EDGE_ID, "focusWindow": EDGE_BOOL}, ("tabId",)),
    tab_action("web.tab.navigate", "导航到网页、刷新、后退或前进，实际加载状态用 web.tab.state 核对",
               {"tabId": EDGE_ID, "mode": {"type": "string", "enum": ["url", "reload", "back", "forward"]},
                "url": EDGE_URL, "bypassCache": EDGE_BOOL,
                "rebind": EDGE_BOOL, "waitFor": EDGE_WAIT_FOR, "timeoutMs": EDGE_WAIT_MS}, ("tabId", "mode")),
    tab_action("web.tab.close", "关闭指定测试标签页。关闭用户加入的已有标签页时本步须有 confirm=true",
               {"tabId": EDGE_ID}, ("tabId",)),
    tab_action("web.tab.duplicate", "复制测试标签页，把副本加入本轮测试",
               {"tabId": EDGE_ID}, ("tabId",)),
    tab_action("web.tab.move", "移动标签页的顺序或在本轮已登记的窗口间移动",
               {"tabId": EDGE_ID, "windowId": EDGE_ID, "index": {"type": "integer", "minimum": -1}}, ("tabId", "index")),
    tab_action("web.tab.configure", "固定或取消固定、静音或取消静音、按标签页设置缩放",
               {"tabId": EDGE_ID, "pinned": EDGE_BOOL, "muted": EDGE_BOOL,
                "zoom": {"type": "number", "minimum": 0.25, "maximum": 5}}, ("tabId",)),
    tab_action("web.tabs.group", "把同窗口的测试标签页分组，传 grouped=false 解除分组",
               {"tabIds": {"type": "array", "items": EDGE_ID, "minItems": 1, "maxItems": 32},
                "grouped": EDGE_BOOL}, ("tabIds",)),
)

# v1 仍可以只把一份文档连到代理。扩展报告浏览器会话能力后才加入标签动作。
EDGE_ACTIONS = (*PAGE_ACTIONS, *FRAME_ACTIONS, INPUT_ACTION, DOM_ACTION, *TAB_ACTIONS)


@dataclass
class Job:
    """只对某个已授权文档投递一次的工单，由代理持有至回执或超时。"""

    # RevMCP 客户端生成的工单标识。
    id: str
    # 已绑定的 Edge 文档租约。
    key: str
    # 即将调用的真实运行时动作名。
    action: str
    # 已由 RevMCP 校验的业务参数，浏览器再交给运行时的实际注册表校验。
    payload: dict
    # 原调用对需要确认的动作是否明确确认。
    confirm: bool
    # 以代理本机的单调时钟衡量工单期限。
    deadline: float
    # 浏览器是否领过这笔请求。断线后也不得再次派发。
    claimed: bool = False
    # 原调用者要求停止后，只立即转达一次取消。
    cancelled: bool = False
    # 浏览器是否已经领到该取消。
    cancel_sent: bool = False


class BridgeError(Exception):
    """可被路由返回的错误，接口不回传 Python 堆栈或凭据。"""

    def __init__(self, status, message):
        """携带 HTTP 状态和调用方可以采取行动的原因。"""
        super().__init__(message)
        self.status = status


class Bridge:
    """维护一个浏览器文档租约、一个在途动作和等待 ACK 的短期回执。"""

    def __init__(self, browser_token=None):
        """本机调用凭据随进程更换，浏览器的配对凭据从已验证的设备文件恢复。"""
        self.runtime_token = secrets.token_hex(24)
        self.browser_token = browser_token or secrets.token_hex(24)
        self.session_id = secrets.token_hex(16)
        self.changed = Condition()
        self.key = None
        self.last_seen = 0.0
        self.job = None
        self.receipts = {}

    def _complete(self, response):
        """在持有锁时发布该工单的唯一终态，再允许下一个调用。"""
        job = self.job
        self.job = None
        self.receipts[job.id] = (time.monotonic(), dict(response, id=job.id, sessionId=self.session_id))
        self.changed.notify_all()

    def _failure(self, error, message):
        """为同一个在途请求返回有原因的失败。"""
        if self.job:
            self._complete(dict(success=False, error=error, message=message))

    def _expire(self):
        """清理旧回执，收到迟到结果或新请求时同样检查原截止时间。"""
        now = time.monotonic()
        self.receipts = {key: value for key, value in self.receipts.items() if now - value[0] < RECEIPT_SECONDS}
        if self.key and now - self.last_seen > LEASE_SECONDS:
            self.key = None
            self._failure("EdgeDisconnected", "Edge 扩展暂时离线。已认证的扩展恢复后会重新接单。")
        if self.job and now >= self.job.deadline:
            self._cancel()

    def _cancel(self):
        """未领的工单立刻结束，已领的给浏览器一次有界的清理机会。"""
        job = self.job
        if job.claimed and not job.cancelled:
            job.cancelled = True
            job.deadline = time.monotonic() + 4
            self.changed.notify_all()
        elif not job.claimed or time.monotonic() >= job.deadline:
            self._failure("Cancelled", "Edge 请求已取消。业务副作用由测试的 finally 清理。")

    def browser(self, route, body):
        """处理已验证扩展的配对、文档切换、领取请求和结果回执。"""
        with self.changed:
            self._expire()
            if route == "pair":
                return {}
            key = body.get("key")
            if route == "target":
                if key is not None and (not isinstance(key, str) or not re.fullmatch(r"[0-9a-f-]{36}", key)):
                    raise BridgeError(400, "Edge 文档租约无效。")
                if self.key != key:
                    self._failure("EdgeTargetChanged", "原 Edge 标签页已解绑或已更换文档。")
                self.key, self.last_seen = key, time.monotonic()
                self.changed.notify_all()
                return {}
            if not key or key != self.key:
                raise BridgeError(409, "Edge 扩展租约已失效，可以用原配对凭据恢复。")
            self.last_seen = time.monotonic()
            if route == "poll":
                return self._poll(key)
            if route != "result":
                raise BridgeError(404, "未知的 Edge 路由。")
            self._received(body)
            return {}

    def _poll(self, key):
        """同一扩展短时等待工单或取消，换文档后不再给旧租约派发。"""
        deadline = time.monotonic() + POLL_SECONDS
        while key == self.key:
            self._expire()
            if key != self.key:
                break
            job = self.job
            if job and job.cancelled and not job.cancel_sent:
                job.cancel_sent = True
                return dict(kind="cancel", id=job.id, action=job.action)
            if job and not job.claimed:
                job.claimed = True
                return dict(kind="run", id=job.id, action=job.action, payload=job.payload, confirm=job.confirm)
            left = deadline - time.monotonic()
            if left <= 0:
                break
            self.changed.wait(left)
        return dict(kind="idle")

    def _received(self, body):
        """校验回执确实属于本工单，给真实能力目录追加浏览器动作。"""
        job = self.job
        if not job or not job.claimed or job.id != body.get("id"):
            raise BridgeError(409, "原 Edge 工单已结束。")
        if job.cancelled:
            self._failure("Cancelled", "Edge 请求已取消。")
            return
        response = body.get("response")
        if not isinstance(response, dict) or type(response.get("success")) is not bool:
            self._failure("InvalidEdgeResult", "Edge 回执缺少标准成功字段。")
            return
        if job.action == "runtime.capabilities" and response["success"]:
            data = response.get("data")
            if not isinstance(data, dict) or not isinstance(data.get("actions"), list) or not isinstance(data.get("commands"), list):
                self._failure("InvalidEdgeResult", "运行时没有返回可发现的动作与 GM 目录。")
                return
            browser = PAGE_ACTIONS + (FRAME_ACTIONS if data.pop("edgeFrames", False) is True else ())
            if data.pop("edgeInput", False) is True:
                browser += (INPUT_ACTION, DOM_ACTION)
            if data.pop("edgeTabs", False) is True:
                browser += TAB_ACTIONS
            reserved = {item["id"] for item in EDGE_ACTIONS} | {"runtime.screenshot"}
            # WebGL 画布内的虚拟文件不能经桌面 Player 的 PNG 路由领取。
            page_actions = [{key: value for key, value in item.items() if key != "edgeBrowserControl"}
                            for item in data["actions"] if isinstance(item, dict) and item.get("id") not in reserved]
            data["actions"] = page_actions + list(browser)
        self._complete(response)

    def runtime(self, method, path, body):
        """按标准独立 Player 协议接单、查询、取消与 ACK，不启动浏览器。"""
        with self.changed:
            self._expire()
            if method == "POST" and path == "/call":
                return self._submit(body)
            route = re.fullmatch(r"/jobs/([0-9a-f]{32})(/ack)?", path)
            if not route:
                raise BridgeError(404, "未知的运行时工单路径。")
            ident, ack = route.groups()
            if method == "POST" and ack:
                self.receipts.pop(ident, None)
                return {}
            if ack:
                raise BridgeError(404, "未知的运行时回执请求。")
            if method == "DELETE":
                if self.job and self.job.id == ident:
                    self._cancel()
                return {}
            if method == "GET":
                if ident in self.receipts:
                    return self.receipts[ident][1]
                if self.job and self.job.id == ident:
                    return dict(pending=True)
            raise BridgeError(404, "Edge 工单不存在或回执已经领取。")

    def _submit(self, body):
        """仅接受新工单。近时取消允许浏览器先释放动作，再服务测试的 finally。"""
        ident, name, payload = body.get("id"), body.get("action"), body.get("payload")
        seconds, confirm = body.get("timeoutSeconds"), body.get("confirm")
        if (not isinstance(ident, str) or not re.fullmatch(r"[0-9a-f]{32}", ident)
                or not isinstance(name, str) or not re.fullmatch(r"[A-Za-z0-9_.-]{1,128}", name)
                or not isinstance(payload, dict) or type(confirm) is not bool
                or type(seconds) not in (int, float) or not 0 < seconds <= 3600 or not isfinite(seconds)):
            raise BridgeError(400, "Edge 工单参数无效。")
        if name == "runtime.screenshot":
            raise BridgeError(400, "Edge 标签页没有桌面 Player 的截图文件领取接口。")
        browser_action = next((spec for spec in EDGE_ACTIONS if spec["id"] == name), None)
        if browser_action:
            validate(payload, browser_action["inputSchema"])
        original = self.key
        if self.job and self.job.cancelled:
            self.changed.wait_for(lambda: self.job is None or self.key != original, timeout=0.8)
        if not original or original != self.key:
            raise BridgeError(409, "Edge 扩展还没有上线。已认证的扩展会自动重试连接。")
        if self.job or ident in self.receipts or len(self.receipts) >= 16:
            raise BridgeError(409, "Edge 正在执行上一笔工单或等待回执确认。")
        binds = (name == "web.tab.bind" or (name == "web.tab.open" and payload.get("bind") is True)
                 or (name == "web.tab.navigate" and payload.get("rebind") is True))
        limit = 125 if binds else 32
        self.job = Job(ident, self.key, name, payload, confirm, time.monotonic() + min(seconds, limit))
        self.changed.notify_all()
        return dict(pending=True)


class Handler(BaseHTTPRequestHandler):
    """浏览器和本机 RevMCP 使用不同凭据，标准网页无法访问任何一侧。"""

    def log_message(self, *_args):
        """连接文件包含本机密钥，HTTP 的请求细节一律不写日志。"""

    def _send(self, status, result):
        """返回有限大小的 JSON，浏览器或客户端断开时停止写入。"""
        data = json.dumps(result, ensure_ascii=False, allow_nan=False).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Cache-Control", "no-store")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def _route(self):
        """检查回环 Host、调用来源和凭据，通过后才读入正文及执行路由。"""
        self.connection.settimeout(10)
        bridge = self.server.bridge
        browser = self.path.startswith("/edge/")
        origin = self.headers.get("Origin")
        token = bridge.browser_token if browser else bridge.runtime_token
        auth = self.headers.get("Authorization", "").encode("latin1")
        try:
            if (self.headers.get("Host") != f"127.0.0.1:{self.server.server_port}"
                    or not hmac.compare_digest(auth, ("Bearer " + token).encode("ascii"))
                    or (origin != EXTENSION_ORIGIN if browser else origin is not None)
                    or (not browser and self.headers.get("X-Rev-Session") != bridge.session_id)):
                raise BridgeError(403, "Edge 代理身份验证失败。")
            body = {}
            if self.command == "POST":
                limit = MAX_RESULT_BYTES if self.path == "/edge/result" else 1024 * 1024
                length = int(self.headers.get("Content-Length", "-1"))
                if not 0 < length <= limit or self.headers.get_content_type() != "application/json":
                    raise BridgeError(400, "Edge 请求正文格式或大小无效。")
                body = json.loads(self.rfile.read(length), parse_constant=self._nonfinite)
                if not isinstance(body, dict):
                    raise BridgeError(400, "Edge 请求需要 JSON 对象。")
            if browser:
                if self.command != "POST":
                    raise BridgeError(405, "Edge 扩展接口只接受 POST。")
                result = bridge.browser(self.path[6:], body)
            else:
                result = bridge.runtime(self.command, self.path, body)
            status = 200
        except (ValueError, RecursionError):
            status, result = 400, dict(message="Edge JSON 或工单参数无效。")
        except BridgeError as error:
            status, result = error.status, dict(message=str(error))
        except OSError:
            return
        try:
            self._send(status, result)
        except OSError:
            # 本机客户端可能在请求取消后先关掉连接。
            pass

    @staticmethod
    def _nonfinite(value):
        """拒绝 JSON 标准以外的 NaN 和无穷值。"""
        raise ValueError(value)

    # 三种方法共享同一套鉴权和请求限制。
    do_GET = do_POST = do_DELETE = _route


def _edge_profile(profile, pair_file, port):
    """读取稳定回环端口和扩展凭据。旧版配对文件可以在首次升级时原样接续。"""
    if profile.exists():
        data = json.loads(profile.read_text(encoding="utf-8"))
        if (not isinstance(data, dict) or type(data.get("port")) is not int or not 1 <= data["port"] <= 65535
                or not isinstance(data.get("browserToken"), str) or not re.fullmatch(r"[a-f0-9]{48}", data["browserToken"])):
            raise ValueError("Edge 配对配置格式无效。")
        if port and port != data["port"]:
            raise ValueError("这个 Edge 配对使用固定回环端口。另一个端口请使用另一个连接目录。")
        return data["port"], data["browserToken"]
    if pair_file.exists():
        match = re.fullmatch(r"(\d{1,5})\.([a-f0-9]{48})", pair_file.read_text(encoding="utf-8").strip())
        if not match or not 1 <= int(match[1]) <= 65535 or (port and int(match[1]) != port):
            raise ValueError("旧 Edge 配对文件的格式或端口与启动参数不一致。")
        return int(match[1]), match[2]
    return port, secrets.token_hex(24)


def _private_write(path, value, replace=False):
    """先完整写入本机文件再发布，凭据文件沿用当前用户目录的访问边界。"""
    pending = path.with_name(path.name + "." + secrets.token_hex(8) + ".tmp")
    try:
        with os.fdopen(os.open(pending, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600), "w", encoding="utf-8") as handle:
            handle.write(value)
        if replace:
            pending.replace(path)
        else:
            os.link(pending, path)
    finally:
        pending.unlink(missing_ok=True)


def serve_edge(endpoint, port):
    """启动转发代理。进程退出回收运行凭据，设备配对用同一端口跨启动恢复。"""
    path = Path(endpoint).resolve()
    if path.name != "runtime.json":
        raise ValueError("Edge 连接文件必须命名为 runtime.json。")
    path.parent.mkdir(parents=True, exist_ok=True)
    pair_file = path.with_name("edge-pair.txt")
    profile = path.with_name("edge-device.json")
    saved_port, browser_token = _edge_profile(profile, pair_file, port)
    # 先成功占用同一个回环端口，才能替换旧进程留下的运行端点。
    with ThreadingHTTPServer(("127.0.0.1", saved_port), Handler) as server:
        server.bridge = bridge = Bridge(browser_token)
        url = f"http://127.0.0.1:{server.server_port}"
        if path.exists():
            previous = json.loads(path.read_text(encoding="utf-8"))
            if not isinstance(previous, dict) or previous.get("url") != url or previous.get("memoryJobs") is not True:
                raise ValueError("运行端点已被其他实例使用，请选择独立的 Edge 连接目录。")
        if not profile.exists():
            _private_write(profile, json.dumps(dict(port=server.server_port, browserToken=browser_token)))
        if not pair_file.exists():
            _private_write(pair_file, f"{server.server_port}.{browser_token}\n")
        metadata = dict(protocol=1, url=url, sessionId=bridge.session_id, token=bridge.runtime_token,
                        memoryJobs=True, relativeDeadlines=True, edgeBridge=True)
        serialized = json.dumps(metadata)
        try:
            _private_write(path, serialized, replace=True)
            print(f"RevMCP Edge 正在监听 {url}\n配对码文件 {pair_file}\n运行时连接文件 {path}", flush=True)
            server.serve_forever()
        except KeyboardInterrupt:
            return
        finally:
            if path.exists() and path.read_text(encoding="utf-8") == serialized:
                path.unlink(missing_ok=True)
