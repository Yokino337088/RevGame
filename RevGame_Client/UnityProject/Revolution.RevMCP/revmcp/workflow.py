"""Cross-backend test plans. Validate first; always attempt every cleanup step."""
import time
from contextlib import nullcontext
from revautomation.client import RevError, RevCancelled
from revautomation.pipeline import argument_references, map_arguments, resolve, matches, validate_condition, pointer


def ready_method(known, key, step, timeout):
    """仅将无参、就绪为真的只读等待交给同一目录声明的等价动作。"""
    until = step.get("until") or {}
    if (key[0] != "game" or step.get("arguments") or until.get("path") != "/data/ready"
            or until.get("equals") is not True or until.get("mode", "auto") != "auto" or timeout < .01):
        return None
    source = known.get(key) or {}
    name = source.get("readyWait")
    if not isinstance(name, str) or not name or name == key[1]:
        return None
    target = known.get(("game", name)) or {}
    if any(spec.get("readOnly") is not True or spec.get("confirm") for spec in (source, target)):
        return None
    return name


def next_interval(until, response, last, delay):
    """显式固定间隔维持兼容。自动模式遇进度推进立即缩短，同一状态则退避到上限。"""
    ceiling = until.get("intervalSeconds", .2)
    if until.get("mode") == "poll" or ("intervalSeconds" in until and until.get("mode") != "adaptive"):
        return None, ceiling
    try:
        watched = pointer(response, until["path"])
    except RevError:
        watched = None
    data = response.get("data")
    # 只比较状态、进度和目标值，帧号或时钟变化不能让退避失效。
    marker = (watched, data.get("screen"), data.get("progress"), data.get("stage")) if isinstance(data, dict) else watched
    return marker, min(ceiling, .04 if not delay or marker != last else delay * 2)


def run(hub, plan, cancel=None):
    """先校验整份计划与快照复用条件，执行后无论失败或取消都逐条尝试 finally。

    $ref 保留原始 JSON 类型，不能把对象/数字先转成字符串。until 只重复只读
    查询；业务变更只执行一次。断言检查 response 内的精确值，不解析自然语言。
    """
    if not isinstance(plan, dict) or set(plan) - {"name", "intent", "steps", "finally"} or not isinstance(plan.get("steps"), list) or not plan["steps"]:
        raise RevError("Plan requires nonempty steps; optional name and finally")
    if not isinstance(plan.get("finally", []), list):
        raise RevError("finally must be an array")
    if not isinstance(plan.get("intent", ""), str) or len(plan.get("intent", "")) > 512:
        raise RevError("intent requires a string of at most 512 characters")
    targets = {step.get("target") for step in [*plan["steps"], *plan.get("finally", [])]
               if isinstance(step, dict) and isinstance(step.get("target"), str)}
    discover_for_plan = getattr(hub, "discover_for_plan", None)
    catalog = discover_for_plan(targets, cancel) if discover_for_plan else hub.discover(cancel)
    # 原生 Hub 在合并目标时建好索引，其他适配器仍可提供普通字典。
    known = getattr(catalog, "by_key", None)
    if known is None:
        known = {(s["target"], s["id"]): s for s in catalog["actions"]}
        known.update({("gm", c["name"]): c for c in catalog["commands"]})
    ids = set()
    # 浏览器级动作在文档切换前后都可发现；游戏、输入和 GM 必须取新绑定的真实清单。
    browser_actions = {key for key, spec in known.items() if spec.get("edgeBrowserControl") is True}

    def binds_document(key, arguments):
        """只有承诺交付新文档的动作才能刷新计划的游戏能力检查点。"""
        return key in browser_actions and (
            key == ("game", "web.tab.bind")
            or (key == ("game", "web.tab.open") and arguments.get("bind") is True)
            or (key == ("game", "web.tab.navigate") and arguments.get("rebind") is True))

    checkpoint = None
    page_steps = {}
    for phase in ("steps", "finally"):
        previous = None
        for step in plan.get(phase, []):
            if not isinstance(step, dict) or set(step) - {"id", "target", "action", "arguments", "confirm", "expect", "until", "intent", "reuse"}:
                raise RevError("Unknown plan step fields")
            if not isinstance(step.get("intent", ""), str) or len(step.get("intent", "")) > 512:
                raise RevError("step intent requires a string of at most 512 characters")
            key = (step.get("target"), step.get("action"))
            if not all(isinstance(value, str) for value in key):
                raise RevError("Plan target and action must be strings")
            spec = known.get(key)
            deferred = checkpoint is not None and key[0] in ("game", "gm") and key not in browser_actions
            if deferred:
                page_steps[id(step)] = checkpoint
            if spec is None and not deferred:
                raise RevError("Plan references an unavailable capability: " + str(step.get("action")))
            if not isinstance(step.get("arguments", {}), dict) or type(step.get("confirm", False)) is not bool or not isinstance(step.get("expect", []), list):
                raise RevError("Invalid arguments/confirm/expect")
            refs = argument_references(step["action"] if step["target"] == "editor" else None, step.get("arguments", {}))
            for source, _ in refs:
                if source not in ids:
                    raise RevError("Plan reference must point to an earlier step: " + source)
            for condition in step.get("expect", []):
                validate_condition(condition)
            until = step.get("until")
            if until is not None:
                if not isinstance(until, dict) or set(until) - {"path", "equals", "exists", "timeoutSeconds", "intervalSeconds", "mode"}:
                    raise RevError("Invalid until fields")
                if not deferred and not spec.get("readOnly", False):
                    raise RevError("until can only repeat explicitly readOnly queries")
                if until.get("mode", "auto") not in ("auto", "poll", "adaptive"):
                    raise RevError("until.mode 仅支持 auto、poll 或 adaptive")
                validate_condition({k: v for k, v in until.items() if k not in ("timeoutSeconds", "intervalSeconds", "mode")})
                for key, default in (("timeoutSeconds", 30), ("intervalSeconds", .2)):
                    number = until.get(key, default)
                    if type(number) not in (int, float) or not 0 < number <= 3600:
                        raise RevError("Invalid until duration")
            if "reuse" in step:
                # 不跨写入、不跨 finally、不跨文档或实例，不允许把复用当成一次新观察。
                if (phase != "steps" or not previous or deferred or key[0] != "game" or until is not None
                        or not step["reuse"] or step["reuse"] != previous.get("id") or previous.get("reuse")
                        or key != (previous["target"], previous["action"]) or not spec.get("readOnly")
                        or spec.get("confirm") or step.get("arguments") or previous.get("arguments")
                        or step.get("confirm") or previous.get("confirm")):
                    raise RevError("reuse 只允许复核上一步同名无参只读快照")
            previous = step

            if step.get("id") is not None:
                name = step["id"]
                if not isinstance(name, str) or not name or "#" in name or name in ids:
                    raise RevError("Step ids must be nonempty, unique and contain no #")
                ids.add(name)
            # 引用值和换页后的能力必须到调用时核对，其余参数在首个变更之前校验。
            if not refs and not deferred:
                hub.validate_call(step["target"], step["action"], step.get("arguments", {}), step.get("confirm", False), catalog)
            if binds_document(key, step.get("arguments", {})):
                checkpoint = id(step)
    report = dict(success=True, name=plan.get("name", "agent-test"), steps=[], cleanup=[])
    responses = {}
    bound_checkpoint = None
    catalog_checkpoint = None
    page_catalog = None

    def activity_scope(**values):
        activity = getattr(hub, "activity", None)
        return activity.scope(**values) if activity else nullcontext()

    def execute(step, token):
        activity = getattr(hub, "activity", None)
        ticket = activity.start("plan", step["action"], {"expect": step.get("expect", []), "until": step.get("until")}) if activity else None
        try:
            row = execute_core(step, token)
        except (Exception, KeyboardInterrupt) as exc:
            if activity:
                activity.finish(ticket, error=exc)
            raise
        if activity:
            activity.finish(ticket, row["response"])
        return row

    def execute_core(step, token):
        """原子观察优先，轮询兼容旧目录。只要发出请求就不因失败改走另一条路径。"""
        nonlocal bound_checkpoint, catalog_checkpoint, page_catalog
        started = time.monotonic()
        until = step.get("until")
        deadline = started + (until.get("timeoutSeconds", 30) if until else hub.timeout)
        count = 0
        key = (step["target"], step["action"])
        is_binding = binds_document(key, step.get("arguments", {}))
        expected_page = page_steps.get(id(step))
        active_catalog = catalog
        if is_binding:
            bound_checkpoint = None
        if expected_page is not None:
            if bound_checkpoint != expected_page:
                raise RevError("计划中的 Edge 网页绑定没有成功，停止该页的输入或 GM。")
            if catalog_checkpoint != expected_page:
                page_catalog = hub.discover(token)
                catalog_checkpoint = expected_page
            if key[0] == "gm":
                spec = next((item for item in page_catalog["commands"] if item["name"] == key[1]), None)
            else:
                spec = next((item for item in page_catalog["actions"] if (item["target"], item["id"]) == key), None)
            if spec is None:
                raise RevError("新绑定的 Edge 网页未注册能力：" + key[1])
            if until and not spec.get("readOnly"):
                raise RevError("until can only repeat explicitly readOnly queries")
            active_catalog = page_catalog
        timeout = until.get("timeoutSeconds", 30) if until else 0
        wait = ready_method(known, key, step, timeout) if until and expected_page is None and timeout <= hub.timeout else None
        delay, last = 0, None
        while True:
            if token is not None and token.is_set():
                raise RevCancelled("Plan cancelled")
            action = step["action"] if step["target"] == "editor" else None
            arguments = map_arguments(action, step.get("arguments", {}), lambda value: resolve(value, responses))
            if expected_page is not None:
                hub.validate_call(key[0], key[1], arguments, step.get("confirm", False), active_catalog)
            if step.get("reuse"):
                response = responses[step["reuse"]]
                break
            if wait:
                # 只提交一次。宿主返回的业务数据仍需经过与轮询相同的后置判断。
                response = hub.call("game", wait, {"timeoutSeconds": timeout}, False, token, active_catalog)
                count = 1
                if response.get("success") and (not matches(response, until) or time.monotonic() > deadline):
                    response = dict(response, success=False, error="ConditionTimeout")
                break
            response = hub.call(key[0], key[1], arguments, step.get("confirm", False), token, active_catalog)
            count += 1
            if not response.get("success") or not until or matches(response, until):
                break
            if time.monotonic() >= deadline:
                response = dict(response, success=False, error="ConditionTimeout")
                break
            last, delay = next_interval(until, response, last, delay)
            seconds = min(delay, max(0, deadline - time.monotonic()))
            if token is not None and token.wait(seconds):
                raise RevCancelled("Plan cancelled")
            if token is None:
                time.sleep(seconds)
        # 调用失败或等待超时时保留首个错误和现场。只有完成的动作才检查后置断言。
        if response.get("success"):
            for condition in step.get("expect", []):
                if not matches(response, condition):
                    response = dict(response, success=False, error="AssertionFailed", assertion=condition)
                    break
        if step.get("id"):
            responses[step["id"]] = response
        if is_binding and response.get("success"):
            bound_checkpoint = id(step)
        row = dict(id=step.get("id"), target=step["target"], action=step["action"], response=response,
                   polls=count, seconds=time.monotonic() - started)
        if wait:
            row["waitAction"] = wait
        if step.get("reuse"):
            row["reusedFrom"] = step["reuse"]
        return row

    try:
        for step in plan["steps"]:
            with activity_scope(plan=report["name"], phase="steps", step=step.get("id", step["action"]), intent=step.get("intent", plan.get("intent", ""))):
                row = execute(step, cancel)
            report["steps"].append(row)
            if not row["response"].get("success"):
                report["success"] = False
                break
    except (RevError, OSError, ValueError, TimeoutError, KeyboardInterrupt) as exc:
        report.update(success=False, error=str(exc), cancelled=isinstance(exc, (RevCancelled, KeyboardInterrupt)))
    finally:
        for step in plan.get("finally", []):
            try:
                with activity_scope(plan=report["name"], phase="finally", step=step.get("id", step["action"]), intent=step.get("intent", "")):
                    row = execute(step, None)  # Cancellation must not skip cleanup.
                report["cleanup"].append(row)
                if not row["response"].get("success"):
                    report["success"] = False
            except (RevError, OSError, ValueError, TimeoutError, KeyboardInterrupt) as exc:
                report["cleanup"].append(dict(action=step["action"], error=str(exc)))
                report["success"] = False
    return report
