using System;
using System.Collections.Generic;
using UnityEngine;

namespace RevGame.Endless
{
    /// <summary>
    /// 无尽专用轻量ECS世界，不参与六章BattleService。
    /// World保存实体组件和空间桶；EndlessService按固定顺序执行出生、移动、攻击、技能与回收。
    /// 不使用反射、第三方ECS、线程或Unity DOTS；Revolution仍管理流程、资源和域生命周期。
    /// </summary>
    public sealed class EndlessEcsWorld
    {
        // 棋盘外出生口在-3/11，纵深队列可能更远；空间桶覆盖[-32,32)，桶宽一格，是几何结构。
        private const int GridSide = 64, GridOrigin = -32;
        /// <summary>保存敌群，供无尽对局读取。</summary>
        public readonly EndlessHordeComponents Horde;
        /// <summary>保存场上角色，供无尽对局读取。</summary>
        public readonly EndlessActorComponents Actors = new EndlessActorComponents();
        /// <summary>每桶链表头与每实体下一项，重建不分配；坐标越界实体走保守补扫，不漏命中。</summary>
        private readonly int[] _heads = new int[GridSide * GridSide];
        /// <summary>上次重建写过的桶编号。每桶只登记一次，长度上限为敌容量与桶数的较小值。</summary>
        private readonly int[] _usedCells;
        /// <summary>上次查找后仍持有链表头的桶数。下次重建先清这些头再登记本步的占桶。</summary>
        private int _usedCellCount;
        /// <summary>保存下一个的一组值，由无尽对局按索引使用。</summary>
        private readonly int[] _next;
        /// <summary>保存棋盘外场的一组值，由无尽对局按索引使用。</summary>
        private readonly int[] _outside;
        /// <summary>保存棋盘外场数量，供无尽对局读取。</summary>
        private int _outsideCount;
        /// <summary>索引是否反映本步全部移动/出生；HP变化无需重建，命中时仍实时校验IsAlive。</summary>
        private bool _spatialReady;
        /// <summary>保存空间索引版本，供无尽对局读取。</summary>
        private int _spatialVersion = -1;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>移动、战斗、死亡提交三段的累计 Stopwatch 刻度。只在开发包保存。</summary>
        private readonly long[] _stageTicks = new long[3];
        /// <summary>三段各自观察到的单步最长刻度，峰值可能来自不同模拟步。</summary>
        private readonly long[] _stagePeakTicks = new long[3];
        /// <summary>完整经过三个阶段的逻辑步数。不含暂停、布阵和计时前的业务。</summary>
        private int _timedSteps;
        /// <summary>本局各次重建实际清掉的旧桶头总数，用于和固定清全表的方式对照。</summary>
        private long _clearedBucketHeads;
#endif
        /// <summary>读取当前候选检查，由所属对象在状态变化时更新。</summary>
        public long CandidateChecks
        {
            get;
            private set;
        }
        /// <summary>读取当前空间构建，由所属对象在状态变化时更新。</summary>
        public long SpatialBuilds
        {
            get;
            private set;
        }
        /// <summary>用给定的容量建立无尽模式 ECS 世界的初始状态。</summary>
        public EndlessEcsWorld(int capacity)
        {
            Horde = new EndlessHordeComponents(capacity);
            _next = new int[capacity];
            _outside = new int[capacity];
            Array.Fill(_heads, -1);
            _usedCells = new int[Math.Min(capacity, _heads.Length)];
        }
        /// <summary>移动系统结束或生成实体后调用。一次下一次查询重建，共享只读索引，不共享查询结果。</summary>
        public void InvalidateSpatial()
        {
            _spatialReady = false;
        }
        /// <summary>由无尽固定步驱动。保持既有提交顺序，开发包额外记录三个阶段的时间。</summary>
        public void Simulate(EndlessService service, float step)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            EndlessEcsSystems.Movement(service, step);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            began = RecordStage(0, began);
#endif
            EndlessEcsSystems.Combat(service, step);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            began = RecordStage(1, began);
#endif
            EndlessEcsSystems.Death(service);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            RecordStage(2, began);
            _timedSteps++;
#endif
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>结束一个阶段并交出同一个时间戳，阶段的耗时不会重叠。</summary>
        private long RecordStage(int stage, long began)
        {
            long end = System.Diagnostics.Stopwatch.GetTimestamp();
            long elapsed = end - began;
            _stageTicks[stage] += elapsed;
            _stagePeakTicks[stage] = Math.Max(_stagePeakTicks[stage], elapsed);
            return end;
        }

        /// <summary>把本局累计刻度换算为毫秒。查询在采样窗外执行，单个峰值对应各自的阶段。</summary>
        public object SimulationTiming()
        {
            double millisecondsPerTick = 1000d / System.Diagnostics.Stopwatch.Frequency;
            return new Dictionary<string, object>
            {
                ["steps"] = _timedSteps,
                ["movementTotalMs"] = _stageTicks[0] * millisecondsPerTick,
                ["combatTotalMs"] = _stageTicks[1] * millisecondsPerTick,
                ["deathTotalMs"] = _stageTicks[2] * millisecondsPerTick,
                ["movementMaxMs"] = _stagePeakTicks[0] * millisecondsPerTick,
                ["combatMaxMs"] = _stagePeakTicks[1] * millisecondsPerTick,
                ["deathMaxMs"] = _stagePeakTicks[2] * millisecondsPerTick,
                ["clearedBucketHeads"] = _clearedBucketHeads,
                ["fullClearEquivalentHeads"] = SpatialBuilds * _heads.Length
            };
        }
#endif
        /// <summary>构造空间。</summary>
        private void BuildSpatial()
        {
            if (_spatialReady && _spatialVersion == Horde.SpatialVersion)
            {
                return;
            }
            // 清掉上次使用的链表头。原先是每次处理 4096 个格头，即使敌人只挤在外围几个桶。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _clearedBucketHeads += _usedCellCount;
#endif
            for (int i = 0; i < _usedCellCount; i++)
            {
                _heads[_usedCells[i]] = -1;
            }
            _usedCellCount = 0;
            _outsideCount = 0;
            int count = Horde.ActiveCount;
            for (int cursor = 0; cursor < count; cursor++)
            {
                int slot = Horde.ActiveSlot(cursor);
                if (!Horde.IsAlive(slot))
                {
                    continue;
                }
                Vector2 position = Horde.Positions[slot];
                int x = Mathf.FloorToInt(position.x) - GridOrigin;
                int y = Mathf.FloorToInt(position.y) - GridOrigin;
                if (x < 0 || x >= GridSide || y < 0 || y >= GridSide)
                {
                    // 超出空间索引窗口的存活敌人留在外场列表，碰到外侧攻击时还能按实际坐标过滤。
                    _outside[_outsideCount++] = slot;
                    continue;
                }
                int cell = y * GridSide + x;
                int head = _heads[cell];
                if (head < 0)
                {
                    // 本次重建首次触桶。后续实体只链接到原头，不重复登记这个桶。
                    _usedCells[_usedCellCount++] = cell;
                }
                _next[slot] = head;
                _heads[cell] = slot;
            }
            _spatialReady = true;
            _spatialVersion = Horde.SpatialVersion;
            SpatialBuilds++;
        }
        /// <summary>
        /// 取矩形候选写入调用方独立缓冲，按原槽顺序排序保持并列与伤害流水。
        /// 调用方再判圆/射线/炮架；嵌套爆炸须另一个缓冲，不能覆盖外层遍历。
        /// </summary>
        public void Query(float x0, float y0, float x1, float y1, List<int> result)
        {
            Collect(x0, y0, x1, y1, result);
            // 恢复原始槽位顺序，让同距离选目标与逐次结算的顺序不被分桶改变。
            // 空集合和单目标已有序。Mono 的默认比较路径会临时创建比较委托，复用同一个升序比较。
            if (result.Count > 1)
            {
                result.Sort(CompareSlots);
            }
        }

        /// <summary>单目标查询只收集有效槽，调用方必须显式处理平局。逐次伤害和随机下标仍使用有序 Query。</summary>
        internal void Collect(float x0, float y0, float x1, float y1, List<int> result)
        {
            result.Clear();
            BuildSpatial();
            int left = Mathf.Clamp(Mathf.FloorToInt(x0) - GridOrigin, 0, GridSide - 1);
            int right = Mathf.Clamp(Mathf.FloorToInt(x1) - GridOrigin, 0, GridSide - 1);
            int bottom = Mathf.Clamp(Mathf.FloorToInt(y0) - GridOrigin, 0, GridSide - 1);
            int top = Mathf.Clamp(Mathf.FloorToInt(y1) - GridOrigin, 0, GridSide - 1);
            for (int y = bottom; y <= top; y++)
            {
                for (int x = left; x <= right; x++)
                {
                    for (int slot = _heads[y * GridSide + x]; slot >= 0; slot = _next[slot])
                    {
                        AddCandidate(slot, x0, y0, x1, y1, result);
                    }
                }
            }
            // 格内扫描结束后还需要精确筛查外场槽，跨越索引窗口的攻击也能找到目标。
            for (int i = 0; i < _outsideCount; i++)
            {
                AddCandidate(_outside[i], x0, y0, x1, y1, result);
            }
        }

        /// <summary>雷链在开区间内取最近的未命中目标，同距保留原升序中的较小槽。借用调用者缓冲，不保留任何引用。</summary>
        public int Nearest(Vector2 center, float radius, List<int> scratch, int[] excluded, int count)
        {
            Collect(center.x - radius, center.y - radius, center.x + radius, center.y + radius, scratch);
            float nearest = radius * radius;
            int best = -1;
            for (int cursor = 0; cursor < scratch.Count; cursor++)
            {
                int slot = scratch[cursor];
                float distance = (Horde.Positions[slot] - center).sqrMagnitude;
                if (distance > nearest || (distance == nearest && (best < 0 || slot >= best)))
                {
                    continue;
                }
                int n = 0;
                while (n < count && excluded[n] != slot)
                {
                    n++;
                }
                if (n == count)
                {
                    nearest = distance;
                    best = slot;
                }
            }
            return best;
        }

        /// <summary>只比较槽位，不访问战斗状态；嵌套查询也能安全共用。</summary>
        private static readonly Comparison<int> CompareSlots = (left, right) => left.CompareTo(right);
        /// <summary>添加候选。</summary>
        private void AddCandidate(int slot, float x0, float y0, float x1, float y1, List<int> result)
        {
            CandidateChecks++;
            Vector2 p = Horde.Positions[slot];
            if (Horde.IsAlive(slot) && p.x >= x0 && p.x <= x1 && p.y >= y0 && p.y <= y1)
            {
                result.Add(slot);
            }
        }
    }
}
