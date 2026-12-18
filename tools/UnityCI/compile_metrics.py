"""只读分析 Unity 最后一次 Bee 记录。缓存恢复和编译动作分别计量，不上传原始日志。"""

import argparse
from collections import Counter
import hashlib
import json
import os
from pathlib import Path
import re
import time

import release


# 只按实际动作名分类，排队、检查输入、写缓存等事件都不算编译。
STAGES = {
    "C#": ("csc",),
    "IL 后处理": ("ilpostprocess",),
    "托管裁剪": ("unitylinker", "managedstripping"),
    "IL2CPP": ("il2cpp", "il2cppconversion"),
    "原生编译": ("cl", "clang", "clang++", "compilec", "compilecpp", "emcc", "em++"),
    "链接": ("link", "linker", "lld", "wasm-ld", "linkprogram"),
}


def sample_dlls(directory):
    """记录编辑器 DLL 的内容和时间戳；同名覆盖也能与未触及的文件区分。"""
    files = {}
    for path in directory.glob("*.dll"):
        if path.is_file() and not path.is_symlink():
            files[path.name] = [path.stat().st_mtime_ns, hashlib.sha256(path.read_bytes()).hexdigest()]
    return files


def read_actions(path):
    """只统计 runNodeAction，不把队列、缓存写入和完成回执重复计数。"""
    counts = Counter()
    targets = []
    with path.open(encoding="utf-8-sig") as stream:
        for line in stream:
            if '"runNodeAction"' not in line and '"init"' not in line:
                continue
            event = json.loads(line)
            if event.get("msg") == "init":
                targets.extend(event.get("targets", []))
            if event.get("msg") == "runNodeAction":
                command = event.get("annotation", "").split()
                if command:
                    counts[command[0].lower()] += 1
    return counts, targets


def read_times(path):
    """统计 Bee 完整事件持续时间之和。并行任务重叠，所以不能当作流水线墙钟耗时。"""
    if path.stat().st_size > 96 * 1024 * 1024:
        raise ValueError("超出摘要解析预算")
    totals = Counter()
    for event in json.loads(path.read_text(encoding="utf-8-sig"))["traceEvents"]:
        if event.get("ph") == "X" and "dur" in event:
            totals[event["name"].lower()] += event["dur"]
    return totals


def stage_table(bee):
    """只展示最后留在工程中的日志窗口，单份日志缺失时保留另一份证据。"""
    counts, targets, times = None, [], None
    try:
        counts, targets = read_actions(bee / "tundra.log.json")
    except (OSError, ValueError, TypeError):
        pass
    try:
        times = read_times(bee / "fullprofile.json")
    except (OSError, ValueError, KeyError, TypeError):
        pass
    labels = [name for name in targets if re.fullmatch(r"[A-Za-z0-9_.-]{1,80}", name)]
    lines = ["Bee 最后记录的目标为 " + (", ".join(labels) or "未识别"),
             "", "| 阶段 | 日志中的启动动作 | 跟踪中累计任务秒 |", "|---|---:|---:|"]
    for title, names in STAGES.items():
        actions = sum(counts[n] for n in names) if counts is not None else None
        duration = sum(times[n] for n in names) if times is not None else None
        shown = f"{duration / 1_000_000:.3f}" if duration else "—"
        lines.append(f"| {title} | {actions or '—'} | {shown} |")
    lines.append("\n两份记录可能覆盖不同阶段。— 表示没有可识别样本。并行耗时不能相加估算整次出包。")
    return lines


def machine_ready(folder):
    """避免缓存空目录、链接或误放的签名材料，只检查指定 Bee 机器缓存子树。"""
    if not folder.is_dir() or folder.is_symlink():
        return False
    present = False
    for item in folder.rglob("*"):
        if item.is_symlink() or item.suffix.lower() in (".keystore", ".jks", ".pfx", ".pem", ".ulf"):
            return False
        if item.is_file() and item.stat().st_size:
            present = True
    return present


def main():
    """在 Runner 临时目录传递计时及 DLL 摘要，既不改动 Unity 工程也不输出构建参数。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("phase", choices=("start", "ready", "built", "summary"))
    phase = parser.parse_args().phase
    clock = time.monotonic()
    scratch = Path(os.environ["RUNNER_TEMP"]) / "revgame-compile-metrics.json"
    library = release.PROJECT / "Library"
    state = {} if phase == "start" or not scratch.exists() else json.loads(scratch.read_text(encoding="utf-8"))
    state[phase] = clock
    if phase == "ready":
        state["dlls"] = sample_dlls(library / "ScriptAssemblies")
        state["ready"] = time.monotonic()
    if phase == "built":
        current = sample_dlls(library / "ScriptAssemblies")
        previous = state.get("dlls", {})
        state["after"] = len(current)
        state["unchanged"] = sum(current.get(name) == value for name, value in previous.items())
        machine_path = os.environ.get("MACHINE_PATH")
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            if current:
                print("scripts=true", file=output)
            if machine_path:
                state["machine"] = machine_ready(Path(machine_path))
            if state.get("machine"):
                print("machine=true", file=output)
    if phase != "summary":
        scratch.write_text(json.dumps(state), encoding="utf-8")
        return

    lines = ["### Unity 编译缓存 · " + os.environ["REVGAME_TARGET"] + " / " + os.environ["REVGAME_FLAVOR"],
             "", "| 层 | 恢复结果 |", "|---|---|"]
    for layer, key in (("资源导入", "IMPORT"), ("Editor DLL", "SCRIPT"), ("工程 Bee", "BEE"), ("机器 Bee", "MACHINE")):
        status = os.environ.get(key + "_HIT")
        # actions/cache 兼容恢复返回 false，未找到缓存时输出为空。单独标注跳过和异常。
        result = {"true": "精确命中", "false": "兼容回退"}.get(status, "未命中")
        outcome = os.environ.get(key + "_OUTCOME")
        if outcome and outcome != "success":
            result = "未执行" if outcome == "skipped" else "恢复异常"
        if key == "BEE" and status != "true" and os.environ.get("BEE_MATCH"):
            result = "同代码预热起步" if os.environ["BEE_MATCH"] == os.environ.get("BEE_SEED") else "同包型兼容回退"
        if key == "MACHINE" and os.environ["REVGAME_FLAVOR"] == "import":
            result = "预热不读写"
        lines.append(f"| {layer} | {result} |")
    lines.append("")
    for label, begin, end in (("缓存及环境准备", "start", "ready"), ("GameCI 调用（含重试）", "ready", "built"),
                              ("验收、恢复及显式缓存保存", "built", "summary")):
        if begin in state and end in state:
            lines.append(f"- {label} {state[end] - state[begin]:.1f} 秒")
    if "dlls" in state and "after" in state:
        lines.append(f"- Editor DLL 前后 {len(state['dlls'])} → {state['after']}，内容和修改时间均未变 {state['unchanged']} 个。")
    if "machine" in state:
        lines.append("- 机器 Bee 目录" + ("有可归档内容" if state["machine"] else "未找到可归档内容"))
    # BuildReport 只覆盖 BuildPlayer，不含拉镜像、激活和 Player 构建前的 Editor 导入。
    receipt = release.REPO / "build" / os.environ["REVGAME_BUILD_TARGET"] / "rev-build.json"
    if receipt.is_file():
        try:
            seconds = json.loads(receipt.read_text(encoding="utf-8-sig"))["seconds"]
            lines.append(f"- Unity BuildReport 的 Player 构建耗时 {seconds:.1f} 秒")
        except (OSError, ValueError, TypeError, KeyError):
            lines.append("- 未取得 Player 构建耗时，验包仍以独立校验步骤为准。")
    lines.append("- 观测区间不包含检出、上传游戏包及作业结束后的缓存步骤。DLL 未变不能证明跳过了编译。\n")
    lines.extend(stage_table(library / "Bee"))
    report = "\n".join(lines)
    print(report)
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as summary:
        print(report, file=summary)
    scratch.unlink(missing_ok=True)


if __name__ == "__main__":
    main()
