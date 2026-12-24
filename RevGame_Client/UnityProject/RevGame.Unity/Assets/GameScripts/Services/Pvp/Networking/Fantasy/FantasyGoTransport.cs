using System;
using System.Globalization;
using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using UnityEngine;
using RevGame.Pvp.Duel;

namespace RevGame.Pvp.Networking
{
    /// <summary>
    /// 把 Fantasy 的 FTask、Session 与协议隔离在网络边界内。
    /// 玩法只接收完整操作快照和错误事件，不依赖 Fantasy 全局状态。
    /// 此工程目前只有一个在线围棋连接，Runtime 的所有者就是这个适配器；
    /// 退出时释放自己的连接/Scene，不关闭 Revolution，不影响单机和局域网模式。
    /// </summary>
    public sealed class FantasyGoTransport : IDisposable
    {
        /// <summary>登录握手使用围棋规则核心的协议版本，双方按同一份编码交换命令。</summary>
        public const string ProtocolVersion = GoCore.MatchProtocolVersion;
        /// <summary>已验证备用链路的换网交接上限，单位为秒。</summary>
        private const float RequestTimeoutSeconds = 6f;
        // 公网中继允许 KCP 重发建连包，业务登录从建连成功起单独计时。
        private const int ConnectTimeoutMs = 12000;
        // 创建 Session 早于收到 KCP 确认包，不能用 Session 是否存在推断建连成功。
        private bool _socketReady;
        /// <summary>保持对战身份有效的心跳间隔，单位为秒。</summary>
        private const float HeartbeatIntervalSeconds = 2f;
        /// <summary>主链持续无响应的容忍时间，单位为秒。</summary>
        private const float SilenceLimit = 15f;
        /// <summary>最近一次主链回包时刻，辅链不能掩盖主链故障。</summary>
        private float _lastReply;
        /// <summary>限制未完成的探测数，避免断网期间堆积 RPC。</summary>
        private int _pendingPings;
        /// <summary>运行时消息分发所对应的已启用传输实例。</summary>
        internal static FantasyGoTransport Active;
        /// <summary>当前已建立的 Fantasy 对战连接，由传输实例统一断开。</summary>
        private Session _session;
        /// <summary>握手时向对战服务提交的玩家昵称。</summary>
        private string _nickname;
        /// <summary>声明本次对战规则的序列化文本，随握手同步给服务端。</summary>
        private string _rulesJson;
        /// <summary>握手约定的对局类型，用来选择围棋或决斗的后续路径。</summary>
        private string _matchKind;
        /// <summary>续接失败后是否允许重新取得一个对战身份。</summary>
        private bool _allowNewIdentity;
        /// <summary>已经进入的对战房间标识，空串表示尚未有房间。</summary>
        private string _roomId = "";
        /// <summary>连接代次，重连或释放后用于丢弃旧请求的异步回执。</summary>
        private int _generation;
        /// <summary>当前通信操作允许等待到的实时截止点。</summary>
        private float _deadline;
        /// <summary>下一次发送心跳的实时起点。</summary>
        private float _heartbeatAt;
        /// <summary>传输已回收的标记，回执入口读取它来防止重新进入。</summary>
        private bool _disposed;
        // 当前连接是否有决斗请求在途，避免每次轮询并发发送同一输入。
        // 20Hz 采样允许少量 RPC 在途，消除一次往返才允许下一次采样的限制。
        private const int DuelExchangeWindow = 16;
        // 仅统计当前连接的请求，重连时清零，旧回调不能扣新连接的额度。
        private int _duelInFlight;
        /// <summary>等待退出网络回调栈后再向业务层派发的异常原因。</summary>
        private string _deferredFailure;

        /// <summary>快照已脱离消息池。第二参数为真时，握手或完整同步确认了当前会话的房间归属。</summary>
        public event Action<GoRelayState, bool> StateReceived;
        /// <summary>出现连接、握手或请求错误时把可读原因通知业务层。</summary>
        public event Action<string> Error;
        /// <summary>连接仍然有效的操作拒绝；不能把“正忙/序列冲突”误报成整条连接断开。</summary>
        public event Action<string> RequestRejected;
        /// <summary>标记网络握手已完成且接通业务传输。</summary>
        public bool Connected { get; private set; }
        /// <summary>标记当前有待应答的普通请求，用于保护请求串行交付。</summary>
        public bool Busy { get; private set; }
        /// <summary>由服务端下发的对局身份续接令牌，重连时回传。</summary>
        public string ResumeToken { get; private set; } = "";
        /// <summary>完整同步需要可发包的真实会话；断线和验收替身无 Socket。</summary>
        internal bool CanRequestSync => Connected && _session != null && !_session.IsDisposed;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
#if UNITY_EDITOR
        /// <summary>仅在本机空闲时建立独立 KCP 连接，断开后在下一次 Poll 前递交保留的真实握手快照。</summary>
        internal sealed class LatePushProbe : Revolution.RevRuntimeOperation
        {
            /// <summary>独占本次测试的传输实例，不复用玩家的会话。</summary>
            private readonly FantasyGoTransport _probe = new FantasyGoTransport();
            /// <summary>已确认身份的真实握手回执，复制后才允许跨释放点使用。</summary>
            private GoRelayState _saved;
            /// <summary>业务侧收到的消息总数，第二份为演练的迟到消息。</summary>
            private int _deliveries;
            /// <summary>连接或握手失败时立即结束，不能将未连通误判为保护生效。</summary>
            private string _error;

            /// <summary>只连接本机专项端口，未开放时按真实超时返回。</summary>
            internal LatePushProbe()
            {
                if (Active != null)
                {
                    throw new InvalidOperationException("请先退出原联机对局");
                }
                _probe.StateReceived += Observe;
                _probe.Error += OnError;
                _probe.Connect("127.0.0.1", 24279, "迟到推送验收", "{\"komiHalfPoints\":15,\"reconnectWindowSeconds\":90,\"matchTimeoutSeconds\":60}");
            }

            /// <summary>保留第一份确认快照，后续只统计真实分发次数。</summary>
            private void Observe(GoRelayState state, bool confirmed)
            {
                _deliveries++;
                if (confirmed)
                {
                    _saved = state.DeepCopy();
                }
            }

            /// <summary>记下本轮传输失败的原因。</summary>
            private void OnError(string reason)
            {
                _error = reason;
            }

            /// <summary>在真实断开和延迟释放之间注入同一 Session 的旧消息，检查接收计数。</summary>
            public override bool Tick()
            {
                _probe.Poll();
                if (_error != null)
                {
                    Success = false;
                    Message = _error;
                    return true;
                }
                if (!_probe.Connected || _saved == null)
                {
                    return false;
                }
                Session session = _probe._session;
                int generation = _probe._generation;
                int before = _deliveries;
                _probe.DropSocketForCheck();
                // 部分平台断开通知晚一帧，显式触发同一失败入口以固定注入窗口。
                bool notified = generation != _probe._generation;
                if (!notified)
                {
                    _probe.Fail(generation, "验收连接已断开");
                }
                _probe.Receive(session, _saved);
                Result = new System.Collections.Generic.Dictionary<string, object>
                {
                    ["before"] = before, ["after"] = _deliveries, ["socketNotified"] = notified,
                    ["deferred"] = _probe._deferredFailure != null, ["sameSession"] = _probe._session == session
                };
                return true;
            }

            /// <summary>收回测试连接，取消和异常共用同一出口。</summary>
            public override void Dispose()
            {
                _probe.Dispose();
            }
        }
#endif

        /// <summary>开发态断网夹具：释放真实Session及Socket，保留Service持有的棋谱与恢复令牌。</summary>
        internal bool DropSocketForCheck()
        {
            if (_session == null || _session.IsDisposed)
            {
                return false;
            }
            _session.Dispose();
            return true;
        }
#endif

        /// <summary>用业务预检通过的主机与端口发起 KCP 握手。失败通过本次连接的错误回调交付。</summary>
        internal void Connect(string host, int port, string nickname, string rulesJson, string matchKind = "rookie", string resumeToken = "", bool allowNewIdentity = false)
        {
            Disconnect(false);
            _disposed = false;
            if (Active != null && Active != this)
            {
                Error?.Invoke("已有一个在线围棋连接，请先退出原对局。");
                return;
            }
            Active = this;
            _nickname = nickname;
            _rulesJson = rulesJson;
            _matchKind = matchKind;
            _allowNewIdentity = allowNewIdentity;
            ResumeToken = resumeToken ?? "";
            Busy = true;
            _socketReady = false;
            _deadline = Time.realtimeSinceStartup + ConnectTimeoutMs / 1000f + 1f;
            _routeHost = host;
            _routePort = port;
            _duelEndpoint = host + ":" + port;
            ConnectAsync(host, port, _generation).Coroutine();
        }

        /// <summary>异步创建本代 KCP 会话，连接完成可能早于握手或晚于本对象关闭。</summary>
        private async FTask ConnectAsync(string host, int port, int generation)
        {
            try
            {
                // PvP外网固定使用Fantasy原生KCP；业务心跳继续验证身份，不另造可靠UDP或TCP回退。
                Session connected = await Runtime.Connect(host, port, FantasyRuntime.NetworkProtocolType.KCP, false, ConnectTimeoutMs, false, 0, 0, 0, 0,
                    () => OnSocketConnected(generation),
                    () => Fail(generation, "KCP 建连失败，请核对本次开服的公网 UDP 地址及端口"),
                    () => Fail(generation, "服务器连接已中断，可重连恢复对局；其它游戏功能不受影响。"));
                if (generation == _generation && !_disposed)
                {
                    _session = connected;
                }
                // 过期连接由统一的延后Disconnect收尾，不覆盖较新连接，也不重入销毁Session。
            }
            catch (Exception exception)
            {
                Fail(generation, "对战连接失败：" + exception.Message);
            }
        }

        /// <summary>只处理当前代的连接回调，拿到实际会话后开始身份和规则握手。</summary>
        private void OnSocketConnected(int generation)
        {
            if (generation != _generation || _disposed)
            {
                return;
            }
            // Runtime 已持有连接；完成回调可能早于 ConnectAsync 赋值语句。
            _session = Runtime.Session;
            _socketReady = true;
            _deadline = Time.realtimeSinceStartup + SilenceLimit;
            HelloAsync(generation).Coroutine();
        }

        /// <summary>仅在本次会话仍有效时提交握手快照，空房结果可确认本次没有恢复到房间。</summary>
        private async FTask HelloAsync(int generation)
        {
            try
            {
                // 同时声明围棋增量能力和决斗指纹。对端必须匹配当前规则才显示新入口。
                string token = SwitchingRoute && _continuousProbe ? "R1:" + ResumeToken : ResumeToken;
                using var response = await _session.C2G_GoHelloRequest(ProtocolVersion, _nickname, token, _rulesJson, _matchKind,
                    supportsDelta: true, duelFingerprint: DuelAuthority.NetworkFingerprint);
                // 网络回应可能晚于退出或重连，只有同一代连接仍在用时才允许更新对局身份。
                if (!IsCurrent(generation))
                {
                    return;
                }
                if (response.ErrorCode != 0)
                {
                    if (response.ErrorCode == 4)
                    {
                        // 新开匹配可以在同一连接上申请新身份。恢复旧房间时保留原错误给玩家。
                        bool retry = _allowNewIdentity && !string.IsNullOrEmpty(ResumeToken);
                        ResumeToken = "";
                        if (retry)
                        {
                            await HelloAsync(generation);
                            return;
                        }
                    }
                    Fail(generation, response.Reason);
                    return;
                }
                if (SwitchingRoute)
                {
                    if (response.State == null || response.State.RoomId != _roomId || response.State.DuelId != _roomId)
                    {
                        Fail(generation, "换网后无法恢复原决斗。");
                        return;
                    }
                    RequireRouteReady = response.Reason?.Length != 67 || !response.Reason.StartsWith("R1:", StringComparison.Ordinal);
                    if (!RequireRouteReady)
                    {
                        _readTicket = response.Reason.Substring(3);
                        ContinuousChanges++;
                    }
                    SwitchingRoute = false;
                    RouteChanges++;
                    _primaryAt = Time.realtimeSinceStartupAsDouble;
                }
                ResumeToken = response.Token;
                Busy = false;
                Connected = true;
                _lastReply = Time.realtimeSinceStartup;
                _heartbeatAt = _lastReply + HeartbeatIntervalSeconds;
                Receive(response.State, confirmsMembership: true);
            }
            catch (Exception exception)
            {
                Fail(generation, "对战握手失败：" + exception.Message);
            }
        }

        /// <summary>提交排队匹配或取消匹配，送出时附上当前本地评分。</summary>
        public void Match(bool cancel = false, int localRating = 0)
        {
            StartRequest(cancel ? 2 : 1, null, localRating);
        }

        /// <summary>把围棋命令交给统一网络请求队列，由服务端回执确认结果。</summary>
        public void Send(GoRelayCommand command)
        {
            StartRequest(3, command);
        }

        /// <summary>请求服务端下发房间当前的对局状态用于重同步。</summary>
        public void Sync()
        {
            StartRequest(4, null);
        }

        /// <summary>实时输入请求的平滑往返时间，包含处理与持久化等待。</summary>
        internal double ExchangeMs { get; private set; }
        // 回调只绑定当前服务实例，异步消息不得跨连接转交。
        internal Action<DuelReply, int, int> OnFrames;

        // 复制消息池中的数据后交给同一连续窗口，不保留 Fantasy 对象。
        internal void ReceiveFrames(Session session, G2C_DuelPush push)
        {
            var state = push.State;
            if (session != _session || !Connected || state == null || state.DuelId != _roomId ||
                state.Frames.Count < 1 || state.Frames.Count > 3)
            {
                return;
            }
            OnFrames?.Invoke(new DuelReply { id = state.DuelId, readyMask = state.ReadyMask, receivedSequence = push.Received,
                motionStamp = push.MotionStamp, motionFrame = push.MotionFrame, commitMs = push.CommitMs,
                afterFrame = state.AfterFrame, frames = state.Frames.ToArray(), result = state.Result,
                finalHash = state.FinalHash, inputAckFrame = state.InputAckFrame, inputAckSequence = state.InputAckSequence,
                pendingActionSequence = state.PendingActionSequence, pendingActionUntil = state.PendingActionUntil },
                push.SealGapMs, push.DiskLag);
        }

        // 补读必须给实时操作留下额度。
        internal DuelRealtime Realtime { get; private set; }

        // 仅按需读取当前传输实例的计数，普通游戏帧不反射，不保留底层会话引用。
        internal string KcpStats
        {
            get
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                try
                {
                    var session = LinkMode == 1 && Realtime?.Active == true ? _secondSession : _session;
                    if (session == null || session.IsDisposed)
                    {
                        return "未连接";
                    }
                    const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
                    var channel = typeof(Session).GetProperty("Channel", flags)?.GetValue(session);
                    var engine = channel?.GetType().GetField("_kcp", flags)?.GetValue(channel);
                    if (engine == null || !(engine.GetType().GetProperty("IsSet")?.GetValue(engine) is true))
                    {
                        return "当前平台无 KCP 计数";
                    }
                    // 仅绑定已确认的包装层属性，裁剪后的设备不猜内部布局。
                    object Read(string name) => engine.GetType().GetProperty(name)?.GetValue(engine) ?? "未知";
                    return $"KCP SRTT/RTO {Read("RxSrtt")}/{Read("RxRto")}ms 超时重传 {Read("Transmissions")} " +
                        $"发送队列/缓冲 {Read("SendQueueCount")}/{Read("SendBufferCount")} 收包队列/缓冲 {Read("ReceiveQueueCount")}/{Read("ReceiveBufferCount")} " +
                        $"待收片段 {Read("ReceiveNext")} RPC在途 {_duelInFlight}";
                }
                catch (Exception)
                {
                    return "当前平台无 KCP 计数";
                }
#else
                return "";
#endif
            }
        }
        // 一局仅协商一次，按钮序号与链路选择无关。
        private string _liveGrant = "";
        // 0 仅主链，1 独立 KCP，2 优先实时 UDP。切换在新会话生效。
        internal static int PreferredLink = 2;
        // 当前授权对应的模式，诊断时区分探测与已接管。
        internal int LinkMode { get; private set; }
        // 第二 KCP 的专属场景，与只读补帧链分离。
        private Scene _secondScene;
        // 第二 KCP 只发送经过认证的实时数据。
        private Session _secondSession;
        // 换路和结束时令等待中的异步连接失效。
        private int _streamEpoch;
        // 用相同单调时钟计算探测往返。
        private static long LinkNow => (long)(Time.realtimeSinceStartupAsDouble * 1000);

        // 旧版本或网络不可用时保留主链，授权不写入偏好和日志。
        private void OpenStream(string grant)
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            if (string.IsNullOrEmpty(grant) || _liveGrant == grant || PreferredLink == 0)
            {
                return;
            }
            CloseStream();
            _liveGrant = grant;
            LinkMode = PreferredLink;
            if (LinkMode == 1)
            {
                OpenSecond(_streamEpoch).Coroutine();
                return;
            }
            try
            {
                Realtime = new DuelRealtime(_roomId, grant, _session.RemoteEndPoint, DeliverStream);
            }
            catch (Exception)
            {
                CloseStream();
            }
#endif
        }

        // 独立有序流用相同报文作对照，主会话继续负责登录、结算、恢复。
        private async FTask OpenSecond(int epoch)
        {
            try
            {
                var scene = await Scene.Create();
                if (epoch != _streamEpoch || !Connected)
                {
                    scene.Dispose();
                    return;
                }
                _secondScene = scene;
                _secondSession = scene.Connect(_duelEndpoint, NetworkProtocolType.KCP, () =>
                {
                    if (epoch == _streamEpoch && Connected)
                    {
                        Realtime = new DuelRealtime(_roomId, _liveGrant, null, DeliverStream, data =>
                            _secondSession.Send(new C2G_DuelStream { Data = data }));
                    }
                }, () => StopSecond(epoch), () => StopSecond(epoch), false, ConnectTimeoutMs);
            }
            catch (Exception)
            {
                StopSecond(epoch);
            }
        }

        // 不在底层断线栈中销毁场景，由主连接统一回收。
        private void StopSecond(int epoch)
        {
            if (epoch == _streamEpoch)
            {
                Realtime?.Dispose();
                Realtime = null;
            }
        }

        // 旧场景回调不得跨局投递。
        internal void ReceiveSecond(Session session, byte[] data)
        {
            if (session == _secondSession && data != null)
            {
                Realtime?.Receive(data, data.Length, LinkNow);
            }
        }

        // 对账以已执行的帧为准，探测不算权威前进。
        private void DeliverStream(DuelReply reply, int gap, int lag)
        {
            _primaryAt = Time.realtimeSinceStartupAsDouble;
            OnFrames?.Invoke(reply, gap, lag);
        }

        // 离场、换路或重新授权一律回收端口，清除密钥材料。
        internal void CloseStream()
        {
            _streamEpoch++;
            Realtime?.Dispose();
            Realtime = null;
            _secondSession = null;
            _secondScene?.Dispose();
            _secondScene = null;
            _liveGrant = "";
            LinkMode = 0;
        }

        // 预取不得挤占输入额度。
        internal bool CanPrefetchDuel => Connected && _duelInFlight < DuelExchangeWindow - 2;

        /// <summary>决斗使用独立 RPC 窗口；围棋同步与心跳不能覆盖它的输入回执。</summary>
        // 拿到只读票据后主链最多占七个名额，避免下行阻塞时无法启用辅链。返回 true 只表示上行，真正确认来自封帧回执。
        public bool ExchangeDuel(DuelRequest request, Action<DuelReply> onReply)
        {
            if (Connected && _session != null && !_session.IsDisposed && request.operation == DuelAuthority.Input &&
                request.hashFrame == 0 && request.motionStamp > 0 && Realtime != null &&
                Realtime.TrySend(request.motionStamp, request.inputFrame, request.buttonsA, request.buttonsB, LinkNow))
            {
                return true;
            }
            if (!Connected || _duelInFlight >= DuelExchangeWindow - (_readTicket.Length == 64 ? 1 : 0) || _session == null || _session.IsDisposed)
            {
                return false;
            }
            _duelInFlight++;
            ExchangeDuelAsync(request, onReply, _generation).Coroutine();
            return true;
        }

        // 安卓独立路由，只在服务器决斗期间申请第二张网卡。
        private AndroidJavaObject _routes;
        // 当前登录所用的目标主机，交给指定网络独立解析。
        private string _routeHost;
        // 登录使用的 KCP 端口。
        private int _routePort;
        // 设备缺少平台能力时，本次连接保留普通双会话。
        private bool _routeUnsupported;
        // 低频查询网络能力的单调秒数。
        private double _routePollAt;
        // 候选场景与已接管场景分开，建立失败不能拆掉主链。
        private Scene _candidateScene;
        // 接管后保持场景存活，下一次换网或退出再释放。
        private Scene _boundScene;
        // 独立场景创建与握手回调的生命周期编号。
        private int _candidateId;
        // 当前已接管的路由编号，零表示原始登录连接。
        private int _boundId;
        // 候选正在握手时禁止重复创建。
        private bool _probing;
        // 已完成网关读取验证，等待主线程交接。
        private Session _verified;
        // 失败只在轮询中回收，避免网络回调重入释放。
        private bool _probeFailed;
        // 换网登录尚未拿到同房回复，禁止发送新输入。
        internal bool SwitchingRoute { get; private set; }
        // 候选网关支持同房接续时才发送扩展握手，旧服务器继续普通恢复。
        private bool _continuousProbe;
        // 普通恢复需要业务重新提交就绪，交接成功的下一次轮询取走一次。
        internal bool RequireRouteReady { get; set; }
        // 当前连接真正保留封帧状态的换网次数。
        internal int ContinuousChanges { get; private set; }
        // 当前连接已成功换网次数。
        internal int RouteChanges { get; private set; }
        // 安卓网络类型，负数未知、零蜂窝、一无线局域网。
        internal int RouteKind { get; private set; } = -1;

        // 在决斗服务主线程检查网络。返回真要求业务重置就绪位并等待重新登录。
        internal bool PollRoute(bool trouble, int after)
        {
            if (Application.platform != RuntimePlatform.Android || _routeUnsupported || SwitchingRoute ||
                !Connected || _readTicket.Length != 64 || string.IsNullOrEmpty(ResumeToken))
            {
                return false;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _routePollAt && _verified == null && !_probeFailed)
            {
                return false;
            }
            _routePollAt = now + .25;
            try
            {
                if (_routes == null)
                {
                    using var version = new AndroidJavaClass("android.os.Build$VERSION");
                    if (version.GetStatic<int>("SDK_INT") < 23)
                    {
                        _routeUnsupported = true;
                        return false;
                    }
                    using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                    using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
                    _routes = new AndroidJavaObject("com.revgame.duel.DuelAndroidRoute", activity, _routeHost, _routePort);
                }
                RouteKind = _routes.Call<int>("primary");
                int port = _routes.Call<int>("poll", trouble || now - _primaryAt >= .2);
                if (_probeFailed || port < 0)
                {
                    CancelCandidate();
                }
                else if (port > 0 && !_probing)
                {
                    _probing = true;
                    ProbeRoute(++_candidateId, port, after).Coroutine();
                }
                else if (port > 0 && _verified != null && !_verified.IsDisposed && !Busy)
                {
                    // 先撤销旧回调，再使用同一个身份恢复。禁止第二次提交旧座位点按。
                    _pendingPings = 0;
                    SwitchingRoute = Busy = true;
                    _deadline = Time.realtimeSinceStartup + RequestTimeoutSeconds;
                    ++_generation;
                    CloseReader();
                    _duelInFlight = 0;
                    _readTicket = "";
                    _boundId = _candidateId;
                    _boundScene?.Dispose();
                    _boundScene = _candidateScene;
                    _candidateScene = null;
                    CloseStream();
                    _session = _verified;
                    _verified = null;
                    _probing = false;
                    _routes.Call("promote");
                    _allowNewIdentity = false;
                    HelloAsync(_generation).Coroutine();
                    return true;
                }
            }
            catch (Exception)
            {
                _routeUnsupported = true;
                if (SwitchingRoute)
                {
                    Fail(_generation, "换网交接失败，请重新连接对局。");
                }
                else
                {
                    CancelCandidate();
                }
            }
            return false;
        }

        // 候选只能验证本房历史，握手成功不等于已经取得座位。
        private async FTask ProbeRoute(int id, int port, int after)
        {
            try
            {
                var scene = await Scene.Create();
                if (id != _candidateId || !Connected)
                {
                    scene.Dispose();
                    return;
                }
                _candidateScene = scene;
                scene.Connect("127.0.0.1:" + port, NetworkProtocolType.KCP,
                    () => VerifyRoute(id, scene, after).Coroutine(), () => RouteLost(id), () => RouteLost(id), false, 2500);
            }
            catch (Exception)
            {
                RouteLost(id);
            }
        }

        // 只有从目标网关获得有效回执后才能切换，单纯存在网络图标不足以放行。
        private async FTask VerifyRoute(int id, Scene scene, int after)
        {
            try
            {
                if (id != _candidateId || !Connected)
                {
                    return;
                }
                using var reply = await scene.Session.C2G_GoDuelRequest(_roomId + "|" + _readTicket,
                    DuelAuthority.ReadRange, DuelAuthority.NetworkFingerprint, after, 0, 1, 0, 0, 0, 0, 0, false);
                if (id == _candidateId && Connected && reply.ErrorCode == 0 && reply.DuelId == _roomId)
                {
                    _continuousProbe = reply.Reason == "route-v1";
                    _verified = scene.Session;
                }
                else
                {
                    RouteLost(id);
                }
            }
            catch (Exception)
            {
                RouteLost(id);
            }
        }

        // 区分当前主链和待验证通道，迟到的旧网络事件无权关闭新连接。
        private void RouteLost(int id)
        {
            if (id == _boundId)
            {
                Fail(_generation, "换网后的连接中断，请恢复对局。");
            }
            else if (id == _candidateId)
            {
                _probeFailed = true;
            }
        }

        // 先撤销候选权限，归还独立场景和 Android 网络请求。
        private void CancelCandidate()
        {
            ++_candidateId;
            _verified = null;
            _probing = _probeFailed = false;
            _candidateScene?.Dispose();
            _candidateScene = null;
            _routes?.Call("cancel");
        }

        // 仅释放本连接持有的路由，主菜单与其他玩法继续使用系统默认网络。
        private void ReleaseRoutes()
        {
            _boundId = 0;
            CancelCandidate();
            _boundScene?.Dispose();
            _boundScene = null;
            _routes?.Call("close");
            _routes?.Dispose();
            _routes = null;
            SwitchingRoute = _routeUnsupported = false;
            RouteKind = -1;
            _continuousProbe = RequireRouteReady = false;
            ContinuousChanges = RouteChanges = 0;
        }

        // 独立的第二条 KCP 连接只读历史，不接管主会话身份。
        private Scene _readScene;
        // 辅助连接的会话由独立场景持有。
        private Session _reader;
        // 主连接的目标地址，辅链使用独立套接字连接同一 Gate。
        private string _duelEndpoint;
        // 主会话就绪时收到的限房间只读凭据，绝不写日志。
        private string _readTicket = "";
        // 辅链生命周期编号，异步连接与迟到回复均需核对。
        private int _readEpoch;
        // 从开始连接到释放都占用创建许可。
        private bool _openingReader;
        // 断开通知延迟到业务轮询释放，避免重入网络销毁。
        private bool _readerFailed;
        // 辅链同时最多一个请求。
        private bool _reading;
        // 辅链最早可再次请求或连接的时刻，单位为秒。
        private double _nextRead;
        // 最近一次主链有效回包时间，只由主链更新。
        private double _primaryAt;
        // 连续健康期起点，负值表示尚未进入恢复。
        private double _healthySince = -1;
        // 辅链请求开始时刻，超时则关闭并冷却。
        private double _readStarted;
        // 诊断用连接状态，不暴露票据。
        internal bool ReaderOnline { get; private set; }
        // 当前连接代次收到的辅助历史回复数量。
        internal int ReaderReplies { get; private set; }

        /// <summary>主链静默或出现缺口时启用独立读链，连续健康三秒后退回单链。</summary>
        internal bool PollReader(bool trouble, bool finished)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (!Connected || finished || _readerFailed || (_reading && now - _readStarted > 2))
            {
                CloseReader();
                _nextRead = now + 2;
                return false;
            }
            if (trouble || (_primaryAt > 0 && now - _primaryAt >= .2))
            {
                _healthySince = -1;
                if (!_openingReader && _readTicket.Length == 64 && now >= _nextRead)
                {
                    _openingReader = true;
                    OpenReader(++_readEpoch).Coroutine();
                }
            }
            else if (_openingReader)
            {
                if (_healthySince < 0)
                {
                    _healthySince = now;
                }
                if (now - _healthySince >= 3)
                {
                    CloseReader();
                }
            }
            return ReaderOnline && !_reading && now >= _nextRead && _duelInFlight < DuelExchangeWindow;
        }

        /// <summary>独立场景只管理第二条连接，过期创建结果由本协程自行回收。</summary>
        private async FTask OpenReader(int epoch)
        {
            try
            {
                var scene = await Scene.Create();
                if (epoch != _readEpoch || !Connected)
                {
                    scene.Dispose();
                    return;
                }
                _readScene = scene;
                _reader = scene.Connect(_duelEndpoint, NetworkProtocolType.KCP,
                    () => ReaderChanged(epoch, true), () => ReaderChanged(epoch, false),
                    () => ReaderChanged(epoch, false), false, 2000);
            }
            catch (Exception)
            {
                ReaderChanged(epoch, false);
            }
        }

        // 过期回调不得影响新读链或报告主会话断线。
        private void ReaderChanged(int epoch, bool online)
        {
            if (epoch == _readEpoch)
            {
                ReaderOnline = online;
                _readerFailed = !online;
            }
        }

        // 主线程先撤销回调权限，再释放独立场景和在途许可。
        private void CloseReader()
        {
            ++_readEpoch;
            _readerFailed = _reading = _openingReader = ReaderOnline = false;
            _healthySince = -1;
            _reader = null;
            _readScene?.Dispose();
            _readScene = null;
        }

        // 辅链只接受无输入、无指纹的分段请求。失败不影响正常心跳续取。
        internal void FetchRange(DuelRequest request, Action<DuelReply> onReply)
        {
            if (!ReaderOnline || _reading || request.operation != DuelAuthority.ReadRange)
            {
                return;
            }
            _reading = true;
            _readStarted = Time.realtimeSinceStartupAsDouble;
            _nextRead = _readStarted + .1;
            ExchangeDuelAsync(request, onReply, _generation, _readEpoch).Coroutine();
        }

        // 用现有房间发送一条决斗 RPC。回包先核对连接代际，再复制数据，避免引用已回池对象。
        private async FTask ExchangeDuelAsync(DuelRequest request, Action<DuelReply> onReply, int generation, int? readEpoch = null)
        {
            try
            {
                var session = readEpoch.HasValue ? _reader : _session;
                double sentAt = Time.realtimeSinceStartupAsDouble;
                string route = readEpoch.HasValue ? _roomId + "|" + _readTicket : _roomId;
                using var response = await session.C2G_GoDuelRequest(route, request.operation, request.fingerprint,
                    request.afterFrame, request.inputFrame, request.input, request.hashFrame, request.hash,
                    request.motionStamp, request.buttonsA, request.buttonsB, request.pushHealthy);
                if (IsCurrent(generation) && (!readEpoch.HasValue || readEpoch == _readEpoch))
                {
                    if (readEpoch.HasValue)
                    {
                        if (response.ErrorCode != 0)
                        {
                            _readerFailed = true;
                            return;
                        }
                        ReaderReplies++;
                    }
                    else if (response.ErrorCode == 0)
                    {
                        _primaryAt = Time.realtimeSinceStartupAsDouble;
                        if (request.motionStamp != 0)
                        {
                            double sample = (_primaryAt - sentAt) * 1000;
                            ExchangeMs = ExchangeMs == 0 ? sample : ExchangeMs + (sample - ExchangeMs) / 8;
                        }
                        _lastReply = Time.realtimeSinceStartup;
                        if ((request.operation == DuelAuthority.Ready || request.operation == DuelAuthority.Resume) && response.Reason?.Length == 64)
                        {
                            _readTicket = response.Reason;
                            OpenStream(response.RealtimeGrant);
                        }
                    }
                    // 响应回池前复制准备快照，普通战斗回复没有准备状态。
                    DuelPrepState preparation = response.PrepRevision == 0 ? null : new DuelPrepState
                    {
                        revision = response.PrepRevision, phase = (DuelPrepPhase)response.PrepPhase,
                        black = (DuelRole)response.BlackRole, white = (DuelRole)response.WhiteRole,
                        locked = response.PrepLocked, blackLoad = response.BlackLoad, whiteLoad = response.WhiteLoad,
                        remainingMs = response.PrepRemainingMs
                    };
                    onReply(new DuelReply { id = response.DuelId, error = response.ErrorCode == 0 ? "" : response.Reason,
                        readyMask = response.ReadyMask, afterFrame = response.AfterFrame, frames = response.Frames.ToArray(),
                        result = response.Result, finalHash = response.FinalHash, hashAckFrame = response.HashAckFrame,
                        hashMatchedFrame = response.HashMatchedFrame, hashMismatchFrame = response.HashMismatchFrame,
                        inputAckFrame = response.InputAckFrame, inputAckSequence = response.InputAckSequence,
                        pendingActionSequence = response.PendingActionSequence, pendingActionUntil = response.PendingActionUntil,
                        preparation = preparation });
                }
            }
            catch (Exception error)
            {
                if (readEpoch.HasValue)
                {
                    ReaderChanged(readEpoch.Value, false);
                }
                else
                {
                    // 可选录像请求失败只释放本页，实时输入与回执仍由正常通道维护。
                    if (request.operation == DuelAuthority.ArchivePage && IsCurrent(generation))
                    {
                        onReply(null);
                    }
                    else
                    {
                        Fail(generation, "决斗通信中断：" + error.Message);
                    }
                }
            }
            // 请求成功、异常或回执过期都会经过这里，本代请求才负责归还自己的在途状态。
            finally
            {
                if (readEpoch == _readEpoch)
                {
                    _reading = false;
                }
                else if (!readEpoch.HasValue && IsCurrent(generation))
                {
                    _duelInFlight--;
                }
            }
        }

        /// <summary>通过普通请求入口通知服务器离开当前房间。</summary>
        public void Leave()
        {
            StartRequest(5, null);
        }

        /// <summary>在连接已可用且当前传输允许发请求时接单，后续回执按连接代次确认归属。</summary>
        private void StartRequest(int operation, GoRelayCommand command, int localRating = 0)
        {
            if (!Connected || _session == null || _session.IsDisposed || _disposed)
            {
                Error?.Invoke("尚未连接对战服务器。");
                return;
            }
            if (Busy)
            {
                RequestRejected?.Invoke("正在等待服务器回应，请稍后操作。");
                return;
            }
            Busy = true;
            // 业务不能无限挂起，超时后通过重连同步权威结果，禁止自动重发落子。
            _deadline = Time.realtimeSinceStartup + SilenceLimit;
            RequestAsync(operation, command, _generation, localRating).Coroutine();
        }

        /// <summary>每帧由 PvP 服务调用；使用不受暂停影响的时间，不占用单机战斗时钟。</summary>
        public void Poll()
        {
            if (_disposed)
            {
                return;
            }
            if (_deferredFailure != null)
            {
                string reason = _deferredFailure;
                Disconnect(false);
                Error?.Invoke(reason);
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (Busy && now >= _deadline)
            {
                string stage = SwitchingRoute ? "换网交接" : Connected ? "对战请求" :
                    _socketReady ? "服务器登录" : "公网 KCP 建连";
                Fail(_generation, stage + "超时，请检查网络后重连");
                return;
            }
            // 隔离验收没有真实 Socket。换路期间也要等待新握手完成。
            if (!Connected || SwitchingRoute || _session == null)
            {
                return;
            }
            Realtime?.Poll(LinkNow);
            if (Realtime?.Active == true && Realtime.Rtt > 0)
            {
                ExchangeMs = Realtime.Rtt;
            }
            if (now - _lastReply >= SilenceLimit)
            {
                Fail(_generation, "对战主连接连续 15 秒未收到回应。");
                return;
            }
            if (now >= _heartbeatAt && _pendingPings < 3)
            {
                // 正常每两秒保活，已有慢心跳时降低探测频率。
                _heartbeatAt = now + (_pendingPings == 0 ? HeartbeatIntervalSeconds : 4f);
                _pendingPings++;
                HeartbeatAsync(_generation).Coroutine();
            }
        }

        /// <summary>心跳独立收发。旧连接的心跳不能操作新连接的计数和时钟。</summary>
        private async FTask HeartbeatAsync(int generation)
        {
            try
            {
                using var response = await _session.C2G_GoHeartbeatRequest();
                if (IsCurrent(generation) && response.ErrorCode == 0)
                {
                    _lastReply = Time.realtimeSinceStartup;
                }
            }
            catch (Exception)
            {
                // 单次失败由下一次探测兜底，持续无响应由 Poll 统一断线。
            }
            finally
            {
                if (IsCurrent(generation))
                {
                    _pendingPings--;
                }
            }
        }

        /// <summary>接收当前会话的 RPC 结果。只有成功的完整同步可以确认玩家已无原房。</summary>
        private async FTask RequestAsync(int operation, GoRelayCommand command, int generation, int localRating)
        {
            uint code = 0;
            string reason = "";
            GoRelayState state = null;
            try
            {
                // 每个响应都在作用域结束归还；先复制快照，禁止把池消息直接交给长寿命服务。
                switch (operation)
                {
                    case 1:
                    case 2:
                        using (var response = await _session.C2G_GoMatchRequest(operation == 2, localRating))
                        {
                            code = response.ErrorCode;
                            reason = response.Reason;
                            state = response.State?.DeepCopy();
                        }
                        break;
                    case 3:
                        using (var response = await _session.C2G_GoCommandRequest(_roomId, command?.DeepCopy()))
                        {
                            code = response.ErrorCode;
                            reason = response.Reason;
                            state = response.State?.DeepCopy();
                        }
                        break;
                    case 4:
                        using (var response = await _session.C2G_GoSyncRequest())
                        {
                            code = response.ErrorCode;
                            reason = response.Reason;
                            state = response.State?.DeepCopy();
                        }
                        break;
                    case 5:
                        using (var response = await _session.C2G_GoLeaveRequest())
                        {
                            code = response.ErrorCode;
                            reason = response.Reason;
                            state = response.State?.DeepCopy();
                        }
                        break;
                }
                // 发出的请求会跨帧；在提交服务端结果前确认当前会话还需要这条回应。
                if (!IsCurrent(generation))
                {
                    return;
                }
                _lastReply = Time.realtimeSinceStartup;
                Busy = false;
                if (state != null)
                {
                    Receive(state, confirmsMembership: operation == 4 && code == 0);
                }
                if (code != 0)
                {
                    RequestRejected?.Invoke(string.IsNullOrEmpty(reason) ? "服务器拒绝了本次请求。" : reason);
                }
            }
            catch (Exception exception)
            {
                Fail(generation, "服务器通信中断：" + exception.Message);
            }
        }

        /// <summary>只转发属于当前会话的服务端推送，旧连接上的状态不交给业务层。</summary>
        internal void Receive(Session session, GoRelayState state)
        {
            // Fail 先撤销代次，Poll 才能安全销毁底层对象。期间同一引用也不能再交付推送。
            if (!_disposed && _deferredFailure == null && session != null && !session.IsDisposed && _session == session)
            {
                _lastReply = Time.realtimeSinceStartup;
                Receive(state);
            }
        }

        /// <summary>聊天不占用落子请求的忙标记，失败只通知输入框。</summary>
        internal void Chat(string room, string text, Action<bool> done)
        {
            ChatAsync(room, text, _generation, done).Coroutine();
        }

        /// <summary>仅接受同一代连接的成功回执，不能让旧房间的回调写入新棋局。</summary>
        private async FTask ChatAsync(string room, string text, int generation, Action<bool> done)
        {
            bool sent = false;
            try
            {
                using var reply = await _session.C2G_GoCommandRequest(room, new GoRelayCommand { Kind = -1, Payload = text });
                sent = IsCurrent(generation) && reply.ErrorCode == 0 && room == _roomId;
            }
            catch (Exception)
            {
                // 心跳负责断线处理，聊天失败不触发补谱。
                sent = false;
            }
            done(sent);
        }

        /// <summary>复制并转交快照，房间路由由服务校验后提交。</summary>
        private void Receive(GoRelayState state, bool confirmsMembership = false)
        {
            if (state == null)
            {
                return;
            }
            StateReceived?.Invoke(state.DeepCopy(), confirmsMembership);
        }

        /// <summary>保存服务已确认的房间，供后续命令和决斗 RPC 发送。</summary>
        internal void ConfirmRoom(string roomId)
        {
            _roomId = roomId;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>启用隔离的已连状态，保留真实入站路径并停用 Socket 心跳。</summary>
        internal void ConnectRoomFixture()
        {
            Connected = true;
            _heartbeatAt = float.PositiveInfinity;
        }

        /// <summary>模拟当前入站及已排队的旧会话回调，验证生产接收门禁。</summary>
        internal Action<GoRelayState> RoomFixtureReceiver()
        {
            Action<GoRelayState, bool> queued = StateReceived;
            return state =>
            {
                if (_disposed)
                {
                    queued?.Invoke(state.DeepCopy(), false);
                }
                else
                {
                    Receive(state);
                }
            };
        }

        /// <summary>只读验证已确认的 RPC 路由没有被旧包改写。</summary>
        internal string RoomFixtureRoute => _roomId;

        /// <summary>让验收会话走正常退房等待，无需尝试对不存在的 Socket 发包。</summary>
        internal void DisconnectRoomFixture()
        {
            if (_session == null)
            {
                Connected = false;
            }
        }
#endif

        /// <summary>校验回执仍属于当前连接代次且传输实例尚未释放。</summary>
        private bool IsCurrent(int generation)
        {
            return generation == _generation && !_disposed;
        }

        /// <summary>为当前连接登记失败原因，把资源释放推迟到退出底层网络回调以后。</summary>
        private void Fail(int generation, string reason)
        {
            if (!IsCurrent(generation))
            {
                return;
            }
            // KCP的断开回调仍位于网络实体Dispose栈中，此处销毁Runtime会再次Dispose同一实体。
            // 先使所有旧回调失效，实际销毁延迟到服务下一次Poll，避开Fantasy.Update的重入栈。
            ++_generation;
            Connected = false;
            Busy = false;
            _deferredFailure = reason;
        }

        /// <summary>切断当前通信，递增连接代次并清掉待交付状态，按调用参数决定是否最终释放。</summary>
        private void Disconnect(bool dispose)
        {
            _deferredFailure = null;
            CloseStream();
            ReleaseRoutes();
            CloseReader();
            _readTicket = "";
            _primaryAt = _nextRead = 0;
            ReaderReplies = 0;
            _duelInFlight = 0;
            _pendingPings = 0;
            ++_generation;
            Connected = false;
            Busy = false;
            _disposed = dispose;
            if (Active == this)
            {
                Active = null;
                Runtime.OnDestroy();
            }
            _session = null;
            _roomId = "";
        }

        /// <summary>结束通信并去掉业务订阅，保证后续网络回调无法触达已退出的对战页面。</summary>
        public void Dispose()
        {
            Disconnect(true);
            StateReceived = null;
            Error = null;
            RequestRejected = null;
        }

        /// <summary>拆出显式填写的主机和端口。格式预检无网络副作用，域名交由 Fantasy 在连接时解析。</summary>
        internal static bool TryParseEndpoint(string endpoint, out string host, out int port)
        {
            host = string.Empty;
            port = 0;
            string value = (endpoint ?? string.Empty).Trim();
            int separator = value.LastIndexOf(':');
            if (separator <= 0 || separator > 254 ||
                !ushort.TryParse(value.Substring(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out ushort parsedPort) ||
                parsedPort == 0)
            {
                return false;
            }

            // IPv6 必须带方括号以区分地址中的冒号，保留括号供 Fantasy 拼接网络地址。
            string candidate = value.Substring(0, separator);
            UriHostNameType hostType = Uri.CheckHostName(candidate);
            if (hostType != UriHostNameType.Dns && hostType != UriHostNameType.IPv4 &&
                !(hostType == UriHostNameType.IPv6 && candidate[0] == '[' && candidate[candidate.Length - 1] == ']'))
            {
                return false;
            }
            host = candidate;
            port = parsedPort;
            return true;
        }
    }
}
