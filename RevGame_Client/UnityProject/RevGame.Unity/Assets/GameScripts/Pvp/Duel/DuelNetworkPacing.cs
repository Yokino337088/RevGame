using System;
using System.Diagnostics;

namespace RevGame.Pvp.Duel
{
    /// <summary>每局的联机调度器。用单调毫秒观察下行，用耗时和步数限制追帧，永远不改变内核步长。</summary>
    internal sealed class DuelNetworkPacing
    {
        // 一张画面内所有回调和主动续跑共享预算，避免每个包分别获得一次完整额度。
        internal const int MaxSteps = 8;
        // 实际执行累计达到两毫秒后让出主线程。只在整帧边界检查，不中断正在执行的帧。
        internal static readonly long BudgetTicks = Math.Max(1, Stopwatch.Frequency / 500);
        // 单调渲染编号只比较相等性，跨过整数回绕也能换轮。
        private int _update;
        // 当前画面已经用于原生执行和发布的累计计时器刻度，不含等待网络的时间。
        private long _spent;
        // 当前画面已成功提交的整帧数。
        private int _steps;
        // 上次连续历史前进的时刻。负值表示尚未开始双就绪计时。
        private long _progressAt = -1;
        // 已纳入统计的最后一个连续帧号，旧包、重复和空回复不能刷新计时。
        private int _received;
        // 提前发送的冷却时刻。每 100 毫秒至多一次，避免快速摇杆摆动占满网关配额。
        private long _edgeAfter;
        // 按钮不占方向边沿的额度。每秒额外最多二十次，给补洞和对账留空间。
        private long _buttonAfter;
        // 以十毫秒为桶统计连续历史推进间隔，最后一桶合并长停顿。
        private readonly int[] _gaps = new int[101];
        // 样本数只包含连续历史前进的包。
        private int _samples;

        // 同一份直方图按需计算分位数，不在每帧排序。
        internal int GapPercentile(int percentile)
        {
            int target = (_samples * percentile + 99) / 100;
            for (int i = 0; i < _gaps.Length; i++)
            {
                target -= _gaps[i];
                if (target <= 0)
                {
                    return i * 10;
                }
            }
            return 1000;
        }

        // 只清统计，不改抖动滤波和补洞节奏。
        internal void ResetSamples()
        {
            Array.Clear(_gaps, 0, _gaps.Length);
            _samples = 0;
        }
        // 实际被可靠通道接纳的提前输入数量。
        internal int EarlyInputs { get; private set; }

        /// <summary>方向变化、松手、跳跃或攻击可以提前。持续按住的方向仍按常规心跳续期。</summary>
        internal bool CanSendEarly(long now, int input)
        {
            return (input & ~3) != 0 ? now >= _buttonAfter : now >= _edgeAfter && input != _direction;
        }

        /// <summary>仅在通道接纳后开始冷却，背压时下一次轮询仍有机会。</summary>
        internal void MarkEarly(long now, bool button = false)
        {
            if (button)
            {
                _buttonAfter = now + DuelConfig.FrameMs;
            }
            else
            {
                _edgeAfter = now + 2 * DuelConfig.FrameMs;
            }
            EarlyInputs++;
        }

        // 最近一次普通输入被可靠通道接纳的时刻，负值表示还未上行。
        private long _sentAt = -1;
        // 上次成功发送的方向，两位方向之外的按钮不参与心跳合并。
        private int _direction;
        // 最近一次补洞或续取所用的请求游标，避免对同一段历史反复抢发。
        private int _repairCursor = -1;
        // 最近一次主动加发历史请求的单调毫秒，限制连续补洞的频率。
        private long _repairAt = -DuelConfig.FrameMs;
        // 有效到包间隔偏差的指数平滑值，单位毫秒。只用于判断下行停滞。
        internal double JitterMs { get; private set; }
        // 连续历史未前进的时长，按服务时钟刷新。
        internal long SilenceMs { get; private set; }
        // 良好网络等两个逻辑周期，抖动增大时至多等四个周期。普通帧始终直通。
        internal bool Blocked => SilenceMs >= 2 * DuelConfig.FrameMs + Math.Min(2 * JitterMs, 2 * DuelConfig.FrameMs);
        // 本局因步数或耗时限制而需要下次续跑的次数，按渲染轮去重。
        internal int YieldCount { get; private set; }
        // 同一轮可能有多次收包，只记录首次用尽预算。
        private bool _yielded;
        // 本局在普通输入之间额外发出的只读历史请求数。
        internal int RepairReads { get; private set; }

        /// <summary>正常第一步总能执行。后续步骤同时受步数和已耗时间限制，下一轮自动恢复。</summary>
        internal bool CanStep(int update)
        {
            if (_update != update)
            {
                _update = update;
                _spent = 0;
                _steps = 0;
                _yielded = false;
            }
            if (_steps < MaxSteps && _spent < BudgetTicks)
            {
                return true;
            }
            if (!_yielded)
            {
                _yielded = true;
                YieldCount++;
            }
            return false;
        }

        /// <summary>原生返回并发布快照后计费，输入由宿主的高精度计时器提供。</summary>
        internal void Charge(long elapsedTicks)
        {
            _steps++;
            _spent += elapsedTicks;
        }

        /// <summary>以连续接收进度判断停滞。长追帧和成批补洞不用于估计正常到包节奏。</summary>
        internal void Observe(long now, int contiguous)
        {
            if (_progressAt < 0 || contiguous > _received)
            {
                int advance = contiguous - _received;
                if (_received > 0 && advance > 0)
                {
                    _gaps[(int)Math.Min(100, Math.Max(0, now - _progressAt + 9) / 10)]++;
                    _samples++;
                }
                if (_received > 0 && advance > 0 && advance <= DuelPrediction.MaxLead)
                {
                    // 以这批实际覆盖的逻辑时长为基准，截断离开前台等长停顿造成的异常值。
                    long error = Math.Abs(now - _progressAt - advance * DuelConfig.FrameMs);
                    JitterMs += (Math.Min(error, 3 * DuelConfig.FrameMs) - JitterMs) / 8;
                }
                _progressAt = now;
                _received = contiguous;
            }
            SilenceMs = now - _progressAt;
        }

        /// <summary>只对新缺口或未取完的满批抢发一次。后续由正常心跳重试，预留整批空间再预取。</summary>
        internal bool NeedsRead(DuelFrameWindow window, int executed, long now)
        {
            int cursor = window.ContiguousThrough;
            return (window.MissingFrame != 0 || window.MoreHistory) && window.RequestAfter(executed) == cursor &&
                cursor != _repairCursor && now - _repairAt >= 2 * DuelConfig.FrameMs;
        }

        /// <summary>下行停滞时减少相同心跳占用。按键和方向变化仍走原采样节奏，移动续期短于权威方向有效期。</summary>
        internal bool DeferHeartbeat(long now, int packed)
        {
            if (!Blocked || _sentAt < 0 || packed != _direction)
            {
                return false;
            }
            int interval = packed == 0 && SilenceMs >= 5000 ? 500 : 2 * DuelConfig.FrameMs;
            return now - _sentAt < interval;
        }

        /// <summary>仅成功上行才消耗补取机会。只读请求不改变输入时钟、方向或序号。</summary>
        internal void Sent(DuelRequest request, long now, bool extraRead, bool requestsRepair)
        {
            if (extraRead)
            {
                RepairReads++;
                _repairAt = now;
            }
            if (request.operation == DuelAuthority.Input || request.operation > DuelAuthority.RangeInputBase)
            {
                _sentAt = now;
                _direction = (request.motionStamp != 0 ? request.motionStamp : request.input) & 3;
            }
            if (requestsRepair)
            {
                _repairCursor = request.afterFrame;
            }
        }
    }
}
