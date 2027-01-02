using System.Diagnostics;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Globalization;
using System.Text;
using Revolution;
using UnityEngine;
#endif

namespace RevGame.UI
{
    /// <summary>短时追踪真实 UI 操作。只记录固定标签和时间戳，不重播动画、不保留界面或输入内容。</summary>
    internal static class FrontFrameTrace
    {
        /// <summary>未开窗时不读时钟。正式玩家版本从调用方消除整个调用。</summary>
        [Conditional("UNITY_EDITOR"), Conditional("DEVELOPMENT_BUILD"), Conditional("REV_AUTOMATION")]
        internal static void Mark(string label)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (_active && _count < Marks.Length)
            {
                Marks[_count++] = (label, Time.frameCount, Stopwatch.GetTimestamp());
            }
#endif
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>首帧与后续转场分开记录。超过固定窗口自动撤销监听。</summary>
        private const int Limit = 120;
        /// <summary>固定上限的业务阶段，只有读取回执时才格式化。</summary>
        private static readonly (string name, int frame, long tick)[] Marks = new (string, int, long)[48];
        /// <summary>画布回调的起止时刻，间隔包含此期间所有画布的工作。</summary>
        private static readonly (int frame, long start, long end)[] Samples = new (int, long, long)[Limit];
        /// <summary>是否正在观察。每个进程同时只接收一个窗口。</summary>
        private static bool _active;
        /// <summary>已经记录的业务阶段数。</summary>
        private static int _count;
        /// <summary>已经完成的画布回调数。</summary>
        private static int _frames;
        /// <summary>当前画布回调开始时刻。忽略同帧的额外强制刷新。</summary>
        private static long _start;
        /// <summary>开始前的托管回收次数，用于区别无回收的长帧。</summary>
        private static int _initialGc;
        /// <summary>窗口内回收次数，仅表示发生次数，不换算暂停时长。</summary>
        private static int _collections;

        /// <summary>窗口内动态字库纹理发生重建的次数，不代表单个字形的请求数量。</summary>
        private static int _fontChanges;

        /// <summary>最近一次预备从实际克隆开始的同步开销。每步独立计时，不累计跨帧等待。</summary>
        private static long _prepareBegin, _prepareTicks, _preparePeak;
        /// <summary>最大同步步骤的名称与最后完成的步骤。只使用固定的短标签。</summary>
        private static string _peakStep, _lastStep;
        /// <summary>记录准备跨过的帧序号，便于核对有没有把全部工作堆到同一帧。</summary>
        private static int _firstStepFrame, _lastStepFrame;

        /// <summary>启动、停止或查看。开始和结束本身不打开任何面板。</summary>
        internal static string Command(string mode)
        {
            if (mode == "prepared")
            {
                double ms = 1000d / Stopwatch.Frequency;
                return _lastStep == null ? "idle" :
                    $"step={_lastStep} first={_firstStepFrame} last={_lastStepFrame} sumMs={_prepareTicks * ms:F2} peak={_peakStep} peakMs={_preparePeak * ms:F2}";
            }
            if (mode == "start")
            {
                Stop();
                _fontChanges = _count = _frames = _collections = 0;
                _initialGc = GC.CollectionCount(0);
                _active = true;
                Mark("start");
                Font.textureRebuilt += FontChanged;
                Canvas.preWillRenderCanvases += Before;
                Canvas.willRenderCanvases += After;
                return "armed";
            }
            if (mode == "stop")
            {
                Stop();
            }
            else if (mode != "state")
            {
                throw new RevGMUsageException("请使用 start、state、stop 或 prepared");
            }
            return Describe();
        }

        /// <summary>只打前四个时间点，留出业务标记的容量。退出观察时解除监听。</summary>
        private static void FontChanged(Font font)
        {
            if (++_fontChanges <= 4)
            {
                Mark("fontRebuilt");
            }
        }

        /// <summary>只记录同一帧首段，和真实业务标记共用帧号及 Stopwatch 计时基准。</summary>
        private static void Before()
        {
            _start = _frames == 0 || Samples[_frames - 1].frame != Time.frameCount ? Stopwatch.GetTimestamp() : 0;
        }

        /// <summary>回调结束时收下数值，帧内不生成字符串或记录日志。</summary>
        private static void After()
        {
            if (!_active || _start == 0)
            {
                return;
            }
            Samples[_frames++] = (Time.frameCount, _start, Stopwatch.GetTimestamp());
            _start = 0;
            if (_frames == Limit)
            {
                Stop();
            }
        }

        /// <summary>手动结束、达到窗口上限以及退出游戏时幂等解绑。</summary>
        internal static void Stop()
        {
            if (!_active)
            {
                return;
            }
            _active = false;
            _start = 0;
            _collections = GC.CollectionCount(0) - _initialGc;
            Font.textureRebuilt -= FontChanged;
            Canvas.preWillRenderCanvases -= Before;
            Canvas.willRenderCanvases -= After;
        }

        /// <summary>回执按实际帧号关联业务阶段和画布耗时。帧间空档包括引擎调度，不能全部归到 UI。</summary>
        private static string Describe()
        {
            if (_count == 0)
            {
                return "idle";
            }
            double ms = 1000d / Stopwatch.Frequency;
            long origin = Marks[0].tick;
            int gc = _active ? GC.CollectionCount(0) - _initialGc : _collections;
            var result = new StringBuilder($"active={_active} frames={_frames} gc={gc} fontRebuilds={_fontChanges}");
            for (int i = 0; i < _count; ++i)
            {
                var mark = Marks[i];
                result.AppendFormat(CultureInfo.InvariantCulture, " {0}@{1}={2:F2}", mark.name, mark.frame, (mark.tick - origin) * ms);
            }
            long peak = 0;
            int frame = 0;
            long total = 0;
            for (int i = 0; i < _frames; ++i)
            {
                var sample = Samples[i];
                long elapsed = sample.end - sample.start;
                total += elapsed;
                if (elapsed > peak)
                {
                    peak = elapsed;
                    frame = sample.frame;
                }
                if (elapsed * ms >= 5 || (i > 0 && (sample.end - Samples[i - 1].end) * ms >= 33) ||
                    (i < 3 || (i > 0 && Marks[_count - 1].tick > Samples[i - 1].end)))
                {
                    result.AppendFormat(CultureInfo.InvariantCulture, " canvas@{0}={1:F2}+{2:F2}", sample.frame, (sample.start - origin) * ms, elapsed * ms);
                }
            }
            result.AppendFormat(CultureInfo.InvariantCulture, " max@{0}={1:F2} total={2:F2}", frame, peak * ms, total * ms);
            return result.ToString();
        }
#endif

        /// <summary>只在开发环境给后台步骤打点。由菜单创建请求重置本轮记录。</summary>
        [Conditional("UNITY_EDITOR"), Conditional("DEVELOPMENT_BUILD"), Conditional("REV_AUTOMATION")]
        internal static void BeginPreparation(bool reset = false)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (reset)
            {
                _prepareTicks = _preparePeak = 0;
                _lastStep = _peakStep = null;
                _firstStepFrame = Time.frameCount;
            }
            _prepareBegin = Stopwatch.GetTimestamp();
#endif
        }

        /// <summary>只覆盖同步操作，不让后台步骤的等待时间伪装成主线程卡顿。</summary>
        [Conditional("UNITY_EDITOR"), Conditional("DEVELOPMENT_BUILD"), Conditional("REV_AUTOMATION")]
        internal static void EndPreparation(string step)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            long elapsed = Stopwatch.GetTimestamp() - _prepareBegin;
            _prepareTicks += elapsed;
            _lastStepFrame = Time.frameCount;
            _lastStep = step;
            if (elapsed > _preparePeak)
            {
                _preparePeak = elapsed;
                _peakStep = step;
            }
#endif
        }
    }
}
