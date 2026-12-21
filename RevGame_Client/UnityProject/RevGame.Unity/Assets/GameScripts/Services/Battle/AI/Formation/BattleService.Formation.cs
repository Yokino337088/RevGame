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
            /// <summary>目标存活和隐藏变化时重扫，不让旧名单占满后续机会。</summary>
            internal int Targets = -1;
            /// <summary>升星和换职业可能改变射界。</summary>
            internal int Roster = -1;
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
                    // 填充正式射界条目即可，不把位置再复制一遍。出手时依然读取最新实盘。
                    MoveRules.HasAttackTargets(Owner._board, piece, _cells);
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

        /// <summary>申报时的阶段，整备与交火不能互借回调。</summary>
        private GamePhase _offeredPhase;
        /// <summary>申报后若已经走过固定步，本轮不再推进旧草稿。</summary>
        private float _offeredTime;

        /// <summary>服务复核阶段、棋面和固定步，流程层另查暂停和离场。提交时还要由各自规则复核实际输入。</summary>
        internal bool TacticsStillCurrent()
        {
            return Phase == _offeredPhase && _battleElapsed == _offeredTime &&
                _aim.Version == _board.TopologyVersion && _aim.Targets == _board.TargetVersion && _aim.Roster == _board.RosterVersion;
        }

        /// <summary>整备期先填射界，战斗期加上下一固定步可能用到的整队和技能覆盖。这里只申报，调度器统一排序。</summary>
        public void PrepareTactics(int frame, Func<bool> valid)
        {
            if (Phase != GamePhase.Battle)
            {
                FormationDraft.Cancel();
                if (Phase != GamePhase.Prepare)
                {
                    return;
                }
            }
            if (_aim.Version != _board.TopologyVersion || _aim.Targets != _board.TargetVersion || _aim.Roster != _board.RosterVersion)
            {
                _aim.Version = _board.TopologyVersion;
                _aim.Targets = _board.TargetVersion;
                _aim.Roster = _board.RosterVersion;
                _aim.Owner = this;
                _aim.Cursor = 0;
            }
            _offeredPhase = Phase;
            _offeredTime = _battleElapsed;
            var scheduler = RevFrameScheduler.Shared;
            int left = _playerPieces.Count + _enemyPieces.Count - _aim.Cursor;
            if (left > 0)
            {
                scheduler.Offer(frame, _aim, _aimCost, RevFramePriority.Speculative, 4, left, 2, .12, valid);
            }
            if (Phase != GamePhase.Battle)
            {
                return;
            }
            float step = Balance.BattleSimulationStepSeconds;
            _board.SkillCoverage.OfferRows(frame, _battleElapsed, step, _skillCost, valid);
            float next = _battleElapsed + step;
            // 逐次相加，保持与 ResolveOneStep 前的浮点时钟一致。提前一轮只在轻载、近期草稿可用时尝试。
            bool early = next < _nextFormationAt;
            if (early)
            {
                if (scheduler.LimitMs <= 1 || FormationDraft.Cost.Probing)
                {
                    return;
                }
                next += step;
            }
            if (Balance.RangedFormationEnabled && next >= _nextFormationAt && _playerPieces.Count >= Balance.RangedFormationMinCount &&
                FormationDraft.Arm(_board, next, Balance.RangedFormationMinCount, Balance.PlayerRetreatDistance))
            {
                // 只在连续轻载的帧放宽每次候选数。下一固定步仍按原先的版本校验提交。
                bool light = scheduler.LimitMs > 1;
                var priority = early ? RevFramePriority.Preparation : RevFramePriority.Due;
                scheduler.Offer(frame, FormationDraft, FormationDraft.Cost, priority, early ? 2 : 1, _playerPieces.Count,
                    early ? 4 : light ? 24 : 8, early ? .18 : light ? .8 : .35, valid);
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
#if UNITY_5_3_OR_NEWER && (UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION)
                // 完整回退也属于正式时刻承担的工作。
                long began = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
                RangedFormationPlanner.Plan(_board, _battleElapsed, Balance.RangedFormationMinCount, Balance.PlayerRetreatDistance, _formationMoves);
#if UNITY_5_3_OR_NEWER && (UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION)
                FormationDraft.Cost.RecordTail(System.Diagnostics.Stopwatch.GetTimestamp() - began);
#endif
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
