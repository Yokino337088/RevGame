#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using RevGame.Battle;
using RevGame.Core;
using RevGame.Data;
using Revolution;

namespace RevGame.Services
{
    public sealed partial class BattleService
    {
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
