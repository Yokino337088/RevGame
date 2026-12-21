#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using RevGame.Battle;
using RevGame.Board;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;

namespace RevGame.Services
{
    /// <summary>给隔离计时入口构建独立的四对六棋盘，绝不移动或重置玩家当前对局。</summary>
    public sealed partial class BattleService
    {
        /// <summary>返回可重复的走位或整队查询。所有棋子和缓冲仅由本次测量持有。</summary>
        internal static Func<int> CreateCpuQuery(bool formation)
        {
            var service = new BattleService(false, 1101);
            service._battleElapsed = 30f;
            for (int i = 0; i < 10; i++)
            {
                bool player = i < 4;
                var kind = i == 0 ? PieceKind.Shield : player ? PieceKind.Archer : PieceKind.Crossbow;
                var piece = new Piece(i + 1, PieceCatalog.Get(kind, StarTier.One), player ? GameSide.Player : GameSide.Enemy);
                var pos = player ? new BoardPos(i * 2, 1) : new BoardPos(i - 3, 7);
                if (!service._board.Place(piece, pos))
                {
                    throw new InvalidOperationException("固定试盘占格失败");
                }
                (player ? service._playerPieces : service._enemyPieces).Add(piece);
            }
            GoRules.Evaluate(service._board);
            if (formation)
            {
                // 在计时窗外先核对完整计划。签名相同也不能代替逐项检查。
                service.CheckFormationSlices();
            }
            var moves = new List<FormationMove>(4);
            // 走位只消耗行动冷却，下一次测量前还原。整队只读原盘，按输出顺序折叠全部落点。
            int Query()
            {
                if (!formation)
                {
                    Piece actor = service._playerPieces[0];
                    actor.NextMoveAt = 0;
                    return service.TryPlanPlayerMove(actor, out BoardPos pos, out bool eye)
                        ? pos.Y * 9 + pos.X + (eye ? 81 : 0) : -1;
                }
                RangedFormationPlanner.Plan(service._board, 30f, 2, 2, moves);
                int result = moves.Count;
                foreach (FormationMove move in moves)
                {
                    result = unchecked(result * 1009 + move.PieceId * 81 + move.Position.Y * 9 + move.Position.X);
                }
                return result;
            }
            return Query;
        }

        /// <summary>独立试盘在复制、行预检和试摆途中到期时，要求整队名单与同步路径逐项相等。冷却改变则整份拒绝。</summary>
        private void CheckFormationSlices()
        {
            var expected = new List<FormationMove>();
            var actual = new List<FormationMove>();
            var draft = new RangedFormationPlanner.Draft();
            int version = _board.TopologyVersion;
            RangedFormationPlanner.Plan(_board, 30f, 2, 2, expected);
            foreach (int stop in new[] { 1, 4, 13, 128 })
            {
                draft.Arm(_board, 30f, 2, 2);
                for (int i = 0; i < stop && !draft.Step(); i++)
                {
                    // 不依赖机器耗时，指定试算块数后模拟固定步到来。
                }
                if (!draft.Take(_board, 30f, 2, 2, actual) || actual.Count != expected.Count || version != _board.TopologyVersion)
                {
                    throw new InvalidOperationException("整队草稿改变了实盘或交付数量");
                }
                for (int i = 0; i < expected.Count; i++)
                {
                    if (expected[i].PieceId != actual[i].PieceId || expected[i].Position != actual[i].Position)
                    {
                        throw new InvalidOperationException("整队草稿改变了落点或提交顺序");
                    }
                }
            }
            Piece actor = _playerPieces[1];
            float saved = actor.NextMoveAt;
            try
            {
                draft.Arm(_board, 30f, 2, 2);
                draft.Step();
                actor.NextMoveAt = saved == 31f ? 32f : 31f;
                if (draft.Take(_board, 30f, 2, 2, actual) || draft.Cost.Used != 4 || draft.Cost.Discarded != 1)
                {
                    throw new InvalidOperationException("整队错误采用了移动冷却已变的草稿");
                }
            }
            finally
            {
                actor.NextMoveAt = saved;
                draft.Cancel();
            }
        }
    }
}
#endif
