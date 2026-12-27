// ============================================================
// ExampleRules.cs —— 作为发布端输入的下一版同签名 C# 示例，与初始规则处在同一兼容范围。
// 位置：Revolution.PatchCompiler/Demo/Changed
// 同时改变边距、积分系数和经验公式，验证普通数值修改与新增逻辑分支的不同路径。
// ============================================================
using System;
using Revolution;

namespace RevPatchRevision
{
    /// <summary>模拟下一个发布批次的完整规则清单。</summary>
    public static class ExampleRules
    {
        /// <summary>调整边距比例，保持乘法和输入位置不变。</summary>
        [RevPatchable("Demo.PanelBorder")]
        public static float PanelBorder(float pixels)
        {
            return pixels * .82f;
        }

        /// <summary>横幅比例不变。</summary>
        [RevPatchable("Demo.IntroScale")]
        public static float IntroScale(bool victory)
        {
            return victory ? 1.06f : 1.12f;
        }

        /// <summary>升级超过十级时给出更平缓的成长曲线，输入和返回类型均不改变。</summary>
        [RevPatchable("Demo.ExperienceNeeded")]
        public static int ExperienceNeeded(int level, int basis, int linear, int quadratic)
        {
            if (level > 10)
            {
                return basis + linear * level + quadratic * 10 * level;
            }
            return basis + linear * level + quadratic * level * level;
        }

        /// <summary>调整升级上限与暴击阈值，验证修改后的常量能直接进入预编译模板。</summary>
        [RevPatchable("Demo.Points")]
        public static int Points(int hits, int level, bool critical, float scale)
        {
            if (hits <= 0 || level < 1)
            {
                return 0;
            }
            int total = hits * Math.Min(level, 12);
            if (critical && level >= 5)
            {
                total += (int)(hits * scale);
            }
            return Math.Max(1, Math.Min(total, 1200));
        }
    }
}
