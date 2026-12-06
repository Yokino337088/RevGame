namespace RevGame.Core
{
    /// <summary>真实Boss战胜利的不可变快照。由服务在终局结算后发出一次，演出不再读已移除的棋子。</summary>
    public sealed class BossDefeatedInfo
    {
        /// <summary>保存章节，供游戏配置读取；保存回合，供游戏配置读取；保存首领标识，供游戏配置读取；保存占格边长，供游戏配置读取。</summary>
        public readonly int Chapter, Round, BossId, BodySize;
        /// <summary>保存位置，供游戏配置读取。</summary>
        public readonly BoardPos Position;
        /// <summary>保存章节积分，供游戏配置读取。</summary>
        public readonly long ChapterScore;
        /// <summary>残血封气胜利也播放演出；模型不因此额外扣血或重复加击杀积分。</summary>
        public readonly bool Captured;
        /// <summary>用给定的章节、回合、首领标识建立首领已战败信息的初始状态。</summary>
        public BossDefeatedInfo(int chapter, int round, int bossId, BoardPos position, int bodySize, long score, bool captured)
        { Chapter = chapter; Round = round; BossId = bossId; Position = position; BodySize = bodySize; ChapterScore = score; Captured = captured; }
    }
}
