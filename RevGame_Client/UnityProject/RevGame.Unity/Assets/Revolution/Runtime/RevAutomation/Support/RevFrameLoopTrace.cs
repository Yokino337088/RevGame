#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine.LowLevel;

namespace Revolution
{
    /// <summary>一次短窗的主循环首尾采样。只看两个 Update 之间的时间，不能把循环外间隔推定为 GPU 时间。</summary>
    internal sealed class RevFrameLoopTrace : IDisposable
    {
        /// <summary>与预算采样行同下标，两者使用同一对单调时钟读数。</summary>
        private struct Interval
        {
            /// <summary>本次 Update 所在的帧号。</summary>
            internal int Frame;
            /// <summary>本次 Update 至循环尾的时钟刻度。</summary>
            internal long Tail;
            /// <summary>根循环之间的时钟刻度，负一表示未能配对。</summary>
            internal long Gap;
            /// <summary>下次根循环头到下次 Update 的刻度。</summary>
            internal long Head;
            /// <summary>共享调度器本帧实际推进的块数。</summary>
            internal int Steps;
            /// <summary>分片累计耗时，已包含在循环内，禁止重复相加。</summary>
            internal double SliceMs;
        }

        /// <summary>固定容量的区间记录，封窗以后再统计。</summary>
        private readonly Interval[] _intervals;
        /// <summary>当前 Update 的起始时钟。</summary>
        private long _start;
        /// <summary>从当前 Update 向后遇到的第一个根循环末尾。</summary>
        private long _end;
        /// <summary>下一轮游戏循环的入口。</summary>
        private long _begin;
        /// <summary>探针的期望顺序。零等尾，一等头，二已配对，其余为异常。</summary>
        private int _sequence;
        /// <summary>清理后即使本轮仍持有旧回调也不再写入。</summary>
        private bool _closed;

        /// <summary>只包住当前循环的首尾，保留原有系统及其他诊断程序的顺序。</summary>
        internal RevFrameLoopTrace(int count)
        {
            _intervals = new Interval[count];
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            var original = loop.subSystemList;
            if (original == null || original.Length == 0)
            {
                return;
            }
            var next = new PlayerLoopSystem[original.Length + 2];
            next[0] = new PlayerLoopSystem { type = typeof(RevFrameLoopTrace), updateDelegate = Begin };
            Array.Copy(original, 0, next, 1, original.Length);
            next[next.Length - 1] = new PlayerLoopSystem { type = typeof(RevFrameLoopTrace), updateDelegate = End };
            loop.subSystemList = next;
            PlayerLoop.SetPlayerLoop(loop);
        }

        /// <summary>每个 Update 边界重新等待一对探针，不沿用上一帧。</summary>
        internal void Open(long now)
        {
            _start = now;
            _sequence = 0;
        }

        /// <summary>根循环结束事件。乱序和重复事件不参与本次配对。</summary>
        private void End()
        {
            if (!_closed)
            {
                _end = Stopwatch.GetTimestamp();
                _sequence = _sequence == 0 ? 1 : -1;
            }
        }

        /// <summary>记录紧随循环尾的下一个入口。</summary>
        private void Begin()
        {
            if (!_closed)
            {
                _begin = Stopwatch.GetTimestamp();
                _sequence = _sequence == 1 ? 2 : -1;
            }
        }

        /// <summary>用相邻 Update 的同一边界封存区间，缺失时仍保留帧号和调度统计。</summary>
        internal void Record(int index, int frame, long now)
        {
            ref Interval row = ref _intervals[index];
            row.Frame = frame;
            row.Gap = -1;
            RevFrameScheduler.Shared.ReadFrame(frame, out row.Steps, out row.SliceMs);
            if (_sequence == 2 && _start <= _end && _end <= _begin && _begin <= now)
            {
                row.Tail = _end - _start;
                row.Gap = _begin - _end;
                row.Head = now - _begin;
            }
        }

        /// <summary>只在读回时生成摘要。循环外最大段与所选帧分别列出，未开窗的调度器返回负一。</summary>
        internal object Describe(int index)
        {
            int valid = 0;
            int peakFrame = -1;
            long peak = -1;
            int steps = 0;
            double spent = 0;
            int observed = 0;
            foreach (Interval item in _intervals)
            {
                if (item.Steps >= 0)
                {
                    observed++;
                    steps += item.Steps;
                    spent += item.SliceMs;
                }
                if (item.Gap >= 0)
                {
                    valid++;
                    if (item.Gap > peak)
                    {
                        peak = item.Gap;
                        peakFrame = item.Frame;
                    }
                }
            }
            var row = _intervals[index];
            return new Dictionary<string, object>
            {
                ["matched"] = valid, ["peakBetweenMs"] = peak < 0 ? -1 : RevFrameBudget.Milliseconds(peak),
                ["peakFrame"] = peakFrame, ["schedulerFrames"] = observed, ["steps"] = steps, ["scheduledMs"] = spent,
                ["selectedFrame"] = row.Frame, ["selectedSteps"] = row.Steps, ["selectedScheduledMs"] = row.SliceMs,
                ["tailMs"] = row.Gap < 0 ? -1 : RevFrameBudget.Milliseconds(row.Tail),
                ["betweenMs"] = row.Gap < 0 ? -1 : RevFrameBudget.Milliseconds(row.Gap),
                ["headMs"] = row.Gap < 0 ? -1 : RevFrameBudget.Milliseconds(row.Head)
            };
        }

        /// <summary>仅移除本实例安装的两个节点。取消、采集完成和意外销毁均可调用。</summary>
        public void Dispose()
        {
            if (_closed)
            {
                return;
            }
            _closed = true;
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            if (loop.subSystemList == null)
            {
                return;
            }
            var nodes = new List<PlayerLoopSystem>(loop.subSystemList);
            if (nodes.RemoveAll(node => node.type == typeof(RevFrameLoopTrace) &&
                ReferenceEquals(node.updateDelegate?.Target, this)) != 0)
            {
                loop.subSystemList = nodes.ToArray();
                PlayerLoop.SetPlayerLoop(loop);
            }
        }
    }
}
#endif
