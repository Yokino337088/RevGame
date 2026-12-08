#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using System.Diagnostics;
using RevGame.Battle;
using RevGame.Board;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using RevGame.View;
using UnityEngine;
#if !UNITY_WEBGL || UNITY_EDITOR
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
#endif

namespace RevGame.Bootstrap
{
    /// <summary>开发态几何验收。沿正式入口核对边缘、段序和 CPU 用时，测量中不播放动画。</summary>
    internal static class CampaignGroundGeometryChecks
    {
        /// <summary>逐格比较普通区域、Boss 预警和命中，再测相同负载下的纯 CPU 位置选择。</summary>
        internal static object Run()
        {
            int regionCases = VerifyRegions();
            int bossCases = 0;
            int executedInBurst = 0;
            foreach (BossSkillKind kind in Enum.GetValues(typeof(BossSkillKind)))
            {
                if (kind < BossSkillKind.MeteorShower && !BossSkillCatalog.IsSpecial(kind))
                {
                    continue;
                }
                foreach (int origin in new[] { 0, 4, 8 })
                {
                    BossSkillInfo info = Fixture(kind, origin);
                    executedInBurst |= VerifyCoverage(info, warning: true);
                    bossCases++;
                    for (int index = 0; index < info.Count; index++)
                    {
                        executedInBurst |= VerifyCoverage(info.WithIndex(index), warning: false);
                        bossCases++;
                    }
                }
            }

            var region = new RegionPulseInfo(new BoardPos(2, 3), Balance.RegionSize, 1.5f, .05f);
            // 固定在棋盘中心。半径和段数来自发布的技能配置。
            BossSkillInfo cast = Fixture(BossSkillKind.FinalEdict, 4);
            BoardModel targets = CreateTargetFixture();
            int densityCases = VerifySquareDensity(targets);
            int columnCases = VerifyMaskColumns();
            return new Dictionary<string, object>
            {
                ["success"] = true, ["regionCases"] = regionCases, ["bossCases"] = bossCases,
                ["platform"] = UnityEngine.Application.platform.ToString(),
                ["nativeCompiled"] = executedInBurst == 1,
                ["regionCandidatesBefore"] = Consts.BoardSize * Consts.BoardSize,
                ["regionCandidatesAfter"] = SelectRegionBox(region).Count,
                ["regionUs"] = Compare(
                    new[] { "scan", "clip" },
                    new Func<int>[] { () => SelectRegionScan(region).Sum, () => SelectRegionBox(region).Sum }),
                ["impactUs"] = CompareBoss(cast, warning: false, consumers: 2),
                ["warningUs"] = CompareBoss(cast, warning: true, consumers: 1),
                ["densityCases"] = densityCases,
                ["columnCases"] = columnCases,
                ["targetPlayers"] = 24,
                ["bombardDensityUs"] = Compare(new[] { "scanEachOrigin", "rectangleDifference" },
                    new Func<int>[] { () => TargetDensitySum(targets, 1, 2, false), () => TargetDensitySum(targets, 1, 2, true) }),
                ["blinkDensityUs"] = Compare(new[] { "scanEachOrigin", "rectangleDifference" },
                    new Func<int>[] { () => TargetDensitySum(targets, 3, 2, false), () => TargetDensitySum(targets, 3, 2, true) }),
                ["tilePositionUs"] = CompareTilePositions(BossTileCoverageBuilder.Capture(cast, true))
            };
        }

        /// <summary>同一 9×9 固定边角/中心输入含大体型、隐藏棋子和敌棋，模拟中不会消耗或移动它们。</summary>
        private static BoardModel CreateTargetFixture()
        {
            var board = new BoardModel(Consts.BoardSize);
            PieceDef definition = PieceCatalog.Get(PieceKind.Archer, StarTier.One);
            int id = 0;
            for (int i = 0; i < 3; i++)
            {
                var position = new BoardPos(i * 3, i * 3);
                if (!board.Place(new Piece(++id, definition, GameSide.Player, size: 2), position))
                {
                    throw new InvalidOperationException("多格寻靶测试阵容未完成");
                }
            }
            for (int i = 0; i < Consts.BoardSize * Consts.BoardSize && id < 24; i++)
            {
                BoardPos position = BoardPos.FromIndex((i * 17) % 81, Consts.BoardSize);
                if (board.GetPiece(position) == null && position != new BoardPos(8, 0))
                {
                    var piece = new Piece(++id, definition, GameSide.Player, size: 1);
                    piece.BossHidden = id % 7 == 0;
                    if (!board.Place(piece, position))
                    {
                        throw new InvalidOperationException("单格寻靶测试阵容未完成");
                    }
                }
            }
            if (id != 24 || !board.Place(new Piece(++id, definition, GameSide.Enemy, size: 1), new BoardPos(8, 0)))
            {
                throw new InvalidOperationException("寻靶测试需要完整的双方阵容");
            }
            return board;
        }

        /// <summary>按身体宽度、半径和所有棋盘边缘逐格对照旧的逐目标距离，防止漏掉跨格或误算隐藏目标。</summary>
        private static int VerifySquareDensity(BoardModel board)
        {
            int cases = 0;
            var targets = new List<Piece>(81);
            for (int size = 1; size <= 3; size++)
            {
                for (int radius = 0; radius <= 4; radius++)
                {
                    int[] counts = BossTactics.BuildSquareDensity(board, size, radius);
                    for (int y = 0; y <= board.Size - size; y++)
                    {
                        for (int x = 0; x <= board.Size - size; x++)
                        {
                            BossTactics.CollectInSquare(board, new BoardPos(x, y), size, radius, targets);
                            if (targets.Count != counts[y * (board.Size + 1) + x])
                            {
                                throw new InvalidOperationException("Boss 差分寻靶漏算或重复计算了棋子");
                            }
                            cases++;
                        }
                    }
                }
            }
            return cases;
        }

        /// <summary>计算整个合法左下格空间的带位置权重校验和，两路同输入、同等输出。</summary>
        private static int TargetDensitySum(BoardModel board, int size, int radius, bool useDifference)
        {
            int[] counts = useDifference ? BossTactics.BuildSquareDensity(board, size, radius) : null;
            int sum = 0;
            for (int y = 0; y <= board.Size - size; y++)
            {
                for (int x = 0; x <= board.Size - size; x++)
                {
                    int count;
                    if (counts == null)
                    {
                        // 旧路线为每个候选重扫名单。借用生产旧缓冲，不给基线加分配开销。
                        var victims = board.Tactics.BossVictims;
                        BossTactics.CollectInSquare(board, new BoardPos(x, y), size, radius, victims);
                        count = victims.Count;
                    }
                    else
                    {
                        count = counts[y * (board.Size + 1) + x];
                    }
                    sum += count * (y * board.Size + x + 1);
                }
            }
            return sum;
        }

        /// <summary>遍历九列的全部位图，检查列顺序、重复和未消费的残留位。</summary>
        private static int VerifyMaskColumns()
        {
            int cases = 1 << Consts.BoardSize;
            for (int mask = 0; mask < cases; mask++)
            {
                int bits = mask;
                for (int x = 0; x < Consts.BoardSize; x++)
                {
                    if ((mask & (1 << x)) != 0 && (bits == 0 || BossTileCoverage.TakeFirstColumn(ref bits) != x))
                    {
                        throw new InvalidOperationException("Boss 网格的实际命中列顺序变化");
                    }
                }
                if (bits != 0)
                {
                    throw new InvalidOperationException("Boss 网格留下未消费的命中列");
                }
            }
            return cases;
        }

        /// <summary>在同一个真实 Transform 上比较逐格逆变换与每批一次矩阵，既核对坐标也测同步工作。</summary>
        private static object CompareTilePositions(BossTileCoverage mask)
        {
            var host = new GameObject("Boss tile position check") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                Transform transform = host.transform;
                transform.SetPositionAndRotation(new Vector3(3f, 2f, -1f), Quaternion.Euler(0f, 0f, 90f));
                transform.localScale = new Vector3(1.5f, .5f, 1f);
                Matrix4x4 matrix = transform.worldToLocalMatrix;
                for (int y = 0; y < Consts.BoardSize; y++)
                {
                    for (int x = 0; x < Consts.BoardSize; x++)
                    {
                        var world = new Vector3(x, y, 0);
                        if ((transform.InverseTransformPoint(world) - matrix.MultiplyPoint3x4(world)).sqrMagnitude > 1e-9f)
                        {
                            throw new InvalidOperationException("Boss 格面批矩阵坐标与逐格变换不同");
                        }
                    }
                }
                return Compare(new[] { "perTileTransform", "batchMatrix" },
                    new Func<int>[] { () => TilePositionSum(mask, transform, false), () => TilePositionSum(mask, transform, true) });
            }
            finally
            {
                UnityEngine.Object.Destroy(host);
            }
        }

        /// <summary>消费同一覆盖结果，按原来的行列顺序计算代表性顶点的局部坐标校验和。</summary>
        private static int TilePositionSum(BossTileCoverage mask, Transform transform, bool useMatrix)
        {
            int sum = 0;
            Matrix4x4 matrix = useMatrix ? transform.worldToLocalMatrix : default;
            for (int y = 0; y < Consts.BoardSize; y++)
            {
                int row = mask.Row(y);
                if (useMatrix)
                {
                    while (row != 0)
                    {
                        int column = BossTileCoverage.TakeFirstColumn(ref row);
                        var point = matrix.MultiplyPoint3x4(new Vector3(column, y, 0));
                        sum += Mathf.RoundToInt((point.x + point.y) * 64);
                    }
                    continue;
                }
                if (row == 0)
                {
                    continue;
                }
                for (int x = 0; x < Consts.BoardSize; x++)
                {
                    if ((row & (1 << x)) != 0)
                    {
                        var point = transform.InverseTransformPoint(new Vector3(x, y, 0));
                        sum += Mathf.RoundToInt((point.x + point.y) * 64);
                    }
                }
            }
            return sum;
        }

        /// <summary>检查正常、跨边界和空区域的实际入队路径，按格核对是否入选与原传播序号。</summary>
        private static int VerifyRegions()
        {
            int cases = 0;
            for (int y = -4; y <= Consts.BoardSize + 1; y++)
            {
                for (int x = -4; x <= Consts.BoardSize + 1; x++)
                {
                    foreach (int size in new[] { 0, 1, 4, 9, 12 })
                    {
                        var info = new RegionPulseInfo(new BoardPos(x, y), size, 1.5f, .05f);
                        var area = BoardView.RegionWarningArea(info);
                        for (int row = 0; row < Consts.BoardSize; row++)
                        {
                            for (int col = 0; col < Consts.BoardSize; col++)
                            {
                                int oldIndex = info.CellIndex(new BoardPos(col, row));
                                bool visible = col >= area.xMin && col < area.xMax && row >= area.yMin && row < area.yMax;
                                if (visible != (oldIndex >= 0) || (visible && oldIndex != (row - y) * size + col - x))
                                {
                                    throw new InvalidOperationException("远征区域裁边或传播序号与原实现不同");
                                }
                            }
                        }
                        cases++;
                    }
                }
            }
            return cases;
        }

        /// <summary>取真实配置半径和段数，在边缘、中心与对角线生成可重复的施法快照。</summary>
        private static BossSkillInfo Fixture(BossSkillKind kind, int origin)
        {
            BossSkillDef def = BossSkillCatalog.Get(kind);
            var center = new BoardPos(origin, origin);
            return new BossSkillInfo(1, kind, center, origin == 8 ? 1 : 2, center,
                new BoardPos(8 - origin, origin), new BoardPos(origin, 8 - origin),
                def.Radius, def.Windup, 0, def.Count, false);
        }

        /// <summary>读取实际覆盖位并与原三套公式逐格核对，返回是否真的调用了 Burst 机器码。</summary>
        private static int VerifyCoverage(BossSkillInfo info, bool warning)
        {
            var query = new BossTileCoverageBuilder.Query(info, warning);
            BossTileCoverage cs = BossTileCoverageBuilder.Build(query);
#if UNITY_WEBGL && !UNITY_EDITOR
            BossTileCoverage native = cs;
            const int compiled = 0;
#else
            BossTileCoverageBuilder.BuildNative(query, out BossTileCoverage native, out int compiled);
#endif
            var plan = new BossSkillPlan { Kind = info.Kind, A = info.A, B = info.B, C = info.C };
            int cells = Consts.BoardSize * Consts.BoardSize;
            for (int slot = 0; slot < cells; slot++)
            {
                BoardPos cell = BoardPos.FromIndex(slot, Consts.BoardSize);
                bool expected = LegacyContains(info, plan, warning, query.Shape, cell);
                if (cs.Contains(cell) != expected || native.Contains(cell) != expected)
                {
                    throw new InvalidOperationException($"Boss {info.Kind} 预警={warning} 第 {info.Index} 段坐标 {cell} 与原覆盖不同");
                }
            }
            return compiled;
        }

        /// <summary>旧路径遍历整盘并根据正式事件公式保留区域格，每格的延迟序号参与校验和。</summary>
        private static (int Count, int Sum) SelectRegionScan(RegionPulseInfo info)
        {
            int count = 0, sum = 0;
            for (int y = 0; y < Consts.BoardSize; y++)
            {
                for (int x = 0; x < Consts.BoardSize; x++)
                {
                    int index = info.CellIndex(new BoardPos(x, y));
                    if (index >= 0)
                    {
                        count++;
                        sum += index + 1;
                    }
                }
            }
            return (count, sum);
        }

        /// <summary>新路径复用生产裁边后只遍历矩形，在循环里直接取原相位序号。</summary>
        private static (int Count, int Sum) SelectRegionBox(RegionPulseInfo info)
        {
            int count = 0, sum = 0;
            var area = BoardView.RegionWarningArea(info);
            for (int y = area.yMin; y < area.yMax; y++)
            {
                for (int x = area.xMin; x < area.xMax; x++)
                {
                    count++;
                    sum += (y - info.Origin.Y) * info.Size + x - info.Origin.X + 1;
                }
            }
            return (count, sum);
        }

        /// <summary>保留改动前的逐格逐段基线，按同样的格编号汇总，用于校验和计时。</summary>
        private static int ReadLegacy(BossSkillInfo info, bool warning)
        {
            BossTileCoverageBuilder.Geometry shape = BossSkillCatalog.IsExpanded(info.Kind)
                ? BossTileCoverageBuilder.Geometry.Expanded
                : BossSkillCatalog.IsSpecial(info.Kind) ? BossTileCoverageBuilder.Geometry.Exclusive : BossTileCoverageBuilder.Geometry.Pattern;
            var plan = new BossSkillPlan { Kind = info.Kind, A = info.A, B = info.B, C = info.C };
            int sum = 0;
            for (int y = 0; y < Consts.BoardSize; y++)
            {
                for (int x = 0; x < Consts.BoardSize; x++)
                {
                    if (LegacyContains(info, plan, warning, shape, new BoardPos(x, y)))
                    {
                        sum += y * Consts.BoardSize + x + 1;
                    }
                }
            }
            return sum;
        }

        /// <summary>按旧逻辑对某一格逐段判断，命中第一段即结束。</summary>
        private static bool LegacyContains(BossSkillInfo info, BossSkillPlan plan, bool warning, BossTileCoverageBuilder.Geometry shape, BoardPos cell)
        {
            int first = warning ? 0 : info.Index;
            int end = warning ? info.Count : info.Index + 1;
            for (int index = first; index < end; index++)
            {
                bool affected = shape == BossTileCoverageBuilder.Geometry.Expanded
                    ? BossExpandedGeometry.Contains(info.Kind, info.A, info.B, info.C, info.Radius, index, cell)
                    : shape == BossTileCoverageBuilder.Geometry.Exclusive
                        ? BossExclusiveGeometry.Contains(info.Kind, info.A, info.B, info.C, info.Radius, index, cell)
                        : BossPatternGeometry.Contains(info.Kind, info.Origin, info.OriginSize, plan, info.Radius, index, cell);
                if (affected)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>同一批输入只比较设备可执行的路径。命中模拟两个消费者，预警模拟一个。</summary>
        private static object CompareBoss(BossSkillInfo cast, bool warning, int consumers)
        {
            // 每次都从同一份施法快照开始。旧路径为两个消费者重复准备参数，新路径只准备一次。
            var names = new List<string> { warning ? "singleScan" : "doubleScan", "sharedCSharp" };
            var paths = new List<Func<int>>
            {
                () => warning ? ReadLegacy(cast, true) : ReadLegacy(cast, false) + ReadLegacy(cast, false),
                () => ReadHits(BossTileCoverageBuilder.Build(new BossTileCoverageBuilder.Query(cast, warning)), consumers)
            };
#if UNITY_WEBGL && !UNITY_EDITOR
            return Compare(names.ToArray(), paths.ToArray());
#else
            names.Add("sharedBurst");
            paths.Add(() => ReadNative(new BossTileCoverageBuilder.Query(cast, warning), consumers));
            if (!BurstCompiler.IsEnabled || JobsUtility.JobWorkerCount < 2)
            {
                return Compare(names.ToArray(), paths.ToArray());
            }

            var rows = new NativeArray<int>(Consts.BoardSize, Allocator.TempJob);
            try
            {
                names.Add("rowJobs");
                paths.Add(() => ReadJobs(new BossTileCoverageBuilder.Query(cast, warning), rows, consumers));
                return Compare(names.ToArray(), paths.ToArray());
            }
            finally
            {
                rows.Dispose();
            }
#endif
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        /// <summary>原生直达路线从相同只读参数生成覆盖，再按有效格读取结果。</summary>
        private static int ReadNative(BossTileCoverageBuilder.Query query, int consumers = 1)
        {
            BossTileCoverageBuilder.BuildNative(query, out BossTileCoverage mask, out _);
            return ReadHits(mask, consumers);
        }

        /// <summary>对照行作业的调度、等待和打包，输出仍用同一套编号核对。</summary>
        private static int ReadJobs(BossTileCoverageBuilder.Query query, NativeArray<int> rows, int consumers = 1)
        {
            var job = new CoverageRowsJob { Query = query, Rows = rows };
            job.Schedule(Consts.BoardSize, 1).Complete();
            ulong lower = 0, upper = 0;
            for (int y = 0; y < Consts.BoardSize; y++)
            {
                BossTileCoverage.PackRow(y, rows[y], ref lower, ref upper);
            }
            return ReadHits(new BossTileCoverage(lower, upper), consumers);
        }
#endif

        /// <summary>按相同行序读取网格覆盖，返回和旧扫描一致的校验和。</summary>
        private static int ReadHits(BossTileCoverage mask, int consumers = 1)
        {
            int sum = 0;
            for (int consumer = 0; consumer < consumers; consumer++)
            {
                for (int y = 0; y < Consts.BoardSize; y++)
                {
                    int row = mask.Row(y);
                    for (int x = 0; x < Consts.BoardSize; x++)
                    {
                        if ((row & (1 << x)) != 0)
                        {
                            sum += y * Consts.BoardSize + x + 1;
                        }
                    }
                }
            }
            return sum;
        }

        /// <summary>同口径预热和轮换采样，输出每次纯计算的中位数及最慢组。</summary>
        private static object Compare(string[] names, Func<int>[] paths)
        {
            const int rounds = 9;
            const int repeat = 128;
            var times = new double[paths.Length][];
            int expected = paths[0]();
            for (int variant = 0; variant < paths.Length; variant++)
            {
                times[variant] = new double[rounds];
                for (int i = 0; i < 24; i++)
                {
                    if (paths[variant]() != expected)
                    {
                        throw new InvalidOperationException("新旧格面路径的性能样本内容不一致");
                    }
                }
            }
            for (int round = 0; round < rounds; round++)
            {
                for (int offset = 0; offset < paths.Length; offset++)
                {
                    int variant = (round + offset) % paths.Length;
                    int observed = 0;
                    long start = Stopwatch.GetTimestamp();
                    for (int i = 0; i < repeat; i++)
                    {
                        observed += paths[variant]();
                    }
                    long ticks = Stopwatch.GetTimestamp() - start;
                    if (observed != expected * repeat)
                    {
                        throw new InvalidOperationException("同一批输入的覆盖结果发生变化");
                    }
                    times[variant][round] = ticks * 1000000d / (Stopwatch.Frequency * (double)repeat);
                }
            }
            var result = new Dictionary<string, object>();
            for (int i = 0; i < times.Length; i++)
            {
                Array.Sort(times[i]);
                result[names[i]] = new Dictionary<string, object>
                {
                    ["p50"] = times[i][rounds / 2], ["maxGroup"] = times[i][rounds - 1]
                };
            }
            return result;
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        /// <summary>诊断专用。每个行任务只写本行，测完随夹具释放数组。</summary>
        [BurstCompile(CompileSynchronously = true)]
        private struct CoverageRowsJob : IJobParallelFor
        {
            /// <summary>无对象引用的几何查询参数，由所有行共同读取。</summary>
            internal BossTileCoverageBuilder.Query Query;
            /// <summary>每行唯一的输出下标，不需要放宽并行下标检查。</summary>
            [WriteOnly] internal NativeArray<int> Rows;

            /// <summary>将自己负责的一整行写入对应下标。</summary>
            public void Execute(int y)
            {
                Rows[y] = BossTileCoverageBuilder.BuildRow(Query, y);
            }
        }
#endif
    }
}
#endif
