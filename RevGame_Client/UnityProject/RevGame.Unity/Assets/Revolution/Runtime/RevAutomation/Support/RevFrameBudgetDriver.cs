// RevFrameBudgetDriver.cs —— 仅在一次短窗内用早期 Update 对齐连续两帧。
// 仅详细采样期间安装循环首尾探针。平时没有 MonoBehaviour、PlayerLoop 注入或常驻 Recorder。由 RevFrameBudget 维护单轮所有权。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Revolution
{
    /// <summary>短时采样宿主。早于常规游戏 Update，记录从本次到下一次 Update 的墙钟间隔。</summary>
    [DefaultExecutionOrder(-32000)]
    internal sealed class RevFrameBudgetDriver : MonoBehaviour
    {
        /// <summary>原生计时回传可能延后四帧，封存 CPU 窗后再只读四次。</summary>
        private const int NativeDelay = 4;

        /// <summary>本轮的随机或调用方指定 ID。</summary>
        internal string RunId { get; private set; }

        /// <summary>固定大小的帧和区段数组。离开窗口后只读。</summary>
        internal RevFrameBudgetSamples Samples { get; private set; }

        /// <summary>可选原生帧计时。为空表示未请求或能力不可用。</summary>
        private RevFrameBudgetNative _native;

        /// <summary>是否请求原生计时，用于区分关闭和平台缺测。</summary>
        private bool _nativeRequested;

        /// <summary>仅测帧间隔的对照模式。</summary>
        private bool _baseline;

        /// <summary>详细采样期间临时持有的循环边界，基线模式不安装。</summary>
        private RevFrameLoopTrace _loop;

        /// <summary>实际可读的主线程托管分配计数。先在采样窗外验证平台确实会递增。</summary>
        private bool _allocatedSupported;

        /// <summary>是否已经打开一个待封存的完整帧。</summary>
        private bool _opened;

#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
        /// <summary>开窗时的页面可见状态版本。可见状态变化后拒绝继续拼接原窗口。</summary>
        private int _webRevision;
#endif

        /// <summary>剩余预热帧数、封存后剩余的原生只读次数和上一帧的 Unity 帧号。</summary>
        private int _warmup, _tail, _frame;

        /// <summary>当前窗口的粗略墙钟截止时间，用来拒绝长时间挂起后继续拼接。</summary>
        private long _deadline;

        /// <summary>采样前后的托管堆占用。-1 表示未请求采样，字节值不是原生内存或显存。</summary>
        private long _heapBefore = -1, _heapAfter = -1;

        /// <summary>采样开始时的设备、画质和游戏环境元数据。</summary>
        private object _environment;

        /// <summary>窗口开头所在场景和焦点，供复查对照条件。</summary>
        private string _startScene;

        /// <summary>窗口结束时的场景和焦点，窗口未完成时不参与结论。</summary>
        private bool _endFocused;

        /// <summary>最后完整帧结束时的场景名。</summary>
        private string _endScene;

        /// <summary>running、completed、cancelled、frame-discontinuity 或 timed-out。</summary>
        private string _status = "running";

        /// <summary>初始化本轮缓冲和可选计数器，执行在预热之前。</summary>
        internal void Initialize(string runId, int frames, int warmup, bool baseline, bool allocations, bool engineTimings)
        {
            RunId = runId;
#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
            _webRevision = RevWebRuntimeAutomationHost.SampleRevision;
#endif
            _baseline = baseline;
            _warmup = warmup;
            Samples = new RevFrameBudgetSamples(frames, baseline);
            _nativeRequested = engineTimings;
            if (engineTimings && RevFrameBudgetNative.IsAvailable())
            {
                _native = new RevFrameBudgetNative(frames, NativeDelay);
                _tail = NativeDelay;
            }
            if (allocations)
            {
                _allocatedSupported = SupportsThreadAllocations();
                _heapBefore = GC.GetTotalMemory(false);
            }
            _startScene = SceneManager.GetActiveScene().name;
            _environment = new Dictionary<string, object>
            {
                ["application"] = Application.productName, ["buildId"] = Application.buildGUID, ["unity"] = Application.unityVersion,
                ["platform"] = Application.platform.ToString(), ["editor"] = Application.isEditor, ["device"] = SystemInfo.deviceModel,
                ["cpu"] = SystemInfo.processorType, ["gpu"] = SystemInfo.graphicsDeviceName, ["graphicsApi"] = SystemInfo.graphicsDeviceType.ToString(),
                ["width"] = Screen.width, ["height"] = Screen.height, ["focused"] = Application.isFocused,
                ["targetFrameRate"] = Application.targetFrameRate, ["vSyncCount"] = QualitySettings.vSyncCount
            };
            _deadline = Stopwatch.GetTimestamp() + 60 * Stopwatch.Frequency;
            if (!baseline)
            {
                _loop = new RevFrameLoopTrace(frames);
            }
        }

        /// <summary>部分 Mono/IL2CPP 版本可能不实现分配 API。只在预热前做一次有实际分配的能力探测。</summary>
        private static bool SupportsThreadAllocations()
        {
#if UNITY_2022_1_OR_NEWER
            try
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                var probe = new byte[128];
                long after = GC.GetAllocatedBytesForCurrentThread();
                GC.KeepAlive(probe);
                return after > before;
            }
            catch (Exception error) when (error is NotSupportedException || error is NotImplementedException)
            {
                return false;
            }
#else
            return false;
#endif
        }

        /// <summary>取相邻帧的同一时点，封存上一帧后才打开下一帧。耗时分析和回执组装发生在封窗后。</summary>
        private void Update()
        {
#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
            // 后台租约会切换调度时钟。在恢复前终止窗口，避免把计时器间隔混入真实绘制。
            if (RevWebRuntimeAutomationHost.SampleRevision != _webRevision)
            {
                Close("web-capture-interrupted");
                return;
            }
#endif
            long now = Stopwatch.GetTimestamp();
            if (now >= _deadline)
            {
                Close("timed-out");
                return;
            }
            if (_warmup > 0)
            {
                _warmup--;
                return;
            }
            if (Samples.Completed == Samples.Rows.Length)
            {
                // 只领回延迟的原生回执。这里不再计时，也不再请求新图形数据。
                if (_tail-- > 0)
                {
                    _native.Advance(false);
                    if (_tail > 0)
                    {
                        return;
                    }
                }
                Close("completed");
                return;
            }

            int frame = Time.frameCount;
            if (_opened && frame != _frame + 1)
            {
                Close("frame-discontinuity");
                return;
            }
            long allocated = -1;
#if UNITY_2022_1_OR_NEWER
            if (_allocatedSupported)
            {
                allocated = GC.GetAllocatedBytesForCurrentThread();
            }
#endif
            if (_opened)
            {
                // 两相邻 Update 之间只接受恰好一个循环尾和下一循环头，漏点时显示缺测。
                _loop?.Record(Samples.Completed, _frame, now);
                Samples.Close(frame, now, allocated);
                if (Samples.Completed == Samples.Rows.Length)
                {
                    _heapAfter = _heapBefore >= 0 ? GC.GetTotalMemory(false) : -1;
                    _endScene = SceneManager.GetActiveScene().name;
                    _endFocused = Application.isFocused;
                    _native?.Advance(false);
                    if (_tail == 0)
                    {
                        Close("completed");
                    }
                    return;
                }
            }
            _native?.Advance(true);
            _opened = true;
            _frame = frame;
            _loop?.Open(now);
            Samples.Open(frame, now, allocated);
        }

        /// <summary>清空活动所有权后禁用并销毁宿主，只保留最近的纯托管证据供查询。</summary>
        internal void Close(string status)
        {
            _status = status;
            _loop?.Dispose();
            Samples.Stop();
            _native?.Seal();
            RevFrameBudget.Seal(this);
            enabled = false;
            Destroy(gameObject);
        }

        /// <summary>退出 Play、宿主意外销毁时关闭窗口，避免旧引用继续写数组。</summary>
        private void OnDestroy()
        {
            if (_status == "running" && Samples != null)
            {
                _loop?.Dispose();
                _status = "cancelled";
                Samples.Stop();
                RevFrameBudget.Seal(this);
            }
        }

        /// <summary>采样中只返回进度。成功终态返回各帧间隔和一帧明细，默认取本轮最长帧。</summary>
        internal object Read(int frame)
        {
            if (_status != "completed")
            {
                return new Dictionary<string, object>
                {
                    ["runId"] = RunId, ["status"] = _status, ["finished"] = _status != "running",
                    ["frames"] = Samples.Completed, ["requestedFrames"] = Samples.Rows.Length
                };
            }
            var rows = Samples.Rows;
            var sorted = rows.OrderBy(row => row.Elapsed).ToArray();
            var peak = sorted[sorted.Length - 1];
            var p95 = sorted[(int)Math.Ceiling(rows.Length * .95) - 1];
            int selected = frame == -1 ? peak.Frame - rows[0].Frame : frame - rows[0].Frame;
            if (selected < 0 || selected >= rows.Length)
            {
                throw new ArgumentException("此 Unity 帧号不在本次窗口中。", nameof(frame));
            }
            double elapsed = rows.Sum(row => RevFrameBudget.Milliseconds(row.Elapsed));
            return new Dictionary<string, object>
            {
                ["runId"] = RunId, ["status"] = _status, ["finished"] = true, ["baseline"] = _baseline, ["frames"] = rows.Length,
                ["p50Ms"] = RevFrameBudget.Milliseconds(sorted[(int)Math.Ceiling(rows.Length * .5) - 1].Elapsed),
                ["p95Ms"] = RevFrameBudget.Milliseconds(p95.Elapsed), ["p95Frame"] = p95.Frame,
                ["p99Ms"] = RevFrameBudget.Milliseconds(sorted[(int)Math.Ceiling(rows.Length * .99) - 1].Elapsed),
                ["maxMs"] = RevFrameBudget.Milliseconds(peak.Elapsed),
                ["fps"] = elapsed > 0 ? rows.Length * 1000d / elapsed : -1,
                ["frameTimes"] = rows.Select(row => new Dictionary<string, object>
                {
                    ["frame"] = row.Frame, ["ms"] = RevFrameBudget.Milliseconds(row.Elapsed)
                }).ToArray(),
                ["selected"] = Samples.Describe(rows[selected]), ["environment"] = _environment,
                ["loopTiming"] = _loop?.Describe(selected),
                ["windowWork"] = Samples.Summarize(),
#if UNITY_EDITOR
                ["editorHeartbeat"] = RevFrameBudget.HeartbeatState(),
#endif
                ["startScene"] = _startScene, ["endScene"] = _endScene, ["endFocused"] = _endFocused,
                ["memory"] = new Dictionary<string, object>
                {
                    ["mainThreadAllocationAvailable"] = _allocatedSupported,
                    ["managedHeapBeforeBytes"] = _heapBefore,
                    ["managedHeapAfterBytes"] = _heapAfter
                },
                ["nativeTimings"] = _native is null ? new Dictionary<string, object>
                {
                    ["status"] = _nativeRequested ? "unsupported" : "disabled", ["matchedToUnityFrame"] = false
                } : _native.Describe()
            };
        }
    }
}
#endif
