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
    }
}
#endif
