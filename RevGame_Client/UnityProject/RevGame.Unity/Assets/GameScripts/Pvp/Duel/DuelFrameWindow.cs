#nullable enable annotations
using System;
using System.Collections.Generic;

namespace RevGame.Pvp.Duel
{
    /// <summary>每局由服务线程独占。暂存缺口后的整帧，已执行到哪里始终以原生副本为准。</summary>
    internal sealed class DuelFrameWindow
    {
        // 两批的距离允许后一批先到。窗口之外不分配空间，仍按连续接收边界请求历史。
        private const int Capacity = DuelAuthority.MaxBatch * 2;

        // 帧号和命令一起保存。零命令是有效空操作，空槽只用帧号零表示。
        private struct Slot
        {
            // 从一开始的绝对帧号，取模相同不代表同一帧。
            internal int Frame;
            // 已验证的黑白双席输入，入窗后不再从网络数组读取。
            internal int Packed;
            // 只在回包末帧保留本席回执。传输层已将回包从消息池复制到独立对象。
            internal DuelReply? Receipt;
        }

        // 在运行期间复用固定槽位，成功执行或离场后释放持有的回执。
        private readonly Slot[] _slots = new Slot[Capacity];
        // 位零对应连续上界之后第一帧。只确认绝对帧号匹配的槽，不跨过空洞。
        internal int SelectiveMask
        {
            get
            {
                int mask = 0;
                int end = Math.Min(32, HighestSeen - ContiguousThrough);
                for (int offset = 1; offset <= end; offset++)
                {
                    int frame = ContiguousThrough + offset;
                    if (_slots[frame % Capacity].Frame == frame)
                    {
                        mask |= 1 << (offset - 1);
                    }
                }
                return mask;
            }
        }

        // 已接纳的最高帧号，可能高于连续上界，用来发现乱序缺口。
        internal int HighestSeen { get; private set; }
        // 首个缺口之前的最后一帧。执行预算耗尽时，这个位置仍可继续前移。
        internal int ContiguousThrough { get; private set; }
        // 只有看到了缺口之后的材料才能定位缺帧。积压中的整帧不算丢失。
        internal int MissingFrame => HighestSeen > ContiguousThrough ? ContiguousThrough + 1 : 0;
        // 满批没有附末帧回执，说明权威还有历史可取。
        internal bool MoreHistory { get; private set; }
        // 超出容量而需按原游标重取的包数，换局清零。
        internal int OutsideWindow { get; private set; }

        /// <summary>请求跳过已持有的连续历史，同时为一整批回复留位置。窗口紧张时允许部分重叠。</summary>
        internal int RequestAfter(int executed)
        {
            return ContiguousThrough - executed > Capacity - DuelAuthority.MaxBatch
                ? executed + (Capacity - DuelAuthority.MaxBatch)
                : ContiguousThrough;
        }

        /// <summary>按连续缺段轮转，只请求已见范围中的空槽，单段不超过一份权威回复。</summary>
        internal bool SelectRange(DuelRequest request, int previousStart)
        {
            int first = MissingFrame;
            if (first == 0)
            {
                return false;
            }
            int start = first;
            int length = 0;
            for (int frame = first; frame < HighestSeen;)
            {
                if (_slots[frame % Capacity].Frame == frame)
                {
                    frame++;
                    continue;
                }
                int begin = frame;
                while (frame < HighestSeen && frame - begin < DuelAuthority.MaxBatch && _slots[frame % Capacity].Frame != frame)
                {
                    frame++;
                }
                if (begin == first || begin > previousStart)
                {
                    start = begin;
                    length = frame - begin;
                }
                if (begin > previousStart)
                {
                    break;
                }
            }
            request.afterFrame = start - 1;
            if (request.operation == DuelAuthority.Input)
            {
                request.operation = DuelAuthority.RangeInputBase + length;
            }
            else
            {
                request.operation = DuelAuthority.ReadRange;
                request.input = length;
            }
            return true;
        }

        /// <summary>先检查整包再占槽。冲突或非法输入终止同步，超窗留待重取，重叠部分只核对不重播。</summary>
        internal bool Offer(DuelReply reply, int executed, IReadOnlyList<DuelReplayFrame> history)
        {
            int[] frames = reply.frames;
            if (frames == null || frames.Length > DuelAuthority.MaxBatch || reply.afterFrame < 0 ||
                reply.afterFrame >= int.MaxValue - frames.Length)
            {
                throw new InvalidOperationException("决斗补帧范围无效。");
            }
            int end = reply.afterFrame + frames.Length;
            if (reply.inputAckFrame != 0 && reply.inputAckFrame != end)
            {
                throw new InvalidOperationException("决斗输入回执与包尾帧不一致。");
            }
            if (end - executed > Capacity)
            {
                OutsideWindow++;
                return false;
            }

            // 整包通过前不写窗口，避免尾部损坏时先把开头送入原生世界。
            for (int i = 0; i < frames.Length; i++)
            {
                int frame = reply.afterFrame + i + 1;
                int packed = frames[i];
                if (!DuelCorePipe.ValidInput(packed & DuelCorePipe.InputMask) ||
                    !DuelCorePipe.ValidInput(packed >> DuelCorePipe.InputBits))
                {
                    throw new InvalidOperationException("决斗联机输入非法，帧号 " + frame);
                }
                if (frame <= executed)
                {
                    // 快照恢复后实时录像只保存后缀，按实际起始帧换算，不用历史帧号直接作下标。
                    int index = history.Count == 0 ? -1 : frame - history[0].Frame;
                    if (index >= 0 && index < history.Count && history[index].Packed != packed)
                    {
                        throw new InvalidOperationException("决斗已执行帧冲突，帧号 " + frame);
                    }
                    continue;
                }
                ref Slot slot = ref _slots[frame % Capacity];
                if (slot.Frame != 0 && (slot.Frame != frame || slot.Packed != packed))
                {
                    throw new InvalidOperationException("决斗待执行帧冲突，帧号 " + frame);
                }
            }

            // 回执可能先于缺帧到达。没有回执的历史重发不能覆盖早先收到的有效锚点。
            for (int i = Math.Max(0, executed - reply.afterFrame); i < frames.Length; i++)
            {
                int frame = reply.afterFrame + i + 1;
                ref Slot slot = ref _slots[frame % Capacity];
                slot.Frame = frame;
                slot.Packed = frames[i];
                if (frame == end && (reply.inputAckFrame == end || slot.Receipt == null))
                {
                    slot.Receipt = reply;
                }
            }
            // 连续游标只跨过带正确绝对帧号的槽。乱序包可以提升最高已见帧，但不能越过中间的洞。
            if (frames.Length > 0 && end > HighestSeen)
            {
                HighestSeen = end;
                MoreHistory = frames.Length == DuelAuthority.MaxBatch && reply.inputAckFrame == 0;
            }
            if (end == HighestSeen && end > 0 && reply.inputAckFrame == end)
            {
                MoreHistory = false;
                // 预取期间空数组也可能附上同号回执，保留到真正执行这一帧时再校正预测。
                ref Slot last = ref _slots[end % Capacity];
                if (last.Frame == end)
                {
                    last.Receipt = reply;
                }
            }
            while (ContiguousThrough < HighestSeen && _slots[(ContiguousThrough + 1) % Capacity].Frame == ContiguousThrough + 1)
            {
                ContiguousThrough++;
            }
            return true;
        }

        /// <summary>仅探测已执行帧的紧邻后继。即使后面有整批数据，也不跳过缺口。</summary>
        internal bool TryPeek(int executed, out int packed)
        {
            int next = executed + 1;
            ref Slot slot = ref _slots[next % Capacity];
            packed = slot.Packed;
            return slot.Frame == next;
        }

        /// <summary>原生执行和历史记录都成功后释放该槽，只有对应帧能取走它的回执。</summary>
        internal DuelReply? Commit(int frame)
        {
            ref Slot slot = ref _slots[frame % Capacity];
            if (slot.Frame != frame)
            {
                throw new InvalidOperationException("决斗提交帧与接收窗口不一致。");
            }
            DuelReply? receipt = slot.Receipt;
            slot = default;
            return receipt;
        }

        /// <summary>重连以已执行帧为收包起点，清掉旧连接的输入和回执。离场默认回到零。</summary>
        internal void Reset(int executed = 0)
        {
            Array.Clear(_slots, 0, _slots.Length);
            HighestSeen = executed;
            ContiguousThrough = executed;
            MoreHistory = false;
            OutsideWindow = 0;
        }
    }
}
