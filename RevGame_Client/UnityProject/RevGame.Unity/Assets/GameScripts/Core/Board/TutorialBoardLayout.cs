namespace RevGame.Core
{
    /// <summary>教学开局与输入提示共用固定坐标，战斗服务无需依赖场景流程。</summary>
    public static class TutorialBoardLayout
    {
        /// <summary>教程完成实操后自动开战的等待秒数，教学准备增益也采用这个时间。</summary>
        public const float AutoStartDelaySeconds = 1f;

        /// <summary>实操教学预摆敌棋的坐标，用来演示围住敌棋。</summary>
        public static readonly BoardPos EnemyPosition = new BoardPos(4, 4);
        /// <summary>教程引导玩家封住的气口坐标。</summary>
        public static readonly BoardPos SealPosition = new BoardPos(4, 3);
        /// <summary>教学初始友方棋子的摆放点。</summary>
        public static readonly BoardPos AllyPosition = new BoardPos(3, 4);
        /// <summary>教程给出的移动目标格，用来核对玩家是否学会移棋。</summary>
        public static readonly BoardPos MovePosition = new BoardPos(2, 4);
    }
}
