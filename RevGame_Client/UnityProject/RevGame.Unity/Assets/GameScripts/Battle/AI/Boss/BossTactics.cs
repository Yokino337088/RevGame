// ============================================================
// BossTactics.cs —— 读取章节列表的当前招式，并为本次预警锁定坐标。
//
// BossStates 只在完整收招后推进。这里检查当前招式的独立冷却，再走原有目标规则。
// 没有合法目标时仍返回空放计划，保留演出与时间，实际状态不会扣血或附加控制。
//
// 【几何约定】
// 棋子的 Pos 是身体左下角，Size 是边长（Boss 可能 2×2 / 3×3）。
// · “方形范围”用切比雪夫距离：两块矩形之间隔了几格（0=重叠，1=紧贴）；
// · “圆形范围”用两块身体中心的欧氏距离，再扣掉目标半个身体，大棋子更容易被扫到，符合直觉。
// ============================================================
using System;
using System.Collections.Generic;
using RevGame.Board;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;

namespace RevGame.Battle
{
    /// <summary>
    /// 一次技能计划：选定技能那一刻算好的目标。蓄力期间不再改，玩家才有“看见预警→躲开”的机会。
    /// 值类型、只存坐标和编号，不保存 Piece 引用，蓄力期间目标死掉也不会出错。
    /// </summary>
    public struct BossSkillPlan
    {
        /// <summary>技能种类。</summary>
        public BossSkillKind Kind;
        /// <summary>目标点 A/B/C（含义见 BossSkillInfo 注释）。</summary>
        public BoardPos A;
        /// <summary>保存 B，供战术决策读取。</summary>
        public BoardPos B;
        /// <summary>保存 C，供战术决策读取。</summary>
        public BoardPos C;
        /// <summary>既有目标算法使用的局面分，供调试读取。施法顺序由章节配置决定。</summary>
        public float Score;
        /// <summary>标准循环的主动技能标记。只有自然施法收招才消耗顺位。</summary>
        public bool IsRotationCast;
        /// <summary>规划时没有合法效果。仍播预警、施法与音效，由状态机跳过伤害和棋盘写入。</summary>
        public bool EmptyCast;
    }
    /// <summary>为 Boss 的章节循环安排下一招，并共用现有的目标几何。方法只读真实棋盘。</summary>
    public static class BossTactics
    {
        /// <summary>读取本章列表当前项。招式仍在冷却或游标无效时返回 false，宿主保持游标和普通行动。</summary>
        public static bool TryChoose(BoardModel board, Piece boss, int chapter, int intelligence, float[] readyAt, float now, int nextSkillIndex, out BossSkillPlan plan)
        {
            plan = default;
            IReadOnlyList<BossSkillKind> rotation = BossSkillCatalog.RotationFor(chapter);
            if (nextSkillIndex < 0 || nextSkillIndex >= rotation.Count)
            {
                return false;
            }

            BossSkillKind kind = rotation[nextSkillIndex];
            if (readyAt[(int)kind] > now)
            {
                return false;
            }

            // 目标规则拒绝时也完成一轮施法。空放沿用原始坐标计划，远程点名改向远端，避免准星落在 Boss 身上。
            if (!TryPlan(board, boss, kind, intelligence, out plan))
            {
                plan.EmptyCast = true;
                if (kind == BossSkillKind.Snipe || kind == BossSkillKind.Bombard)
                {
                    var far = new BoardPos(boss.Pos.X < board.Size / 2 ? board.Size - 1 : 0,
                        boss.Pos.Y < board.Size / 2 ? board.Size - 1 : 0);
                    plan.A = plan.B = plan.C = far;
                }
            }
            plan.IsRotationCast = true;
            return true;
        }
        /// <summary>
        /// 计算某个技能此刻的目标与局面分。返回 false 表示“这招现在放了也打不到人”。
        /// 狂暴单独由状态触发，这里给它一个固定计划（目标就是 Boss 自己）。
        /// </summary>
        public static bool TryPlan(BoardModel board, Piece boss, BossSkillKind kind, int intelligence, out BossSkillPlan plan)
        {
            plan = new BossSkillPlan { Kind = kind, A = boss.Pos, B = boss.Pos, C = boss.Pos };
            BossSkillDef def = BossSkillCatalog.Get(kind);

            if (BossSkillCatalog.IsExpanded(kind))
            {
                return BossExpandedGeometry.TryPlan(board, boss, kind, out plan);
            }
            // 借用当前棋盘专属Boss目标缓冲并清旧内容；计划只输出坐标，返回后不能把victims交给蓄力异步继续用。
            var victims = board.Tactics.BossVictims;
            victims.Clear();

            if ((int)kind >= (int)BossSkillKind.StarStorm)
            {
                return BossExclusiveGeometry.TryPlan(board, boss, kind, out plan);
            }
            if ((int)kind >= (int)BossSkillKind.MeteorShower)
            {
                return BossPatternGeometry.TryPlan(board, boss, kind, out plan);
            }
            switch (kind)
            {
                case BossSkillKind.Cleave:
                    {
                        // 贴身一圈：人越多越值。贴脸的敌人用这招比狙击更划算。
                        CollectInSquare(board, boss.Pos, boss.Size, def.Radius, victims);
                        plan.Score = victims.Count * 10f;
                        return victims.Count > 0;
                    }
                case BossSkillKind.Snipe:
                    {
                        // 狙击打“威胁最大”的那颗：远程、高攻击、高星级优先；残血再加分（有机会一击带走）。
                        // 只考虑与 Boss 至少隔一格的目标——贴脸的交给横扫，狙击要体现“远处点名”。
                        Piece target = null;
                        float bestThreat = 0f;
                        foreach (Piece p in board.Pieces)
                        {
                            if (p.Side != GameSide.Player)
                            {
                                continue;
                            }
                            if (!(p.IsAlive && !p.BossHidden) || RectGap(p, boss.Pos, boss.Size) < 2)
                            {
                                continue;
                            }
                            float threat = p.Def.Attack * (p.Def.IsRanged ? 1.5f : 1f) * (int)p.Def.Star + (1f - p.HpRatio) * 20f;

                            if (threat > bestThreat)
                            {
                                bestThreat = threat;
                                target = p;
                            }
                        }

                        if (target == null)
                        {
                            return false;
                        }
                        plan.A = target.Pos;
                        // 智能档位越高越爱用狙击：它是“看穿后排”的标志性能力。
                        plan.Score = 8f + intelligence * 2f;
                        return true;
                    }
                case BossSkillKind.Bombard:
                    {
                        // 在离 Boss 至少两格的地方找“人最密集”的 3×3 区域。
                        int[] counts = BuildSquareDensity(board, 1, def.Radius);
                        int stride = board.Size + 1;
                        int bestCount = 0;
                        BoardPos center = boss.Pos;
                        for (int y = 0; y < board.Size; y++)
                        {
                            for (int x = 0; x < board.Size; x++)
                            {
                                var cell = new BoardPos(x, y);

                                if (CellGap(boss, cell) < 2)
                                {
                                    continue;
                                }
                                int count = counts[y * stride + x];
                                if (count > bestCount)
                                {
                                    bestCount = count;
                                    center = cell;
                                }
                            }
                        }
                        if (bestCount == 0)
                        {
                            return false;
                        }
                        // 三发炸弹：第一发砸中心，后两发砸区域内威胁最高的两颗棋子所在格；
                        // 不够两颗时在中心两侧补点，保证三发都落在锁定区域内，不会飞到别处误导玩家。
                        victims.Clear();
                        CollectInSquare(board, center, 1, def.Radius, victims);
                        victims.Sort((a, b) => (b.Def.Attack * (int)b.Def.Star).CompareTo(a.Def.Attack * (int)a.Def.Star));
                        plan.A = center;
                        plan.B = victims.Count > 0 ? ClampInto(victims[0].Pos, center, def.Radius) : Offset(board, center, -1, 0);
                        plan.C = victims.Count > 1 ? ClampInto(victims[1].Pos, center, def.Radius) : Offset(board, center, 1, 0);
                        plan.Score = bestCount * 9f;
                        return true;
                    }
                case BossSkillKind.BulletRing:
                    {
                        // 全屏弹幕只要求棋盘上有存活我方棋子，不以旧 Radius 限制选招。
                        CollectAllPlayers(board, victims);
                        plan.Score = victims.Count * 8f;
                        return victims.Count > 0;
                    }
                case BossSkillKind.BlinkBlast:
                    {
                        // 枚举所有放得下 Boss 整个身体的空位，挑“落地爆炸能炸到最多人”的那个。
                        // 已经被围在中间时（身边人多）不急着走：用横扫更划算，所以减去当前身边人数。
                        int[] counts = BuildSquareDensity(board, boss.Size, def.Radius);
                        int stride = board.Size + 1;
                        int here = counts[boss.Pos.Y * stride + boss.Pos.X];
                        int bestCount = 0;
                        BoardPos destination = boss.Pos;
                        for (int y = 0; y <= board.Size - boss.Size; y++)
                        {
                            for (int x = 0; x <= board.Size - boss.Size; x++)
                            {
                                var pos = new BoardPos(x, y);

                                int count = counts[y * stride + x];
                                if (count <= bestCount || pos == boss.Pos || !board.CanFit(pos, boss.Size, GameSide.Enemy, boss, respectEnemyEyes: false))
                                {
                                    continue;
                                }
                                bestCount = count;
                                destination = pos;
                            }
                        }
                        if (bestCount == 0)
                        {
                            return false;
                        }
                        plan.A = destination;
                        plan.Score = bestCount * 11f - here * 3f;
                        return true;
                    }
                case BossSkillKind.LaserSpin:
                    {
                        // 激光覆盖一整圈，三人以上额外加分：人越扎堆，旋转激光越致命。
                        CollectInCircle(board, boss, def.Radius, victims);
                        plan.Score = victims.Count * 9f + (victims.Count >= 3 ? 10f : 0f);
                        return victims.Count > 0;
                    }
                case BossSkillKind.SoulDrain:
                    {
                        // 只有自己掉了血才值得吸：满血时吸血等于白放一个技能。
                        if (boss.HpRatio >= 0.9f || board.CountSide(GameSide.Player) == 0)
                        {
                            return false;
                        }
                        plan.Score = (1f - boss.HpRatio) * 40f;
                        return true;
                    }
                case BossSkillKind.Summon:
                    {
                        // 小兵越少越想召唤；场上已经很挤或达到上限就不召。
                        int minions = board.CountSide(GameSide.Enemy) - 1;

                        if (minions + 1 >= Balance.DeployLivingCap || EnemyTactics.CountEmptyCells(board) <= Balance.DeployMinEmptyCells)
                        {
                            return false;
                        }
                        plan.Score = Math.Max(0, 6 - minions) * 4f;
                        return plan.Score > 0f;
                    }
                case BossSkillKind.Enrage:
                    {
                        plan.Score = 1f;
                        return true;
                    }
            }
            return false;
        }
        /// <summary>
        /// 按目标身体反推哪些候选左下格能命中，用矩形差分一次生成全盘命中数。
        /// 工作表归本棋盘，步幅为棋盘边长加一。只在本次同步选点内读取，下一次调用会覆盖。
        /// </summary>
        internal static int[] BuildSquareDensity(BoardModel board, int size, int radius)
        {
            int[] counts = board.Tactics.BossSquareDensity;
            Array.Clear(counts, 0, counts.Length);
            int stride = board.Size + 1;
            int leftReach = size - 1 + radius;
            foreach (Piece piece in board.Pieces)
            {
                if (piece.Side != GameSide.Player || !piece.IsAlive || piece.BossHidden)
                {
                    continue;
                }

                // 精确对应 RectGap <= radius。目标多格身体只加一次，不按占据的格子数加权。
                int left = Math.Max(0, piece.Pos.X - leftReach);
                int bottom = Math.Max(0, piece.Pos.Y - leftReach) * stride;
                int right = Math.Min(board.Size, piece.Pos.X + piece.Size + radius);
                int top = Math.Min(board.Size, piece.Pos.Y + piece.Size + radius) * stride;
                counts[bottom + left]++;
                counts[bottom + right]--;
                counts[top + left]--;
                counts[top + right]++;
            }

            // 向右累加本行边界，再叠上一行。最后一列和最后一行只是封边，不是候选。
            for (int y = 0; y < board.Size; y++)
            {
                int row = y * stride;
                int horizontal = 0;
                for (int x = 0; x < board.Size; x++)
                {
                    int slot = row + x;
                    horizontal += counts[slot];
                    counts[slot] = horizontal + (y == 0 ? 0 : counts[slot - stride]);
                }
            }
            return counts;
        }

        /// <summary>
        /// 收集“与某块区域隔不超过 radius 格”的我方棋子（方形范围，切比雪夫距离）。
        /// result 由调用方复用，本方法会先清空它。
        /// </summary>
        // 输出名单由调用者独占；直接遍历棋盘再筛Player，避免GetPiecesOf先new一份中间名单。
        // 只有名单建完才允许服务扣血/移棋，不能遍历board.Pieces期间修改占格字典。
        public static void CollectInSquare(BoardModel board, BoardPos origin, int size, int radius, List<Piece> result)
        {
            result.Clear();
            foreach (Piece p in board.Pieces)
            {
                if (p.Side != GameSide.Player)
                {
                    continue;
                }
                if ((p.IsAlive && !p.BossHidden) && RectGap(p, origin, size) <= radius)
                {
                    result.Add(p);
                }
            }
        }
        /// <summary>
        /// 收集以 Boss 身体中心为圆心、半径 radius 内的我方棋子（圆形范围）。
        /// 扣掉目标半个身体：2×2 的棋子边缘进圈也算被扫到。
        /// </summary>
        // 同上：只去掉中间List，保留圆形身体相交计算和原遍历顺序，大棋不能只按左下角距离判断。
        public static void CollectInCircle(BoardModel board, Piece boss, int radius, List<Piece> result)
        {
            result.Clear();
            float cx = boss.Pos.X + (boss.Size - 1) * 0.5f;
            float cy = boss.Pos.Y + (boss.Size - 1) * 0.5f;
            foreach (Piece p in board.Pieces)
            {
                if (p.Side != GameSide.Player)
                {
                    continue;
                }
                if (!(p.IsAlive && !p.BossHidden))
                {
                    continue;
                }
                float dx = p.Pos.X + (p.Size - 1) * 0.5f - cx;
                float dy = p.Pos.Y + (p.Size - 1) * 0.5f - cy;
                float reach = radius + (boss.Size - 1) * 0.5f + (p.Size - 1) * 0.5f;

                if (dx * dx + dy * dy <= reach * reach)
                {
                    result.Add(p);
                }
            }
        }
        /// <summary>全屏技能收集全部存活我方棋子；与位置、距离和棋子身体大小无关。</summary>
        // 名单写入result，存活与隐藏筛选保留；调用方可以使用冻结名单逐个结算，不在源集合枚举中删棋。
        public static void CollectAllPlayers(BoardModel board, List<Piece> result)
        {
            result.Clear();
            foreach (Piece piece in board.Pieces)
            {
                if (piece.Side != GameSide.Player)
                {
                    continue;
                }
                if ((piece.IsAlive && !piece.BossHidden))
                {
                    result.Add(piece);
                }
            }
        }
        /// <summary>
        /// 收集生命比例最低的 count 颗我方棋子（灵魂汲取用）。同比例按编号小的优先，保证可复现。
        /// </summary>
        // 只省候选名单的中间分配；当前HpRatio仍实时读取并排序，不能用缓存锁定上次残血目标。
        public static void CollectWeakest(BoardModel board, int count, List<Piece> result)
        {
            result.Clear();
            foreach (Piece p in board.Pieces)
            {
                if (p.Side != GameSide.Player)
                {
                    continue;
                }
                if ((p.IsAlive && !p.BossHidden))
                {
                    result.Add(p);
                }
            }
            result.Sort((a, b) => a.HpRatio != b.HpRatio ? a.HpRatio.CompareTo(b.HpRatio) : a.Id.CompareTo(b.Id));

            if (result.Count > count)
            {
                result.RemoveRange(count, result.Count - count);
            }
        }

        /// <summary>
        /// 两块矩形之间隔了几格（切比雪夫距离）：0 = 有重叠，1 = 紧贴，2 = 中间空一格……
        /// 用“间隔”而不是“左下角距离”，大棋子才不会因为左下角离得远就被漏掉。
        /// </summary>
        public static int RectGap(Piece piece, BoardPos origin, int size)
        {
            int dx = Math.Max(0, Math.Max(piece.Pos.X - (origin.X + size - 1), origin.X - (piece.Pos.X + piece.Size - 1)));
            int dy = Math.Max(0, Math.Max(piece.Pos.Y - (origin.Y + size - 1), origin.Y - (piece.Pos.Y + piece.Size - 1)));
            return Math.Max(dx, dy);
        }
        /// <summary>某一格与 Boss 身体之间隔了几格。</summary>
        private static int CellGap(Piece boss, BoardPos cell)
        {
            int dx = Math.Max(0, Math.Max(cell.X - (boss.Pos.X + boss.Size - 1), boss.Pos.X - cell.X));
            int dy = Math.Max(0, Math.Max(cell.Y - (boss.Pos.Y + boss.Size - 1), boss.Pos.Y - cell.Y));
            return Math.Max(dx, dy);
        }
        /// <summary>把点限制在“中心 ± radius”的方形区域里，炸弹不会落到锁定框外。</summary>
        private static BoardPos ClampInto(BoardPos pos, BoardPos center, int radius)
        {
            return new BoardPos(Math.Max(center.X - radius, Math.Min(center.X + radius, pos.X)), Math.Max(center.Y - radius, Math.Min(center.Y + radius, pos.Y)));
        }
        /// <summary>中心偏移一格；越界时退回中心，保证落点一定在棋盘内。</summary>
        private static BoardPos Offset(BoardModel board, BoardPos center, int dx, int dy)
        {
            var pos = new BoardPos(center.X + dx, center.Y + dy);
            return pos.IsInside(board.Size) ? pos : center;
        }
    }
}
