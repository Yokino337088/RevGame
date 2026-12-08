using System;
using System.Collections.Generic;
using UnityEngine;

namespace RevGame.Endless
{
    /// <summary>
    /// 竞技场持有的只读显示快照，使用相同的固定步时序补间外围敌人位置和背景时钟。
    /// </summary>
    internal sealed class EndlessHordePresentation
    {
        /// <summary>同一槽位的一段显示轨迹。身份或位移断点变化时，轨迹以最新坐标重新开始。</summary>
        private struct Pose
        {
            /// <summary>最近一次提交的敌人数据。只供视图读外观、生命和目标坐标。</summary>
            internal EndlessHorde Current;
            /// <summary>本段插值起点，单位为棋格。</summary>
            internal Vector2 From;
            /// <summary>槽位的实体代次，防止清局或复用槽位时串用轨迹。</summary>
            internal int Generation;
            /// <summary>同一实体中最近一次瞬移或演出跳位的编号。</summary>
            internal int PositionCut;
            /// <summary>最后写入本槽的显示快照编号，只在活动槽记录。</summary>
            internal uint CaptureId;
        }

        /// <summary>未出现在当前快照的槽共用只读空样本。旧实体读取不到存留的数据。</summary>
        private static readonly EndlessHorde EmptySlot = default;
        /// <summary>按外围槽号复用的显示数据，容量由正式并发配置决定。</summary>
        private readonly Pose[] _slots;
        /// <summary>两次固定步之间的现实缩放秒数。慢速改阵缩小逻辑位移，采样间隔仍由同一个节拍驱动。</summary>
        private readonly float _interval;
        /// <summary>最近采样的敌潮组件。回池释放引用，换世界时所有敌人直接对齐。</summary>
        private EndlessHordeComponents _source;
        /// <summary>最近采样的局次对象，避免同一组件池被新局复用时沿用旧位置。</summary>
        private EndlessRun _run;
        /// <summary>最近采样的逻辑秒，用于判定是否提交了下一步和状态外观是否过期。</summary>
        private float _seconds;
        /// <summary>最近采样的阶段。跨暂停、结算和整备边界直接对齐确认坐标。</summary>
        private EndlessPhase _phase;
        /// <summary>最近读到的组件版本，覆盖同一个逻辑秒内的出生、掉血等提交。</summary>
        private uint _revision;
        /// <summary>显示方自行递增的提交编号。与服务版本分开，以区分同个版本下的换局和暂停。</summary>
        private uint _captureId;
        /// <summary>当前快照最高活动槽加一，空快照为零。供出生检查跳过未使用的尾部。</summary>
        private int _activeEnd;
        /// <summary>当前插值段的起始缩放时间，和无尽计时器使用同一时间域。</summary>
        private double _startedAt;
        /// <summary>当前背景段的起始秒数。连续交火从上段已显示的位置接续，暂停时与终点相同。</summary>
        private float _backgroundFrom;
        /// <summary>当前背景段的终点秒数。只追到已提交的战斗时钟，未得到新一步时停在这里。</summary>
        private float _backgroundTo;
        /// <summary>任一可显示槽仍有一段位移时为真。没有位移时，渲染帧无需连续刷新网格。</summary>
        private bool _moving;

        /// <summary>出池时按正式容量和固定步长分配一次，后续采样复用数组。</summary>
        internal EndlessHordePresentation(int capacity, float interval)
        {
            _slots = new Pose[capacity];
            _interval = interval;
        }

        /// <summary>有新提交才重建快照。位置和背景从当前显示值接续，切换局次时对齐新局的真实时间。</summary>
        internal bool Capture(EndlessHordeComponents source, EndlessRun run, double now)
        {
            bool sameWorld = ReferenceEquals(source, _source) && ReferenceEquals(run, _run);
            if (sameWorld && _revision == source.PresentationVersion && _seconds == run.seconds && _phase == run.phase)
            {
                return false;
            }

            bool continuous = sameWorld && _phase == EndlessPhase.Fighting && run.phase == EndlessPhase.Fighting &&
                run.seconds >= _seconds;
            bool advanced = continuous && run.seconds > _seconds;
            // 先读旧段的播放位置，再改换段时刻。只有确认交火时间推进时才建立新的背景段。
            if (!sameWorld || run.seconds < _seconds)
            {
                _backgroundFrom = _backgroundTo = run.seconds;
            }
            else if (run.phase != EndlessPhase.Fighting)
            {
                _backgroundFrom = _backgroundTo = BackgroundTime(now);
            }
            else if (run.seconds > _seconds)
            {
                _backgroundFrom = BackgroundTime(now);
                _backgroundTo = run.seconds;
            }
            float oldBlend = Blend(now);
            int active = source.ActiveCount;
            uint nextCapture = unchecked(_captureId + 1u);
            if (nextCapture == 0)
            {
                // 编号回绕才整段清理，避免很早以前的槽误命中新快照。
                Array.Clear(_slots, 0, _slots.Length);
                nextCapture = 1;
            }
            _moving = false;
            // 只写活动槽。旧槽无需逐个清空，读取时用提交编号判断本次是否写入。
            for (int cursor = 0; cursor < active; cursor++)
            {
                int slot = source.ActiveSlot(cursor);
                ref Pose pose = ref _slots[slot];
                EndlessHorde next = source[slot];
                int generation = source.Generation(slot);
                int positionCut = source.PositionCut(slot);
                Vector2 target = new Vector2(next.x, next.y);
                Vector2 from = target;
                if (continuous && pose.CaptureId == _captureId && pose.Current.active && pose.Current.id == next.id &&
                    pose.Generation == generation && pose.PositionCut == positionCut)
                {
                    if (advanced)
                    {
                        from = Position(slot, oldBlend);
                    }
                    else if (pose.Current.x == next.x && pose.Current.y == next.y)
                    {
                        // 同一步内只有外观或生命变化时，保留既有插值起点和播放时钟。
                        from = pose.From;
                    }
                }
                pose.Current = next;
                pose.From = from;
                pose.Generation = generation;
                pose.PositionCut = positionCut;
                pose.CaptureId = nextCapture;
                _moving |= from.x != target.x || from.y != target.y;
            }

            if (advanced || !continuous)
            {
                _startedAt = now;
            }
            _source = source;
            _run = run;
            _revision = source.PresentationVersion;
            _seconds = run.seconds;
            _phase = run.phase;
            // 所有活动槽写好后发布编号和边界。缺席的槽在这一刻一起对读者失效。
            _captureId = nextCapture;
            _activeEnd = active == 0 ? 0 : source.ActiveSlot(active - 1) + 1;
            return true;
        }

        /// <summary>确定出生检查的末尾。活动槽和仍借着出生视图的槽都必须按原顺序处理。</summary>
        internal int BirthCheckEnd(IReadOnlyList<int> liveSlots)
        {
            int end = _activeEnd;
            for (int i = 0; i < liveSlots.Count; i++)
            {
                end = Mathf.Max(end, liveSlots[i] + 1);
            }
            return end;
        }

        /// <summary>以本地缩放时间计算本段比例。补间达到终点就停住，等待下一次真实提交。</summary>
        internal float Blend(double now)
        {
            return _moving ? StepBlend(now) : 1f;
        }

        /// <summary>按现实缩放时间计算当前段的进度，限制在已确认的两个采样点之间。</summary>
        private float StepBlend(double now)
        {
            return Mathf.Clamp01((float)((now - _startedAt) / _interval));
        }

        /// <summary>背景每个绘制帧读取连续秒数。即使没有敌人移动也会补间，暂停、选择或等待新一步时不会越界。</summary>
        internal float BackgroundTime(double now)
        {
            return _backgroundFrom == _backgroundTo
                ? _backgroundTo
                : Mathf.LerpUnclamped(_backgroundFrom, _backgroundTo, StepBlend(now));
        }

        /// <summary>读取当前快照所属的槽。缺席或回池后返回只读空样本。</summary>
        internal ref readonly EndlessHorde Read(int slot)
        {
            ref readonly Pose pose = ref _slots[slot];
            if (_source == null || pose.CaptureId != _captureId)
            {
                return ref EmptySlot;
            }
            return ref pose.Current;
        }

        /// <summary>对已确认活动的槽读取显示位置。身体、血条和出生动画沿用同一段补间。</summary>
        internal Vector2 Position(int slot, float blend)
        {
            ref readonly Pose pose = ref _slots[slot];
            Vector2 target = new Vector2(pose.Current.x, pose.Current.y);
            return blend < 1f ? Vector2.LerpUnclamped(pose.From, target, blend) : target;
        }

        /// <summary>回池使当前快照失效并清空背景两端。保留编号和数组，下次采样不会读到上一局旧槽。</summary>
        internal void Reset()
        {
            _source = null;
            _run = null;
            _moving = false;
            _activeEnd = 0;
            _backgroundFrom = _backgroundTo = 0f;
        }
    }
}
