// RevFrameBudgetSamples.cs —— 写入预分配数组，封窗后才汇总。
// 单线程嵌套区段只计自己的时间，避免把逻辑内的准备工作或等待重复计费。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Revolution
{
    /// <summary>一份短窗的托管缓冲。热路径只访问当前帧和当前活动区段。</summary>
    internal sealed class RevFrameBudgetSamples
    {
        /// <summary>每帧最多记录的同步区段数，包括同一标记的重复出现。</summary>
        private const int ScopesPerFrame = 96;

        /// <summary>一个完整的帧区间。Start/End 是连续两次早期 Update 的时钟值。</summary>
        internal struct Row
        {
            /// <summary>开启区间时读到的 Unity 帧号。</summary>
            internal int Frame;

            /// <summary>该区间的墙钟 ticks。</summary>
            internal long Elapsed;

            /// <summary>主线程托管分配字节数。-1 表示未采或平台无计数。</summary>
            internal long Allocated;

            /// <summary>当前帧完整区段的起始下标和数量。</summary>
            internal int First, Count;

            /// <summary>基线、越界、跨帧租约或错误嵌套使归因不可用。</summary>
            internal bool Valid;
        }

        /// <summary>一次实际进入的区段。父区段和当前区段通过下标链接。</summary>
        private struct Segment
        {
            /// <summary>调用方提供的固定名称和类别。</summary>
            internal string Name;

            /// <summary>此区段的本职类别，用于分组。</summary>
            internal RevFramePhase Phase;

            /// <summary>当前窗口数组中的父区段下标，-1 表示根。</summary>
            internal int Parent;

            /// <summary>扣除显式嵌套后的墙钟 ticks。</summary>
            internal long Self;
        }

        /// <summary>开始窗口的线程，工作线程不会修改这里的主线程数组。</summary>
        private readonly int _thread = Environment.CurrentManagedThreadId;

        /// <summary>基线只使用帧数组。归因模式额外给每帧预留固定的区段容量。</summary>
        private readonly Segment[] _segments;

        /// <summary>最近开始但尚未封存的帧。活动区段均位于其 First 之后。</summary>
        private Row _row;

        /// <summary>当前区段链顶部；-1 表示此时没有显式区段。</summary>
        private int _top = -1;

        /// <summary>区段数组下一个写入下标，窗口内只向前推进。</summary>
        private int _next;

        /// <summary>当前帧的起始时钟和最近一次进入或离开区段的时钟。</summary>
        private long _start, _boundary;

        /// <summary>当前帧起点的累计托管分配字节数，-1 表示不可用。</summary>
        private long _allocatedStart;

        /// <summary>为真时才接收本轮区段。预热、基线和结束后保持关闭。</summary>
        private bool _accept;

        /// <summary>每个元素属于一个封存的帧。有效范围为 0 到 Completed。</summary>
        internal Row[] Rows { get; }

        /// <summary>已封存的真实帧数，增长到请求上限后停止。</summary>
        internal int Completed { get; private set; }

        /// <summary>窗口开始前一次性分配数组，基线没有区段缓冲。</summary>
        internal RevFrameBudgetSamples(int frames, bool baseline)
        {
            Rows = new Row[frames];
            _segments = baseline ? null : new Segment[frames * ScopesPerFrame];
        }

        /// <summary>从当前 Update 边界开始测下一帧，清理上个区间留下的链顶。</summary>
        internal void Open(int frame, long now, long allocated)
        {
            _row = new Row { Frame = frame, First = _next, Valid = _segments != null };
            _top = -1;
            _start = now;
            _allocatedStart = allocated;
            _accept = _row.Valid;
        }

        /// <summary>记录区段进入；平常未开启、或非主线程调用时不取时钟。</summary>
        internal RevFrameBudget.Scope Enter(RevFramePhase phase, string name)
        {
            if (!_accept || Environment.CurrentManagedThreadId != _thread)
            {
                return default;
            }
            if (_next - _row.First == ScopesPerFrame || (uint)phase > (uint)RevFramePhase.Wait || string.IsNullOrEmpty(name))
            {
                Invalidate();
                return default;
            }

            long now = Stopwatch.GetTimestamp();
            Accrue(now);
            int index = _next++;
            _segments[index] = new Segment { Name = name, Phase = phase, Parent = _top };
            _top = index;
            return new RevFrameBudget.Scope(this, index);
        }

        /// <summary>结束当前同步区段。跨帧旧租约不触碰新帧，当前帧乱序释放标记为不可归因。</summary>
        internal void Leave(int index)
        {
            if (!_accept || Environment.CurrentManagedThreadId != _thread || index < _row.First)
            {
                return;
            }
            if (_top != index)
            {
                Invalidate();
                return;
            }
            Accrue(Stopwatch.GetTimestamp());
            _top = _segments[index].Parent;
        }

        /// <summary>只把相邻边界之间的时间记给当前最深的区段。</summary>
        private void Accrue(long now)
        {
            if (_top >= 0)
            {
                _segments[_top].Self += now - _boundary;
            }
            _boundary = now;
        }

        /// <summary>区段证据不完整时保留真实帧耗时，关闭该帧剩余区段的采样。</summary>
        private void Invalidate()
        {
            _row.Valid = false;
            _accept = false;
        }

        /// <summary>封存当前帧。如果 Unity 帧号不相邻，只保留跨度和无效标记。</summary>
        internal void Close(int nextFrame, long now, long allocated)
        {
            _row.Valid &= _top == -1 && nextFrame == _row.Frame + 1;
            _row.Elapsed = now - _start;
            _row.Allocated = _allocatedStart >= 0 && allocated >= _allocatedStart ? allocated - _allocatedStart : -1;
            _row.Count = _next - _row.First;
            Rows[Completed++] = _row;
            Stop();
        }

        /// <summary>预热、取消和终态不再接受区段。正在释放的旧租约会自动失效。</summary>
        internal void Stop() => _accept = false;

        /// <summary>只在窗口封存后还原指定帧的职责比例和最贵的独占区段。</summary>
        internal object Describe(in Row row)
        {
            var totals = new long[3];
            var markers = new Dictionary<(RevFramePhase phase, string name), (long ticks, int calls)>();
            if (row.Valid)
            {
                for (int i = row.First; i < row.First + row.Count; ++i)
                {
                    Segment segment = _segments[i];
                    totals[(int)segment.Phase] += segment.Self;
                    var key = (segment.Phase, segment.Name);
                    markers.TryGetValue(key, out var total);
                    markers[key] = (total.ticks + segment.Self, total.calls + 1);
                }
            }
            long logic = totals[(int)RevFramePhase.Logic];
            long render = totals[(int)RevFramePhase.RenderPreparation];
            long wait = totals[(int)RevFramePhase.Wait];
            long known = logic + render + wait;
            bool valid = row.Valid && row.Elapsed > 0 && known <= row.Elapsed;
            var result = new Dictionary<string, object>
            {
                ["frame"] = row.Frame, ["wallMs"] = RevFrameBudget.Milliseconds(row.Elapsed),
                ["allocatedBytes"] = row.Allocated, ["attributionValid"] = valid
            };
            if (!valid)
            {
                return result;
            }
            long unknown = row.Elapsed - known;
            long work = logic + render;
            result["phases"] = new Dictionary<string, object>
            {
                ["logic"] = Share(logic, row.Elapsed), ["renderPreparation"] = Share(render, row.Elapsed),
                ["wait"] = Share(wait, row.Elapsed), ["unmeasured"] = Share(unknown, row.Elapsed)
            };
            result["coveragePercent"] = Percent(known, row.Elapsed);
            result["logicPercentOfMeasuredWork"] = Percent(logic, work);
            result["renderPercentOfMeasuredWork"] = Percent(render, work);
            result["hotspots"] = markers.OrderByDescending(item => item.Value.ticks).Take(12).Select(item => new Dictionary<string, object>
            {
                ["name"] = item.Key.name, ["phase"] = item.Key.phase.ToString(), ["calls"] = item.Value.calls,
                ["selfMs"] = RevFrameBudget.Milliseconds(item.Value.ticks)
            }).ToArray();
            return result;
        }

        /// <summary>封窗后才合并固定名称，每行的最大值按整帧独占时间计算。缺失或嵌套失配的帧单列。</summary>
        internal object Summarize()
        {
            if (_segments == null)
            {
                return null;
            }
            int valid = 0;
            var sums = new Dictionary<string, (long total, long peak, int frame, int calls)>();
            var current = new Dictionary<string, long>();
            foreach (Row row in Rows)
            {
                if (!row.Valid)
                {
                    continue;
                }
                valid++;
                current.Clear();
                for (int i = row.First; i < row.First + row.Count; i++)
                {
                    Segment segment = _segments[i];
                    current.TryGetValue(segment.Name, out long ticks);
                    ticks += segment.Self;
                    current[segment.Name] = ticks;
                    sums.TryGetValue(segment.Name, out var sum);
                    sums[segment.Name] = (sum.total + segment.Self, Math.Max(ticks, sum.peak),
                        ticks > sum.peak ? row.Frame : sum.frame, sum.calls + 1);
                }
            }
            return new Dictionary<string, object>
            {
                ["validFrames"] = valid, ["invalidFrames"] = Rows.Length - valid,
                ["markers"] = sums.OrderByDescending(pair => pair.Value.total).Select(pair => new Dictionary<string, object>
                {
                    ["name"] = pair.Key, ["calls"] = pair.Value.calls, ["totalMs"] = RevFrameBudget.Milliseconds(pair.Value.total),
                    ["peakMs"] = RevFrameBudget.Milliseconds(pair.Value.peak), ["peakFrame"] = pair.Value.frame
                }).ToArray()
            };
        }

        /// <summary>给每个类别返回相同分母的耗时和占比。</summary>
        private static object Share(long ticks, long frame) => new Dictionary<string, object>
        {
            ["ms"] = RevFrameBudget.Milliseconds(ticks), ["percentOfFrame"] = Percent(ticks, frame)
        };

        /// <summary>没有可用分母时返回 -1，避免把缺少覆盖解释成 0%。</summary>
        private static double Percent(long ticks, long total) => total > 0 ? 100d * ticks / total : -1;
    }
}
#endif
