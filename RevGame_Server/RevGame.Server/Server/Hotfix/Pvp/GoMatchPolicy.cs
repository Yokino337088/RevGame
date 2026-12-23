namespace Fantasy;

/// <summary>围棋对局的初始分和 Elo 结算规则。</summary>
internal static class GoMatchPolicy
{
    /// <summary>客户端尚无本地棋力分时使用的排队起始分。</summary>
    public const int InitialRating = 1500;
    /// <summary>Elo 更新系数，控制实际结果偏离预期时的调分幅度。</summary>
    private const int EloK = 32;

    /// <summary>将排队分数换算成黑方预期胜率，房间只需要保留这个结算参数。</summary>
    public static double BlackExpectedResult(int blackRating, int whiteRating)
    {
        // 双方同分时黑方预期得分为 0.5，白方分数越高，黑方预期越低。
        return 1.0 / (1.0 + Math.Pow(10.0, (whiteRating - blackRating) / 400.0));
    }

    /// <summary>按实际胜负计算黑方本局 Elo 分差。白方取相反值，和棋结果取 0.5。</summary>
    public static int BlackRatingDelta(double expectedBlackResult, double actualBlackResult)
    {
        return (int)Math.Round(EloK * (actualBlackResult - expectedBlackResult), MidpointRounding.AwayFromZero);
    }
}
