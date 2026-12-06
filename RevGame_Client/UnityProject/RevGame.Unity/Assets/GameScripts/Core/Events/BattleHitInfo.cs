// ============================================================
// BattleHitInfo.cs —— 一次真实伤害的不可变表现快照。
// 为什么不让界面算血量差：连击可能在同一步扣几次血，死亡后目标还会回池；快照才能保留每一击。
// 只保存数值和棋盘坐标，不引用 Unity 对象，因此独立规则测试也能核对通知内容。
// ============================================================
namespace RevGame.Core
{
    /// <summary>在游戏配置中保存或提交战斗命中信息用到的数据。</summary>
    public readonly struct BattleHitInfo
    {
        /// <summary>保存目标标识，供游戏配置读取。</summary>
        public readonly int TargetId;
        /// <summary>保存位置，供游戏配置读取。</summary>
        public readonly BoardPos Position;
        /// <summary>保存目标尺寸，供游戏配置读取。</summary>
        public readonly int TargetSize;
        /// <summary>保存目标阵营，供游戏配置读取。</summary>
        public readonly GameSide TargetSide;
        /// <summary>保存伤害，供游戏配置读取。</summary>
        public readonly int Damage;
        /// <summary>由真实结算携带，禁止表现层根据伤害大小猜测暴击或技能。</summary>
        public readonly BattleDamageKind DamageKind;
        /// <summary>标记是否具备攻击者。</summary>
        public readonly bool HasAttacker;
        /// <summary>保存来源，供游戏配置读取。</summary>
        public readonly BoardPos Source;
        /// <summary>
        /// 攻击者在本局的唯一编号；0表示环境伤害或旧的表现测试没有提供来源。
        /// 不能用坐标代替编号：玩家可以换位，而公平弹道队列仍需认出同一颗棋子，防止早落棋长期挤掉新棋。
        /// </summary>
        public readonly int SourceId;
        /// <summary>
        /// 是否来自技能或环境事件。它们有自己的爆炸/激光特效，棋盘只显示伤害数字，
        /// 不再额外画一条普通弹道——否则一次范围技能会同时飞出十几根黄色子弹，画面混乱。
        /// </summary>
        public readonly bool FromSkill;
        /// <summary>扣血当刻的职业、占格尺寸与远程标记；死亡或换位后仍使用这一份快照。</summary>
        public readonly PieceKind SourceKind;
        /// <summary>保存来源尺寸，供游戏配置读取。</summary>
        public readonly int SourceSize;
        /// <summary>跟踪游戏配置的来源是否远程是否成立。</summary>
        public readonly bool SourceIsRanged;

        /// <summary>用给定的目标标识、位置、目标尺寸建立战斗命中信息的初始状态。</summary>
        public BattleHitInfo(int targetId, BoardPos position, int targetSize, GameSide targetSide, int damage, bool hasAttacker, BoardPos source, int sourceId = 0, bool fromSkill = false, PieceKind sourceKind = PieceKind.Swordman, int sourceSize = 1, bool sourceIsRanged = false, BattleDamageKind damageKind = BattleDamageKind.Normal)
        {
            TargetId = targetId;
            Position = position;
            TargetSize = targetSize;
            TargetSide = targetSide;
            Damage = damage;
            DamageKind = damageKind;
            HasAttacker = hasAttacker;
            Source = source;
            SourceId = sourceId;
            FromSkill = fromSkill;
            SourceKind = sourceKind;
            SourceSize = sourceSize;
            SourceIsRanged = sourceIsRanged;
        }
    }
}
