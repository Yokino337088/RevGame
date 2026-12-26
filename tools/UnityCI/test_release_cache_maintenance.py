"""用合成的 Actions 缓存清单验证保护边界，不访问 GitHub 或删除缓存。"""

from datetime import datetime, timezone
import unittest
from unittest.mock import patch

import cache_maintenance as cache


# 固定时钟，明确区分最近使用与最近生成。
NOW = 1700000000
# 同一平台、环境和包型的工程 Bee 前缀。
PREFIX = "revgame-bee-v3-android-" + "a" * 64 + "-official-standard-"


def item(number, hours, access=None, prefix=PREFIX):
    """造一份占总额百分之五的历史条目。"""
    def date(age):
        """按距今小时数生成 UTC 回执时间。"""
        return datetime.fromtimestamp(NOW - age * 3600, timezone.utc).isoformat()

    return dict(id=number, key=prefix + f"{number:064x}-" + "b" * 64, version="v",
                ref="refs/heads/main", size_in_bytes=cache.LIMIT // 20,
                created_at=date(hours), last_accessed_at=date(hours if access is None else access))


class CacheMaintenanceTests(unittest.TestCase):
    """容量压力不允许跨版本、跨包型或跨分支清理。"""

    def test_import_generations(self):
        """旧代次可按容量回收，保护 v3、AB 和最新 Player 副本。"""
        env = "Linux-X64-android-" + "a" * 64 + "-" + "b" * 64 + "-"
        rows = [dict(item(i, i * 30), key=f"revgame-import-v4-{env}{i:016x}-" + "c" * 64 + "-" + "d" * 40)
                for i in range(1, 4)]
        rows.append(dict(item(4, 140), key="revgame-import-v3-" + env + "e" * 40 + "-" + "d" * 40))
        rows.append(dict(item(5, 160), key="revgame-import-v4-" + env + "a" * 16 + "-" + "c" * 64 + "-ab"))
        rows.append(dict(item(6, 1), key="other", size_in_bytes=cache.LIMIT * 65 // 100))
        self.assertEqual([row["id"] for row, _ in cache.plan(rows, NOW)], [3])

    def test_retired_only(self):
        """退役规则不能匹配仍可回退的导入缓存或其他分支。"""
        retired = dict(item(1, 2), key="revgame-bee-v2-import-revgame-import-v3-Linux-X64-android-old")
        rows = [retired, dict(retired, id=2, ref="refs/pull/9/merge"),
                dict(retired, id=3, key="revgame-import-v2-legacy")]
        self.assertEqual(cache.plan(rows, NOW, True), [(retired, "退役 Bee v2")])

    def test_normal_pressure(self):
        """85% 时保留最新两份，按访问时间清到 80% 就停。"""
        rows = [item(1, 50), item(2, 60), item(3, 70), item(4, 80)]
        ballast = dict(item(5, 90), key="unmanaged", size_in_bytes=cache.LIMIT * 65 // 100)
        self.assertEqual(cache.plan(rows, NOW), [])
        self.assertEqual([r["id"] for r, _ in cache.plan(rows + [ballast], NOW)], [4])

    def test_critical_pressure(self):
        """即使超限也保留最新、最近访问、六小时内以及其它包型唯一副本。"""
        rows = [item(1, 1), item(2, 3), item(3, 70, 2), item(4, 80, 4), item(5, 90),
                item(6, 90, prefix=PREFIX.replace("official", "test")),
                dict(item(7, 99), version="other"),
                dict(item(8, 99), key="revgame-editor-v1-test", size_in_bytes=cache.LIMIT)]
        self.assertEqual([r["id"] for r, _ in cache.plan(rows, NOW)], [5])

    def test_busy_guard(self):
        """正在出包时必须让行，维护任务不能被自己阻塞。"""
        with patch.object(cache, "request") as api:
            api.return_value = dict(total_count=1, workflow_runs=[dict(path=".github/workflows/revgame-cache-maintenance.yml")])
            self.assertFalse(cache.busy())
            api.return_value = dict(total_count=1, workflow_runs=[dict(path=".github/workflows/revgame-bundle-release.yml")])
            self.assertTrue(cache.busy())
