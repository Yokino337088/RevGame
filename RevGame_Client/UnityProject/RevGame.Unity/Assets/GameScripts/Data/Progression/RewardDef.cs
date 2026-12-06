// ============================================================
// RewardDef.cs —— 三选一里已经抽好的奖励。
// 随机内容在弹窗出现前确定，点击时只消费这份结果，不能在点击后重新抽另一个奖励。
// 标题、说明、强化量都来自 Excel（配置表/关卡与奖励配置.xlsx 的 RewardConfig / RewardBoostConfig）。
// ============================================================
using RevGame.Core;

namespace RevGame.Data
{
    /// <summary>列出配置装配用奖励种类区分的各个取值。</summary>
    public enum RewardKind
    {
        /// <summary>表示奖励种类的阵营强化取值。</summary>
        TeamBoost,
        /// <summary>表示奖励种类的重复手牌取值。</summary>
        DuplicateCard,
        /// <summary>表示奖励种类的新棋子取值。</summary>
        NewPiece,
        /// <summary>表示奖励种类的眼位棋子取值。</summary>
        EyeStone
    }
    /// <summary>列出配置装配用强化种类区分的各个取值。</summary>
    public enum BoostKind
    {
        /// <summary>表示强化种类的攻击取值。</summary>
        Attack,
        /// <summary>表示强化种类的速度取值。</summary>
        Speed,
        /// <summary>表示强化种类的气取值。</summary>
        Liberty
    }
    /// <summary>奖励抽取与强化量的读取入口（权重、解锁条件、永久加成量都在 Excel）。</summary>
    public static class RewardCatalog
    {
        /// <summary>返回配置装配的规则所属结果。</summary>
        internal static RewardRule RuleOf(RewardKind kind)
        {
            return GameConfig.Current.Rewards[kind];
        }
        /// <summary>全队强化的永久加成量：Attack/Speed 为比例（0.1=10%），Liberty 为气数。</summary>
        public static float BoostAmount(BoostKind boost)
        {
            return GameConfig.Current.Boosts[boost].Amount;
        }
        /// <summary>抽取权重：基础权重，人数落后时再加雪中送炭的额外权重。</summary>
        public static int WeightOf(RewardKind kind, bool outnumbered)
        {
            RewardRule rule = RuleOf(kind);
            return rule.Weight + (outnumbered ? rule.OutnumberedBonus : 0);
        }
        /// <summary>本次运行已开局数达到这个值之后，该奖励才会出现（0=一直可出现）。</summary>
        public static int UnlockAfterCampaigns(RewardKind kind)
        {
            return RuleOf(kind).UnlockAfterCampaigns;
        }
    }
    /// <summary>集中处理奖励定义，供配置装配调用。</summary>
    public sealed class RewardDef
    {
        /// <summary>提供配置装配中种类的当前值。</summary>
        public RewardKind Kind
        {
            get;
        }
        /// <summary>提供配置装配中棋子种类的当前值。</summary>
        public PieceKind PieceKind
        {
            get;
        }
        /// <summary>提供配置装配中强化的当前值。</summary>
        public BoostKind Boost
        {
            get;
        }
        /// <summary>提供配置装配中标题的当前值。</summary>
        public string Title
        {
            get;
        }
        /// <summary>提供配置装配中说明的当前值。</summary>
        public string Description
        {
            get;
        }
        /// <summary>用给定的种类、棋子种类、强化建立奖励定义的初始状态。</summary>
        public RewardDef(RewardKind kind, PieceKind pieceKind, BoostKind boost)
        {
            Kind = kind;
            PieceKind = pieceKind;
            Boost = boost;
            RewardRule rule = RewardCatalog.RuleOf(kind);
            Title = rule.Title;

            if (kind == RewardKind.TeamBoost)
            {
                // 全队强化的说明取自强化表，{Amount} 已在装配阶段渲染好。
                Description = GameConfig.Current.Boosts[boost].Detail;
            }
            else
            {
                // 带 {PieceName} 的模板在这里才有具体棋子；装配阶段已校验模板语法，这里占位符缺失会直接抛出。
                string pieceName = PieceCatalog.Get(pieceKind, StarTier.One).DisplayName;
                Description = ConfigText.RenderOrThrow(rule.Detail, "RewardConfig[" + kind + "].Detail", token => token == "PieceName" ? pieceName : null);
            }
        }
    }
}
