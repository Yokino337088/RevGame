// 远程整队纯规划：只在一份深快照中试排。已有相连火力阵不移动；守眼、零气、手动冷却中的棋子保持原位。
using System;
using System.Collections.Generic;
using RevGame.Board;
using RevGame.Core;
using RevGame.Pieces;

namespace RevGame.Battle
{
    /// <summary>一次顺序提交的落点，不保存可变Piece引用；表现层只消费已提交的棋子Id。</summary>
    public readonly struct FormationMove
    {
        /// <summary>战斗内稳定Id；提交时重新查找真实棋子，避免持有试算快照里的对象。</summary>
        public readonly int PieceId;
        /// <summary>目标身体左下格，单位为棋盘格；规划已检查整个身体占格。</summary>
        public readonly BoardPos Position;
        /// <summary>用给定的棋子标识、位置建立阵型移动的初始状态。</summary>
        public FormationMove(int pieceId, BoardPos position)
        {
            PieceId = pieceId;
            Position = position;
        }
    }
    /// <summary>无资源和动画依赖的整队算法；只产生计划，不修改实战棋盘，不持有跨轮次缓存。</summary>
    // 同步入口与分片共用纯规划：一张独立试盘依次试摆，返回Id和落点给服务顺序提交。
    // 本次只复用棋盘工作区，保留守眼、禁动、身体空间、阵型气数和安全距离条件。
    public static class RangedFormationPlanner
    {
        /// <summary>
        /// 将散落远程并入一个相连阵型。result归调用者持有，方法开始清空。
        /// 每个落点都要求整个身体可放、远离贴身敌军，并保留所有玩家棋的眼和生存气。
        /// 不强行交换棋子或穿插占格；空间不足时只返回安全的部分整队，下一窗口再判断。
        /// 这是有界贪心整理，不是全局最优阵型搜索；评分只是候选偏好，不是可调战斗数值。
        /// </summary>
        public static void Plan(BoardModel board, float elapsed, int minimumCount, int safeDistance, List<FormationMove> result)
        {
            using var steps = Iterate(board, elapsed, minimumCount, safeDistance, result);
            while (steps.MoveNext())
            {
                // 没有可用草稿时，同一套遍历一次做完。
            }
        }

        /// <summary>迭代器在棋子和候选格之间暂停。可选的行预检切片仅用于独立预排，不暴露半盘。</summary>
        private static IEnumerator<int> Iterate(BoardModel board, float elapsed, int minimumCount, int safeDistance, List<FormationMove> result, bool sliceRows = false)
        {
            result.Clear();
            // 实盘候选名单借用专门的FormationRanged，不借Allies/Players，防止辅助评分把正在遍历的整队名单覆盖。
            List<Piece> ranged = board.Tactics.FormationRanged;
            ranged.Clear();
            foreach (Piece piece in board.Pieces)
            {
                if (piece.Side == GameSide.Player && piece.Def.IsRanged && piece.IsAlive && !piece.BossHidden && !piece.BossFrozen)
                {
                    ranged.Add(piece);
                }
            }

            if (ranged.Count < minimumCount)
            {
                yield break;
            }
            ranged.Sort((a, b) => a.Id.CompareTo(b.Id));
            // 锚点优先选已有最多相邻同伴的远程，减少移动人数；同分保留最早入场的棋。
            Piece anchor = ranged[0];
            int bestLinks = -1;
            foreach (Piece piece in ranged)
            {
                int links = 0;
                foreach (Piece other in ranged)
                {
                    if (piece != other && Distance(piece.Pos, piece.Size, other) == 1)
                    {
                        links++;
                    }
                }

                if (links > bestLinks)
                {
                    bestLinks = links;
                    anchor = piece;
                }
            }
            // 连通Id集合每轮从锚点重新扩展；容量复用不意味着旧连通关系可继续使用。
            HashSet<int> connected = board.Tactics.FormationConnected;
            connected.Clear();
            connected.Add(anchor.Id);
            GrowConnected(ranged, connected);

            if (connected.Count == ranged.Count)
            {
                yield break;
            }
            // 完整深试盘本轮只建立/刷新一次。copies指向试盘Piece，移动它们不改变真实棋子。
            // 候选循环照常Evaluate，最终只把已确认计划写入result，实际提交时服务仍复核。
            BoardModel trial = board.Tactics.Trial(board);
            List<Piece> copies = board.Tactics.FormationCopies;
            copies.Clear();
            foreach (Piece piece in ranged)
            {
                copies.Add(trial.FindPiece(piece.Id));
            }
            foreach (Piece original in ranged)
            {
                yield return 0;
                if (connected.Contains(original.Id) || original.IsLocked || original.EyeCount > 0 || elapsed < original.NextMoveAt)
                {
                    continue;
                }
                Piece moving = trial.FindPiece(original.Id);
                BoardPos start = moving.Pos;
                BoardPos best = start;
                int bestScore = int.MinValue;
                // 上一枚棋的最终移动已重算过全盘。趁试盘仍在原位按行预检，只保留同一批合法格。
                List<BoardPos> cells = board.Tactics.FormationCells;
                cells.Clear();
                for (int y = 0; y <= board.Size - moving.Size; y++)
                {
                    // 预排时每两行允许让出一次。同步路径跳过暂停点，候选仍逐行逐列写入。
                    if (sliceRows && y > 0 && (y & 1) == 0)
                    {
                        yield return 0;
                    }
                    for (int x = 0; x <= board.Size - moving.Size; x++)
                    {
                        var pos = new BoardPos(x, y);
                        if (pos != start && trial.CanFit(pos, moving.Size, moving.Side, moving))
                        {
                            cells.Add(pos);
                        }
                    }
                }
                foreach (BoardPos pos in cells)
                {
                    // 每次只验证一个候选，同分顺序与原同步遍历一致。
                    yield return 0;
                    if (moving.Pos != start)
                    {
                        trial.Move(moving, start, respectEnemyEyes: false);
                    }
                    int links = 0;
                    int nearestEnemy = board.Size * 2;
                    foreach (Piece other in trial.Pieces)
                    {
                        int distance = Distance(pos, moving.Size, other);
                        if (other.Side == GameSide.Enemy)
                        {
                            nearestEnemy = Math.Min(nearestEnemy, distance);
                        }
                        else if (connected.Contains(other.Id) && distance == 1)
                        {
                            links++;
                        }
                    }
                    if (links == 0 || nearestEnemy <= safeDistance)
                    {
                        continue;
                    }
                    // 已在本枚棋的基准阵型里查过眼位，不能沿用上个候选的眼标记。
                    if (!trial.Move(moving, pos, respectEnemyEyes: false))
                    {
                        continue;
                    }
                    GoRules.Evaluate(trial);
                    if (!PreservesPlayers(board, trial))
                    {
                        continue;
                    }
                    int travel = Math.Abs(pos.X - start.X) + Math.Abs(pos.Y - start.Y);
                    int anchorDistance = Distance(pos, moving.Size, trial.FindPiece(anchor.Id));
                    int score = links * 200 - anchorDistance * 40 + Math.Min(nearestEnemy, 5) * 20 - travel;
                    if (score > bestScore)
                    {
                        best = pos;
                        bestScore = score;
                    }
                }
                if (moving.Pos != start)
                {
                    trial.Move(moving, start, respectEnemyEyes: false);
                }
                GoRules.Evaluate(trial);

                if (best == start)
                {
                    continue;
                }
                if (!trial.Move(moving, best))
                {
                    throw new InvalidOperationException("整队快照落点失效");
                }
                GoRules.Evaluate(trial);
                result.Add(new FormationMove(original.Id, best));
                connected.Add(original.Id);
                GrowConnected(copies, connected);
            }
        }
#if UNITY_5_3_OR_NEWER
        /// <summary>最多提前两个固定步预排整队。独立副本不占用实盘的临时查询区。</summary>
        public sealed class Draft : Revolution.IRevFrameWork
        {
            /// <summary>服务本局拥有的深快照工作区。</summary>
            private BoardModel.TacticsWorkspace _workspace;
            /// <summary>正在读取的实盘身份。</summary>
            private BoardModel _source;
            /// <summary>本轮不可变的基准阵型。</summary>
            private BoardModel _snapshot;
            /// <summary>占格、目标和参战名单任一变动都使草稿过期。</summary>
            private int _topology;
            /// <summary>目标存活和可见性版本。</summary>
            private int _targets;
            /// <summary>阵容职业版本。</summary>
            private int _roster;
            /// <summary>本轮计算依据的整队阈值与退让距离。</summary>
            private int _minimum;
            /// <summary>保持的最小退让距离。</summary>
            private int _distance;
            /// <summary>目标模拟秒，手动移动冷却按这个时间判断。</summary>
            private float _at;
            /// <summary>停止时释放候选枚举器，草稿不交给事件监听者。</summary>
            private IEnumerator<int> _steps;
            /// <summary>直到复核完成前只在私有列表里保存移动结果。</summary>
            private readonly List<FormationMove> _moves = new List<FormationMove>(81);
            /// <summary>本轮是否完成，避免反复试算。</summary>
            private bool _done;
            /// <summary>最近的单块成本和累计尝试次数。</summary>
            public readonly Revolution.RevSliceCost Cost = new Revolution.RevSliceCost();
            /// <summary>本服务成功沿用的规划次数。</summary>
            public int Used { get; private set; }
            /// <summary>到点校验未通过的预排次数。</summary>
            public int Expired { get; private set; }
            /// <summary>版本有效但在固定步仍有候选要同步补完的次数。</summary>
            public int PartialUses { get; private set; }

            /// <summary>只登记输入，深复制也要在时间片内领取。</summary>
            public bool Arm(BoardModel board, float at, int minimum, int distance)
            {
                if (_source == board && _at == at && _minimum == minimum && _distance == distance)
                {
                    // 尚未复制时直接沿用申报。复制之后，版本变动会使所有后继贪心落点都失效。
                    if (_steps == null || (_topology == board.TopologyVersion && _targets == board.TargetVersion && _roster == board.RosterVersion))
                    {
                        return !_done;
                    }
                }
                if (_steps != null)
                {
                    Expired++;
                    Cost.RecordOutcome(false);
                }
                Cancel();
                _source = board;
                _at = at;
                _minimum = minimum;
                _distance = distance;
                return true;
            }

            /// <summary>先冻结独立基准，再逐格试排。试盘移动不影响基准。</summary>
            public bool Step()
            {
                if (_done || _source == null)
                {
                    return true;
                }
                if (_steps == null)
                {
                    _workspace ??= new BoardModel.TacticsWorkspace(_source.Size);
                    _topology = _source.TopologyVersion;
                    _targets = _source.TargetVersion;
                    _roster = _source.RosterVersion;
                    _snapshot = _workspace.Trial(_source);
                    _steps = Iterate(_snapshot, _at, _minimum, _distance, _moves, sliceRows: true);
                    return false;
                }
                _done = !_steps.MoveNext();
                return _done;
            }

            /// <summary>版本外再核对冻结、锁定、眼、气和冷却，任一变化必须走原计划。</summary>
            private bool Matches(BoardModel board, float at, int minimum, int distance)
            {
                if (board != _source || _steps == null || at != _at || minimum != _minimum || distance != _distance ||
                    board.TopologyVersion != _topology || board.TargetVersion != _targets || board.RosterVersion != _roster)
                {
                    return false;
                }
                foreach (Piece p in board.Pieces)
                {
                    Piece copy = _snapshot.FindPiece(p.Id);
                    if (copy == null || p.Def != copy.Def || p.IsAlive != copy.IsAlive || p.BossHidden != copy.BossHidden ||
                        p.BossFrozen != copy.BossFrozen || p.IsLocked != copy.IsLocked || p.EyeCount != copy.EyeCount ||
                        p.Liberties != copy.Liberties || p.NextMoveAt != copy.NextMoveAt)
                    {
                        return false;
                    }
                }
                for (int i = 0; i < board.Size * board.Size; i++)
                {
                    var pos = BoardPos.FromIndex(i, board.Size);
                    if (board.GetCell(pos).EyeGarrisonId != _snapshot.GetCell(pos).EyeGarrisonId)
                    {
                        return false;
                    }
                }
                return true;
            }

            /// <summary>同盘续完尾部，再整体交还。失效时不暴露半份计划。</summary>
            public bool Take(BoardModel board, float at, int minimum, int distance, List<FormationMove> result)
            {
                if (!Matches(board, at, minimum, distance))
                {
                    if (_steps != null)
                    {
                        Expired++;
                        Cost.RecordOutcome(false);
                    }
                    Cancel();
                    return false;
                }
                if (!_done)
                {
                    PartialUses++;
                }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                long began = _done ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
#endif
                while (!Step())
                {
                    // 到期只补剩余候选，不能延迟战斗。
                }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                if (began != 0)
                {
                    Cost.RecordTail(System.Diagnostics.Stopwatch.GetTimestamp() - began);
                }
#endif
                result.Clear();
                result.AddRange(_moves);
                Used++;
                Cost.RecordOutcome(true);
                Cancel();
                return true;
            }

            /// <summary>丢弃枚举进度并断开实盘引用。</summary>
            public void Cancel()
            {
                Cost.CancelBatch();
                _steps?.Dispose();
                _steps = null;
                _source = null;
                _done = false;
            }
        }
#endif
        /// <summary>四邻身体连接就是有效火力阵，不强制视觉对称，不拆玩家已经摆好的队形。</summary>
        private static void GrowConnected(List<Piece> pieces, HashSet<int> connected)
        {
            bool changed;
            do
            {
                changed = false;
                foreach (Piece piece in pieces)
                {
                    if (connected.Contains(piece.Id))
                    {
                        continue;
                    }
                    foreach (Piece other in pieces)
                    {
                        if (connected.Contains(other.Id) && Distance(piece.Pos, piece.Size, other) == 1)
                        {
                            connected.Add(piece.Id);
                            changed = true;
                            break;
                        }
                    }
                }
            } while (changed);
        }
        /// <summary>以本次规划开始时的实战盘为底线：不能拆眼，也不能让原本有气的友军变成零气。</summary>
        private static bool PreservesPlayers(BoardModel before, BoardModel after)
        {
            foreach (Piece piece in before.Pieces)
            {
                if (piece.Side != GameSide.Player)
                {
                    continue;
                }
                Piece copy = after.FindPiece(piece.Id);

                if (copy.EyeCount < piece.EyeCount || (piece.Liberties > 0 && copy.Liberties == 0))
                {
                    return false;
                }
            }
            return true;
        }
        /// <summary>按身体边缘计算格距，二阶/三阶大棋也遵守同一占格规则。</summary>
        private static int Distance(BoardPos pos, int size, Piece other)
        {
            return Math.Max(0, Math.Max(other.Pos.X - (pos.X + size - 1), pos.X - (other.Pos.X + other.Size - 1)))
                + Math.Max(0, Math.Max(other.Pos.Y - (pos.Y + size - 1), pos.Y - (other.Pos.Y + other.Size - 1)));
        }
    }
}
