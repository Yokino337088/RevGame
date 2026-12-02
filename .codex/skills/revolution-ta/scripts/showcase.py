"""编排展示方案、Unity 生成、帧采样与同机位对照。工具只传输声明式数据。"""

from __future__ import annotations

import argparse
import base64
import json
import re
import struct
import subprocess
import sys
from pathlib import Path


# 所有模板与脚本一起分发，安装后的插件也可离线读取。
TEMPLATES = Path(__file__).resolve().parents[1] / "assets" / "showcase"
INSTALL_FOLDER = Path("Assets/RevTAShowcase")
PNG_HEADER = b"\x89PNG\r\n\x1a\n"
SEEK = "TA/展示采样"
CHECK = "TA/展示验收"
ORBIT = "TA/展示转动"
REPLAY = "TA/展示重播"


class ToolError(RuntimeError):
    """保存可以原样交付给调用者的可读错误。"""


def read_json(file):
    """读取 UTF-8 方案和回执，兼容 Unity 输出的 BOM。"""
    return json.loads(Path(file).read_text(encoding="utf-8-sig"))


def write_json(file, data):
    """以独占创建写 JSON，旧证据与用户草稿不会被覆盖。"""
    file.parent.mkdir(parents=True, exist_ok=True)
    with file.open("x", encoding="utf-8") as stream:
        json.dump(data, stream, ensure_ascii=False, indent=2, allow_nan=False)
        stream.write("\n")


def shape(value, names, where):
    """拒绝漏写或拼错的字段，避免导入器把缺省值解释成有效设计。"""
    if not isinstance(value, dict) or set(value) != set(names.split()):
        raise ToolError(f"{where} 字段应为 {names}。")


def interval(value, minimum, maximum, where, whole=False):
    """校验闭区间与类型。JSON 的 true 和 false 不代表数值。"""
    types = (int,) if whole else (int, float)
    if type(value) not in types or not minimum <= value <= maximum:
        raise ToolError(f"{where} 需要{'整数' if whole else '数值'}，范围 {minimum} 至 {maximum}。")
    return value


def check_text(value, where, maximum):
    """保留适合显示和定位的短文本。"""
    if not isinstance(value, str) or not value.strip() or len(value) > maximum:
        raise ToolError(f"{where} 需要非空文本，最多 {maximum} 字。")


def asset_path(value, where, optional=False):
    """Unity 路径按 Assets 根定位，拒绝路径穿越和反斜杠。"""
    if value == "" and optional:
        return
    if not isinstance(value, str) or not re.fullmatch(r"Assets(?:/[^/\\:*?\"<>|\x00-\x1f]+)+", value):
        raise ToolError(f"{where} 需要工程相对的 Assets 路径。")
    if any(part in (".", "..") or part.endswith((" ", ".")) for part in value.split("/")):
        raise ToolError(f"{where} 包含无效路径段。")


def project_root(value):
    """确认项目身份后返回解析过的路径。"""
    root = Path(value).resolve()
    if not (root / "Assets").is_dir() or not (root / "ProjectSettings" / "ProjectVersion.txt").is_file():
        raise ToolError(f"当前目录不是 Unity 工程。{root}")
    return root


def validate(recipe, project=None):
    """核对完整时间轴、镜头、采样窗口及素材存在性。返回原方案供后续共用。"""
    shape(recipe, "version id title purpose fps durationFrames idleStartFrame burstFrame seed actorScale "
        "actorPrefab animationClip musicClip cueClip cueFrame background bodyColor accentColor shots capture", "方案")
    interval(recipe["version"], 1, 1, "version", whole=True)
    if not isinstance(recipe["id"], str) or not re.fullmatch(r"[a-z][a-z0-9-]{0,47}", recipe["id"]):
        raise ToolError("id 需以小写字母开头，最多 48 位小写字母、数字或连字符。")
    check_text(recipe["title"], "title", 80)
    check_text(recipe["purpose"], "purpose", 500)
    interval(recipe["fps"], 1, 120, "fps", whole=True)
    duration = interval(recipe["durationFrames"], 2, 12000, "durationFrames", whole=True)
    idle = interval(recipe["idleStartFrame"], 1, duration - 1, "idleStartFrame", whole=True)
    for key in ("burstFrame", "cueFrame"):
        interval(recipe[key], 0, idle - 1, key, whole=True)
    interval(recipe["seed"], 1, 2147483647, "seed", whole=True)
    interval(recipe["actorScale"], .01, 100, "actorScale")

    for key in ("actorPrefab", "animationClip", "musicClip", "cueClip"):
        value = recipe[key]
        asset_path(value, key, optional=True)
        if value and project is not None:
            file = (project / value).resolve()
            if not file.is_file() or not file.is_relative_to((project / "Assets").resolve()):
                raise ToolError(f"当前工程缺少 {key} 的资源。{value}")
    if recipe["animationClip"] and not recipe["actorPrefab"]:
        raise ToolError("指定动作片段时需对应的角色 Prefab。")
    if recipe["actorPrefab"] and not recipe["actorPrefab"].lower().endswith(".prefab"):
        raise ToolError("actorPrefab 需指向可实例化的 .prefab。")

    for key in ("background", "bodyColor", "accentColor"):
        color = recipe[key]
        shape(color, "r g b a", key)
        for channel in "rgba":
            interval(color[channel], 0, 1, f"{key}.{channel}")

    shots = recipe["shots"]
    if not isinstance(shots, list) or not 2 <= len(shots) <= 32:
        raise ToolError("需要 2 至 32 段镜头。")
    next_frame = 0
    names = set()
    starts = set()
    for shot in shots:
        shape(shot, "name start end from to keyLight accent", "镜头")
        check_text(shot["name"], "镜头名", 60)
        if shot["name"] in names:
            raise ToolError("镜头名需要唯一。")
        names.add(shot["name"])
        start = interval(shot["start"], next_frame, next_frame, "镜头首帧", whole=True)
        next_frame = interval(shot["end"], start + 1, duration, "镜头结束帧", whole=True)
        starts.add(start)
        interval(shot["keyLight"], 0, 8, "keyLight")
        interval(shot["accent"], 0, 2, "accent")
        for endpoint in ("from", "to"):
            lens = shot[endpoint]
            shape(lens, "yaw pitch distance fov lookHeight", f"{shot['name']}.{endpoint}")
            for key, low, high in (("yaw", -360, 360), ("pitch", -75, 75), ("distance", .2, 60), ("fov", 15, 100), ("lookHeight", -10, 20)):
                interval(lens[key], low, high, f"{shot['name']}.{endpoint}.{key}")
    if next_frame != duration or idle not in starts:
        raise ToolError("镜头必须覆盖全时间轴，待机起点需单独切镜。")

    capture = recipe["capture"]
    shape(capture, "width height frames", "capture")
    interval(capture["width"], 16, 1920, "输出宽度", whole=True)
    interval(capture["height"], 16, 1080, "输出高度", whole=True)
    frames = capture["frames"]
    if not isinstance(frames, list) or not 2 <= len(frames) <= 12:
        raise ToolError("每组采样需 2 至 12 帧。")
    for frame in frames:
        interval(frame, 0, duration - 1, "取样帧", whole=True)
    if len(set(frames)) != len(frames) or min(frames) >= idle or max(frames) < idle:
        raise ToolError("取样帧不能重复，并需覆盖入场与待机。")
    return recipe


def install(project):
    """复制模板并保留用户接线。预检通过后才落盘，重跑可复用同内容文件。"""
    target = (project / INSTALL_FOLDER).resolve()
    if not target.is_relative_to((project / "Assets").resolve()):
        raise ToolError("安装目录不在当前工程内。")
    entries = []
    for branch in ("Runtime", "Editor"):
        for source in sorted((TEMPLATES / branch).iterdir()):
            output = target / branch / source.name.removesuffix(".txt")
            content = source.read_bytes()
            if not output.resolve().is_relative_to(target):
                raise ToolError(f"安装目标重定向到了目录之外。{output}")
            if output.exists() and output.read_bytes().replace(b"\r\n", b"\n") != content.replace(b"\r\n", b"\n"):
                raise ToolError(f"模板已有项目修改，请按现有接线合并。{output}")
            entries.append((output, content))
    created = []
    for output, content in entries:
        if not output.exists():
            output.parent.mkdir(parents=True, exist_ok=True)
            with output.open("xb") as stream:
                stream.write(content)
            created.append(output.relative_to(project).as_posix())
    return {"success": True, "folder": INSTALL_FOLDER.as_posix(), "created": created}


def call_file(entry, args, payload=None, timeout=240, expect_success=True):
    """用参数数组调用现有 Revolution 工具，保持路径、UTF-8 和 JSON 的边界。"""
    entry = Path(entry).resolve()
    if not entry.is_file():
        raise ToolError(f"未找到 Revolution 工具入口。{entry}")
    command = [sys.executable, "-X", "utf8", "-B", str(entry), *map(str, args)]
    result = subprocess.run(command, input=None if payload is None else json.dumps(payload, ensure_ascii=False, allow_nan=False).encode(),
        capture_output=True, timeout=timeout)
    try:
        value = json.loads(result.stdout)
    except (UnicodeDecodeError, ValueError):
        raise ToolError((result.stderr or result.stdout).decode("utf8", "replace")[:1200]) from None
    if expect_success and (result.returncode != 0 or not value.get("success")):
        brief = value.get("message") or value.get("error") or "工具步骤未通过"
        for step in value.get("steps", []):
            reply = step.get("response", {})
            if not reply.get("success", True) or step.get("assertion"):
                brief += f"，{step.get('id', step.get('action'))} {reply.get('message', '')} {step.get('assertion', '')}"
                break
        raise ToolError(brief[:1400])
    return value


def build(args, recipe, project):
    """调用工程中实际注册的生成动作。在线模式先刷新资源并等待编译稳定。"""
    cli_args = ["--project", project, "--mode", args.mode, "--full", "--timeout", "360"]
    if args.mode == "live":
        call_file(args.cli, [*cli_args, "editor", "refresh"])
        call_file(args.cli, [*cli_args, "editor", "wait"])
    payload = {"recipeJson": json.dumps(recipe, ensure_ascii=False, allow_nan=False), "parent": args.parent}
    settings = [item for key, value in payload.items() for item in ("--set", key + "=" + json.dumps(value, ensure_ascii=False))]
    return call_file(args.cli, [*cli_args, "--confirm", "call", "ta.showcase.build", *settings], timeout=440)


def step(name, target, action, arguments=None, checks=None):
    """构造一条可读的 RevMCP 计划步骤。"""
    row = {"id": name, "target": target, "action": action}
    if arguments is not None:
        row["arguments"] = arguments
    if checks:
        row["expect"] = [{"path": f"/data/{key}", "equals": value} for key, value in checks.items()]
    return row


def sample_plan(recipe, errors):
    """每个样点都通过真实 GM 定帧并验收。最后检查转台，结束时恢复自动播放。"""
    steps = [step("identity", "game", "ta.showcase.state", checks={"id": recipe["id"]})]
    capture = recipe["capture"]
    for frame in capture["frames"]:
        shot = next(s for s in recipe["shots"] if frame < s["end"])
        steps.extend((
            step(f"seek-{frame}", "gm", SEEK, {"arg0": frame}, {"message": f"frame {frame}"}),
            step(f"check-{frame}", "gm", CHECK, {"arg0": frame}, {"message": f"ready {frame}"}),
            step(f"state-{frame}", "game", "ta.showcase.state", checks={"id": recipe["id"], "frame": frame,
                "shot": shot["name"], "manual": True, "idle": frame >= recipe["idleStartFrame"]}),
            step(f"image-{frame}", "game", "ta.showcase.capture", {"width": capture["width"], "height": capture["height"]}),
        ))
    # 约六分之一秒后验收发射。低帧率时直接在发射帧验证，避免跳到特效结束后。
    burst_frame = min(recipe["durationFrames"] - 1, recipe["burstFrame"] + recipe["fps"] // 6)
    idle = recipe["idleStartFrame"]
    steps.extend((
        step("burst", "gm", SEEK, {"arg0": burst_frame}, {"message": f"frame {burst_frame}"}),
        step("burst-state", "game", "ta.showcase.state", checks={"frame": burst_frame}),
        step("idle", "gm", SEEK, {"arg0": idle}, {"message": f"frame {idle}"}),
        step("before-orbit", "game", "ta.showcase.state", checks={"idle": True}),
        step("rotate", "gm", ORBIT, {"arg0": 30}, {"message": "orbit"}),
        step("after-orbit", "game", "ta.showcase.state", checks={"idle": True, "frame": idle}),
        step("logs", "game", "runtime.logs", checks={"errorCount": errors}),
    ))
    return {"name": f"{recipe['id']} 展示验收", "steps": steps,
        "finally": [step("resume", "gm", REPLAY, checks={"message": "replayed"})]}


def data_for(result, name, section="steps"):
    """只接受真实成功步骤返回的业务载荷。"""
    reply = next((row["response"] for row in result[section] if row.get("id") == name), None)
    if reply is None or not reply.get("success"):
        raise ToolError(f"没有找到成功完成的步骤。{name}")
    return reply["data"]


def mcp_args(args, project):
    """在线工程从项目取端点，独立开发会话则使用显式的 runtime.json。"""
    result = ["--project", project, "--full"]
    if args.runtime_endpoint:
        result.extend(("--runtime-endpoint", Path(args.runtime_endpoint).resolve()))
    return result


def png_size(data):
    """只从 PNG 首块读取尺寸。实际像素差由 Frame Compare 计算。"""
    if len(data) < 24 or data[:8] != PNG_HEADER or data[8:16] != b"\x00\x00\x00\rIHDR":
        raise ToolError("抓帧不是有效的 PNG。")
    return struct.unpack(">II", data[16:24])


def save_frame(out, label, image, recipe, frame):
    """核对帧身份和尺寸，再保存 PNG 与无大字节字段的回执。"""
    capture = recipe["capture"]
    state = image["showcase"]
    if state["id"] != recipe["id"] or state["frame"] != frame or not state["manual"]:
        raise ToolError(f"截图身份或帧不符。{label}")
    png = base64.b64decode(image["base64"], validate=True)
    sizes = (capture["width"], capture["height"])
    if png_size(png) != sizes or (image["width"], image["height"]) != sizes or len(png) != image["bytes"]:
        raise ToolError(f"截图尺寸或字节数不符。{label}")
    file = out / (label + ".png")
    with file.open("xb") as stream:
        stream.write(png)
    receipt = {key: value for key, value in image.items() if key != "base64"}
    receipt["path"] = file.as_posix()
    write_json(file.with_suffix(".json"), receipt)


def accept(args, recipe, project):
    """验收拥有的开发态场景，断言真实注册和状态，成功或失败都恢复播放。"""
    argv = mcp_args(args, project)
    state = call_file(args.mcp, [*argv, "call", "game", "ta.showcase.state"])["data"]
    if state["id"] != recipe["id"]:
        raise ToolError("当前 Play 会话不属于这份方案。")
    baseline = call_file(args.mcp, [*argv, "call", "game", "runtime.logs"])["data"]["errorCount"]
    out = Path(args.out).resolve()
    out.mkdir(parents=True, exist_ok=False)
    result = call_file(args.mcp, [*argv, "run", "-"], sample_plan(recipe, baseline), timeout=360)
    data_for(result, "resume", "cleanup")
    if data_for(result, "burst-state")["particles"] <= 0:
        raise ToolError("揭示后的取样帧没有活粒子。")
    before = data_for(result, "before-orbit")
    after = data_for(result, "after-orbit")
    if before["cameraPosition"] != after["cameraPosition"] or abs((after["actorYaw"] - before["actorYaw"] - 30 + 180) % 360 - 180) > .001:
        raise ToolError("待机转动的角色偏角或镜头状态与预期不一致。")

    for frame in recipe["capture"]["frames"]:
        state = data_for(result, f"state-{frame}")
        shot = next(s for s in recipe["shots"] if frame < s["end"])
        if abs(state["strength"] - shot["accent"]) > .001:
            raise ToolError(f"第 {frame} 帧的 Renderer 覆盖值不符合方案。")
        progress = (frame - shot["start"]) / max(1, shot["end"] - shot["start"] - 1)
        smooth = progress * progress * (3 - 2 * progress)
        fov = shot["from"]["fov"] + smooth * (shot["to"]["fov"] - shot["from"]["fov"])
        if abs(state["fov"] - fov) > .001 or (frame < recipe["burstFrame"] and state["particles"] != 0):
            raise ToolError(f"第 {frame} 帧的相机或粒子状态不符合方案。")
        save_frame(out, f"frame-{frame:05d}", data_for(result, f"image-{frame}"), recipe, frame)

    bad = {"name": "帧越界保护", "steps": [
        step("begin", "gm", SEEK, {"arg0": 0}, {"message": "frame 0"}),
        step("reject", "gm", SEEK, {"arg0": recipe["durationFrames"]}),
    ], "finally": [
        step("preserved", "game", "ta.showcase.state", checks={"id": recipe["id"], "frame": 0, "manual": True}),
        step("resume", "gm", REPLAY, checks={"message": "replayed"}),
    ]}
    negative = call_file(args.mcp, [*argv, "run", "-"], bad, expect_success=False)
    rejected = next((s["response"] for s in negative.get("steps", []) if s.get("id") == "reject"), {})
    if negative["success"] or rejected.get("success") is not False or "有效帧" not in rejected.get("message", ""):
        raise ToolError("未观察到越界帧的业务拒绝。")
    data_for(negative, "preserved", "cleanup")
    data_for(negative, "resume", "cleanup")
    logs = call_file(args.mcp, [*argv, "call", "game", "runtime.logs"])["data"]
    if logs["errorCount"] != baseline:
        raise ToolError("验收期间出现新的 Unity Error 或 Exception。")
    evidence = {"success": True, "frames": recipe["capture"]["frames"], "output": out.as_posix(),
        "orbit": after["actorYaw"], "frameRejection": rejected["message"], "newErrors": 0}
    write_json(out / "verification.json", evidence)
    return evidence


def clock(receipt):
    """优先用演出帧号换算秒。旧工具可使用已对齐的顶层 time。"""
    if "showcase" in receipt:
        state = receipt["showcase"]
        rate = interval(state["fps"], 1, 120, "回执 fps", whole=True)
        return interval(state["frame"], 0, 12000, "回执帧", whole=True) / rate
    return interval(receipt.get("time"), 0, 86400, "回执 time")


def checked_image(receipt_file):
    """读取回执并验证对应 PNG 的原尺寸。"""
    receipt = read_json(receipt_file)
    path = Path(receipt["path"])
    if not path.is_absolute():
        path = receipt_file.parent / path
    with path.open("rb") as stream:
        size = png_size(stream.read(24))
    if size != (receipt["width"], receipt["height"]):
        raise ToolError(f"PNG 和回执尺寸冲突。{receipt_file}")
    return receipt, path.resolve(), size


def compare(args):
    """按时间、尺寸与显式 ROI 比较两边。没有项目给定阈值时只报告差异。"""
    path = Path(args.pairs).resolve()
    pairs = read_json(path)
    if not isinstance(pairs, list) or not pairs:
        raise ToolError("对照文件需为非空的配对数组。")
    evidence = []
    for pair in pairs:
        if not isinstance(pair, dict) or not {"label", "reference", "candidate"} <= pair.keys():
            raise ToolError("每对截图需包含 label、reference、candidate。")
        if set(pair) - {"label", "reference", "candidate", "rect", "maxMae", "toleranceSeconds"}:
            raise ToolError("对照文件包含未知字段。")
        check_text(pair["label"], "配对名", 120)
        if not isinstance(pair["reference"], str) or not isinstance(pair["candidate"], str):
            raise ToolError("reference 和 candidate 需指向 JSON 回执。")
        ref, ref_png, size = checked_image(path.parent / pair["reference"])
        candidate, new_png, new_size = checked_image(path.parent / pair["candidate"])
        tolerance = interval(pair.get("toleranceSeconds", .001), 0, 1, "时钟容差")
        if size != new_size or abs(clock(ref) - clock(candidate)) > tolerance:
            raise ToolError(f"请对齐时钟和输出尺寸。{pair['label']}")
        inputs = ["--full", "frame", "compare", ref_png, new_png]
        rect = pair.get("rect")
        if rect is not None:
            if not isinstance(rect, list) or len(rect) != 4:
                raise ToolError("ROI 需为 [x, y, width, height]。")
            x, y, width, height = [interval(v, 0, max(size), "ROI", whole=True) for v in rect]
            if width == 0 or height == 0 or x + width > size[0] or y + height > size[1]:
                raise ToolError("ROI 超出图片范围。")
            inputs.extend(("--rect", *rect))
        value = call_file(args.cli, inputs)["data"]
        metrics = value["metrics"]
        limit = pair.get("maxMae")
        passed = None if limit is None else metrics["mae"] <= interval(limit, 0, 255, "RGB MAE 阈值")
        evidence.append({"label": pair["label"], "seconds": clock(ref), "size": list(size), "rect": rect,
            "metrics": metrics, "withinBudget": passed, "referenceContext": ref.get("context"), "candidateContext": candidate.get("context"),
            "referenceCameras": ref.get("cameras"), "candidateCameras": candidate.get("cameras")})
    return {"success": all(row["withinBudget"] is not False for row in evidence), "pairs": evidence}


def arguments():
    """把无 Unity 的设计动作和明确需要连接的动作分开。"""
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="action", required=True)
    new = commands.add_parser("init", help="复制可编辑的演出方案")
    new.add_argument("--out", required=True)
    new.add_argument("--id")
    new.add_argument("--title")
    check = commands.add_parser("validate", help="检查方案的结构与引用")
    check.add_argument("recipe")
    check.add_argument("--project")
    setup = commands.add_parser("install", help="向当前工程安装展示和 Shader 模板")
    setup.add_argument("--project", required=True)
    create = commands.add_parser("build", help="通过 Unity 编辑器生成场景")
    create.add_argument("recipe")
    create.add_argument("--project", required=True)
    create.add_argument("--cli", required=True)
    create.add_argument("--parent", default=INSTALL_FOLDER.as_posix())
    create.add_argument("--mode", choices=("live", "batch"), default="live")
    verify = commands.add_parser("accept", help="验收当前专用 Play 会话并输出帧回执")
    verify.add_argument("recipe")
    verify.add_argument("--project", required=True)
    verify.add_argument("--mcp", required=True)
    verify.add_argument("--runtime-endpoint")
    verify.add_argument("--out", required=True)
    review = commands.add_parser("compare", help="对照配对清单中的 PNG 和帧证据")
    review.add_argument("pairs")
    review.add_argument("--cli", required=True)
    review.add_argument("--out")
    return parser.parse_args()


def main():
    """返回简洁的 JSON 状态，供人工或下一阶段自动化读取。"""
    args = arguments()
    try:
        project = project_root(args.project) if getattr(args, "project", None) else None
        if args.action == "init":
            recipe = read_json(TEMPLATES / "recipe.json")
            if args.id is not None:
                recipe["id"] = args.id
            if args.title is not None:
                recipe["title"] = args.title
            validate(recipe)
            output = Path(args.out).resolve()
            write_json(output, recipe)
            result = {"success": True, "recipe": str(output)}
        elif args.action == "install":
            result = install(project)
        elif args.action == "compare":
            result = compare(args)
            if args.out:
                write_json(Path(args.out).resolve(), result)
        else:
            recipe = validate(read_json(args.recipe), project)
            if args.action == "validate":
                result = {"success": True, "id": recipe["id"], "shots": len(recipe["shots"]), "durationSeconds": recipe["durationFrames"] / recipe["fps"]}
            elif args.action == "build":
                result = build(args, recipe, project)
            else:
                result = accept(args, recipe, project)
    except (ToolError, ValueError, OSError, KeyError, subprocess.TimeoutExpired) as error:
        print(json.dumps({"success": False, "message": str(error)}, ensure_ascii=False))
        return 1
    print(json.dumps(result, ensure_ascii=False, indent=2, allow_nan=False))
    return 0 if result.get("success") else 1


if __name__ == "__main__":
    sys.exit(main())
