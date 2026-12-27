using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Unity.Networking.Transport;
using Unity.Networking.Transport.Utilities;
using UnityEngine;

namespace RevGame.Pvp.Networking
{
    /// <summary>
    /// 原生端通过 UDP 发现和邀请、UTP 传输对局。网页跨端对局通过同一局域网内的 WebSocket 桥传递这些消息。
    /// 邀请者监听临时端口，受邀者连接它。传输只确定票据、玩法和席位，具体规则交给围棋或决斗逻辑。
    /// 业务入口由主线程 Poll 推进，桥接通道只收发字节，握手和业务消息都在轮询期间处理。
    /// 退出 PvP 的所有者必须 Dispose，释放 Socket 与 UTP 原生内存，离线模式不会持有这些资源。
    /// </summary>
    public sealed partial class LanPeerTransport : IDisposable
    {
        // 这些是协议结构上限，不是策划数值：限制陌生局域网报文造成的内存、队列与解析开销。
        private const string Magic = "RevGame.Go9.LAN";
        /// <summary>局域网发现和控制消息采用的版本值。</summary>
        private const int ProtocolVersion = 1;
        /// <summary>局域网发现单个数据报的最大字节数。</summary>
        private const int MaxDatagramBytes = 2048;
        /// <summary>业务消息正文的最大字节数。</summary>
        private const int MaxPayloadBytes = 8192;
        /// <summary>完整线协议包的最大字节数，包含外层编码开销。</summary>
        private const int MaxWireBytes = 16384;
        /// <summary>本实例允许保留的局域网对端记录上限。</summary>
        private const int MaxPeers = 64;
        /// <summary>为多网卡设备保留最近见过的路线，同时限制发现端口收到的不同地址数量。</summary>
        private const int MaxObservedEndpoints = MaxPeers * 4;
        /// <summary>一次轮询最多处理的包数，把剩余工作留给后续轮询。</summary>
        private const int MaxPacketsPerPoll = 32;
        /// <summary>发送等待队列的条数上限，避免掉线时堆积消息。</summary>
        private const int MaxQueuedMessages = 32;

        /// <summary>启动本实例时采用的发现地址、端口和匹配参数。</summary>
        private readonly LanPeerOptions _options;
        /// <summary>本轮局域网发现积累的可见对端列表。</summary>
        private readonly List<LanPeerInfo> _peers = new List<LanPeerInfo>();
        /// <summary>按设备、本次来源 IP 和控制端口记录发现时间，供邀请校验；一台设备仍只显示一行。</summary>
        private readonly Dictionary<(string Id, IPAddress Address, int Port), double> _observedEndpoints =
            new Dictionary<(string, IPAddress, int), double>();
        /// <summary>清理路线时先收集过期键，避免枚举字典时修改它。</summary>
        private readonly List<(string Id, IPAddress Address, int Port)> _expiredEndpoints = new List<(string, IPAddress, int)>();
        /// <summary>广播发现请求时使用的端点集合。</summary>
        private readonly List<IPEndPoint> _broadcasts = new List<IPEndPoint>();
        /// <summary>广播网卡对应的 IPv4 网段和掩码，只接收同网段的桥接信标。</summary>
        private readonly List<(byte[] Prefix, byte[] Mask)> _localNetworks = new List<(byte[], byte[])>();
        /// <summary>已编码、等待发送到对端的业务消息。</summary>
        private readonly Queue<byte[]> _outbox = new Queue<byte[]>();
        /// <summary>发现数据报的接收缓冲，容量与单包上限一致。</summary>
        private readonly byte[] _udpBuffer = new byte[MaxDatagramBytes];
        /// <summary>拒绝无效字节的 UTF-8 解码器，供解析收到的控制消息使用。</summary>
        private readonly UTF8Encoding _utf8 = new UTF8Encoding(false, true);
        /// <summary>负责发现与广播消息收发的套接字。</summary>
        private Socket _discovery;
        /// <summary>用于局域网控制交互的独立套接字。</summary>
        private Socket _control;
        /// <summary>承载可靠对战连接的 Unity Transport 驱动。</summary>
        private NetworkDriver _driver;
        /// <summary>发送有序、可靠业务消息时使用的传输管线。</summary>
        private NetworkPipeline _reliable;
        /// <summary>保存连接，供对战会话读取。</summary>
        private NetworkConnection _connection;
        /// <summary>保存预期对端，供对战会话读取。</summary>
        private LanPeerInfo _expectedPeer;
        /// <summary>保存名称，供对战会话读取。</summary>
        private string _name;
        /// <summary>保存票据，供对战会话读取。</summary>
        private string _ticket;
        /// <summary>记住近期结束的来访票据。即使重搜或收到下一张邀请，旧 UDP 重发也不能再次弹窗。</summary>
        private readonly Queue<(string Ticket, double Until)> _closedInvitations = new Queue<(string, double)>();
        /// <summary>保存下一个播报，供对战会话读取。</summary>
        private double _nextAnnounce;
        /// <summary>是否只公布本机会话并接收邀请。主动搜索还会请求对方回复并展示设备表。</summary>
        private bool _listenOnly;
        /// <summary>保存下一个邀请，供对战会话读取。</summary>
        private double _nextInvite;
        /// <summary>保存截止时间，供对战会话读取。</summary>
        private double _deadline;
        /// <summary>跟踪对战会话的已接单邀请是否成立。</summary>
        private bool _acceptedInvitation;
        /// <summary>跟踪对战会话的已发送认证是否成立。</summary>
        private bool _sentAuthentication;
        /// <summary>跟踪对战会话的已释放是否成立。</summary>
        private bool _disposed;
        /// <summary>保存传输端口，供对战会话读取。</summary>
        private int _transportPort;

        /// <summary>主界面只观察这些值；网络回包不直接修改任何 UI 或棋盘。</summary>
        public IReadOnlyList<LanPeerInfo> Peers => _peers;
        /// <summary>读取当前收到的邀请，由所属对象在状态变化时更新。</summary>
        public LanPeerInfo IncomingInvitation { get; private set; }
        /// <summary>提供对战会话中本地标识的当前值。</summary>
        public string LocalId { get; } = Guid.NewGuid().ToString("N");
        /// <summary>标记是否已连接。</summary>
        public bool IsConnected { get; private set; }
        /// <summary>标记是否主方。</summary>
        public bool IsHost { get; private set; }
        /// <summary>原生监听或网页桥接已经开启。网页首次登记完成前，用 BridgePending 区分等待和就绪。</summary>
        public bool IsDiscovering => !_disposed && (_control != null || _bridge != null || _retryBrowser);
        /// <summary>是否正在主动查询和展示设备。只接收邀请的一端仍使用同一个控制端口宣告身份。</summary>
        public bool IsSearching => IsDiscovering && !_listenOnly;
        /// <summary>本次主动搜索会发出哪种邀请。接到对方的邀请不会改掉玩家选定的模式。</summary>
        public bool SearchDuel
        {
            get;
            private set;
        }
        /// <summary>只看已经绑定当前票据的模式，切换搜索、刷新设备名片均不能改写。</summary>
        public bool DuelInvitation => _expectedPeer?.DuelInvitation == true;
        /// <summary>仅发出且尚未被接受的邀请可通过重新搜索撤回。</summary>
        public bool PendingOutgoingInvitation => IsHost && _expectedPeer != null && !_acceptedInvitation && !IsConnected;
        /// <summary>只有本端发出且仍待答复的目标行显示等待状态，其他阶段返回空标识。</summary>
        public string PendingPeerId => PendingOutgoingInvitation ? _expectedPeer.Id : string.Empty;
        /// <summary>正在收件、握手或对局时由该流程独占连接，避免点击搜索覆盖已同意的邀请。</summary>
        public bool CanSearch => _expectedPeer == null || PendingOutgoingInvitation;
        /// <summary>读取当前状态，由所属对象在状态变化时更新。</summary>
        public string Status { get; private set; } = "尚未搜索局域网设备";
        /// <summary>读取当前上次错误，由所属对象在状态变化时更新。</summary>
        public string LastError { get; private set; } = string.Empty;
        /// <summary>对战会话读取的本地控制端口，由当前实例提供。</summary>
        public int LocalControlPort => _control == null ? 0 : ((IPEndPoint)_control.LocalEndPoint).Port;
        /// <summary>沿用传输端口作为当前本地传输端口，从同一处读取该值。</summary>
        public int LocalTransportPort => _transportPort;

        /// <summary>已变化发生时向订阅者发出的通知。</summary>
        public event Action Changed;
        /// <summary>已连接发生时向订阅者发出的通知。</summary>
        public event Action<bool> Connected;
        /// <summary>消息内容已收到发生时向订阅者发出的通知。</summary>
        public event Action<string> PayloadReceived;
        /// <summary>已断开发生时向订阅者发出的通知。</summary>
        public event Action<string> Disconnected;

        /// <summary>用给定的可选项建立局域网对端传输的初始状态。</summary>
        public LanPeerTransport(LanPeerOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        /// <summary>原生端打开 UDP 端口，网页连接同网桥。主动搜索选择玩法，授权后的被动接收可等待桥上线。</summary>
        public bool StartDiscovery(string displayName, out string reason, bool listenOnly = false, bool resumeListener = false, bool duel = false)
        {
            if (_disposed || IsDiscovering)
            {
                reason = _disposed ? "局域网连接已释放，请重新进入该模式。" : "已经在搜索局域网设备。";
                return false;
            }
            _name = SanitizeName(displayName);
            _listenOnly = listenOnly;
            SearchDuel = !listenOnly && duel;
#if UNITY_WEBGL && !UNITY_EDITOR
            _retryBrowser = listenOnly && resumeListener;
            return BeginBrowserDiscovery(out reason);
#else
            try
            {
                // 发现端口允许同机多实例共享；邀请回复走每实例独占的临时端口，避免操作系统随机投递邀请。
                _discovery = NewSocket();
                _discovery.ExclusiveAddressUse = false;
                _discovery.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _discovery.Bind(new IPEndPoint(IPAddress.Any, _options.DiscoveryPort));
                _control = NewSocket();
                _control.Bind(new IPEndPoint(IPAddress.Any, 0));
                _multicastAvailable = AcquirePlatformDiscovery() && TryJoinDiscoveryMulticast();
                RefreshBroadcasts();
                _nextAnnounce = 0;
                LastError = string.Empty;
                Status = listenOnly ? "已开启空闲宣告，等待同网棋友" : SearchStatus;
                reason = string.Empty;
                Changed?.Invoke();
                return true;
            }
            catch (Exception error) when (error is SocketException || error is NetworkInformationException || error is NotSupportedException)
            {
                CloseSockets();
                reason = error is SocketException socketError ? DiscoverySocketError(socketError.SocketErrorCode) : "无法开启局域网发现：" + error.Message;
                LastError = reason;
                Status = reason;
                Changed?.Invoke();
                return false;
            }
#endif
        }

        /// <summary>搜索提示和可发出的邀请使用同一模式，避免只靠颜色表达玩法。</summary>
        private string SearchStatus => SearchDuel ? "正在搜索同网决斗对手" : "正在搜索同网围棋棋友";

        /// <summary>重新搜索沿用本机身份和控制端口，撤回未获接受的旧邀请并立即请求新名片。</summary>
        internal bool StartSearching(string displayName, out string reason, bool duel = false)
        {
            if (!IsDiscovering || !CanSearch)
            {
                reason = "请先处理当前邀请或等待连接完成";
                return false;
            }
            try
            {
                if (_control != null)
                {
                    RefreshBroadcasts();
                }
            }
            catch (Exception error) when (error is SocketException || error is NetworkInformationException || error is NotSupportedException)
            {
                reason = "无法刷新局域网搜索：" + error.Message;
                return false;
            }
            // 先用原路线撤回，再更新昵称和模式。保留接收端口，不让对方列表多出一个重复的本机。
            if (PendingOutgoingInvitation)
            {
                CancelInvitation();
            }
            _peers.Clear();
            _observedEndpoints.Clear();
            _name = SanitizeName(displayName);
            SearchDuel = duel;
            _listenOnly = false;
            _nextBridgeHello = 0;
            _bridgeRetryAt = 0;
            _nextAnnounce = 0;
            Status = BridgePending && _control == null ? "正在连接局域网桥" : SearchStatus;
            LastError = string.Empty;
            Changed?.Invoke();
            reason = string.Empty;
            return true;
        }

        /// <summary>按设备 Id 选定有效路线并冻结玩法，拒绝过期、忙碌或不支持该模式的对端。</summary>
        public bool Invite(string peerId, out string reason)
        {
            if (!IsSearching)
            {
                reason = "请先开始搜索局域网设备。";
                return false;
            }
            if (_expectedPeer != null || IsConnected)
            {
                reason = "已有邀请或对局正在进行。";
                return false;
            }
            LanPeerInfo peer = _peers.Find(item => item.Id == peerId);
            if (peer == null || Now - peer.SeenAt > _options.PeerExpirySeconds)
            {
                reason = "这台设备的发现记录已过期，请等它重新出现在列表里。";
                return false;
            }
            if (peer.Busy)
            {
                reason = "对方正在处理邀请或对局。";
                return false;
            }
            if (SearchDuel && !peer.SupportsDuelInvitation)
            {
                reason = "对方版本或局域网桥不支持决斗邀请，请更新后重试。";
                return false;
            }
            if (peer.ViaBridge && !BridgeReady)
            {
                reason = "局域网桥尚未就绪，请稍后重新搜索";
                return false;
            }
            if (!peer.ViaBridge && !OpenDriver(true, null, 0, out reason))
            {
                return false;
            }
            IsHost = true;
            _expectedPeer = CopyPeer(peer);
            _expectedPeer.DuelInvitation = SearchDuel;
            _ticket = Guid.NewGuid().ToString("N");
            _deadline = Now + _options.InvitationTimeoutSeconds;
            _nextInvite = 0;
            Status = "已邀请 " + peer.Name + (DuelInvitation ? " 决斗" : " 下棋") + "，等待对方接受";
            LastError = string.Empty;
            Changed?.Invoke();
            reason = string.Empty;
            return true;
        }

        /// <summary>仅在明确接受后建立 UTP 或桥接握手，拒绝则释放本轮邀请票据。</summary>
        public bool ReplyInvitation(bool accept, out string reason)
        {
            if (IncomingInvitation == null || _expectedPeer == null || _acceptedInvitation || Now >= _deadline)
            {
                reason = "这条邀请已经失效。";
                return false;
            }
            if (!accept)
            {
                SendControl("decline", _expectedPeer, _ticket);
                ResetConnection("已拒绝邀请", false);
                reason = string.Empty;
                return true;
            }
            if (UsesBridge && !BridgeReady)
            {
                reason = "局域网桥已经断开，请重新搜索";
                return false;
            }
            if (!UsesBridge && !OpenDriver(false, _expectedPeer.Address, _transportPort, out reason))
            {
                SendControl("decline", _expectedPeer, _ticket);
                ResetConnection(reason, true);
                return false;
            }
            _acceptedInvitation = true;
            IsHost = false;
            IncomingInvitation = null;
            _deadline = Now + _options.ConnectTimeoutSeconds;
            SendControl("accept", _expectedPeer, _ticket);
            if (UsesBridge)
            {
                // 可靠通道先发送明确接受，再按原协议发送身份票据，房主回 welcome 后才交接。
                QueueAuthentication();
            }
            Status = UsesBridge ? "已接受邀请，正在核对桥接会话" : "对方已受邀，正在建立局域网直连";
            Changed?.Invoke();
            reason = string.Empty;
            return true;
        }

        /// <summary>取消邀请。</summary>
        public void CancelInvitation()
        {
            if (_expectedPeer == null || IsConnected)
            {
                return;
            }
            SendControl("cancel", _expectedPeer, _ticket);
            ResetConnection("已取消邀请，可以重新选择玩家", false);
        }

        /// <summary>可靠连接已建立但玩法握手被拒绝，通知原对端并退回搜索，不能沿失败连接继续开局。</summary>
        internal void RejectHandshake(string reason)
        {
            if (IsConnected && _expectedPeer != null)
            {
                SendControl("cancel", _expectedPeer, _ticket);
                ResetConnection(reason, true);
            }
        }

        /// <summary>只在没有积压时允许可选的历史预取，正常输入和连接控制优先。</summary>
        internal bool CanPrefetchDuel => IsConnected && _outbox.Count == 0;

        /// <summary>将待发内容交给直连或桥接的有界队列，业务层仍需核对对手收到的回合序号。</summary>
        public bool Send(string payload, out string reason)
        {
            if (!IsConnected || string.IsNullOrEmpty(payload))
            {
                reason = "局域网连接尚未就绪。";
                return false;
            }
            int byteCount;
            try
            {
                byteCount = _utf8.GetByteCount(payload);
            }
            catch (EncoderFallbackException)
            {
                reason = "局域网消息包含无效文字编码。";
                return false;
            }
            if (byteCount > MaxPayloadBytes || _outbox.Count >= MaxQueuedMessages)
            {
                reason = "消息过大或发送队列已满，请等待连接恢复。";
                return false;
            }
            if (!QueueWire("data", payload))
            {
                reason = "消息编码后超过局域网协议长度限制。";
                return false;
            }
            reason = string.Empty;
            return true;
        }

        /// <summary>每帧有界处理，避免同网陌生报文让游戏主线程无限循环；计时使用单调时钟，系统时钟调整不影响邀请。</summary>
        public void Poll()
        {
            if (!IsDiscovering)
            {
                return;
            }
            ReceiveDatagrams(_discovery);
            ReceiveDatagrams(_control);
            PollBridge(Now);
            if (!IsDiscovering)
            {
                return;
            }
            double now = Now;
            if (now >= _nextAnnounce)
            {
                if (_control != null)
                {
                    Broadcast();
                }
                // 空闲宣告节奏低于主动查找，但必须早于设备记录过期，防止对方列表反复消失。
                double interval = _listenOnly ? Math.Max(_options.AnnounceSeconds,
                    Math.Min(_options.AnnounceSeconds * 3, _options.PeerExpirySeconds * 0.5)) : _options.AnnounceSeconds;
                _nextAnnounce = now + interval;
                ExpireDiscovery(now);
            }
            if (_expectedPeer != null && !IsConnected && now >= _deadline)
            {
                SendControl("cancel", _expectedPeer, _ticket);
                ResetConnection("邀请或连接超时，请检查同一 Wi-Fi 与防火墙后重试。", true);
            }
            if (IsHost && _expectedPeer != null && !IsConnected && now >= _nextInvite)
            {
                SendControl(DuelInvitation ? DuelInviteKind : "invite", _expectedPeer, _ticket);
                _nextInvite = now + _options.AnnounceSeconds;
            }
            PollDriver();
        }

        /// <summary>释放顺序：先让回调不可再到达，再关闭连接与驱动，最后关闭发现端口；重复调用安全。</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            if (_expectedPeer != null)
            {
                SendControl("cancel", _expectedPeer, _ticket);
            }
            _disposed = true;
            _bridge?.Dispose();
            _bridge = null;
            BridgeReady = false;
            Changed = null;
            Connected = null;
            PayloadReceived = null;
            Disconnected = null;
            ResetConnection("已离开局域网", false);
            CloseSockets();
            _peers.Clear();
            _observedEndpoints.Clear();
            _closedInvitations.Clear();
            _broadcasts.Clear();
            _localNetworks.Clear();
        }

        /// <summary>对战会话读取的当前时刻，由当前实例提供。</summary>
        private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        /// <summary>返回对战会话的新套接字结果。</summary>
        private static Socket NewSocket()
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Blocking = false;
            socket.EnableBroadcast = true;
            return socket;
        }

        /// <summary>返回对战会话的清理名称结果。</summary>
        private static string SanitizeName(string name)
        {
            var result = new StringBuilder();
            string source = name ?? string.Empty;
            for (int index = 0; index < source.Length; index++)
            {
                char character = source[index];
                // UTF16 表情通常占两个char；截断不能留下半个代理项，否则严格UTF8编码会在下一次广播时抛异常。
                if (char.IsHighSurrogate(character))
                {
                    if (index + 1 < source.Length && char.IsLowSurrogate(source[index + 1]) && result.Length <= 22)
                    {
                        result.Append(character);
                        result.Append(source[++index]);
                    }
                    continue;
                }
                if (char.IsLowSurrogate(character))
                {
                    continue;
                }
                if (!char.IsControl(character) && character != '<' && character != '>' && result.Length < 24)
                {
                    result.Append(character);
                }
            }
            return result.Length == 0 ? "围棋玩家" : result.ToString();
        }

        /// <summary>关闭套接字。</summary>
        private void CloseSockets()
        {
            _discovery?.Dispose();
            _control?.Dispose();
            _discovery = null;
            _control = null;
            _multicastAvailable = false;
            AnnouncementError = string.Empty;
            ReleasePlatformDiscovery();
        }
    }
}
