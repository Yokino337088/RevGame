using RevGame.Pvp.Duel;
using UnityEngine;

namespace RevGame.Pvp
{
    /// <summary>服务接管已解析边沿的结果。只有确认帧能报告实际动作或命中。</summary>
    internal enum DuelCommandSubmission
    {
        // 对局、席位或请求不再有效。
        Rejected,
        // 该采集号已经由当前服务处理。
        Duplicate,
        // 本机动作或跳跃进入待执行缓冲。
        LocalBuffered,
        // 联网按钮还在等待首次发送。
        NetQueued,
        // 未首次发送或未锁存的队列已满。
        QueueFull
    }

    /// <summary>服务持有本局控制方案、采集代次和本机缓冲。视图只交已解析的边沿，权威负责实际出招。</summary>
    public sealed partial class PvpService
    {
        // 仅保存本机下一局的输入偏好。席位、房间和录像均不传递这个选项。
        private const string DuelTechniquePreferenceKey = "RevGame.Pvp.Duel.Technique.v1";
        // 本机首次启用时创建，练习结束可供下一次复用。
        private DuelLocalPressQueue _duelCommands;
        // 同一采集代次已看见的最大物理按键号。零号留给没有物理束缚的服务旧入口。
        private long _duelLastCommandSequence;
        // 经典单槽中的沉踢必须仍处在按下时观察到的二段踢，零代表无局部绑定。
        private int _duelClassicOriginFrame;
        // 当前决斗的控制模式，创建决斗副本时冻结。
        internal bool DuelUsesTechnique { get; private set; }
        // 受击、换边或硬中断后旧方向和解析结果作废。
        internal long DuelCommandEpoch { get; private set; }
        // 失焦、重连和离场也撤销触点持有和键盘按住状态。
        internal long DuelControlEpoch { get; private set; }
        // 最后一个过期的本机边沿，视图仅在它仍是当前提示时替换提示。
        internal long DuelExpiredCommand { get; private set; }
        // 从本机服务时钟读取输入毫秒，与按钮日志共用来源。
        internal long DuelCommandTimeMs => _clock.ElapsedMilliseconds;
        // 菜单与开局读取本机偏好，逐帧采样使用已经冻结的 DuelUsesTechnique。
        internal static bool DuelTechniquePreference => PlayerPrefs.GetInt(DuelTechniquePreferenceKey, 0) == 1;

        /// <summary>菜单中的明确选择仅保存到本机，进行中的决斗继续使用开局快照。</summary>
        internal static void SetDuelTechniquePreference(bool technique)
        {
            PlayerPrefs.SetInt(DuelTechniquePreferenceKey, technique ? 1 : 0);
            PlayerPrefs.Save();
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 隔离入口为这一次建局临时选择，建立副本或关闭连接后立即清掉。
        private bool? _duelTechniqueArmed;
        // 两种隔离训练方案都保留回执。普通房间只在玩家启用技巧时记录本机诊断。
        internal bool DuelTracesCommands { get; private set; }
        // 仅开发态记录已观察到的输入阶段，生产路径没有记录容器。
        internal DuelCommandTrace DuelCommandsTrace { get; private set; }
        // 真实锁存当前本机攻击时保留的身份，零表示没有物理边沿可归因。
        private DuelResolvedPress _duelLockedCommand;
        // 经典等待槽保存物理边沿供开发回执，业务只依赖请求和起手帧。
        private DuelResolvedPress _duelClassicPress;

        /// <summary>由已验证归属的隔离夹具在启动连接之后、创建副本之前调用。</summary>
        internal bool TryArmDuelTechnique(bool technique = true)
        {
            if (_leaving || DuelId.Length != 0)
            {
                return false;
            }
            _duelTechniqueArmed = technique;
            return true;
        }
#endif

        /// <summary>建立本机副本后消费一次临时选择。同进程热重连沿用已冻结的当前局方案。</summary>
        private void OpenDuelCommandInput()
        {
            DuelUsesTechnique = DuelTechniquePreference;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            DuelUsesTechnique = _duelTechniqueArmed ?? DuelUsesTechnique;
            DuelTracesCommands = _duelTechniqueArmed.HasValue || DuelUsesTechnique;
            _duelTechniqueArmed = null;
            if (DuelTracesCommands)
            {
                DuelCommandsTrace ??= new DuelCommandTrace();
                DuelCommandsTrace.Clear();
                _duelTraceReceived = _duelTraceConfirmed = 0;
            }
#endif
            if (DuelUsesTechnique)
            {
                _duelCommands ??= new DuelLocalPressQueue();
            }
            DuelCommandEpoch++;
            DuelControlEpoch++;
        }

        /// <summary>退房及换局撤销当前模式和未使用的临时选择。调用前已清除待发输入。</summary>
        private void CloseDuelCommandInput()
        {
            DuelUsesTechnique = false;
            _duelClassicOriginFrame = 0;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _duelTechniqueArmed = null;
            DuelTracesCommands = false;
            _duelLockedCommand = default;
            _duelClassicPress = default;
#endif
        }

        /// <summary>收集与接纳前共用的权限检查。允许硬直中输入，下次可用性仍由确认帧决定。</summary>
        internal bool CanCaptureDuelCommand(DuelSnapshot snapshot)
        {
            bool black = MySide == GoSide.Black;
            int facing = black ? snapshot.FirstFacing : snapshot.SecondFacing;
            return _duelSceneReady && DuelBothReady && !DuelRecovering && !_leaving &&
                DuelId.Length != 0 && DuelError.Length == 0 && snapshot.Result == 0 &&
                (black || MySide == GoSide.White) && (facing == 1 || facing == -1) &&
                (black ? snapshot.FirstHealth : snapshot.SecondHealth) > 0 &&
                (Mode == PvpConnectionMode.Local ? IsComputerGame : Connected && _server?.SwitchingRoute != true);
        }

        /// <summary>一次性接纳已解析边沿。联机沿用按钮流和冷日志，本机分别接纳攻击和既有跳跃。</summary>
        internal DuelCommandSubmission TrySubmitDuelPress(DuelResolvedPress press)
        {
            DuelSnapshot snapshot = DuelSnapshot;
            int action = (int)press.Slot;
            if (!CanCaptureDuelCommand(snapshot) || press.Epoch != DuelCommandEpoch ||
                press.Frame < 0 || press.Frame > snapshot.Frame ||
                action < 0 || action > DuelCorePipe.MaxActionInput || (action == 0 && !press.Jump))
            {
                return ReportDuelSubmission(press, DuelCommandSubmission.Rejected);
            }
            if (press.Sequence != 0)
            {
                if (press.Sequence <= _duelLastCommandSequence)
                {
                    return ReportDuelSubmission(press, DuelCommandSubmission.Duplicate);
                }
                _duelLastCommandSequence = press.Sequence;
            }
            bool black = MySide == GoSide.Black;
            if (action == DuelCorePipe.SinkKickRequest && !DuelPressContextIsCurrent(snapshot, black, press))
            {
                return ReportDuelSubmission(press, DuelCommandSubmission.Rejected);
            }
            if ((action is DuelCorePipe.SinkKickRequest or DuelCorePipe.RisingFeatherRequest) && press.Jump)
            {
                return ReportDuelSubmission(press, DuelCommandSubmission.Rejected);
            }

            if (Mode != PvpConnectionMode.Local)
            {
                int buttons = (action << 2) | (press.Jump ? DuelCorePipe.Jump : 0);
                // 上限只约束尚未取得序号的按钮。编号窗口由原传输路径维护。
                bool queued = EnqueueButton(buttons, DuelUsesTechnique ? DuelLocalPressQueue.Capacity : DuelInputStream.Width);
                return ReportDuelSubmission(press, queued ? DuelCommandSubmission.NetQueued : DuelCommandSubmission.QueueFull);
            }

            if (press.Jump)
            {
                // 跳跃不会被队首攻击阻塞，仍需满足原有落地、硬直和等待上限。
                BufferLocalDuelJump(snapshot);
            }
            if (action != 0)
            {
                if (!DuelUsesTechnique)
                {
                    // 经典仍保留原单槽规则。沉踢额外保存它绑定的二段踢起手帧。
                    _duelQueuedAction = action;
                    _duelClassicOriginFrame = press.OriginFrame;
                    _duelActionLastFrame = snapshot.Frame + DuelBufferFrames(snapshot, false);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                    DuelAttackExpiredAtFrameForCheck = 0;
                    _duelClassicPress = press;
#endif
                    return ReportDuelSubmission(press, DuelCommandSubmission.LocalBuffered);
                }
                int next = NextUnlockedDuelFrame(snapshot.Frame);
                ExpireDuelCommands(next);
                // 解析和排队在同一主线程调用内完成。期限仍以边沿观察到的帧起算。
                if (next > press.Frame + DuelLocalPressQueue.ValidFrames)
                {
                    return ReportDuelSubmission(press, DuelCommandSubmission.Rejected);
                }
                if (!_duelCommands.TryEnqueue(press))
                {
                    return ReportDuelSubmission(press, DuelCommandSubmission.QueueFull);
                }
            }
            return ReportDuelSubmission(press, DuelCommandSubmission.LocalBuffered);
        }

        /// <summary>双方共用的方向写入口。无需在没有新的攻击时构造物理按下。</summary>
        internal void SetDuelMovement(int direction)
        {
            _duelDirection = direction < 0 ? 1 : direction > 0 ? 2 : 0;
        }

        /// <summary>包装已经编码的旧服务调用，普通输入仍沿其中一种缓冲。</summary>
        private void SetResolvedDuelInput(DuelSnapshot snapshot, int direction, int action, bool jump)
        {
            if (!CanCaptureDuelCommand(snapshot))
            {
                return;
            }
            SetDuelMovement(direction);
            if (jump || (action >= 1 && action <= DuelCorePipe.MaxActionInput))
            {
                long now = DuelCommandTimeMs;
                DuelRequestSlot slot = action >= 1 && action <= DuelCorePipe.MaxActionInput ? (DuelRequestSlot)action : DuelRequestSlot.None;
                bool black = MySide == GoSide.Black;
                int origin = slot == DuelRequestSlot.SinkKick ? DuelSecondKickStart(snapshot, black) : 0;
                TrySubmitDuelPress(new DuelResolvedPress(0, DuelCommandEpoch, snapshot.Frame, now, now, DuelInputSource.None,
                    DuelInputSource.None, DuelPhysicalButton.None, slot, jump, DuelMotionRule.Direct, origin));
            }
        }

        /// <summary>读取本席仍在恢复中的确认二段踢起手帧。负数表示短指令没有上下文。</summary>
        internal static int DuelSecondKickStart(DuelSnapshot snapshot, bool black)
        {
            int action = black ? snapshot.FirstAction : snapshot.SecondAction;
            int age = black ? snapshot.FirstAge : snapshot.SecondAge;
            return action == 5 && age < DuelConfig.ActionDuration(5) ? snapshot.Frame - age : -1;
        }

        /// <summary>技巧队首只能依附原二段踢。普通招式照原缓冲等待选项。</summary>
        internal static bool DuelPressContextIsCurrent(DuelSnapshot snapshot, bool black, DuelResolvedPress press)
        {
            return press.Slot != DuelRequestSlot.SinkKick ||
                (press.OriginFrame > 0 && press.OriginFrame == DuelSecondKickStart(snapshot, black) &&
                    snapshot.CanKeepPendingAction(black, DuelCorePipe.SinkKickRequest));
        }

        /// <summary>给本机排队用的首个尚未锁存逻辑帧。已开始重试的目标只能复用原输入字。</summary>
        private int NextUnlockedDuelFrame(int frame)
        {
            return _duelIntentFrame == frame + 1 ? frame + 2 : frame + 1;
        }

        /// <summary>本机帧首次构造时取队首、当前移动和独立跳跃。尚未封帧时重复调用复用原字。</summary>
        private void LatchLocalDuelIntent(DuelSnapshot snapshot, int next)
        {
            if (_duelIntentFrame == next)
            {
                return;
            }
            _duelIntentFrame = next;
            int action = DuelUsesTechnique ? TakeTechniqueDuelAction(snapshot, next) : TakeDuelAction(snapshot, next);
            _duelIntent = _duelDirection | (action << 2) | (TakeLocalDuelJump(snapshot, next) ? DuelCorePipe.Jump : 0);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (action != 0)
            {
                DuelLastAttackIntentForCheck = action;
                DuelLastAttackIntentFrameForCheck = next;
            }
#endif
        }

        /// <summary>在接纳和封帧前淘汰过期队首。包含截止帧，最多清理队内两项。</summary>
        private void ExpireDuelCommands(int next)
        {
            while (_duelCommands.TryExpire(next, out DuelResolvedPress press))
            {
                DuelExpiredCommand = press.Sequence;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                DuelAttackExpiredAtFrameForCheck = next;
                RecordDuelCommand(new DuelCommandRecord { Stage = DuelCommandStage.Expired, Press = press, Frame = next });
#endif
            }
        }

        /// <summary>只由该帧第一次构造意图时调用。即使核心拒绝支付能量，也不会把该请求再塞回队列。</summary>
        private int TakeTechniqueDuelAction(DuelSnapshot snapshot, int next)
        {
            ExpireDuelCommands(next);
            bool black = MySide == GoSide.Black;
            while (_duelCommands.TryDiscardInterrupted(snapshot, black, out DuelResolvedPress cancelled))
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                RecordDuelCommand(new DuelCommandRecord { Stage = DuelCommandStage.Reset, Press = cancelled,
                    Frame = next, Reason = DuelCommandReason.InvalidContext });
#endif
            }
            bool taken = _duelCommands.TryTake(snapshot, black, out DuelResolvedPress press);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _duelLockedCommand = press;
            if (taken)
            {
                RecordDuelCommand(new DuelCommandRecord { Stage = DuelCommandStage.Locked, Press = press, Frame = next });
            }
#endif
            return taken ? (int)press.Slot : 0;
        }

        /// <summary>软中断切断方向串，受击同时丢弃本机尚未锁存的攻击。已发和已锁存的输入继续按旧规则结算。</summary>
        private void InvalidateDuelCommands(DuelCommandReason reason, bool releaseControls, bool clearLocalAttacks)
        {
            DuelCommandEpoch++;
            _duelLastCommandSequence = 0;
            DuelExpiredCommand = 0;
            if (releaseControls)
            {
                DuelControlEpoch++;
            }
            if (clearLocalAttacks)
            {
                _duelCommands?.Clear();
                if (_duelQueuedAction == DuelCorePipe.SinkKickRequest)
                {
                    _duelQueuedAction = _duelClassicOriginFrame = 0;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                    _duelClassicPress = default;
#endif
                }
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            RecordDuelCommand(new DuelCommandRecord { Stage = DuelCommandStage.Reset, Reason = reason, Frame = DuelSnapshot.Frame });
#endif
        }

        /// <summary>重连中止本机技巧采集，并清未编号按键。编号过的发送记录与预测回执继续由原恢复协议收尾。</summary>
        private void InterruptDuelCommandsForRecovery()
        {
            if (DuelId.Length != 0)
            {
                ClearDuelUnsealedInput(DuelCommandReason.Recovering);
            }
        }

        /// <summary>在每张权威帧观察本席受击和朝向。这样一次追完多个帧也不会遗漏中间的转身或打断。</summary>
        private void ObserveDuelCommandFrame(DuelSnapshot before, DuelSnapshot after, int input)
        {
            bool black = MySide == GoSide.Black;
            if ((black ? after.SecondHit : after.FirstHit) > 0)
            {
                InvalidateDuelCommands(DuelCommandReason.Hit, releaseControls: false, clearLocalAttacks: true);
            }
            else if (black ? before.FirstFacing != after.FirstFacing : before.SecondFacing != after.SecondFacing)
            {
                InvalidateDuelCommands(DuelCommandReason.FacingChanged, releaseControls: false, clearLocalAttacks: false);
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            TraceConfirmedDuelCommandFrame(before, after, input, black);
#endif
        }

        /// <summary>保留真实接纳结果，不把缓冲、首次发出或接收回执写成已经起手。</summary>
        private DuelCommandSubmission ReportDuelSubmission(DuelResolvedPress press, DuelCommandSubmission submission)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            RecordDuelCommand(new DuelCommandRecord { Stage = DuelCommandStage.Press, Press = press, Frame = press.Frame,
                Submission = submission, Reason = submission == DuelCommandSubmission.Duplicate ? DuelCommandReason.Duplicate :
                    submission == DuelCommandSubmission.Rejected ? DuelCommandReason.InvalidContext : DuelCommandReason.None });
#endif
            return submission;
        }
    }
}
