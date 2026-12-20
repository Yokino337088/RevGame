#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using RevGame.Endless;
using RevGame.Pvp;
using RevGame.Services;
using Revolution;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace RevGame.Bootstrap
{
    /// <summary>编辑器专用的固定输入局部计时。每组只测生产函数，不把组装、排序样本和输出算进去。</summary>
    internal static class CpuWorkSamples
    {
        /// <summary>只允许隔离环境使用。每次新建试盘和敌潮，返回后不再持有任何对局对象。</summary>
        internal static object Measure()
        {
            if (!RevServices.GetRequired<StoryProgress>().IsIsolated)
            {
                throw new RevGMUsageException("请在隔离会话执行");
            }
            var world = new EndlessEcsWorld(1024);
            for (int i = 0; i < 1024; i++)
            {
                world.Horde[i] = new EndlessHorde { active = true, hp = 10, id = i + 1, x = i % 32 * .5f, y = i / 32 * .5f };
            }
            var slots = new List<int>(256);
            var board = GoCore.CreateMatch(15);
            board.TryPlay(4, 4, out _);
            var hints = new GoHint[3];
            // 轮换 16 个攻击起点，保持与弹射相同的严格半径和同距顺序。
            int Nearest()
            {
                int signature = 0;
                for (int i = 0; i < 16; i++)
                {
                    var center = new Vector2(4.25f + i % 4, 4.25f + i / 4);
                    int best = world.Nearest(center, 3, slots, Array.Empty<int>(), 0);
                    signature = unchecked(signature * 31 + best);
                }
                return signature;
            }
            // 覆盖候选数量、顺序、位置和分数，结果签名用于跨版核对。
            int Hints()
            {
                int count = board.GetHints(board.Turn, hints);
                int value = count;
                for (int i = 0; i < count; i++)
                {
                    value = unchecked(value * 1031 + hints[i].Score * 81 + hints[i].X + 9 * hints[i].Y);
                }
                return value;
            }
            return new Dictionary<string, object>
            {
                ["move"] = Sample(BattleService.CreateCpuQuery(false)),
                ["formation"] = Sample(BattleService.CreateCpuQuery(true)),
                ["nearest16"] = Sample(Nearest),
                ["hints"] = Sample(Hints)
            };
        }

        /// <summary>先预热四次，再量三十一笔。每笔都要返回同样的输出，耗时取中位数和最近秩 P95。</summary>
        private static object Sample(Func<int> query)
        {
            int expected = query();
            for (int i = 0; i < 3; i++)
            {
                query();
            }
            var times = new double[31];
            // 某些 Mono 版本计数恒为零。窗外用已知分配校准；无有效读数时明确返回 -1。
            long probe = GC.GetAllocatedBytesForCurrentThread();
            var sentinel = new byte[256];
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            bool valid = allocated - probe >= sentinel.Length;
            GC.KeepAlive(sentinel);
            for (int i = 0; i < times.Length; i++)
            {
                long start = Stopwatch.GetTimestamp();
                int actual = query();
                times[i] = (Stopwatch.GetTimestamp() - start) * 1000000d / Stopwatch.Frequency;
                if (actual != expected)
                {
                    throw new InvalidOperationException("固定输入重复查询结果发生变化");
                }
            }
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Array.Sort(times);
            return new Dictionary<string, object>
            {
                ["n"] = times.Length, ["signature"] = expected, ["p50us"] = times[15], ["p95us"] = times[29],
                ["bytesPerCall"] = valid ? allocated / times.Length : -1
            };
        }
    }
}
#endif
