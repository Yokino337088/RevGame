using Revolution;

namespace RevGame.PreviewCases
{
    /// <summary>只在云端临时编译的低频业务变化稿，不进入游戏工程或真实发布目录。</summary>
    public static class GameRules
    {
        /// <summary>开局把盾牌排在第一位。只改变一个合法的顺序编号。</summary>
        [RevPatchable("Endless.OpeningOrder")]
        public static int OpeningOrder(int formation)
        {
            return 2;
        }

        /// <summary>章末有其他候选时收窄眼位石的出场机会，不能放宽原生解锁资格。</summary>
        [RevPatchable("Campaign.OfferEyeStone")]
        public static bool OfferEyeStone(int chapter, int campaigns, bool hasLockedPieces)
        {
            return !hasLockedPieces || chapter >= 3;
        }

        /// <summary>在原判定外新增分支，验证非预制结构也能解释执行。</summary>
        [RevPatchable("Campaign.Outnumbered")]
        public static bool Outnumbered(int friendly, int enemy, int factor)
        {
            if (friendly == 1 && enemy >= 2)
            {
                return true;
            }
            return friendly * factor < enemy;
        }

        /// <summary>测试传入非法零章号，触发算术拒绝，随后只能使用宿主的原判断。</summary>
        [RevPatchable("Menu.Recommend")]
        public static bool Recommend(int chapter, int unlocked, bool available, bool completed, bool alreadyChosen)
        {
            return unlocked / chapter >= 1 && available && !completed && !alreadyChosen;
        }
    }
}
