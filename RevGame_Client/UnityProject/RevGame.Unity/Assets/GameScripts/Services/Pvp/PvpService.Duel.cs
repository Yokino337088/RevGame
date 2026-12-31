using System;
using System.Collections.Generic;
using RevGame.Pvp.Duel;
using Revolution;
using UnityEngine;

namespace RevGame.Pvp
{
    // 围棋服务的决斗接线，负责接纳、收发、补帧与退出，伤害和移动由原生实例结算。
    public sealed partial class PvpService
    {
        // 对端已确认支持当前决斗指纹。旧客户端仍可围棋对弈。
        private bool _duelPeerCompatible;
        // 对端声明的开发资格独立于正式决斗协议。
        private bool _lanPeerAllowsTest;
        // 只有本机人机宿主或 LAN 黑方持有的封帧器。服务器模式由远端持有。
        private DuelAuthority _duelAuthority;
        // 本端显示副本，按收到的权威整帧重放并生成快照。
        private DuelCorePipe _duelPipe;
        // 收包和原生步进都在服务线程执行。窗口保留乱序与待追整帧，不设攒帧门槛。
        private readonly DuelFrameWindow _duelWindow = new DuelFrameWindow();
        // 每个连接代次有独立的抖动统计和追帧预算，正常心跳与只读补洞共用它。
        private DuelNetworkPacing _duelPacing = new DuelNetworkPacing();
        // 上次请求的缺段首帧，下一次轮转到后续缺口，正常输入仍优先补最早缺段。
        private int _lastRange;
        // 当前局成功提交的分段请求数。
        internal int DuelRangeRequests { get; private set; }
        // 换网计数只在原房恢复成功后递增。
        internal int DuelRouteChanges => _server?.RouteChanges ?? 0;
        // 在线换网中未要求双方重新就绪的次数。
        internal int DuelContinuousChanges => _server?.ContinuousChanges ?? 0;
        // 当前绑定的安卓传输类型，其他平台为负一。
        internal int DuelRouteKind => _server?.RouteKind ?? -1;
        // 当前服务器历史读链是否可用。
        internal bool DuelReaderOnline => _server?.ReaderOnline == true;
        // 仅统计成功返回的辅助历史回复。
        internal int DuelReaderReplies => _server?.ReaderReplies ?? 0;
        // 只允许同一进程的已加载决斗从完整原生状态恢复。
        private bool CanResumeDuel => _duelSceneReady && _duelPipe != null && DuelId.Length > 0 &&
            DuelError.Length == 0 && DuelSnapshot.Result == 0;
        // 服务器恢复阶段禁止发送新输入，先核对历史再恢复预测。
        private bool _duelRecovering;
        // 同一连接只允许一份恢复请求在途，避免晚到的旧游标重置序号。
        private bool _resumePending;
        // 断线后下一次自动握手的单调毫秒，零表示未安排。
        private long _duelRetryAt;
        // 每轮断线最多八次，恢复完成后清零，手动入口不受次数限制。
        private int _duelRetries;
        // 诊断只读当前恢复状态。
        internal bool DuelRecovering => _duelRecovering;
        // 本次中断已发起的自动连接次数。
        internal int DuelRetries => _duelRetries;
        // 主连接未断开、由战斗节点重启通知触发的恢复次数。
        internal int ServerRecoveries { get; private set; }
        // 联机采集和重发只认这条输入流。在线切网保留，普通重连换代后重建。
        internal DuelInputStream DuelInputs { get; private set; } = new DuelInputStream();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 开发态只读窗口指标，逻辑和表现的采样帧由各自的所有者报告。
        internal int DuelHighestSeenForCheck => _duelWindow.HighestSeen;
        // 接收和执行两个进度相减得到尚待执行的整帧数。
        internal int DuelReceivedForCheck => _duelWindow.ContiguousThrough;
        // 首个后面已有数据的缺口，无缺口时为零。
        internal int DuelMissingForCheck => _duelWindow.MissingFrame;
        // 诊断只读取当前代次的调度指标，不触发发送或消费。
        internal DuelNetworkPacing DuelPacingForCheck => _duelPacing;
        // 超窗包会从原游标重取，累计数可区分普通抖动和重复越界。
        internal int DuelOutsideWindowForCheck => _duelWindow.OutsideWindow;
#endif
        // 为场景保留一小段连续只读快照，画面时钟不会改变原生执行与上行补帧游标。
        internal DuelPlayback DuelDisplay { get; } = new DuelPlayback();
        // 独立原生预测沙盒，仅联机本机座位使用，结束决斗时释放。
        private DuelPrediction _duelPrediction;
        // 预测发生不可恢复的原生错误后，本局退回权威插值，避免每帧重复创建句柄。
        private bool _duelPredictionFailed;
        // 最近一次收到有效预测锚点的单调秒数，与 Unity TimeScale 无关。
        private double _duelPredictionAnchorAt;
        // 超过五个逻辑帧没有新锚点时暂停预测，避免弱网下停留在过期的虚拟位置。
        private double DuelPredictionStaleSeconds => (PredictionLead + 1) * DuelConfig.FrameMs / 1000.0;
        // RPC 往返包含服务器排队时间，采用平滑值和下行抖动，不改变固定步长。
        private int PredictionLead => Math.Min(NetworkLead, _duelPrediction?.RiskLimit ?? DuelPrediction.MaxLead);
        // 网络时间给出上限，近身与误差控制可以进一步缩短。
        private int NetworkLead => _server == null || _server.ExchangeMs <= 0 ? 4 :
            Math.Min(DuelPrediction.MaxLead, Math.Max(3, (int)Math.Ceiling((_server.ExchangeMs + 2 * _duelPacing.JitterMs) / DuelConfig.FrameMs) + 1));

        // 推送只在本局就绪后生效，恢复和历史追赶仍由分段请求控制。
        private void ReceiveDuelFrames(DuelReply reply, int gap, int lag)
        {
            // 选择性修复只携带已封口的历史，不更新输入水位或触发重新开局。
            if (reply.inputAckFrame == 0 && DuelBothReady && !_duelRecovering && _duelPipe != null &&
                reply.id == DuelId && reply.readyMask == 3 && DuelSnapshot.Result == 0)
            {
                AcceptDuelReply(reply);
                return;
            }
            if (!DuelBothReady || _duelRecovering || _duelPipe == null || reply.id != DuelId || reply.readyMask != 3 ||
                reply.inputAckFrame != reply.afterFrame + reply.frames.Length || reply.receivedSequence < reply.inputAckSequence ||
                reply.receivedSequence > DuelInputs.Last ||
                reply.inputAckFrame < DuelSnapshot.Frame || reply.inputAckFrame - DuelSnapshot.Frame > DuelAuthority.MaxBatch)
            {
                return;
            }
            long now = _clock.ElapsedMilliseconds;
            if (reply.inputAckFrame > _pushThrough)
            {
                _pushStreak = now - _pushAt <= 150 && reply.afterFrame <= _pushThrough ? _pushStreak + 1 : 1;
                _pushThrough = reply.inputAckFrame;
                _pushAt = now;
            }
            _commitMs = reply.commitMs;
            _sealGap = gap;
            _diskLag = lag;
            _pushCount++;
            DuelInputs.ObserveReceipt(reply.receivedSequence);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            TraceDuelCommandReceipt(reply, sealedReply: false);
#endif
            if (reply.inputAckFrame == DuelSnapshot.Frame)
            {
                // RPC 可能先交付了同一帧，此时只补充缺失的方向回执。
                _duelPrediction?.ConfirmDirection(reply, DuelSnapshot.Frame);
            }
            AcceptDuelReply(reply);
        }

        // 最近两次封帧的间隔。
        private int _sealGap;
        // 仅连续前进的推送可以开启轻回执，补洞或换链后要重新积累。
        private int _pushStreak;
        // 最近一次推送的权威上界。
        private int _pushThrough;
        // 推送超时后普通 RPC 自动恢复历史。
        private long _pushAt;
        // 服务端从封帧到可交付的等待时间。
        private int _commitMs;
        // 实际向服务器请求精简的次数。
        private int _thinRequests;
        // 下行两路中重复接收的帧字数。
        private long _repeatRows;
        // 以下数据由 GM 与自动化共同读取，重置只影响观测值。
        internal long DuplicateRows => _repeatRows;
        // 后台保护与持久化耗时，毫秒。
        internal long ButtonSaveMs => _lastSaveMs;
        // 服务器封帧到可交付的等待毫秒。
        internal int CommitDelayMs => _commitMs;
        // 位置误差控制提供的提前帧数上限。
        internal int PredictionRiskLimit => _duelPrediction?.RiskLimit ?? DuelPrediction.MaxLead;
        // 记录成功发起的精简请求数。
        internal int ThinRequests => _thinRequests;
        // 封帧时等待落盘的帧数。
        private int _diskLag;
        // 实际接收的新推送批数。
        private int _pushCount;
        // 预测路径消耗到上限的渲染样本数。
        private int _exhausted;
        // 统一按可预测的渲染采样计算占比，不把长断线算成正常预测。
        private int _predictionSamples;
        // 在线轮询次数用于区分窗口满载和高频输入。
        private int _networkSamples;
        // 记录满窗轮询次数，包含没有新按键的时刻。
        private int _fullSamples;
        // 当前连续历史最长停顿，单位毫秒。
        private long _longestSilence;
        // 收到权威帧后记录本机实际进入原生世界的招式数。
        private int _executedActions;
        // 单个渲染周期内追帧累计用时峰值。
        private double _peakDrainMs;
        // 同一画面的多个网络回调共用累计耗时。
        private long _drainTicks;
        // 区分渲染周期的编号。
        private int _drainUpdate;
        // 显示偏差使用擂台设计像素，不能写回模拟坐标。
        private float _peakCorrection;
        // 只在表现需要重新对齐时采样。
        internal void ObserveDuelCorrection(float distance)
        {
            _peakCorrection = Math.Max(_peakCorrection, distance);
        }
        // 本轮统计中触发位置纠正的初始次数。
        private int _correctionBase;
        // 仅用于开发工具读取，不修改预测路径。
        internal int LivePredictionLead => PredictionLead;
        // 已通过会话和房间校验的推送计数。
        internal int LivePushCount => _pushCount;
        // 只暴露本机动作姿态和远端平滑所需的抖动。
        internal int DuelPreviewAction => _duelPrediction?.PreviewAction ?? 0;
        // 远端只读显示延迟，不影响封帧。
        internal double OpponentJitter => _duelPacing.JitterMs;
        // HUD 循环显示短行，避免挤占血条。
        internal string NetworkLine(int page)
        {
            return (page % 3) switch
            {
                0 => $"{(_server?.Realtime?.Active == true ? (_server.LinkMode == 1 ? "双KCP" : "UDP") : "KCP")} {_server?.ExchangeMs ?? 0:F0}ms  抖动 {_duelPacing.JitterMs:F0}ms",
                1 => $"预测 {PredictionLead}帧  待确认 {DuelInputs.Pending}/16",
                _ => $"封帧 {_sealGap}ms  推送 {_pushCount}"
            };
        }
        // 可靠通道拒绝的操作次数。
        private int _sendBlocked;
        // 仅控制诊断显示，不改变发送和模拟。
        internal bool NetworkPanel;
        // 诊断只公开统计，不返回端点、授权、报文内容。
        internal string TransportStats => _server?.Realtime is { } live
            ? $"模式 {(_server.LinkMode == 1 ? "双KCP" : "UDP")} {(live.Active ? "已接管" : "主链兜底")} RTT {live.Rtt:F0}ms 冗余 {live.Copies} 实时包 {live.Packets} 乱序 {live.Reordered} 缺口 {live.Holes} 修复 {live.Repairs} 回退 {live.Fallbacks} 接管 {live.Activations}"
            : "单KCP";
        // 查看当前局的网络和预测状态。
        internal string NetworkStats => TransportStats + " " + _server?.KcpStats + $"  往返 {_server?.ExchangeMs ?? 0:F0}ms  抖动 {_duelPacing.JitterMs:F0}ms  按钮确认 {DuelInputs.AckMs}ms  帧 {DuelSnapshot.Frame}  预测上限 {PredictionLead}  修正 {Math.Max(0, (_duelPrediction?.MotionCorrections ?? 0) - _correctionBase)}  待确认 {DuelInputs.Pending}/16  满窗 {DuelInputs.FullCount}  拒发 {_sendBlocked}  丢弃 {DuelInputs.Dropped}  推送 {_pushCount}  封帧 {_sealGap}ms  待写 {_diskLag}帧  到帧P95/P99 {_duelPacing.GapPercentile(95)}/{_duelPacing.GapPercentile(99)}ms  预测耗尽 {_exhausted}  排队 {DuelInputs.QueueMs}ms" +
            $"  已发/已收/已封 {DuelInputs.Last}/{DuelInputs.ReceivedThrough}/{DuelInputs.Last - DuelInputs.Pending}  封帧招式 {_executedActions}  追帧峰值 {_peakDrainMs:F2}ms  最大纠偏 {_peakCorrection:F1}px" +
            $"  方向确认 {_duelPrediction?.DirectionAck ?? 0}  方向积压 {_duelPrediction?.DirectionCount ?? 0}  位置均差 {_duelPrediction?.MeanError ?? 0}  日志等待 {_commitMs}ms  轻回执 {_thinRequests}  重叠帧 {_repeatRows}  按钮持久化 {_lastSaveMs}ms" +
            $"  按键排队/确认P95 {DuelInputs.P95(false)}/{DuelInputs.P95(true)}ms  满窗采样 {_fullSamples}/{_networkSamples}  预测耗尽采样 {_exhausted}/{_predictionSamples}  最长停滞 {_longestSilence}ms";
        // 清理诊断计数，不触碰确认序号和排队的操作。
        internal void ResetNetworkStats()
        {
            _pushCount = _sendBlocked = _sealGap = _diskLag = 0;
            _repeatRows = _thinRequests = _commitMs = 0;
            DuelInputs.ResetStats();
            _duelPacing.ResetSamples();
            _exhausted = _executedActions = 0;
            _predictionSamples = _networkSamples = _fullSamples = 0;
            _longestSilence = 0;
            _drainTicks = 0;
            _peakDrainMs = 0;
            _peakCorrection = 0;
            _correctionBase = _duelPrediction?.MotionCorrections ?? 0;
        }
        // 本端已连续执行的最后一个整帧输入字，用于为预测提供双方最近确认的方向。
        private int _duelLastPacked;
        // 本端独立决斗场景是否真正加载完成。
        private bool _duelSceneReady;
        // 只有本地人机调用。状态跟随本局的权威快照，退出时复位。
        private readonly DuelComputerBrain _duelComputer = new DuelComputerBrain();
        // 来自权威方的就绪位，不用本端加载状态推测对手就绪。
        private int _duelReadyMask;
        // 尚未装入下一帧的按键招式编号，0 表示未排队。
        private int _duelQueuedAction;
        // 从按键时已确认的快照向后最多保留四个可执行帧。卡顿时逻辑帧不走，缓冲也不老化。
        private const int DuelAttackBufferFrames = 4;
        // 本机人机遇到硬直或出招恢复时，最多保留一次动作 800 毫秒。
        private const int LocalMaxInputBufferFrames = 16;
        // 允许带上该招式的最后一个逻辑帧号，包含该帧。
        private int _duelActionLastFrame;
        // 本机跳跃等待落地或招式结束的最后一个合法逻辑帧。
        private int _duelJumpLastFrame;
        // 最近一帧表现层采样到的方向，1 左、2 右、0 无。
        private int _duelDirection;
        // 锁存两次网络采样之间的跳跃点按，打包后清除。
        private bool _duelQueuedJump;
        // 已经锁定的一席意图。同一帧重试用完全相同的值。
        private int _duelIntent;
        // 当前锁定意图所属帧号，消费新帧后才换下一份。
        private int _duelIntentFrame;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 开发验收读取待发送输入、最近锁定的招式及过期帧，区分缓冲丢失与封帧失败。
        internal int DuelQueuedAttackForCheck => DuelUsesTechnique ? _duelCommands.HeadAction : _duelQueuedAction;
        /// <summary>沿用决斗意图作为当前决斗上次意图适用检查，从同一处读取该值。</summary>
        internal int DuelLastIntentForCheck => _duelIntent;
        /// <summary>读取当前决斗上次攻击意图帧适用检查，由所属对象在状态变化时更新。</summary>
        internal int DuelLastAttackIntentFrameForCheck { get; private set; }
        /// <summary>读取当前决斗上次攻击意图适用检查，由所属对象在状态变化时更新。</summary>
        internal int DuelLastAttackIntentForCheck { get; private set; }
        /// <summary>读取当前决斗攻击已到期时刻帧适用检查，由所属对象在状态变化时更新。</summary>
        internal int DuelAttackExpiredAtFrameForCheck { get; private set; }
        // 当前人机决斗的暂停开关，随本局释放。暂停后电脑在新帧提交空输入。
        internal bool DuelComputerAiPaused { get; private set; }
        // 最近一帧已确认的白方六位输入，0 表示没有方向、招式或跳跃。
        internal int DuelComputerInputForCheck => (_duelLastPacked >> DuelCorePipe.InputBits) & DuelCorePipe.InputMask;
#endif
        // 下次轮询的本地单调秒数，和原生逻辑帧号独立。
        private double _duelNextSend;
        // 对账重试最短间隔，单位为本地单调秒数。采样频率由逻辑帧配置决定。
        private const double DuelHashRetrySeconds = .5;
        // 允许积压样本先对账，再确认终局。到期后停止终局查询，保留已收到的共同上界。
        private const double DuelTerminalHashTimeoutSeconds = 20;
        // 按已执行帧顺序保存待确认指纹，收到权威确认才移除队首。
        private readonly Queue<(int Frame, int Hash)> _duelHashPending = new Queue<(int, int)>();
        // 最早允许送下一份样本的单调秒数，避免每个方向包附上同一个样本。
        private double _duelHashNextSend;
        // 终局后低频对账的单调秒数截止时间，随本局待发样本积压长度计算。
        private double _duelTerminalHashUntil;
        // 两个客户端都已与同一权威帧指纹核对的最新帧。
        public int DuelHashMatchedFrame { get; private set; }
        // 权威报告的首次分歧帧，0 表示双方尚未发现分歧。
        public int DuelHashMismatchFrame { get; private set; }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 当前客户端收到的不同样本确认总数，测试用来发现重复扣队列或漏报。
        internal int DuelHashSamplesAcknowledgedForCheck { get; private set; }
        // 验收只篡改指定帧的上行样本，原生世界与现场快照仍原样运行。
        internal int DuelHashCorruptFrameForCheck { get; set; }
        // 仅拥有封帧器的一端有此统计。座位按棋局约定的 1/2 传入。
        internal int DuelHashReportsForCheck(int side) => _duelAuthority?.HashReportsForCheck(side) ?? 0;
#endif
        // 挑战请求冷却截止的本地秒数，抑制连点。
        private double _duelChallengeUntil;
        // 当前决斗标识。空串表示仍在围棋或已经退场。
        public string DuelId { get; private set; } = "";
        /// <summary>断线重建可能沿用决斗号，销毁旧副本时额外递增本机代次。</summary>
        internal int DuelGeneration { get; private set; }
        // 切场、插件或指纹错误，场景 HUD 可直接展示。
        public string DuelError { get; private set; } = "";
        // 本端最近已执行的快照；未创建副本时返回空值。
        public DuelSnapshot DuelSnapshot => _duelPipe?.Snapshot ?? default;
        // 最近一次执行前的快照，供画面判断真实移动方向。补帧后也保留与当前帧相邻的样本。
        public DuelSnapshot DuelPreviousSnapshot { get; private set; }
        // 权威掩码中的黑白两位都已就绪才为真。
        public bool DuelBothReady => _duelReadyMask == 3;
        // 已有服务器传输且没有在处理其它连接操作时，允许发起重连。
        public bool DuelReconnectAvailable => _server != null && !_server.Busy;

        /// <summary>本席须持有第 50 手的劣势资格，且棋局未冻结、未重连、未进入复盘。</summary>
        public bool CanChallengeDuel
        {
            get
            {
                if (DuelId.Length != 0 || Core == null || _awaiting || _leaving || ReplayStep >= 0 || _needsServerSync || _syncMoves != null ||
                    (!IsComputerGame && (Mode == PvpConnectionMode.Local || !Connected || !_duelPeerCompatible)))
                {
                    return false;
                }
                return DuelEligibility.CanChallenge(Core, MySide);
            }
        }

        // 测试按钮只在开发客户端编译。正式 LAN 客端也据此拒绝测试启动通知。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (REV_AUTOMATION && !UNITY_WEBGL)
        private const bool DuelTestEnabled = true;
#else
        private const bool DuelTestEnabled = false;
#endif

        // 测试跳过劣势门槛，仍需要已入局、有效座位、同步完成且双方协议兼容。
        internal bool CanTestDuel => DuelTestEnabled && Mode != PvpConnectionMode.Local && CanAct &&
            (Mode != PvpConnectionMode.Lan || _lanPeerAllowsTest) &&
            _duelPeerCompatible && (MySide == GoSide.Black || MySide == GoSide.White) && Core.Phase == GoPhase.Playing;

        /// <summary>经共享规则与连接门禁提交强制决斗意图，权威席位批准后两端同时进入原选角流程。</summary>
        public bool ChallengeDuel()
        {
            return RequestDuel(DuelAuthority.Challenge);
        }

        // 明确标记为开发测试，服务端与局域网宿主仍要重新校验。
        internal bool TestDuel()
        {
            return RequestDuel(DuelAuthority.TestChallenge);
        }

        /// <summary>按当前连接模式向房间权威提交意图，返回是否接单。测试与正式动作各自校验。</summary>
        private bool RequestDuel(int operation)
        {
            bool allowed = operation == DuelAuthority.TestChallenge ? CanTestDuel : CanChallengeDuel;
            if (!allowed || _clock.Elapsed.TotalSeconds < _duelChallengeUntil)
            {
                return false;
            }
            _duelChallengeUntil = _clock.Elapsed.TotalSeconds + 1;
            if (Mode == PvpConnectionMode.Server)
            {
                return _server.ExchangeDuel(DuelRequestFor(operation), AcceptDuelReply);
            }
            if (Mode == PvpConnectionMode.Lan && MySide == GoSide.White)
            {
                return SendLan(new PvpLanMessage { type = "duel-challenge", name = Core.StateHash.ToString(),
                    duelRequest = DuelRequestFor(operation) });
            }
            return OpenOwnedDuel(Mode == PvpConnectionMode.Lan, operation);
        }

        // 为权威位创建封帧器，必要时通知 LAN 对端；创建失败后报告错误。
        private bool OpenOwnedDuel(bool notifyPeer, int operation)
        {
            string id = Guid.NewGuid().ToString("N");
            try
            {
                int computerSide = !notifyPeer && IsComputerGame ? 3 - (int)MySide : 0;
                _duelAuthority = new DuelAuthority(id, networked: notifyPeer, now: _clock.ElapsedMilliseconds, computerSide: computerSide);
                ActivateDuel(id);
                if (DuelId != id)
                {
                    _duelAuthority.Dispose();
                    _duelAuthority = null;
                    return false;
                }
                if (notifyPeer)
                {
                    // 发包失败时撤回本地决斗，避免只有宿主进入选角。
                    if (!SendLan(new PvpLanMessage { type = "duel-start", name = id, rules = Core.StateHash.ToString(),
                        duelRequest = DuelRequestFor(operation) }))
                    {
                        ResetDuel();
                        return false;
                    }
                }
                return true;
            }
            catch (Exception error)
            {
                DuelError = error.Message;
                Status = "决斗启动失败：" + error.Message;
                Revision++;
                return false;
            }
        }

        /// <summary>创建本端副本并冻结本次控制方案。重复通知或热重连维持已创建的状态。</summary>
        private void ActivateDuel(string id)
        {
            if (string.IsNullOrEmpty(id) || DuelId.Length != 0)
            {
                return;
            }
            try
            {
                _duelPipe = new DuelCorePipe(id);
                DuelDisplay.Record(_duelPipe.Snapshot);
                DuelId = id;
                OpenDuelCommandInput();
                _prepStageStarted = _clock.ElapsedMilliseconds;
                CancelAgent();
                CancelHint();
                _pendingSequence = 0;
                _awaiting = false;
                DuelError = "";
                Revision++;
            }
            catch (Exception error)
            {
                DuelError = error.Message;
                Status = "决斗内核加载失败：" + error.Message;
                Revision++;
            }
        }

        // 场景加载成功后登记本端就绪，后续 Poll 才会发送 Ready。
        public void MarkDuelSceneReady()
        {
            _duelSceneReady = DuelId.Length != 0 && DuelPrep?.phase == DuelPrepPhase.Released;
        }

        /// <summary>更新移动电平，并兼容直接提供线路攻击槽的调用者。权威推进时才执行。</summary>
        public void SetDuelInput(int direction, int action, bool jump = false)
        {
            if (DuelUsesTechnique)
            {
                SetTechniqueDuelInput(DuelSnapshot, direction, action, jump);
                return;
            }
            if (Mode != PvpConnectionMode.Local && !Connected)
            {
                if (Mode != PvpConnectionMode.Server || !CanResumeDuel)
                {
                    ClearDuelUnsealedInput();
                }
                return;
            }
            _duelDirection = direction < 0 ? 1 : direction > 0 ? 2 : 0;
            DuelSnapshot snapshot = DuelSnapshot;
            if (!DuelBothReady || snapshot.Result != 0)
            {
                return;
            }
            if (Mode != PvpConnectionMode.Local)
            {
                int buttons = (jump ? DuelCorePipe.Jump : 0) |
                    (action >= 1 && action <= DuelCorePipe.MaxActionInput ? action << 2 : 0);
                if (buttons != 0)
                {
                    EnqueueButton(buttons);
                }
                return;
            }
            if (jump)
            {
                BufferLocalDuelJump(snapshot);
            }
            if (action >= 1 && action <= DuelCorePipe.MaxActionInput)
            {
                _duelQueuedAction = action;
                _duelActionLastFrame = snapshot.Frame + DuelBufferFrames(snapshot, false);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                DuelAttackExpiredAtFrameForCheck = 0;
#endif
            }
        }

        /// <summary>经典和技巧共用本机跳跃的落地缓冲。触点可早于原生允许起跳的时刻。</summary>
        private void BufferLocalDuelJump(DuelSnapshot snapshot)
        {
            _duelQueuedJump = true;
            _duelJumpLastFrame = snapshot.Frame + DuelBufferFrames(snapshot, true);
        }

        // 按键记录由本机服务持有，只为暂时不可用的动作延长单个缓存槽。
        private int DuelBufferFrames(DuelSnapshot snapshot, bool jump)
        {
            if (Mode != PvpConnectionMode.Local)
            {
                return DuelAttackBufferFrames;
            }
            bool black = MySide == GoSide.Black;
            if (jump && (black ? snapshot.FirstY : snapshot.SecondY) > 0)
            {
                return LocalMaxInputBufferFrames;
            }
            int active = black ? snapshot.FirstAction : snapshot.SecondAction;
            int age = black ? snapshot.FirstAge : snapshot.SecondAge;
            int stun = black ? snapshot.FirstStun : snapshot.SecondStun;
            int recovery = active == 0 ? 0 : DuelConfig.ActionDuration(active) - age + 1;
            return Math.Max(DuelAttackBufferFrames, Math.Min(LocalMaxInputBufferFrames, Math.Max(stun, recovery) + 1));
        }

        /// <summary>失焦、掉线或退出时清未编号、未锁存的输入。已上行的编号仍由权威处理。</summary>
        internal void ClearDuelUnsealedInput(DuelCommandReason reason = DuelCommandReason.ControlsCleared)
        {
            InvalidateDuelCommands(reason, releaseControls: true, clearLocalAttacks: true);
            DuelInputs.ClearButtons();
            _duelDirection = 0;
            _duelQueuedAction = 0;
            _duelQueuedJump = false;
            _duelActionLastFrame = 0;
            _duelJumpLastFrame = 0;
            if (DuelUsesTechnique)
            {
                _duelPrediction?.PauseMotion();
            }
            else
            {
                _duelPrediction?.Suspend();
            }
        }

        // 由场景在绘制前读取预测运动。失去有效锚点时返回 false，画面直接退回权威播放。
        internal bool TrySampleDuelMotion(float deltaSeconds, out DuelPredictedMotion motion)
        {
            motion = default;
            if (_duelPrediction == null || !Connected || !DuelBothReady || DuelSnapshot.Result != 0 ||
                DuelError.Length != 0 || _duelPrediction.AnchorFrame == 0 || _duelPrediction.HeldByHit)
            {
                return false;
            }
            if (_duelWindow.HighestSeen > DuelSnapshot.Frame || _duelWindow.MoreHistory ||
                _clock.Elapsed.TotalSeconds - _duelPredictionAnchorAt > DuelPredictionStaleSeconds)
            {
                _duelPrediction.PauseMotion();
                return false;
            }
            try
            {
#if UNITY_5_3_OR_NEWER && (UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME))
                // 预测重建属于显示准备，不能与权威补帧混在一起计时。
                using var motionBudget = RevFrameBudget.Measure(RevFramePhase.RenderPreparation, "RevGame.Duel.PredictedMotion");
#endif
                _duelPrediction.SetLead(PredictionLead);
                bool available = _duelPrediction.TrySample(_duelDirection | DuelInputs.Peek(_clock.ElapsedMilliseconds), deltaSeconds, out motion);
                if (available)
                {
                    _predictionSamples++;
                }
                if (available && _duelPrediction.Exhausted)
                {
                    _exhausted++;
                }
                return available;
            }
            catch (Exception error)
            {
                DisableDuelPrediction(error);
                return false;
            }
        }

        // 触控回调立即保留点按，方向仍由 Update 采样，避免同一画面多次按下互相覆盖。
        internal void QueueNetworkPress(int action)
        {
            if (Mode != PvpConnectionMode.Local && Connected && DuelBothReady && DuelSnapshot.Result == 0 &&
                action >= 0 && action <= DuelCorePipe.MaxActionInput)
            {
                EnqueueButton(action == 0 ? DuelCorePipe.Jump : action << 2);
            }
        }

        // 下一帧若会结束恢复期，就允许带上缓存的攻击意图。是否成功出招仍由原生内核决定。
        private int TakeDuelAction(int nextFrame)
        {
            if (_duelQueuedAction == 0)
            {
                return 0;
            }
            if (nextFrame > _duelActionLastFrame)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                DuelAttackExpiredAtFrameForCheck = nextFrame;
#endif
                _duelQueuedAction = 0;
                return 0;
            }
            DuelSnapshot snapshot = DuelSnapshot;
            bool black = MySide == GoSide.Black;
            if (!snapshot.CanTakeAction(black, _duelQueuedAction))
            {
                return 0;
            }
            int queued = _duelQueuedAction;
            _duelQueuedAction = 0;
            return queued;
        }

        // 本地跳跃在空中或受击时等待合法窗口，过期和成功消费都会清除。
        private bool TakeLocalDuelJump(DuelSnapshot snapshot, int nextFrame)
        {
            if (!_duelQueuedJump)
            {
                return false;
            }
            if (nextFrame > _duelJumpLastFrame)
            {
                _duelQueuedJump = false;
                return false;
            }
            bool black = MySide == GoSide.Black;
            bool grounded = black
                ? snapshot.FirstY == 0 && snapshot.FirstAction == 0 && snapshot.FirstStun == 0
                : snapshot.SecondY == 0 && snapshot.SecondAction == 0 && snapshot.SecondStun == 0;
            _duelQueuedJump = !grounded;
            return grounded;
        }

        // 记录可展示的决斗失败原因，使轮询停止。
        public void SetDuelError(string error)
        {
            DuelError = error;
        }

        // 联机优先续取已连续持有的历史，绝不越过缺口。输入序号和已执行指纹独立传送。
        private DuelRequest DuelRequestFor(int operation)
        {
            return new DuelRequest { operation = operation,
                fingerprint = Mode == PvpConnectionMode.Local ? DuelConfig.Fingerprint : DuelAuthority.NetworkFingerprint,
                afterFrame = Mode == PvpConnectionMode.Local ? DuelSnapshot.Frame : _duelWindow.RequestAfter(DuelSnapshot.Frame) };
        }

        /// <summary>由 PvP 业务宿主每帧轮询。联机独立取帧，本机在当前目标帧首次锁存后才尝试封口。</summary>
        private void PollDuel()
        {
            if (!_duelSceneReady)
            {
                // 新进程先拿冻结阵容，禁止普通准备消息在原生复算开始前抢先读历史。
                if (_coldPending)
                {
                    if (!_resumePending && Connected && _server != null)
                    {
                        _resumePending = true;
                        if (!_server.ExchangeDuel(DuelRequestFor(_coldFallback ? DuelAuthority.ColdStart : DuelAuthority.SnapshotStart), AcceptColdDuel))
                        {
                            _resumePending = false;
                        }
                    }
                    return;
                }
                if (!_duelRecovering)
                {
                    PollDuelPreparation();
                }
                return;
            }
            if (Mode != PvpConnectionMode.Local)
            {
                PollNetworkDuel();
                return;
            }
            DuelSnapshot snapshot = DuelSnapshot;
            long now = _clock.ElapsedMilliseconds;
            if (!IsComputerGame || DuelError.Length != 0 || snapshot.Result != 0 ||
                _duelAuthority == null || !_duelAuthority.LocalFrameDue(now))
            {
                return;
            }
            if (!DuelBothReady)
            {
                var ready = DuelRequestFor(DuelAuthority.Ready);
                _duelAuthority.Exchange(2, ready, now);
                AcceptDuelReply(_duelAuthority.Exchange((int)MySide, ready, now));
                return;
            }
            // 本机已同时拥有两个座位的输入，直接交完整帧，免去每帧创建网络请求、回执和补帧数组。
            int next = snapshot.Frame + 1;
            LatchLocalDuelIntent(snapshot, next);
            try
            {
                if (_duelAuthority.TrySealLocalFrame(_duelIntent, ComputerDuelInput(), now, out int packed))
                {
                    AcceptDuelFrame(next, packed);
                    if (DuelSnapshot.Result != 0)
                    {
                        if (DuelSnapshot.Hash != _duelAuthority.Snapshot.Hash || DuelSnapshot.Result != _duelAuthority.Snapshot.Result)
                        {
                            SetDuelError("决斗同帧指纹不一致。");
                        }
                        else
                        {
                            MarkReplayTerminal();
                        }
                    }
                }
            }
            catch (Exception error)
            {
                SetDuelError(error.Message);
            }
        }

        /// <summary>恢复前清技巧物理输入与旧链乱序槽。已编号重发、世界、录像和指纹队列保留原进度。</summary>
        private void BeginDuelRecovery()
        {
            InterruptDuelCommandsForRecovery();
            _duelRecovering = true;
            _resumePending = false;
            _archivePending = false;
            _duelReadyMask = 0;
            _duelRetryAt = 0;
            _duelNextSend = 0;
            _duelWindow.Reset(DuelSnapshot.Frame);
            _duelPrediction?.PauseMotion();
        }

        // 等本批全部执行完再报新指纹。空回复只有在本席就绪后才能结束恢复。
        private void PollDuelRecovery()
        {
            if (_resumePending || _server == null || _duelWindow.ContiguousThrough != DuelSnapshot.Frame)
            {
                return;
            }
            var request = DuelRequestFor(DuelAuthority.Resume);
            // 只有通过全部增量校验的首次恢复才携带快照确认，普通重连仍为零。
            request.hashFrame = _snapshotAck;
            request.hash = DuelSnapshot.Frame == 0 ? 0 : DuelSnapshot.Hash;
            request.inputFrame = DuelInputs.Last;
            request.input = DuelInputs.Last - DuelInputs.Pending;
            _resumePending = true;
            if (!_server.ExchangeDuel(request, AcceptDuelRecovery))
            {
                _resumePending = false;
            }
        }

        // 正式传输已经按连接代次过滤。错误、错局和无进展都不能放行旧按钮。
        private void AcceptDuelRecovery(DuelReply reply)
        {
            _resumePending = false;
            if (!_duelRecovering)
            {
                return;
            }
            if (reply == null)
            {
                SetDuelError("决斗恢复未收到有效回执。");
                return;
            }
            if (reply.id == DuelId && reply.hashMismatchFrame > 0)
            {
                ObserveDuelHashReceipt(reply, true);
                return;
            }
            if (!string.IsNullOrEmpty(reply.error) || reply.id != DuelId || reply.afterFrame != DuelSnapshot.Frame ||
                reply.frames == null || (reply.frames.Length == 0 && (reply.readyMask & (1 << ((int)MySide - 1))) == 0))
            {
                SetDuelError(string.IsNullOrEmpty(reply.error) ? "决斗恢复回执与本局进度不一致。" : reply.error);
                return;
            }
            _snapshotAck = 0;
            ApplyDuelReply(reply);
            if (DuelError.Length == 0 && (reply.readyMask & (1 << ((int)MySide - 1))) != 0)
            {
                _duelRecovering = false;
                _duelRetries = 0;
                _duelNextSend = 0;
            }
        }

        // 先续跑已收齐的整帧，再按独立时钟送方向和点按。预算用尽不阻塞本机封帧和上行。
        private void PollNetworkDuel()
        {
            if (!Connected && Mode == PvpConnectionMode.Server && CanResumeDuel && _duelRetryAt > 0 &&
                _clock.ElapsedMilliseconds >= _duelRetryAt && _duelRetries < 8 && !ServerHandshakePending &&
                !string.IsNullOrEmpty(_resumeToken))
            {
                _duelRetries++;
                StartServer(Endpoint, Nickname);
                return;
            }
            if (!_duelSceneReady || !Connected || DuelError.Length != 0)
            {
                return;
            }
            // 上轮可能已经收齐整批但用尽了执行预算。即便没有新回包也必须继续消费。
            if (_duelWindow.ContiguousThrough > DuelSnapshot.Frame)
            {
                DrainDuelWindow(null);
                if (DuelError.Length != 0)
                {
                    return;
                }
            }
            if (_duelRecovering)
            {
                PollDuelRecovery();
                return;
            }
            long now = _clock.ElapsedMilliseconds;
            if (DuelBothReady && DuelSnapshot.Result == 0)
            {
                _duelPacing.Observe(now, _duelWindow.ContiguousThrough);
            }
            _duelAuthority?.AdvanceNetwork(now);
            double seconds = _clock.Elapsed.TotalSeconds;
            // 房主可能在两次上行采样之间完成封帧。立即读取本机已封历史，不为显示再等一次发包。
            if (_duelAuthority != null && seconds < _duelNextSend && _duelAuthority.Frame > _duelWindow.ContiguousThrough)
            {
                AcceptDuelReply(_duelAuthority.Exchange((int)MySide, DuelRequestFor(DuelAuthority.Read), now));
                return;
            }
            DuelSnapshot snapshot = DuelSnapshot;
            bool finished = snapshot.Result != 0;
            // 不占用掉线补洞、输入和换网的通道。录像分段从不回写战斗窗口。
            if (_archiveEnd > 0 && DuelBothReady && (finished || !_duelPacing.Blocked) && _duelWindow.HighestSeen == snapshot.Frame)
            {
                PollArchivePrefix(now);
            }
            bool repair = !finished && DuelBothReady && _duelAuthority == null &&
                (_duelWindow.MissingFrame != 0 || _duelWindow.MoreHistory);
            // 跨网络不能沿用旧 UDP 地址。候选完成只读验证后重新握手，并从已执行帧继续。
            if (_server != null && Mode == PvpConnectionMode.Server)
            {
                if (_server.SwitchingRoute)
                {
                    return;
                }
                if (DuelBothReady && !finished && _server.PollRoute(_duelPacing.Blocked, snapshot.Frame))
                {
                    _archivePending = false;
                    // 交接清除技巧局尚未编号的输入，编号和权威进度跟随原连接交接。
                    InterruptDuelCommandsForRecovery();
                    _duelNextSend = 0;
                    _duelPrediction?.PauseMotion();
                    return;
                }
                if (_server.RequireRouteReady)
                {
                    _server.RequireRouteReady = false;
                    BeginDuelRecovery();
                    return;
                }
            }
            // 主链独占输入与对账。辅助通道仅在缺口或阻塞期间启动，同一窗口对双路回包去重。
            if (Mode == PvpConnectionMode.Server && DuelBothReady && _server != null &&
                _server.PollReader(_duelPacing.Blocked || _duelWindow.MissingFrame != 0, finished))
            {
                var read = DuelRequestFor(DuelAuthority.ReadRange);
                read.input = DuelAuthority.MaxBatch;
                if (_duelWindow.SelectRange(read, _lastRange))
                {
                    _lastRange = read.afterFrame + 1;
                }
                _server.FetchRange(read, AcceptDuelReply);
                DuelRangeRequests++;
            }
            // 满窗时只重发原序号。未送的新按钮留在队首，等回执腾出位置。
            if (!finished && DuelBothReady)
            {
                _networkSamples++;
                _longestSilence = Math.Max(_longestSilence, _duelPacing.SilenceMs);
                if (DuelInputs.Pending >= DuelInputStream.Width)
                {
                    _fullSamples++;
                }
            }
            int sampled = _duelDirection | DuelInputs.Peek(now);
            if (!finished && DuelBothReady && !PrepareButton(sampled))
            {
                sampled &= 3;
            }
            bool early = seconds < _duelNextSend && !finished && DuelBothReady && (_server != null || DuelInputs.Pending < DuelInputStream.LegacyWidth) &&
                _duelPacing.CanSendEarly(now, sampled);
            bool extraRead = !early && seconds < _duelNextSend && repair && _duelPacing.NeedsRead(_duelWindow, snapshot.Frame, now) &&
                (Mode == PvpConnectionMode.Server ? _server?.CanPrefetchDuel == true : Lan?.CanPrefetchDuel == true);
            if ((seconds < _duelNextSend && !extraRead && !early) || (finished &&
                (DuelHashMatchedFrame >= snapshot.Frame || seconds >= _duelTerminalHashUntil)))
            {
                return;
            }

            // 到期的普通输入自带补帧游标。只有两次正常发送之间才额外发只读请求。
            int operation = finished || extraRead ? DuelAuthority.Read : DuelBothReady ? DuelAuthority.Input : DuelAuthority.Ready;
            int input = 0;
            if (operation == DuelAuthority.Input)
            {
                if (DuelInputs.Last == int.MaxValue - 1)
                {
                    SetDuelError("本次连接的决斗输入序号已耗尽。");
                    return;
                }
                input = sampled;
                if (_duelAuthority == null && (!repair || !_duelPacing.NeedsRead(_duelWindow, snapshot.Frame, now)) &&
                    _duelPacing.DeferHeartbeat(now, input))
                {
                    return;
                }
            }
            var request = DuelRequestFor(operation);
            if (operation == DuelAuthority.Input)
            {
                if (_server != null)
                {
                    request.pushHealthy = _pushStreak >= 3 && now - _pushAt < 150 && !repair &&
                        !_duelPacing.Blocked && _duelWindow.HighestSeen == _duelWindow.ContiguousThrough;
                    DuelInputs.PrepareLive(request, input, now);
                    input &= ~3;
                }
                else
                {
                    DuelInputs.Prepare(request, input, now);
                }
            }
            if (!extraRead)
            {
                AttachDuelHashSample(request, seconds);
            }
            // 普通输入顺带补最早的洞，只读请求按段轮换，避免在两段之间重复传送已收到的历史。
            _server?.Realtime?.Observe(_duelWindow.ContiguousThrough, _duelWindow.SelectiveMask);
            bool keepLive = operation == DuelAuthority.Input && request.hashFrame == 0 && _server?.Realtime?.Active == true;
            bool segment = repair && !keepLive && _duelWindow.SelectRange(request, extraRead ? _lastRange : 0);
            bool sent;
            if (Mode == PvpConnectionMode.Server)
            {
                sent = _server != null && _server.ExchangeDuel(request, AcceptDuelReply);
            }
            else if (_duelAuthority == null)
            {
                sent = SendLan(new PvpLanMessage { type = "duel-input", name = DuelId, duelRequest = request });
            }
            else
            {
                AcceptDuelReply(_duelAuthority.Exchange((int)MySide, request, now));
                sent = true;
            }
            if (!sent)
            {
                _sendBlocked++;
                // 可靠通道暂时没有空间时仍保留点按和待送样本，下一次轮询可继续送。
                return;
            }
            if (segment)
            {
                DuelRangeRequests++;
                if (extraRead)
                {
                    _lastRange = request.afterFrame + 1;
                }
            }
            if (request.motionStamp > 0)
            {
                _duelPrediction?.RecordDirection(request.motionStamp);
                if (request.pushHealthy && request.hashFrame == 0)
                {
                    _thinRequests++;
                }
            }
            _duelPacing.Sent(request, now, extraRead, repair);
            if (extraRead)
            {
                return;
            }
            double interval = finished ? DuelHashRetrySeconds : DuelConfig.FrameMs / 1000.0;
            // 保留正常采样相位。跨过一个以上周期时，从现在重新计时，避免短时间补发旧方向。
            if (early)
            {
                _duelPacing.MarkEarly(now, (sampled & ~3) != 0);
                _duelNextSend = seconds + interval;
            }
            else
            {
                _duelNextSend = _duelNextSend + interval > seconds ? _duelNextSend + interval : seconds + interval;
            }
            if (request.hashFrame > 0)
            {
                _duelHashNextSend = seconds + DuelHashRetrySeconds;
            }
            // 重发只修复网络历史，不能再向预测世界注入一次相同的跳跃或招式。
            if (operation == DuelAuthority.Input && DuelInputs.Commit(request.inputFrame, input, now))
            {
                _duelPrediction?.RecordSent(request.inputFrame, input);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                if (DuelUsesTechnique && (input & ~3) != 0)
                {
                    RecordDuelCommand(new DuelCommandRecord { Stage = DuelCommandStage.Committed, Frame = DuelSnapshot.Frame,
                        Input = input, InputSequence = request.inputFrame });
                }
#endif
            }
        }

        // 始终重发最早未确认的样本。普通输入包不携带已经确认的样本。
        private void AttachDuelHashSample(DuelRequest request, double seconds)
        {
            if (_duelHashPending.Count == 0 || seconds < _duelHashNextSend)
            {
                return;
            }
            var sample = _duelHashPending.Peek();
            request.hashFrame = sample.Frame;
            request.hash = sample.Hash;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (sample.Frame == DuelHashCorruptFrameForCheck)
            {
                request.hash ^= 1;
            }
#endif
        }

        // 在消费每条完整帧时取样。补帧一包包含多个采样点时，按顺序保留每一个。
        private void RecordDuelHashSample(DuelSnapshot before)
        {
            DuelSnapshot frame = DuelSnapshot;
            if (Mode == PvpConnectionMode.Local || before.Result != 0 ||
                (frame.Frame % DuelConfig.HashSampleFrames != 0 && frame.Result == 0))
            {
                return;
            }
            _duelHashPending.Enqueue((frame.Frame, frame.Hash));
            if (frame.Result != 0)
            {
                // 无时限决斗可能积压更多样本，按当前队列长度预留低频补送时间。
                double wait = Math.Max(DuelTerminalHashTimeoutSeconds, _duelHashPending.Count * DuelHashRetrySeconds + 5);
                _duelTerminalHashUntil = _clock.Elapsed.TotalSeconds + wait;
            }
        }

        // 回包属于当前对局才消费。P2P 宿主也观察转发给客端的共同结论，但不能替自己确认样本。
        private void ObserveDuelHashReceipt(DuelReply reply, bool localAcknowledgement)
        {
            if (reply.id != DuelId)
            {
                return;
            }
            if (reply.hashMismatchFrame > 0)
            {
                DuelHashMismatchFrame = reply.hashMismatchFrame;
                DuelError = "决斗在第 " + DuelHashMismatchFrame + " 帧的指纹不一致。";
                return;
            }
            DuelHashMatchedFrame = Math.Max(DuelHashMatchedFrame, reply.hashMatchedFrame);
            if (localAcknowledgement && _duelHashPending.Count > 0 &&
                reply.hashAckFrame == _duelHashPending.Peek().Frame)
            {
                _duelHashPending.Dequeue();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                DuelHashSamplesAcknowledgedForCheck++;
#endif
            }
        }

        // 由权威位从快照生成电脑意图，跟真人一起进入下一完整帧。
        private int ComputerDuelInput()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            if (DuelComputerAiPaused)
            {
                // 白方仍交一个完整帧所需的输入，玩家、已起手的动作和判伤可以继续推进。
                return 0;
            }
#endif
            return _duelComputer.Choose(_duelAuthority.Snapshot, DuelRoleFor(2) == DuelRole.Yaya);
        }

        // 核对房间，按连续游标补帧并消费结果。每个权威帧只能执行一次，回执必须等相应快照提交。
        private void AcceptDuelReply(DuelReply reply)
        {
            // 主链仍在线时，旧请求可能在重启通知之后返回。恢复期间只接纳专用回执。
            if (!_duelRecovering)
            {
                ApplyDuelReply(reply);
            }
        }

        // 收包和已校验的恢复回执共用同一条原生步进路径。
        private void ApplyDuelReply(DuelReply reply)
        {
            if (reply == null)
            {
                return;
            }
            if (!string.IsNullOrEmpty(reply.error))
            {
                Status = reply.error;
                // 正式服务器可能拒绝测试操作，棋盘仍可交互时要把回执交给玩家。
                if (Core != null && DuelId.Length == 0)
                {
                    NotifyBoard("决斗未开始：" + reply.error);
                }
                Revision++;
                return;
            }
            ActivateDuel(reply.id);
            if (_duelPipe == null || reply.id != DuelId)
            {
                return;
            }
            // 只有战斗节点重启时主连接不会自动换代。丢弃旧回调的就绪位，按同帧指纹重新接续。
            if (reply.readyMask == DuelAuthority.ServerRestored && Mode == PvpConnectionMode.Server)
            {
                if (!_duelRecovering && _duelSceneReady)
                {
                    ServerRecoveries++;
                    BeginDuelRecovery();
                }
                return;
            }
            ApplyDuelPreparation(reply.preparation);
            // 只按本局已接纳的权威阶段放行。旧阶段和省略字段在应用时已过滤。
            if (DuelPrep?.phase != DuelPrepPhase.Released || DuelError.Length != 0)
            {
                return;
            }
            // 分歧通知本身就要求停机，不能等后续帧或输入回执才处理。
            if (reply.hashMismatchFrame > 0)
            {
                ObserveDuelHashReceipt(reply, true);
                return;
            }
            int current = DuelSnapshot.Frame;
            try
            {
                int before = _duelWindow.ContiguousThrough;
                if (!_duelWindow.Offer(reply, current, _acceptedReplayFrames))
                {
                    // 超窗不提高请求游标，下一次正常心跳仍从第一处缺口补发。
                    return;
                }
                _repeatRows += Math.Min(reply.frames.Length, Math.Max(0, before - reply.afterFrame));
                // 非法包不能提前确认本端的对账样本。就绪掩码单调增加，避免迟到的早期回复清掉它。
                ObserveDuelHashReceipt(reply, true);
                _duelReadyMask |= reply.readyMask;
                if (DuelBothReady && _journal == null)
                {
                    SaveColdDuel();
                }
                if (DuelBothReady && Mode != PvpConnectionMode.Local && DuelSnapshot.Result == 0)
                {
                    _duelPacing.Observe(_clock.ElapsedMilliseconds, _duelWindow.ContiguousThrough);
                }
            }
            catch (Exception error)
            {
                SetDuelError(error.Message);
                _duelPrediction?.Suspend();
                return;
            }
            DrainDuelWindow(reply);
        }

        /// <summary>收包立即执行，积压跨画面续跑。多个回调共享同一份主线程预算，只有成功执行才释放输入槽。</summary>
        private void DrainDuelWindow(DuelReply reply)
        {
#if UNITY_5_3_OR_NEWER && (UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME))
            using var drain = RevFrameBudget.Measure(RevFramePhase.Logic, "RevGame.Duel.DrainWindow");
#endif
            int current = DuelSnapshot.Frame;
            try
            {
                DuelReply tail = reply;
                while (_duelWindow.TryPeek(DuelSnapshot.Frame, out int packed))
                {
                    if (DuelSnapshot.Result != 0)
                    {
                        throw new InvalidOperationException("决斗终局后收到额外帧。");
                    }
                    if (!_duelPacing.CanStep(Time.frameCount))
                    {
                        break;
                    }
                    long started = System.Diagnostics.Stopwatch.GetTimestamp();
                    AcceptDuelFrame(DuelSnapshot.Frame + 1, packed);
                    tail = _duelWindow.Commit(DuelSnapshot.Frame);
                    long spent = System.Diagnostics.Stopwatch.GetTimestamp() - started;
                    _duelPacing.Charge(spent);
                    if (_drainUpdate != Time.frameCount)
                    {
                        _drainUpdate = Time.frameCount;
                        _drainTicks = 0;
                    }
                    _drainTicks += spent;
                    _peakDrainMs = Math.Max(_peakDrainMs, _drainTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                }
                // 只有包尾的回执对应最终基线。整段跨过多包时不能用补洞包的回执提前裁剪输入。
                if (DuelSnapshot.Result != 0 && tail != null && DuelSnapshot.Frame == tail.afterFrame + tail.frames.Length)
                {
                    if (DuelSnapshot.Result != tail.result || DuelSnapshot.Hash != tail.finalHash)
                    {
                        throw new InvalidOperationException("决斗同帧指纹不一致。");
                    }
                    MarkReplayTerminal();
                }
                if (_duelWindow.HighestSeen > DuelSnapshot.Frame || _duelWindow.MoreHistory)
                {
                    // 不能从中途的旧快照做预测。保留输入日志，直到追到带有本席确认的权威末帧。
                    _duelPrediction?.PauseMotion();
                    return;
                }
                // 发送确认独立于预测开关。只有已执行同号权威回执能释放重发窗口。
                if (tail != null && tail.inputAckFrame > 0 && tail.inputAckFrame == DuelSnapshot.Frame)
                {
                    DuelInputs.Confirm(tail.inputAckSequence, _clock.ElapsedMilliseconds);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                    TraceDuelCommandReceipt(tail, sealedReply: true);
#endif
                }
                RebaseDuelPrediction(tail, current);
            }
            catch (Exception error)
            {
                SetDuelError(error.Message);
                _duelPrediction?.Suspend();
            }
        }

        /// <summary>应用一个连续权威帧，并把同一快照交给录像、输入中断观察与画面。实际结果只读核心。</summary>
        private void AcceptDuelFrame(int frame, int packed)
        {
            if ((packed & DuelCorePipe.NoDamageFrame) != 0 && (Mode != PvpConnectionMode.Local || !IsComputerGame))
            {
                throw new InvalidOperationException("联机决斗收到本地测试帧。");
            }
            DuelSnapshot before = _duelPipe.Snapshot;
            _duelPipe.Append(frame, packed);
            DuelSnapshot after = _duelPipe.Snapshot;
            if (after.Result != 0)
            {
                ForgetColdDuel();
            }
            if (frame <= DuelReplay.MaxRecordedFrames)
            {
                _acceptedReplayFrames.Add(new DuelReplayFrame(packed, after));
            }
            _duelLastPacked = packed;
            int local = MySide == GoSide.Black ? packed & DuelCorePipe.InputMask : packed >> DuelCorePipe.InputBits;
            if (DuelCorePipe.ReadActionInput(local) != 0)
            {
                _executedActions++;
            }
            if (DuelUsesTechnique)
            {
                ObserveDuelCommandFrame(before, after, local & DuelCorePipe.InputMask);
            }
            DuelDisplay.Record(after, _duelPacing.JitterMs);
            DuelPreviousSnapshot = before;
            RecordDuelHashSample(before);
        }

        // 权威副本消费整段连续历史后才处理回执。长追帧不沿用旧预测轨迹，直到拿到最新锚点再开始。
        private void RebaseDuelPrediction(DuelReply reply, int beforeFrame)
        {
            if (Mode == PvpConnectionMode.Local || _duelPredictionFailed)
            {
                return;
            }
            if (!Connected || !DuelBothReady || DuelError.Length != 0 || DuelSnapshot.Result != 0)
            {
                _duelPrediction?.Suspend();
                return;
            }
            // 先确认权威快照仍是可预测的实时对局，再用服务器推进的帧数决定如何校正本地预测。
            int advanced = DuelSnapshot.Frame - beforeFrame;
            if (advanced > DuelPrediction.MaxLead || (advanced > 0 && reply?.inputAckFrame != DuelSnapshot.Frame))
            {
                _duelPrediction?.PauseMotion();
            }
            if (reply == null || reply.inputAckFrame == 0 || reply.inputAckFrame != DuelSnapshot.Frame)
            {
                return;
            }
            try
            {
                if (reply.inputAckSequence > DuelInputs.Last)
                {
                    throw new InvalidOperationException("决斗回执超出了本端已发送的输入序号。");
                }
                _duelPrediction ??= new DuelPrediction(DuelId, MySide == GoSide.Black, DuelRoleFor(1), DuelRoleFor(2));
                if (_duelPrediction.Rebase(_duelPipe, reply, _duelLastPacked))
                {
                    _duelPredictionAnchorAt = _clock.Elapsed.TotalSeconds;
                }
            }
            catch (Exception error)
            {
                DisableDuelPrediction(error);
            }
        }

        // 只关闭预测实例。权威快照、回放游标和联网输入继续工作，用户仍可完成本局。
        private void DisableDuelPrediction(Exception error)
        {
            _duelPrediction?.Dispose();
            _duelPrediction = null;
            _duelPredictionFailed = true;
            RevLog.Warn("决斗预测已退回权威插值：" + error.Message, "Pvp");
        }

        // 识别 P2P 决斗消息，区分宿主授权、客端请求与回执。
        private bool ReceiveLanDuel(PvpLanMessage message)
        {
            switch (message.type)
            {
                case "duel-challenge":
                    if (MySide == GoSide.Black && Core != null && DuelId.Length == 0 && message.name == Core.StateHash.ToString() &&
                        message.duelRequest?.fingerprint == DuelAuthority.NetworkFingerprint)
                    {
                        int operation = message.duelRequest.operation;
                        if ((operation == DuelAuthority.TestChallenge && CanTestDuel) ||
                            (operation == DuelAuthority.Challenge && DuelEligibility.CanChallenge(Core, GoSide.White)))
                        {
                            if (OpenOwnedDuel(true, operation))
                            {
                                return true;
                            }
                        }
                    }
                    // 白方请求在传输期间可能遇到落子或同步，明确回执避免按钮看似失效。
                    if (MySide == GoSide.Black && DuelId.Length == 0 && message.duelRequest?.operation == DuelAuthority.TestChallenge)
                    {
                        SendLan(new PvpLanMessage { type = "duel-test-rejected" });
                    }
                    return true;
                case "duel-test-rejected":
                    if (MySide == GoSide.White && Core != null && DuelId.Length == 0 && _lanPeerAllowsTest)
                    {
                        NotifyBoard("对方未能启动决斗，请等棋盘同步后重试");
                        Revision++;
                    }
                    return true;
                case "duel-start":
                    if (MySide == GoSide.White && Core != null && message.rules == Core.StateHash.ToString() &&
                        message.duelRequest?.fingerprint == DuelAuthority.NetworkFingerprint &&
                        (message.duelRequest.operation == DuelAuthority.Challenge ||
                         (DuelTestEnabled && _lanPeerAllowsTest && message.duelRequest.operation == DuelAuthority.TestChallenge)))
                    {
                        ActivateDuel(message.name);
                    }
                    return true;
                case "duel-input":
                    if (_duelAuthority != null && message.name == DuelId)
                    {
                        var reply = _duelAuthority.Exchange(2, message.duelRequest, _clock.ElapsedMilliseconds);
                        // 这份输入回执属于白方。宿主只观察共同指纹，不能把白方序号用于自己的预测。
                        ObserveDuelHashReceipt(reply, false);
                        SendLan(new PvpLanMessage { type = "duel-frame", duelReply = reply });
                    }
                    return true;
                case "duel-frame":
                    if (MySide == GoSide.White && DuelId.Length != 0)
                    {
                        AcceptDuelReply(message.duelReply);
                    }
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>离开或换局时清空本机模式、未封口输入和本次局号，成对释放权威与副本。</summary>
        private void ResetDuel()
        {
            _server?.CloseStream();
            // 先收回等待者的权限，再归还原生副本和准备数据。
            ++DuelGeneration;
            ResetButtonWrite();
            _journal = null;
            _journalFailed = _coldPending = ColdRestored = false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            DuelLastAttackIntentForCheck = 0;
            DuelLastAttackIntentFrameForCheck = 0;
            DuelAttackExpiredAtFrameForCheck = 0;
            DuelHashSamplesAcknowledgedForCheck = 0;
            DuelHashCorruptFrameForCheck = 0;
            DuelComputerAiPaused = false;
#endif
            _replayInfo = null;
            _preparedReplay = null;
            _acceptedReplayFrames.Clear();
            _archivePrefix.Clear();
            _archiveEnd = _archiveHash = _snapshotAck = ColdAnchor = ColdSteps = 0;
            _archivePending = _coldFallback = false;
            _archiveNext = 0;
            DuelPreviousSnapshot = default;
            _lastRange = DuelRangeRequests = 0;
            _duelRecovering = _resumePending = false;
            ServerRecoveries = 0;
            _duelRetryAt = _duelRetries = 0;
            _duelWindow.Reset();
            _duelPacing = new DuelNetworkPacing();
            DuelDisplay.Reset();
            _duelComputer.Reset();
            _duelPrediction?.Dispose();
            _duelPrediction = null;
            _duelPredictionFailed = false;
            _duelPredictionAnchorAt = 0;
            _duelLastPacked = 0;
            _duelAuthority?.Dispose();
            _duelPipe?.Dispose();
            _duelAuthority = null;
            _duelPipe = null;
            _duelPeerCompatible = false;
            _lanPeerAllowsTest = false;
            DuelId = "";
            DuelError = "";
            _duelSceneReady = false;
            ResetDuelPreparation();
            _duelReadyMask = 0;
            ClearDuelUnsealedInput();
            CloseDuelCommandInput();
            _duelIntent = 0;
            _duelIntentFrame = 0;
            DuelInputs = new DuelInputStream();
            _pushStreak = _pushThrough = 0;
            _pushAt = 0;
            NetworkPanel = false;
            ResetNetworkStats();
            _duelNextSend = 0;
            _duelHashPending.Clear();
            _duelHashNextSend = 0;
            _duelTerminalHashUntil = 0;
            DuelHashMatchedFrame = 0;
            DuelHashMismatchFrame = 0;
            _duelChallengeUntil = 0;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 恢复验收只读取已就绪的本地人机权威，正式联机房间不开放这个入口。
        internal bool DuelRecoveryAvailableForCheck => Mode == PvpConnectionMode.Local && IsComputerGame &&
            _duelSceneReady && DuelBothReady && _duelAuthority != null;

        /// <summary>本地人机可以在开始选角前预先停住白方，从首个逻辑帧提供固定训练对手。</summary>
        internal bool TrySetDuelComputerAiPaused(bool paused)
        {
            bool localComputer = Mode == PvpConnectionMode.Local && IsComputerGame && DuelId.Length != 0;
            bool preparing = !_duelSceneReady && (DuelPrep == null ||
                DuelPrep.phase is DuelPrepPhase.Waiting or DuelPrepPhase.Choosing or DuelPrepPhase.Loading);
            if (!localComputer || (!preparing && !DuelRecoveryAvailableForCheck) || DuelError.Length != 0 || DuelSnapshot.Result != 0)
            {
                return false;
            }
            DuelComputerAiPaused = paused;
            return true;
        }

        // 在 Unity 主线程读取同一局的权威快照和检查点。没有暂停、换局或替换当前内核。
        internal byte[] SaveDuelCheckpointForCheck(out DuelSnapshot snapshot)
        {
            snapshot = default;
            if (!DuelRecoveryAvailableForCheck)
            {
                return null;
            }
            snapshot = _duelAuthority.Snapshot;
            return _duelAuthority.SaveCheckpoint();
        }

        // 只复制本局已封口的输入历史。测试会在新的原生实例中回放。
        internal DuelReplay CaptureDuelReplayForCheck()
        {
            return DuelRecoveryAvailableForCheck ? _duelAuthority.CaptureReplay() : null;
        }

        // 仅本机人机且处于决斗时才修改当前权威的封帧选项。离场销毁权威后自动复位。
        internal bool TrySetDuelNoDamage(bool enabled)
        {
            if (Mode != PvpConnectionMode.Local || !IsComputerGame || !_duelSceneReady ||
                _duelAuthority == null || DuelSnapshot.Result != 0)
            {
                return false;
            }
            _duelAuthority.DebugNoDamage = enabled;
            return true;
        }

        /// <summary>开发态直达本机选角。可在新棋盘建好后为本次人机局选择技巧。</summary>
        internal bool OpenComputerDuelSelection(bool technique = false)
        {
            // 禁止替换联机房间或正在准备的决斗，允许从旧指令遗留的双人棋盘恢复。
            if (_leaving || Mode != PvpConnectionMode.Local || Core == null || DuelId.Length != 0)
            {
                return false;
            }
            StartComputer();
            if (technique && !TryArmDuelTechnique())
            {
                return false;
            }
            return OpenOwnedDuel(false, DuelAuthority.TestChallenge);
        }

        /// <summary>以正常动作提交第 50 手并造出黑方劣势，再接管为本地人机，用于测试正式挑战按钮。</summary>
        public bool PrepareDuelFixture()
        {
            // 不改存档或直接伪造棋盘。黑方停手，白方每轮下一个合法点，最后接回正式人机控制。
            StartLocal();
            int rounds = GoCore.DuelForecastMove / 2;
            for (int i = 0; i < rounds; i++)
            {
                if (Core.Phase == GoPhase.Expanding)
                {
                    if (!Submit(GoAction.SkipExpansion) || !Submit(GoAction.SkipExpansion))
                    {
                        return false;
                    }
                    continue;
                }
                if (!Submit(GoAction.Pass) || !Submit(GoAction.Play, i % 9, i / 9))
                {
                    return false;
                }
            }
            IsComputerGame = true;
            MySide = GoSide.Black;
            BlackName = "你 · 黑方";
            WhiteName = "棋盘助手 · 白方";
            Revision++;
            return CanChallengeDuel;
        }
#endif
    }
}
