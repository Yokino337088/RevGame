// RevFrameBudget.cs —— 不依赖 Unity Profiler 的短窗帧归因入口。
// 开发环境及显式编入自动化的浏览器版本可用。业务给同步区段命名，开始采样前 Measure 不读时钟、不创建对象。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace Revolution
{
    /// <summary>主线程上显式测量的职责。嵌套区段把自己的时间从父区段扣除。</summary>
    public enum RevFramePhase
    {
        /// <summary>规则求值、模拟、业务状态提交。</summary>
        Logic,

        /// <summary>主线程准备画面、同步视图或提交渲染数据。</summary>
        RenderPreparation,

        /// <summary>明确的同步等待，例如主线程等工作线程完成。</summary>
        Wait
    }

    /// <summary>管理最近一次采样。开始、查询和取消应在 Unity 主线程调用。</summary>
    public static class RevFrameBudget
    {
        /// <summary>允许采集的最大帧数，限制采样内存与回执大小。</summary>
        private const int MaxFrames = 180;

        /// <summary>正在采集的窗口。常规游玩时为空。</summary>
        private static RevFrameBudgetDriver _active;

        /// <summary>最近一次已完成或已取消的窗口。下一次采样时释放旧数据。</summary>
        private static RevFrameBudgetDriver _last;

        /// <summary>同步区段的值类型租约。使用 using，避免拷贝、跨线程或跨 await。</summary>
        public readonly struct Scope : IDisposable
        {
            /// <summary>发出此租约的那一次窗口。默认租约没有所有者。</summary>
            private readonly RevFrameBudgetSamples _samples;

            /// <summary>窗口中的区段编号。每次成功进入使用不同编号，避免过期租约结束另一段。</summary>
            private readonly int _index;

            /// <summary>只在成功进入真实采样区段时创建租约。</summary>
            internal Scope(RevFrameBudgetSamples samples, int index)
            {
                _samples = samples;
                _index = index;
            }

            /// <summary>结束同步区段。默认租约或旧窗口的租约不会修改当前记录。</summary>
            public void Dispose()
            {
                _samples?.Leave(_index);
            }
        }

#if UNITY_EDITOR
        /// <summary>心跳采集和入队耗时，只在 Editor 主线程更新。</summary>
        private static long _heartbeatCapture;
        /// <summary>后台上一次写操作的耗时。它可以与游戏并行，绝不累加到当前主线程。</summary>
        private static long _heartbeatWrite;
        /// <summary>本域提交的快照数。</summary>
        private static int _published;
        /// <summary>上次开窗时桥接层已完成的写入数。</summary>
        private static int _committed;
        /// <summary>等待写盘时被新快照取代的心跳数。</summary>
        private static int _merged;
        /// <summary>写者已上报的失败次数。</summary>
        private static int _failed;

        /// <summary>只接受主线程发布的数字。后台上次完成值和本次捕获分别保留，不读取文件或保存敏感字段。</summary>
        public static void RecordHeartbeat(long capture, long write, int committed, int merged, int failed)
        {
            _heartbeatCapture = capture;
            _heartbeatWrite = write;
            _published++;
            _committed = committed;
            _merged = merged;
            _failed = failed;
        }

        /// <summary>按需返回编辑器本域累计结果。后台状态在下一次心跳上报，首次写入前无耗时。</summary>
        internal static object HeartbeatState()
        {
            return new Dictionary<string, object>
            {
                ["published"] = _published, ["committed"] = _committed, ["merged"] = _merged, ["failed"] = _failed,
                ["mainMs"] = _published == 0 ? -1 : Milliseconds(_heartbeatCapture),
                ["previousWorkerMs"] = _heartbeatWrite == 0 ? -1 : Milliseconds(_heartbeatWrite)
            };
        }
#endif

        /// <summary>给主线程上的一段同步工作计时。name 应为稳定的常量，不在调用时拼接字符串。</summary>
        public static Scope Measure(RevFramePhase phase, string name)
        {
            // 使用 CLR 引用判空，空闲帧不触发 Unity Object 的原生空值检查。
            RevFrameBudgetDriver active = _active;
            return active is null ? default : active.Samples.Enter(phase, name);
        }

        /// <summary>开始短窗采样。baseline 跳过区段采样，用同一帧边界测工具扰动。</summary>
        internal static object Begin(int frames, int warmupFrames, bool baseline, bool allocations, bool engineTimings, string runId)
        {
            RevRuntimeAutomation.MainThread();
#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
            if (RevWebRuntimeAutomationHost.SampleRevision == 0)
            {
                throw new InvalidOperationException("网页帧归因需要获准且正在可见绘制的测试画布。");
            }
#endif
            if (!Application.isPlaying || _active != null)
            {
                throw new InvalidOperationException("帧归因需要可推进的 Play/开发 Player，且只允许一个采样窗口。");
            }
            if (frames < 1 || frames > MaxFrames || warmupFrames < 0 || warmupFrames > 120)
            {
                throw new ArgumentOutOfRangeException(nameof(frames), "frames 为 1..180，warmupFrames 为 0..120。");
            }
            if (!string.IsNullOrEmpty(runId) && (!Guid.TryParseExact(runId, "N", out _) || runId == _last?.RunId))
            {
                throw new ArgumentException("runId 必须是当前会话尚未使用的 32 位十六进制 ID。", nameof(runId));
            }

            // 在进入计时窗口前分配所有缓冲。宿主只在本轮存在，切场可继续测，退出 Play 自动回收。
            var host = new GameObject("[RevFrameBudget]") { hideFlags = HideFlags.HideInHierarchy };
            try
            {
                UnityEngine.Object.DontDestroyOnLoad(host);
                var driver = host.AddComponent<RevFrameBudgetDriver>();
                driver.Initialize(string.IsNullOrEmpty(runId) ? Guid.NewGuid().ToString("N") : runId,
                    frames, warmupFrames, baseline, allocations, engineTimings);
                _last = null;
                _active = driver;
                return driver.Read(-1);
            }
            catch
            {
                UnityEngine.Object.Destroy(host);
                throw;
            }
        }

        /// <summary>读取进度或终态。完成后 frame 指定 Unity 帧号，-1 返回最长帧。</summary>
        internal static object State(string runId, int frame)
        {
            RevRuntimeAutomation.MainThread();
            RevFrameBudgetDriver session = Find(runId);
            return session is null ? new Dictionary<string, object> { ["status"] = "idle", ["finished"] = true } : session.Read(frame);
        }

        /// <summary>取消匹配 ID 的作业并立即停止采集。窗口未完成时不会输出统计结论。</summary>
        internal static object Cancel(string runId)
        {
            RevRuntimeAutomation.MainThread();
            RevFrameBudgetDriver session = Find(runId);
            if (!(session is null) && ReferenceEquals(session, _active))
            {
                session.Close("cancelled");
            }
            return State(runId, -1);
        }

        /// <summary>匹配工单归属。迟到的取消请求不能影响新一轮。</summary>
        private static RevFrameBudgetDriver Find(string runId)
        {
            RevFrameBudgetDriver session = _active ?? _last;
            if (!string.IsNullOrEmpty(runId) && session?.RunId != runId)
            {
                throw new InvalidOperationException("当前帧归因窗口与 runId 不匹配。");
            }
            return session;
        }

        /// <summary>清除热路径所有者，只留下最近一次可读的托管结果。</summary>
        internal static void Seal(RevFrameBudgetDriver session)
        {
            if (ReferenceEquals(session, _active))
            {
                _active = null;
                _last = session;
            }
        }

        /// <summary>即使关闭域重载，新的 Play 也不复用上次的结果。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession()
        {
            _active = null;
            _last = null;
        }

        /// <summary>用同一高精度频率转换各个区段和整个窗口的计时单位。</summary>
        internal static double Milliseconds(long ticks) => ticks * (1000d / Stopwatch.Frequency);
    }
}
#endif
