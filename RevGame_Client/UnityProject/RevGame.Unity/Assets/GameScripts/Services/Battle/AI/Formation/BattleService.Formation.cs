// 整队归战斗服务拥有；规划、占格、规则刷新、事实事件按顺序提交，DOTween不参与规则。
using System;
using System.Collections.Generic;
using RevGame.Battle;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using Revolution;

namespace RevGame.Services
{
    /// <summary>本部分集中实现战斗服务中的阵型相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class BattleService
    {
        // 下一次允许规划的战斗秒数；新回合设为首个整队窗口，使用模型时钟所以暂停不会消耗冷却。
        private float _nextFormationAt;
        // 服务自有结果缓冲，每次Plan会清空；不把这份可变列表暴露给表现层或事件监听器。
        private readonly List<FormationMove> _formationMoves = new List<FormationMove>(81);

#if UNITY_5_3_OR_NEWER
        /// <summary>当前服务的整队草稿，切回合时依赖版本校验。</summary>
        public readonly RangedFormationPlanner.Draft FormationDraft = new RangedFormationPlanner.Draft();
        /// <summary>独立记录领主覆盖行的成本。</summary>
        private readonly RevSliceCost _skillCost = new RevSliceCost();

        /// <summary>在相邻固定步间提前填充实盘已有的只读射界缓存，查询时仍由原入口复核。</summary>
        private sealed class AimDraft : IRevFrameWork
        {
            /// <summary>当前服务独占名单，禁止跨场景借用。</summary>
            internal BattleService Owner;
            /// <summary>本轮射界准备所依赖的占格版本。</summary>
            internal int Version = -1;
            /// <summary>双方名单的连续位置。</summary>
            internal int Cursor;
            /// <summary>单次只检查一枚棋的射界。</summary>
            public bool Step()
            {
                int players = Owner._playerPieces.Count;
                int end = players + Owner._enemyPieces.Count;
                if (Cursor >= end)
                {
                    return true;
                }
                var piece = Cursor < players ? Owner._playerPieces[Cursor] : Owner._enemyPieces[Cursor - players];
                Cursor++;
                if (piece.IsAlive && !piece.IsBoss && MoveRules.CanAttack(piece))
                {
                    MoveRules.GetAttackTargets(Owner._board, piece, _cells);
                }
                return Cursor >= end;
            }
            /// <summary>业务只消费棋盘自身的版本化缓存，不发布这个临时数组。</summary>
            private readonly List<RevGame.Core.BoardPos> _cells = new List<RevGame.Core.BoardPos>(81);
        }

        /// <summary>射界准备器和成本历史归当前服务。</summary>
        private readonly AimDraft _aim = new AimDraft();
        /// <summary>射界步骤独立计费。</summary>
        private readonly RevSliceCost _aimCost = new RevSliceCost();

        /// <summary>仅在即将触发整队的上一个固定步内预排。技能预警先领预算。</summary>
        public void PrepareTactics(int frame)
        {
            if (Phase != GamePhase.Battle)
            {
                FormationDraft.Cancel();
                return;
            }
            if (_board.SkillCoverage.Pending)
            {
                RevFrameScheduler.Shared.RunPredicted(frame, _board.SkillCoverage, 3, .15, _skillCost);
            }
            if (_aim.Version != _board.TopologyVersion)
            {
                _aim.Version = _board.TopologyVersion;
                _aim.Owner = this;
                _aim.Cursor = 0;
            }
            float next = _battleElapsed + Balance.BattleSimulationStepSeconds;
            if (Balance.RangedFormationEnabled && next >= _nextFormationAt && _playerPieces.Count >= Balance.RangedFormationMinCount &&
                FormationDraft.Arm(_board, next, Balance.RangedFormationMinCount, Balance.PlayerRetreatDistance))
            {
                RevFrameScheduler.Shared.RunPredicted(frame, FormationDraft, 8, .35, FormationDraft.Cost);
            }
            if (_aim.Cursor < _playerPieces.Count + _enemyPieces.Count)
            {
                RevFrameScheduler.Shared.RunPredicted(frame, _aim, 2, .12, _aimCost);
            }
        }
#endif
        /// <summary>固定模拟步中执行；先完成全部模型变化再派发事实事件，失败显式抛出以暴露预检契约破坏。</summary>
        private void TryArrangeRangedFormation()
        {
            if (!Balance.RangedFormationEnabled || _battleElapsed < _nextFormationAt)
            {
                return;
            }
            _nextFormationAt = _battleElapsed + Balance.RangedFormationSeconds;
#if UNITY_5_3_OR_NEWER
            if (!FormationDraft.Take(_board, _battleElapsed, Balance.RangedFormationMinCount, Balance.PlayerRetreatDistance, _formationMoves))
#endif
            {
                RangedFormationPlanner.Plan(_board, _battleElapsed, Balance.RangedFormationMinCount, Balance.PlayerRetreatDistance, _formationMoves);
            }
            foreach (FormationMove move in _formationMoves)
            {
                Piece piece = _board.FindPiece(move.PieceId);

                if (piece == null || !_board.Move(piece, move.Position))
                {
                    throw new InvalidOperationException("自动整队预检与提交不一致");
                }
                // 本轮整队后不立刻被常规后撤推翻；也给玩家手动覆盖留下清晰窗口。
                piece.NextMoveAt = _battleElapsed + Balance.PlayerMoveSeconds;
                RefreshGoState();
            }
            // 全部占格和气眼稳定后再通知显示，监听器不会看到一半旧阵型一半新阵型。
            foreach (FormationMove move in _formationMoves)
            {
                RevEvent.DispatchEvent<int>(Events.PieceFormationMoved, move.PieceId);
                RevEvent.DispatchEvent<int>(Events.PieceMoved, move.PieceId);
            }
        }
    }
}
