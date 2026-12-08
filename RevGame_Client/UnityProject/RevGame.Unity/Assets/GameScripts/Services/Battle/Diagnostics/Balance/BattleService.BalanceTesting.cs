#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using RevGame.Automation;
using RevGame.Battle;
using RevGame.Core;
using RevGame.Data;
using RevGame.Pieces;
using Revolution;

namespace RevGame.Services
{
    /// <summary>本部分集中实现战斗服务中的数值配置测试相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class BattleService
    {
        /// <summary>整轮性能夹具固定消费六张手牌，所有棋子从一星开始并按正式规则升星。</summary>
        private const int ArcherTestCardCount = 6;

        /// <summary>六章 Boss 性能回归统一从二十枚一星弓箭手开战。</summary>
        private const int BossTestArcherCount = 20;

        /// <summary>隔离 Boss 准备局一次布齐固定阵容。先验证全盘落点，保留敌阵、血量和正式开战流程。</summary>
        internal bool DeployBossTestArchers()
        {
            if (!RevServices.GetRequired<StoryProgress>().IsIsolated || !IsBossRound
                || Phase != GamePhase.Prepare || !PreparationGranted || _playerPieces.Count != 0)
            {
                return Reject("请直达目标 Boss 回合，并保持隔离准备阶段的己方棋盘为空");
            }
            PieceDef archer = PieceCatalog.Get(PieceKind.Archer, StarTier.One);
            if (archer == null || !archer.IsRanged || PieceCatalog.PlayerBodySize(StarTier.One) != 1
                || Balance.RangedLimit < BossTestArcherCount)
            {
                return Reject("当前图鉴或远程容量不满足二十枚一星弓箭手");
            }

            // 从棋盘中线向己方后排扫描，每行从中心向两侧展开。只取真实合法的单格，不移动护卫。
            var positions = new List<BoardPos>(BossTestArcherCount);
            int center = Consts.BoardSize / 2;
            for (int y = center; y >= 0 && positions.Count < BossTestArcherCount; y--)
            {
                for (int slot = 0; slot < Consts.BoardSize && positions.Count < BossTestArcherCount; slot++)
                {
                    int distance = (slot + 1) / 2;
                    int x = center + (slot % 2 == 0 ? -distance : distance);
                    var pos = new BoardPos(x, y);
                    if (_board.CanFit(pos, 1, GameSide.Player))
                    {
                        positions.Add(pos);
                    }
                }
            }
            if (positions.Count != BossTestArcherCount)
            {
                return Reject("当前棋盘合法落点不足，未部署任何测试棋子");
            }

            // 直接装配单星阵容，避开手牌额度和成对升星。正式棋子和落子事件仍负责规则与棋盘表现。
            foreach (BoardPos pos in positions)
            {
                Piece piece = AddCheckPiece(GameSide.Player, PieceKind.Archer, pos);
                ApplyPreparationToNewPiece(piece);
                RevEvent.DispatchEvent<int>(Events.PiecePlaced, piece.Id);
            }
            RefreshGoState();
            LastError = string.Empty;
            return true;
        }

        /// <summary>在已就绪的隔离准备局部署六个弓箭手。先核对手牌、远程上限和空间，再沿正式落子提交。</summary>
        internal bool DeploySixArchersForDevelopment()
        {
            if (!RevServices.GetRequired<StoryProgress>().IsIsolated || Phase != GamePhase.Prepare || !PreparationGranted)
            {
                return Reject("需要已就绪的隔离远征准备阶段");
            }
            if (CardsRemaining < ArcherTestCardCount || Hand.Count != ArcherTestCardCount)
            {
                return Reject("需要六张未使用的手牌和六次可用落子额度");
            }
            // 该阵容使用单格一星弓箭手。正常同类牌升星不改变已落棋子的占格。
            if (PieceCatalog.Get(PieceKind.Archer, StarTier.One) == null || PieceCatalog.PlayerBodySize(StarTier.One) != 1)
            {
                return Reject("六弓箭手夹具需要有效的单格一星弓箭手");
            }
            int availableRanged = Balance.RangedLimit;
            foreach (Piece piece in _playerPieces)
            {
                if (piece.IsAlive && piece.Def.IsRanged)
                {
                    availableRanged--;
                }
            }
            if (availableRanged < ArcherTestCardCount)
            {
                return Reject("当前棋盘未留出六个远程名额");
            }

            // 一星只占一格，因此数够六个独立合法格即可保证后续有空间，不必挪动原有棋子。
            int availableCells = 0;
            for (int y = 0; y < Consts.BoardSize && availableCells < ArcherTestCardCount; y++)
            {
                for (int x = 0; x < Consts.BoardSize; x++)
                {
                    if (_board.CanFit(new BoardPos(x, y), 1, GameSide.Player, respectEnemyEyes: false))
                    {
                        availableCells++;
                    }
                }
            }
            if (availableCells < ArcherTestCardCount)
            {
                return Reject("当前棋盘没有六个可落子空格");
            }

            // 替换留在原手牌槽内，随后逐张按现有远程布阵建议选位，由正式落子扣牌并发出表现事件。
            for (int index = 0; index < ArcherTestCardCount; index++)
            {
                if (ReplaceTestHandCard(Hand[index].Id, PieceKind.Archer, StarTier.One) == null)
                {
                    return false;
                }
            }
            for (int index = 0; index < ArcherTestCardCount; index++)
            {
                if (!GameBalanceTactics.ChoosePlacement(this, false, out int cardId, out BoardPos pos, out _, rangedPreference: 1))
                {
                    return Reject("弓箭手布阵时没有合法落点");
                }
                if (!TryPlayCard(cardId, pos))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>由 GameFlow 核对隔离首页后调用，只替换本局随机源并清空旧测试增益。</summary>
        internal void SetBalanceTestSeed(int seed)
        {
            _random = new Random(seed);
            ClearAutomationBoost(this);
        }

        /// <summary>仅为隔离测试替换仍在手中的牌。落子额度、棋盘和当前回合的原始配置由 BattleService 继续管理。</summary>
        internal HandCard ReplaceTestHandCard(int id, PieceKind kind, StarTier star)
        {
            if (!RevServices.GetRequired<StoryProgress>().IsIsolated || Phase != GamePhase.Prepare || !PreparationGranted
                || PieceCatalog.Get(kind, star) == null)
            {
                Reject("需要已准备就绪的隔离测试局和有效棋子类型");
                return null;
            }
            HandCard card = _hand.ReplaceForDevelopment(id, kind, star);
            if (card == null)
            {
                Reject("该手牌编号已不存在");
                return null;
            }
            // 先提交新牌再通知 HUD。清除旧选中编号，避免后续点击沿用测试前的选择。
            if (SelectedCardId == id)
            {
                SelectedCardId = 0;
                RevEvent.DispatchEvent(Events.SelectionChanged);
            }
            LastError = string.Empty;
            RevEvent.DispatchEvent(Events.HandChanged);
            return card;
        }
#if UNITY_EDITOR
        /// <summary>基线失败后的独立回合夹具：按真实关卡表开目标回合，不制造胜利或继承虚假的已通关阵容。</summary>
        public bool BeginBalanceRound(int chapter, int round)
        {
            if (!RevServices.GetRequired<StoryProgress>().IsIsolated)
            {
                throw new InvalidOperationException("仅隔离数值测试可独立造局");
            }
            return BeginCampaignAtRound(chapter, round);
        }
#endif
    }
}
#endif
