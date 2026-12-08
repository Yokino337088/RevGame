using RevGame.Battle;
using RevGame.Core;
using RevGame.Data;
#if !UNITY_WEBGL || UNITY_EDITOR
using Unity.Burst;
#endif

namespace RevGame.View
{
    /// <summary>一次 Boss 表现的覆盖快照。每格占一位，按值传给棋盘波浪和异步池回调。</summary>
    internal readonly struct BossTileCoverage
    {
        /// <summary>每个 64 位整数能完整容纳的行数。按整行分段，读取时不需要拼接两个整数。</summary>
        private const int RowsPerWord = 64 / Consts.BoardSize;
        /// <summary>读取单行时只保留棋盘宽度以内的位。</summary>
        private const int RowBits = (1 << Consts.BoardSize) - 1;
        /// <summary>从第 0 行开始的覆盖位。</summary>
        private readonly ulong _lower;
        /// <summary>从第七行开始的覆盖位。</summary>
        private readonly ulong _upper;

        /// <summary>接收已经按行打包的两个数。快照不会引用任何棋子或资源租约。</summary>
        internal BossTileCoverage(ulong lower, ulong upper)
        {
            _lower = lower;
            _upper = upper;
        }

        /// <summary>两个分段都无命中时直接跳过网格准备。</summary>
        internal bool IsEmpty => (_lower | _upper) == 0;

        /// <summary>移除非零行的最左命中位并返回列号。输入最多九列，调用者在零行上跳过此方法。</summary>
        internal static int TakeFirstColumn(ref int row)
        {
            // 二进制补码分离最低位，移除后其余列仍按从左到右的顺序读取。
            int first = row & -row;
            row ^= first;
            if (first == 256)
            {
                return 8;
            }
            int column = 0;
            if (first >= 16)
            {
                first >>= 4;
                column += 4;
            }
            if (first >= 4)
            {
                first >>= 2;
                column += 2;
            }
            return column + (first >> 1);
        }

        /// <summary>取得有效棋盘行的覆盖位，最低位对应本行第 0 列。</summary>
        internal int Row(int y)
        {
            ulong word = y < RowsPerWord ? _lower : _upper;
            int row = y < RowsPerWord ? y : y - RowsPerWord;
            return (int)(word >> (row * Consts.BoardSize)) & RowBits;
        }

        /// <summary>查询一个有效棋盘坐标，供棋格波浪复用同一段命中的结果。</summary>
        internal bool Contains(BoardPos cell)
        {
            return (Row(cell.Y) & (1 << cell.X)) != 0;
        }

        /// <summary>把一行算好的范围装入本次快照的局部整数，调用者从两份零值开始。</summary>
        internal static void PackRow(int y, int row, ref ulong lower, ref ulong upper)
        {
            if (y < RowsPerWord)
            {
                lower |= (ulong)row << (y * Consts.BoardSize);
            }
            else
            {
                upper |= (ulong)row << ((y - RowsPerWord) * Consts.BoardSize);
            }
        }
    }

    /// <summary>只计算既有技能公式的覆盖结果。主线程负责读取配置，数值计算不访问棋盘或 Unity 对象。</summary>
#if !UNITY_WEBGL || UNITY_EDITOR
    [BurstCompile]
#endif
    internal static class BossTileCoverageBuilder
    {
        /// <summary>进数值循环前选定的规则几何入口。</summary>
        internal enum Geometry
        {
            /// <summary>普通扩展招式的棋盘图案。</summary>
            Pattern,
            /// <summary>使用专属几何的章节技能。</summary>
            Exclusive,
            /// <summary>使用新增几何入口的招式。</summary>
            Expanded
        }

        /// <summary>单次快照所需的整数数据。构造在主线程，计算时可被 Burst 与普通 C# 共用。</summary>
        internal readonly struct Query
        {
            /// <summary>沿原规则选择的几何分支。</summary>
            internal readonly Geometry Shape;
            /// <summary>用于选择原覆盖公式的技能种类。</summary>
            internal readonly BossSkillKind Kind;
            /// <summary>施放时的 Boss 左下格。</summary>
            internal readonly BoardPos Origin;
            /// <summary>施放时的 Boss 身体边长，单位为棋格。</summary>
            internal readonly int OriginSize;
            /// <summary>原公式使用的目标点 A。</summary>
            internal readonly BoardPos A;
            /// <summary>原公式使用的目标点 B。</summary>
            internal readonly BoardPos B;
            /// <summary>原公式使用的目标点 C。</summary>
            internal readonly BoardPos C;
            /// <summary>快照中的覆盖半径，单位为棋格。</summary>
            internal readonly int Radius;
            /// <summary>参与本次覆盖的第一段编号。</summary>
            internal readonly int First;
            /// <summary>覆盖段的上界。预警取全部段的并集，命中只取一段。</summary>
            internal readonly int End;

            /// <summary>把需要的施法数据和规则选择从主线程快照复制进值类型。</summary>
            internal Query(BossSkillInfo info, bool warning)
            {
                Kind = info.Kind;
                Shape = BossSkillCatalog.IsExpanded(Kind) ? Geometry.Expanded :
                    BossSkillCatalog.IsSpecial(Kind) ? Geometry.Exclusive : Geometry.Pattern;
                Origin = info.Origin;
                OriginSize = info.OriginSize;
                A = info.A;
                B = info.B;
                C = info.C;
                Radius = info.Radius;
                First = warning ? 0 : info.Index;
                End = warning ? info.Count : info.Index + 1;
            }
        }

        /// <summary>创建单次显示快照。支持 Burst 的本机目标可直接编译数值循环，WebGL 使用相同的 C# 实现。</summary>
        internal static BossTileCoverage Capture(BossSkillInfo info, bool warning)
        {
            var query = new Query(info, warning);
#if UNITY_WEBGL && !UNITY_EDITOR
            return Build(query);
#else
            BuildNative(query, out BossTileCoverage coverage, out _);
            return coverage;
#endif
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        /// <summary>使用 Burst 的静态直接调用，不排工作线程。诊断标记可区分编译成功与托管回退。</summary>
        [BurstCompile]
        internal static void BuildNative(in Query query, out BossTileCoverage coverage, out int compiled)
        {
            int executed = 1;
            MarkManagedExecution(ref executed);
            coverage = Build(query);
            compiled = executed;
        }

        /// <summary>只有托管回退执行这行，Burst 编译的版本会丢弃调用。仅用于对照口径。</summary>
        [BurstDiscard]
        private static void MarkManagedExecution(ref int compiled)
        {
            compiled = 0;
        }
#endif

        /// <summary>按行计算，保留原来的从下到上、从左到右的绘制顺序。</summary>
        internal static BossTileCoverage Build(in Query query)
        {
            ulong lower = 0;
            ulong upper = 0;
            for (int y = 0; y < Consts.BoardSize; y++)
            {
                BossTileCoverage.PackRow(y, BuildRow(query, y), ref lower, ref upper);
            }
            return new BossTileCoverage(lower, upper);
        }

        /// <summary>计算一行覆盖。某格命中任一段即记一位，避免预警重叠时重复绘制。</summary>
        internal static int BuildRow(in Query query, int y)
        {
            int row = 0;
            var plan = new BossSkillPlan { Kind = query.Kind, A = query.A, B = query.B, C = query.C };
            for (int x = 0; x < Consts.BoardSize; x++)
            {
                var cell = new BoardPos(x, y);
                for (int index = query.First; index < query.End; index++)
                {
                    bool affected = query.Shape == Geometry.Expanded
                        ? BossExpandedGeometry.Contains(query.Kind, query.A, query.B, query.C, query.Radius, index, cell)
                        : query.Shape == Geometry.Exclusive
                            ? BossExclusiveGeometry.Contains(query.Kind, query.A, query.B, query.C, query.Radius, index, cell)
                            : BossPatternGeometry.Contains(query.Kind, query.Origin, query.OriginSize, plan, query.Radius, index, cell);
                    if (affected)
                    {
                        row |= 1 << x;
                        break;
                    }
                }
            }
            return row;
        }
    }
}
