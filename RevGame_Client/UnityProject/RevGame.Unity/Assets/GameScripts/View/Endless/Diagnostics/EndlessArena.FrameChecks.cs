#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace RevGame.Endless
{
    /// <summary>编辑器压力局保存较慢的交战间隔，供 GM 与系统调度时间线对照。</summary>
    public sealed partial class EndlessArena
    {
        /// <summary>只保留本局最慢的八个间隔，回池再借时清空。</summary>
        private readonly FrameChecks _frameChecks = new FrameChecks();

        /// <summary>只读性能窗口已经请求的原生帧计时，正常游玩不额外启动采集。</summary>
        private sealed class FrameChecks
        {
#if UNITY_EDITOR_WIN
            /// <summary>Windows 调度记录使用硬件计数器，Mono 秒表的零点可能不同。</summary>
            [System.Runtime.InteropServices.DllImport("kernel32.dll")]
            private static extern bool QueryPerformanceCounter(out long counter);
            /// <summary>查询调度时钟频率，不能假定所有机器均为十兆赫。</summary>
            [System.Runtime.InteropServices.DllImport("kernel32.dll")]
            private static extern bool QueryPerformanceFrequency(out long frequency);
#endif
            /// <summary>系统调度时钟频率，无法配对时保留零。</summary>
            private long _qpcFrequency;

            /// <summary>相邻两次竞技场更新之间的实测值，与延迟返回的原生帧分开保存。</summary>
            private struct Gap
            {
                /// <summary>起止时间及竞技场提交完成时间，单位为系统秒表刻度。</summary>
                internal long Start, End, Submitted;
                /// <summary>更新间隔在 Windows 调度时钟中的右端点。</summary>
                internal long QpcEnd;
                /// <summary>起始帧号与该间隔内的托管回收次数。</summary>
                internal int Frame, Collections;
                /// <summary>反馈提交量及同步处理刻度。</summary>
                internal int Count;
                /// <summary>借取与播放反馈的累计刻度。</summary>
                internal long Spawn;
                /// <summary>与更新间隔重叠最多的原生帧，时间戳无效时保持默认值。</summary>
                internal FrameTiming Native;
                /// <summary>实际重叠的秒表刻度。不能把整个原生帧当成同一段 Update。</summary>
                internal double Overlap;
            }

            /// <summary>固定容量降序排列，只在遇到更慢的帧时移动。</summary>
            private readonly Gap[] _slow = new Gap[8];
            /// <summary>引擎异步回传的最近几帧，跨次复用。</summary>
            private readonly FrameTiming[] _native = new FrameTiming[8];
            /// <summary>进入性能对照时读取原生时钟频率。</summary>
            private ulong _frequency;
            /// <summary>在慢帧之后短暂轮询，避免整局逐帧重复读原生数据。</summary>
            private int _pollUntil;

            /// <summary>清除旧局时间线，不保留任何场景对象。</summary>
            internal void Reset()
            {
                Array.Clear(_slow, 0, _slow.Length);
                _frequency = FrameTimingManager.GetCpuTimerFrequency();
                _pollUntil = -1;
#if UNITY_EDITOR_WIN
                QueryPerformanceFrequency(out _qpcFrequency);
#endif
            }

            /// <summary>候选间隔至少十毫秒。按同源时钟的交集配对，无法核实时保持缺测。</summary>
            internal void Record(long start, long submitted, long end, int gc, int count, long spawn)
            {
                long duration = end - start;
                int frame = Time.frameCount;
                int index = _slow.Length - 1;
                if (duration >= Stopwatch.Frequency / 100 && duration > _slow[index].End - _slow[index].Start)
                {
                    while (index > 0 && duration > _slow[index - 1].End - _slow[index - 1].Start)
                    {
                        _slow[index] = _slow[index - 1];
                        index--;
                    }
                    _slow[index] = new Gap { Start = start, Submitted = submitted, End = end,
                        Frame = frame - 1, Collections = gc, Count = count, Spawn = spawn };
#if UNITY_EDITOR_WIN
                    // 只在保留新样本时校时，扣除插入排序及进入诊断代码花费的时间。
                    if (_qpcFrequency > 0 && QueryPerformanceCounter(out long counter))
                    {
                        _slow[index].QpcEnd = counter - (long)((Stopwatch.GetTimestamp() - end)
                            * ((double)_qpcFrequency / Stopwatch.Frequency));
                    }
#endif
                    _pollUntil = frame + 12;
                }
                if (_frequency == 0 || frame > _pollUntil)
                {
                    return;
                }
                int samples = (int)FrameTimingManager.GetLatestTimings((uint)_native.Length, _native);
                for (int i = 0; i < samples; i++)
                {
                    FrameTiming timing = _native[i];
                    if (timing.frameStartTimestamp == 0 || !(timing.cpuFrameTime > 0))
                    {
                        continue;
                    }
                    double begin = timing.frameStartTimestamp * ((double)Stopwatch.Frequency / _frequency);
                    double ticks = timing.cpuFrameTime * Stopwatch.Frequency / 1000d;
                    for (int j = 0; j < _slow.Length; j++)
                    {
                        ref Gap gap = ref _slow[j];
                        if (gap.Start == 0 || frame - gap.Frame > 14)
                        {
                            continue;
                        }
                        double aligned = begin;
                        if (gap.QpcEnd > 0)
                        {
                            // DX11 的原生起点可能直接采用 QPC。只有实际落在附近时才按此单位配对。
                            double delta = ((double)timing.frameStartTimestamp - gap.QpcEnd) / _qpcFrequency;
                            if (Math.Abs(delta) < 5)
                            {
                                aligned = gap.End + delta * Stopwatch.Frequency;
                            }
                        }
                        double overlap = Math.Min(gap.End, aligned + ticks) - Math.Max(gap.Start, aligned);
                        if (overlap > gap.Overlap)
                        {
                            gap.Overlap = overlap;
                            gap.Native = timing;
                        }
                    }
                }
            }

            /// <summary>仅在 GM 查询时生成结果。原始时间戳用字符串返回，便于和 Windows QPC 对照。</summary>
            internal object Snapshot()
            {
                double ms = 1000d / Stopwatch.Frequency;
                var result = new List<object>();
                foreach (Gap gap in _slow)
                {
                    if (gap.Start == 0)
                    {
                        break;
                    }
                    FrameTiming n = gap.Native;
                    result.Add(new Dictionary<string, object>
                    {
                        ["frame"] = gap.Frame, ["start"] = gap.Start.ToString(), ["end"] = gap.End.ToString(),
                        ["qpcEnd"] = gap.QpcEnd.ToString(), ["qpcFrequency"] = _qpcFrequency,
                        ["frequency"] = Stopwatch.Frequency, ["gapMs"] = (gap.End - gap.Start) * ms,
                        ["arenaMs"] = (gap.Submitted - gap.Start) * ms, ["gc"] = gap.Collections,
                        ["requests"] = gap.Count, ["spawnMs"] = gap.Spawn * ms,
                        ["nativeStart"] = n.frameStartTimestamp.ToString(), ["nativeFrequency"] = _frequency,
                        ["overlapMs"] = gap.Overlap * ms, ["cpuMs"] = gap.Overlap > 0 ? n.cpuFrameTime : -1,
                        ["mainMs"] = n.cpuMainThreadFrameTime > 0 ? n.cpuMainThreadFrameTime : -1,
                        ["renderMs"] = n.cpuRenderThreadFrameTime > 0 ? n.cpuRenderThreadFrameTime : -1,
                        ["presentMs"] = n.cpuMainThreadFrameTime > 0 ? n.cpuMainThreadPresentWaitTime : -1,
                        ["gpuMs"] = n.gpuFrameTime > 0 ? n.gpuFrameTime : -1
                    });
                }
                return result;
            }
        }
    }
}
#endif
