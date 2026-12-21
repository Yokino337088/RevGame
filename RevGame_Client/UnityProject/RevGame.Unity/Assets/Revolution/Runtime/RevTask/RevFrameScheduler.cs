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

    /// <summary>一个独立任务的片段成本。调用方持有游标与有效版本，等待次数只在连续申报的帧之间继承。</summary>
    public sealed class RevSliceCost
    {
        /// <summary>最近二十块的实际刻度。固定容量，只在任务创建时分配。</summary>
        private readonly long[] _history = new long[20];
        /// <summary>最近一次更新的第十九顺位，未满二十块时不发布。</summary>
        private long _p95;
        /// <summary>连续作废的次数，最多累计三次，成功采用后立即恢复。</summary>
        private int _rejected;
        /// <summary>最近二十块的近邻秩 P95 毫秒，每四块更新一次。零表示样本不足。</summary>
        public double P95Ms => _p95 * 1000d / Stopwatch.Frequency;
        /// <summary>已反馈的有效交付批次，包含被采用的部分前缀。</summary>
        public long Used { get; private set; }
        /// <summary>已做过工作却因输入变化而被废弃的批次。</summary>
        public long Discarded { get; private set; }
        /// <summary>连续三批作废后限制单次试探量，仍允许恢复。</summary>
        public bool Probing => _rejected >= 3;
        /// <summary>按本轮剩余量与单次上限估计的期限风险，不承诺实际完成时间。</summary>
        public bool AtRisk { get; internal set; }

        /// <summary>最近申报按每次机会均摊之后的单块时限。负值表示尚未申报。</summary>
        internal double TargetBlockMs = -1;

        /// <summary>按需统计近期块耗时能满足本轮均摊期限的比例。样本不足返回空，不能推断整批一定完成。</summary>
        public double? RecentFit
        {
            get
            {
                if (Blocks < _history.Length || TargetBlockMs < 0)
                {
                    return null;
                }
                int fits = 0;
                double ticks = TargetBlockMs * Stopwatch.Frequency / 1000d;
                foreach (long sample in _history)
                {
                    if (sample <= ticks)
                    {
                        fits++;
                    }
                }
                return (double)fits / _history.Length;
            }
        }

        /// <summary>累计实际工作块刻度，不含等待下一个显示帧的时间。</summary>
        private long _workTicks;
        /// <summary>已经结案的工作刻度，用差值计算本批成本。</summary>
        private long _closedTicks;
        /// <summary>输入失效时丢弃的已执行工作刻度。</summary>
        private long _discardedTicks;
        /// <summary>正式入口补齐余项的累计耗时，与准备时间分开。</summary>
        private long _tailTicks;
        /// <summary>本轮提前准备总毫秒，含尚未交付的部分。</summary>
        public double WorkMs => _workTicks * 1000d / Stopwatch.Frequency;
        /// <summary>已明确作废的提前准备毫秒。</summary>
        public double DiscardedMs => _discardedTicks * 1000d / Stopwatch.Frequency;
        /// <summary>业务在正式入口实测的补算毫秒，不能直接当作节省量。</summary>
        public double TailMs => _tailTicks * 1000d / Stopwatch.Frequency;

        /// <summary>接收同一单调时钟的非负补算刻度，不影响调度预算。</summary>
        public void RecordTail(long ticks)
        {
            if (ticks > 0)
            {
                _tailTicks += ticks;
            }
        }

        /// <summary>主动取消时脱离上一批成本，不计作失败或成功。</summary>
        public void CancelBatch()
        {
            _closedTicks = _workTicks;
        }

        /// <summary>只在业务真正使用或作废时报告一次。没有开始的工作不计入，不能用 Step 返回值替代。</summary>
        public void RecordOutcome(bool used)
        {
            if (used)
            {
                Used++;
                _rejected = 0;
            }
            else
            {
                _discardedTicks += _workTicks - _closedTicks;
                Discarded++;
                _rejected = Math.Min(3, _rejected + 1);
            }
            CancelBatch();
        }

        /// <summary>新局清空旧预测，不改变正在执行的规则。调用者应在任务停止后使用。</summary>
        public void Reset()
        {
            // 下一次统计必须先覆写全部二十个槽，不需要清空数组。
            _workTicks = _closedTicks = _discardedTicks = _tailTicks = 0;
            Blocks = Deferred = Used = Discarded = Estimate = _p95 = 0;
            Skips = WaitingFrames = LastOffer = _rejected = 0;
            AtRisk = false;
            TargetBlockMs = -1;
        }

        /// <summary>保留真实慢块并用最近二十块中的第二大值估计长尾。单次尖峰仍全额扣账。</summary>
        internal void Observe(long ticks)
        {
            _workTicks += ticks;
            _history[(int)(Blocks % _history.Length)] = ticks;
            Blocks++;
            Skips = 0;
            if (Blocks >= _history.Length && Blocks % 4 == 0)
            {
                long first = 0;
                long second = 0;
                foreach (long sample in _history)
                {
                    if (sample >= first)
                    {
                        second = first;
                        first = sample;
                    }
                    else if (sample > second)
                    {
                        second = sample;
                    }
                }
                _p95 = second;
            }
            // 单次极慢块先保护下一次领取，稳定后再按统计下限和短期趋势恢复。
            Estimate = Math.Max(ticks, Math.Max(_p95, (Estimate * 7 + ticks) / 8));
        }

        /// <summary>平滑后的单块成本，单位为单调时钟刻度。高峰立即生效，回落逐步发生。</summary>
        internal long Estimate;
        /// <summary>连续因预测过大而跳过的次数，只衰减预测，不强行突破预算。</summary>
        internal int Skips;
        /// <summary>最近一次申报的显示帧，同一任务每帧只排一次。</summary>
        internal int LastOffer;
        /// <summary>连续申报却未获得步骤的帧数，断开申报后重计。</summary>
        public int WaitingFrames { get; internal set; }
        /// <summary>本任务实际进入的块数。</summary>
        public long Blocks { get; internal set; }
        /// <summary>本任务累计因预测成本而放弃的机会。</summary>
        public long Deferred { get; internal set; }
        /// <summary>最近的单块估计毫秒数，未执行时为零。</summary>
        public double ExpectedMs => Estimate * 1000d / Stopwatch.Frequency;
    }

    /// <summary>可选工作的重要性。正式逻辑、首次提示与必须当帧提交的消息不参加排队。</summary>
    public enum RevFramePriority
    {
        /// <summary>下一次提交马上要使用，来不及仍由原业务补齐。</summary>
        Due,
        /// <summary>有预计使用期限的准备。</summary>
        Preparation,
        /// <summary>可随时丢弃的缓存填充。</summary>
        Speculative
    }

    /// <summary>
    /// 同一主线程共享的可选工作预算。宿主开窗后可直接 Run，也可收集多个 Offer 再在同帧 Dispatch。
    /// 不改变 RevTask 续体顺序。派发结束、换帧或关闭均释放排队引用，跨帧游标归业务。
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
        /// <summary>固定容量的当帧请求。只在宿主创建时分配，满时拒绝新请求。</summary>
        private readonly Request[] _requests = new Request[16];
        /// <summary>已登记且尚未释放的槽数。</summary>
        private int _count;
        /// <summary>防止有效性检查或 Step 再次提交、派发或开窗。</summary>
        private bool _dispatching;
        /// <summary>该帧是否已完成汇总，拒绝晚到的排队请求。</summary>
        private bool _sealed;
        /// <summary>连续轻载样本数。只在相邻帧且目标不变时沿用。</summary>
        private int _light;
        /// <summary>连续明显迟帧数，用于暂停可选工作。</summary>
        private int _late;
        /// <summary>自适应开窗时的目标毫秒，固定开窗置零。</summary>
        private double _target;
        /// <summary>压力帧只接纳即将使用的排队任务。直接 Run 的时限仍由调用点和全局上限共同控制。</summary>
        public bool UrgentOnly { get; private set; }
        /// <summary>上一帧从开窗到本轮派发结束的墙钟毫秒。负数表示缺测。</summary>
        private double _observed = -1;
        /// <summary>当帧请求只持有工作和有效性检查，不接管场景所有权。</summary>
        private struct Request
        {
            /// <summary>业务的可恢复计算。</summary>
            internal IRevFrameWork Work;
            /// <summary>同一个任务独占的成本与等待记录。</summary>
            internal RevSliceCost Cost;
            /// <summary>派发前由业务复核当前域、输入和生命周期。</summary>
            internal Func<bool> Valid;
            /// <summary>包含紧迫性与等待补偿的排序值，小值优先。</summary>
            internal int Rank;
            /// <summary>紧急任务允许在收缩帧继续尝试。</summary>
            internal bool Due;
            /// <summary>同级每帧预计需要的毫秒，仅用于打破平局。</summary>
            internal double Demand;
            /// <summary>一次调用最多尝试的块数。</summary>
            internal int Steps;
            /// <summary>单项耗时上限，不能突破全局窗口。</summary>
            internal double SliceMs;
        }

        /// <summary>最近一次派发完成时的数值，不保存场景引用。供下一帧早于派发的诊断读取。</summary>
        public readonly struct DispatchSample
        {
            /// <summary>实际完成派发的宿主帧号。</summary>
            public readonly int Frame;
            /// <summary>参与本次排序的任务数。</summary>
            public readonly int Offered;
            /// <summary>当帧所有可选任务进入的块数，含直接调用。</summary>
            public readonly int Steps;
            /// <summary>自开窗至派发结束已消费的任务毫秒。</summary>
            public readonly double SpentMs;
            /// <summary>设备与迟帧共同决定的毫秒上限。</summary>
            public readonly double LimitMs;
            /// <summary>最慢单块毫秒，供定位无法抢占的内层循环。</summary>
            public readonly double PeakBlockMs;
            /// <summary>拿不到一步的有效申报数。</summary>
            public readonly int Missed;
            /// <summary>业务主动否决的过期申报数。</summary>
            public readonly int Invalidated;
            /// <summary>超出局部或全局剩余额度的调用数。</summary>
            public readonly int Overruns;
            /// <summary>最长连续等待帧数。</summary>
            public readonly int LongestWait;

            /// <summary>清除队列之前只复制数值，未发生派发的帧不冒充新样本。</summary>
            internal DispatchSample(RevFrameScheduler source)
            {
                Frame = source._frame;
                Offered = source._count;
                Steps = source.Steps;
                SpentMs = source.SpentMs;
                LimitMs = source.LimitMs;
                PeakBlockMs = source.PeakBlockMs;
                Missed = source.Missed;
                Invalidated = source.Invalidated;
                Overruns = source.Overruns;
                LongestWait = source.LongestWait;
            }
        }

        /// <summary>当前宿主最后一次完整派发的样本，关闭时清空。</summary>
        public DispatchSample? LastDispatch { get; private set; }

        /// <summary>本帧全部可选工作共享的毫秒上限，当前窗口可能更短。</summary>
        public double LimitMs => _limit / TicksPerMs;
        /// <summary>本帧执行过的最慢单块墙钟毫秒。</summary>
        public double PeakBlockMs { get; private set; }
        /// <summary>本帧没有拿到任何一步的有效请求数。</summary>
        public int Missed { get; private set; }
        /// <summary>本帧派发时观察到的最长连续空等帧数，统计饱和上限为一百万帧。</summary>
        public int LongestWait { get; private set; }
        /// <summary>本帧已登记但因输入失效而撤回的请求数。</summary>
        public int Invalidated { get; private set; }
        /// <summary>本帧最后一步超过领取时间的调用次数，含局部时间限制。</summary>
        public int Overruns { get; private set; }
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
            if (_running || _dispatching || (_open && _frame == frame))
            {
                return;
            }
            ClearRequests();
            _sealed = false;
            UrgentOnly = false;
            _target = 0;
            _observed = -1;
            PeakBlockMs = 0;
            Missed = LongestWait = Invalidated = Overruns = 0;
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
            return RunPredicted(frame, work, maxSteps, sliceMs, null);
        }

        /// <summary>按工作块历史成本决定是否再开始一步。冷任务首次只试一块，未完成的业务必须保留同步兜底。</summary>
        public bool RunPredicted(int frame, IRevFrameWork work, int maxSteps, double sliceMs, RevSliceCost cost)
        {
            return !_dispatching && RunCore(frame, work, maxSteps, sliceMs, cost);
        }

        /// <summary>即时入口和批量派发共用核算。有效性检查期间不开放嵌套的外部领取。</summary>
        private bool RunCore(int frame, IRevFrameWork work, int maxSteps, double sliceMs, RevSliceCost cost)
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
            if (cost != null && cost.Estimate == 0)
            {
                maxSteps = 1;
            }
            long now = start;
            _running = true;
            try
            {
                for (int i = 0; _open && i < maxSteps && now - start < left; i++)
                {
                    if (cost != null && cost.Estimate > left - (now - start))
                    {
                        cost.Deferred++;
                        // 早先的冷调用不应永久封死任务。只有未取得任何机会的调用才逐步重估。
                        if (i == 0 && ++cost.Skips >= 4)
                        {
                            cost.Estimate /= 2;
                            cost.Skips = 0;
                        }
                        break;
                    }
                    Steps++;
                    bool done = work.Step();
                    long end = Stopwatch.GetTimestamp();
                    long ticks = Math.Max(1, end - now);
                    PeakBlockMs = Math.Max(PeakBlockMs, ticks / TicksPerMs);
                    if (cost != null)
                    {
                        cost.Observe(ticks);
                    }
                    if (done)
                    {
                        return true;
                    }
                    now = end;
                }
                return false;
            }
            finally
            {
                // 即使回调失败或最后一块超时也要记账，异常仍原样交回任务所有者。
                long elapsed = Stopwatch.GetTimestamp() - start;
                _spent += elapsed;
                if (elapsed > left)
                {
                    Overruns++;
                }
                _running = false;
            }
        }

        /// <summary>
        /// 宿主在 Update 前段开窗，随后必须在同帧统一 Dispatch 才有完整的轻载样本。
        /// 迟帧快速退让，连续八次轻载才放宽。maxMs 由设备策略给出，不修改目标帧率或业务时钟。
        /// </summary>
        public void BeginAdaptiveFrame(int frame, double targetMs, double previousMs, double reserveMs, double maxMs)
        {
            if (_running || _dispatching || (_open && _frame == frame))
            {
                return;
            }
            bool consecutive = _open && unchecked(frame - _frame) == 1 && _target == targetMs;
            bool valid = targetMs > 0 && targetMs <= 1000 && previousMs >= 0 && previousMs < double.PositiveInfinity &&
                reserveMs >= 0 && reserveMs < targetMs && maxMs > 0 && maxMs <= targetMs;
            // 帧间隔可能包含同步等待。只有上一帧的主线程区间也短、没有超支，才积累轻载信用。
            bool light = valid && consecutive && _observed >= 0 && _observed < (targetMs - reserveMs) * .6 &&
                previousMs <= targetMs * 1.03 && Overruns == 0;
            _light = light ? Math.Min(8, _light + 1) : 0;
            bool late = valid && previousMs > targetMs * 1.1;
            _late = late ? (consecutive ? Math.Min(2, _late + 1) : 1) : 0;
            double cap = _light >= 8 ? 2 : 1;
            if (late || (consecutive && (_observed >= targetMs - reserveMs || Overruns > 0)))
            {
                cap = .25;
            }
            if (_late >= 2)
            {
                cap = 0;
            }
            BeginFrame(frame, targetMs, previousMs, reserveMs, valid ? Math.Min(maxMs, cap) : 0);
            _target = valid ? targetMs : 0;
            UrgentOnly = LimitMs <= .25;
        }

        /// <summary>
        /// 只登记本帧的可选工作。每个任务独占一份成本记录，调用方在派发前可用 valid 否决过期输入。
        /// 返回 true 仅表示收到了申请。队满、重复、非法和过期请求返回 false，原业务照常兜底。
        /// </summary>
        public bool Offer(int frame, IRevFrameWork work, RevSliceCost cost, RevFramePriority priority, int framesLeft, int remaining,
                          int maxSteps, double sliceMs, Func<bool> valid = null)
        {
            if (!_open || _frame != frame || _running || _dispatching || _sealed || _count == _requests.Length ||
                work == null || cost == null || remaining <= 0 || maxSteps <= 0 || !(sliceMs > 0) || double.IsInfinity(sliceMs) ||
                (uint)priority > (uint)RevFramePriority.Speculative)
            {
                return false;
            }
            for (int i = 0; i < _count; i++)
            {
                if (ReferenceEquals(_requests[i].Work, work) || ReferenceEquals(_requests[i].Cost, cost))
                {
                    return false;
                }
            }
            if (unchecked(frame - cost.LastOffer) != 1)
            {
                cost.WaitingFrames = 0;
            }
            cost.LastOffer = frame;
            // 等待补偿可提升普通准备的次序，始终给即将使用的任务留出最高档。同分按预计每帧需求降序。
            int frames = Math.Max(1, framesLeft);
            int rank = (int)priority * 8 + Math.Min(7, frames - 1) - Math.Min(24, cost.WaitingFrames);
            if (priority == RevFramePriority.Due)
            {
                // 紧急任务始终排在普通准备前面，同档最多区分八个剩余机会。
                rank -= 7;
            }
            else
            {
                rank = Math.Max(1, rank);
            }
            // 只收缩无效预测的可选步数。到期时仍走原入口，不能因此延迟正式提交。
            if (cost.Probing)
            {
                maxSteps = Math.Min(maxSteps, 2);
            }
            double demand = cost.ExpectedMs * remaining / frames;
            double allowance = Math.Min(sliceMs, LimitMs);
            long requiredPerFrame = (remaining + (long)frames - 1) / frames;
            cost.TargetBlockMs = requiredPerFrame > maxSteps ? 0 : allowance / requiredPerFrame;
            cost.AtRisk = cost.TargetBlockMs <= 0 || cost.ExpectedMs > cost.TargetBlockMs;
            // 预计吃不完的任务在同一优先级内提前一个机会，不能跨过紧急档。
            if (cost.AtRisk && frames > 1 && !cost.Probing)
            {
                rank = Math.Max(priority == RevFramePriority.Due ? -31 : 1, rank - 1);
            }
            int at = _count++;
            while (at > 0 && (_requests[at - 1].Rank > rank || (_requests[at - 1].Rank == rank && _requests[at - 1].Demand < demand)))
            {
                _requests[at] = _requests[at - 1];
                at--;
            }
            _requests[at] = new Request
            {
                Work = work, Cost = cost, Valid = valid, Rank = rank, Demand = demand,
                Steps = maxSteps, SliceMs = sliceMs, Due = priority == RevFramePriority.Due
            };
            return true;
        }

        /// <summary>宿主在所有申报之后调用一次。每项只领一次额度，失败时仍释放全部引用，绝不把回调带到下一帧执行。</summary>
        public void Dispatch(int frame)
        {
            if (!_open || _frame != frame || _running || _dispatching || _sealed)
            {
                return;
            }
            _sealed = _dispatching = true;
            try
            {
                for (int i = 0; i < _count && _open; i++)
                {
                    Request request = _requests[i];
                    RevSliceCost cost = request.Cost;
                    if (request.Valid != null && !request.Valid())
                    {
                        Invalidated++;
                        cost.WaitingFrames = 0;
                        continue;
                    }
                    int before = Steps;
                    if (!UrgentOnly || request.Due)
                    {
                        RunCore(frame, request.Work, request.Steps, request.SliceMs, cost);
                    }
                    if (Steps == before)
                    {
                        Missed++;
                        cost.WaitingFrames = Math.Min(1000000, cost.WaitingFrames + 1);
                        LongestWait = Math.Max(LongestWait, cost.WaitingFrames);
                    }
                    else
                    {
                        cost.WaitingFrames = 0;
                    }
                }
                if (_open)
                {
                    LastDispatch = new DispatchSample(this);
                }
            }
            finally
            {
                _dispatching = false;
                ClearRequests();
                _observed = (Stopwatch.GetTimestamp() - _start) / TicksPerMs;
            }
        }

        /// <summary>只清理实际使用过的槽位，释放工作对象与场景委托。</summary>
        private void ClearRequests()
        {
            if (_count > 0)
            {
                Array.Clear(_requests, 0, _count);
                _count = 0;
            }
        }

        /// <summary>两个同级任务轮换先手，每个最多领取半个局部额度。不同期限的工作仍由宿主按期限先后调用。</summary>
        public void Alternate(int frame, IRevFrameWork first, RevSliceCost firstCost, IRevFrameWork second, RevSliceCost secondCost, int blocks, double totalMs, ref bool reverse)
        {
            bool swap = reverse;
            reverse = !reverse;
            RunPredicted(frame, swap ? second : first, blocks, totalMs * .5, swap ? secondCost : firstCost);
            RunPredicted(frame, swap ? first : second, blocks, totalMs * .5, swap ? firstCost : secondCost);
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
            LastDispatch = null;
            ClearRequests();
            _target = 0;
            _light = _late = 0;
            _available = 0;
            _limit = 0;
        }
    }
}
