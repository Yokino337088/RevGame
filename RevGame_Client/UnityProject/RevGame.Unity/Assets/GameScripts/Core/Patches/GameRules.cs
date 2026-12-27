using System;
using Revolution;

namespace RevGame.Patches
{
    /// <summary>
    /// 只计算数值与选择，方法体可独立签发。调用方继续持有场景、动画、随机源和存档。
    /// 接口或方法编号改变需要重新生成调用桥并更新客户端，不能向旧版强推陌生签名。
    /// </summary>
    public static class GameRules
    {
        /// <summary>短设置页签按按钮高度保持星标比例。宽度不足时仍由绘制代码收紧切片。</summary>
        [RevPatchable("UI.ChoiceScale")]
        public static float ChoiceScale(float height, float sourceHeight)
        {
            return height / sourceHeight;
        }

        /// <summary>行底板只调整显示边距，源图片的采样位置由绘制器维护。</summary>
        [RevPatchable("UI.PanelBorder")]
        public static float PanelBorder(float border)
        {
            return border * .70f;
        }

        /// <summary>返回资源页按钮的设计宽度，影响行内按钮而不改下载组和点击处理。</summary>
        [RevPatchable("UI.DownloadWidth")]
        public static float DownloadWidth(bool chapter)
        {
            return 200f;
        }

        /// <summary>下载文字为箭头留空。完成或取消时由宿主将文字居中。</summary>
        [RevPatchable("UI.DownloadText")]
        public static float DownloadText(bool completed, bool active)
        {
            return completed || active ? 0f : 24f;
        }

        /// <summary>安全框额外水平空间的利用率，最终位移仍由设备安全区限定。</summary>
        [RevPatchable("UI.SidebarSpread")]
        public static float SidebarSpread(float safeWidth, float designWidth)
        {
            return .8f;
        }

        /// <summary>仅决定是否给未完成的可用章节显示推荐标记，实际解锁由进度服务判断。</summary>
        [RevPatchable("Menu.Recommend")]
        public static bool Recommend(int chapter, int unlocked, bool available, bool completed, bool alreadyChosen)
        {
            return available && !completed && !alreadyChosen;
        }

        /// <summary>每次换对白只算一次总打字时长。字形边界、跳过、剧情状态仍由原控件处理。</summary>
        [RevPatchable("Story.TypingSeconds")]
        public static float TypingSeconds(int count, float perSecond, bool opening)
        {
            return count / perSecond;
        }

        /// <summary>气泡在本机按文字宽度补内边距，不触碰聊天协议、排序或对局状态。</summary>
        [RevPatchable("Online.BubbleWidth")]
        public static float BubbleWidth(float textWidth, bool mine)
        {
            return textWidth + 46f;
        }

        /// <summary>无尽模式当前等级的经验门槛。三个系数继续来自本版 Excel 表。</summary>
        [RevPatchable("Endless.ExperienceNeeded")]
        public static int ExperienceNeeded(int level, int basis, int linear, int quadratic)
        {
            return basis + linear * level + quadratic * level * level;
        }

        /// <summary>传入已经抽好的三个候选编号，仅返回下标。默认维持优先领取第一项的规则。</summary>
        [RevPatchable("Endless.UpgradeChoice")]
        public static int UpgradeChoice(int first, int second, int third, int level, int formation, float health, float maxHealth)
        {
            return 0;
        }

        /// <summary>刷怪间隔按是否处于高峰、当前适应预算和密度调整。每步上限与队列容量仍由调度器管。</summary>
        [RevPatchable("Endless.SpawnInterval")]
        public static float SpawnInterval(float interval, bool peak, float peakFactor, float budget, float density)
        {
            return interval * (peak ? peakFactor : 1f) / (budget * density);
        }

        /// <summary>无尽领主只在选招时调整一次抽取结果，使用原始随机数，合法技能集合由服务筛选。</summary>
        [RevPatchable("Boss.SkillRoll")]
        public static int SkillRoll(int roll, int weight, int chapter, int wave)
        {
            return roll;
        }

        /// <summary>是否触发奖励的劣势加权。权重取值、抽签与领取仍由远征服务统一处理。</summary>
        [RevPatchable("Campaign.Outnumbered")]
        public static bool Outnumbered(int friendly, int enemy, int factor)
        {
            return friendly * factor < enemy;
        }

        /// <summary>按章节进程和存活人数计算积分倍率，只在原有缓存失效后求值。</summary>
        [RevPatchable("Campaign.ScoreMultiplier")]
        public static float ScoreMultiplier(int progress, int alive, float roundGrowth, float pieceGrowth, float cap)
        {
            return Math.Min(cap, (1f + progress * roundGrowth) * (1f + Math.Max(0, alive - 1) * pieceGrowth));
        }

        /// <summary>支援冷却到期后从现有轮换表选一项，不能越过每轮上限或绕开实际目标检查。</summary>
        [RevPatchable("Campaign.SupportIndex")]
        public static int SupportIndex(int used, int count, int chapter, int round)
        {
            return used % count;
        }

        /// <summary>决定 Boss 入场或胜利横幅的最大缩放，DOTween 继续管理动画时钟。</summary>
        [RevPatchable("Boss.IntroScale")]
        public static float IntroScale(bool victory)
        {
            return victory ? 1.06f : 1.12f;
        }

        /// <summary>横幅放大、停顿和收回的时长，单位秒。静音震动时依旧保留停顿。</summary>
        [RevPatchable("Boss.BannerSeconds")]
        public static float BannerSeconds(bool victory, int phase)
        {
            if (phase == 0)
            {
                return victory ? .27f : .30f;
            }
            if (phase == 1)
            {
                return victory ? .28f : .25f;
            }
            return victory ? .15f : .18f;
        }

        /// <summary>横幅允许播放震动时的额外条件，玩家和设备保护的开关具有更高优先级。</summary>
        [RevPatchable("Boss.BannerShake")]
        public static bool BannerShake(bool victory, int chapter)
        {
            return true;
        }
    }
}
