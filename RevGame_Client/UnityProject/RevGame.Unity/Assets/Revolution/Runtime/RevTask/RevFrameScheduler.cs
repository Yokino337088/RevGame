using System;
using System.Diagnostics;

namespace Revolution
{
    /// <summary>业务持有进度和结果。一次只执行一个不可再分的小块，返回 true 表示整项工作已完成。</summary>
    public interface IRevFrameWork
    {
        /// <summary>在主线程上推进一小步。不能等待、递归调度或在半程提交最终结果。</summary>
        bool Step();
    }

    /// <summary>
    /// 同一主线程共享的可选工作预算。宿主在每帧前段开窗，业务按优先级调用 Run。
    /// 不保留任务引用，不改变 RevTask 续体顺序。取消时由持有者丢弃自己的游标。
    /// </summary>
    public sealed class RevFrameScheduler
    {
        /// <summary>一个游戏循环共用这一份。独立宿主或计时测试可以自行创建实例。</summary>
        public static RevFrameScheduler Shared { get; } = new RevFrameScheduler();

        /// <summary>每毫秒包含的单调时钟刻度，不受游戏倍速影响。</summary>
        private static readonly double TicksPerMs = Stopwatch.Frequency / 1000d;
        /// <summary>当前帧号。必须与执行请求一致，防止跨帧借用旧额度。</summary>
        private int _frame;
        /// <summary>开始计时的时刻，含业务在第一次领取前花掉的时间。</summary>
        private long _start;
        /// <summary>扣除必要收尾和迟帧余量后，本帧允许使用的刻度。</summary>
        private long _available;
        /// <summary>本帧所有任务共享的可选计算总上限，单位为时钟刻度。</summary>
        private long _limit;
        /// <summary>本帧已付出的可选计算刻度，含回调自身的额外耗时。</summary>
        private long _spent;
        /// <summary>从未开窗或退出时拒绝执行，帧号零也可以是有效的第一帧。</summary>
        private bool _open;
        /// <summary>回调内部不得再开窗或嵌套扣账。</summary>
        private bool _running;

        /// <summary>本帧已执行的工作块数，便于确认是否真正使用了时间片。</summary>
        public int Steps { get; private set; }
        /// <summary>本帧可选区段的墙钟毫秒数，包含最后一个不可抢占的小块。</summary>
        public double SpentMs => _spent / TicksPerMs;

        /// <summary>
        /// 每帧尽早调用一次。targetMs 是目标帧长，previousMs 是上帧间隔，reserveMs 预留给后续必要工作。
        /// 上帧超出的部分压缩本帧窗口。同帧重复调用不会重置已消费额度，非法参数关闭本帧。
        /// </summary>
        public void BeginFrame(int frame, double targetMs, double previousMs, double reserveMs, double maxMs)
        {
            if (_running || (_open && _frame == frame))
            {
                return;
            }
            _start = Stopwatch.GetTimestamp();
            _frame = frame;
            _open = true;
            _spent = 0;
            Steps = 0;
            _limit = 0;
            _available = 0;
            // 先用正向比较挡住 NaN、负值和无穷大，避免异常时钟被当作空闲。
            if (!(targetMs > 0 && targetMs <= 1000 && previousMs >= 0 && previousMs < double.PositiveInfinity &&
                reserveMs >= 0 && reserveMs < targetMs && maxMs > 0 && maxMs <= targetMs))
            {
                return;
            }
            double overshoot = Math.Max(0, previousMs - targetMs);
            _available = (long)(Math.Max(0, targetMs - reserveMs - overshoot) * TicksPerMs);
            _limit = (long)(maxMs * TicksPerMs);
        }

        /// <summary>
        /// 只在两个小块之间让出主线程。用最大块数限制极快的任务，可选的每次上限让同帧后面的任务也有机会。
        /// 返回 false 代表尚未完成。过期、断线与硬期限的回退由业务决定，不能在此丢弃规则工作。
        /// </summary>
        public bool Run(int frame, IRevFrameWork work, int maxSteps, double sliceMs = double.PositiveInfinity)
        {
            if (work == null)
            {
                throw new ArgumentNullException(nameof(work));
            }
            if (!_open || _frame != frame || _running || maxSteps <= 0 || !(sliceMs > 0) || _spent >= _limit)
            {
                return false;
            }
            long start = Stopwatch.GetTimestamp();
            long left = Math.Min(_limit - _spent, _available - (start - _start));
            if (left <= 0)
            {
                return false;
            }
            if (sliceMs < left / TicksPerMs)
            {
                left = (long)(sliceMs * TicksPerMs);
            }
            long now = start;
            _running = true;
            try
            {
                for (int i = 0; _open && i < maxSteps && now - start < left; i++)
                {
                    Steps++;
                    if (work.Step())
                    {
                        return true;
                    }
                    now = Stopwatch.GetTimestamp();
                }
                return false;
            }
            finally
            {
                // 即使回调失败或最后一块超时也要记账，异常仍原样交回任务所有者。
                _spent += Stopwatch.GetTimestamp() - start;
                _running = false;
            }
        }

        /// <summary>按帧号读回共享预算。宿主未开窗或已切换帧时明确标为缺测，不能借用邻帧结果。</summary>
        internal void ReadFrame(int frame, out int steps, out double spentMs)
        {
            bool current = _open && frame == _frame;
            steps = current ? Steps : -1;
            spentMs = current ? SpentMs : -1;
        }

        /// <summary>宿主停止时拒绝旧请求。下一次开窗会清空统计，不会继续运行上一局的任务。</summary>
        public void Close()
        {
            _open = false;
            _available = 0;
            _limit = 0;
        }
    }
}
