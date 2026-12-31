#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using RevGame.Pvp.Duel;

namespace RevGame.Pvp
{
    /// <summary>可安静查询的本机诊断阶段。各阶段只报告实际观察到的证据。</summary>
    internal enum DuelCommandStage
    {
        // 左杆或键盘记录了一个新的方向。
        Sampled,
        // 物理边沿已解析，附接服务的即时接纳结果。
        Press,
        // 本机队首移交给固定帧意图。
        Locked,
        // 本机攻击超过可交付的目标帧。
        Expired,
        // 联网传输首次接纳了带按钮的序号。
        Committed,
        // 观测到对接收或已封水位的推进。
        Receipt,
        // 权威整帧含本席攻击请求。
        Sealed,
        // 权威确认本席确实进入了动作。
        Started,
        // 权威确认本席这一帧造成伤害。
        Hit,
        // 方向历史作废或输入设备需要重新取得。
        Reset,
        // 同批次之后的键盘攻击边沿未选中。
        Suppressed
    }

    /// <summary>诊断环的一项值记录，未观察到的字段为默认值，查询时按阶段输出。</summary>
    internal struct DuelCommandRecord
    {
        // 当前观察所属的阶段。
        internal DuelCommandStage Stage;
        // 原始方向变化，仅 Sampled 使用。
        internal DuelMotionSample Sample { get; set; }
        // 可归因的物理边沿，序号为零表示未知。
        internal DuelResolvedPress Press;
        // 诊断原因。
        internal DuelCommandReason Reason;
        // Press 阶段的实际接纳结果。
        internal DuelCommandSubmission Submission;
        // 被同批次优先级规则抑制的键。
        internal DuelPhysicalButton SuppressedButton { get; set; }
        // 观察帧，未封口时只是当前确认进度。
        internal int Frame;
        // 只有服务取得的序号才填入。诊断不猜测未发送按钮的序号。
        internal int InputSequence;
        // 权威已封输入的水位，可能与仍等待执行的邮箱请求同时存在。
        internal int ConfirmedSequence;
        // 观测到的待执行邮箱序号，缺少回执时不填写。
        internal int PendingActionSequence;
        // 实际封帧或首次给传输的本席六位输入字。
        internal int Input;
        // 权威进入的动作 ID，可能是普攻 5 或 6。
        internal int Action;
        // 本席当帧实际给对方的伤害。
        internal int Damage;
        // 观测时本席与对席的冻结状态，用于区分权限和真实出招。
        internal DuelSnapshot Snapshot;
    }

    /// <summary>每局定长诊断环。写入只拷贝值，查询再分配所要求的最近记录。</summary>
    internal sealed class DuelCommandTrace
    {
        // 一次查询最多导出 128 项。
        internal const int Capacity = 128;
        // 按时间留存最近输入和确认事件。
        private readonly DuelCommandRecord[] _items = new DuelCommandRecord[Capacity];
        // 下一次写入的位置。
        private int _write;
        // 当前可查询项数。
        private int _count;
        // 环绕后被挤出的旧条目数量。
        internal int Overwritten { get; private set; }

        /// <summary>保存一个已观察事件，写满时覆盖最旧的记录。</summary>
        internal void Add(DuelCommandRecord entry)
        {
            _items[_write] = entry;
            _write = (_write + 1) % Capacity;
            if (_count == Capacity)
            {
                Overwritten++;
            }
            else
            {
                _count++;
            }
        }

        /// <summary>供只读诊断复制最近记录，顺序为旧到新。</summary>
        internal DuelCommandRecord[] Read(int count)
        {
            int available = Math.Min(count, _count);
            var entries = new DuelCommandRecord[available];
            for (int i = 0; i < available; i++)
            {
                entries[i] = _items[(_write + Capacity - available + i) % Capacity];
            }
            return entries;
        }

        /// <summary>新局建立时复位索引及统计，上一局内容不再可读。</summary>
        internal void Clear()
        {
            _write = _count = Overwritten = 0;
        }
    }

    /// <summary>把本席的采样、实际封帧和权威命中写入当前训练局日志。</summary>
    public sealed partial class PvpService
    {
        // 只在收到更靠后的接收或已封水位时写回执诊断，避免每帧重复记录。
        private int _duelTraceReceived;
        // 最近记录的已封输入序号。
        private int _duelTraceConfirmed;

        /// <summary>只在本局技巧模式记录。画面暂停和查询不会生成新的业务事件。</summary>
        internal void RecordDuelCommand(DuelCommandRecord entry)
        {
            if (DuelTracesCommands)
            {
                DuelCommandsTrace?.Add(entry);
            }
        }

        /// <summary>记录已通过原校验的水位。该结果表示接收或封口进度，实际起手需读确认动作。</summary>
        private void TraceDuelCommandReceipt(DuelReply reply, bool sealedReply)
        {
            if (!DuelTracesCommands)
            {
                return;
            }
            int received = DuelInputs.ReceivedThrough;
            int confirmed = DuelInputs.Last - DuelInputs.Pending;
            if (received == _duelTraceReceived && confirmed == _duelTraceConfirmed)
            {
                return;
            }
            _duelTraceReceived = received;
            _duelTraceConfirmed = confirmed;
            RecordDuelCommand(new DuelCommandRecord { Stage = DuelCommandStage.Receipt, Frame = reply.inputAckFrame,
                InputSequence = received, ConfirmedSequence = confirmed,
                PendingActionSequence = sealedReply ? reply.pendingActionSequence : 0 });
        }

        /// <summary>在权威副本应用第一个连续帧后观察实际请求、起手和接触。联网在物理边沿无可靠映射时留空。</summary>
        private void TraceConfirmedDuelCommandFrame(DuelSnapshot before, DuelSnapshot after, int input, bool black)
        {
            if (DuelCorePipe.ReadActionInput(input) != 0)
            {
                RecordDuelCommand(new DuelCommandRecord { Stage = DuelCommandStage.Sealed, Frame = after.Frame, Input = input,
                    Press = _duelLockedCommand, Snapshot = after });
            }
            int action = black ? after.FirstAction : after.SecondAction;
            if (action != 0 && (black ? after.FirstAge : after.SecondAge) == 0)
            {
                RecordDuelCommand(new DuelCommandRecord { Stage = DuelCommandStage.Started, Frame = after.Frame, Input = input,
                    Action = action, Press = _duelLockedCommand, Snapshot = after });
            }
            int hit = black ? after.FirstHit : after.SecondHit;
            if (hit > 0)
            {
                // 互击可能在同帧清掉出招者的 Action，此时上一确认帧仍可提供实际招式。
                int hitAction = action != 0 ? action : black ? before.FirstAction : before.SecondAction;
                RecordDuelCommand(new DuelCommandRecord { Stage = DuelCommandStage.Hit, Frame = after.Frame,
                    Action = hitAction, Damage = hit, Snapshot = after });
            }
            _duelLockedCommand = default;
        }
    }
}
#endif
