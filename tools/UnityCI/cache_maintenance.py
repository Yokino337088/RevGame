"""维护 RevGame 默认分支的构建缓存。默认只读，删除仅按已核实的缓存 ID 执行。"""

import argparse
from collections import defaultdict
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import re
import time
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen


# 与当前仓库上限一致。优先退役旧版，再从 85% 向下清到 80%。
LIMIT = 10 * 1024**3
# 只识别已知的历史和当前键格式，保留导入 v2 兼容键、机器缓存及 Editor DLL。
OLD = re.compile(r"revgame-bee-v2-(?:import|official|test)-revgame-import-v3-[a-zA-Z0-9-]+")
BEE = re.compile(r"(revgame-bee-v3-(?:windows|android|webgl)-[a-f0-9]{64}-"
                 r"(?:import|official|test)-(?:standard|lzma))-[a-f0-9]{64}-[a-f0-9]{64}")
IMPORT = re.compile(r"(revgame-import-v3-(?:Windows|Linux)-X64-(?:windows|webgl|android)-"
                    r"[a-f0-9]{64}(?:-offline-v1)?-[a-f0-9]{64})-[a-f0-9]{40}-(ab|[a-f0-9]{40})")
# 同一环境的 v4 代次共用容量预算，保留最新和最近使用的归档，v3 仍独立保护。
IMPORT_V4 = re.compile(r"(revgame-import-v4-(?:Windows|Linux)-X64-(?:windows|webgl|android)-"
                       r"[a-f0-9]{64}-[a-f0-9]{64})-[a-f0-9]{16}-[a-f0-9]{64}-(ab|[a-f0-9]{40})")
# 只向本项目的固定 API 发请求，凭据不写入日志。
API = "https://api.github.com/repos/Yokino337088/RevGame/actions/"


def stamp(value):
    """将 GitHub 的 UTC 时间统一到同一个时钟，失败时停止而非猜测年龄。"""
    return datetime.fromisoformat(value.replace("Z", "+00:00")).timestamp()


def plan(caches, now, retired_only=False):
    """按兼容组保护最新及最近访问的缓存，所有分支的占用都计入总量。"""
    total = sum(item["size_in_bytes"] for item in caches)
    selected = []
    groups = defaultdict(list)
    for item in caches:
        if item["ref"] != "refs/heads/main":
            continue
        key = item["key"]
        if OLD.fullmatch(key):
            selected.append((item, "退役 Bee v2"))
            total -= item["size_in_bytes"]
        elif match := BEE.fullmatch(key):
            groups[(match[1], item["version"])].append(item)
        elif match := IMPORT_V4.fullmatch(key) or IMPORT.fullmatch(key):
            # AB 和 Player 使用不同入口，分别保留各自最近可用的结果。
            groups[(match[1], item["version"], match[2] == "ab")].append(item)
    if retired_only or total < LIMIT * 0.85:
        return selected

    # 超过 95% 仍保留至少一个最新副本；正常压力下保留两个。最近使用的额外保护。
    urgent = total >= LIMIT * 0.95
    keep = 1 if urgent else 2
    cutoff = now - (6 if urgent else 24) * 3600
    candidates = []
    for items in groups.values():
        items.sort(key=lambda row: stamp(row["created_at"]), reverse=True)
        hot = max(items, key=lambda row: stamp(row["last_accessed_at"]))
        for item in items[keep:]:
            if item != hot and max(stamp(item[field]) for field in ("created_at", "last_accessed_at")) < cutoff:
                candidates.append(item)
    # 先清最久未使用的冗余副本，绝不靠删除唯一可用的构建结果强行达标。
    for item in sorted(candidates, key=lambda row: stamp(row["last_accessed_at"])):
        if total <= LIMIT * 0.80:
            break
        selected.append((item, "同组历史副本"))
        total -= item["size_in_bytes"]
    return selected


def request(path, method="GET"):
    """只重试读取。删除遇到并发淘汰按已不存在处理，不重试其它写失败。"""
    headers = {"Authorization": "Bearer " + os.environ["GH_TOKEN"], "Accept": "application/vnd.github+json"}
    for attempt in range(3):
        try:
            with urlopen(Request(API + path, headers=headers, method=method), timeout=20) as response:
                return json.load(response) if method == "GET" else response.status == 204
        except (URLError, TimeoutError, ConnectionError) as error:
            if isinstance(error, HTTPError):
                if method == "DELETE" and error.code == 404:
                    return False
                if error.code not in (429, 500, 502, 503, 504):
                    raise
            if method != "GET" or attempt == 2:
                raise
            time.sleep(2 ** attempt)


def inventory():
    """按创建时间分页。遇到清单增减或重复页时保守终止，下一轮再处理。"""
    rows = {}
    page = 1
    while True:
        data = request(f"caches?sort=created_at&direction=desc&per_page=100&page={page}")
        entries = data["actions_caches"]
        rows.update((item["id"], item) for item in entries)
        if len(entries) < 100:
            if len(rows) != data["total_count"]:
                raise RuntimeError("缓存清单发生变化，本轮停止")
            return list(rows.values())
        page += 1


def busy():
    """只要还有其它任务正在排队或执行，就把清理留给后续构建的完成事件。"""
    # 复用维护任务时，当前运行显示为预热工作流，按运行 ID 排除自身。
    for status in ("in_progress", "queued", "waiting", "pending", "requested"):
        data = request(f"runs?status={status}&per_page=100")
        if data["total_count"] > len(data["workflow_runs"]) or any(
                str(run.get("id")) != os.environ.get("GITHUB_RUN_ID") and
                run["path"] != ".github/workflows/revgame-cache-maintenance.yml" for run in data["workflow_runs"]):
            return True
    return False


def main():
    """执行前再取清单，用 ID 交集排除期间新增、刚被使用或失去替代副本的条目。"""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--apply", action="store_true", help="按 ID 删除候选缓存")
    parser.add_argument("--retired-only", action="store_true", help="只处理已退役的 Bee v2")
    args = parser.parse_args()
    before = inventory()
    choices = plan(before, time.time(), args.retired_only)
    report = ["### RevGame 构建缓存维护", "", f"执行删除 {args.apply}，候选 {len(choices)} 份。"]
    removed = 0
    if args.apply and choices:
        if busy():
            report.append("检测到其它在途任务，本轮不删除。")
        else:
            ids = {item["id"] for item, _ in choices}
            fresh = plan(inventory(), time.time(), args.retired_only)
            for item, reason in fresh:
                if item["id"] not in ids:
                    continue
                if request(f"caches/{int(item['id'])}", "DELETE"):
                    removed += item["size_in_bytes"]
                    report.append(f"- 已删除 {item['id']}，{reason}，{item['size_in_bytes']} 字节")
    else:
        report.extend(f"- 预览 {item['id']}，{reason}，{item['size_in_bytes']} 字节" for item, reason in choices)
    after = inventory() if args.apply else before
    for label, rows in (("开始", before), ("结束", after)):
        size = sum(item["size_in_bytes"] for item in rows)
        report.append(f"- {label} {len(rows)} 份，{size / 1024**3:.3f} GiB，使用率 {size / LIMIT:.1%}")
    # 未知键只汇总容量，不将外部提供的键名直接写入 Actions 摘要。
    if size >= LIMIT * 0.70:
        totals = defaultdict(int)
        for item in after:
            kind = next((name for name in ("import", "editor", "bee", "machine")
                         if item["key"].startswith(f"revgame-{name}-")), "其它")
            totals[kind] += item["size_in_bytes"]
        for kind, amount in sorted(totals.items()):
            report.append(f"- {kind} 占用 {amount / 1024**3:.3f} GiB")
    if size >= LIMIT * 0.95:
        report.append("仍处于高水位，请查看缓存列表；受保护的条目不会为了达标被本工具删除。")
    report.append(f"- 本轮确认删除 {removed} 字节。")
    text = "\n".join(report)
    print(text)
    if os.environ.get("GITHUB_STEP_SUMMARY"):
        with Path(os.environ["GITHUB_STEP_SUMMARY"]).open("a", encoding="utf-8") as output:
            print(text, file=output)


if __name__ == "__main__":
    main()
