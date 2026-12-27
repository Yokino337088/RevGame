using Revolution;

namespace RevGame.Patches
{
    /// <summary>只在云端临时编译成补丁的变化稿，不进入游戏工程或真实发布目录。</summary>
    public static class GameRules
    {
        /// <summary>只改变原有乘法系数，与基础版本使用相同调用约定。</summary>
        [RevPatchable("UI.PanelBorder")]
        public static float PanelBorder(float border)
        {
            return border * .625f;
        }

        /// <summary>从三项中优先选择符合条件的第三项。合法性仍由游戏提交服务负责。</summary>
        [RevPatchable("Endless.UpgradeChoice")]
        public static int UpgradeChoice(int first, int second, int third, int level, int formation, float health, float maxHealth)
        {
            if (third >= 12 && level >= 3 && health * 2f > maxHealth)
            {
                return 2;
            }
            return 0;
        }

        /// <summary>增加分支，检查设备没有为这一分支预制静态模板时仍能执行。</summary>
        [RevPatchable("Endless.ExperienceNeeded")]
        public static int ExperienceNeeded(int level, int basis, int linear, int quadratic)
        {
            if (level >= 20)
            {
                return basis + 2 * linear * level;
            }
            return basis + linear * level + quadratic * level * level;
        }

        /// <summary>第一个输入为零时故意失败。预期返回原始安全函数的结果。</summary>
        [RevPatchable("Campaign.SupportIndex")]
        public static int SupportIndex(int used, int count, int chapter, int round)
        {
            return round / used;
        }
    }
}
