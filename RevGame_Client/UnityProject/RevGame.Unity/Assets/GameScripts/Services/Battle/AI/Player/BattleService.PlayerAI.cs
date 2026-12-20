// 玩家战术移动：独立冷却、单轮独立深快照；只有最终选定的格子通过BoardModel.Move提交到实战。
using System;
using System.Collections.Generic;
using System.Text;
using RevGame.Battle;
using RevGame.Board;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using Revolution;

namespace RevGame.Services
{
    /// <summary>本部分集中实现战斗服务中的我方 AI 相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class BattleService
    {
        /// <summary>近战接敌，远程射程外靠近、贴身时后撤。守眼和零气棋不自动拆阵，只攻击其射程内目标。</summary>
        private bool TryPlanPlayerMove(Piece piece, out BoardPos best, out bool breaksEye)
        {
            best = piece.Pos;
            breaksEye = false;

            if (piece.IsLocked || piece.EyeCount > 0 || _battleElapsed < Math.Max(Balance.PlayerMoveSeconds, piece.NextMoveAt))
            {
                return false;
            }
            int oldDistance = NearestEnemyDistance(piece.Pos, piece.Size);
            int attackRange = Balance.AttackProfile(piece.Def.Kind).Range;
            bool approaching = piece.Def.IsRanged && oldDistance > attackRange;

            if (piece.Def.IsRanged && !approaching && oldDistance > Balance.PlayerRetreatDistance)
            {
                return false;
            }
            piece.NextMoveAt = _battleElapsed + Balance.PlayerMoveSeconds;

            if (_board.IsSideWiped(GameSide.Enemy))
            {
                return false;
            }
            // 玩家与敌方一样借用该源盘的独立试盘，同一主线程依次完成查询后才提交。
            // 每次Trial覆盖全状态；禁止把实棋piece放进trial或在试算过程中移动_board。
            BoardModel trial = _board.Tactics.Trial(_board);
            Piece copy = trial.FindPiece(piece.Id);
            // best初始为原位；只有严格更优且通过硬门槛的候选才会被采用。
            int bestScore = PlayerPositionScore(trial, piece, piece.Pos, oldDistance);
            for (int y = 0; y <= _board.Size - piece.Size; y++)
            {
                for (int x = 0; x <= _board.Size - piece.Size; x++)
                {
                    BoardPos pos = new BoardPos(x, y);

                    if (pos == piece.Pos || !_board.CanFit(pos, piece.Size, GameSide.Player, piece, respectEnemyEyes: false))
                    {
                        continue;
                    }
                    if (!EyeTactics.CanEnter(_board, pos, piece.Size, GameSide.Player, piece.Def.IsRanged))
                    {
                        continue;
                    }
                    int distance = NearestEnemyDistance(pos, piece.Size);

                    // 有限射程下远程不能永远只后撤：射程外缩短距离，受贴身威胁时后撤但不主动退到射程外。
                    bool wrongDistance = piece.Def.IsRanged
                        ? (approaching ? distance >= oldDistance : distance <= oldDistance || distance > attackRange)
                        : oldDistance > attackRange && distance >= oldDistance;
                    if (wrongDistance)
                    {
                        continue;
                    }
                    // 试算棋盘每个候选先恢复；绝不能借用实战棋子进行Evaluate。
                    if (copy.Pos != piece.Pos)
                    {
                        trial.Move(copy, piece.Pos, respectEnemyEyes: false);
                    }
                    // 合法性与破眼资格已在实盘读完。试盘复位和试走只看占格，落到候选格后再完整重算一次。
                    if (!trial.Move(copy, pos, respectEnemyEyes: false))
                    {
                        continue;
                    }
                    GoRules.Evaluate(trial);
                    bool finalEnemyEye = _board.GetCell(pos).EyeSide == GameSide.Enemy;

                    // 最后一眼中的突入棋天然零气；我方零气仍可反击，不能用通用安全筛选把明确授权的破眼永远挡掉。
                    if ((copy.IsLocked && !finalEnemyEye) || !PreservesPlayerFormation(trial, finalEnemyEye ? piece : null))
                    {
                        continue;
                    }
                    int score = PlayerPositionScore(trial, piece, pos, distance);

                    if (score > bestScore)
                    {
                        best = pos;
                        bestScore = score;
                    }
                }
            }
            if (best == piece.Pos)
            {
                return false;
            }
            breaksEye = _board.GetCell(best).EyeSide == GameSide.Enemy;
            return true;
        }
        /// <summary>每颗棋一台机器；回合结束统一释放，不持有场景对象。</summary>
        private readonly Dictionary<int, PlayerAI> _playerAI = new Dictionary<int, PlayerAI>();
        /// <summary>沿用数量作为当前我方 AI 数量，从同一处读取该值。</summary>
        public int PlayerAICount => _playerAI.Count;

        /// <summary>集中处理我方所有者，供远征对局调用。</summary>
        private sealed class PlayerOwner : IPlayerAIOwner
        {
            /// <summary>供远征对局执行业务操作和读取状态的服务引用。</summary>
            private readonly BattleService _service;
            /// <summary>提供远征对局中场上角色的当前值。</summary>
            public Piece Actor
            {
                get;
            }
            /// <summary>远征对局读取的阶段，由当前实例提供。</summary>
            public GamePhase Phase => _service.Phase;
            /// <summary>用给定的服务、场上角色建立我方所有者的初始状态。</summary>
            public PlayerOwner(BattleService service, Piece actor)
            {
                _service = service;
                Actor = actor;
            }
            /// <summary>把计划移动操作交给 _service.TryPlanPlayerMove，复用远征对局的原有处理。</summary>
            public bool PlanMove(out BoardPos position, out bool breaksEye)
            {
                return _service.TryPlanPlayerMove(Actor, out position, out breaksEye);
            }
            /// <summary>移动当前远征对局。</summary>
            public void Move(BoardPos position)
            {
                _service.CommitPlayerMove(Actor, position);
            }
            /// <summary>把攻击操作交给 _service.StepPlayerAttack，复用远征对局的原有处理。</summary>
            public void Attack(float seconds)
            {
                _service.StepPlayerAttack(Actor, seconds / Balance.BattleTickSeconds);
            }
        }
        /// <summary>确保可用我方 AI。</summary>
        private PlayerAI EnsurePlayerAI(Piece piece)
        {
            if (!_playerAI.TryGetValue(piece.Id, out PlayerAI ai))
            {
                ai = new PlayerAI(new PlayerOwner(this, piece));
                _playerAI.Add(piece.Id, ai);
            }
            return ai;
        }
        /// <summary>按真实占格提交；最后再检查眼位硬规则，不能因先前试算合法而跳过提交门槛。</summary>
        private void CommitPlayerMove(Piece piece, BoardPos position)
        {
            if (!EyeTactics.CanEnter(_board, position, piece.Size, GameSide.Player, piece.Def.IsRanged)
                || !_board.Move(piece, position, respectEnemyEyes: false))
            {
                throw new InvalidOperationException("玩家AI移动预检与提交不一致");
            }
            RefreshGoState();
            RevEvent.DispatchEvent<int>(Events.PieceMoved, piece.Id);
        }
        /// <summary>原有规则夹具复用此入口；规划和提交与状态机一致，不另造测试用移动算法。</summary>
        private void TryPlayerTacticalMove(Piece piece)
        {
            if (TryPlanPlayerMove(piece, out BoardPos position, out bool breaksEye))
            {
                CommitPlayerMove(piece, position);
            }
        }

        /// <summary>停止我方 AI，结束上一次操作留下的运行状态。</summary>
        private void StopPlayerAI()
        {
            foreach (PlayerAI ai in _playerAI.Values)
            {
                ai.Dispose();
            }
            _playerAI.Clear();
        }
        /// <summary>开发态观察真实状态及最近切换原因；只查询，不允许强制修改AI状态。</summary>
        public string PlayerAIStatus()
        {
            var result = new StringBuilder();
            foreach (KeyValuePair<int, PlayerAI> entry in _playerAI)
            {
                var history = entry.Value.History;
                result.AppendLine("#" + entry.Key + " " + entry.Value.State + " " + (history.Length == 0 ? "" : history[history.Length - 1].Reason));
            }
            return result.ToString();
        }
        /// <summary>返回远征对局的最近敌方距离结果。</summary>
        private int NearestEnemyDistance(BoardPos pos, int size)
        {
            int nearest = _board.Size * 2;
            foreach (Piece enemy in _enemyPieces)
            {
                if (enemy.IsAlive)
                {
                    nearest = Math.Min(nearest, BodyDistance(pos, size, enemy));
                }
            }
            return nearest;
        }
        /// <summary>以下权重仅是算法相对排序，不是伤害/距离/冷却数值。围住整块的收益高于追击落单者。</summary>
        private int PlayerPositionScore(BoardModel trial, Piece actor, BoardPos pos, int enemyDistance)
        {
            if (actor.Def.IsRanged)
            {
                int friendlyDistance = _board.Size;
                foreach (Piece ally in _playerPieces)
                {
                    if (ally.IsAlive && ally != actor)
                    {
                        friendlyDistance = Math.Min(friendlyDistance, BodyDistance(pos, actor.Size, ally));
                    }
                }
                int range = Balance.AttackProfile(actor.Def.Kind).Range;
                // 距离收益在射程边缘达到峰值，超过射程反而扣分；权重只用于候选排序，不参与伤害。
                int rangeScore = enemyDistance <= range ? enemyDistance : range - (enemyDistance - range);
                return rangeScore * 100 - friendlyDistance * 8;
            }
            int score = -enemyDistance * 60;
            foreach (Piece enemy in _enemyPieces)
            {
                if (!enemy.IsAlive)
                {
                    continue;
                }
                Piece candidate = trial.FindPiece(enemy.Id);

                if (candidate == null)
                {
                    continue;
                }
                if (candidate.IsLocked && !enemy.IsLocked)
                {
                    score += 2000;
                }
                score += Math.Max(0, enemy.Liberties - candidate.Liberties) * 100;

                if (BodyDistance(pos, actor.Size, enemy) == 1)
                {
                    score += 150 + (enemy.ConnectedCells <= enemy.Size * enemy.Size ? 180 : 0);
                }
            }
            return score;
        }
    }
}
