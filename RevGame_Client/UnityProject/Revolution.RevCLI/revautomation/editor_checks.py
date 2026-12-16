"""把在线编译与只读查询组合成独立的 CLI 操作，不启动工程、不切换 Play。"""

import json
from pathlib import Path
import time

from .errors import RevError, RevCompilationError


def verify_compilation(client, full=False):
    """只在目标工程的编辑态提交一次重编，跨域后以会话和工单双重核实终态。"""
    steps = []
    request_id = None
    session = None

    def fail(reason, detail=None):
        """停止后续写入，保留失败动作、原始诊断和可能仍在运行的请求号。"""
        return dict(success=False, message=reason, requestId=request_id, steps=steps, diagnostic=detail)

    for action in ("editor.status", "editor.refresh", "editor.wait", "editor.recompile",
                   "editor.wait", "editor.compilation"):
        started = time.monotonic()
        row = dict(action=action, success=False)
        steps.append(row)
        try:
            response = client.wait_ready() if action == "editor.wait" else client.call(action, {})
        except (RevError, OSError, ValueError, TimeoutError) as error:
            return fail(str(error), error.diagnostics if isinstance(error, RevCompilationError) else None)
        finally:
            row["milliseconds"] = round((time.monotonic() - started) * 1000, 1)
        if not isinstance(response, dict) or response.get("success") is not True:
            return fail(action + " 未成功，停止执行", response)
        if full:
            row["response"] = response
        data = response.get("data") or {}
        if not isinstance(data, dict):
            return fail("编辑器回执结构异常", response)
        if action == "editor.status":
            if (data.get("playing") is not False or data.get("compiling") is not False
                    or data.get("updating") is not False or not data.get("project")
                    or Path(data["project"]).resolve() != client.project.resolve()):
                return fail("目标工程不符或编辑器尚未处于空闲编辑态", response)
            session = (client.endpoint() or {}).get("sessionId")
            if not session:
                return fail("无法识别在线会话")
        elif action == "editor.wait":
            # 域重载允许 domainId 变化。进程会话切换或用户进入 Play 都必须停止。
            endpoint = response.get("endpoint") or {}
            if endpoint.get("playing") is not False or endpoint.get("sessionId") != session:
                return fail("编辑器会话或运行状态已改变", response)
        elif action == "editor.recompile":
            request_id = response.get("id")
            if not request_id:
                return fail("缺少重编工单号", response)
        elif action == "editor.compilation":
            messages = data.get("messages")
            if (data.get("sessionId") != session or data.get("requestId") != request_id
                    or data.get("finished") is not True or data.get("compiling") is not False
                    or data.get("failed") is not False or not isinstance(messages, list)
                    or any(not isinstance(item, dict) or item.get("type") not in ("Warning", "Info")
                           for item in messages)):
                return fail("编译未完成、回执不匹配或存在错误，请查诊断", response)
        row["success"] = True
    return dict(success=True, sessionId=session, requestId=request_id, finished=True, failed=False,
                compiling=False, errors=0, warnings=sum(m["type"] == "Warning" for m in messages), steps=steps)


def read_batch(client, actions, manifest):
    """只合并已知同步、无参数、显式只读的查询，仍由在线桥逐步预检。"""
    allowed = {"editor.status", "editor.compilation", "scene.list"}
    specs = {item["id"]: item for item in manifest["actions"]}
    if not 1 <= len(actions) <= 64:
        raise RevError("只读批次需要 1 至 64 个动作")
    steps = []
    for index, action in enumerate(actions):
        spec = specs.get(action, {})
        if action not in allowed or spec.get("readOnly") is not True or spec.get("keys") != []:
            raise RevError("不支持的批量只读查询 " + action)
        steps.append(dict(id=f"q{index}", action=action, payload={}))
    response = client.call("batch.call", dict(steps=steps, stopOnError=True))
    data = response.get("data") or {}
    rows = data.get("results") or []
    # 部分完成也按失败处理，保留原始回执，禁止用串行重试掩盖本次错误。
    if (response.get("success") is not True or data.get("success") is not True
            or len(rows) != len(steps) or data.get("validateOnly") is not False or data.get("failed") != 0
            or any(row.get("success") is not True or row.get("action") != step["action"]
                   or row.get("id") != step["id"] for row, step in zip(rows, steps))):
        return dict(success=False, message="只读批次未完整执行", diagnostic=response)
    try:
        return dict(success=True, id=response.get("id"), results=[
            dict(action=row["action"], data=json.loads(row["dataJson"])) for row in rows])
    except (KeyError, TypeError, ValueError):
        return dict(success=False, message="只读结果无法解析", diagnostic=response)
