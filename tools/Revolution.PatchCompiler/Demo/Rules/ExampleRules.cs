// ============================================================
// ExampleRules.cs —— 可直接作为 --source 输入的独立示例。编译器不会把示例数据写入 Unity。
// 位置：Revolution.PatchCompiler/Demo/Rules
// 演示不同场景如何把状态写入和纯计算分开，让内置和补丁实现接受完全相同的参数。
// ============================================================
using System;
using Revolution;

namespace RevPatchExample
{
    /// <summary>输入由宿主读取，输出由宿主决定如何使用，这里无文件、对象和存档访问。</summary>
    public static class ExampleRules
    {
        /// <summary>根据素材边距计算界面显示边距，单位为设计像素。</summary>
        [RevPatchable("Demo.PanelBorder")]
        public static float PanelBorder(float pixels)
        {
            return pixels * .70f;
        }

        /// <summary>不同横幅沿用两套缩放比例。</summary>
        [RevPatchable("Demo.IntroScale")]
        public static float IntroScale(bool victory)
        {
            return victory ? 1.06f : 1.12f;
        }

        /// <summary>用关卡配置中的基数、一次项和二次项计算升级门槛。</summary>
        [RevPatchable("Demo.ExperienceNeeded")]
        public static int ExperienceNeeded(int level, int basis, int linear, int quadratic)
        {
            return basis + linear * level + quadratic * level * level;
        }

        /// <summary>只有在能够获得分数的情况才计算倍率，最终结果受上下限保护。</summary>
        [RevPatchable("Demo.Points")]
        public static int Points(int hits, int level, bool critical, float scale)
        {
            if (hits <= 0 || level < 1)
            {
                return 0;
            }
            int total = hits * Math.Min(level, 10);
            if (critical && level >= 3)
            {
                total += (int)(hits * scale);
            }
            return Math.Max(1, Math.Min(total, 999));
        }
    }
}
