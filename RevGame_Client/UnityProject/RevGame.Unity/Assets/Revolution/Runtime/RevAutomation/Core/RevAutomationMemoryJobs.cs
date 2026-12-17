// RevAutomationMemoryJobs —— 有界的内存工单账本，传输线程只接收数据，业务仍由原来的主线程执行器处理。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Revolution
{
    /// <summary>
    /// 一次提交只执行一次。读取结果后的 Ack 释放大响应，但保留小型身份记录至原始 deadline。
    /// 新协议请求携带绝对期限；期限已过的重发直接拒绝，不能因清掉记录再次产生业务效果。
    /// 旧协议没有绝对期限，身份保留到服务重启；达到容量明确拒绝，不悄悄忘记旧请求。
    /// </summary>
    public sealed class RevAutomationMemoryJobs
    {
        [Serializable]
        public sealed class Job
        {
            public string id, action, payload, fingerprint, response;
            public bool confirm, cancelled, started, acknowledged, expirable;
            public long deadlineTicks, finishedTicks;
            /// <summary>同一请求可有多个读者。只在实际等待时建立信号，域重载以原 ID 重新订阅。</summary>
            [NonSerialized] internal TaskCompletionSource<bool> Completion;
            /// <summary>终态纳入缓存时计算一次 UTF-8 字节数。确认或过期时从预算中扣除。</summary>
            [NonSerialized] internal int ResponseBytes;
        }
        private readonly object _gate = new object();
        private readonly Dictionary<string, Job> _jobs = new Dictionary<string, Job>(StringComparer.Ordinal);
        private readonly Queue<Job> _queue = new Queue<Job>();
        /// <summary>只索引可过期的终态身份，到期摘除时不需要扫整张去重表。</summary>
        private readonly SortedSet<Job> _expiry = new SortedSet<Job>(Comparer<Job>.Create(CompareExpiry));
        /// <summary>有回执的工单按完成时间排序，只有最早的回执可能先超期或超出容量预算。</summary>
        private readonly SortedSet<Job> _results = new SortedSet<Job>(Comparer<Job>.Create(CompareResults));
        /// <summary>当前尚未确认的终态回执合计占用的 UTF-8 字节。</summary>
        private long _responseBytes;
        public const int IdentityCapacity = 16384;
        public const int QueueCapacity = 16;
        public const int ResultCapacity = 128;
        public const long ResultByteCapacity = 32L * 1024 * 1024;
        /// <summary>有期限的等待每次最多一秒，最多八个，给提交、取消和确认留出 HTTP 处理容量。</summary>
        public const int MaxWaitMilliseconds = 1000;
        private const int WaitCapacity = 8;
        private int _waiters;

        public static string Fingerprint(string body)
        {
            using (var hash = SHA256.Create()) { return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(body))); }
        }
        public bool Add(Job job, DateTime now)
        {
            lock (_gate)
            {
                Prune(now);
                if (job.deadlineTicks <= now.Ticks) { throw new ArgumentException("Expired：原始请求已过期，未重新执行"); }
                if (_jobs.TryGetValue(job.id, out Job old))
                {
                    if (old.fingerprint != job.fingerprint) { throw new ArgumentException("请求 id 已被不同参数使用"); }
                    return false;
                }
                if (_jobs.Count >= IdentityCapacity || _queue.Count >= QueueCapacity)
                { throw new InvalidOperationException("Busy：内存工单容量已满，请等待或结束旧会话"); }
                _jobs.Add(job.id, job); _queue.Enqueue(job); return true;
            }
        }
        /// <summary>仅检查队首类型，不改变请求归属，真正消费仍由 Take 执行。</summary>
        public Job Peek()
        {
            lock (_gate)
            {
                return _queue.Count == 0 ? null : _queue.Peek();
            }
        }

        /// <summary>唯一主线程消费者按顺序领取，不允许跳过前面的写操作。</summary>

        public Job Take()
        {
            lock (_gate)
            {
                if (_queue.Count == 0) { return null; }
                Job job = _queue.Dequeue(); job.started = true; return job;
            }
        }
        public Job Find(string id) { lock (_gate) { return _jobs.TryGetValue(id, out Job job) ? job : null; } }
        public bool Cancel(string id)
        {
            lock (_gate)
            {
                if (!_jobs.TryGetValue(id, out Job job) || job.finishedTicks != 0)
                {
                    return false;
                }
                job.cancelled = true;
                return true;
            }
        }
        /// <summary>原工单首次进入终态后发布结果并唤醒等待方，重复完成不覆盖已发布结果。</summary>
        public void Complete(string id, string response)
        {
            lock (_gate)
            {
                if (!_jobs.TryGetValue(id, out Job job) || job.finishedTicks != 0)
                {
                    return;
                }
                job.response = response; job.finishedTicks = DateTime.UtcNow.Ticks; job.payload = null;
                if (job.expirable)
                {
                    _expiry.Add(job);
                }
                IndexResult(job);
                Prune(DateTime.UtcNow);
                job.Completion?.TrySetResult(true);
                job.Completion = null;
            }
        }

        /// <summary>读取或订阅原工单。提交方无需构造进行中快照，超时可直接返回接单回执。</summary>
        public async Task<string> WaitResponse(string id, string session, int milliseconds, CancellationToken shutdown, bool includePending = true)
        {
            if (milliseconds <= 0 || shutdown.IsCancellationRequested)
            {
                return Response(id, session, includePending);
            }
            Task completion;
            lock (_gate)
            {
                if (_waiters >= WaitCapacity || !_jobs.TryGetValue(id, out Job job) || job.finishedTicks != 0)
                {
                    return Response(id, session, includePending);
                }
                _waiters++;
                if (job.Completion == null)
                {
                    job.Completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                }
                completion = job.Completion.Task;
            }
            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown))
                {
                    var expired = Task.Delay(Math.Min(milliseconds, MaxWaitMilliseconds), timeout.Token);
                    await Task.WhenAny(completion, expired).ConfigureAwait(false);
                    timeout.Cancel();
                }
                return Response(id, session, includePending);
            }
            finally
            {
                lock (_gate) { _waiters--; }
            }
        }

        /// <summary>省略参数为即时状态查询。限制等待时长，拒绝无效输入。</summary>
        public static int ParseWait(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return 0;
            }
            if (!int.TryParse(value, out int milliseconds) || milliseconds < 0 || milliseconds > MaxWaitMilliseconds)
            {
                throw new ArgumentException("waitMs 必须是 0 至 1000 的整数");
            }
            return milliseconds;
        }
        /// <summary>领取后立即回收回执预算，身份继续承担防重放。</summary>
        public bool Ack(string id)
        {
            lock (_gate)
            {
                if (!_jobs.TryGetValue(id, out Job job) || job.finishedTicks == 0) { return false; }
                ReleaseResult(job);
                return true;
            }
        }
        /// <summary>在同一把锁下查询指定结果是否已由客户端确认，用于延迟关闭该 Player 的连接。</summary>
        internal bool IsAcknowledged(string id)
        {
            lock (_gate)
            {
                return _jobs.TryGetValue(id, out Job job) && job.acknowledged;
            }
        }

        /// <summary>直接读取活跃状态或终态。提交方可省略活跃状态，兼容查询仍返回排队详情。</summary>
        public string Response(string id, string session, bool includePending = true)
        {
            lock (_gate)
            {
                Prune(DateTime.UtcNow);
                if (!_jobs.TryGetValue(id, out Job job)) { return null; }
                if (job.response != null) { return job.response; }
                if (job.finishedTicks == 0)
                {
                    if (!includePending)
                    {
                        return null;
                    }
                    return RevAutomationJson.Write(new Dictionary<string, object>
                    {
                        ["success"] = true, ["pending"] = true, ["id"] = id,
                        ["state"] = job.cancelled ? "CancellationRequested" : job.started ? "Running" : "Queued"
                    });
                }
                return RevAutomationJson.Write(new Dictionary<string, object> { ["success"] = false, ["id"] = id, ["sessionId"] = session,
                    ["error"] = "ResultExpired", ["message"] = "结果已确认或超过保留上限；请求身份仍保留，业务没有重新执行。" });
            }
        }
        public int Count { get { lock (_gate) { return _jobs.Count; } } }
        public int Pending { get { lock (_gate) { return _jobs.Values.Count(j => j.finishedTicks == 0); } } }

        /// <summary>只处理已到期的身份和超预算的旧回执，一般请求只检查两个队首。</summary>
        private void Prune(DateTime now)
        {
            while (_expiry.Count > 0)
            {
                Job expired = _expiry.Min;
                if (expired.deadlineTicks > now.Ticks - TimeSpan.TicksPerMinute)
                {
                    break;
                }
                _expiry.Remove(expired);
                ReleaseResult(expired);
                _jobs.Remove(expired.id);
            }
            while (_results.Count > 0)
            {
                Job oldest = _results.Min;
                if (_results.Count <= ResultCapacity && _responseBytes <= ResultByteCapacity &&
                    oldest.finishedTicks >= now.Ticks - TimeSpan.TicksPerMinute * 2)
                {
                    break;
                }
                ReleaseResult(oldest);
            }
        }

        /// <summary>按原截止时间定位最先可以删除的请求身份，同一时间用 ID 稳定排序。</summary>
        private static int CompareExpiry(Job left, Job right)
        {
            int time = left.deadlineTicks.CompareTo(right.deadlineTicks);
            return time == 0 ? string.CompareOrdinal(left.id, right.id) : time;
        }

        /// <summary>按真实完成时间定位最旧的回执，同一时间用 ID 稳定排序。</summary>
        private static int CompareResults(Job left, Job right)
        {
            int time = left.finishedTicks.CompareTo(right.finishedTicks);
            return time == 0 ? string.CompareOrdinal(left.id, right.id) : time;
        }

        /// <summary>首次发布或跨域恢复时建立回执索引，只计量一次正文大小。</summary>
        private void IndexResult(Job job)
        {
            if (job.response != null)
            {
                job.ResponseBytes = Encoding.UTF8.GetByteCount(job.response);
                _responseBytes += job.ResponseBytes;
                _results.Add(job);
            }
        }

        /// <summary>释放回执正文和预算，保留工单身份、完成时间与已确认状态。</summary>
        private void ReleaseResult(Job job)
        {
            if (_results.Remove(job))
            {
                _responseBytes -= job.ResponseBytes;
                job.ResponseBytes = 0;
            }
            job.response = null;
            job.acknowledged = true;
        }
        /// <summary>重载时只保留尚未确认的任务，响应过大时标记结果不可恢复；不把图像 base64 写进检查点。</summary>
        public Job[] Snapshot()
        {
            lock (_gate)
            {
                Prune(DateTime.UtcNow);
                return _jobs.Values.Select(j => new Job { id = j.id, action = j.action, fingerprint = j.fingerprint,
                    payload = j.finishedTicks == 0 ? j.payload : null, confirm = j.confirm, cancelled = j.cancelled,
                    started = j.started, expirable = j.expirable, deadlineTicks = j.deadlineTicks, finishedTicks = j.finishedTicks,
                    acknowledged = j.acknowledged, response = j.response }).ToArray();
            }
        }
        public void Restore(Job[] jobs)
        {
            lock (_gate)
            {
                foreach (Job job in jobs ?? Array.Empty<Job>())
                {
                    if (_jobs.Count >= IdentityCapacity || _jobs.ContainsKey(job.id))
                    {
                        continue;
                    }
                    // JsonUtility 反序列化时可能把没有回执的字符串变为空串。
                    // 归一为 null，GET 才会按实际状态返回 pending 或 ResultExpired。
                    if (string.IsNullOrEmpty(job.response))
                    {
                        job.response = null;
                    }
                    _jobs.Add(job.id, job);
                    if (job.finishedTicks != 0 && job.expirable)
                    {
                        _expiry.Add(job);
                    }
                    IndexResult(job);
                }
                // 未启动的排队请求在重载后由宿主判 Interrupted，不能自动重放变更。
                Prune(DateTime.UtcNow);
            }
        }
    }
}
#endif
