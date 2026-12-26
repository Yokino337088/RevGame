"""用本地回执夹具验证正式出包的 CI 判断，不访问 GitHub 或触发运行。"""

import unittest
from urllib.parse import parse_qs, urlsplit

from unittest.mock import Mock
from urllib.error import HTTPError

from release_checks import REQUIRED, CheckResult, read_checks, wait_for_checks


# 固定的目标提交，用于区分其他提交、在途运行和历史尝试。
SHA = "a" * 40
# 夹具仓库名，摘要 URL 与 API 查询使用同一个仓库。
REPO = "owner/RevGame"


class ReleaseChecksTests(unittest.TestCase):
    """按 GitHub 的运行和任务响应结构提供可变夹具，覆盖门禁的通过和拒绝条件。"""

    def setUp(self):
        """每个用例从两条完整的绿色 push 运行开始。"""
        self.runs = {}
        self.dispatch_runs = {}
        self.jobs = {}
        for run_id, (workflow, names) in enumerate(REQUIRED.items(), 1):
            self.runs[workflow] = [{"id": run_id, "head_sha": SHA, "head_branch": "main", "event": "push",
                                    "status": "completed", "conclusion": "success"}]
            self.jobs[run_id] = [self.job(run_id, name, run_id * 10 + index) for index, name in enumerate(names)]

    @staticmethod
    def job(run_id, name, job_id, attempt=1, conclusion="success"):
        """生成同一提交的一个已完成任务，可指定它属于第几次重跑。"""
        return {"id": job_id, "run_id": run_id, "name": name, "head_sha": SHA, "run_attempt": attempt,
                "status": "completed", "conclusion": conclusion}

    def read(self):
        """拦下只读查询，验证它以目标 SHA、main 和 push 事件筛选，返回夹具结果。"""
        def fetch(url):
            """根据工作流文件名或运行号返回对应的 GitHub JSON 形状。"""
            parsed = urlsplit(url)
            *_, kind, identifier, endpoint = parsed.path.split("/")
            if kind == "workflows":
                filters = parse_qs(parsed.query)
                event = filters.pop("event")
                self.assertEqual(filters, {"head_sha": [SHA], "branch": ["main"], "per_page": ["1"]})
                self.assertIn(event, (["push"], ["repository_dispatch"]))
                matching = self.runs if event == ["push"] else self.dispatch_runs
                return {"workflow_runs": matching.get(identifier, [])}
            self.assertEqual((kind, endpoint), ("runs", "jobs"))
            self.assertEqual(parse_qs(parsed.query)["filter"], ["all"])
            return {"jobs": self.jobs[int(identifier)]}

        return read_checks(fetch, REPO, SHA, "https://github.com")

    def test_wait_for_pending_only(self):
        """同一提交在途可恢复，超时、真实失败和缺少回执都不能放行。"""
        pending = [CheckResult("policy", "in_progress", "url")]
        green = self.read()
        read = Mock(side_effect=[pending, green])
        self.assertEqual(wait_for_checks(read, interval=0), green)
        self.assertEqual(wait_for_checks(lambda: pending, timeout=0), pending)
        for status in ("failure", "cancelled", "skipped", "缺少任务结果"):
            blocked = pending + [CheckResult("compile", status, "url")]
            read = Mock(side_effect=[blocked, green])
            self.assertEqual(wait_for_checks(read, interval=0), blocked)
            read.assert_called_once()

    def test_retry_transient_api_errors(self):
        """仅重试临时 API 故障，权限失败直接上报，连续故障有次数上限。"""
        green = self.read()
        read = Mock(side_effect=[TimeoutError(), HTTPError("url", 503, "busy", {}, None), green])
        self.assertEqual(wait_for_checks(read, interval=0), green)
        for code, attempts in ((403, 1), (503, 3)):
            read = Mock(side_effect=HTTPError("url", code, "error", {}, None))
            with self.assertRaises(HTTPError):
                wait_for_checks(read, interval=0)
            self.assertEqual(read.call_count, attempts)

    def test_all_green(self):
        """每个预期任务都已成功时返回两个绿色任务链接。"""
        results = self.read()
        self.assertEqual([item.status for item in results], ["success"] * 2)
        self.assertTrue(all("/job/" in item.url for item in results))

    def test_missing_pending_or_foreign_run(self):
        """缺少记录、等待编译和别的 SHA 都不会获得放行。"""
        policy = self.runs["revgame-policy.yml"]
        original = policy[0]
        for candidate in ([], [dict(original, status="in_progress")], [dict(original, head_sha="b" * 40)],
                          [dict(original, event="workflow_dispatch")], [dict(original, head_branch="fork")]):
            with self.subTest(candidate=candidate):
                self.runs["revgame-policy.yml"] = candidate
                self.assertNotEqual(self.read()[0].status, "success")

    def test_workflow_error_with_green_jobs(self):
        """整体流水线失败时保留运行链接，即使已结束的几个任务仍是绿色。"""
        self.runs["revgame-policy.yml"][0]["conclusion"] = "failure"
        self.assertEqual(self.read()[0].status, "failure")

    def test_uses_native_sync_dispatch_only_without_push(self):
        """由机器人写回的提交可用补跑 CI；真实 push 的红灯仍优先。"""
        workflow = "revgame-policy.yml"
        original = self.runs[workflow][0]
        self.dispatch_runs[workflow] = [dict(original, event="repository_dispatch")]
        self.runs[workflow] = []
        self.assertEqual([item.status for item in self.read()], ["success"] * 2)
        self.runs[workflow] = [dict(original, conclusion="failure")]
        self.assertEqual(self.read()[0].status, "failure")

    def test_unrelated_rules_can_skip(self):
        """界面提交只要求常驻任务，按路径跳过的规则不阻断出包。"""
        self.jobs[1].append(self.job(1, "offline-rules", 11, conclusion="skipped"))
        self.jobs[1].append(self.job(1, "duel-prediction", 12, conclusion="skipped"))
        self.assertEqual([item.name for item in self.read()], ["revgame-policy", "Unity 脚本编译"])

    def test_skipped_and_missing_jobs(self):
        """整体成功并不能跳过规定任务，缺任务和 skipped 都会阻断。"""
        self.jobs[1].pop()
        self.jobs[2][0]["conclusion"] = "skipped"
        results = {item.name: item.status for item in self.read()}
        self.assertEqual(results["revgame-policy"], "缺少任务结果")
        self.assertEqual(results["Unity 脚本编译"], "skipped")

    def test_merged_compile(self):
        """新提交只用规范工作流，编译失败、缺失或无依据跳过均拦截。"""
        del self.runs["revgame-gameci-personal-smoke.yml"]
        steps = [{"name": "判定业务与 Unity 编译输入", "conclusion": "success"}]
        self.jobs[1][0]["steps"] = steps
        self.assertEqual(self.read()[-1].status, "缺少任务结果")
        compile_job = self.job(1, "Unity 脚本编译", 13)
        self.jobs[1].append(compile_job)
        for status in ("success", "failure", "cancelled", "skipped"):
            compile_job["conclusion"] = status
            self.assertEqual(self.read()[-1].status, status)
        steps.append({"name": "Unity 编译输入未变化", "conclusion": "success"})
        self.assertEqual([result.status for result in self.read()], ["success", "success"])
        compile_job["conclusion"] = "failure"
        self.assertEqual(self.read()[-1].status, "failure")

    def test_partial_retries(self):
        """同一运行的重跑覆盖旧结论，同时保留同轮未重跑的成功任务。"""
        self.jobs[1].insert(0, self.job(1, "revgame-policy", 100, attempt=2, conclusion="failure"))
        self.assertEqual({item.name: item.status for item in self.read()}["revgame-policy"], "failure")
        self.jobs[1].insert(0, self.job(1, "revgame-policy", 101, attempt=3))
        self.assertEqual([item.status for item in self.read()], ["success"] * 2)
