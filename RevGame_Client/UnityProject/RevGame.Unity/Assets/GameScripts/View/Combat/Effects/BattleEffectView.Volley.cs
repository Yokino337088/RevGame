using System.Collections.Generic;
using DG.Tweening;
using DG.Tweening.Core;

namespace RevGame.View
{
    /// <summary>等时齐射共用 DOTween 的线性进度。仍由每个原始 SpriteRenderer 显示独立轨迹与拖尾。</summary>
    public sealed partial class BattleEffectView
    {
        /// <summary>由一个竞技场持有。只有同一次同步回执遍历中发射、且实际飞行秒数相同的箭才合并。</summary>
        internal sealed class FlightSet
        {
            /// <summary>时钟按同屏峰值复用。数量不会超过竞技场的活动弹道上限。</summary>
            private readonly List<FlightClock> _clocks = new List<FlightClock>();
            /// <summary>当前回执批次的编号。避免同帧另一轮操作误用已开始的时钟。</summary>
            private long _batch;
            /// <summary>已经省去的独立 Tween 个数，离场清零。</summary>
            internal int Shared { get; private set; }

            /// <summary>开始新的一批真实命中。尚在飞行的旧批次独立完成。</summary>
            internal void Begin()
            {
                _batch++;
            }

            /// <summary>优先找同批、精确等时的时钟，再复用已结束时钟。不同距离的飞行绝不近似合并。</summary>
            internal FlightClock Join(BattleEffectView effect, float duration)
            {
                FlightClock free = null;
                foreach (FlightClock clock in _clocks)
                {
                    if (clock.Idle)
                    {
                        free = clock;
                    }
                    else if (clock.Batch == _batch && clock.Duration == duration)
                    {
                        clock.Add(effect);
                        Shared++;
                        return clock;
                    }
                }
                if (free == null)
                {
                    free = new FlightClock();
                    _clocks.Add(free);
                }
                free.Start(effect, _batch, duration);
                return free;
            }

            /// <summary>先停所有批次再归还活动效果，离场不会补发完成事件。</summary>
            internal void Clear()
            {
                foreach (FlightClock clock in _clocks)
                {
                    clock.Clear();
                }
                Shared = 0;
            }
        }

        /// <summary>一枚时钟只管理自身成员。轨迹、颜色和淡出仍使用原 WriteAnimationProgress。</summary>
        internal sealed class FlightClock
        {
            /// <summary>按发射先后保存当前批次的视图，结束时清空引用。</summary>
            private readonly List<BattleEffectView> _members = new List<BattleEffectView>(4);
            /// <summary>只在创建时绑定一次的起点读取回调。</summary>
            private readonly DOGetter<float> _read;
            /// <summary>共享的进度写回回调。</summary>
            private readonly DOSetter<float> _write;
            /// <summary>仅一次结束并逐枚交还的回调。</summary>
            private readonly TweenCallback _done;
            /// <summary>只有批次拥有 Tween 句柄，成员退出不能停止其他成员。</summary>
            private Tween _tween;
            /// <summary>本批次来自哪一轮同步消费。</summary>
            internal long Batch { get; private set; }
            /// <summary>原弹道公式算出的秒数，按精确值分组。</summary>
            internal float Duration { get; private set; }
            /// <summary>全部成员已清空且没有活动动画才允许重借。</summary>
            internal bool Idle => _tween == null && _members.Count == 0;

            /// <summary>缓存委托，避免每一发重新分配回调。</summary>
            internal FlightClock()
            {
                _read = Zero;
                _write = Advance;
                _done = Complete;
            }

            /// <summary>每批都从零进度开始。</summary>
            private static float Zero() => 0f;

            /// <summary>在第一枚真实弹道的原启动位置建立时钟，不等下一帧。</summary>
            internal void Start(BattleEffectView effect, long batch, float duration)
            {
                Batch = batch;
                Duration = duration;
                Add(effect);
                _tween = DOTween.To(_read, _write, 1f, duration).SetEase(Ease.Linear).OnComplete(_done);
            }

            /// <summary>登记本批次里同秒数的下一枚弹道。</summary>
            internal void Add(BattleEffectView effect)
            {
                _members.Add(effect);
            }

            /// <summary>只推进仍归当前时钟的实例。超时、失活或回池后即使对象重借也跳过。</summary>
            private void Advance(float progress)
            {
                foreach (BattleEffectView effect in _members)
                {
                    if (effect != null && ReferenceEquals(effect._flight, this))
                    {
                        effect.WriteAnimationProgress(progress);
                    }
                }
            }

            /// <summary>先断开旧时钟，再按原发射顺序通知竞技场。完成只收尾表现。</summary>
            private void Complete()
            {
                _tween = null;
                foreach (BattleEffectView effect in _members)
                {
                    if (effect != null && ReferenceEquals(effect._flight, this))
                    {
                        effect._flight = null;
                        effect.Finish();
                    }
                }
                _members.Clear();
            }

#if UNITY_EDITOR
            /// <summary>隔离对照把共享时钟停在指定比例。只读本批次的真实 DOTween，不自行插值。</summary>
            internal void SeekForCheck(float progress)
            {
                _tween.Goto(progress * Duration, false);
            }
#endif

            /// <summary>取消本组，实际对象由竞技场按原所有权统一归池。</summary>
            internal void Clear()
            {
                _tween?.Kill(false);
                _tween = null;
                _members.Clear();
            }
        }
    }
}
