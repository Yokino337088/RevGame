using System;

namespace RevGame.Pvp.Duel
{
    /// <summary>绘制用的两席坐标和方向。它没有血量、事件或指纹，不能拿来恢复世界。</summary>
    internal readonly struct DuelDrawPose
    {
        // 黑方横向位置，单位千分格，允许插值小数。
        internal readonly float FirstX;
        // 黑方离地高度，使用与横向相同的时间比例。
        internal readonly float FirstY;
        // 白方横向位置，单位千分格。
        internal readonly float SecondX;
        // 白方离地高度，供屏幕坐标与姿态共用。
        internal readonly float SecondY;
        // 黑方最近确认的水平运动方向，零表示静止。
        internal readonly int FirstMove;
        // 白方最近确认的水平运动方向，零表示静止。
        internal readonly int SecondMove;

        /// <summary>从刚才画出的位置接近目标。姿态看确认位移，不用纠偏方向推断玩家转身。</summary>
        internal DuelDrawPose(DuelDrawPose from, DuelSnapshot target, DuelSnapshot previous, float progress)
        {
            FirstX = from.FirstX + (target.FirstX - from.FirstX) * progress;
            FirstY = from.FirstY + (target.FirstY - from.FirstY) * progress;
            SecondX = from.SecondX + (target.SecondX - from.SecondX) * progress;
            SecondY = from.SecondY + (target.SecondY - from.SecondY) * progress;
            FirstMove = target.FirstX.CompareTo(previous.FirstX);
            SecondMove = target.SecondX.CompareTo(previous.SecondX);
        }
    }

    /// <summary>服务逐帧发布值快照。联机直接读取最新结果，人机和回放保留独立播放时钟。</summary>
    internal sealed class DuelPlayback
    {
        // 保留最近 32 帧供插值和取表现事件，旧内容可由新快照覆盖。
        private const int Capacity = 32;
        // 落后超过六帧时跳过过期画面。权威事件和逻辑历史已在服务中逐帧消费。
        private const double MaxDisplayLagFrames = 6;
        // 按逻辑帧号取模访问。有效窗口由最新连续帧决定，退出时只需复位游标。
        private readonly DuelSnapshot[] _snapshots = new DuelSnapshot[Capacity];
        // 从检查点恢复时不再播放基线及之前的特效。
        internal int Baseline { get; private set; }
        // 已记录的最后一个逻辑帧。-1 表示未创建决斗。
        private int _latest = -1;
        // 当前播放时刻，小数部分用于画面插值，与网络补帧游标独立。
        private double _cursor;
        // 上次采样真正交给 HUD 的逻辑帧，尚未采样时为 -1。
        internal int SampledFrame { get; private set; } = -1;
        // 上一次联机采样的位置，仅用于新目标到达时连续接续。
        private DuelDrawPose _drawn;
        // 当前联机位移段的固定起点，避免每次渲染按比例递减造成拖尾。
        private DuelDrawPose _origin;
        // 最新确认帧对应的到包间隔偏差，单位毫秒，仅影响连续地面移动。
        private double _jitterMs;
        // 本段绘制耗时与一个逻辑步的比值，换目标时只确定一次。
        private double _duration = 1;
        // 距离本段起点的时间，单位为逻辑步，最多走到已知目标。
        private double _progress;

        // 原生成功执行一整帧后写入其值副本；开局也记录帧零以支持首帧插值。
        public void Record(DuelSnapshot snapshot, double jitterMs = 0)
        {
            _jitterMs = jitterMs;
            _snapshots[snapshot.Frame % Capacity] = snapshot;
            _latest = snapshot.Frame;
        }

        // 恢复时只保留状态，不发布过去的命中事件。第一张画面没有前驱快照。
        internal void Restore(DuelSnapshot state)
        {
            Reset();
            Baseline = state.Frame;
            state.FirstHit = state.SecondHit = 0;
            Record(state);
        }

        // 丢弃上一场的播放窗口，原生规则和回放记录有独立的所有者。
        public void Reset()
        {
            Baseline = 0;
            _latest = -1;
            _cursor = 0;
            SampledFrame = -1;
            _origin = _drawn = default;
            _progress = _jitterMs = 0;
            _duration = 1;
        }

        /// <summary>按绝对帧号读取，拒绝过期、跨局或被取模覆盖的画面。</summary>
        public DuelSnapshot Get(int frame)
        {
            if (frame < Baseline || frame > _latest || _latest - frame >= Capacity || _snapshots[frame % Capacity].Frame != frame)
            {
                throw new InvalidOperationException("决斗显示帧已过期或尚未发布。");
            }
            return _snapshots[frame % Capacity];
        }

        /// <summary>返回原始确认结果和独立的绘制位置。只对坐标做平滑，绝不改写环内快照。</summary>
        public bool Sample(float deltaSeconds, bool networked, out DuelSnapshot current, out DuelDrawPose pose, out float fraction)
        {
            current = default;
            pose = default;
            fraction = 0;
            if (_latest < 0)
            {
                return false;
            }
            double elapsed = Math.Max(0, deltaSeconds) * 1000d / DuelConfig.FrameMs;
            if (networked)
            {
                current = Get(_latest);
                DuelSnapshot previous = _latest > Baseline && current.Result == 0 ? Get(_latest - 1) : current;
                if (SampledFrame != _latest)
                {
                    // 收到新结果立刻切换离散状态。首次绘制、长追帧和终局直接对齐，避免穿过旧场景。
                    _origin = _drawn;
                    // 只给持续同向的地面移动留至多四分之一步的平滑时间。前一段没走完时禁止叠加拖尾。
                    bool steady = _progress >= _duration && _latest == SampledFrame + 1 && current.Result == 0 &&
                        current.FirstY == 0 && current.SecondY == 0 && previous.FirstY == 0 && previous.SecondY == 0 &&
                        current.FirstAction == 0 && current.SecondAction == 0 && current.FirstStun == 0 && current.SecondStun == 0 &&
                        current.FirstHit == 0 && current.SecondHit == 0 && (_drawn.FirstMove != 0 || _drawn.SecondMove != 0) &&
                        current.FirstX.CompareTo(previous.FirstX) == _drawn.FirstMove &&
                        current.SecondX.CompareTo(previous.SecondX) == _drawn.SecondMove;
                    _duration = steady ? 1 + Math.Min(.25, _jitterMs / DuelConfig.FrameMs) : 1;
                    _progress = SampledFrame < 0 || _latest - SampledFrame > MaxDisplayLagFrames || current.Result != 0 ? 1 : 0;
                }
                // 连续提前到包时从上次实际位置接续。没有新包也只走到当前目标，不推测下一次移动。
                _progress = Math.Min(_duration, _progress + elapsed);
                fraction = (float)Math.Min(1, _progress);
                pose = _drawn = new DuelDrawPose(_origin, current, previous, (float)(_progress / _duration));
            }
            else
            {
                // 人机和录像按原有的一步间距播放，渲染时钟只在已执行的相邻快照间移动。
                if (SampledFrame < 0 || _latest - _cursor > MaxDisplayLagFrames)
                {
                    _cursor = Math.Max(0, _latest - 1);
                }
                else
                {
                    double rate = Get(_latest).Result == 0
                        ? 1 + Math.Max(-.10, Math.Min(.20, (_latest - _cursor - 1) * .12))
                        : 1;
                    _cursor = Math.Min(_latest, _cursor + elapsed * rate);
                }
                int frame = (int)_cursor;
                current = Get(frame);
                DuelSnapshot next = Get(Math.Min(frame + 1, _latest));
                DuelSnapshot previous = frame == _latest && frame > 0 && current.Result == 0 ? Get(frame - 1) : current;
                fraction = (float)(_cursor - frame);
                var start = new DuelDrawPose(default, current, current, 1);
                pose = new DuelDrawPose(start, next, previous, fraction);
            }
            SampledFrame = current.Frame;
            return true;
        }
    }
}
