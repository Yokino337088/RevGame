"""重用 B+ 同机故障代理。每个作业三种模式共用输入时间表和故障种子。"""
import asyncio
import json
import math
import os
from pathlib import Path
import shutil
import sys

import kcp_compare as bench

# 每个分组的取值是单次实际确认，跨种子时合并样本后再取分位数。
MEASURES = ("ack", "queue", "total", "gap", "up", "seal", "delivery")
MODES = ("primary", "dual", "udp")


def percentile(values, fraction):
    """按向上取整的样本序号计算，不平均分位数。"""
    return round(sorted(values)[math.ceil(len(values) * fraction) - 1], 2)


def collect(rows):
    """跨种子汇总每种模式的操作等待、尾部停顿、重传和真实载荷。"""
    summary = {}
    for profile in sorted({row["profile"] for row in rows}):
        summary[profile] = {}
        for mode in MODES:
            group = [r for r in rows if r["profile"] == profile and r["mode"] == mode]
            if not group:
                raise RuntimeError(profile + " 缺少 " + mode)
            metrics = {k: sum(r[k] for r in group) for k in
                       ("bytes", "blocked", "direct", "reliable", "dropped", "timeouts", "repairs",
                        "fallbacks", "activations", "retransmits", "common", "fastEstimate")}
            metrics["hol"] = max(r["hol"] for r in group)
            metrics["peak"] = max(r["peak"] for r in group)
            for name in MEASURES:
                series = [v for r in group for v in r[name]]
                metrics[name] = [percentile(series, q) for q in (.5, .95, .99, 1)]
            metrics["samples"] = sum(len(r["total"]) for r in group)
            summary[profile][mode] = metrics
    return summary


def execute(path, profile, seed, actions):
    """轮换测试顺序，每次服务启动独占房间与存档目录。"""
    os.environ.update(REVGO_SEED=str(seed), REVGO_ACTIONS=str(actions))
    rows = []
    order = MODES[seed % 3:] + MODES[:seed % 3]
    if seed % 2:
        order = order[::-1]
    for mode in order:
        shutil.copytree(path / ("original" if mode == "primary" else "server"), path / mode)
        result = asyncio.run(bench.run(path, mode, profile))
        if result["jumps"] != [actions, actions] or len(result["total"]) != actions * 2:
            raise RuntimeError("跳跃样本不足")
        result["seed"] = seed
        rows.append(result)
        print("C1_PASS", profile, seed, mode, json.dumps({k: v for k, v in result.items() if k not in MEASURES}),
              "totalP95", percentile(result["total"], .95), flush=True)
    Path(f"{profile}-{seed}.json").write_text(json.dumps(rows))


def report(folder, seeds, actions):
    """全部预期作业到齐才生成总表。原始 JSON 保留每次按键的发送前后耗时。"""
    rows = []
    for file in folder.glob("*.json"):
        rows.extend(json.loads(file.read_text()))
    groups = {(r["profile"], r["seed"], r["mode"]) for r in rows}
    expected = {(p, s, m) for p in bench.PROFILES for s in range(seeds) for m in MODES}
    if groups != expected or len(rows) != len(expected):
        raise RuntimeError(f"缺少或重复的场景 {expected ^ groups}")
    summary = collect(rows)
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf8") as stream:
        print("### 三模式 · 计划输入至权威确认 P95 / P99（毫秒）", file=stream)
        print("|场景|主 KCP|双 KCP|实时 UDP|每模式样本|", file=stream)
        print("|---|---:|---:|---:|---:|", file=stream)
        for profile, data in summary.items():
            if any(data[m]["samples"] != actions * 2 * seeds for m in MODES):
                raise RuntimeError("样本不完整")
            values = ["/".join(map(str, data[m]["total"][1:3])) for m in MODES]
            print("|" + profile + "|" + "|".join(values) + f"|{actions * 2 * seeds}|", file=stream)
            print("C1_SUMMARY", profile, json.dumps(data))
    Path("summary.json").write_text(json.dumps(summary, indent=2))


if __name__ == "__main__":
    if sys.argv[1] == "report":
        report(Path("results"), int(sys.argv[2]), int(sys.argv[3]))
    else:
        execute(Path("bench").resolve(), sys.argv[1], int(sys.argv[2]), int(sys.argv[3]))
