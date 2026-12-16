"""生成针对仓库纯代码演出样板的 RevMCP 计划。"""

import argparse
import json
import sys


def step(target, action, arguments=None, **expectations):
    """将业务字段转成响应 JSON 指针等值检查。"""
    return {"target": target, "action": action, "arguments": arguments or {},
            "expect": [{"path": f"/data/{key}", "equals": value} for key, value in expectations.items()]}


def gm(action, args=None, **expectations):
    """GM 使用真实注册的完整名称，参数顺序映射到 arg0 等字段。"""
    return step("gm", "演出/" + action, args, **expectations)


def control(operation, *, phase=None, seconds=None, **expectations):
    """所有时钟修改经过玩家路径使用的同一播放器。"""
    parameters = {"operation": operation}
    if phase is not None:
        parameters["phase"] = phase
    if seconds is not None:
        parameters["seconds"] = seconds
        expectations.setdefault("seconds", seconds)
    return step("game", "showtime.control", parameters, **expectations)


def plan(mode, capture=False):
    """覆盖验收行为，不用等待墙钟控制动画段，最后归还测试舞台。"""
    if mode == "studio":
        return studio_plan(capture)
    common = [
        gm("演示", {"arg0": mode}, message="opened " + mode),
        gm("自检", message="isolated"),
        gm("轨道自检", message="tracks restored"),
        control("advance", seconds=0.5, phase=None, cues=1, status="Playing"),
        step("game", "showtime.state", phase="Entrance", seconds=0.5, cues=1, status="Playing"),
        step("game", "showtime.demo.state", mode=mode, actorX=-1.125, lens=5.75 if mode == "2d" else 48.5,
             audioPlaying=True),
    ]
    if capture:
        common.append({"id": "entrance_frame", **step(
            "editor", "scene.capture", {"view": "camera", "objectPath": "ShowTime " + mode + "/ShowTime Camera",
                                        "width": 1200, "height": 675})})
    common += [
        control("pause", status="Paused", cues=1),
        control("seek", phase="Entrance", seconds=0.25, status="Paused", cues=1),
        gm("无效绑定", message="kept"),
        gm("换演员", message="swapped"),
        step("game", "showtime.state", phase="Entrance", seconds=0.25, cues=0, status="Paused"),
        step("game", "showtime.demo.state", actorX=-1.53125, previousX=-2, audioPlaying=False),
        control("resume", status="Playing"),
        step("game", "showtime.control", {"operation": "advance", "seconds": 2}, phase="Idle", seconds=0.25),
        step("game", "showtime.control", {"operation": "advance", "seconds": 2}, phase="Idle", seconds=0.25, cycles=1),
    ]
    if capture:
        common.append({"id": "idle_frame", **step(
            "editor", "scene.capture", {"view": "camera", "objectPath": "ShowTime " + mode + "/ShowTime Camera",
                                        "width": 1200, "height": 675})})
    common += [
        control("exit", seconds=None, status="Playing"),
        step("game", "showtime.state", phase="Exit", seconds=0),
        step("game", "showtime.control", {"operation": "advance", "seconds": 0.75}, status="Stopped"),
        step("game", "showtime.demo.state", actorX=2, audioPlaying=False),
    ]
    return {"name": f"ShowTime {mode} 舞台入口与清理", "steps": common, "finally": [gm("清理演示", message="closed")]}


def studio_plan(capture=False):
    """从样板入口装配一套可拆卸的展台，读取真实接线并在任意失败后归还。"""
    steps = [
        gm("演示", {"arg0": "studio"}, message="opened studio"),
        gm("展台自检", message="stage restored"),
        step("game", "showtime.control", {"operation": "advance", "seconds": 2.25}, status="Playing", cues=1),
        step("game", "showtime.state", phase="Idle", seconds=.25, forwardOnly=False),
        step("game", "showtime.portrait.state", connected=True, width=768, height=768),
        step("game", "showtime.portrait.resize", {"width": 512, "height": 512}, width=512, height=512, connected=True),
        step("game", "showtime.portrait.yaw", {"degrees": 30}, yaw=30, dragging=False),
        step("game", "showtime.light.blend", {"mix": .5}, active=True, mix=.5),
        step("game", "showtime.history.reset", canRead=False, reset="manual"),
        gm("换演员", message="swapped"),
        step("game", "showtime.state", phase="Idle", seconds=.25, cues=0),
        step("game", "showtime.portrait.state", connected=True, yaw=30),
    ]
    if capture:
        steps.append({"id": "studio_frame", **step("game", "runtime.screenshot")})
    steps += [
        step("game", "showtime.light.restore", mix=-1),
        step("game", "showtime.portrait.yaw", {"degrees": 0}, yaw=0),
        control("stop", status="Stopped"),
    ]
    return {"name": "ShowTime 单包展台与归还", "steps": steps, "finally": [gm("清理演示", message="closed")]}


def main():
    """输出 JSON 到标准输出，便于管道直连项目的 MCP。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("2d", "3d", "studio"))
    parser.add_argument("--capture", action="store_true")
    args = parser.parse_args()
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    print(json.dumps(plan(args.mode, args.capture), ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
