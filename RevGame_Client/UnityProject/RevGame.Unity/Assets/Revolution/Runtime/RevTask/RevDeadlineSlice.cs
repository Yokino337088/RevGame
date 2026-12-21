using System;
using System.Diagnostics;

namespace Revolution
{
    /// <summary>根据最近一批真实缺口，在后续空闲帧申请少量备用对象。只记数量，不持有资源或承诺交付。</summary>
    public sealed class RevBurstReserve
    {
        /// <summary>最近发生缺口的显示帧。有效性由剩余数量指示。</summary>
        private int _frame;
        /// <summary>这一批仍可尝试的数量，归零后须等待下次真实需求。</summary>
        public int Remaining { get; private set; }

        /// <summary>同一帧累加缺口，新的一帧覆盖旧预测，避免连续忙帧积压。</summary>
        public void Miss(int frame, int maximum)
        {
            if (_frame != frame)
            {
                Remaining = 0;
                _frame = frame;
            }
            Remaining = (int)Math.Max(0L, Math.Min((long)maximum, Remaining + 1L));
        }

        /// <summary>仅在接下来的八帧内返回仍可填充的缺口，已有备用抵扣目标。切场、限额耗尽或过期时丢弃。</summary>
        public int Demand(int frame, int ready, int capacity)
        {
            int age = unchecked(frame - _frame);
            if (Remaining == 0 || age == 0)
            {
                return 0;
            }
            if (age < 0 || age > 8 || ready < 0 || ready >= capacity || ready >= Remaining)
            {
                Reset();
                return 0;
            }
            return Math.Min(Remaining, capacity) - ready;
        }

        /// <summary>回池、暂停或取用失败时撤销预测。业务自行归还已经借到的对象。</summary>
        public void Reset()
        {
            Remaining = 0;
        }
    }

    /// <summary>
    /// 一个有使用期限的准备任务。宿主持有业务游标，按最近使用时间先调用重要任务。
    /// 临近使用时只增加允许尝试的小块数，不增加整帧时间预算。到期未就绪仍由正式入口兜底。
    /// </summary>
    public sealed class RevDeadlineSlice
    {
        /// <summary>已尝试的帧号，防止多个更新入口在同一帧重复领取。</summary>
        private int _frame = -1;
        /// <summary>本轮能执行工作块的帧数。</summary>
        public int ActiveFrames { get; private set; }
        /// <summary>因共享预算不足或窗口未开而没有执行的帧数。</summary>
        public int MissedFrames { get; private set; }
        /// <summary>执行过的工作块数，包含业务主动暂停的一步。</summary>
        public int Steps { get; private set; }
        /// <summary>单次最重的准备耗时，单位毫秒。包含不可抢占步骤的超支。</summary>
        public double PeakMs { get; private set; }
        /// <summary>本轮准备在主线程上的累计毫秒数。</summary>
        public double TotalMs { get; private set; }

        /// <summary>新一轮开始时清空时间与次数。不会持有或回收场景对象。</summary>
        public void Reset()
        {
            _frame = -1;
            Steps = ActiveFrames = MissedFrames = 0;
            TotalMs = PeakMs = 0;
        }

        /// <summary>
        /// required 是最近一次使用前仍需做的块数，framesLeft 是预计剩余帧数。零帧按已到期处理。
        /// 业务暂停或过期时停止调用，不能为了准备阻塞用户。返回值沿用调度器的本次停止信号。
        /// </summary>
        public bool Pump(int frame, IRevFrameWork work, int required, int framesLeft, int maxSteps, double maxMs)
        {
            if (_frame == frame || required <= 0 || maxSteps <= 0 || !(maxMs > 0) || double.IsInfinity(maxMs))
            {
                return false;
            }
            _frame = frame;
            // 提前留一倍机会给临时忙帧；只决定步数，实际仍受本帧所有参与者共享的余量限制。
            int count = (int)Math.Min(maxSteps, 1L + (required * 2L - 1) / Math.Max(1, framesLeft));
            var scheduler = RevFrameScheduler.Shared;
            int before = scheduler.Steps;
            long start = Stopwatch.GetTimestamp();
            bool stopped = scheduler.Run(frame, work, count, maxMs);
            int completed = scheduler.Steps - before;
            if (completed <= 0)
            {
                MissedFrames++;
                return false;
            }
            double elapsed = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
            TotalMs += elapsed;
            PeakMs = Math.Max(PeakMs, elapsed);
            ActiveFrames++;
            Steps += completed;
            return stopped;
        }
    }
}
