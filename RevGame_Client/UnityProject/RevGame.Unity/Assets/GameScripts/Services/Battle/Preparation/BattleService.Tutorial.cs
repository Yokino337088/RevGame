using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using Revolution;

namespace RevGame.Services
{
    /// <summary>本部分集中实现战斗服务中的教学相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class BattleService
    {
        /// <summary>
        /// 首次第一章的教学开局：沿用BeginCampaign的阶段/增益复位，仅把初始阵型换成一口气的可读布局。
        /// 所有棋子属于正式名单和BoardModel，血攻来自PieceCatalog表；之后落子、战斗和死亡沿用正式规则。
        /// 场景交付前指定教学阵型和较短的准备时钟，奖励与进度仍由实际流程提交。
        /// </summary>
        public void ConfigureTutorialOpening()
        {
            if (Phase != GamePhase.Prepare || Chapter != 1 || Round != 1)
            {
                throw new System.InvalidOperationException("教学布局只能用于第一章首轮准备期");
            }
            _tutorialPreparation = true;
            StopEnemyAI();
            _board.Reset();
            _playerPieces.Clear();
            _enemyPieces.Clear();
            AddTutorialPiece(GameSide.Enemy, TutorialBoardLayout.EnemyPosition);
            AddTutorialPiece(GameSide.Player, TutorialBoardLayout.AllyPosition);
            AddTutorialPiece(GameSide.Player, new BoardPos(5, 4));
            AddTutorialPiece(GameSide.Player, new BoardPos(4, 5));
            _hand.Clear();
            // 六张真实一星手牌保留正式手牌槽；第一张必为剑士，避免随机大体型牌放不进教学气口。
            for (int i = 0; i < Consts.MaxHandSize; i++)
            {
                _hand.Add(PieceKind.Swordman, StarTier.One);
            }
            RefreshGoState();
        }
        /// <summary>添加教学棋子。</summary>
        private void AddTutorialPiece(GameSide side, BoardPos pos)
        {
            var piece = new Piece(_nextPieceId++, PieceCatalog.Get(PieceKind.Swordman, StarTier.One), side, size: 1);

            if (!_board.Place(piece, pos))
            {
                throw new System.InvalidOperationException("教学棋子落点冲突：" + pos);
            }
            if (side == GameSide.Player)
            {
                _playerPieces.Add(piece);
            }
            else
            {
                _enemyPieces.Add(piece);
            }
        }
    }
}
