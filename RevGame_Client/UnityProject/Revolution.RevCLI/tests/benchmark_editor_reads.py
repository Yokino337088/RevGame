"""用项目自身 RevCLI 对照同一在线编辑器的三次读取与一次同帧读取。"""
import argparse
import json
from pathlib import Path
import statistics
import subprocess
import sys
import time

# 两组始终查询同一批字段，禁止在此加入写入动作或 Play 驱动。
ACTIONS = ("editor.status", "scene.list", "editor.compilation")


def measure(command, batch):
    """从进程启动计到 JSON 读回，记录真实输出字节和 CLI 调用次数。"""
    started = time.perf_counter()
    commands = [["editor", "read", *ACTIONS]] if batch else [action.split(".") for action in ACTIONS]
    values = []
    size = 0
    for args in commands:
        raw = subprocess.check_output(command + args, timeout=60)
        size += len(raw)
        item = json.loads(raw)
        if item.get("success") is not True:
            raise RuntimeError("查询失败")
        if batch:
            values.extend(row["data"] for row in item["results"])
        else:
            values.append(item["data"])
    ms = (time.perf_counter() - started) * 1000
    status = values[0]
    if status["playing"] or status["compiling"] or status["updating"]:
        raise RuntimeError("编辑器状态已变化，请在空闲编辑态采样")
    return values, (ms, size, len(commands))


def main():
    """预热后交替执行，发现状态差异立即停止，避免把不同负载混在一起。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project", required=True, type=Path)
    parser.add_argument("--samples", type=int, default=10)
    args = parser.parse_args()
    if not 3 <= args.samples <= 100:
        parser.error("samples 取 3 至 100")
    cli = Path(__file__).resolve().parents[1] / "rev.py"
    command = [sys.executable, str(cli), "--mode", "live", "--no-daemon", "--project", str(args.project)]
    reference = None
    samples = {"separate": [], "batch": []}
    for index in range(args.samples + 1):
        for batch in (False, True) if index % 2 == 0 else (True, False):
            values, row = measure(command, batch)
            if reference is None:
                reference = values
            if reference != values:
                raise RuntimeError("场景、会话、状态或编译诊断不一致，本轮数据不可比")
            if index:
                samples["batch" if batch else "separate"].append(row)
    result = {}
    for name, rows in samples.items():
        times = sorted(row[0] for row in rows)
        result[name] = dict(samples=len(rows), calls=rows[0][2], bytesMedian=statistics.median(r[1] for r in rows),
                            p50Ms=round(statistics.median(times), 2),
                            p95Ms=round(times[(95 * len(times) + 99) // 100 - 1], 2))
    print(json.dumps(result))


if __name__ == "__main__":
    main()
