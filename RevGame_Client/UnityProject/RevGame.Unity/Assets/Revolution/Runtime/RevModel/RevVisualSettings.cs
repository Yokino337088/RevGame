using System;
using UnityEngine;

namespace Revolution
{
    /// <summary>玩家可以跟随设备，也可以单独挑选画面或特效的工作量。档位不参与帧率请求。</summary>
    public enum RevVisualLevel
    {
        /// <summary>跟随当前自适应档。</summary>
        Auto,
        /// <summary>减少装饰开销。</summary>
        Low,
        /// <summary>平衡清晰度与持续负载。</summary>
        Medium,
        /// <summary>允许完整表现预算。</summary>
        High
    }

    /// <summary>可独立关闭的非规则表现，零值保留原有反馈。</summary>
    [Flags]
    public enum RevVisualMute
    {
        /// <summary>全部开启。</summary>
        None = 0,
        /// <summary>停止环境背景动画。</summary>
        Background = 1,
        /// <summary>隐藏伤害数字。</summary>
        Damage = 2,
        /// <summary>关闭画面抖动。</summary>
        Shake = 4,
        /// <summary>抑制技能装饰闪光，仍需显示危险范围和命中。</summary>
        Flash = 8
    }

    /// <summary>不可变的选择或生效快照。默认值代表双自动，热保护只改变生效值。</summary>
    public readonly struct RevVisualOptions : IEquatable<RevVisualOptions>
    {
        /// <summary>世界画面的清晰度。</summary>
        public RevVisualLevel Quality { get; }
        /// <summary>普通特效密度。</summary>
        public RevVisualLevel Effects { get; }
        /// <summary>已关闭的独立表现。</summary>
        public RevVisualMute Muted { get; }

        /// <summary>构造一组合法偏好，不接受未知开关或档位。</summary>
        public RevVisualOptions(RevVisualLevel quality, RevVisualLevel effects, RevVisualMute muted)
        {
            if ((uint)quality > 3 || (uint)effects > 3 || (uint)muted > 15)
            {
                throw new ArgumentOutOfRangeException(nameof(quality), "画面或特效参数超出范围");
            }
            Quality = quality;
            Effects = effects;
            Muted = muted;
        }

        /// <summary>热点只读位掩码，不做枚举装箱。</summary>
        public bool Enabled(RevVisualMute feature) => (Muted & feature) == 0;

        /// <summary>保留其它选择，仅改变一个或一组开关。</summary>
        public RevVisualOptions WithEnabled(RevVisualMute feature, bool enabled)
        {
            return new RevVisualOptions(Quality, Effects, enabled ? Muted & ~feature : Muted | feature);
        }

        /// <summary>业务提供三档容量；没有设备宿主时保留原完整预算。</summary>
        public int EffectBudget(int low, int medium, int high)
        {
            return Effects == RevVisualLevel.Low ? low : Effects == RevVisualLevel.Medium ? medium : high;
        }

        /// <summary>双自动分别跟随当前建议，手选不随自动波动，只受临时保护上限影响。</summary>
        public RevVisualOptions Resolve(RevVisualLevel quality, RevVisualLevel effects, RevVisualLevel limit)
        {
            if (quality < RevVisualLevel.Low || quality > RevVisualLevel.High || effects < RevVisualLevel.Low ||
                effects > RevVisualLevel.High || limit < RevVisualLevel.Low || limit > RevVisualLevel.High)
            {
                throw new ArgumentOutOfRangeException(nameof(limit));
            }
            var q = Quality == RevVisualLevel.Auto ? quality : Quality;
            var e = Effects == RevVisualLevel.Auto ? effects : Effects;
            return new RevVisualOptions(q > limit ? limit : q, e > limit ? limit : e, Muted);
        }

        /// <summary>两个二位档与四个开关合并为一个设备偏好键，重置只提交一次。</summary>
        internal int Packed => (int)Quality | ((int)Effects << 2) | ((int)Muted << 4);

        /// <summary>从设备键解码，异常的旧值按默认偏好处理。</summary>
        internal static RevVisualOptions Decode(int value)
        {
            return (uint)value > 255 ? default : new RevVisualOptions((RevVisualLevel)(value & 3),
                (RevVisualLevel)((value >> 2) & 3), (RevVisualMute)(value >> 4));
        }

        /// <summary>用于偏好去重和比较实际生效档。</summary>
        public bool Equals(RevVisualOptions other) => Packed == other.Packed;
    }

    /// <summary>设备级偏好由启动宿主持有。宿主提供设备建议和保护边界，业务分配像素、音画与对象额度。</summary>
    public sealed class RevVisualSettings : IDisposable
    {
        /// <summary>只保存玩家选择，自动试档、热保护和设备推荐均不写入偏好键。</summary>
        private readonly RevModelStore<RevVisualOptions> _model;
        /// <summary>玩家的原始选择。</summary>
        public RevVisualOptions Choice => _model.Read();
        /// <summary>当前实际可用的两项预算及开关。</summary>
        public RevVisualOptions Effective { get; private set; }
        /// <summary>设备启动建议，供设置页说明。</summary>
        public RevVisualLevel Recommended { get; }
        /// <summary>自动画面档，允许随持续负载变化。</summary>
        public RevVisualLevel AutoQuality { get; private set; }
        /// <summary>自动反馈档，可与世界像素试验分离。</summary>
        public RevVisualLevel AutoEffects { get; private set; }
        /// <summary>设备保护上限，无保护时传 High。</summary>
        public RevVisualLevel Limit { get; private set; }
        /// <summary>参数为真代表玩家改了设置，为假代表设备预算变化。由订阅者管理生命周期。</summary>
        public event Action<bool> Changed;

        /// <summary>空键用于隔离测试和编辑器预览，非空键按设备保存。首次可传入旧开关的迁移结果。</summary>
        public RevVisualSettings(string key, RevVisualLevel recommended, RevVisualOptions initial = default)
        {
            if (recommended < RevVisualLevel.Low || recommended > RevVisualLevel.High)
            {
                throw new ArgumentOutOfRangeException(nameof(recommended));
            }
            Recommended = recommended;
            _model = string.IsNullOrEmpty(key) ? RevModel.Create(initial) :
                RevModel.CreatePersistent(() => RevVisualOptions.Decode(PlayerPrefs.GetInt(key, initial.Packed)),
                    (in RevVisualOptions value) =>
                    {
                        PlayerPrefs.SetInt(key, value.Packed);
                        PlayerPrefs.Save();
                    });
            SetDevice(recommended, recommended, RevVisualLevel.High);
        }

        /// <summary>更新推荐计划，只有实际表现或边界变化才通知界面。</summary>
        public void SetDevice(RevVisualLevel quality, RevVisualLevel effects, RevVisualLevel limit)
        {
            var next = Choice.Resolve(quality, effects, limit);
            bool changed = !Effective.Equals(next) || Limit != limit;
            AutoQuality = quality;
            AutoEffects = effects;
            Limit = limit;
            Effective = next;
            if (changed)
            {
                Changed?.Invoke(false);
            }
        }

        /// <summary>一次提交整组偏好，重复点击不触发重建。</summary>
        public void Set(RevVisualOptions choice)
        {
            if (_model.Set(choice))
            {
                Effective = choice.Resolve(AutoQuality, AutoEffects, Limit);
                Changed?.Invoke(true);
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>通过不写设备键的独立模型检查双档、临时保护、去重与恢复自动。</summary>
        public static string CheckBudget()
        {
            using var isolated = new RevVisualSettings(null, RevVisualLevel.Medium);
            int changes = 0;
            // 只计玩家提交，不把临时保护计入偏好写入。
            isolated.Changed += manual =>
            {
                if (manual)
                {
                    changes++;
                }
            };
            var custom = new RevVisualOptions(RevVisualLevel.High, RevVisualLevel.Low, RevVisualMute.Flash);
            isolated.Set(custom);
            isolated.Set(custom);
            isolated.SetDevice(RevVisualLevel.Low, RevVisualLevel.High, RevVisualLevel.Medium);
            if (changes != 1 || !isolated.Choice.Equals(custom) || isolated.Effective.Quality != RevVisualLevel.Medium ||
                isolated.Effective.EffectBudget(1, 2, 3) != 1 || isolated.Effective.Enabled(RevVisualMute.Flash))
            {
                throw new InvalidOperationException("视觉偏好去重或保护错误");
            }
            isolated.SetDevice(RevVisualLevel.Low, RevVisualLevel.High, RevVisualLevel.High);
            if (!isolated.Effective.Equals(custom) || !RevVisualOptions.Decode(custom.Packed).Equals(custom))
            {
                throw new InvalidOperationException("偏好还原失败");
            }
            isolated.Set(default);
            if (isolated.Effective.Quality != RevVisualLevel.Low || isolated.Effective.Effects != RevVisualLevel.High ||
                isolated.Effective.Muted != RevVisualMute.None)
            {
                throw new InvalidOperationException("恢复自动错误");
            }
            return "双档独立、去重、临时保护及恢复自动通过";
        }

        /// <summary>仅开发环境注册隔离检查，不改变玩家选择。</summary>
        [RevGMEntry("表现预算")]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterCheck()
        {
            RevGM.Register("画面/预算规则检查", "隔离模型验证画质和特效独立，热保护不改偏好", args => CheckBudget());
        }
#endif

        /// <summary>关闭设置时提交最后一次合并写入。</summary>
        public void Flush() => _model.Flush();

        /// <summary>窗口退出时归还模型并解除订阅。</summary>
        public void Dispose()
        {
            Changed = null;
            _model.Dispose();
        }
    }
}
