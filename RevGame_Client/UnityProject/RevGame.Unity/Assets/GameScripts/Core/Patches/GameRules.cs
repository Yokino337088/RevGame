using Revolution;

namespace RevGame.Patches
{
    /// <summary>
    /// 只有调用很少、业务判断常改且不提交状态的规则才能放在这里。
    /// 与 tools/RevPolicy/revpatch_allowlist.json 一一核对，新增入口须先评审、更新桥并发布基础客户端。
    /// 战斗、渲染、网络、进度写入等性能敏感或不可逆路径绝不从这里执行。
    /// </summary>
    public static class GameRules
    {
        /// <summary>选关卡片初次展示时决定推荐标记。实际解锁权限和最多推荐一章由入口控制。</summary>
        [RevPatchable("Menu.Recommend")]
        public static bool Recommend(int chapter, int unlocked, bool available, bool completed, bool alreadyChosen)
        {
            return available && !completed && !alreadyChosen;
        }

        /// <summary>进入章末奖励页时只判断一次是否使用劣势权重。权重、抽签和结算均留在原生服务。</summary>
        [RevPatchable("Campaign.Outnumbered")]
        public static bool Outnumbered(int friendly, int enemy, int factor)
        {
            return friendly * factor < enemy;
        }

        /// <summary>只有已经解锁的眼位石才有机会进入候选池，默认沿用原规则。补丁不能改变解锁进度。</summary>
        [RevPatchable("Campaign.OfferEyeStone")]
        public static bool OfferEyeStone(int chapter, int campaigns, bool hasLockedPieces)
        {
            return true;
        }

        /// <summary>选阵预览和新局发牌前返回排列号。默认 0 沿用原顺序，不能生成额外卡牌。</summary>
        [RevPatchable("Endless.OpeningOrder")]
        public static int OpeningOrder(int formation)
        {
            return 0;
        }

        /// <summary>入口通过教学、回合、通关和重播偏好检查后，决定是否展示本次章前对白。</summary>
        [RevPatchable("Story.ChapterIntro")]
        public static bool ChapterIntro(int chapter, int round, bool replayEnabled)
        {
            return true;
        }
    }
}
