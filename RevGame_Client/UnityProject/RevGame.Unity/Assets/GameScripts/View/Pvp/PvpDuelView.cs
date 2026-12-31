using RevGame.Flow;
using RevGame.Pvp;
using RevGame.Pvp.Duel;
using RevGame.UI;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.View
{
    /// <summary>独立决斗场景的表现消费者。屏幕刷新只读快照，插值和特效不会写回战斗世界。</summary>
    public sealed partial class PvpDuelView : MonoBehaviour
    {
        /// <summary>玩家版的擂台、角色与特效由场景实例持有。</summary>
        internal RevResLease ArenaLease;

        /// <summary>卸载场景时归还专属资源。</summary>
        private void OnDestroy()
        {
            if (CameraRig != null)
            {
                CameraRig.ReleaseTerrace();
            }
            ArenaLease?.Dispose();
            ArenaLease = null;
        }

        // 黑方角色图层，位置和镜像每次渲染时更新。
        public Image First;
        // 白方角色图层。场景配方在编辑器中绑定，运行时不重建。
        public Image Second;
        // GameFlow 在专用 RevUI 面板就绪后交给当前场景，离场时自动失效。
        internal DuelHudPanel HudPanel { get; private set; }
        /// <summary>回放域持有的独立播放器，实战期间为空。</summary>
        private DuelReplayPlayer _replay;
        /// <summary>供 HUD 屏蔽实战操作和回放保存。</summary>
        internal bool IsReplay => _replay != null;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>回放实际执行到的最后一张已校验帧。</summary>
        internal DuelSnapshot ReplaySnapshotForCheck => _replay?.VerifiedSnapshot ?? default;
        /// <summary>真实播放错误，空串表示已执行部分通过核对。</summary>
        internal string ReplayErrorForCheck => _replay?.Error ?? "";
#endif
        // 单局复用数据容器，权威快照或连接、头像发生变化时才提交给面板。
        private readonly DuelHudData _hudData = new DuelHudData();
        // 最近一条输入提示，定时清掉后统一在 LateUpdate 落屏。
        private string _inputFeedback = "";
        // 黑方的表现状态机，消费跑动、起跳及权威招式姿态。
        public DuelActorAnimator FirstAnimator;
        // 白方的表现状态机，独立保存自己的播放与过渡进度。
        public DuelActorAnimator SecondAnimator;
        // 当前场景的只读招式表现消费者，由场景序列化注入。
        public DuelStrikeEffects Effects;
        // 双人擂台镜头，只消费已确认快照的坐标和招式事件。
        public DuelCameraRig CameraRig;
        // 最近一次消费命中或招式事件的帧号，避免同一快照重复播放。
        private int _seenFrame = -1;
        /// <summary>所有招式共用的帧内进度。收包当帧从零开始，避免平移插值提前放出接触原画。</summary>
        private float _networkActionFraction;
        // 终局保留最后一次命中和倒地的表现时间。时钟只驱动结算遮挡，不影响逻辑结果。
        private double _resultAt;
        // HUD 点按后的招式编号，由下一次输入采样取走。
        private int _clickedAction;
        // 待下一次 Update 消费的一次跳跃点按。
        private bool _clickedJump;
        // 输入提示结束的本地非缩放时间。
        private float _inputFeedbackUntil;
        // 白方上一次用于选跳跃姿态的高度，单位为千分格。高度不变时沿用最近一次升降方向。
        private readonly int[] _lastYayaAltitude = new int[2];
        // 最近一次离地高度变化是否向下，决定使用下落还是上升的两张图。
        private readonly bool[] _yayaDescending = new bool[2];
        // 原生水平千分格映射到擂台设计像素，预测、镜头、边界和技能都读同一比例。
        public const float ArenaScale = .195f;
        // 跳跃高度单独按角色原画画布比例换算，避免放宽场地时人物跳出画面。
        private const float HeightScale = .138f;
        // 两个站位小于一步的距离时保持已有镜像，防止重叠或相互穿过时连续翻面。
        private const float FacingHoldDistance = 140 * ArenaScale;
        // 当前真正显示的黑方朝向。
        private int _firstDrawFacing = 1;
        // 当前真正显示的白方朝向。
        private int _secondDrawFacing = -1;
        // 小幅位置差在 85 毫秒内归零；跨越大半个预测窗时直接校正，避免拖着角色穿过场景。
        private const float CorrectionSeconds = .085f;
        // 大于 96 个 HUD 单位的纠偏不做缓动，通常来自掉线、跳帧或明显错误的猜测。
        private const float CorrectionSnapDistance = 96;
        // 上一个渲染帧是否由预测提供位置，用于检测何时退回权威插值。
        private bool _wasPredicting;
        // 上一次画出的本机坐标，用于把预测与权威的差值变成纯显示偏移。
        private Vector2 _lastLocalDrawn;
        // 正在衰减的显示偏移，单位为 HUD 局部坐标。
        private Vector2 _correctionOffset;
        // 当前纠偏剩余的显示秒数，不进入逻辑时钟。
        private float _correctionRemaining;
        // 已应用的校正版本，避免每个渲染帧都重新启动同一次纠偏。
        private int _seenCorrection;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 只有角色真正被绘制到权威地面之上时才记录预跳，便于自动化区分试算和落屏。
        internal bool SawPredictedJumpForCheck { get; private set; }
        // 原生确认本机离地后置位，保留到离场供跨帧断言读取。
        internal bool SawConfirmedJumpForCheck { get; private set; }
        // 实际 HUD 回调进入次数，用来检查一次鼠标按下与抬起只产生一次意图。
        internal int HudPressCountForCheck { get; private set; }
        // 最近一次 HUD 操作的招式槽。0 是跳跃。
        internal int LastHudActionForCheck { get; private set; }
#endif

        /// <summary>场景激活后绑定 HUD、席位徽记和底图色调，预热特效后才提交就绪。</summary>
        internal void AttachHud(DuelHudPanel hud)
        {
            DetachCommandStick();
            HudPanel = hud;
            hud.Attach(this);
            AttachCommandStick();
            CameraRig.BindStage(First, Second, Effects);
            Effects.Prepare(First.transform);
            // 席位箭头最后创建，俯冲墨羽不会盖住玩家归属。
            BuildMirrorBadges();
        }

        /// <summary>使用实战的场景表现与 HUD，播放域独立回收原生实例。</summary>
        internal void AttachReplay(DuelHudPanel hud, DuelReplayPlayer replay)
        {
            _replay = replay;
            AttachHud(hud);
            hud.ConfigureReplay();
        }

        // 失焦和切后台由 Revolution 统一去重，按住的触控和预测在同一处归零。
        private void OnEnable()
        {
            RevEvent.AddEventListener(RevAppLifecycle.Paused, ClearHeldControls, owner: this);
            AttachCommandStick();
        }

        /// <summary>每次 HUD 按下走一个入口。技巧模式立刻解析，经典保留原本机和联机提交方式。</summary>
        internal void QueueHudPress(DuelPhysicalButton button)
        {
            var service = IsReplay || !isActiveAndEnabled ? null : RevServices.Get<PvpService>();
            if (service == null || (_commandDuelId != null && !OwnsCommandDuel(service)))
            {
                return;
            }
            int action = (int)DuelMotionRecognizer.DirectSlot(button);
            if (service.DuelUsesTechnique)
            {
                SubmitTechniquePress(service, DuelInputSource.Touch, button, button == DuelPhysicalButton.Jump);
            }
            else if (service.Mode != PvpConnectionMode.Local)
            {
                service.QueueNetworkPress(action);
                ShowInputFeedback(service, action, action == 0);
            }
            else if (action == 0)
            {
                _clickedJump = true;
            }
            else
            {
                _clickedAction = action;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            HudPressCountForCheck++;
            LastHudActionForCheck = action;
#endif
        }

        // 把当前端点和昵称交回 PvP 服务，由连接流程决定能否续局。
        internal void ReconnectServer()
        {
            var service = RevServices.GetRequired<PvpService>();
            service.StartServer(service.Endpoint, service.Nickname);
        }

        /// <summary>场景退出或组件停用时归还角色颜色，清掉未发送输入和本次接触的表现计时。</summary>
        private void OnDisable()
        {
            RevEvent.RemoveAllByOwner(this);
            if (CameraRig != null && CameraRig.Backdrop != null)
            {
                CameraRig.Backdrop.color = Color.white;
            }
            _networkActionFraction = 0;
            ResetContact();
            ClearHeldControls();
            DetachCommandStick();
        }

        /// <summary>硬中断玩家采集及未发送输入，保留服务已经交给权威或锁定在当前帧的输入。</summary>
        internal void ClearHeldControls()
        {
            if (HudPanel != null)
            {
                HudPanel.MoveStick.Release();
            }
            _clickedJump = false;
            _clickedAction = 0;
            if (!IsReplay)
            {
                var service = RevServices.Get<PvpService>();
                if (service != null && CanClearViewInputs(service))
                {
                    service.ClearDuelUnsealedInput();
                    _commandControlEpoch = service.DuelControlEpoch;
                }
            }
            ClearCommandFeedback();
        }

        /// <summary>销毁 HUD 前解除其方向事件，旧面板回调不能触发下一局。</summary>
        internal void DetachHud(DuelHudPanel hud)
        {
            if (HudPanel == hud)
            {
                ClearHeldControls();
                DetachCommandStick();
                HudPanel = null;
            }
        }

        // 交给统一 GameFlow 退房和换场景。
        internal void ReturnHome()
        {
            if (_commandDuelId != null)
            {
                ClearHeldControls();
            }
            RevServices.GetRequired<GameFlow>().ReturnHome();
        }

        // 每个表现帧采样键盘及触摸，交给业务服务缓存到下一逻辑帧。
        /// <summary>实战采集输入，回放只推进独立播放器与退出操作。</summary>
        private void Update()
        {
            // 编辑器的 Game 视图和主窗口焦点分离，RevUI 仍可能收到有效触点。
            if (HudPanel == null || (!Application.isEditor && RevAppLifecycle.IsBackground))
            {
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (!HudPanel.CloseReplayLibrary())
                {
                    ReturnHome();
                }
            }
            if (IsReplay)
            {
                if (!RevServices.GetRequired<GameFlow>().IsTransitioning)
                {
                    _replay.Tick(Time.unscaledDeltaTime);
                }
                return;
            }
            var service = RevServices.GetRequired<PvpService>();
            if (service.DuelSnapshot.Result != 0)
            {
                return;
            }
            bool left = Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow);
            bool right = Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow);
            if (service.DuelUsesTechnique || _commandDuelId != null)
            {
                UpdateTechniqueInput(service, left, right);
                return;
            }
            int keyboard = (right ? 1 : 0) - (left ? 1 : 0);
            // 键盘和触控都输出同一种离散意图。反向同时按住时归中。
            int direction = Mathf.Clamp(keyboard + HudPanel.MoveStick.Direction, -1, 1);
            int action = Input.GetKeyDown(KeyCode.J) ? 1 : Input.GetKeyDown(KeyCode.K) ? 2 :
                Input.GetKeyDown(KeyCode.L) ? 4 : Input.GetKeyDown(KeyCode.I) ? 3 : _clickedAction;
            _clickedAction = 0;
            bool jump = _clickedJump || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.UpArrow);
            service.SetDuelInput(direction, action, jump);
            if (action != 0 || jump)
            {
                ShowInputFeedback(service, action, jump);
            }
            else
            {
                ExpireInputFeedback();
            }
            _clickedJump = false;
        }

        /// <summary>两种控制模式共用非缩放的输入回执寿命。</summary>
        private void ExpireInputFeedback()
        {
            if (_inputFeedbackUntil != 0 && Time.unscaledTime >= _inputFeedbackUntil)
            {
                _inputFeedbackUntil = 0;
                _inputFeedback = "";
            }
        }

        /// <summary>键盘和触屏共享按下反馈，具体出招、能量与命中仍由权威帧确认。</summary>
        private void ShowInputFeedback(PvpService service, int action, bool jump)
        {
            HudPanel?.PulseAction(action);
            if (jump && action != 0)
            {
                HudPanel?.PulseAction(0);
            }
            DuelSnapshot state = service.DuelSnapshot;
            bool black = service.MySide == GoSide.Black;
            string name = DuelHudPanel.ActionCaption(action);
            int energy = black ? state.FirstEnergy : state.SecondEnergy;
            int cost = action == 2 ? DuelConfig.SkillCost : action == 3 ? DuelConfig.UltimateCost : action == 4 ? DuelConfig.SkillTwoCost : 0;
            int stun = black ? state.FirstStun : state.SecondStun;
            bool jumpBlocked = jump && ((black ? state.FirstY : state.SecondY) > 0 ||
                (black ? state.FirstAction : state.SecondAction) != 0);
            string message = "已输入";
            if (state.Result != 0)
            {
                message = "对局已结束";
            }
            else if (!service.DuelBothReady || service.DuelError.Length != 0 ||
                (service.Mode != PvpConnectionMode.Local && !service.Connected))
            {
                message = "等待对局就绪";
            }
            else if (energy < cost)
            {
                message = $"能量不足，需 {cost}";
            }
            else if (action == 0 && service.Mode != PvpConnectionMode.Local && (stun > 0 || jumpBlocked))
            {
                message = "暂不能起跳";
            }
            else if (stun > 0 || (action == 0 ? jumpBlocked : !state.CanTakeAction(black, action)))
            {
                message = "已缓冲";
            }
            _inputFeedback = name + "  ·  " + message;
            _inputFeedbackUntil = Time.unscaledTime + .85f;
        }

        // 联机直接显示最新权威状态，离线按播放时钟取样。两条路径只共享只读的绘制坐标。
        /// <summary>从实战或回放显示环采样，再使用同一套演员、效果与 HUD 绘制。</summary>
        private void LateUpdate()
        {
            if (HudPanel == null || HudPanel.ResultVisible)
            {
                return;
            }
            var service = IsReplay ? null : RevServices.GetRequired<PvpService>();
            DuelPlayback display = _replay?.Display ?? service.DuelDisplay;
            bool networked = service != null && service.Mode != PvpConnectionMode.Local;
            if (!display.Sample(Time.unscaledDeltaTime, networked,
                out DuelSnapshot view, out DuelDrawPose pose, out float fraction))
            {
                return;
            }
            int firstMove = pose.FirstMove;
            int secondMove = pose.SecondMove;
            // 出招使用原生朝向。跑动使用已确认的运动方向，坐标追赶不改变转身判定。
            int firstFacing = view.FirstAction == 0 && firstMove != 0 ? firstMove : view.FirstFacing;
            int secondFacing = view.SecondAction == 0 && secondMove != 0 ? secondMove : view.SecondFacing;
            Vector2 firstPosition = new Vector2(pose.FirstX * ArenaScale, pose.FirstY * HeightScale);
            Vector2 secondPosition = new Vector2(pose.SecondX * ArenaScale, pose.SecondY * HeightScale);
            // 镜头使用确认轨迹，沙盒只能替换本席的角色绘制，不能改变事件和 HUD。
            float confirmedFirstX = firstPosition.x;
            float confirmedSecondX = secondPosition.x;
            int firstAltitude = networked ? Mathf.RoundToInt(pose.FirstY) : view.FirstY;
            int secondAltitude = Mathf.RoundToInt(pose.SecondY);
            _previewPose = 0;
            // 终局不再叠加预测退出时的短暂纠偏，结算姿态直接对齐权威位置。
            if (networked && view.Result == 0)
            {
                PaintRemoteMotion(display, view, service, ref firstPosition, ref secondPosition);
                if (service.MySide == GoSide.Black)
                {
                    PaintLocalMotion(service, view.FirstAction, ref firstPosition, ref firstMove, ref firstFacing, ref firstAltitude);
                }
                else if (service.MySide == GoSide.White)
                {
                    PaintLocalMotion(service, view.SecondAction, ref secondPosition, ref secondMove, ref secondFacing, ref secondAltitude);
                }
            }
            bool newFrame = _seenFrame != view.Frame;
            // 重连建立新基线时丢弃旧定格。基线上的命中已被服务消费，不能跨断点补播。
            if (view.Frame < _seenFrame || (display.Baseline > _seenFrame && display.Baseline > 0))
            {
                ResetContact();
                HudPanel.ResetPlaybackFeedback();
            }
            // 起手和接触首次落屏必须看到对应原画，不能让网络坐标插值提前跳过关键帧。
            if (networked)
            {
                _networkActionFraction = newFrame ? 0 : Mathf.Min(.999f, _networkActionFraction + Time.unscaledDeltaTime / DuelActionTiming.Step);
            }
            Vector2 phases = new Vector2(SkillFraction(view.FirstAction, view.FirstAge, fraction, newFrame, networked),
                SkillFraction(view.SecondAction, view.SecondAge, fraction, newFrame, networked));
            // 在分发命中之前固定本帧取景。角色、后景羽翼、前景火花都从同一套坐标出发。
            bool closeContact = SeparateDuelPoses(ref view, phases, ref firstPosition, ref secondPosition);
            if (closeContact)
            {
                firstFacing = view.FirstFacing;
                secondFacing = view.SecondFacing;
            }
            if (newFrame)
            {
                // 正常跨帧时依序消费特效；重连或长停顿后只保留最近四帧的短时表现。
                int firstEvent = display.Baseline > 0 ? Mathf.Max(_seenFrame + 1, display.Baseline + 1) : _seenFrame + 1;
                for (int frame = Mathf.Max(firstEvent, view.Frame - 3); frame <= view.Frame; frame++)
                {
                    PaintDuelEvents(frame == view.Frame ? view : display.Get(frame), frame > display.Baseline ? display.Get(frame - 1) : default,
                        frame == view.Frame, firstPosition, secondPosition, phases);
                }
                _seenFrame = view.Frame;
            }
            if (closeContact || Mathf.Abs(confirmedFirstX - confirmedSecondX) >= FacingHoldDistance)
            {
                _firstDrawFacing = firstFacing;
                _secondDrawFacing = secondFacing;
            }
            // 固定接触姿态时仍读取本帧输入、确认事件和血量，施法轨迹跟随最终的角色绘制点。
            bool holdFirst = _firstContact.Sample(First, _firstDrawFacing, view.FirstAction, view.FirstStun, view.FirstHealth,
                ref firstPosition, out float firstHitTime);
            bool holdSecond = _secondContact.Sample(Second, _secondDrawFacing, view.SecondAction, view.SecondStun, view.SecondHealth,
                ref secondPosition, out float secondHitTime);
            PaintActor(First, firstPosition, _firstDrawFacing);
            PaintActor(Second, secondPosition, _secondDrawFacing);
            // 原画合成顺序是后景、受击方、出招方、亮芯。只交换相邻的两席，确保近身时靴尖可见。
            if ((view.FirstAction != 0) != (view.SecondAction != 0))
            {
                Transform attacker = view.FirstAction != 0 ? First.transform : Second.transform;
                Transform defender = view.FirstAction != 0 ? Second.transform : First.transform;
                int front = defender.GetSiblingIndex();
                if (attacker.GetSiblingIndex() < front)
                {
                    attacker.SetSiblingIndex(front);
                }
            }
            Effects.Present(view, phases, firstPosition, secondPosition);
            // 响指到地环消退都使用刚刚提交给特效的同一份时刻，避免角色、背景分别读到不同的声音块。
            float firstFlock = Effects.FlockTime(0);
            float secondFlock = Effects.FlockTime(1);
            PaintMirrorBadges(view.FirstMark, view.SecondMark);
            CameraRig.Paint(confirmedFirstX, confirmedSecondX, Time.unscaledDeltaTime);
            // 镜头先确定本帧的取景和震动，再把双脚与落点换算到背景的屏幕坐标。
            CameraRig.PaintTerrace(view, Effects, firstPosition, secondPosition, phases, firstFlock, secondFlock);
            // 只替换角色起手姿态，命中特效、镜头、扣血和技能阶段仍读取权威快照。
            int firstPose = _previewPose != 0 && service.MySide == GoSide.Black ? _previewPose : view.FirstAction;
            int secondPose = _previewPose != 0 && service.MySide == GoSide.White ? _previewPose : view.SecondAction;
            FirstAnimator.Paint(view.FirstHealth, firstAltitude, firstPose, view.FirstStun, firstMove != 0, view.Frame, view.FirstAge, phases.x,
                SampleYayaJumpPose(0, firstAltitude), firstPose != view.FirstAction, holdFirst, firstHitTime, firstFlock);
            SecondAnimator.Paint(view.SecondHealth, secondAltitude, secondPose, view.SecondStun, secondMove != 0, view.Frame, view.SecondAge, phases.y,
                SampleYayaJumpPose(1, secondAltitude), secondPose != view.SecondAction, holdSecond, secondHitTime, secondFlock);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            FirstAnimator.ObserveSprite(First.sprite);
            SecondAnimator.ObserveSprite(Second.sprite);
#endif
            PaintHud(service, view, newFrame, firstMove, secondMove);
            if (view.Result != 0 && (_replay?.Error ?? service.DuelError).Length == 0)
            {
                double now = Time.unscaledTimeAsDouble;
                if (_resultAt == 0)
                {
                    ClearHeldControls();
                    _resultAt = now + .55;
                }
                if (now >= _resultAt)
                {
                    HudPanel.ShowResult(view.Result, IsReplay ? (GoSide)_replay.Info.seat : service.MySide);
                }
            }
        }

        // 两席用同一张鸦鸦表情表。只在权威播放帧或可见反馈改变时提交 HUD。
        private void PaintHud(PvpService service, DuelSnapshot frame, bool newFrame, int firstMove, int secondMove)
        {
            GoSide side = IsReplay ? (GoSide)_replay.Info.seat : service.MySide;
            string blackName = _replay?.Info.black ?? service.BlackName;
            string whiteName = _replay?.Info.white ?? service.WhiteName;
            bool disconnected = service != null && service.Mode != PvpConnectionMode.Local && !service.Connected;
            bool reconnect = disconnected && service.Mode == PvpConnectionMode.Server && service.DuelReconnectAvailable;
            string banner = IsReplay ? (_replay.Error.Length != 0 ? "回放中止：" + _replay.Error : "决斗回放") :
                service.DuelError.Length != 0 ? service.DuelError :
                disconnected ? "连接中断 · 决斗等待同步" :
                !service.DuelBothReady ? "等待双方进入决斗场" :
                frame.Result == 0 ? (frame.Frame < 18 ? "开打！" : "") :
                frame.Result == 3 ? "平局" : (frame.Result == (int)service.MySide ? "决斗胜利" : "决斗落败");
            if (service != null && service.NetworkPanel && !disconnected && frame.Result == 0 && service.DuelError.Length == 0)
            {
                int sample = (int)(Time.unscaledTime * 4);
                if (_networkSample != sample)
                {
                    _networkSample = sample;
                    _networkLine = service.NetworkLine(sample / 8);
                }
                banner = _networkLine;
            }
            int black = YayaExpression(frame.FirstAction, frame.FirstHealth, frame.FirstStun, frame.FirstY, firstMove != 0, FirstAnimator);
            int white = YayaExpression(frame.SecondAction, frame.SecondHealth, frame.SecondStun, frame.SecondY, secondMove != 0, SecondAnimator);
            if (!newFrame && _hudData.Banner == banner && _hudData.Feedback == _inputFeedback &&
                _hudData.Seat == side && _hudData.CanReconnect == reconnect &&
                _hudData.BlackName == blackName && _hudData.WhiteName == whiteName &&
                _hudData.BlackExpression == black && _hudData.WhiteExpression == white)
            {
                return;
            }
            _hudData.Frame = frame;
            _hudData.Seat = side;
            _hudData.BlackName = blackName;
            _hudData.WhiteName = whiteName;
            _hudData.BlackExpression = black;
            _hudData.WhiteExpression = white;
            _hudData.CanReconnect = reconnect;
            _hudData.Banner = banner;
            _hudData.Feedback = _inputFeedback;
            HudPanel.SetData(_hudData);
        }

        // 四张跳跃图依次为起跳、收膝、下落伸腿、落地准备。用同一份实际或预测高度判断阶段。
        private int SampleYayaJumpPose(int seat, int altitude)
        {
            if (altitude != _lastYayaAltitude[seat])
            {
                _yayaDescending[seat] = altitude < _lastYayaAltitude[seat];
                _lastYayaAltitude[seat] = altitude;
            }
            int midpoint = DuelConfig.JumpApexHeight / 2;
            if (_yayaDescending[seat])
            {
                return altitude <= midpoint ? 3 : 2;
            }
            return altitude < midpoint ? 0 : 1;
        }

        // 腿法的第一张和收势沿用原画 02 号，蓄力和接触使用 23 号。跟随实际换图，受击和倒地优先。
        private static int YayaExpression(int action, int health, int stun, int altitude, bool moving, DuelActorAnimator animator)
        {
            bool kicking = action is 1 or 5 or 6;
            bool relaxedKick = kicking && !animator.IsAttackFocusFrame;
            bool playful = action is 2 or 3 or 4 || relaxedKick || (moving && action == 0 && altitude == 0);
            return health == 0 ? 4 : stun > 0 ? 3 : playful ? 2 : action != 0 || altitude > 0 ? 1 : 0;
        }

        // 每次绘制前清空，预测失效或权威接管即停止预演。
        private int _previewPose;
        // 诊断文字每秒最多刷新四次。
        private int _networkSample = -1;
        // 复用两次刷新间的文字。
        private string _networkLine;
        // 对手显示游标独立于本机。连续运动最多落后三帧。
        private double _remoteCursor;
        // 远端显示余量只在新快照到达时更新，防止 12 ms 附近反复跳档。
        private int _remoteDelay;
        // 降低余量前要求连续四个稳定快照。
        private int _remoteStable;

        // 仅对地面连续位移做历史插值，受击、起跳、攻击、恢复或长追帧时立即对齐。
        private void PaintRemoteMotion(DuelPlayback display, DuelSnapshot view, PvpService service, ref Vector2 first, ref Vector2 second)
        {
            bool black = service.MySide == GoSide.White;
            if (_seenFrame != view.Frame)
            {
                int target = System.Math.Min(3, (int)(service.OpponentJitter / 12));
                if (target >= _remoteDelay || _remoteCursor > view.Frame)
                {
                    _remoteDelay = target;
                    _remoteStable = 0;
                }
                else if (++_remoteStable >= 4)
                {
                    _remoteDelay--;
                    _remoteStable = 0;
                }
            }
            // 近身优先保持可见距离和可命中距离相符，禁止拖着对手穿过本机。
            int gap = System.Math.Abs(view.FirstX - view.SecondX);
            int delay = gap <= 1600 ? 0 : gap <= 3600 ? System.Math.Min(1, _remoteDelay) : _remoteDelay;
            if (delay == 0 || view.Frame <= display.Baseline + delay || view.Frame - _remoteCursor > 5 ||
                _remoteCursor > view.Frame || view.FirstAction != 0 || view.SecondAction != 0 ||
                view.FirstStun != 0 || view.SecondStun != 0 || view.FirstY != 0 || view.SecondY != 0)
            {
                _remoteCursor = view.Frame;
                return;
            }
            double rate = System.Math.Max(.55, System.Math.Min(1.4, 1 + (view.Frame - delay - _remoteCursor) * .25));
            _remoteCursor = System.Math.Min(view.Frame, System.Math.Max(view.Frame - delay, _remoteCursor + Time.unscaledDeltaTime * rate * 1000 / DuelConfig.FrameMs));
            int start = (int)_remoteCursor;
            var left = display.Get(start);
            var right = display.Get(System.Math.Min(start + 1, view.Frame));
            if (right.FirstHit != 0 || right.SecondHit != 0 || right.FirstAction != 0 || right.SecondAction != 0 ||
                right.FirstStun != 0 || right.SecondStun != 0 || right.FirstY != 0 || right.SecondY != 0 ||
                left.FirstHit != 0 || left.SecondHit != 0 || left.FirstStun != 0 || left.SecondStun != 0 ||
                left.FirstY != 0 || left.SecondY != 0 || left.FirstAction != 0 || left.SecondAction != 0)
            {
                _remoteCursor = view.Frame;
                return;
            }
            float t = (float)(_remoteCursor - start);
            if (black)
            {
                first.x = Mathf.Lerp(left.FirstX, right.FirstX, t) * ArenaScale;
            }
            else
            {
                second.x = Mathf.Lerp(left.SecondX, right.SecondX, t) * ArenaScale;
            }
        }

        // 把预测修正限制在本机的绘制坐标。转向立即换姿态，收到不同结果时位置在很短时间内归位。
        private void PaintLocalMotion(PvpService service, int confirmedAction, ref Vector2 position, ref int move, ref int facing, ref int altitude)
        {
            float delta = Time.unscaledDeltaTime;
            bool predicting = service.TrySampleDuelMotion(delta, out DuelPredictedMotion predicted);
            if (predicting)
            {
                position = new Vector2(predicted.X * ArenaScale, predicted.Y * HeightScale);
                if (confirmedAction == 0)
                {
                    _previewPose = service.DuelPreviewAction;
                    move = predicted.Movement;
                    altitude = Mathf.RoundToInt(predicted.Y);
                    if (move != 0)
                    {
                        facing = move;
                    }
                }
            }

            if (_wasPredicting && (!predicting || _seenCorrection != predicted.CorrectionVersion))
            {
                // 用上一帧已经显示的位置起步，禁止把偏移喂回预测或权威副本。
                Vector2 difference = _lastLocalDrawn - position;
                service.ObserveDuelCorrection(difference.magnitude);
                _correctionOffset = difference.sqrMagnitude < CorrectionSnapDistance * CorrectionSnapDistance
                    ? difference
                    : Vector2.zero;
                _correctionRemaining = CorrectionSeconds;
            }
            _correctionRemaining = Mathf.Max(0, _correctionRemaining - delta);
            position += _correctionOffset * (_correctionRemaining / CorrectionSeconds);
            _lastLocalDrawn = position;
            _wasPredicting = predicting;
            _seenCorrection = predicted.CorrectionVersion;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            DuelSnapshot confirmed = service.DuelSnapshot;
            int confirmedHeight = service.MySide == GoSide.Black ? confirmed.FirstY : confirmed.SecondY;
            SawPredictedJumpForCheck |= predicting && confirmedHeight == 0 && predicted.Y > 0 && position.y > 0;
            SawConfirmedJumpForCheck |= confirmedHeight > 0;
#endif
        }

        /// <summary>帧内进度由人物、构图、声音和特效共享，追帧仍要从实际起手图或接触图开始。</summary>
        private float SkillFraction(int action, int age, float fraction, bool newFrame, bool networked)
        {
            if (action == 0)
            {
                return fraction;
            }
            if (networked)
            {
                return _networkActionFraction;
            }
            if (newFrame && (age == 0 || age == DuelConfig.ActionHitFrame(action)))
            {
                return 0;
            }
            return fraction;
        }

        /// <summary>追帧只补已确认的打击。起手只在当前仍可见时播放，爆点跟随实际显示坐标。</summary>
        private void PaintDuelEvents(DuelSnapshot view, DuelSnapshot previous, bool current, Vector2 first, Vector2 second, Vector2 phases)
        {
            CameraRig.ObserveBounds(view.FirstX, view.SecondX);
            if (current)
            {
                Effects.Observe(0, view.FirstAction, view.Frame - view.FirstAge, view.FirstFacing, first, view.FirstAge + phases.x);
                Effects.Observe(1, view.SecondAction, view.Frame - view.SecondAge, view.SecondFacing, second, view.SecondAge + phases.y);
            }
            if (view.FirstHit != 0 || view.SecondHit != 0)
            {
                BeginContact(view, previous, first, second, current);
            }
        }

        // 更新屏幕位置和镜像方向，只修改 RectTransform。
        private static void PaintActor(Image actor, Vector2 position, int facing)
        {
            var rect = actor.rectTransform;
            if (rect.anchoredPosition != position)
            {
                rect.anchoredPosition = position;
            }
            float x = facing < 0 ? -1 : 1;
            if (rect.localScale.x != x)
            {
                rect.localScale = new Vector3(x, 1, 1);
            }
        }

    }
}
