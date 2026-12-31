using RevGame.Pvp;
using RevGame.Pvp.Duel;
using RevGame.UI;
using Revolution;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>当前实战视图采集两种控制方案。共用下压入口，额外方向串只在技巧方案开放。</summary>
    public sealed partial class PvpDuelView
    {
        // 两种方案共用的两路方向记录，随实战场景释放。
        private DuelMotionRecognizer _commandMotion;
        // 绑定时捕获的服务，本视图不接管重开后的其它服务。
        private PvpService _commandService;
        // 本视图接收输入的局号，回放为空。
        private string _commandDuelId;
        // 重建同号对局也必须换视图，旧控件不允许继续提交。
        private int _commandDuelGeneration;
        // 本视图第一次绑定所拥有的操作席。
        private GoSide _commandSeat;
        // 最近见到的硬中断代次，用来撤销旧触点并要求键盘重新按下。
        private long _commandControlEpoch;
        // 仍需松开一次的键，下、左、右和跳跃及攻击分别检测。
        private CommandKeys _releaseRequired;
        // 最近一次正常 Update 的按住电平，切后台时 Unity 可能已经没有旧键值。
        private CommandKeys _lastHeldCommandKeys;
        // 最近一条输入回执的本机序号，供过期通知替换对应文字。
        private long _feedbackSequence;
        // 本局刚收到的请求槽，用于把过期通知落在实际提示行。
        private int _feedbackSlot;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 供训练查询方向环覆盖次数，无需复制两路采样。
        internal int CommandDirectionOverwritesForCheck => _commandMotion?.Overwritten ?? 0;
#endif

        /// <summary>参与技巧输入的键电平。硬中断只压制仍实际按住的按键。</summary>
        [System.Flags]
        private enum CommandKeys
        {
            // 当前没有被按住的决斗键。
            None = 0,
            // A 或左箭头。
            Left = 1,
            // D 或右箭头。
            Right = 2,
            // S 或下箭头。
            Down = 4,
            // J。
            Jab = 8,
            // K。
            Raven = 16,
            // L。
            Sweep = 32,
            // I。
            Feast = 64,
            // 空格或上箭头。
            Jump = 128
        }

        /// <summary>实战 HUD 绑定二维输入，实际采样仍待双席就绪。回放不接管物理设备。</summary>
        private void AttachCommandStick()
        {
            var service = IsReplay ? null : RevServices.Get<PvpService>();
            if (HudPanel == null || service == null || service.DuelId.Length == 0 || _commandService != null)
            {
                return;
            }
            if (_commandDuelId != null && (_commandDuelId != service.DuelId || _commandDuelGeneration != service.DuelGeneration ||
                _commandSeat != service.MySide))
            {
                return;
            }
            _commandService = service;
            _commandDuelId = service.DuelId;
            _commandDuelGeneration = service.DuelGeneration;
            _commandSeat = service.MySide;
            _commandControlEpoch = service.DuelControlEpoch;
            _commandMotion ??= new DuelMotionRecognizer();
            _commandMotion.Reset(release: true);
            _releaseRequired = ReadCommandKeys();
            _lastHeldCommandKeys = _releaseRequired;
            DuelMoveStick stick = HudPanel.MoveStick;
            stick.TechniqueMotion = true;
            stick.GuideVisible = service.DuelUsesTechnique;
            if (stick.GuideVisible)
            {
                stick.PrepareDirectionGuide();
            }
            stick.MotionSampled += SampleCommandStick;
            stick.MotionInterrupted += ClearHeldControls;
            HudPanel.SetTechniqueButtons(true);
        }

        /// <summary>解除本视图绑定的回调。保留局号供迟到回调拒绝新局。</summary>
        private void DetachCommandStick()
        {
            if (_commandService == null)
            {
                return;
            }
            if (HudPanel != null)
            {
                DuelMoveStick stick = HudPanel.MoveStick;
                stick.TechniqueMotion = false;
                stick.GuideVisible = false;
                stick.MotionSampled -= SampleCommandStick;
                stick.MotionInterrupted -= ClearHeldControls;
                HudPanel.SetTechniqueButtons(false);
            }
            _commandService = null;
        }

        /// <summary>当前活动视图只清理自己绑定的战斗输入。回放及正在交接的旧视图不参与。</summary>
        private bool CanClearViewInputs(PvpService service)
        {
            return OwnsCommandDuel(service);
        }

        /// <summary>核对当前场景绑定的服务、局号、席位和副本代次，拒绝旧视图的访问。</summary>
        private bool OwnsCommandDuel(PvpService service)
        {
            return _commandService == service && _commandDuelId == service.DuelId &&
                _commandDuelGeneration == service.DuelGeneration && _commandSeat == service.MySide;
        }

        /// <summary>清旧方向、回执和触点。保留失焦一刻的键电平，回到游戏后必须先松手。</summary>
        private void ClearCommandFeedback()
        {
            if (_commandMotion == null)
            {
                return;
            }
            _commandMotion.Reset(release: true);
            _releaseRequired |= _lastHeldCommandKeys | ReadCommandKeys();
            _lastHeldCommandKeys = CommandKeys.None;
            HudPanel?.ClearTechniqueButtons();
            _feedbackSequence = 0;
            _inputFeedback = "";
            _inputFeedbackUntil = 0;
        }

        /// <summary>在每次输入前同步本席确认状态。失焦和重连会撤销尚未释放的触点。</summary>
        private bool PrepareCommandInput(PvpService service, out DuelSnapshot snapshot, bool newOwner = false)
        {
            snapshot = default;
            if (HudPanel == null || !isActiveAndEnabled || IsReplay || !OwnsCommandDuel(service))
            {
                return false;
            }
            if (_commandControlEpoch != service.DuelControlEpoch)
            {
                _commandControlEpoch = service.DuelControlEpoch;
                if (!newOwner)
                {
                    HudPanel.MoveStick.Release();
                }
                ClearCommandFeedback();
            }
            snapshot = service.DuelSnapshot;
            if (DuelInputIsBackground || !service.CanCaptureDuelCommand(snapshot))
            {
                _commandMotion.Reset(release: true);
                HudPanel.MoveStick.Release();
                return false;
            }
            int facing = _commandSeat == GoSide.Black ? snapshot.FirstFacing : snapshot.SecondFacing;
            DuelCommandReason reason = _commandMotion.Synchronize(service.DuelCommandEpoch, facing, service.DuelCommandTimeMs);
            TraceCommandReset(service, reason, snapshot.Frame);
            return true;
        }

        /// <summary>编辑器焦点可能先恢复到 Game View。桌面和移动 Player 始终遵循框架前后台。</summary>
        internal static bool DuelInputIsBackground => RevAppLifecycle.IsBackground && (!Application.isEditor || !Application.isFocused);

        /// <summary>在拖动事件到达时读二维方向。右手按键只看它之前实际收到的左杆样本。</summary>
        private void SampleCommandStick(Vector2 axes, bool newOwner)
        {
            PvpService service = _commandService;
            // 换代后的首个旧拖动可能已进入回调，清 owner 后不可再把这次位置写回。
            if (service == null)
            {
                return;
            }
            bool oldOwner = !newOwner && _commandControlEpoch != service.DuelControlEpoch;
            if (!PrepareCommandInput(service, out DuelSnapshot snapshot, newOwner) || oldOwner)
            {
                return;
            }
            int x = ScaleCommandAxis(axes.x);
            int y = ScaleCommandAxis(axes.y);
            FeedCommandDirection(service, DuelInputSource.Touch, x, y, false, snapshot.Frame);
            SetCommandMovement(service, _lastHeldCommandKeys);
        }

        /// <summary>把已钳位的归一化浮点轴按对称规则转成千分之一半径。</summary>
        private static int ScaleCommandAxis(float value)
        {
            float scaled = value * DuelMotionRecognizer.AxisScale;
            return (int)(scaled + (scaled < 0 ? -.5f : .5f));
        }

        /// <summary>保留原左右合并规则。只有键盘读出的真实方向或触点移动会更新各自的方向历史。</summary>
        private void SetCommandMovement(PvpService service, CommandKeys held)
        {
            held &= ~_releaseRequired;
            int keyboard = ((held & CommandKeys.Right) != 0 ? 1 : 0) - ((held & CommandKeys.Left) != 0 ? 1 : 0);
            int movement = Mathf.Clamp(keyboard + HudPanel.MoveStick.Direction, -1, 1);
            service.SetDuelMovement(movement);
        }

        /// <summary>键盘批次先记录方向，再选一个攻击边沿。跳跃同批时只用直按槽。</summary>
        private void UpdateCommandInput(PvpService service, bool left, bool right)
        {
            CommandKeys held = ReadCommandKeys(left, right);
            if (!PrepareCommandInput(service, out DuelSnapshot snapshot))
            {
                if (!DuelInputIsBackground)
                {
                    _releaseRequired |= held;
                }
                ExpireInputFeedback();
                return;
            }
            // 在整个批次结束前保留释放门槛，防止回来时系统重复派发仍按住的键。
            _releaseRequired &= held;
            _lastHeldCommandKeys = held;
            CommandKeys available = held & ~_releaseRequired;
            left = (available & CommandKeys.Left) != 0;
            right = (available & CommandKeys.Right) != 0;
            int x = ((right ? 1 : 0) - (left ? 1 : 0)) * DuelMotionRecognizer.AxisScale;
            int y = (available & CommandKeys.Down) == 0 ? 0 : -DuelMotionRecognizer.AxisScale;
            FeedCommandDirection(service, DuelInputSource.Keyboard, x, y, left && right, snapshot.Frame);
            SetCommandMovement(service, held);

            bool jump = (_releaseRequired & CommandKeys.Jump) == 0 &&
                (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.UpArrow));
            DuelPhysicalButton attack = DuelPhysicalButton.None;
            ObserveCommandKey(service, KeyCode.J, CommandKeys.Jab, DuelPhysicalButton.Jab, ref attack, snapshot.Frame);
            ObserveCommandKey(service, KeyCode.K, CommandKeys.Raven, DuelPhysicalButton.Raven, ref attack, snapshot.Frame);
            ObserveCommandKey(service, KeyCode.L, CommandKeys.Sweep, DuelPhysicalButton.Sweep, ref attack, snapshot.Frame);
            ObserveCommandKey(service, KeyCode.I, CommandKeys.Feast, DuelPhysicalButton.Feast, ref attack, snapshot.Frame);
            if (attack != DuelPhysicalButton.None || jump)
            {
                SubmitCommandPress(service, DuelInputSource.Keyboard, attack, jump);
            }
            else if (_feedbackSequence != 0 && service.DuelExpiredCommand == _feedbackSequence)
            {
                _feedbackSequence = 0;
                _inputFeedback = DuelHudPanel.ActionCaption(_feedbackSlot) + "  ·  输入已过期";
                _inputFeedbackUntil = Time.unscaledTime + .85f;
            }
            else
            {
                ExpireInputFeedback();
            }
        }

        /// <summary>记录唯一可确定先后的键盘收尾键。同批其它键只记诊断，不写进服务。</summary>
        private void ObserveCommandKey(PvpService service, KeyCode key, CommandKeys flag, DuelPhysicalButton button,
            ref DuelPhysicalButton chosen, int frame)
        {
            if ((_releaseRequired & flag) != 0 || !Input.GetKeyDown(key))
            {
                return;
            }
            if (chosen == DuelPhysicalButton.None)
            {
                chosen = button;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            else
            {
                service.RecordDuelCommand(new DuelCommandRecord { Stage = DuelCommandStage.Suppressed,
                    SuppressedButton = button, Frame = frame, Reason = DuelCommandReason.SimultaneousSuppressed });
            }
#endif
        }

        /// <summary>采样一次电平变化并保留开发证据，不生成字符串或发送方向历史。</summary>
        private void FeedCommandDirection(PvpService service, DuelInputSource source, int x, int y, bool opposed, int frame)
        {
            bool sampled = _commandMotion.FeedDirection(source, x, y, opposed, frame, out DuelMotionSample sample, out DuelCommandReason reason);
            TraceCommandReset(service, reason, frame);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (sampled)
            {
                service.RecordDuelCommand(new DuelCommandRecord { Stage = DuelCommandStage.Sampled, Sample = sample, Frame = frame });
            }
#endif
        }

        /// <summary>独立记录换边、时钟回退或输入设备切换等真实观测。</summary>
        private static void TraceCommandReset(PvpService service, DuelCommandReason reason, int frame)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (reason != DuelCommandReason.None)
            {
                service.RecordDuelCommand(new DuelCommandRecord { Stage = DuelCommandStage.Reset, Reason = reason, Frame = frame });
            }
#endif
        }

        /// <summary>键盘和触屏只在这里解析并提交一次。按钮指向即时回执，实际动作和命中仍走确认链。</summary>
        private void SubmitCommandPress(PvpService service, DuelInputSource source, DuelPhysicalButton button, bool jump)
        {
            if (!PrepareCommandInput(service, out DuelSnapshot snapshot))
            {
                return;
            }
            int physical = (int)DuelMotionRecognizer.DirectSlot(button);
            HudPanel.PulseAction(physical);
            if (jump && physical != 0)
            {
                HudPanel.PulseAction(0);
            }
            bool black = _commandSeat == GoSide.Black;
            int secondKickStarted = PvpService.DuelSecondKickStart(snapshot, black);
            if (!_commandMotion.ResolvePress(source, button, jump, _commandMotion.NextSequence(), snapshot.Frame,
                out DuelResolvedPress press, service.DuelUsesTechnique, secondKickStarted))
            {
                return;
            }
            if (jump)
            {
                TraceCommandReset(service, DuelCommandReason.Jump, snapshot.Frame);
            }
            DuelCommandSubmission submission = service.TrySubmitDuelPress(press);
            int slot = (int)press.Slot;
            if (slot != physical && (press.Rule is DuelMotionRule.M01 or DuelMotionRule.M02 or DuelMotionRule.M03) &&
                submission != DuelCommandSubmission.Rejected && submission != DuelCommandSubmission.QueueFull)
            {
                HudPanel.PulseAction(slot);
            }
            ShowCommandFeedback(press, submission, snapshot, black);
        }

        /// <summary>复用白羽 HUD 的短回执。能量读确认帧，提示与是否执行分别判断。</summary>
        private void ShowCommandFeedback(DuelResolvedPress press, DuelCommandSubmission submission, DuelSnapshot snapshot, bool black)
        {
            int slot = (int)press.Slot;
            int energy = black ? snapshot.FirstEnergy : snapshot.SecondEnergy;
            int actual = slot == DuelCorePipe.SinkKickRequest ? DuelCorePipe.SinkKickAction :
                slot == DuelCorePipe.RisingFeatherRequest ? DuelCorePipe.RisingFeatherAction : slot;
            int cost = actual == 0 ? 0 : DuelConfig.ActionCost(actual);
            string message = submission switch
            {
                DuelCommandSubmission.LocalBuffered => "已缓冲",
                DuelCommandSubmission.NetQueued => "已输入",
                DuelCommandSubmission.QueueFull => "输入队列已满",
                _ => "当前无法输入"
            };
            if (press.Jump && slot != 0 && submission == DuelCommandSubmission.QueueFull && _commandService.Mode == PvpConnectionMode.Local)
            {
                message = "攻击队列已满，跳跃已缓冲";
            }
            if (energy < cost && (submission == DuelCommandSubmission.LocalBuffered || submission == DuelCommandSubmission.NetQueued))
            {
                message += $"，还差 {cost - energy} 点能量";
            }
            _feedbackSlot = slot;
            _feedbackSequence = submission == DuelCommandSubmission.LocalBuffered ? press.Sequence : 0;
            _inputFeedback = DuelHudPanel.ActionCaption(slot) + "  ·  " + message;
            _inputFeedbackUntil = Time.unscaledTime + .85f;
        }

        /// <summary>硬中断时记录仍被按住的键。独立从系统读取，避免依赖上一次 Update。</summary>
        private static CommandKeys ReadCommandKeys()
        {
            return ReadCommandKeys(Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow),
                Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow));
        }

        /// <summary>读取两种别名键的合并电平，用于本批次方向选择与松开检测。</summary>
        private static CommandKeys ReadCommandKeys(bool left, bool right)
        {
            return (left ? CommandKeys.Left : CommandKeys.None) | (right ? CommandKeys.Right : CommandKeys.None) |
                (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? CommandKeys.Down : CommandKeys.None) |
                (Input.GetKey(KeyCode.J) ? CommandKeys.Jab : CommandKeys.None) |
                (Input.GetKey(KeyCode.K) ? CommandKeys.Raven : CommandKeys.None) |
                (Input.GetKey(KeyCode.L) ? CommandKeys.Sweep : CommandKeys.None) |
                (Input.GetKey(KeyCode.I) ? CommandKeys.Feast : CommandKeys.None) |
                (Input.GetKey(KeyCode.Space) || Input.GetKey(KeyCode.UpArrow) ? CommandKeys.Jump : CommandKeys.None);
        }
    }
}
