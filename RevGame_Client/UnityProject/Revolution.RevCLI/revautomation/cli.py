"""Human/agent CLI: structured JSON output and stable nonzero failure codes."""
from __future__ import annotations

import argparse
import json
import math
import os
from pathlib import Path
import sys
import time

from .client import RevClient, RevError, atomic_json, read_json
from .errors import RevCompilationError
from .media import capture_source, png_bytes, write_gif
from .report import export_evidence, export_report
from .storage import check_revmcp_output_path
from .summary import compact_json, summarize
from . import daemon
from . import pipeline as pipelines

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_PROJECT = ROOT.parent / "RevolutionFrameWork_Unity"
UI_KINDS = ("Canvas", "EventSystem", "Panel", "Image", "RawImage", "Text", "Button", "Toggle", "Slider", "Scrollbar", "Dropdown", "InputField", "ScrollView")


_PARSER = None


def parser():
    """argparse 解析器：构建要遍历整份 commands.json（约 65ms），而它解析时不保存状态，所以进程内只建一次。

    一次性的命令行进程只调用一次，没有任何区别；常驻服务每条命令都会解析（先判定能否转发、再真正执行），
    不缓存就会白白多花两次构建。
    """
    global _PARSER
    if _PARSER is None:
        _PARSER = _build_parser()
    return _PARSER


# 每条命令都指向场景实际挂接的运行时 DTO，缺模块时由目标明确拒绝。
_STAGE_OPERATIONS = {
    "portrait": {"state": (), "yaw": (("degrees", float),), "resize": (("width", int), ("height", int))},
    "light": {"state": (), "blend": (("mix", float),), "restore": ()},
    "history": {"state": (), "reset": ()},
}


def showtime_request(args):
    """把原有播放命令与可选舞台动作映射到同一游戏会话，不在 CLI 保存舞台状态。"""
    if args.operation in _STAGE_OPERATIONS:
        fields = _STAGE_OPERATIONS[args.operation][args.stage_action]
        payload = {key: getattr(args, key) for key, _ in fields}
        if "mix" in payload and not 0 <= payload["mix"] <= 1:
            raise RevError("布光比例需要在 0 到 1 之间")
        if "degrees" in payload and not math.isfinite(payload["degrees"]):
            raise RevError("卡片旋转角度必须是有限数")
        if "width" in payload and not all(1 <= n <= 4096 for n in payload.values()):
            raise RevError("纹理尺寸需要在 1 到 4096 像素之间，实际最大值还受设备限制")
        return f"showtime.{args.operation}.{args.stage_action}", payload
    if args.operation == "state":
        return "showtime.state", {}
    payload = {"operation": args.operation}
    if args.operation in ("seek", "advance"):
        if not math.isfinite(args.seconds) or args.seconds < 0:
            raise RevError("演出秒数需要是有限的非负数")
        payload["seconds"] = args.seconds
    if args.operation == "seek":
        payload["phase"] = args.phase
    return "showtime.control", payload


def _build_parser():
    """为注册动作生成命令组，为常用参数补直接可输入的选项。"""
    p = argparse.ArgumentParser(description="Revolution 编辑器与 GM 自动化（Python 3.10+，无需 pip）")
    p.add_argument("--project", type=Path, default=DEFAULT_PROJECT)
    p.add_argument("--mode", choices=("auto", "live", "batch"), default="auto")
    p.add_argument("--unity", help="Unity.exe 路径，也可用 UNITY_EDITOR")
    p.add_argument("--timeout", type=float, default=120)
    p.add_argument("--no-graphics", action="store_true", help="batch 禁用图形；不适合渲染性能测量")
    p.add_argument("--output", type=Path, help="同时保存完整 JSON 响应")
    p.add_argument("--full", action="store_true", help="在终端输出完整响应与进度")
    p.add_argument("--confirm", action="store_true", help="显式允许已标记高危 GM、移除旧表或覆盖已生成骨架")
    p.add_argument("--no-daemon", action="store_true", help="不转发给常驻服务，强制在本进程执行")
    sub = p.add_subparsers(dest="family", required=True)
    contract = sub.add_parser("contract", help="校验命令清单；联网时从真实 Unity 注册表导出共享契约")
    contract.add_argument("--live", action="store_true", help="核对实际项目、桥接协议及当前脚本域动作")
    sub.add_parser("doctor", help="只读体检：Python、工程、桥接代码、Unity 位置、编辑器、常驻服务、IL2CPP 工具链")
    connecting = sub.add_parser("connect", help="开机后的一键连接：体检、打开 Unity、等编译、起常驻服务、核对能力；可重复执行")
    connecting.add_argument("--no-launch", action="store_true", help="Unity 没开时不自动打开")
    connecting.add_argument("--no-service", action="store_true", help="不启动常驻服务")
    connecting.add_argument("--idle-timeout", type=float, default=1800, help="常驻服务空闲多少秒后退出，0 表示不退出")
    shipping = sub.add_parser("ship", help="一键打整包：切平台 → 导表 → 打 AB → 构建 Player，失败即停")
    shipping.add_argument("--target", help="如 StandaloneWindows64 / Android；不给则用当前平台")
    shipping.add_argument("--excel", choices=("none", "full", "data"), default="none", help="导表方式；full 会生成代码并等待编译")
    shipping.add_argument("--no-ab", action="store_true", help="跳过 AB 打包")
    shipping.add_argument("--revasset-version", default="local", help="选用 RevAsset 时的首包显示版本")
    shipping.add_argument("--revasset-revision", type=int, default=1, help="选用 RevAsset 时的首包发布序号")
    shipping.add_argument("--player", type=Path, help="Player 输出的完整路径，必须在新建空目录下；不给则不构建 Player")
    shipping.add_argument("--backend", choices=("current", "mono", "il2cpp"), default="current")
    shipping.add_argument("--development", action="store_true")
    shipping.add_argument("--automation", action="store_true", help="带 REV_AUTOMATION 宏，供运行时 GM 与自动化测试")
    shipping.add_argument("--frame-timing", action="store_true")
    shipping.add_argument("--force", action="store_true", help="导表时忽略未改动判断")
    shipping.add_argument("--skip-invalid", action="store_true", help="导表时跳过有错的表")
    shipping.add_argument("--verified", action="store_true", help="校验本次完整编译及指定平台的 AB 发布回执")
    shipping.add_argument("--verify-plan", type=Path, help="构建 Player 前运行指定的 RevMCP 真实业务验收计划")
    service = sub.add_parser("daemon", help="常驻服务：启动一次，之后的调用不再付 Python 启动代价")
    service_ops = service.add_subparsers(dest="operation", required=True)
    for operation in ("start", "stop", "status", "serve"):
        command = service_ops.add_parser(operation)
        if operation in ("start", "serve"):
            command.add_argument("--idle-timeout", type=float, default=1800, help="空闲多少秒后自动退出，0 表示不自动退出")
            command.add_argument("--port", type=int, default=0, help="0 表示随机端口")
    commands = sub.add_parser("commands", help="查询离线命令清单，或当前工程实际安装的能力")
    commands.add_argument("--live", action="store_true", help="从 Unity 获取当前实际注册的能力")
    commands.add_argument("--action", help="只显示指定动作的参数契约")
    commands.add_argument("--query", help="按关键词筛选动作 ID 与说明；不要读 commands.json 全文")
    job = sub.add_parser("job", help="查询后台工单、等待结果或请求取消")
    job.add_argument("id")
    job_mode = job.add_mutually_exclusive_group()
    job_mode.add_argument("--cancel", action="store_true", help="请求取消原工单")
    job_mode.add_argument("--wait", action="store_true", help="等待原工单；超时保留它继续运行")
    pipeline = sub.add_parser("pipeline", help="顺序执行多个编辑器/GM/场景动作；失败停止，最后执行 finally")
    pipeline.add_argument("file", type=Path)
    pipeline.add_argument("--validate", action="store_true", help="只校验流程，不执行 Unity 操作")
    call = sub.add_parser("call", help="调用动作 ID（也支持扩展包注册的动作）")
    call.add_argument("action")
    call.add_argument("--json", type=Path, help="动作参数 JSON 文件")
    call.add_argument("--set", action="append", default=[], metavar="KEY=JSON")
    call.add_argument("--detach", action="store_true", help="提交到在线 Editor 后立即返回工单 ID")
    external = sub.add_parser("external", help="发现与执行显式配置的外部工具，复用 RevMCP 清单")
    external.add_argument("--manifest", type=Path, required=True, help="经信任的外部工具 JSON 清单")
    external_ops = external.add_subparsers(dest="operation", required=True)
    external_ops.add_parser("discover", help="列出已配置外部能力")
    external_call = external_ops.add_parser("call", help="向固定能力传递 JSON 输入")
    external_call.add_argument("action")
    external_call.add_argument("--json", help="参数 JSON 文件，- 表示标准输入")
    report = sub.add_parser("report", help="从 scenario 结果生成 JSON/CSV/HTML")
    report.add_argument("result", type=Path)
    report.add_argument("--directory", type=Path, required=True)
    gif = sub.add_parser("gif", help="把多张截图合成 GIF（离线，不需要 Unity）")
    gif.add_argument("frames", nargs="+", type=Path)
    gif.add_argument("--out", type=Path, required=True)
    gif.add_argument("--delay", type=int, default=120, help="每帧停留毫秒")
    gif.add_argument("--max-width", type=int, default=640)
    frame_ops = sub.add_parser("frame", help="离线验收原分辨率 PNG").add_subparsers(dest="operation", required=True)
    for operation in ("inspect", "compare"):
        command = frame_ops.add_parser(operation)
        command.add_argument("reference", type=Path, help="原始 PNG 或保存的截图 JSON 回执")
        command.add_argument("--rect", nargs=4, type=int, metavar=("X", "Y", "W", "H"))
        if operation == "compare":
            command.add_argument("candidate", type=Path, help="待对照的 PNG 或截图 JSON 回执")
            command.add_argument("--threshold", type=int, default=0, help="像素任一通道差超过阈值则计为变化")
            command.add_argument("--diff", type=Path, help="显式保存差异热图 PNG")
    capture = sub.add_parser("capture", help="连续抓 N 帧并合成 GIF（需要 Unity 在 Play 中）")
    capture.add_argument("--out", type=Path, required=True, help="输出的 .gif 路径")
    capture.add_argument("--frames", type=int, default=12)
    capture.add_argument("--interval", type=int, default=120, help="两帧间隔毫秒（同时作为 GIF 帧间隔）")
    capture.add_argument("--action", default="runtime.screenshot")
    capture.add_argument("--json", type=Path, help="动作参数 JSON")
    capture.add_argument("--max-width", type=int, default=640)
    capture.add_argument("--report", action="store_true", help="同时生成带图/动图的 HTML 报告")
    evidence = sub.add_parser("evidence", help="把结果目录里的截图/动图整理成 HTML 报告")
    evidence.add_argument("--directory", type=Path, required=True)
    evidence.add_argument("--title", default="Revolution 自动化测试报告")
    evidence.add_argument("--subtitle", default="证据与截图")
    evidence.add_argument("--summary", type=Path, help="指标 JSON（可选）")
    evidence.add_argument("--note", action="append", default=[])
    player = sub.add_parser("player", help="独立Windows Player启动/状态/退出")
    player_ops = player.add_subparsers(dest="operation", required=True)
    for operation in ("launch", "status", "stop"):
        command = player_ops.add_parser(operation)
        command.add_argument("--directory", required=True)
        if operation == "launch":
            command.add_argument("--executable", required=True)
            command.add_argument("--port", type=int, default=18766)
            command.add_argument("--arguments", default="[]", help="Player参数JSON字符串数组")
    game = sub.add_parser("game", help="直连游戏运行时（编辑器 Play 或独立 Player）：调 GM、调游戏能力、看状态")
    game_ops = game.add_subparsers(dest="operation", required=True)
    for operation, text in (("status", "运行时服务身份与连通性"), ("actions", "本局注册的游戏能力"), ("gms", "本局注册的 GM 及参数"),
                            ("gm", "执行一条 GM"), ("call", "调用一个游戏能力")):
        command = game_ops.add_parser(operation, help=text)
        command.add_argument("--session", help="独立 Player 的会话目录；不给则用编辑器 Play 的凭据")
        if operation in ("actions", "gms"):
            command.add_argument("--query", help="按名称或说明筛选")
        if operation == "gm":
            command.add_argument("name", help="GM 完整名称，例如 背包/添加道具")
            command.add_argument("values", nargs="*", help="按顺序的参数")
        if operation == "call":
            command.add_argument("name", help="游戏能力 id，例如 ui.click")
            command.add_argument("--json", type=Path, help="参数 JSON 文件")
            command.add_argument("--set", action="append", default=[], metavar="KEY=JSON")
    showtime = sub.add_parser("showtime", help="控制已登记的 ShowTime 演出并读取状态")
    showtime_ops = showtime.add_subparsers(dest="operation", required=True)
    for module, operations in _STAGE_OPERATIONS.items():
        actions = showtime_ops.add_parser(module).add_subparsers(dest="stage_action", required=True)
        for action, fields in operations.items():
            command = actions.add_parser(action)
            command.add_argument("--session", help="独立 Player 的会话目录")
            for key, kind in fields:
                command.add_argument(key, type=kind)
    for operation in ("state", "pause", "resume", "seek", "advance", "refresh", "exit", "stop"):
        command = showtime_ops.add_parser(operation)
        command.add_argument("--session", help="独立 Player 的会话目录")
        if operation == "seek":
            command.add_argument("phase", choices=("Entrance", "Idle", "Exit"))
        if operation in ("seek", "advance"):
            command.add_argument("seconds", type=float, help="阶段或推进的秒数")
    families = {}
    for spec in read_json(ROOT / "commands.json")["actions"]:
        family, operation = spec["id"].split(".", 1)
        families.setdefault(family, []).append(operation)
    for family, operations in families.items():
        group = sub.add_parser(family)
        ops = group.add_subparsers(dest="operation", required=True)
        if family == "editor":
            ops.add_parser("verify-compilation", help="在线刷新、完整重编并核对同会话诊断")
            queries = ops.add_parser("read", help="同帧读取多个无参数只读动作")
            queries.add_argument("queries", nargs="+", metavar="ACTION")

        for operation in operations:
            action = ops.add_parser(operation)
            action.add_argument("--json", type=Path, help="完整动作参数，见 commands.json")
            action.add_argument("--set", action="append", default=[], metavar="KEY=JSON")
            if family != "scenario":
                action.add_argument("--detach", action="store_true", help="提交后立即返回工单 ID")
            if family == "batch" and operation == "call":
                action.add_argument("--validate-only", action="store_true", help="只做同帧批处理预检")
            if family == "gal":
                if operation in ("story.create", "story.quickstart"):
                    action.add_argument("--title", help="游戏内显示的剧情名称")
                if operation in ("story.import", "story.generate", "story.test", "node.add", "node.update", "node.patch", "ui.layout-set"):
                    action.add_argument("--document", type=Path, help="本机剧情或节点 JSON 文件")
                if operation in ("story.import", "story.generate", "story.quickstart", "node.add", "node.update", "node.remove", "node.patch", "ui.layout-set"):
                    action.add_argument("--check-only", action="store_true", help="校验预期结果，不写 SO")
                if operation in ("node.add", "node.update", "node.remove", "node.patch", "ui.layout-set"):
                    action.add_argument("--expected-hash", help="node.find 回传的内容摘要，用于拒绝基于旧版本提交")
                if operation == "node.remove":
                    action.add_argument("--redirect", help="删除时改接现有入边的节点 ID")
                if operation == "story.export":
                    action.add_argument("--out", type=Path, help="在本机保存可再次导入的文档")
                if operation == "story.simulate":
                    action.add_argument("--entry", help="可选：从指定节点开始试读")
                    action.add_argument("--step", action="append", dest="gal_steps", help="如 advance、choose:lamp 或 rollback；可重复")
                if operation == "ui.create":
                    action.add_argument("--font", help="Assets 下的项目字体；留空使用 Unity 默认字体")
                    action.add_argument("--theme", help="Assets 下已有的共用面板主题 SO")
                if operation in ("story.create", "story.import", "story.generate", "story.quickstart", "ui.create"):
                    action.add_argument("--bundle", help="给 SO 或 Prefab 设置目标 AB 名")
                if operation in ("story.import", "story.generate", "ui.create"):
                    action.add_argument("--overwrite", action="store_true", help="允许覆盖指定的 Gal 资产")
            if (family == "ui" and operation in ("layout", "raycast", "drag", "scroll")) or (family, operation) == ("render", "inspect"):
                action.add_argument("--object-path", help="精确层级路径，或用 --id 指定对象")
                action.add_argument("--scene", help="重名场景对象的场景路径")
            if family == "ui" and operation == "raycast":
                action.add_argument("--screen-x", type=float)
                action.add_argument("--screen-y", type=float)
            if family == "ui" and operation in ("drag", "scroll"):
                action.add_argument("--screen-point", nargs=2, type=float, metavar=("X", "Y"))
            if (family, operation) == ("ui", "drag"):
                action.add_argument("--end-point", nargs=2, type=float, metavar=("X", "Y"))
                action.add_argument("--frames", type=int, help="插值到拖动终点使用的 Unity 帧数")
            if (family, operation) == ("ui", "scroll"):
                action.add_argument("--delta", nargs=2, type=float, metavar=("X", "Y"))
            if (family, operation) == ("render", "inspect"):
                action.add_argument("--camera", help="相机 ID 或完整层级路径")
                action.add_argument("--include-inactive", action="store_true", default=None)
            if (family, operation) == ("runtime", "screenshot"):
                action.add_argument("--after-frames", type=int)
                action.add_argument("--timeout-seconds", type=float)
            # 帧事件可选的颜色目标预览和其它真实 PNG 使用同一保存入口。
            if (family, operation) in (("runtime", "screenshot"), ("scene", "capture"), ("ta", "render"), ("ta", "frame-analyze")):
                action.add_argument("--save", type=Path, help="保存收到的原始 PNG 到本地")
            if (family, operation) == ("scene", "capture"):
                action.add_argument("--view", choices=("iso", "top", "front", "side", "camera", "sceneview"))
                action.add_argument("--object-path")
                action.add_argument("--scene")
                action.add_argument("--width", type=int)
                action.add_argument("--height", type=int)
            if (family, operation) in (("gameobject", "find"), ("scene", "hierarchy")):
                action.add_argument("--scene")
                action.add_argument("--tag", help="已注册 Tag 名称")
                action.add_argument("--layer", help="已注册 Layer 名称")
            if family == "gm" and operation == "exec":
                action.add_argument("command", help='完整 GM 文本，例如 "背包/添加道具 1001 2"')
            if family == "scenario":
                action.add_argument("file", type=Path)
                action.add_argument("--repeat", type=int)
                action.add_argument("--warmup", type=int)
                action.add_argument("--report-dir", type=Path, help="明确要求报告时，写入指定的文档目录")
            if family == "editor" and operation == "play":
                action.add_argument("--scene")
            if family == "editor" and operation == "console":
                action.add_argument("--severity", choices=("error", "warning", "log"), help="只读取指定级别的 Unity Console 消息")
            if family == "editor" and operation == "menu":
                action.add_argument("path", help="菜单全路径，不带快捷键")
            if not (family == "editor" and operation == "menu"):
                action.add_argument("--path")
            for flag in ("id", "query", "type", "name", "destination", "parent", "property", "text", "value", "kind"):
                action.add_argument("--" + flag)
            for flag in ("offset", "limit", "index"):
                action.add_argument("--" + flag, type=int)
            if family in ("ab", "hot", "build", "platform") or (family, operation) == ("revasset", "build"):
                action.add_argument("--target", help="如 StandaloneWindows64 / Android / WebGL")
            if (family, operation) == ("revasset", "build"):
                action.add_argument("--version", help="显示给玩家和发行人员的内容版本")
                action.add_argument("--revision", type=int, help="每次内容发布递增的序号")
                action.add_argument("--builtin", action=argparse.BooleanOptionalAction, default=None, help="是否准备 Player 首包")
                action.add_argument("--signing-key-path", help="项目资产外的本地 RSA XML 私钥")
            if (family, operation) == ("revasset", "rule"):
                action.add_argument("--packing", choices=("NativeOrFolder", "Together", "ByFolder", "ByAsset", "Exclude"))
                action.add_argument("--bundle")
                action.add_argument("--tag", dest="revasset_tags", action="append")
            if family == "build" and operation == "player":
                action.add_argument("--backend", choices=("current", "mono", "il2cpp"))
                action.add_argument("--development", action="store_true", default=None)
                action.add_argument("--automation", action="store_true", default=None)
                action.add_argument("--frame-timing", action="store_true", default=None)
            if family == "test":
                action.add_argument("--test-mode", choices=("EditMode", "PlayMode"))
            if family == "script":
                action.add_argument("--script", help="Assets 下的 .cs 路径")
                action.add_argument("--class-name")
                action.add_argument("--namespace", dest="name_space")
                action.add_argument("--base-class")
            if family == "excel":
                action.add_argument("--source", action="append")
                action.add_argument("--data-only", action="store_true")
                action.add_argument("--force", action="store_true")
            if family == "ui":
                action.add_argument("--prefab")
                action.add_argument("--class-name")
                action.add_argument("--namespace", dest="name_space")
                action.add_argument("--output-folder")
    return p


def payload_of(args):
    """统一合并 JSON、--set 和命令组选项，让它们走同一动作契约。"""
    data = read_json(args.json) if getattr(args, "json", None) else {}
    if not isinstance(data, dict):
        raise RevError("动作参数必须是 JSON 对象。")
    for value in getattr(args, "set", []):
        key, sep, raw = value.partition("=")
        if not sep or not key:
            raise RevError("--set 格式为 KEY=JSON，例如 --set enabled=true")
        try:
            data[key] = json.loads(raw)
        except ValueError as exc:
            raise RevError(f"--set 的值必须是合法 JSON；字符串需要双引号：{key}") from exc
    for attr, key in (("backend", "backend"), ("development", "development"), ("automation", "automation"), ("frame_timing", "frameTiming"), ("command", "command"), ("scene", "scene"), ("path", "path"), ("target", "target"),
                      ("source", "sources"), ("prefab", "prefab"), ("class_name", "className"),
                      ("name_space", "nameSpace"), ("output_folder", "outputFolder"), ("test_mode", "mode"), ("script", "script"), ("base_class", "baseClass"), ("object_path", "objectPath"),
                      ("screen_point", "screenPoint"), ("end_point", "endPoint"), ("delta", "delta"), ("frames", "frames"),
                      ("after_frames", "afterFrames"), ("timeout_seconds", "timeoutSeconds"),
                      ("camera", "camera"), ("include_inactive", "includeInactive"),
                      ("view", "view"), ("width", "width"), ("height", "height"),
                      *((key, key) for key in ("id", "query", "type", "name", "destination", "parent", "property", "text", "value", "kind", "offset", "limit", "index", "severity", "tag", "layer"))):
        value = getattr(args, attr, None)
        if value is not None:
            data[key] = value
    for attr, key in (("version", "version"), ("revision", "revision"), ("builtin", "builtin"),
                      ("signing_key_path", "signingKeyPath"), ("packing", "packing"), ("bundle", "bundle"),
                      ("revasset_tags", "tags")):
        value = getattr(args, attr, None)
        if getattr(args, "family", None) == "revasset" and value is not None:
            data[key] = value
    for key, attr in (("dataOnly", "data_only"), ("force", "force"), ("validateOnly", "validate_only")):
        if getattr(args, attr, False):
            data[key] = True
    x, y = getattr(args, "screen_x", None), getattr(args, "screen_y", None)
    if x is not None or y is not None:
        if x is None or y is None or not math.isfinite(x) or not math.isfinite(y):
            raise RevError("--screen-x 与 --screen-y 需要成对提供有限坐标。")
        data["screenPoint"] = [x, y]
    if args.family == "scenario":
        data = read_json(args.file)
        if not isinstance(data, dict):
            raise RevError("场景脚本必须是 JSON 对象。")
        if args.repeat is not None:
            data["repeat"] = args.repeat
        if args.warmup is not None:
            data["warmup"] = args.warmup
        validate_scenario(data)
    if args.family == "gal":
        for attr, key in (("title", "title"), ("bundle", "bundle"), ("font", "font"),
                          ("theme", "theme"), ("entry", "entry"), ("gal_steps", "operations"),
                          ("redirect", "redirect"), ("expected_hash", "expectedHash")):
            value = getattr(args, attr, None)
            if value is not None:
                data[key] = value
        if getattr(args, "document", None):
            data["document"] = args.document.read_text(encoding="utf-8-sig")
        if getattr(args, "check_only", False):
            data["checkOnly"] = True
        if getattr(args, "overwrite", False):
            data["overwrite"] = True
    return data


def validate_scenario(data):
    if not isinstance(data, dict):
        raise RevError("场景脚本必须是 JSON 对象。")
    if "name" in data and not isinstance(data["name"], str):
        raise RevError("name 必须是字符串。")
    allowed = {"name", "repeat", "warmup", "setup", "steps", "cleanup", "teardown", "stopOnFailure", "failOnUnityError", "thresholds"}
    if set(data) - allowed:
        raise RevError(f"未知场景字段：{sorted(set(data) - allowed)}")
    for key, minimum in (("repeat", 1), ("warmup", 0)):
        value = data.get(key, minimum)
        if type(value) is not int or value < minimum or value > 1000000:
            raise RevError(f"{key} 必须是 {minimum}..1000000 的整数。")
    if not data.get("steps"):
        raise RevError("场景至少需要一个 steps 步骤。")
    for key in ("stopOnFailure", "failOnUnityError"):
        if key in data and type(data[key]) is not bool:
            raise RevError(f"{key} 必须是布尔值。")
    thresholds = data.get("thresholds", {})
    if not isinstance(thresholds, dict) or set(thresholds) - {"maxFrameP95Ms", "maxFrameMs", "maxMonoUsedBytes"}:
        raise RevError("thresholds 包含未知字段或不是对象。")
    for key, value in thresholds.items():
        if type(value) not in (int, float) or not math.isfinite(value) or value < 0:
            raise RevError(f"{key} 必须是有限非负数。")
        if key == "maxMonoUsedBytes" and (type(value) is not int or value > 9223372036854775807):
            raise RevError("maxMonoUsedBytes 必须是 int64 范围内的非负整数。")
    step_fields = {"kind", "command", "expected", "frames", "seconds", "timeoutSeconds", "intervalSeconds"}
    for phase in ("setup", "steps", "cleanup", "teardown"):
        if not isinstance(data.get(phase, []), list):
            raise RevError(f"{phase} 必须是数组。")
        for step in data.get(phase, []):
            if not isinstance(step, dict) or set(step) - step_fields:
                raise RevError(f"{phase} 存在非法/未知步骤字段。")
            kind = step.get("kind")
            if kind not in ("gm", "wait", "until", "assert"):
                raise RevError(f"未知步骤类型：{kind}")
            if kind != "wait" and not isinstance(step.get("command"), str):
                raise RevError("GM/条件/断言步骤需要 command。")
            if kind in ("assert", "until") and not isinstance(step.get("expected"), str):
                raise RevError("断言与条件步骤需要 expected 字符串（与 GM Message 精确比较）。")
            for key in ("seconds", "timeoutSeconds", "intervalSeconds", "frames"):
                value = step.get(key, 0)
                if type(value) not in (int, float) or not 0 <= value <= 86400:
                    raise RevError(f"{key} 必须是 0..86400 的有限数。")
                if key == "frames" and type(value) is not int:
                    raise RevError("frames 必须是整数。")
            if kind == "until" and step.get("timeoutSeconds", 0) <= 0:
                raise RevError("until 必须配置大于 0 的 timeoutSeconds，防止永久等待。")


def validate_action(action, payload, allow_refs=False):
    if not isinstance(action, str) or not action or not isinstance(payload, dict):
        raise RevError("动作需要非空 action 和 payload 对象。")
    manifest = read_json(ROOT / "commands.json")
    spec = next((item for item in manifest["actions"] if item["id"] == action), None)
    if spec is not None and spec.get("keys") is not None:
        unknown = set(payload) - set(spec["keys"])
        if unknown:
            raise RevError(f"{action} 未知参数：{sorted(unknown)}")
    if action == "scenario.run":
        validate_scenario(payload)
    if action in ("ab.build-incremental", "ab.publish-incremental"):
        target = payload.get("target")
        is_reference = allow_refs and isinstance(target, dict) and "$ref" in target
        if not is_reference and (not isinstance(target, str) or not target.strip()):
            raise RevError(f"{action} 需要显式 target，例如 StandaloneWindows64 或 Android。")
    types = manifest.get("parameterTypes", {})
    for key, value in payload.items():
        if allow_refs and isinstance(value, dict) and "$ref" in value:
            list(pipelines.references(value))
            continue
        kind = types.get(key)
        valid = (kind != "string" or isinstance(value, str)) and (kind != "bool" or type(value) is bool)
        valid = valid and (kind not in ("array", "string[]") or isinstance(value, list))
        valid = valid and (kind != "string[]" or all(isinstance(item, str) for item in value))
        valid = valid and (kind != "int" or type(value) is int)
        if not valid:
            raise RevError(f"{key} 类型应为 {kind}。")
        if key in ("changes", "scenes") and isinstance(value, list):
            allowed = {"property", "value"} if key == "changes" else {"path", "enabled"}
            for item in value:
                if not isinstance(item, dict) or set(item) - allowed:
                    raise RevError(f"{key} 元素只能包含 {sorted(allowed)}。")
                for field, child in item.items():
                    if allow_refs and isinstance(child, dict) and "$ref" in child:
                        list(pipelines.references(child))
                    elif (field == "enabled" and type(child) is not bool) or (field != "enabled" and not isinstance(child, str)):
                        raise RevError(f"{key}.{field} 类型无效。")
                required = {"property", "value"} if key == "changes" else {"path"}
                if required - set(item):
                    raise RevError(f"{key} 元素缺少 {sorted(required - set(item))}。")
    def unresolved(value):
        if allow_refs and isinstance(value, dict) and "$ref" in value:
            list(pipelines.references(value))
            return True
        return False
    if action == "transform.set":
        if not any(key in payload for key in ("position", "eulerAngles", "localScale")):
            raise RevError("transform.set 需要 position、eulerAngles 或 localScale 至少一项。")
        space = payload.get("space", "local")
        if not unresolved(space) and space not in ("local", "world"):
            raise RevError("space 必须为 local 或 world。")
        for key in ("position", "eulerAngles", "localScale"):
            if key not in payload or unresolved(payload[key]):
                continue
            vector = payload[key]
            if not isinstance(vector, list) or len(vector) != 3:
                raise RevError(f"{key} 必须是三个有限数字组成的数组。")
            for coordinate in vector:
                if unresolved(coordinate):
                    continue
                if type(coordinate) not in (int, float) or abs(coordinate) > 3.4028234663852886e38 or not math.isfinite(coordinate):
                    raise RevError(f"{key} 必须为 Single 范围内的有限数字。")
    if action in ("ui.drag", "ui.scroll"):
        required = "endPoint" if action == "ui.drag" else "delta"
        for field in ("screenPoint", required):
            if field == "screenPoint" and field not in payload:
                continue
            pair = payload.get(field)
            if unresolved(pair):
                continue
            if not isinstance(pair, list) or len(pair) != 2 or any(
                    not unresolved(value) and (type(value) not in (int, float) or not -1e7 <= value <= 1e7)
                    for value in pair):
                raise RevError(f"{field} 需要两个有限数字，绝对值不超过 1e7。")
    if action == "runtime.screenshot" and "timeoutSeconds" in payload:
        seconds = payload["timeoutSeconds"]
        if not unresolved(seconds) and (type(seconds) not in (int, float) or not .1 <= seconds <= 60):
            raise RevError("timeoutSeconds 必须在 0.1 到 60 之间。")
    if action == "gameobject.primitive":
        primitive = payload.get("type")
        if not unresolved(primitive) and primitive not in ("Cube", "Sphere", "Capsule", "Cylinder", "Plane", "Quad"):
            raise RevError("type 必须为 Cube/Sphere/Capsule/Cylinder/Plane/Quad。")
        name = payload.get("name")
        if not unresolved(name) and (not isinstance(name, str) or not name.strip()):
            raise RevError("gameobject.primitive 需要非空 name。")
    if action == "rect.set":
        pair_keys = ("anchorMin", "anchorMax", "pivot", "anchoredPosition", "sizeDelta", "offsetMin", "offsetMax")
        if not any(key in payload for key in pair_keys):
            raise RevError("rect.set 需要 anchorMin/anchorMax/pivot/anchoredPosition/sizeDelta/offsetMin/offsetMax 至少一项。")
        if ("offsetMin" in payload or "offsetMax" in payload) and ("anchoredPosition" in payload or "sizeDelta" in payload):
            raise RevError("offsetMin/offsetMax 不能与 anchoredPosition/sizeDelta 同时使用。")
        for key in pair_keys:
            if key not in payload or unresolved(payload[key]):
                continue
            pair = payload[key]
            if not isinstance(pair, list) or len(pair) != 2:
                raise RevError(f"{key} 必须是两个有限数字组成的数组。")
            for coordinate in pair:
                if unresolved(coordinate):
                    continue
                if type(coordinate) not in (int, float) or abs(coordinate) > 1e7 or not math.isfinite(coordinate):
                    raise RevError(f"{key} 必须为绝对值不超过 1e7 的有限数字。")
    if action == "ui.create":
        kind = payload.get("kind")
        if unresolved(kind):
            pass
        elif kind not in UI_KINDS:
            raise RevError("kind 必须为 " + "/".join(UI_KINDS) + "。")
        name = payload.get("name")
        if not unresolved(name) and name is not None and (not isinstance(name, str) or not name.strip()):
            raise RevError("name 不能是空白字符串；不需要自定义名称时省略它。")
        if kind not in ("Canvas", "EventSystem") and not unresolved(kind) and not payload.get("parent"):
            raise RevError("该节点必须提供 parent（某个 Canvas 或其子节点的 id）。")
    if action == "scene.compose":
        nodes = payload.get("nodes")
        if not unresolved(nodes) and (not isinstance(nodes, list) or not nodes):
            raise RevError("scene.compose 需要非空 nodes 数组；节点字段见 commands --action scene.compose。")
    if action == "prefab.compose":
        nodes = payload.get("nodes")
        if not unresolved(nodes) and (not isinstance(nodes, list) or len(nodes) != 1):
            raise RevError("prefab.compose 需要只含一个根节点的 nodes 数组。")
        path = payload.get("path")
        if not unresolved(path) and (not isinstance(path, str) or not path.startswith("Assets/") or not path.lower().endswith(".prefab")):
            raise RevError("prefab.compose 的 path 需要 Assets 下的新 .prefab 路径。")
    if action == "scene.capture":
        view = payload.get("view", "iso")
        if not unresolved(view) and view not in ("iso", "top", "front", "side", "camera", "sceneview"):
            raise RevError("view 必须为 iso/top/front/side/camera/sceneview。")
        for key in ("width", "height"):
            value = payload.get(key, 16)
            if not unresolved(value) and not 16 <= value <= 4096:
                raise RevError(f"{key} 必须为 16..4096。")
    if action == "script.create":
        path = payload.get("path")
        if not unresolved(path) and (not isinstance(path, str) or not path.startswith("Assets/") or not path.endswith(".cs")):
            raise RevError("script.create 的 path 需要 Assets 下的 .cs 文件。")
    if action == "script.attach" and not any(key in payload for key in ("id", "objectPath")):
        raise RevError("script.attach 需要 id 或 objectPath。")
    if action == "script.attach" and not payload.get("script"):
        raise RevError("script.attach 需要 script（Assets 下的 .cs 路径）。")
    if action == "prefab.unpack":
        unpack = payload.get("unpackMode", "root")
        if not unresolved(unpack) and unpack not in ("root", "completely"):
            raise RevError("unpackMode 必须为 root 或 completely。")
    if action.startswith("material."):
        fields = ("path", "destination") if action == "material.clone" else ("path",)
        for field in fields:
            path = payload.get(field)
            if unresolved(path):
                continue
            write = action in ("material.create", "material.set") or field == "destination"
            roots = ("Assets/",) if write else ("Assets/", "Packages/")
            if not isinstance(path, str) or not path.startswith(roots) or "\\" in path or any(part in (".", "..") for part in path.split("/")) or not path.lower().endswith(".mat"):
                raise RevError(f"{field} 必须是规范的 {'Assets' if write else 'Assets/Packages'} 下 .mat 路径。")
        if action == "material.create" or "shader" in payload:
            shader = payload.get("shader")
            if not unresolved(shader) and (not isinstance(shader, str) or not shader.strip()):
                raise RevError("shader 必须是非空真实 Shader 名称。")
    if action == "shader.list":
        for field, default in (("offset", 0), ("limit", 200)):
            value = payload.get(field, default)
            if not unresolved(value) and (type(value) is not int or value < (0 if field == "offset" else 1) or (field == "limit" and value > 500)):
                raise RevError("Shader 查询 offset >= 0，limit 为 1..500。")
    if action == "material.set":
        properties = payload.get("properties", {})
        if not unresolved(properties):
            if not isinstance(properties, dict) or len(properties) > 512:
                raise RevError("properties 必须是最多 512 项的名称到 typed 值对象。")
            for name, value in properties.items():
                if not isinstance(name, str) or not name.strip() or len(name) > 128:
                    raise RevError("材质属性名必须是 1..128 字符的非空字符串。")
                if unresolved(value):
                    continue
                if isinstance(value, list):
                    if len(value) != 4:
                        raise RevError("Color/Vector 需要四个有限数字。")
                    coordinates = value
                elif type(value) in (int, float):
                    coordinates = [value]
                elif value is None:
                    continue
                elif isinstance(value, str):
                    if not value.startswith(("Assets/", "Packages/")) or "\\" in value or any(part in (".", "..") for part in value.split("/")):
                        raise RevError("纹理引用需要规范的 Assets/Packages 资产路径，清空使用 null。")
                    continue
                else:
                    raise RevError("材质属性值只能是数字、四维数组、纹理资产路径或 null。")
                for coordinate in coordinates:
                    if unresolved(coordinate):
                        continue
                    if type(coordinate) not in (int, float) or abs(coordinate) > 3.4028234663852886e38 or not math.isfinite(coordinate):
                        raise RevError("材质数值必须为 Single 范围内的有限数字。")
        for field in ("enableKeywords", "disableKeywords"):
            names = payload.get(field, [])
            if not unresolved(names) and (not isinstance(names, list) or len(names) > 256 or any(not isinstance(name, str) or not name.strip() or len(name) > 128 for name in names)):
                raise RevError(f"{field} 需要最多 256 个非空关键字，每个最多 128 字符。")
        enable, disable = payload.get("enableKeywords", []), payload.get("disableKeywords", [])
        if not unresolved(enable) and not unresolved(disable) and set(enable) & set(disable):
            raise RevError("同一个关键字不能同时启用和禁用。")
        queue = payload.get("renderQueue", -1)
        if not unresolved(queue) and (type(queue) is not int or not -1 <= queue <= 5000):
            raise RevError("renderQueue 必须是 -1..5000 整数。")
        if not properties and "shader" not in payload and "renderQueue" not in payload and not enable and not disable:
            raise RevError("material.set 需要至少一项修改。")
    for key, group in (("configJson", action.split(".")[0]), ("userConfigJson", "excelUser")):
        if key not in payload:
            continue
        if allow_refs and isinstance(payload[key], dict) and "$ref" in payload[key]:
            continue
        config = json.loads(payload[key])
        fields = manifest.get("configFields", {}).get(group)
        if fields is not None and (not isinstance(config, dict) or set(config) - set(fields)):
            raise RevError(f"{key} 不是配置对象或存在未知字段；字段清单见 commands.json。")
        schema = manifest.get("configParameterTypes", {}).get(group, {})
        for field, value in config.items():
            kind = schema.get(field)
            valid = (kind != "string" or isinstance(value, str)) and (kind != "bool" or type(value) is bool)
            if kind == "string[]":
                valid = isinstance(value, list) and all(isinstance(item, str) for item in value)
            if kind and kind.startswith("enum:"):
                valid = type(value) is int and str(value) in kind[5:].split(",")
            if not valid:
                raise RevError(f"{key}.{field} 的值应为 {kind}。")


def run_pipeline(client, path, confirm):
    return pipelines.run(client, path, confirm, invoke_action, validate_action, read_json(ROOT / "commands.json"))


def capture_frames(client, args):
    """领取一帧并释放它的临时截图，按顺序交给 GIF 编码器。"""
    payload = read_json(args.json) if args.json else {}
    total = max(1, args.frames)
    for index in range(total):
        response = invoke_action(client, args.action, payload, args.confirm)
        if not response.get("success", True):
            raise RevError("第 %d 帧抓取失败：%s" % (index + 1, response.get("message") or response.get("error") or "未知原因"))
        yield capture_source(response.get("data") or {})
        if index + 1 < total:
            time.sleep(max(0, args.interval) / 1000.0)


def print_progress(update):
    print(json.dumps(update, ensure_ascii=False), file=sys.stderr)


def editor_outcome(action, response):
    if action == "batch.call" and response.get("success") and (response.get("data") or {}).get("success") is False:
        return dict(response, success=False, error="BatchStepFailed", message="批处理有失败步骤，请查 data.results。")
    if action in ("gal.story.validate", "gal.story.contract", "gal.story.import", "gal.story.generate", "gal.story.quickstart") and response.get("success") and (response.get("data") or {}).get("valid") is False:
        return dict(response, success=False, error="GalValidationFailed", message="剧情校验失败，请查 data.issues。")
    return response


def invoke_action(client, action, payload, confirm, report_dir=None, progress=print_progress, *, detach=False):
    """执行一个动作。把显式报告目录交给调用端，以便在清理逐轮数据前完成导出。"""
    if detach:
        if action in ("editor.launch", "editor.wait", "scenario.validate"):
            raise RevError(action + " 是 CLI 本地动作，不能提交后台工单。")
        if report_dir is not None:
            raise RevError("生成 scenario 报告需要等待本次执行，请去掉 --detach。")
        return client.call(action, payload, confirm, progress, detach=True)
    if action == "editor.launch":
        response = client.launch()
    elif action == "editor.wait":
        response = client.wait_ready()
    elif report_dir is not None:
        response = client.call(action, payload, confirm, progress, report_dir=report_dir)
    else:
        response = client.call(action, payload, confirm, progress)
    return editor_outcome(action, response)


def run_external(args):
    """只在显式选用外部能力时加载随工具链附带的 RevMCP。清单控制可执行文件，调用者只提供 JSON。"""
    mcp_root = ROOT.parent / "Revolution.RevMCP"
    if not (mcp_root / "revmcp/backends.py").is_file():
        raise RevError("外部工具需要同版 Revolution.RevMCP 目录。")
    sys.path.insert(0, str(mcp_root))
    try:
        from revmcp.backends import call_external, external_specs
    finally:
        sys.path.pop(0)

    specs = external_specs(args.manifest)
    if args.operation == "discover":
        fields = ("id", "description", "inputSchema", "readOnly", "confirm", "target")
        return {"success": True, "actions": [{key: item[key] for key in fields if key in item} for item in specs]}
    spec = next((item for item in specs if item["id"] == args.action), None)
    if spec is None:
        raise RevError("未登记的外部能力：" + args.action)
    payload = json.load(sys.stdin.buffer) if args.json == "-" else read_json(Path(args.json)) if args.json else {}
    return call_external(spec, payload, args.confirm, None)


def _frame_input(path):
    """从原始 PNG 或截图回执解出画面。回执内相对路径以该文件所在目录为基准。"""
    if path.suffix.lower() != ".json":
        return dict(path=str(path))
    image = read_json(path)
    if isinstance(image, dict) and "success" in image:
        image = image.get("data") if image["success"] else None
    if not isinstance(image, dict):
        raise RevError(f"没有可用的截图回执：{path}")
    if isinstance(image.get("path"), str) and image["path"]:
        image["path"] = str(path.parent / image["path"])
    return image


def run_frame(args):
    """离线原图验收走和 RevMCP 共用的 PNG 分析。"""
    from . import frame
    inputs = [args.reference]
    if args.operation == "compare":
        inputs.append(args.candidate)
    images = [_frame_input(path) for path in inputs]
    sources = {path.resolve() for path in inputs}
    for image in images:
        if isinstance(image.get("path"), str) and image["path"]:
            sources.add(Path(image["path"]).resolve())
    diff_path = getattr(args, "diff", None)
    output = check_revmcp_output_path(diff_path) if diff_path else None
    if (output and output == args.output) or sources.intersection({output, args.output}):
        raise RevError("图像、回执和分析结果需要各自的文件路径。")
    if args.operation == "inspect":
        return frame.execute("frame.inspect", dict(image=images[0], rect=args.rect))
    result = frame.execute("frame.compare", dict(reference=images[0], candidate=images[1],
                                                rect=args.rect, threshold=args.threshold, heatmap=output is not None))
    if output:
        output.write_bytes(capture_source(result["data"].pop("heatmap")))
        result["data"]["heatmapPath"] = str(output)
    return result


def main(argv=None):
    """分发 CLI 动作并输出 JSON。在线组合查询保留完整数据，编译失败保留原始诊断。"""
    raw = list(sys.argv[1:] if argv is None else argv)
    cli_parser = parser()
    args = cli_parser.parse_args(raw)
    if args.output:
        try:
            args.output = check_revmcp_output_path(args.output)
        except (OSError, ValueError) as error:
            cli_parser.error(str(error))
    progress = print_progress if args.full else None
    action = None
    try:
        if args.timeout <= 0 or not args.timeout < 604800:
            raise RevError("--timeout 必须大于 0 且小于 604800 秒。")
        if args.family != "daemon" and daemon.should_forward(args):
            forwarded = daemon.forward(args.project, raw, os.getcwd(), args.timeout)
            if forwarded is not None:
                sys.stdout.write(forwarded.get("stdout", ""))
                sys.stderr.write(forwarded.get("stderr", ""))
                return int(forwarded["exitCode"])
        if args.family == "daemon":
            result = daemon.control(args.operation, args.project, getattr(args, "idle_timeout", 1800.0), getattr(args, "port", 0))
        elif args.family == "connect":
            from . import connect as linking
            # 没有 Library 时要全量导入和编译，实测十几分钟；沿用单次调用的 120 秒会把正常启动判成失败。
            result = linking.connect(args.project, args.unity, max(args.timeout, 1800), args.idle_timeout, not args.no_service, not args.no_launch)
        elif args.family == "doctor":
            from . import connect as linking
            result = linking.inspect(args.project, args.unity, args.timeout)
        elif args.family == "external":
            result = run_external(args)
        elif args.family == "contract":
            from .contracts import audit
            manifest = read_json(ROOT / "commands.json")
            if args.live:
                client = RevClient(args.project, "live", args.unity, args.timeout)
                before = client.endpoint()
                capabilities = client.call("editor.capabilities")
                view = client.call("editor.status")
                if not capabilities.get("success") or not view.get("success"):
                    raise RevError(str(capabilities if not capabilities.get("success") else view))
                after = client.endpoint()
                keys = ("sessionId", "domainId")
                if not before or not after or any(before.get(key) != after.get(key) for key in keys):
                    raise RevError("目录查询期间编辑器会话或脚本域变化，请等待编译后重新发现。")
                if Path(view["data"].get("project", "")).resolve() != client.project:
                    raise RevError("在线桥接返回了不同的 Unity 工程。")
                result = audit(manifest, capabilities["data"], view["data"])
                result["editorSession"] = {key: after.get(key) for key in keys}
            else:
                result = audit(manifest)
        elif args.family == "ship":
            from . import ship
            client = RevClient(args.project, "live", args.unity, max(args.timeout, 14400))
            quiet = lambda c, action, payload, confirm: invoke_action(c, action, payload, confirm, progress=progress)
            smoke = None
            if args.verify_plan:
                smoke = ship.smoke_runner(ROOT.parent / "Revolution.RevMCP/rev_mcp.py", client.project, read_json(args.verify_plan), client.timeout)
            result = ship.run(client, args.target, args.excel, not args.no_ab, args.player, args.backend, args.development,
                              args.automation, args.frame_timing, args.confirm, args.force, args.skip_invalid, quiet,
                              verified=args.verified or smoke is not None, smoke=smoke, discover_resource_backend=True,
                              revasset_version=args.revasset_version, revasset_revision=args.revasset_revision)
        elif args.family == "game":
            from . import game
            payload = None
            if args.operation == "call":
                payload = json.loads(args.json.read_text(encoding="utf-8-sig")) if args.json else {}
                for item in args.set:
                    key, sep, value = item.partition("=")
                    if not sep or not key:
                        raise RevError("--set 需要 KEY=JSON")
                    try:
                        payload[key] = json.loads(value)
                    except ValueError:
                        payload[key] = value
            result = game.run(args.operation, args.project, args.session, args.timeout, args.confirm,
                              getattr(args, "name", None), getattr(args, "values", ()), payload, getattr(args, "query", None))
        elif args.family == "showtime":
            from . import game
            # 使用同一运行时会话和 Schema，不在命令行维护第二份演出状态。
            name, payload = showtime_request(args)
            result = game.run("call", args.project, args.session, args.timeout, args.confirm, name, (), payload)
        elif args.family == "player":
            from . import player
            payload = dict(directory=args.directory)
            if args.operation == "launch":
                payload.update(executable=args.executable, port=args.port, arguments=json.loads(args.arguments), timeout=min(args.timeout, 120))
            result = player.execute("player." + args.operation, payload)
        elif args.family == "commands":
            if args.live:
                result = RevClient(args.project, "live", args.unity, args.timeout).call("editor.capabilities")
                if result.get("success"):
                    result = result["data"]
            else:
                from . import frame
                result = read_json(ROOT / "commands.json")
                result["actions"].extend(dict(spec, environment="client") for spec in frame.specs())
            if args.action:
                found = [item for item in result.get("actions", []) if item["id"] == args.action]
                if not found:
                    raise RevError(f"动作未找到：{args.action}")
                result = dict(success=True, actions=found)
            elif args.query:
                needle = args.query.lower()
                found = [item for item in result.get("actions", []) if needle in item["id"].lower() or needle in (item.get("description") or "").lower()]
                result = dict(success=True, total=len(found), actions=found)
        elif args.family == "report":
            result = export_report(args.result, args.directory)
        elif args.family == "frame":
            result = run_frame(args)
        elif args.family == "gif":
            result = dict(success=True, **write_gif(args.frames, args.out, args.delay, args.max_width))
        elif args.family == "evidence":
            summary = read_json(args.summary) if args.summary else None
            result = dict(success=True, **export_evidence(
                args.directory, args.title, args.subtitle, summary, args.note))
        elif args.family == "capture" and args.mode == "batch":
            raise RevError("capture 需要 Play 中的在线编辑器：先 editor launch，再 editor play。")
        elif args.family == "scenario" and args.operation == "validate":
            payload = payload_of(args)
            result = dict(success=True, name=payload.get("name", "scenario"), message="场景 JSON 格式有效；GM 是否存在及业务结果需在 Play 中检查。")
        elif args.family == "pipeline" and args.validate:
            result = pipelines.run(None, args.file, args.confirm, invoke_action, validate_action, read_json(ROOT / "commands.json"), validate_only=True)
        else:
            client = RevClient(args.project, args.mode, args.unity, args.timeout, not args.no_graphics)
            if args.family == "editor" and args.operation in ("verify-compilation", "read"):
                from . import editor_checks
                if args.mode != "live":
                    raise RevError("组合操作只支持 --mode live")
                action = "editor." + args.operation
                if args.operation == "read":
                    result = editor_checks.read_batch(client, args.queries, read_json(ROOT / "commands.json"))
                else:
                    result = editor_checks.verify_compilation(client, args.full)
            elif args.family == "job":
                result = client.job(args.id, args.cancel, args.wait)
                result = editor_outcome(result.get("action"), result)
            elif args.family == "capture":
                frames = capture_frames(client, args)
                info = write_gif(frames, args.out, args.interval, args.max_width)
                result = dict(success=True, **info)
                if args.report:
                    result["report"] = export_evidence(
                        args.out.parent, "自动化测试报告",
                        "连续 %d 帧 · 间隔 %d ms" % (info["frames"], args.interval),
                        {"帧数": info["frames"], "帧间隔毫秒": args.interval, "GIF": args.out.name})
            elif args.family == "pipeline":
                def execute(c, action, payload, confirm):
                    return invoke_action(c, action, payload, confirm, progress=progress)
                result = pipelines.run(client, args.file, args.confirm, execute, validate_action, read_json(ROOT / "commands.json"), output=args.output)
            else:
                action = args.action if args.family == "call" else args.family + "." + args.operation
                payload = payload_of(args)
                if action == "scenario.run" and args.mode == "batch":
                    raise RevError("scenario.run 需要 Play 中的在线编辑器。先 editor launch，再 editor play。")
                validate_action(action, payload)
                image_output = getattr(args, "save", None)
                if image_output:
                    if args.detach:
                        raise RevError("--save 需要等待截图工单完成。")
                    image_output = check_revmcp_output_path(image_output)
                    if args.output == image_output:
                        raise RevError("PNG 与 JSON 输出路径不能相同。")
                result = invoke_action(client, action, payload, args.confirm, getattr(args, "report_dir", None), progress,
                                       detach=getattr(args, "detach", False))
                if image_output and result.get("success"):
                    data = result["data"]
                    image_output.write_bytes(png_bytes(capture_source(data)))
                    data.pop("base64", None)
                    data["path"] = str(image_output)
                if action == "gal.story.export" and getattr(args, "out", None) and result.get("success"):
                    document = (result.get("data") or {}).get("document")
                    if not document:
                        raise RevError("未收到剧情文档；导出到文件需要等待工单完成。")
                    atomic_json(args.out, json.loads(document))
        if args.output:
            atomic_json(args.output, result)
        # Console 已由 Unity 分页；编译结果的行列和整条报错用于直接修复，两者都保留完整响应。
        visible = result if args.full or action in ("editor.console", "editor.compilation", "editor.verify-compilation", "editor.read") else summarize(result)
        # 默认摘要只从当前响应提取。只有显式 --output 才提供可再次打开的路径。
        if visible is not result and args.output:
            visible["detailsPath"] = str(args.output)
        print(json.dumps(visible, ensure_ascii=False, indent=2) if args.full else compact_json(visible))
        return 0 if result.get("success", True) and not result.get("reportError") else 1
    except KeyboardInterrupt:
        print(json.dumps(dict(success=False, error="Cancelled", message="已请求取消；Unity 清理进度请看 jobDirectory。"), ensure_ascii=False), file=sys.stderr)
        return 130
    except (RevError, OSError, ValueError, TimeoutError) as exc:
        result = dict(success=False, error=type(exc).__name__, message=str(exc))
        if isinstance(exc, RevCompilationError) and exc.diagnostics is not None:
            result["data"] = exc.diagnostics
        if args.output:
            atomic_json(args.output, result)
        print(json.dumps(result, ensure_ascii=False), file=sys.stderr)
        return 2
