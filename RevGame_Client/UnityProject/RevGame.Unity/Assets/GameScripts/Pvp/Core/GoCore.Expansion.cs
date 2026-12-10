using System;

namespace RevGame.Pvp
{
    /// <summary>九路围棋扩张规则。扩张替换当前一手，覆盖范围以同一份草稿校验后一次提交。</summary>
    public sealed partial class GoCore
    {
        /// <summary>每 15 手包含相邻两次扩张，分别占用该段的第 13、14 手。</summary>
        private const int ExpansionInterval = 15;

        /// <summary>最后一段恢复正常落子的手数，之后不再安排扩张。</summary>
        private const int LastExpansionBoundary = 60;

        /// <summary>一方选择扩张的独立时限（毫秒），不消耗普通棋钟。</summary>
        public const int ExpansionTimeMs = 10000;

        /// <summary>当前存活大棋的左下格。颜色仍按占用的四个点记录在正式棋盘中。</summary>
        private GoPointSet _largeOrigins;

        /// <summary>本局是否启用扩张手。经典棋谱和教学局保持普通行棋。</summary>
        public bool ExpansionEnabled { get; }

        /// <summary>当前或下一次扩张的一基手号，零表示本局没有后续扩张。</summary>
        public int NextExpansionMove
        {
            get
            {
                if (!ExpansionEnabled || Phase == GoPhase.Finished || MoveNumber >= LastExpansionBoundary - 1)
                {
                    return 0;
                }

                int next = MoveNumber + 1;
                int offset = (next - 1) % ExpansionInterval;
                return offset == ExpansionInterval - 1 ? next + ExpansionInterval - 2 :
                    next + Math.Max(0, ExpansionInterval - 3 - offset);
            }
        }

        /// <summary>识别两种占用扩张手的动作，供房间、时钟和回放统一分支。</summary>
        public static bool IsExpansionAction(GoAction action)
        {
            return action == GoAction.Expand || action == GoAction.SkipExpansion;
        }

        /// <summary>判断动作是否消耗一手并把棋权交给对方。</summary>
        public static bool IsTurnAction(GoAction action)
        {
            return action == GoAction.Play || action == GoAction.Pass || IsExpansionAction(action);
        }

        /// <summary>扩张记录可用于恢复独立计时，但不允许扩张决定在期限结束后提交。</summary>
        public static bool IsExpansionTimeValid(GoAction action, long elapsedMs)
        {
            return elapsedMs >= 0 && elapsedMs <= ExpansionTimeMs &&
                (action != GoAction.Expand || elapsedMs < ExpansionTimeMs);
        }

        /// <summary>以两位角编号计算左下格。角为 0、1、2、3 时分别表示锚点在左下、右下、左上、右上。</summary>
        public static bool TryGetExpansionOrigin(int anchor, int corner, out int origin)
        {
            origin = -1;
            if ((uint)anchor >= PointCount || (uint)corner >= 4)
            {
                return false;
            }

            int x = anchor % BoardSize - (corner & 1);
            int y = anchor / BoardSize - (corner >> 1);
            if (x < 0 || y < 0 || x >= BoardSize - 1 || y >= BoardSize - 1)
            {
                return false;
            }

            origin = y * BoardSize + x;
            return true;
        }

        /// <summary>由有效的左下格与 0 至 3 的角编号求覆盖格，供预览和表现遍历。</summary>
        public static int ExpansionPoint(int origin, int corner)
        {
            return origin + (corner & 1) + (corner >> 1) * BoardSize;
        }

        /// <summary>返回指定点所属的大棋左下格，普通棋、空点或越界返回 -1。</summary>
        public int LargeStoneOriginAt(int point)
        {
            if ((uint)point >= PointCount || _board[point] == 0 || (_largeOrigins.Low | _largeOrigins.High) == 0)
            {
                return -1;
            }

            int x = point % BoardSize;
            for (int corner = 0; corner < 4; corner++)
            {
                int origin = point - (corner & 1) - (corner >> 1) * BoardSize;
                if (x >= (corner & 1) && _largeOrigins.Contains(origin))
                {
                    return origin;
                }
            }

            return -1;
        }

        /// <summary>预览一次扩张及其吞噬结果。不更新实盘、提子数、历史或手数。</summary>
        public bool TryPreviewExpansion(GoSide side, int anchor, int corner, out GoExpansion expansion, out string error)
        {
            return TryBuildExpansion(side, anchor, corner, out expansion, out _, out _, out error);
        }

        /// <summary>确定本方是否有合法扩张，可用于直接略过没有候选的手。</summary>
        public bool HasLegalExpansion(GoSide side)
        {
            return FindExpansion(side, false, out _, out _);
        }

        /// <summary>在相同规则候选中按吞子和气排序，供本地电脑和云端超时回退。</summary>
        public bool TryChooseExpansion(GoSide side, out int anchor, out int corner)
        {
            return FindExpansion(side, true, out anchor, out corner);
        }

        /// <summary>遍历己方棋的四个方向。提前查询只取首个候选，本地策略以稳定枚举顺序打破并列。</summary>
        private bool FindExpansion(GoSide side, bool rank, out int anchor, out int corner)
        {
            anchor = -1;
            corner = -1;
            if (Phase != GoPhase.Expanding || Turn != side)
            {
                return false;
            }

            int best = int.MinValue;
            for (int point = 0; point < PointCount; point++)
            {
                if (_board[point] != (byte)side || LargeStoneOriginAt(point) >= 0)
                {
                    continue;
                }

                for (int direction = 0; direction < 4; direction++)
                {
                    if (!TryPreviewExpansion(side, point, direction, out GoExpansion expansion, out _))
                    {
                        continue;
                    }

                    int score = expansion.SwallowedCount * 16 + expansion.Liberties;
                    if (score > best)
                    {
                        best = score;
                        anchor = point;
                        corner = direction;
                    }

                    if (!rank)
                    {
                        return true;
                    }
                }
            }

            return anchor >= 0;
        }

        /// <summary>按已消费手数决定下一手的规则。13/14、28/29、43/44、58/59 进入扩张。</summary>
        private void UpdateTurnPhase()
        {
            int next = MoveNumber + 1;
            Phase = ExpansionEnabled && next < LastExpansionBoundary &&
                next % ExpansionInterval >= ExpansionInterval - 2 ? GoPhase.Expanding : GoPhase.Playing;
        }

        /// <summary>合法覆盖一次性更新棋盘、精准同形键、对账指纹及提子数，然后轮到另一席。</summary>
        private bool TryExpand(GoSide side, int anchor, int corner, out GoPlayResult result)
        {
            if (!TryBuildExpansion(side, anchor, corner, out GoExpansion expansion, out PositionKey candidate, out ulong hash, out string error))
            {
                return Reject(error, out result);
            }

            Array.Copy(_working, _board, PointCount);
            _largeOrigins.Add(expansion.Origin);
            if (!candidate.Equals(_positionKey))
            {
                _positions.Add(candidate);
                _positionKey = candidate;
                PositionHash = hash;
                _historyHash = Mix(_historyHash ^ PositionHash);
            }

            if (side == GoSide.Black)
            {
                BlackCaptures += expansion.SwallowedCount;
            }
            else
            {
                WhiteCaptures += expansion.SwallowedCount;
            }

            _passes = 0;
            Turn = Opponent(side);
            MoveNumber++;
            UpdateTurnPhase();
            return Accept(expansion.Swallowed, expansion.SwallowedCount, out result);
        }

        /// <summary>放弃只消耗当前扩张手，普通停一手计数和落子预算仍沿用此前状态。</summary>
        private bool TrySkipExpansion(GoSide side, int x, int y, out GoPlayResult result)
        {
            if (Phase != GoPhase.Expanding || Turn != side || x != -1 || y != -1)
            {
                return Reject("只能由当前扩张方跳过这手。", out result);
            }

            Turn = Opponent(side);
            MoveNumber++;
            UpdateTurnPhase();
            return Accept(default, 0, out result);
        }

        /// <summary>覆盖四格到草稿，再检查己方气、外围敌方气和超级劫。失败时草稿由下次试算覆盖。</summary>
        private bool TryBuildExpansion(GoSide side, int anchor, int corner, out GoExpansion expansion,
            out PositionKey candidate, out ulong candidateHash, out string error)
        {
            expansion = default;
            candidate = _positionKey;
            candidateHash = PositionHash;
            if (Phase != GoPhase.Expanding || Turn != side)
            {
                error = "还没有轮到这一方扩张。";
                return false;
            }

            if (!TryGetExpansionOrigin(anchor, corner, out int origin) || _board[anchor] != (byte)side)
            {
                error = "请选自己的普通棋，并让扩张范围留在棋盘内。";
                return false;
            }

            GoPointSet swallowed = default;
            GoPointSet merged = default;
            int swallowedCount = 0;
            byte own = (byte)side;
            byte enemy = (byte)Opponent(side);
            Array.Copy(_board, _working, PointCount);
            for (int i = 0; i < 4; i++)
            {
                int point = ExpansionPoint(origin, i);
                if (LargeStoneOriginAt(point) >= 0)
                {
                    error = "扩张范围不能盖到已放大的棋。";
                    return false;
                }

                byte previous = _board[point];
                if (previous == own)
                {
                    if (point != anchor)
                    {
                        merged.Add(point);
                    }
                    continue;
                }

                if (previous == enemy)
                {
                    swallowed.Add(point);
                    swallowedCount++;
                    candidateHash ^= StoneHash(point, enemy);
                }

                _working[point] = own;
                candidate.SetStone(point, own);
                candidateHash ^= StoneHash(point, own);
            }

            CollectGroup(_working, anchor, out int liberties);
            if (liberties == 0)
            {
                error = "扩张后我方棋没有气。";
                return false;
            }
            if (StrandsOutsideGroup(origin, enemy))
            {
                error = "这个方向会堵死覆盖范围以外的敌棋。";
                return false;
            }

            // 四格原本都是己棋时，只改变大棋的归属形状。棋色改变时仍严格遵守全局同形禁令。
            if (!candidate.Equals(_positionKey) && _positions.Contains(candidate))
            {
                error = "扩张会重现以前的黑白棋面。";
                return false;
            }

            expansion = new GoExpansion(anchor, origin, swallowed, merged, swallowedCount, liberties);
            error = string.Empty;
            return true;
        }

        /// <summary>只检查与四格相邻的敌方余块。同一余块查一次，防止范围外产生没有气的残棋。</summary>
        private bool StrandsOutsideGroup(int origin, byte enemy)
        {
            GoPointSet seen = default;
            for (int i = 0; i < 4; i++)
            {
                int point = ExpansionPoint(origin, i);
                for (int direction = 0; direction < 4; direction++)
                {
                    int next = Neighbor(point, direction);
                    if (next < 0 || _working[next] != enemy || seen.Contains(next))
                    {
                        continue;
                    }

                    int count = CollectGroup(_working, next, out int liberties);
                    if (liberties == 0)
                    {
                        return true;
                    }
                    for (int member = 0; member < count; member++)
                    {
                        seen.Add(_group[member]);
                    }
                }
            }

            return false;
        }
    }
}
