#if UNITY_EDITOR_WIN
using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Revolution;
using UnityEditor;
using UnityEngine;

namespace RevGame.Bootstrap
{
    /// <summary>只在 Windows 编辑器按需观察主循环外的等待。只读当前进程，窗口内不写文件、不打印逐帧日志。</summary>
    public sealed class LobbyGapProbe
    {
        /// <summary>Windows 进程内存计数器。工作集和缺页计数均覆盖编辑器整个进程。</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Memory
        {
            /// <summary>结构长度和累计缺页数，包含软缺页。</summary>
            internal uint Size, Faults;
            /// <summary>工作集与系统保留字段，按原生指针宽度对齐。</summary>
            internal UIntPtr Peak, Working, PagedPeak, Paged, NonPagedPeak, NonPaged, Swap, SwapPeak;
        }

        /// <summary>从调用线程本身取样，不依赖线程名称。</summary>
        [DllImport("kernel32.dll")]
        private static extern bool GetThreadTimes(IntPtr thread, out long creation, out long exit, out long kernel, out long user);

        /// <summary>取主线程累计的执行周期。和墙钟分开列示，不假设处理器频率恒定。</summary>
        [DllImport("kernel32.dll")]
        private static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);

        /// <summary>读取当前编辑器进程的内存计数。</summary>
        [DllImport("psapi.dll")]
        private static extern bool GetProcessMemoryInfo(IntPtr process, out Memory counters, int size);

        /// <summary>Windows 的当前进程和线程伪句柄，无需打开或关闭系统对象。</summary>
        private static readonly IntPtr ProcessHandle = new IntPtr(-1), ThreadHandle = new IntPtr(-2);
        /// <summary>固定结构大小，窗口内不再反射。</summary>
        private static readonly int MemorySize = Marshal.SizeOf<Memory>();
        /// <summary>单调时间戳到毫秒的换算。</summary>
        private static readonly double Ms = 1000d / Stopwatch.Frequency;
        /// <summary>最近一次记录。只持有数值，结束后立即解除回调。</summary>
        private static LobbyGapProbe _last;
        /// <summary>在原有帧探针上采集两端，避免维护第二棵主循环。</summary>
        private CampaignLoopCapture _loop;
        /// <summary>固定容量记录。最长约一分钟，达到任一上限自动结束。</summary>
        private readonly Gap[] _samples = new Gap[8192];
        /// <summary>完整配对数和时间上限。</summary>
        private int _count;
        /// <summary>到期后在编辑器更新中安全移除回调。</summary>
        private long _deadline;
        /// <summary>开窗时一次性对齐 UTC 和单调时钟，方便与系统调度记录对照。</summary>
        private long _origin, _utc;
        /// <summary>基线模式只取单调时钟。</summary>
        private bool _baseline;
        /// <summary>上一轮根循环结束时的系统状态。</summary>
        private Point _end;
        /// <summary>最近一次编辑器更新的位置。</summary>
        private long _editor;
        /// <summary>首次进入公开编辑器更新委托的位置，不替换或重排已有监听。</summary>
        private long _firstEditor;
        /// <summary>旁路线程只观察自身的唤醒时间，不调用 Unity API。</summary>
        private volatile bool _quit;
        /// <summary>最近一次被调度的时刻，以及本次间隔内最长的唤醒间隔。</summary>
        private long _pulse, _longest;
        /// <summary>对照线程与主线程共享的循环结束时刻。裁掉跨界的唤醒间隔。</summary>
        private long _boundary;
        /// <summary>最近一次系统计数读取的耗时，避免把观察开销误判为游戏等待。</summary>
        private long _readPeak;
        /// <summary>本次测量中系统计数读取开销的合计。</summary>
        private long _cost;
        /// <summary>每个循环外间隔内两类项目轮询的耗时。</summary>
        private long _preview, _files;

        /// <summary>一次边界的数值快照。线程时间使用 Windows 的 100 纳秒单位，分辨率受调度时钟限制。</summary>
        private struct Point
        {
            /// <summary>主进程缺页与工作集。</summary>
            internal Memory Memory;
            /// <summary>单调时钟和当前线程的实际执行时间。</summary>
            internal long Wall, Cpu;
            /// <summary>主线程周期计数，读取失败时为零。</summary>
            internal ulong Cycles;
            /// <summary>托管回收次数和框架资源淘汰计数。</summary>
            internal int Gc, Trim;
        }

        /// <summary>上一轮结束到下一轮开始之间的配对数值。</summary>
        private struct Gap
        {
            /// <summary>前一帧序号和该间隔缺页计数增量。</summary>
            internal int Frame, Faults;
            /// <summary>完整间隔、到编辑器回调的区间、主线程 CPU 和两类轮询耗时。</summary>
            internal double Wall, Editor, Cpu, Preview, Files, First, Pulse;
            /// <summary>本间隔内主线程累计的百万周期，缺测记负一。</summary>
            internal double MainCycles;
            /// <summary>工作集变化，单位 KB。</summary>
            internal long Change;
            /// <summary>该间隔开始的近似 Unix 毫秒，精确耗时仍用单调时钟。</summary>
            internal long Start;
            /// <summary>观察期内发生的托管回收次数和资源淘汰数。</summary>
            internal int Gc, Trim;
        }

        /// <summary>短时绘制对照的读数。只在开发者显式请求时临时恢复底层图元。</summary>
        private static string _drawResult = "idle";
        /// <summary>绘制对照不允许和长窗重叠，退出时用代次废弃旧回调。</summary>
        private static int _drawVersion;
        /// <summary>本轮借用的透明度，场景和面板本身优先决定是否还需要隐藏。</summary>
        private static RevGame.UI.HomePanel _drawing;

        /// <summary>在空闲大厅比较原路径查询与实际遮挡查询的分配。在全屏页后进行实际提交次数对照。</summary>
        private static string CompareDraw()
        {
            var home = RevUI.Get<RevGame.UI.HomePanel>();
            if (home == null || !home.IsOpened || _last?._loop != null || _drawing != null)
            {
                throw new RevGMUsageException("请先结束已有窗口，并在大厅或全屏入口落稳后执行");
            }
            if (home.SuspendedInk != null)
            {
                _drawing = home;
                _drawResult = "pending";
                CompareInkAsync(home, ++_drawVersion).Forget();
                return _drawResult;
            }
            if (RevUI.TopOf(RevUILayer.Popup) != null || RevUI.TopOf(RevUILayer.Top) != null)
            {
                return "suspended=False draws=" + UnityStats.drawCalls;
            }
            MeasureLookup(false);
            MeasureLookup(true);
            return $"suspended=False draws={UnityStats.drawCalls} oldLookupBytes={MeasureLookup(false)} lookupBytes={MeasureLookup(true)}";
        }

        /// <summary>比较同一个空闲大厅下的每次查找，预热后只量当前线程分配。</summary>
        private static long MeasureLookup(bool current)
        {
            const int count = 32;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < count; ++i)
            {
                if (current)
                {
                    RevGame.View.LobbySceneView.FindCoveringPanel();
                }
                else
                {
                    RevUI.Get<RevGame.UI.LevelSelectPanel>();
                    RevUI.Get<RevGame.UI.LoadingPanel>();
                    RevUI.TopOf(RevUILayer.Popup);
                }
            }
            return (GC.GetAllocatedBytesForCurrentThread() - before) / count;
        }

        /// <summary>同一全屏页后临时多画四帧大厅，不触碰输入或动画。遮挡变化时由面板接管恢复。</summary>
        private static async RevTask CompareInkAsync(RevGame.UI.HomePanel home, int version)
        {
            var lifetime = home.CaptureLifetime();
            var group = home.SuspendedInk;
            try
            {
                int hidden = UnityStats.drawCalls;
                int batches = UnityStats.batches;
                group.alpha = 1f;
                for (int i = 0; i < 4; ++i)
                {
                    await RevTaskScheduler.NextFrame();
                    if (version != _drawVersion || !lifetime.IsCurrent || group == null || home.SuspendedInk != group)
                    {
                        return;
                    }
                }
                _drawResult = $"suspended=True draws={UnityStats.drawCalls}->{hidden} batches={UnityStats.batches}->{batches}";
            }
            finally
            {
                if (version == _drawVersion)
                {
                    EndDraw();
                }
            }
        }

        /// <summary>只归还仍处在完整遮挡下的显示层，避免迟到的回调把返回后的大厅隐藏。</summary>
        private static void EndDraw()
        {
            ++_drawVersion;
            if (_drawing != null && _drawing.SuspendedInk is CanvasGroup group && group != null && group.alpha == 1f)
            {
                group.alpha = 0f;
            }
            _drawing = null;
            if (_drawResult == "pending")
            {
                _drawResult = "cancelled";
            }
        }

        /// <summary>只观察真实大厅。重复启动不覆盖在途窗口。</summary>
        internal static string Command(string mode, int seconds)
        {
            if (mode == "draw")
            {
                return CompareDraw();
            }
            if (mode == "result")
            {
                return _drawResult;
            }
            if (mode == "start" || mode == "base")
            {
                if (_drawing != null || _last?._loop != null || seconds < 1 || seconds > 60 || !RevUI.IsOpen<RevGame.UI.HomePanel>())
                {
                    throw new RevGMUsageException("请在大厅结束旧窗口，再指定 1 到 60 秒");
                }
                var probe = new LobbyGapProbe { _baseline = mode == "base" };
                probe.Read();
                probe._loop = new CampaignLoopCapture(probe.Begin, probe.End);
                _last = probe;
                probe._utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                probe._origin = Stopwatch.GetTimestamp();
                probe._deadline = probe._origin + Stopwatch.Frequency * seconds;
                EditorApplication.update = new EditorApplication.CallbackFunction(probe.FirstTick) + EditorApplication.update;
                EditorApplication.update += probe.EditorTick;
                AssemblyReloadEvents.beforeAssemblyReload += Stop;
                if (!probe._baseline)
                {
                    var timer = new System.Threading.Thread(probe.Pulse) { IsBackground = true, Name = "LobbyGapClock" };
                    timer.Start();
                }
                return "armed";
            }
            if (mode == "stop")
            {
                Stop();
            }
            else if (mode != "state")
            {
                throw new RevGMUsageException("请使用 start、base、state、stop、draw 或 result");
            }
            return _last?.Report() ?? "idle";
        }

        /// <summary>采样时给两个低频编辑器回调记录区间。没有窗口时跳过。</summary>
        public static long PollStart()
        {
            return _last?._loop != null ? Stopwatch.GetTimestamp() : 0;
        }

        /// <summary>同一间隔内有多次回调时累计。</summary>
        public static void PollEnd(long start, bool preview)
        {
            if (start != 0 && _last?._loop != null)
            {
                long ticks = Stopwatch.GetTimestamp() - start;
                if (preview)
                {
                    _last._preview += ticks;
                }
                else
                {
                    _last._files += ticks;
                }
            }
        }

        /// <summary>窗口结束、退 Play 或卸载 GM 时只移除自己的监听。</summary>
        internal static void Stop()
        {
            EndDraw();
            if (_last?._loop == null)
            {
                return;
            }
            _last._quit = true;
            AssemblyReloadEvents.beforeAssemblyReload -= Stop;
            EditorApplication.update -= _last.FirstTick;
            EditorApplication.update -= _last.EditorTick;
            _last._loop.Dispose();
            _last._loop = null;
        }

        /// <summary>对照线程独立等待约十毫秒，记录实际两次执行的最大间隔。不能据此推断单一阻塞源。</summary>
        private void Pulse()
        {
            long prior = Stopwatch.GetTimestamp();
            while (!_quit && prior < _deadline)
            {
                System.Threading.Thread.Sleep(10);
                long current = Stopwatch.GetTimestamp();
                System.Threading.Interlocked.Exchange(ref _pulse, current);
                long duration = current - Math.Max(prior, System.Threading.Interlocked.Read(ref _boundary));
                if (duration > System.Threading.Interlocked.Read(ref _longest))
                {
                    System.Threading.Interlocked.Exchange(ref _longest, duration);
                }
                prior = current;
            }
        }

        /// <summary>只取该间隔中首次回调，避免后续多次编辑器更新覆盖起点。</summary>
        private void FirstTick()
        {
            if (_firstEditor == 0)
            {
                _firstEditor = Stopwatch.GetTimestamp();
            }
        }

        /// <summary>只标记编辑器回调发生在间隔的何处，不将前后区间推定为某个插件耗时。</summary>
        private void EditorTick()
        {
            _editor = Stopwatch.GetTimestamp();
            if (_editor >= _deadline || _count == _samples.Length || !EditorApplication.isPlaying)
            {
                Stop();
            }
        }

        /// <summary>只读主线程和进程计数，任一系统调用失败保留缺测值。</summary>
        private Point Read()
        {
            long start = Stopwatch.GetTimestamp();
            Point point = default;
            point.Cpu = -1;
            if (!_baseline)
            {
                if (GetThreadTimes(ThreadHandle, out _, out _, out long kernel, out long user))
                {
                    point.Cpu = kernel + user;
                }
                QueryThreadCycleTime(ThreadHandle, out point.Cycles);
                GetProcessMemoryInfo(ProcessHandle, out point.Memory, MemorySize);
                point.Gc = GC.CollectionCount(0);
                point.Trim = RevResAutoUnloader.TotalTrimCount;
            }
            point.Wall = Stopwatch.GetTimestamp();
            _cost += point.Wall - start;
            _readPeak = Math.Max(_readPeak, point.Wall - start);
            return point;
        }

        /// <summary>保留上一个已完成的真实帧号。</summary>
        private int _frame;

        /// <summary>每次离开根循环时开始新配对。</summary>
        private void End(int frame)
        {
            _preview = _files = 0;
            _frame = frame;
            _firstEditor = 0;
            _end = Read();
            System.Threading.Interlocked.Exchange(ref _boundary, _end.Wall);
            System.Threading.Interlocked.Exchange(ref _longest, 0);
        }

        /// <summary>下一轮开始时停止计时。忽略安装时的半帧。</summary>
        private void Begin()
        {
            if (_end.Wall == 0 || _count >= _samples.Length)
            {
                return;
            }
            long now = Stopwatch.GetTimestamp();
            Point next = Read();
            bool memory = _end.Memory.Size != 0 && next.Memory.Size != 0;
            _samples[_count++] = new Gap
            {
                Start = _utc + (long)((_end.Wall - _origin) * Ms),
                Frame = _frame, Wall = (now - _end.Wall) * Ms,
                First = _firstEditor >= _end.Wall ? (_firstEditor - _end.Wall) * Ms : -1,
                Pulse = _baseline ? -1 : Math.Min(now - _end.Wall, Math.Max(System.Threading.Interlocked.Read(ref _longest),
                    now - Math.Max(_end.Wall, System.Threading.Interlocked.Read(ref _pulse)))) * Ms,
                Editor = _editor >= _end.Wall ? (_editor - _end.Wall) * Ms : -1,
                Cpu = _end.Cpu < 0 || next.Cpu < 0 ? -1 : (next.Cpu - _end.Cpu) / 10000d,
                MainCycles = _end.Cycles > 0 && next.Cycles >= _end.Cycles ? (next.Cycles - _end.Cycles) / 1000000d : -1,
                Change = ((long)next.Memory.Working.ToUInt64() - (long)_end.Memory.Working.ToUInt64()) / 1024,
                Faults = memory ? (int)(next.Memory.Faults - _end.Memory.Faults) : -1,
                Gc = next.Gc - _end.Gc, Trim = next.Trim - _end.Trim, Preview = _preview * Ms, Files = _files * Ms
            };
            _end = default;
        }

        /// <summary>查询时才分配回执，保留最长间隔及项目轮询的独立峰值。</summary>
        private string Report()
        {
            if (_loop != null || _count == 0)
            {
                return $"active={_loop != null} count={_count}";
            }
            Array.Sort(_samples, 0, _count, Comparer);
            int longGaps = 0, over100 = 0, over140 = 0, delayedPulse = 0;
            double preview = 0, files = 0;
            for (int i = 0; i < _count; i++)
            {
                if (_samples[i].Wall >= 50)
                {
                    ++longGaps;
                    // 旁路线程也超过 30 毫秒未唤醒时单独计数。时间重合不能直接判定是哪一个线程在等待。
                    if (_samples[i].Pulse >= 30)
                    {
                        ++delayedPulse;
                    }
                    if (_samples[i].Wall >= 100)
                    {
                        ++over100;
                    }
                    if (_samples[i].Wall >= 140)
                    {
                        ++over140;
                    }
                }
                preview = Math.Max(preview, _samples[i].Preview);
                files = Math.Max(files, _samples[i].Files);
            }
            var report = new StringBuilder();
            report.AppendFormat(CultureInfo.InvariantCulture,
                "count={0} base={1} over50={2} p50={3:F2} p95={4:F2} p99={5:F2} preview={6:F3} files={7:F3} readUs={8:F2}",
                _count, _baseline, longGaps, _samples[_count / 2].Wall, _samples[_count / 20].Wall,
                _samples[_count / 100].Wall, preview, files, _cost * Ms * 1000 / _count);
            report.AppendFormat(CultureInfo.InvariantCulture,
                " maxReadMs={0:F2} over100={1} over140={2} longWithPulse30={3}\n",
                _readPeak * Ms, over100, over140, _baseline ? -1 : delayedPulse);
            report.AppendLine("frame gapMs editorIn editorOut mainCpu pulse faults deltaKB gc trim previewMs fileMs utcMs mainMCycles");
            for (int i = 0; i < Math.Min(_count, 12); i++)
            {
                Gap row = _samples[i];
                report.AppendFormat(CultureInfo.InvariantCulture,
                    "{0} {1:F2} {2:F2} {3:F2} {4:F2} {5:F2} {6} {7} {8} {9} {10:F2} {11:F2} {12} {13:F2}\n",
                    row.Frame, row.Wall, row.First, row.Editor, row.Cpu, row.Pulse,
                    row.Faults, row.Change, row.Gc, row.Trim, row.Preview, row.Files, row.Start, row.MainCycles);
            }
            return report.ToString();
        }

        /// <summary>只在已停止的记录上按耗时降序排列。</summary>
        private static readonly System.Collections.Generic.IComparer<Gap> Comparer =
            System.Collections.Generic.Comparer<Gap>.Create((a, b) => b.Wall.CompareTo(a.Wall));
    }
}
#endif
