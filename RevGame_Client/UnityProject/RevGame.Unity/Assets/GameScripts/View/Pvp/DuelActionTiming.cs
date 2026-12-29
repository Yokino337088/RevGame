using RevGame.Pvp.Duel;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>决斗画面与音效共用的逻辑帧时间轴；仅消费快照，命中和伤害仍由原生规则决定。</summary>
    public static class DuelActionTiming
    {
        // 逻辑步对应的秒数，声音追帧和动画导出共用。
        public const float Step = DuelConfig.FrameMs / 1000f;

        /// <summary>原音均为 44.1 kHz，按母带采样点标记。同一时刻只换算一次，不把参考点取整到逻辑帧。</summary>
        private const float SampleRate = 44100f;
        /// <summary>鸦宴在第 13230 个采样处响指，下一逻辑步才允许命中。</summary>
        public const float SnapSeconds = 13230f / SampleRate;
        /// <summary>掠羽切开鸦印后第二道碎晶的起音时刻，单位秒。</summary>
        internal const float MarkEcho = 2500f / SampleRate;
        /// <summary>鸦宴地面金环与第二道冲击音的起点，单位秒。</summary>
        internal const float FlockEcho = 4057f / SampleRate;
        /// <summary>静音、音频设备暂停及编辑器预览时的表现时钟。当前渲染帧内所有调用读到同一个值。</summary>
        internal static float ImpactNow => Time.unscaledTime;

        /// <summary>受击序列每秒 30 张。轻击从收肩图开始，重击定住抬头图，松开约 15 毫秒切到后仰图。</summary>
        internal static float HitPoseTime(float hold, float elapsed)
        {
            const float hitRate = 30f;
            float start = hold >= .04f ? 3f / hitRate - .015f : 1f / hitRate;
            return start + Mathf.Max(0, elapsed - hold);
        }

        // 飞鸦第二次振翅、横扫破风、鸦宴响指分别对应起手音轨中的特征时刻。
        public static float ReleaseSeconds(int action)
        {
            return action switch
            {
                2 => .077f,
                4 => .115f,
                3 => SnapSeconds,
                _ => 0
            };
        }

        // 联机等待下一条确认时，位移插值可以到 1，技能接触姿势必须等到真实命中帧。
        public static float Age(int age, float fraction)
        {
            return age + Mathf.Clamp(fraction, 0, .999f);
        }

        // 鸦宴蓄力时压低擂台亮度，按动作秒数回到日光。只影响背景，双方施法取更深的一次。
        public static float Eclipse(int action, int age, float fraction)
        {
            if (action != 3)
            {
                return 0;
            }
            float time = Age(age, fraction) * Step;
            float open = Mathf.SmoothStep(0, 1, time / .21f);
            float close = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.39f, .79f, time));
            return open * (1 - close);
        }

        /// <summary>常态给城镇罩一层淡青，蓄势时收暗到月蚀底色。角色、羽光和操作区独立着色。</summary>
        public static Color ArenaTint(float eclipse)
        {
            return Color.Lerp(new Color(.85f, .87f, .90f), new Color(.22f, .29f, .42f), eclipse);
        }

        // 只消除浮点舍入引起的一帧误差。帧内上限 .999 仍确保未确认时到不了接触图。
        public static int SpriteIndex(int action, float age, int contact, int count)
        {
            float sample = Sample(action, age, contact, count);
            return Mathf.Clamp(Mathf.FloorToInt(sample + .00001f), 0, count - 1);
        }

        // 接触前锁定出手与命中，之后按剩余时长收势。响指前两张留给手指弹开。
        private static float Sample(int action, float age, int contact, int count)
        {
            int hit = DuelConfig.ActionHitFrame(action);
            if (age < hit)
            {
                if (action == 3 && contact > 2)
                {
                    float snap = SnapSeconds / Step;
                    return age < snap ? age * (contact - 2) / snap :
                        contact - 2 + (age - snap) * 2 / (hit - snap);
                }
                return age * contact / hit;
            }
            int recovery = DuelConfig.ActionDuration(action) + 1 - hit;
            return contact + (age - hit) * (count - contact) / recovery;
        }

        // 编辑器反向求每张图的起点，保证 Legacy 片段与实机换帧共用关键时刻。
        public static float KeySeconds(int action, int index, int contact, int count)
        {
            float hit = DuelConfig.ActionHitFrame(action) * Step;
            if (index < contact)
            {
                if (action == 3 && contact > 2)
                {
                    int snapIndex = contact - 2;
                    return index <= snapIndex ? index * SnapSeconds / snapIndex :
                        SnapSeconds + (index - snapIndex) * (hit - SnapSeconds) / 2;
                }
                return index * hit / contact;
            }
            float end = (DuelConfig.ActionDuration(action) + 1) * Step;
            return hit + (index - contact) * (end - hit) / (count - contact);
        }
    }
}
