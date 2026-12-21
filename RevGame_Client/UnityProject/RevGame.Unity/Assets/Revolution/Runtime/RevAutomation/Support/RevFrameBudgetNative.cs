// RevFrameBudgetNative.cs —— 可选的引擎原生帧时间，不启动 Profiler 或 Recorder。
// 原生结果延迟返回并使用自己的帧戳，只有原生样本内部的 CPU/GPU 数值可以相互对照。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Revolution
{
#if UNITY_EDITOR
    /// <summary>编辑器为隔离场景提供同一套 GPU 时间戳。调用者持有离屏目标和绘制命令，完成后必须释放查询。</summary>
    public abstract class RevGpuBatchTimer : IDisposable
    {
        /// <summary>由编辑器模块在加载时安装工厂，未安装表示平台不支持。</summary>
        public static Func<RevGpuBatchTimer> Create;
        /// <summary>只在隔离编辑器创建字体覆盖烘焙着色器。实例和材质由测量窗口销毁。</summary>
        public static Func<Shader> CreateGlyphMask;

        /// <summary>从项目 Shader 源生成临时对照变体。仅供编辑器离屏测量，调用方负责销毁返回对象。</summary>
        public static Func<string, Func<string, string>, Shader> CompileTrial;

        /// <summary>围住指定的离屏绘制并提交命令，下一批必须等前一批完成。</summary>
        public abstract void Submit(RenderTexture target, UnityEngine.Rendering.CommandBuffer commands, Action draw);
        /// <summary>计算主相机不透明绘制前到所有相机事件结束的 GPU 区间。锚点只提供图形设备，不接管相机输出。</summary>
        public abstract void ObserveCamera(Camera camera, RenderTexture anchor);
        /// <summary>非阻塞轮询，返回真时毫秒数有效，失败抛出原因。</summary>
        public abstract bool Read(out double milliseconds);
        /// <summary>正常、异常和取消时释放当前原生查询。</summary>
        public abstract void Dispose();
    }
#endif

    /// <summary>在短窗内申请并去重 Unity FrameTimingManager 数据，独立于业务帧归因。</summary>
    internal sealed class RevFrameBudgetNative
    {
        /// <summary>向引擎读取最新样本的可重复使用缓冲。</summary>
        private readonly FrameTiming[] _latest = new FrameTiming[1];

        /// <summary>本次窗口最多保留与请求帧数相同的原生样本。</summary>
        private readonly FrameTiming[] _samples;

        /// <summary>前几次回执可能属于窗口之前，等待原生 API 的固定延迟后再接收。</summary>
        private readonly int _delay;

        /// <summary>已存入的样本数量和已推进的边界次数。</summary>
        private int _count, _pumps;

        /// <summary>最近一次收到的非零原生时间戳，拒绝重复回执。</summary>
        private ulong _stamp;

        /// <summary>封窗时固定的毫秒上限。随后重复读回不会让异常原生值变成有效值。</summary>
        private double _limitMs;

        /// <summary>新版可预检开关。2021 LTS 没有查询入口，采不到时按缺测返回。</summary>
        internal static bool IsAvailable()
        {
#if UNITY_2022_1_OR_NEWER
            return FrameTimingManager.IsFeatureEnabled();
#else
            return true;
#endif
        }

        /// <summary>分配固定空间，并在第一次请求前读出引擎当前的旧样本戳。</summary>
        internal RevFrameBudgetNative(int frames, int delay)
        {
            _samples = new FrameTiming[frames];
            _delay = delay;
            if (FrameTimingManager.GetLatestTimings(1, _latest) == 1)
            {
                _stamp = Timestamp(_latest[0]);
            }
        }

        /// <summary>每帧最多读一次。CPU 窗口结束后只收取延迟数据，不再发出新请求。</summary>
        internal void Advance(bool request)
        {
            if (_pumps++ >= _delay && _count < _samples.Length && FrameTimingManager.GetLatestTimings(1, _latest) == 1)
            {
                ulong stamp = Timestamp(_latest[0]);
                if (stamp > _stamp)
                {
                    _stamp = stamp;
                    _samples[_count++] = _latest[0];
                }
            }
            if (request)
            {
                FrameTimingManager.CaptureFrameTimings();
            }
        }

        /// <summary>返回引擎原生帧戳。Unity 2021 使用提交 Present 的时间去重。</summary>
        private static ulong Timestamp(in FrameTiming timing)
        {
#if UNITY_2022_1_OR_NEWER
            return timing.frameStartTimestamp;
#else
            return timing.cpuTimePresentCalled;
#endif
        }

        /// <summary>保存本轮固定的读数上限，在热路径之外执行。</summary>
        internal void Seal() => _limitMs = Time.realtimeSinceStartupAsDouble * 1000;

        /// <summary>原生样本只在终态统计。异常、不支持和无有效数据的指标使用 -1。</summary>
        internal object Describe()
        {
            var samples = _samples.Take(_count).ToArray();
            var rows = samples.Select(sample => new
            {
                stamp = Timestamp(sample).ToString(CultureInfo.InvariantCulture),
                cpuFrameMs = Positive(sample.cpuFrameTime, _limitMs),
#if UNITY_2022_1_OR_NEWER
                cpuMainMs = Positive(sample.cpuMainThreadFrameTime, _limitMs),
                cpuRenderMs = Positive(sample.cpuRenderThreadFrameTime, _limitMs),
                cpuPresentWaitMs = Positive(sample.cpuFrameTime, _limitMs) > 0 && sample.cpuMainThreadPresentWaitTime == 0
                    ? 0 : Positive(sample.cpuMainThreadPresentWaitTime, _limitMs),
#else
                // 2021 LTS 只有原生整帧 CPU/GPU 度量，保留线程和等待缺测。
                cpuMainMs = -1d, cpuRenderMs = -1d, cpuPresentWaitMs = -1d,
#endif
                gpuMs = Positive(sample.gpuFrameTime, _limitMs)
            }).ToArray();
            return new Dictionary<string, object>
            {
                ["status"] = _count > 0 ? "captured" : "no-samples", ["matchedToUnityFrame"] = false, ["sampleCount"] = _count,
                ["gpuSamples"] = rows.Count(row => row.gpuMs > 0),
                ["cpuMainP95Ms"] = P95(rows.Select(row => row.cpuMainMs)),
                ["cpuRenderP95Ms"] = P95(rows.Select(row => row.cpuRenderMs)),
                ["gpuP95Ms"] = P95(rows.Select(row => row.gpuMs)),
                ["frames"] = rows.Select(row => new Dictionary<string, object>
                {
                    ["stamp"] = row.stamp, ["cpuFrameMs"] = row.cpuFrameMs, ["cpuMainMs"] = row.cpuMainMs,
                    ["cpuRenderMs"] = row.cpuRenderMs, ["cpuPresentWaitMs"] = row.cpuPresentWaitMs, ["gpuMs"] = row.gpuMs
                }).ToArray()
            };
        }

        /// <summary>驱动的缺测零值、异常以及大于进程运行时长的读数不进入统计。</summary>
        private static double Positive(double ms, double limitMs) => ms > 0 && ms <= limitMs ? ms : -1;

        /// <summary>使用有效样本的最近秩 P95，保留缺测哨兵。</summary>
        private static double P95(IEnumerable<double> values)
        {
            double[] sorted = values.Where(ms => ms >= 0).OrderBy(ms => ms).ToArray();
            return sorted.Length > 0 ? sorted[(int)Math.Ceiling(.95 * sorted.Length) - 1] : -1;
        }
    }
}
#endif
