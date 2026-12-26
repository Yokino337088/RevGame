"""查询正式出包提交已有的 GitHub Actions 回执。只有所需检查全绿才放行。"""

from dataclasses import dataclass
import json
import os
import re
import time
from urllib.error import HTTPError, URLError
from urllib.parse import urlencode
from urllib.request import Request, urlopen


# 旧提交的编译记录在独立工作流。新提交只读规范工作流内同一运行的编译结论。
REQUIRED = {
    "revgame-policy.yml": ("revgame-policy",),
    "revgame-gameci-personal-smoke.yml": ("Unity 脚本编译",),
}
# Actions 列表 API 的最大分页条数，保留重跑前已经成功的任务记录。
PAGE_SIZE = 100


@dataclass(frozen=True)
class CheckResult:
    """门禁摘要中的一项回执，失败时链接指到对应任务、运行或工作流。"""

    # 预期任务名，或整个工作流还未完成时的文件名。
    name: str
    # success 是唯一可用于放行的状态。其它值用于说明阻断原因。
    status: str
    # GitHub 上可查看此项的链接。
    url: str


def github_get(path, api_url, token):
    """通过 GET 读取一个 JSON 页面，访问失败时让调用者终止发布。"""
    headers = {"Accept": "application/vnd.github+json", "X-GitHub-Api-Version": "2022-11-28"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    with urlopen(Request(f"{api_url}{path}", headers=headers), timeout=15) as response:
        return json.load(response)


def latest_jobs(fetch, actions, workflow_run, sha):
    """按任务保留本次运行最近的执行。只重跑失败任务时，沿用同一运行里未重跑的任务结果。"""
    latest = {}
    page = 1
    while True:
        response = fetch(f"{actions}/runs/{workflow_run}/jobs?filter=all&per_page={PAGE_SIZE}&page={page}")
        jobs = response["jobs"]
        for job in jobs:
            if job["head_sha"] != sha or job["run_id"] != workflow_run:
                continue
            name = job["name"]
            previous = latest.get(name)
            if previous is None or (job["run_attempt"], job["id"]) > (previous["run_attempt"], previous["id"]):
                latest[name] = job
        if len(jobs) < PAGE_SIZE:
            return latest
        page += 1


def read_checks(fetch, repository, sha, server_url):
    """汇总指定提交已有的常规 CI。若没有 push 记录，再查 DLL 同步后显式补跑的 CI。"""
    actions = f"/repos/{repository}/actions"
    site = f"{server_url}/{repository}/actions"
    results = []
    for workflow, required_jobs in REQUIRED.items():
        for event in ("push", "repository_dispatch"):
            filters = urlencode({"branch": "main", "event": event, "head_sha": sha, "per_page": 1})
            response = fetch(f"{actions}/workflows/{workflow}/runs?{filters}")
            runs = response["workflow_runs"]
            if runs:
                break
        if not runs:
            results.append(CheckResult(workflow, "未找到该提交的 main 常规检查", f"{site}/workflows/{workflow}"))
            break

        # 避免同名 PR 任务、手动预热任务或另一个提交的绿灯被采信。
        run = runs[0]
        if (run["head_sha"], run["head_branch"], run["event"]) != (sha, "main", event):
            results.append(CheckResult(workflow, "运行与目标提交或触发来源不符", f"{site}/workflows/{workflow}"))
            break
        run_url = f"{site}/runs/{run['id']}"
        if run["status"] != "completed":
            results.append(CheckResult(workflow, run["status"], run_url))
            break
        if run["conclusion"] != "success":
            results.append(CheckResult(workflow, run["conclusion"] or "未报告结论", run_url))

        # 工作流可以在有任务被跳过时得到 success，仍需逐项核对指定任务。
        jobs = latest_jobs(fetch, actions, run["id"], sha)
        # 旧版规范任务没有合并标识和编译作业，只有这种情况才继续查第二条工作流。
        policy = jobs.get("revgame-policy", {})
        steps = {step["name"]: step["conclusion"] for step in policy.get("steps", [])}
        merged = workflow == "revgame-policy.yml" and (
            "Unity 脚本编译" in jobs or "判定业务与 Unity 编译输入" in steps)
        if merged:
            required_jobs = (*required_jobs, "Unity 脚本编译")
        for name in required_jobs:
            job = jobs.get(name)
            if job is None:
                results.append(CheckResult(name, "缺少任务结果", run_url))
                continue
            status = (job["conclusion"] or "未报告结论") if job["status"] == "completed" else job["status"]
            # 无需编译必须有规范任务的明确结论，单独出现 skipped 仍阻断出包。
            if (merged and name == "Unity 脚本编译" and status == "skipped"
                    and steps.get("Unity 编译输入未变化") == "success"):
                results.append(CheckResult("Unity 编译输入未变化", "success", run_url))
            else:
                results.append(CheckResult(name, status, f"{run_url}/job/{job['id']}"))
        if merged:
            break
    return results


def wait_for_checks(read, timeout=900, interval=30):
    """只等待目标提交尚在运行的检查，失败、取消、跳过或回执不匹配时立即阻断。"""
    deadline = time.monotonic() + timeout
    transient_errors = 0
    while True:
        try:
            results = read()
        except (URLError, TimeoutError, ConnectionError) as error:
            # 只重试读取回执的瞬时错误，不重发构建、推送或发布请求。
            if isinstance(error, HTTPError) and error.code not in (429, 500, 502, 503, 504):
                raise
            if transient_errors >= 2 or time.monotonic() + interval >= deadline:
                raise
            transient_errors += 1
            print(f"读取 CI 回执暂时失败，{interval} 秒后重试（{transient_errors}/2）。", flush=True)
            time.sleep(interval)
            continue
        pending = [item for item in results if item.status != "success"]
        if not pending or any(item.status not in ("queued", "in_progress", "waiting", "pending", "requested")
                              for item in pending):
            return results
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            return results
        print("等待同一提交的检查完成：" + "、".join(item.name for item in pending), flush=True)
        time.sleep(min(interval, remaining))


def main():
    """读取本次出包上下文，写入 Actions 摘要并用退出码控制后续任务。"""
    repository = os.environ["GITHUB_REPOSITORY"]
    sha = os.environ["GITHUB_SHA"]
    if re.fullmatch(r"[0-9a-f]{40}", sha) is None:
        raise ValueError("正式出包检查需要完整提交 SHA。")
    api = os.environ.get("GITHUB_API_URL", "https://api.github.com")
    server = os.environ.get("GITHUB_SERVER_URL", "https://github.com")
    token = os.environ.get("GH_TOKEN")
    results = wait_for_checks(lambda: read_checks(lambda path: github_get(path, api, token), repository, sha, server))
    report = f"### 正式出包前已有的 CI 回执\n\n提交 `{sha}`\n\n"
    for result in results:
        report += f"- [{result.name}]({result.url}) · {result.status}\n"
    print(report)
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as file:
            file.write(report)
    if any(result.status != "success" for result in results):
        print("::error title=正式出包等待 CI 全绿::请打开摘要中的检查链接，确认同一提交的全部检查成功后重试。")
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
