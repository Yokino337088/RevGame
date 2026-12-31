using System;
using System.Collections.Generic;
using System.Diagnostics;
using Fantasy;
using Revolution;
using RevGame.Pvp.Networking;
using UnityEngine;

namespace RevGame.Pvp
{
    /// <summary>列出对战会话用对战连接模式区分的各个取值。</summary>
    public enum PvpConnectionMode {
        // 表示对战连接模式的本地取值。
        Local,
        // 表示对战连接模式的服务端取值。
        Server,
        // 表示对战连接模式的局域网取值。
        Lan }

    /// <summary>非池化的棋谱副本。网络消息属于Fantasy消息池，收到后复制这些字段，不能跨帧持有消息对象。</summary>
    [Serializable]
    public sealed class PvpMove
    {
        /// <summary>保存时序，供对战会话读取；保存阵营，供对战会话读取；记录对战移动采用的分类，供后续分支选择；对战会话使用的 X 轴坐标；对战会话使用的 Y 轴坐标。</summary>
        public int sequence, side, kind, x, y;
        /// <summary>保存已耗时间毫秒，供对战会话读取。</summary>
        public long elapsedMs;
        /// <summary>保存之前，供对战会话读取；保存之后，供对战会话读取。</summary>
        public string before, after;
    }

    /// <summary>局域网只传小型确定性命令。版本/规则先握手，重同步先完整校验，再原子替换本地棋局。</summary>
    [Serializable]
    internal sealed class PvpLanMessage
    {
        // 业务分流标记。决斗的 challenge、start、input、frame 走决斗专属分支。
        public string type;
        // 当前玩法的握手结构版本。决斗原生规则另由 duelRequest 的指纹校验。
        public string version;
        // 只有双方都允许开发决斗时才开放测试入口，旧端缺省为关闭。
        public bool duelTest;
        // 围棋握手发送规则，棋局挑战发送棋盘指纹，独立决斗握手由邀请方发送新局号。
        public string rules;
        // 握手昵称、聊天正文或决斗局号，含义由 type 决定。
        public string name;
        // 单手围棋动作。决斗开始后不再接纳。
        public PvpMove move;
        // 围棋补棋谱分片，决斗补帧使用 duelReply。
        public List<PvpMove> moves;
        // 围棋分片起始下标，从零开始。
        public int from;
        // 完整棋谱的总条数，用于确认所有分片已到达。
        public int total;
        // P2P 信封中用于能力声明、就绪和战斗输入的请求数据。
        public RevGame.Pvp.Duel.DuelRequest duelRequest;
        // P2P 宿主返回的就绪掩码、连续整帧及接收方自己的封帧回执。
        public RevGame.Pvp.Duel.DuelReply duelReply;
    }

    /// <summary>
    /// 九路围棋和决斗的会话所有者。与六章BattleService、无尽EndlessService没有数据依赖。
    /// 网络只在进入本模式后创建；失败写Status并保留返回按钮，绝不重启Bootstrap或清其它游戏域。
    /// </summary>
    public sealed partial class PvpService : IDisposable
    {
        /// <summary>协议版本的统一取值，在对战会话内复用。</summary>
        public const string ProtocolVersion = GoCore.MatchProtocolVersion;
        /// <summary>查找本地评分键时使用的固定键值。</summary>
        private const string LocalRatingKey = "RevGame.Pvp.OnlineRating.v1";
        /// <summary>仅保存本机最近握手成功的服务器地址。没有记录时，匹配页留空。</summary>
        private const string LastServerAddressKey = "RevGame.Pvp.LastServerAddress.v1";
        /// <summary>初始评分的统一取值，在对战会话内复用。</summary>
        private const int InitialRating = 1500;
        /// <summary>下限评分的统一取值，在对战会话内复用。</summary>
        private const int MinRating = 100;
        /// <summary>上限评分的统一取值，在对战会话内复用。</summary>
        private const int MaxRating = 3000;
        /// <summary>读取当前配置，由所属对象在状态变化时更新。</summary>
        public PvpConfig Config { get; private set; }
        /// <summary>读取当前核心，由所属对象在状态变化时更新。</summary>
        public GoCore Core { get; private set; }
        /// <summary>读取当前模式，由所属对象在状态变化时更新。</summary>
        public PvpConnectionMode Mode { get; private set; }
        /// <summary>读取当前我方阵营，由所属对象在状态变化时更新。</summary>
        public GoSide MySide { get; private set; }
        /// <summary>读取当前状态，由所属对象在状态变化时更新。</summary>
        public string Status { get; private set; } = "请选择对战方式";
        /// <summary>读取当前黑方名称，由所属对象在状态变化时更新。</summary>
        public string BlackName { get; private set; } = "黑方";
        /// <summary>读取当前白方名称，由所属对象在状态变化时更新。</summary>
        public string WhiteName { get; private set; } = "白方";
        /// <summary>读取当前昵称，由所属对象在状态变化时更新。</summary>
        public string Nickname { get; private set; }
        /// <summary>当前连接尝试使用的地址，供同一会话重连。</summary>
        public string Endpoint { get; private set; }
        /// <summary>匹配页打开时读取最近一次成功地址，缺失或格式无效时返回空字符串。</summary>
        internal string LastSuccessfulServerAddress
        {
            get
            {
                string saved = PlayerPrefs.GetString(_serverAddressPreferenceKey, string.Empty);
                return FantasyGoTransport.TryParseEndpoint(saved, out _, out _) ? saved.Trim() : string.Empty;
            }
        }
        /// <summary>跟踪对战会话的已排队是否成立。</summary>
        public bool Queued { get; private set; }
        /// <summary>跟踪对战会话的已连接是否成立。</summary>
        public bool Connected { get; private set; }
        /// <summary>本地人机由服务推进白方，UI/视图不能代替AI提交规则。</summary>
        public bool IsComputerGame { get; private set; }
        /// <summary>队列已耗时间，单位为秒。</summary>
        public double QueueElapsedSeconds { get { return Queued ? Math.Max(0, _clock.Elapsed.TotalSeconds - _queueStarted) : 0; } }
        /// <summary>保存电脑棋手提示的一组值，由对战会话按索引使用。</summary>
        private readonly GoHint[] _computerHints = new GoHint[3];
        /// <summary>对战会话用来判定电脑棋手时刻的时间点。</summary>
        private double _computerAt;
        /// <summary>保留最近一次连接失败，交互提示刷新不能覆盖故障诊断；不含身份令牌。</summary>
        public string LastNetworkError { get; private set; } = string.Empty;
        /// <summary>跟踪对战会话的提示可见是否成立。</summary>
        public bool HintsVisible { get; private set; } = true;
        /// <summary>读取当前已选点位，由所属对象在状态变化时更新。</summary>
        public int SelectedPoint { get; private set; } = -1;
        /// <summary>读取当前修订序号，由所属对象在状态变化时更新。</summary>
        public int Revision { get; private set; }
        /// <summary>读取当前预览文字，由所属对象在状态变化时更新。</summary>
        public string PreviewText { get; private set; } = "点击格子落子";
        /// <summary>当前会话已接纳的房间身份，离场后清空。</summary>
        public string RoomId { get; private set; } = "";
        /// <summary>读取当前局域网，由所属对象在状态变化时更新。</summary>
        public LanPeerTransport Lan { get; private set; }
        /// <summary>收集对战会话当前使用的移动条目。</summary>
        public IReadOnlyList<PvpMove> Moves { get { return _moves; } }
        /// <summary>收集对战会话当前使用的移动条目。</summary>
        private readonly List<PvpMove> _moves = new List<PvpMove>();
        /// <summary>保存计时，供对战会话读取。</summary>
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        /// <summary>保存手番已开始，供对战会话读取；保存队列已开始，供对战会话读取。</summary>
        private double _turnStarted, _queueStarted;
        /// <summary>保存服务端，供对战会话读取。</summary>
        private FantasyGoTransport _server;
        /// <summary>进入围棋场景时选定的地址偏好键。隔离验收使用独立的本机记录。</summary>
        private string _serverAddressPreferenceKey = LastServerAddressKey;
        /// <summary>保存续接令牌，供对战会话读取。</summary>
        private string _resumeToken = "";
        // 服务跨场景常驻。同地址、昵称及规则可复用连接令牌，棋力由独立的本机存档保存。
        private (string Endpoint, string Nickname, string Rules, string Kind, string Token) _matchIdentity;
        /// <summary>跟踪对战会话的已释放是否成立；跟踪对战会话的等待中是否成立；跟踪对战会话的局域网身份握手是否成立。</summary>
        private bool _disposed, _awaiting, _lanHello;
        // 一个尚未回执的命令只占一个序号；旧状态推送不能把它误当作已完成，也不能因此允许连续下两手。
        private int _pendingSequence;
        /// <summary>跟踪对战会话的恢复中服务端是否成立。</summary>
        private bool _recoveringServer;
        /// <summary>普通服务器掉线后的重试次数，手动连接或权威恢复成功时归零。</summary>
        public int ServerRetryCount { get; private set; }
        /// <summary>下一次重连的单调时刻，负数表示未安排。决斗由自己的恢复窗口负责。</summary>
        private double _retryAt = -1;
        // 仅在自动重连期间携带原排队期限，取消、主动切服或离开时清除。
        private double _restoreQueueUntil;
        // 取消请求发出后到回包之间，断线也不能重新申请匹配。
        private bool _cancelMatchPending;
        // 增量先到或本地缺少前序时，在当前 RPC 完成后请求一份完整棋谱。
        private bool _needsServerSync;
        /// <summary>权威字段缺失时禁止操作，直到合法完整快照恢复。</summary>
        private bool _roomStateIncomplete;
        /// <summary>尚未校验完整的新房身份，用于拒绝其它房间的迟到数据。</summary>
        private string _pendingRoomId = string.Empty;
        /// <summary>对战会话用来判定服务端同步重试时刻的时间点。</summary>
        private double _serverSyncRetryAt;
        /// <summary>保存围棋计时，供对战会话读取。</summary>
        private GoClock _goClock;
        /// <summary>跟踪对战会话的离开中是否成立；跟踪对战会话的离开已发送是否成立。</summary>
        private bool _leaving, _leaveSent;
        /// <summary>保存离开截止时间，供对战会话读取；保存离开最早，供对战会话读取。</summary>
        private double _leaveDeadline, _leaveEarliest;
        /// <summary>收集对战会话当前使用的同步待发送条目。</summary>
        private readonly Queue<PvpLanMessage> _syncOutgoing = new Queue<PvpLanMessage>();
        /// <summary>收集对战会话当前使用的同步移动条目。</summary>
        private List<PvpMove> _syncMoves;
        /// <summary>保存同步总量，供对战会话读取。</summary>
        private int _syncTotal;

        /// <summary>进入围棋场景时提交已加载的模式配置，并选择玩家或隔离验收的地址存储。</summary>
        public void Begin(PvpConfig config, bool isolateServerAddress = false)
        {
            Dispose();
            _disposed = false;
            Config = config;
            _serverAddressPreferenceKey = isolateServerAddress ? LastServerAddressKey + ".Isolated" : LastServerAddressKey;
            Core = null;
            _moves.Clear();
            HintsVisible = true;
            SelectedPoint = -1;
            ResetPresentation();
            Status = "请选择一种对战方式";
            Revision++;
        }

        /// <summary>启动本地。</summary>
        public void StartLocal()
        {
            StartLocalGame(false);
        }

        /// <summary>启动电脑棋手。</summary>
        public void StartComputer()
        {
            StartLocalGame(true);
        }

        /// <summary>先确定座位和终局规则，再创建新棋盘，重开不会沿用上一局的规则。</summary>
        private void StartLocalGame(bool computer)
        {
            if (_leaving)
            {
                return;
            }
            CloseConnection();
            ClearChat();
            RoomId = string.Empty;
            Mode = PvpConnectionMode.Local;
            IsComputerGame = computer;
            MySide = computer ? GoSide.Black : GoSide.Empty;
            BlackName = computer ? "你 · 黑方" : "本地黑方";
            WhiteName = computer ? "棋盘助手 · 白方" : "本地白方";
            NewGame();
            Status = computer ? "本地人机 · 你执黑先行" : "本地双人练习 · 双方轮流落子";
        }

        /// <summary>服务器握手开始到取得权威回包之间为真，与已连通后的普通请求分开。</summary>
        public bool ServerHandshakePending => Mode == PvpConnectionMode.Server && !_leaving &&
            _server is { Busy: true, Connected: false };

        /// <summary>预检并建立连接。同地址的在途握手共享原请求，正式连通仍由 Connected 表示。</summary>
        public bool StartServer(string endpoint, string nickname)
        {
            if (_disposed || _leaving)
            {
                return false;
            }
            if (ServerHandshakePending)
            {
                // 已发出的握手保留原请求和超时。切换地址须先显式取消，旧回包不能交给新地址。
                return string.Equals(Endpoint, (endpoint ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
            }
            if (!FantasyGoTransport.TryParseEndpoint(endpoint, out string host, out int port))
            {
                // 格式检查在切换连接之前，错填地址时仍可沿用当前会话。
                Status = "服务器地址格式有误，请填写域名:端口或 IP:端口（端口 1–65535）";
                Revision++;
                return false;
            }
            return ConnectServer(endpoint, nickname, host, port, 0);
        }

        /// <summary>自动重试沿用原身份。清理旧传输后再记录次数，避免失败回调重复排期。</summary>
        private bool ConnectServer(string endpoint, string nickname, string host, int port, int attempt)
        {
            double restoreUntil = attempt > 0 ? _restoreQueueUntil : 0;
            FantasyGoTransport connection = PrepareServerConnection(endpoint, nickname);
            _restoreQueueUntil = restoreUntil;
            ServerRetryCount = attempt;
            if (attempt > 0)
            {
                Status = $"正在自动重连（{attempt}/8）…";
            }
            connection.Connect(host, port, Nickname, Config.RulesJson, Config.rookie ? "rookie" : "advanced",
                _resumeToken, allowNewIdentity: attempt == 0 && !_recoveringServer);
            return true;
        }

        /// <summary>撤销匹配页的初始握手，保留页面输入。已进房的重连由对局退场契约处理。</summary>
        public bool CancelServerConnection()
        {
            if (_disposed || !ServerHandshakePending || Core != null)
            {
                return false;
            }

            CloseConnection();
            Status = "已取消连接，可重新连接";
            Revision++;
            return true;
        }

        /// <summary>
        /// 通过现有的连接协议恢复房间。调用方取消只结束观察，连接归服务并由真实域退场收尾。
        /// 连接被替代时原请求不能向新房间反馈成功。
        /// </summary>
        public async RevTask<bool> ReconnectAsync(RevCancellationToken token)
        {
            token.ThrowIfCancelled();
            if (!RoomSnapshot.Allows(PvpRoomAction.Reconnect))
            {
                return false;
            }
            StartServer(Endpoint, Nickname);
            FantasyGoTransport current = _server;
            while (current != null && ReferenceEquals(current, _server) && current.Busy)
            {
                token.ThrowIfCancelled();
                await RevTaskScheduler.NextFrame();
            }
            token.ThrowIfCancelled();
            return current != null && ReferenceEquals(current, _server) && Connected && !_needsServerSync;
        }

        /// <summary>切换连接所有权并绑定回调。新会话先清旧房身份，再等待权威回包。</summary>
        private FantasyGoTransport PrepareServerConnection(string endpoint, string nickname)
        {
            if (_leaving)
            {
                return null;
            }
            string requestedEndpoint = (endpoint ?? string.Empty).Trim();
            bool resume = Mode == PvpConnectionMode.Server && Core != null && !string.IsNullOrEmpty(_resumeToken) && requestedEndpoint == Endpoint;
            // 只有原地址、原身份且仍持有有效决斗内核时才保留执行进度，其他入口照常清场。
            CloseConnection(resume && CanResumeDuel);
            Mode = PvpConnectionMode.Server;
            Endpoint = requestedEndpoint;
            Nickname = CleanName(nickname);
            string kind = Config.rookie ? "rookie" : "advanced";
            _recoveringServer = resume;
            if (!resume)
            {
                ClearChat();
                RoomId = string.Empty;
                MySide = GoSide.Empty;
                BlackName = "黑方";
                WhiteName = "白方";
                Core = null;
                _moves.Clear();
                _resumeToken = (_matchIdentity.Endpoint, _matchIdentity.Nickname, _matchIdentity.Rules, _matchIdentity.Kind) ==
                    (Endpoint, Nickname, Config.RulesJson, kind) ? _matchIdentity.Token : string.Empty;
                ResetPresentation();
            }
            Status = resume ? "正在恢复服务器对局，原有棋谱与思考时间已保留…" : "正在连接匹配服务器…";
            var connection = new FantasyGoTransport();
            _server = connection;
            connection.OnFrames = ReceiveDuelFrames;
            connection.StateReceived += (state, confirmsMembership) => ReceiveServer(connection, state, confirmsMembership);
            connection.Error += reason =>
            {
                if (ReferenceEquals(connection, _server))
                {
                    // 服务端在断开时退队。只延续已确认的排队，不延长原等待窗口。
                    if (Queued && !_cancelMatchPending && Core == null)
                    {
                        _restoreQueueUntil = _queueStarted + Config.matchTimeoutSeconds;
                    }
                    OnNetworkError(reason);
                    // 只处理已认证传输的错误，棋谱校验失败、房间关闭等业务拒绝不触发自动重试。
                    if (!_disposed && !_leaving && DuelId.Length == 0 && Mode == PvpConnectionMode.Server &&
                        !string.IsNullOrEmpty(_resumeToken) && ServerRetryCount < 8)
                    {
                        int delay = ServerRetryCount == 0 ? 0 : 1 << Math.Min(3, ServerRetryCount - 1);
                        _retryAt = _clock.Elapsed.TotalSeconds + delay;
                        Status = $"网络波动，{delay} 秒后自动重连（{ServerRetryCount + 1}/8）";
                    }
                }
            };
            connection.RequestRejected += reason =>
            {
                if (ReferenceEquals(connection, _server))
                {
                    OnRequestRejected(reason);
                }
            };
            Revision++;
            return connection;
        }

        /// <summary>沿同一入口开始或取消匹配，并复核房间快照使用的门禁。</summary>
        public void Match()
        {
            string blocked = MatchBlockReason();
            if (blocked.Length != 0)
            {
                Status = MatchReasonText(blocked);
                return;
            }
            _cancelMatchPending = Queued;
            _server.Match(Queued, Queued ? 0 : ReadLocalRating(out _));
            if (!Queued)
            {
                _queueStarted = _clock.Elapsed.TotalSeconds;
            }
        }

        /// <summary>原搜索按钮始终重新查找围棋棋友，清除前一次决斗搜索模式。</summary>
        public void StartLan(string nickname)
        {
            SearchLan(nickname, false);
        }

        /// <summary>只改变本轮主动搜索将发出的邀请，接收其它玩家的邀请仍以对方票据为准。</summary>
        public void StartLanDuel(string nickname)
        {
            SearchLan(nickname, true);
        }

        /// <summary>刷新优先沿用监听和本机身份。连接被占用时保持旧模式，不触碰已接受的对局。</summary>
        private void SearchLan(string nickname, bool duel)
        {
            if (_leaving || DuelId.Length != 0)
            {
                return;
            }
            if (Lan?.IsDiscovering == true)
            {
                string name = CleanName(nickname);
                if (Lan.StartSearching(name, out string reason, duel))
                {
                    Nickname = name;
                }
                else
                {
                    Status = reason;
                    Revision++;
                }
                return;
            }
            StartLan(nickname, loopbackOnly: false, duel: duel);
        }

        /// <summary>创建本轮局域网发现。同机验收可限制广播范围，主动搜索明确选择玩法，被动接收同时兼容两种邀请。</summary>
        internal void StartLan(string nickname, bool loopbackOnly, bool listenOnly = false, bool duel = false)
        {
            if (_leaving)
            {
                return;
            }
            CloseConnection();
            ClearChat();
            RoomId = string.Empty;
            Mode = PvpConnectionMode.Lan;
            Nickname = CleanName(nickname);
            Core = null;
            _moves.Clear();
            var options = new LanPeerOptions(Config.discoveryPort, Config.announceSeconds, Config.peerExpirySeconds,
                Config.invitationTimeoutSeconds, Config.connectTimeoutSeconds, loopbackOnly);
            AttachLan(new LanPeerTransport(options));
            if (!Lan.StartDiscovery(Nickname, out string reason, listenOnly, resumeListener: listenOnly && LobbyLanAllowed, duel: duel))
            {
                Status = reason;
            }
            else
            {
                Status = Lan.Status;
            }
            Revision++;
        }
        /// <summary>新搜索与大厅接管共用同一套状态、直连和桥接消息回调。</summary>
        private void AttachLan(LanPeerTransport transport)
        {
            Lan = transport;
            Lan.Connected += OnLanConnected;
            Lan.PayloadReceived += ReceiveLan;
            Lan.Disconnected += OnNetworkError;
            Lan.Changed += OnLanStatusChanged;
        }
        /// <summary>仅在等待邀请时同步发现状态。传输就绪后的握手、决斗与错误提示不能被设备广播覆盖。</summary>
        private void OnLanStatusChanged()
        {
            if (Lan != null && !Lan.IsConnected && Core == null && DuelId.Length == 0)
            {
                Status = Lan.Status;
                Revision++;
            }
        }

        /// <summary>提交邀请。即时拒绝也更新同一份界面状态，避免保留上一条搜索提示。</summary>
        public bool Invite(string peerId)
        {
            string reason = "请先搜索局域网设备";
            bool accepted = Lan != null && Lan.Invite(peerId, out reason);
            if (!accepted)
            {
                Status = reason;
                Revision++;
            }
            return accepted;
        }
        /// <summary>返回对战会话的回执邀请结果。</summary>
        public bool ReplyInvitation(bool accept)
        {
            string reason = "当前没有可回复的局域网邀请";
            bool accepted = Lan != null && Lan.ReplyInvitation(accept, out reason);
            if (!accepted)
            {
                Status = reason;
            }
            return accepted;
        }
        /// <summary>按票据选定唯一握手类型。普通棋局核对场次，决斗专局交换原生规则指纹和独立局号。</summary>
        private void OnLanConnected(bool isHost)
        {
            MySide = isHost ? GoSide.Black : GoSide.White;
            _lanHello = false;
            _lanHelloDeadline = _clock.Elapsed.TotalSeconds + Config.connectTimeoutSeconds;
            if (Lan.DuelInvitation)
            {
                BeginLanDuelHandshake(isHost);
                return;
            }
            SendLan(new PvpLanMessage { type = "hello", duelTest = DuelTestEnabled, version = ProtocolVersion, rules = Config.RulesJson, name = Nickname,
                duelRequest = DuelRequestFor(RevGame.Pvp.Duel.DuelAuthority.Read) });
            Status = "正在核对双方规则版本…";
            Revision++;
        }

        /// <summary>在 PvP 域轮询时先检查票据模式。独立决斗不进入围棋分支，棋局中发起的挑战仍使用原有规则。</summary>
        private void ReceiveLan(string payload)
        {
            if (_leaving)
            {
                // 已在退房期间，即使迟来的握手通过也不能重新创建棋盘或申请切入决斗。
                return;
            }
            try
            {
                PvpLanMessage message = JsonUtility.FromJson<PvpLanMessage>(payload);
                if (message == null)
                {
                    throw new InvalidOperationException("局域网消息为空");
                }
                if (Lan.DuelInvitation)
                {
                    ReceiveInvitedDuel(message);
                    return;
                }
                if (message.type == "hello")
                {
                    if (_lanHello || message.version != ProtocolVersion || message.rules != Config.RulesJson)
                    {
                        throw new InvalidOperationException("双方版本或场次规则不一致，请使用同一版本和场次");
                    }
                    _lanHello = true;
                    _lanPeerAllowsTest = message.duelTest;
                    _duelPeerCompatible = message.duelRequest?.fingerprint == RevGame.Pvp.Duel.DuelAuthority.NetworkFingerprint;
                    BlackName = MySide == GoSide.Black ? Nickname : CleanName(message.name);
                    WhiteName = MySide == GoSide.White ? Nickname : CleanName(message.name);
                    NewGame();
                    Connected = true;
                    Status = Lan.UsesBridge ? "局域网桥接成功 · 黑先白后" : "局域网直连成功 · 黑先白后";
                    return;
                }
                if (!_lanHello || Core == null)
                {
                    throw new InvalidOperationException("尚未完成规则握手");
                }
                // 先路由决斗消息。进入决斗后不再接纳迟到的围棋落子。
                if (message.type == "chat")
                {
                    ReceiveChat(message.name);
                    return;
                }
                if (ReceiveLanDuel(message) || (DuelId.Length != 0 && message.type == "move"))
                {
                    return;
                }
                if (message.type == "move")
                {
                    if (message.move == null || message.move.side == (int)MySide)
                    {
                        throw new InvalidOperationException("对方棋子身份错误");
                    }
                    if (message.move.sequence <= Core.Sequence)
                    {
                        return;
                    }
                    if (!ApplyMove(message.move, out string reason))
                    {
                        Status = "棋谱校验失败：" + reason;
                        SendLan(new PvpLanMessage { type = "sync-request" });
                        Connected = false;
                    }
                }
                else if (message.type == "sync-request")
                {
                    if (_moves.Count == 0)
                    {
                        SendLan(new PvpLanMessage { type = "sync", from = 0, total = 0, moves = new List<PvpMove>() });
                    }
                    // 每片最多20条，保持在UTP单消息上限内；接收方收齐后才替换，避免部分棋谱落屏。
                    for (int first = 0; first < _moves.Count; first += 20)
                    {
                        _syncOutgoing.Enqueue(new PvpLanMessage { type = "sync", from = first, total = _moves.Count,
                            moves = _moves.GetRange(first, Math.Min(20, _moves.Count - first)) });
                    }
                }
                else if (message.type == "sync")
                {
                    if (message.total < _moves.Count || message.total > 4096 || message.moves == null || message.moves.Count > 20)
                    {
                        throw new InvalidOperationException("重同步棋谱长度非法");
                    }
                    if (message.from == 0)
                    {
                        _syncMoves = new List<PvpMove>();
                        _syncTotal = message.total;
                    }
                    if (_syncMoves == null || message.total != _syncTotal || message.from != _syncMoves.Count || message.from + message.moves.Count > message.total)
                    {
                        throw new InvalidOperationException("重同步分片顺序非法");
                    }
                    _syncMoves.AddRange(message.moves);
                    if (_syncMoves.Count == message.total)
                    {
                        ValidatePrefix(_syncMoves);
                        ReplaceHistory(_syncMoves);
                        _syncMoves = null;
                        Connected = true;
                        Status = "棋谱已重新同步";
                    }
                }
                else if (message.type == "leave")
                {
                    OnNetworkError("对方已离开对局，可返回模式选择");
                }
            }
            catch (Exception error)
            {
                string reason = "局域网消息被拒绝：" + error.Message;
                if (!_lanHello)
                {
                    // 握手失败后主动退回搜索，避免已接通的底层连接锁住搜索按钮。
                    Lan.RejectHandshake(reason);
                    return;
                }
                OnNetworkError(reason);
            }
        }
        // 返回消息是否进入可靠队列。失败时通知业务连接已不可用。
        private bool SendLan(PvpLanMessage message)
        {
            string reason = "局域网连接已关闭";
            if (Lan == null || !Lan.Send(JsonUtility.ToJson(message), out reason))
            {
                OnNetworkError(Lan == null ? "局域网连接已关闭" : reason);
                return false;
            }
            return true;
        }

        /// <summary>校验会话、房间和棋谱后再提交。缺关键字段时保留已确认棋局并等完整同步。</summary>
        private void ReceiveServer(FantasyGoTransport connection, GoRelayState state, bool confirmsMembership)
        {
            if (_disposed || _leaving || !ReferenceEquals(connection, _server) || state == null)
            {
                return;
            }

            string roomId = state.RoomId ?? string.Empty;
            // 消息不带棋谱，必须先于快照校验分流。
            if (state.Phase == "chat")
            {
                if (Mode == PvpConnectionMode.Server && RoomId.Length != 0 && RoomId == roomId)
                {
                    ReceiveChat(state.Reason);
                }
                return;
            }
            if (_coldPending && (_journal == null || roomId != _journal.room || state.DuelId != roomId ||
                state.MySide != _journal.side))
            {
                ForgetColdDuel();
                OnNetworkError("原房间或席位已变化。");
                return;
            }
            if (_duelRecovering && (roomId != RoomId || state.DuelId != DuelId || state.MySide != (int)MySide))
            {
                SetDuelError("重连房间、席位或决斗编号不匹配。");
                return;
            }
            string expectedRoom = string.IsNullOrEmpty(RoomId) ? _pendingRoomId : RoomId;
            bool lobbyPhase = state.Phase == "idle" || state.Phase == "queued";
            if (expectedRoom.Length != 0 && roomId != expectedRoom && (roomId.Length != 0 || lobbyPhase))
            {
                // 握手/完整同步能证明原房已经消失。普通推送的旧大厅快照则不能改变现房的身份。
                if (confirmsMembership && roomId.Length == 0 && lobbyPhase)
                {
                    if (RoomId.Length != 0)
                    {
                        _roomStateIncomplete = _needsServerSync = false;
                        OnNetworkError("服务器已关闭原房间，请返回后重新匹配");
                        return;
                    }
                    _pendingRoomId = string.Empty;
                    _roomStateIncomplete = _needsServerSync = false;
                }
                else
                {
                    return;
                }
            }
            try
            {
                if (roomId.Length == 0 && lobbyPhase)
                {
                    // 仅重连握手能证明旧队列已丢失。先消费意图，防止重复回包触发第二次匹配。
                    bool restore = confirmsMembership && ServerRetryCount > 0 && !Connected &&
                        _restoreQueueUntil > _clock.Elapsed.TotalSeconds && state.Phase == "idle" &&
                        string.IsNullOrEmpty(state.Reason);
                    AdoptServerConnection(connection);
                    Queued = state.Phase == "queued";
                    if (restore)
                    {
                        Match();
                        Revision++;
                        return;
                    }
                    Status = !string.IsNullOrEmpty(state.Reason) ? state.Reason : Queued ? "正在匹配，可随时取消" : "服务器已连接";
                    Revision++;
                    return;
                }

                if (roomId.Length == 0 || lobbyPhase || string.IsNullOrEmpty(state.Phase) || string.IsNullOrEmpty(state.CoreVersion)
                    || string.IsNullOrEmpty(state.RulesJson) || state.MySide == (int)GoSide.Empty || state.Commands == null)
                {
                    _pendingRoomId = expectedRoom.Length == 0 ? roomId : expectedRoom;
                    _roomStateIncomplete = _needsServerSync = true;
                    AdoptServerConnection(connection);
                    Queued = false;
                    SelectedPoint = -1;
                    CancelHint();
                    Status = "房间状态不完整，正在请求完整同步";
                    Revision++;
                    return;
                }
                bool delta = state.BaseSequence > 0;
                if (delta && (RoomId != roomId || Core == null || state.BaseSequence > Core.Sequence || _roomStateIncomplete))
                {
                    _needsServerSync = true;
                    return;
                }
                if (!delta && state.Commands.Count < _moves.Count)
                {
                    return; // 同一房间的完整旧前缀也不能回退棋局或状态。
                }
                if (state.CoreVersion != ProtocolVersion || state.RulesJson != Config.RulesJson)
                {
                    throw new InvalidOperationException("服务器房间的规则版本不匹配");
                }
                var side = (GoSide)state.MySide;
                if ((side != GoSide.Black && side != GoSide.White) || (RoomId == roomId && Core != null && MySide != side))
                {
                    throw new InvalidOperationException("服务器房间的棋子身份无效");
                }
                if (delta)
                {
                    ApplyServerDelta(state);
                }
                else
                {
                    var history = new List<PvpMove>(state.Commands.Count);
                    foreach (GoRelayCommand command in state.Commands)
                    {
                        history.Add(ToMove(command));
                    }
                    ValidatePrefix(history);
                    ReplaceHistory(history);
                }
                // 身份与路由要晚于棋谱校验。昵称是可选字段，展示层按座位兜底。
                bool restored = _roomStateIncomplete;
                bool joined = RoomId.Length == 0;
                if (joined)
                {
                    ResetAgentRound();
                }
                AdoptServerConnection(connection);
                Queued = false;
                if (RoomId != roomId)
                {
                    ClearChat();
                }
                RoomId = roomId;
                connection.ConfirmRoom(roomId);
                MySide = side;
                BlackName = state.BlackName;
                WhiteName = state.WhiteName;
                _pendingRoomId = string.Empty;
                if (!delta)
                {
                    _roomStateIncomplete = _needsServerSync = false;
                }
                if (!string.IsNullOrEmpty(state.Reason))
                {
                    Status = state.Reason;
                }
                else if (restored || joined)
                {
                    Status = restored ? "房间状态已同步" : "已进入房间";
                }
                _awaiting = _pendingSequence > Core.Sequence;
                if (!_awaiting)
                {
                    if (Status == "正在同步落子…")
                    {
                        Status = "落子已同步";
                    }
                    _pendingSequence = 0;
                }
                _recoveringServer = false;
                ApplyLocalRating(state);
                // 服务端根据两席握手计算入口可用性，本端用权威状态刷新按钮。
                _duelPeerCompatible = state.DuelAvailable;
                ActivateDuel(state.DuelId);
                if (state.Phase == "disconnected" || state.Phase == "closed")
                {
                    Connected = false;
                }
                Revision++;
            }
            catch (Exception error)
            {
                OnNetworkError("收到的棋谱校验失败：" + error.Message);
            }
        }

        /// <summary>接受当前会话的权威回包时更新连接状态及恢复信息。首次真实连通时记住地址。</summary>
        private void AdoptServerConnection(FantasyGoTransport connection)
        {
            // 当前连接已通过上层归属校验，且真正的握手才会建立可用 Socket。
            bool newlyConnected = !Connected && connection.CanRequestSync;
            Connected = connection.Connected;
            _resumeToken = connection.ResumeToken;
            _matchIdentity = (Endpoint, Nickname, Config.RulesJson, Config.rookie ? "rookie" : "advanced", _resumeToken);
            if (newlyConnected)
            {
                _restoreQueueUntil = 0;
                ServerRetryCount = 0;
                _retryAt = -1;
                RememberServerAddress();
            }
        }

        /// <summary>提交当前已连通的地址并立即落盘。写入失败只记日志，当前连接仍可使用。</summary>
        private void RememberServerAddress()
        {
            try
            {
                // 同一地址的重复握手无需刷新本机偏好。
                if (PlayerPrefs.GetString(_serverAddressPreferenceKey, string.Empty) == Endpoint)
                {
                    return;
                }
                PlayerPrefs.SetString(_serverAddressPreferenceKey, Endpoint);
                PlayerPrefs.Save();
            }
            catch (PlayerPrefsException error)
            {
                RevLog.Warn("保存最近连接的服务器地址失败：" + error.Message, "Pvp");
            }
        }

        /// <summary>按当前设备读取棋力。旧版本没有本机档案，首次从初始分起算。</summary>
        private static int ReadLocalRating(out string lastRatedRoom)
        {
            string record = PlayerPrefs.GetString(LocalRatingKey);
            int separator = record.IndexOf('|');
            lastRatedRoom = "";
            if (separator < 0 || !int.TryParse(record.Substring(0, separator), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int rating) || rating < MinRating || rating > MaxRating)
            {
                return InitialRating;
            }
            lastRatedRoom = record.Substring(separator + 1);
            return rating;
        }

        /// <summary>棋谱和终局校验完成后才写盘。分数和末次房间号一起写，避免重连或重复快照重复记分。</summary>
        private void ApplyLocalRating(GoRelayState state)
        {
            // 隔离匹配验收使用独立地址槽，不允许测试房间结算写入玩家积分。
            if (_serverAddressPreferenceKey != LastServerAddressKey || !state.RatingFinalized || Core.Phase != GoPhase.Finished ||
                (Core.EndReason != GoEndReason.Scored && Core.EndReason != GoEndReason.Resigned) ||
                state.RatingDelta < -32 || state.RatingDelta > 32 || !Guid.TryParseExact(RoomId, "N", out _))
            {
                return;
            }
            int rating = ReadLocalRating(out string lastRatedRoom);
            if (lastRatedRoom == RoomId)
            {
                return;
            }
            int updatedRating = Math.Max(MinRating, Math.Min(MaxRating, rating + state.RatingDelta));
            PlayerPrefs.SetString(LocalRatingKey, updatedRating.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + RoomId);
            PlayerPrefs.Save();
        }

        /// <summary>应用服务端增量。</summary>
        private void ApplyServerDelta(GoRelayState state)
        {
            if (state.Commands.Count != 1 || state.Commands[0]?.Sequence != state.BaseSequence + 1)
            {
                throw new InvalidOperationException("增量棋谱序号非法");
            }
            PvpMove move = ToMove(state.Commands[0]);
            if (move.sequence <= Core.Sequence)
            {
                // 响应重试可能再次到达。只接受与当前已确认历史完全相同的操作。
                if (!SameMove(_moves[move.sequence - 1], move))
                {
                    throw new InvalidOperationException("增量修改了已确认棋谱");
                }
                return;
            }
            // 权威增量和本地提交共用发布入口，双方看到同一手吞噬与融合的回执。
            if (!ApplyMove(move, out string reason))
            {
                throw new InvalidOperationException(reason);
            }
        }

        /// <summary>返回对战会话的终点移动结果。</summary>
        private static PvpMove ToMove(GoRelayCommand command)
        {
            return new PvpMove { sequence = command.Sequence, side = command.Side, kind = command.Kind,
                x = command.X, y = command.Y, elapsedMs = command.ElapsedMs, before = command.PreviousHash, after = command.ResultHash };
        }

        /// <summary>返回对战会话的相同移动结果。</summary>
        private static bool SameMove(PvpMove a, PvpMove b)
        {
            return a != null && b != null && a.sequence == b.sequence && a.kind == b.kind && a.side == b.side &&
                a.x == b.x && a.y == b.y && a.before == b.before && a.after == b.after && a.elapsedMs == b.elapsedMs;
        }

        /// <summary>校验前缀，将不符合规则的情况汇报给调用方。</summary>
        private void ValidatePrefix(List<PvpMove> history)
        {
            if (history == null || history.Count < _moves.Count || history.Count > 4096)
            {
                throw new InvalidOperationException("棋谱长度非法");
            }
            for (int i = 0; i < _moves.Count; i++)
            {
                if (!SameMove(history[i], _moves[i]))
                {
                    throw new InvalidOperationException("既有棋谱被修改，已保留本地对局");
                }
            }
        }

        /// <summary>恢复全量棋谱。在线只多一手时仍发布该手表现，重连和补多手时直接恢复终态。</summary>
        private void ReplaceHistory(List<PvpMove> history)
        {
            if (Core != null && history.Count == _moves.Count)
            {
                return;
            }
            if (!_recoveringServer && Core != null && history.Count == _moves.Count + 1)
            {
                if (!ApplyMove(history[_moves.Count], out string reason))
                {
                    throw new InvalidOperationException(reason);
                }
                return;
            }
            var next = GoCore.CreateMatch(Config.komiHalfPoints);
            var nextClock = new GoClock(Config.mainTimeSeconds, Config.byoyomiSeconds, Config.byoyomiCount);
            double nextTurnStart = _turnStarted;
            int previousCount = _moves.Count;
            foreach (PvpMove move in history)
            {
                if (!TryPrepareMove(next, nextClock, move, out GoCore acceptedCore, out GoClock acceptedClock, out string reason))
                {
                    throw new InvalidOperationException(reason);
                }
                next = acceptedCore;
                nextClock = acceptedClock;
                if (_recoveringServer && move.sequence > previousCount)
                {
                    // 已有棋谱重连时按新增命令推进原有单调时间线，不能因为重新握手白送思考时间。
                    nextTurnStart += move.elapsedMs / 1000.0;
                    if (move.kind == (int)GoAction.Resume)
                    {
                        nextTurnStart = _clock.Elapsed.TotalSeconds;
                    }
                }
            }
            // 同步整份棋谱也要清掉旧提示。前缀校验或重放失败时仍保留现有状态。
            CancelHint();
            _suggestionCount = 0;
            ResetExpansionPresentation();
            Core = next;
            _goClock = nextClock;
            _moves.Clear();
            _moves.AddRange(history);
            _turnStarted = _recoveringServer ? Math.Min(_clock.Elapsed.TotalSeconds, nextTurnStart) : _clock.Elapsed.TotalSeconds;
            SelectedPoint = -1;
            Revision++;
        }

        /// <summary>执行新游戏，处理本次对战会话操作。</summary>
        private void NewGame()
        {
            ClearChat();
            ResetAgentRound();
            Core = Mode == PvpConnectionMode.Local && !IsComputerGame
                ? new GoCore(Config.komiHalfPoints, Config.localPlacementLimit, expansion: true)
                : GoCore.CreateMatch(Config.komiHalfPoints);
            _goClock = new GoClock(Config.mainTimeSeconds, Config.byoyomiSeconds, Config.byoyomiCount);
            _moves.Clear();
            _turnStarted = _clock.Elapsed.TotalSeconds;
            ResetPresentation();
            SelectedPoint = -1;
            Revision++;
        }

        /// <summary>玩家和GM共用这条入口；先在副本试算，网络提交失败不会留下半手棋。</summary>
        public bool Submit(GoAction action, int x = -1, int y = -1)
        {
            if (AgentControlsHumanSeat && action != GoAction.Timeout)
            {
                Status = "请先停止 Agent 托管再手动操作";
                return false;
            }
            if (Core == null)
            {
                Status = "对局尚未就绪，请先选择对战方式";
                return false;
            }
            GoSide side = Mode == PvpConnectionMode.Local && !IsComputerGame ? LocalActor(action) : MySide;
            return SubmitActor(action, side, x, y);
        }

        /// <summary>
        /// 玩家、电脑与云端Agent唯一提交入口。座位来自本地控制策略，绝不采信模型返回的身份或用时。
        /// 副本预检后才发送/提交，非法动作不会消耗回合；网络回执未到前沿用原有等待锁。
        /// </summary>
        private bool SubmitActor(GoAction action, GoSide side, int x = -1, int y = -1)
        {
            string blocked = RoomBlockReason();
            if (blocked.Length != 0 || (side != GoSide.Black && side != GoSide.White))
            {
                Status = blocked == "missing_room_state" ? MatchReasonText(blocked) : "对局尚未就绪或正在同步，请稍候";
                return false;
            }
            if ((Mode != PvpConnectionMode.Local && side != MySide) ||
                (IsComputerGame && side == GoSide.Black && Core.Phase == GoPhase.Playing && Core.Turn != GoSide.Black))
            {
                Status = "当前座位不能操作";
                return false;
            }
            // 扩张和跳过与数子相同，不消耗棋钟，棋谱的用时字段固定为零。
            bool timedAction = GoCore.UsesClock(action);
            long elapsed = timedAction && Core.Phase == GoPhase.Playing ? (long)(Math.Max(0, _clock.Elapsed.TotalSeconds - _turnStarted) * 1000) : 0;
            if (timedAction && Core.Phase == GoPhase.Playing && side == Core.Turn && _goClock.IsTimedOut(side, elapsed / 1000.0))
            {
                // 点击恰好落在读秒结束的一帧也只能认超时，不允许先落子、再在下一帧判断结束。
                action = GoAction.Timeout;
                x = -1;
                y = -1;
            }
            if (action == GoAction.Timeout && (Core.Phase != GoPhase.Playing || side != Core.Turn || !_goClock.IsTimedOut(side, elapsed / 1000.0)))
            {
                Status = "时钟尚未耗尽，不能提交超时结果";
                return false;
            }
            var next = Core.Clone();
            if (!next.TryApply(action, side, x, y, out GoPlayResult result))
            {
                Status = result.Error;
                return false;
            }
            var move = new PvpMove { sequence = next.Sequence, side = (int)side, kind = (int)action, x = x, y = y,
                elapsedMs = elapsed, before = Core.StateHash.ToString(), after = next.StateHash.ToString() };
            if (Mode == PvpConnectionMode.Server)
            {
                _awaiting = true;
                _pendingSequence = move.sequence;
                Status = "正在同步落子…";
                _server.Send(new GoRelayCommand { Sequence = move.sequence, Side = move.side, Kind = move.kind, X = x, Y = y,
                    ElapsedMs = elapsed, PreviousHash = move.before, ResultHash = move.after, Payload = "" });
                return _awaiting || Core.Sequence >= move.sequence;
            }
            if (Mode == PvpConnectionMode.Lan)
            {
                if (!Lan.Send(JsonUtility.ToJson(new PvpLanMessage { type = "move", move = move }), out string reason))
                {
                    OnNetworkError(reason);
                    return false;
                }
            }
            return ApplyMove(move, out _);
        }
        /// <summary>本地双人确认从黑方开始，黑方同意当前方案后交给白方。界面和提交共用同一座位。</summary>
        private GoSide LocalActor(GoAction action)
        {
            if (action == GoAction.ConfirmScore && Core.Phase == GoPhase.Scoring)
            {
                return Core.HasConfirmed(GoSide.Black) ? GoSide.White : GoSide.Black;
            }
            return Core.Turn;
        }
        /// <summary>应用移动，并通过输出参数带回本次判断所需的结果。</summary>
        private bool ApplyMove(PvpMove move, out string reason)
        {
            if (!TryPrepareMove(Core, _goClock, move, out GoCore next, out GoClock nextClock, out reason))
            {
                Status = reason;
                return false;
            }
            int captured = next.BlackCaptures + next.WhiteCaptures - Core.BlackCaptures - Core.WhiteCaptures;
            // 下一局面和棋钟先在候选状态通过校验，随后才一并替换，旧局面的提示也在此取消。
            if (ModelMatch)
            {
                ReportModelMove(move, Core, next, captured);
            }
            RecordExpansionEffect(move);
            CancelHint();
            Core = next;
            _goClock = nextClock;
            _moves.Add(move);
            _turnStarted = _clock.Elapsed.TotalSeconds;
            SelectedPoint = -1;
            ClearExpansionSelection();
            Status = Core.PlacementLimitReached && Core.Phase == GoPhase.Scoring
                ? "本局落子已满，请点选死子并确认计分"
                : Core.Phase == GoPhase.Scoring ? "双方停一手：点选死子后分别确认；有分歧可继续对弈" : "落子已同步";
            if ((GoAction)move.kind == GoAction.Expand)
            {
                NotifyBoard(captured > 0 ? "扩张完成 · 吞噬 " + captured + " 子" : "扩张完成 · 占据 2×2");
            }
            else if (captured > 0)
            {
                NotifyBoard((move.side == (int)GoSide.Black ? "黑方" : "白方") + "提了 " + captured + " 子");
            }
            else if ((GoAction)move.kind == GoAction.Pass)
            {
                NotifyBoard(Core.Phase == GoPhase.Scoring ? "双方停一手 · 请点选死子" :
                    (move.side == (int)GoSide.Black ? "黑方" : "白方") + "停一手");
            }
            _suggestionCount = 0;
            Revision++;
            return true;
        }
        /// <summary>规则与时钟一起在副本预检；任一失败都不发布棋面、时间、序号或部分历史。</summary>
        private static bool TryPrepareMove(GoCore core, GoClock clock, PvpMove move, out GoCore next, out GoClock nextClock, out string reason)
        {
            next = null;
            nextClock = null;
            reason = "棋谱序列或指纹错误";
            if (move == null || move.sequence != core.Sequence + 1 || move.before != core.StateHash.ToString() || move.elapsedMs < 0 || move.elapsedMs > 86400000)
            {
                return false;
            }
            GoAction action = (GoAction)move.kind;
            GoSide side = (GoSide)move.side;
            GoClock clockCopy = clock.Clone();
            if (GoCore.UsesClock(action))
            {
                if (core.Phase != GoPhase.Playing || side != core.Turn || !clockCopy.Advance(side, move.elapsedMs / 1000.0))
                {
                    reason = "计时动作不属于当前落子方，或时间数据无效";
                    return false;
                }
                bool exhausted = clockCopy.IsTimedOut(side);
                if (exhausted != (action == GoAction.Timeout))
                {
                    reason = exhausted ? "对方此手已超时，不能继续落子" : "时钟尚未耗尽，超时命令被拒绝";
                    return false;
                }
            }
            else if (move.elapsedMs != 0)
            {
                reason = "扩张、数子等非计时动作不能修改棋钟";
                return false;
            }
            // 结果指纹也在副本上校验，失败不能把真实棋局推进半步。
            GoCore copy = core.Clone();
            if (!copy.TryApply((GoAction)move.kind, (GoSide)move.side, move.x, move.y, out GoPlayResult result))
            {
                reason = result.Error;
                return false;
            }
            if (copy.StateHash.ToString() != move.after)
            {
                return false;
            }
            next = copy;
            nextClock = clockCopy;
            return true;
        }
        /// <summary>按座位与阶段接收棋盘点选。扩张共享格以点击相对格心的格距偏移区分方向。</summary>
        public void SelectPoint(int x, int y, float offsetX = 0, float offsetY = 0)
        {
            if (Tutorial != null)
            {
                if (Tutorial.Click(x, y, offsetX, offsetY) && Tutorial.LastExpansion is GoExpansion expansion)
                {
                    RecordExpansionEffect(GoSide.Black, expansion);
                }
                Revision++;
                return;
            }
            if (AgentControlsHumanSeat || !CanAct || Core.Phase == GoPhase.Finished || x < 0 || x >= 9 || y < 0 || y >= 9)
            {
                return;
            }
            // 教程输入已经由分支接走。正常对局按当前阶段把同一棋盘点击解释为标记死子或准备落子。
            if (Core.Phase == GoPhase.Scoring)
            {
                if (!Submit(GoAction.ToggleDead, x, y))
                {
                    PublishRejectedBoardPoint();
                }
                return;
            }
            if (!IsHumanTurn())
            {
                return;
            }
            int point = y * 9 + x;
            if (Core.Phase == GoPhase.Expanding)
            {
                SelectExpansionPoint(point, offsetX, offsetY);
                return;
            }
            if (Config.rookie && SelectedPoint != point)
            {
                SelectedPoint = point;
                Preview(x, y);
                NotifyBoard(PreviewText);
                Revision++;
                return;
            }
            if (!Submit(GoAction.Play, x, y))
            {
                PublishRejectedBoardPoint();
            }
        }

        /// <summary>将规则拒绝的原因交给棋盘提示。落子与标记死子共用，拒绝不推进棋谱。</summary>
        private void PublishRejectedBoardPoint()
        {
            PreviewText = Status;
            NotifyBoard(Status);
            Revision++;
        }

        /// <summary>在副本上试落。新手场由鸦鸦指出坐标和预计提子数，第二次点击才提交。</summary>
        public void Preview(int x, int y)
        {
            if (Core == null || Core.Phase != GoPhase.Playing)
            {
                return;
            }
            GoCore next = Core.Clone();
            if (next.TryPlay(Core.Turn, x, y, out GoPlayResult result))
            {
                if (Config.rookie)
                {
                    string point = FormatPoint(x, y);
                    PreviewText = result.CapturedCount > 0
                        ? $"下在 {point} 能提 {result.CapturedCount} 子！再点一次确认落子。"
                        : $"{point} 可以下哦，再点一次确认落子。";
                }
                else
                {
                    PreviewText = result.CapturedCount > 0 ? "这一手提 " + result.CapturedCount + " 子" : "合法落点";
                }
            }
            else
            {
                PreviewText = result.Error;
            }
        }
        /// <summary>执行切换提示，处理本次对战会话操作。</summary>
        public void ToggleHints()
        {
            HintsVisible = !HintsVisible;
            Revision++;
        }
        /// <summary>主线程先收包再检查局域网握手期限，避免对局在刚收到有效回执时被误判超时。</summary>
        public void Poll()
        {
            if (_disposed)
            {
                return;
            }
            // 在上一帧失败回调完全退栈后创建新连接。主动离场和切换地址优先。
            if (!_leaving && _retryAt >= 0 && _clock.Elapsed.TotalSeconds >= _retryAt &&
                !Connected && !ServerHandshakePending && FantasyGoTransport.TryParseEndpoint(Endpoint, out string host, out int port))
            {
                ConnectServer(Endpoint, Nickname, host, port, ServerRetryCount + 1);
                return;
            }
            _server?.Poll();
            Lan?.Poll();
            if (!_lanHello && Lan?.IsConnected == true && !_leaving && _clock.Elapsed.TotalSeconds >= _lanHelloDeadline)
            {
                Lan.RejectHandshake("双方规则握手超时，请重新搜索并邀请");
            }
            PollAnalysis();
            if (_leaving)
            {
                if (!_leaveSent && _server != null && _server.Connected && !_server.Busy)
                {
                    _server.Leave();
                    _leaveSent = true;
                }
                double now = _clock.Elapsed.TotalSeconds;
                if (now >= _leaveDeadline || (now >= _leaveEarliest && (_server == null || !_server.Connected || (_leaveSent && !_server.Busy))))
                {
                    FinishLeave();
                }
                return;
            }
            if (DuelId.Length != 0)
            {
                // 围棋冻结后只推进决斗收发和补帧。前面的退出分支仍可正常退房。
                PollDuel();
                PrepareReplay();
                return;
            }
#if UNITY_EDITOR || (UNITY_ANDROID && UNITY_5_3_OR_NEWER && (DEVELOPMENT_BUILD || REV_AUTOMATION))
            AndroidTacticalTrial?.Refresh();
#endif
            // 仅双模型本地观战可冻结棋钟，不影响网络心跳或离场。
            if (ModelPaused)
            {
                return;
            }
            PollComputerPlacement();
            PollExpansion();
            PollAgent();
            PollComputer();
            PollHint();
            if (_needsServerSync && _server != null && _server.CanRequestSync && !_server.Busy &&
                _clock.Elapsed.TotalSeconds >= _serverSyncRetryAt)
            {
                // 保留缺口锁直到完整快照抵达。限流或断线期间，重试最多一秒一次。
                _serverSyncRetryAt = _clock.Elapsed.TotalSeconds + 1;
                _server.Sync();
            }
            if (_syncOutgoing.Count > 0 && Lan != null && Lan.IsConnected)
            {
                // 每帧只发一个分片，避免整盘棋谱一次塞满可靠传输的有界窗口。
                SendLan(_syncOutgoing.Dequeue());
            }
            // 自己的时钟耗尽由自己发出超时命令；休闲中转架构不伪装成服务端反作弊裁判。
            if (CanAct && Core.Phase == GoPhase.Playing && (Mode == PvpConnectionMode.Local || Core.Turn == MySide))
            {
                double elapsed = Math.Max(0, _clock.Elapsed.TotalSeconds - _turnStarted);
                if (_goClock.IsTimedOut(Core.Turn, elapsed))
                {
                    SubmitActor(GoAction.Timeout, Core.Turn);
                }
            }
            PrepareAdvice();
            if (Queued && _clock.Elapsed.TotalSeconds - _queueStarted >= Config.matchTimeoutSeconds)
            {
                Status = "当前匹配人数较少，可继续等待、取消或改用局域网对战";
            }
        }
        /// <summary>在网络错误回调中更新对战会话相关状态。</summary>
        private void OnNetworkError(string reason)
        {
            if (CanResumeDuel && Mode == PvpConnectionMode.Server)
            {
                // 经典沿用原等待行为。技巧清未编号按钮与方向，已编号输入仍可恢复。
                InterruptDuelCommandsForRecovery();
                _duelDirection = 0;
                _duelPrediction?.PauseMotion();
                _duelRetryAt = _clock.ElapsedMilliseconds + (300L << Math.Min(3, _duelRetries));
            }
            else
            {
                ClearDuelUnsealedInput();
            }
            if (_coldPending && string.IsNullOrEmpty(_server?.ResumeToken))
            {
                ForgetColdDuel();
            }
            LastNetworkError = reason;
            RevLog.Warn("连接不可用：" + reason, "Pvp");
            if (_server != null)
            {
                _resumeToken = _server.ResumeToken;
                if (string.IsNullOrEmpty(_resumeToken) && _matchIdentity.Endpoint == Endpoint && _matchIdentity.Nickname == Nickname)
                {
                    _matchIdentity = default;
                }
            }
            Connected = false;
            Queued = false;
            _awaiting = false;
            _pendingSequence = 0;
            Status = "连接不可用：" + reason + "。可返回继续单机游戏";
            Revision++;
        }
        /// <summary>请求拒绝不同于连接断开；释放本次等待锁，并保留可重试的棋局、连接与原始时钟。</summary>
        private void OnRequestRejected(string reason)
        {
            _cancelMatchPending = false;
            _awaiting = false;
            _pendingSequence = 0;
            Status = "操作未被接受：" + reason;
            Revision++;
        }
        /// <summary>返回对战会话的清理名称结果。</summary>
        private static string CleanName(string value)
        {
            string name = string.IsNullOrWhiteSpace(value) ? "棋友" : value.Trim();
            return name.Length > 16 ? name.Substring(0, 16) : name;
        }
        /// <summary>返回对战会话的离开房间结果。</summary>
        public void LeaveRoom()
        {
            ForgetColdDuel();
            if (_leaving)
            {
                return;
            }
            CancelAgent();
            ClearAnalysis();
            // 先撤去 AI 和旧分析，再登记离场请求与超时，避免重复点击发出多次离房。
            _leaving = true;
            _leaveSent = false;
            _leaveDeadline = _clock.Elapsed.TotalSeconds + Config.connectTimeoutSeconds;
            _leaveEarliest = _clock.Elapsed.TotalSeconds + .15;
            if (Lan != null && Lan.IsConnected)
            {
                SendLan(new PvpLanMessage { type = "leave" });
            }
            Status = "正在离开对局…";
            if (_server == null && (Lan == null || !Lan.IsConnected))
            {
                FinishLeave();
            }
        }
        /// <summary>卸场景前等待退出回执或有界超时，避免发送队列尚未写出就关闭连接。</summary>
        public async RevTask LeaveAsync()
        {
            LeaveRoom();
            while (_leaving && !_disposed)
            {
                Poll();
                await RevTask.Yield();
            }
        }
        /// <summary>收回连接、房间身份和棋谱，完成退房。</summary>
        private void FinishLeave()
        {
            CloseConnection();
            ClearChat();
            RoomId = string.Empty;
            Core = null;
            _moves.Clear();
            _resumeToken = "";
            ResetPresentation();
            Status = "已离开对局，请选择联机方式";
            Revision++;
        }
        /// <summary>先回收本局试验，再使连接回调过期并收回会话和同步状态。</summary>
        // 仅已校验地址的同局重连传入 keepDuel，保留完整原生世界与录像历史。
        private void CloseConnection(bool keepDuel = false)
        {
#if UNITY_EDITOR || (UNITY_ANDROID && UNITY_5_3_OR_NEWER && (DEVELOPMENT_BUILD || REV_AUTOMATION))
            ClearAndroidTacticalTrial();
#endif
            // 重连只回收网络窗口。明确离开、切房和新局仍释放所有原生实例。
            if (keepDuel)
            {
                BeginDuelRecovery();
            }
            else
            {
                ResetDuel();
            }
            CancelAgent();
            ClearAnalysis();
            AgentControlsHumanSeat = false;
            _blackAgent = _whiteAgent = null;
            ModelPaused = false;
            IsComputerGame = false;
            _retryAt = -1;
            _restoreQueueUntil = 0;
            _cancelMatchPending = false;
            ServerRetryCount = 0;
            FantasyGoTransport previousServer = _server;
            _server = null;
            previousServer?.Dispose();
            Lan?.Dispose();
            Lan = null;
            Connected = false;
            Queued = false;
            _awaiting = false;
            _pendingSequence = 0;
            _needsServerSync = false;
            _roomStateIncomplete = false;
            _pendingRoomId = string.Empty;
            _serverSyncRetryAt = 0;
            _syncMoves = null;
            _syncTotal = 0;
            _recoveringServer = false;
            _leaving = false;
            _leaveSent = false;
            _syncOutgoing.Clear();
        }
        /// <summary>结束 PvP 服务寿命，清空练习与房间身份并阻止迟到回调。</summary>
        public void Dispose()
        {
            _disposed = true;
            ExitTutorial();
            StopLobbyLan();
            CloseConnection();
            ClearChat();
            RoomId = string.Empty;
        }
    }
}
