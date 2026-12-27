using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

namespace RevGame.Pvp.Networking
{
    /// <summary>本部分集中实现局域网对端传输中的探测相关逻辑，和同名的其他部分一起使用。</summary>
    public sealed partial class LanPeerTransport
    {
        /// <summary>只在本地链路使用的补充发现组。保留原 IPv4 广播，供组播不可用的网络和旧客户端发现。</summary>
        private static readonly IPAddress DiscoveryGroup = IPAddress.Parse("239.255.77.77");
        /// <summary>决斗使用独立消息类型。旧客户端不认识该类型，只会忽略，不能误弹普通围棋邀请。</summary>
        private const string DuelInviteKind = "duel-invite";
        /// <summary>本会话是否成功加入发现组，失败时继续使用原局域网广播。</summary>
        private bool _multicastAvailable;
        /// <summary>仅在所有本地网络宣告路线都失败时返回提示，某一张虚拟网卡失败不会掩盖成功路线。</summary>
        internal string AnnouncementError { get; private set; } = string.Empty;

        /// <summary>发现包携带会话标识、显示名、端口和探测类型，账号凭据和棋谱由游戏层持有。</summary>
        [Serializable]
        private sealed class DiscoveryPacket
        {
            /// <summary>保存魔法，供对战会话读取。</summary>
            public string magic;
            /// <summary>保存版本，供对战会话读取。</summary>
            public int version;
            /// <summary>记录探测消息包采用的分类，供后续分支选择。</summary>
            public string kind;
            /// <summary>保存标识，供对战会话读取。</summary>
            public string id;
            /// <summary>保存目标，供对战会话读取。</summary>
            public string target;
            /// <summary>保存名称，供对战会话读取。</summary>
            public string name;
            /// <summary>保存设备名称，供对战会话读取。</summary>
            public string deviceName;
            /// <summary>保存设备数据模型，供对战会话读取。</summary>
            public string deviceModel;
            /// <summary>保存控制端口，供对战会话读取。</summary>
            public int controlPort;
            /// <summary>保存传输端口，供对战会话读取。</summary>
            public int transportPort;
            /// <summary>保存票据，供对战会话读取。</summary>
            public string ticket;
            /// <summary>跟踪对战会话的忙碌是否成立。</summary>
            public bool busy;
            /// <summary>空闲宣告只通知设备存在。旧客户端省略该字段，按原有查询处理。</summary>
            public bool announceOnly;
            /// <summary>只声明能识别独立决斗票据，具体规则指纹等建立可靠连接后再核对。</summary>
            public bool supportsDuelInvitation;
        }

        /// <summary>尝试加入本地组播。TTL 为一跳，失败时保留广播发现，不影响监听与邀请。</summary>
        private bool TryJoinDiscoveryMulticast()
        {
            try
            {
                _control.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
                _discovery.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(DiscoveryGroup));
                return true;
            }
            catch (Exception error) when (error is SocketException || error is NotSupportedException)
            {
                return false;
            }
        }

        /// <summary>按当前网卡列出广播目的地，组播接收已就绪时附加本地发现组。</summary>
        private void RefreshBroadcasts()
        {
            _broadcasts.Clear();
            _localNetworks.Clear();
            if (_options.LoopbackOnly)
            {
                // 两个同进程测试端点必须从同一地址冻结邀请。消息仍通过操作系统回环网络传递。
                AddBroadcast(IPAddress.Parse("127.255.255.255"));
                return;
            }
            AddBroadcast(IPAddress.Broadcast);
            if (_multicastAvailable)
            {
                AddBroadcast(DiscoveryGroup);
            }
            // 每张启用的 IPv4 网卡都发送定向广播，不能只取“第一张网卡”，它可能是 VPN 或虚拟机适配器。
            foreach (NetworkInterface network in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (network.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }
                foreach (UnicastIPAddressInformation address in network.GetIPProperties().UnicastAddresses)
                {
                    if (address.Address.AddressFamily != AddressFamily.InterNetwork || address.IPv4Mask == null || IPAddress.IsLoopback(address.Address))
                    {
                        continue;
                    }
                    byte[] ip = address.Address.GetAddressBytes();
                    byte[] mask = address.IPv4Mask.GetAddressBytes();
                    var prefix = new byte[4];
                    for (int index = 0; index < ip.Length; index++)
                    {
                        prefix[index] = (byte)(ip[index] & mask[index]);
                        ip[index] = (byte)(ip[index] | ~mask[index]);
                    }
                    _localNetworks.Add((prefix, mask));
                    AddBroadcast(new IPAddress(ip));
                }
            }
            // 同机两客户端可借回环广播发现彼此，正式邀请仍走各自独占控制端口。
            AddBroadcast(IPAddress.Parse("127.255.255.255"));
        }

        /// <summary>添加广播。</summary>
        private void AddBroadcast(IPAddress address)
        {
            if (_broadcasts.Exists(endpoint => endpoint.Address.Equals(address)))
            {
                return;
            }
            _broadcasts.Add(new IPEndPoint(address, _options.DiscoveryPort));
        }

        /// <summary>本机可同时接收两类邀请。名片标明支持决斗，玩家此刻的搜索模式只影响发出的邀请类型。</summary>
        private DiscoveryPacket MakePacket(string kind, string target, string ticket)
        {
            return new DiscoveryPacket
            {
                magic = Magic,
                version = ProtocolVersion,
                kind = kind,
                id = LocalId,
                target = target,
                name = _name,
                // 只广播玩家可见的设备名和机型，不发送设备唯一标识或账号信息。
                deviceName = SanitizeName(SystemInfo.deviceName),
                deviceModel = SanitizeName(SystemInfo.deviceModel),
                controlPort = LocalControlPort,
                transportPort = _transportPort,
                ticket = ticket,
                supportsDuelInvitation = true,
                busy = _expectedPeer != null || IsConnected
            };
        }

        /// <summary>主动搜索发送查询，空闲接收发低频宣告。仍使用同一票据校验的发现报文。</summary>
        private void Broadcast()
        {
            DiscoveryPacket packet = MakePacket("hello", string.Empty, string.Empty);
            packet.announceOnly = _listenOnly;
            byte[] bytes = _utf8.GetBytes(JsonUtility.ToJson(packet));
            string lastFailure = string.Empty;
            bool sentOnLan = false;
            foreach (IPEndPoint endpoint in _broadcasts)
            {
                string error = SendDatagram(bytes, endpoint);
                if (_options.LoopbackOnly || !IPAddress.IsLoopback(endpoint.Address))
                {
                    if (string.IsNullOrEmpty(error))
                    {
                        sentOnLan = true;
                    }
                    else
                    {
                        lastFailure = error;
                    }
                }
            }
            AnnouncementError = sentOnLan ? string.Empty : lastFailure;
        }

        /// <summary>仅沿邀请选定的路线投递控制包。桥接对端由桥按会话编号路由，禁止回落 UDP。</summary>
        private void SendControl(string kind, LanPeerInfo peer, string ticket)
        {
            if (peer?.ViaBridge == true)
            {
                var control = new WirePacket
                {
                    version = ProtocolVersion, kind = kind, id = LocalId, target = peer.Id, ticket = ticket
                };
                if (_bridge?.Send(_utf8.GetBytes(JsonUtility.ToJson(control))) != true)
                {
                    LastError = "局域网桥发送失败，请重新搜索";
                }
                return;
            }
            if (_control == null || peer == null || !IPAddress.TryParse(peer.Address, out IPAddress address))
            {
                return;
            }
            byte[] bytes = _utf8.GetBytes(JsonUtility.ToJson(MakePacket(kind, peer.Id, ticket)));
            string error = SendDatagram(bytes, new IPEndPoint(address, peer.ControlPort));
            if (!string.IsNullOrEmpty(error))
            {
                LastError = error;
            }
        }

        /// <summary>尝试向指定端点发送一次。返回空串表示套接字已接收字节，失败时返回对应系统原因。</summary>
        private string SendDatagram(byte[] bytes, IPEndPoint endpoint)
        {
            try
            {
                _control?.SendTo(bytes, endpoint);
                return string.Empty;
            }
            catch (SocketException error)
            {
                return DiscoverySocketError(error.SocketErrorCode);
            }
        }

        /// <summary>返回对战会话的接收数据报结果。</summary>
        private void ReceiveDatagrams(Socket socket)
        {
            if (socket == null)
            {
                return;
            }
            for (int count = 0; count < MaxPacketsPerPoll && !_disposed; count++)
            {
                try
                {
                    if (!socket.Poll(0, SelectMode.SelectRead))
                    {
                        break;
                    }
                    EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    int length = socket.ReceiveFrom(_udpBuffer, ref remote);
                    if (length <= 0 || length >= MaxDatagramBytes)
                    {
                        continue;
                    }
                    var packet = JsonUtility.FromJson<DiscoveryPacket>(_utf8.GetString(_udpBuffer, 0, length));
                    HandleDatagram(packet, (IPEndPoint)remote);
                }
                catch (SocketException error)
                {
                    if (error.SocketErrorCode != SocketError.WouldBlock && error.SocketErrorCode != SocketError.MessageSize)
                    {
                        LastError = DiscoverySocketError(error.SocketErrorCode);
                    }
                    break;
                }
                catch (Exception error) when (error is ArgumentException || error is DecoderFallbackException)
                {
                    // 同网可能有完全无关的 UDP 程序；损坏/非 UTF8/非本协议报文只是丢弃，不能中断玩家的模式。
                }
            }
        }

        /// <summary>先确认来源，再区分发现、约棋、决斗和撤回。主动搜索端也回应空闲宣告，两个空闲端不会彼此追发。</summary>
        private void HandleDatagram(DiscoveryPacket packet, IPEndPoint remote)
        {
            if (packet == null || packet.magic != Magic || packet.version != ProtocolVersion || packet.id == LocalId ||
                !Guid.TryParseExact(packet.id, "N", out _) || packet.controlPort != remote.Port || remote.Address.AddressFamily != AddressFamily.InterNetwork)
            {
                return;
            }
            if (packet.kind == "web-bridge")
            {
                ReceiveBridgeNotice(remote);
                return;
            }
            if (packet.kind == "hello")
            {
                bool broadcast = string.IsNullOrEmpty(packet.target);
                if (!broadcast && packet.target != LocalId)
                {
                    return;
                }
                LanPeerInfo discovered = ObservePeer(packet, remote, directed: !broadcast);
                if (broadcast && discovered != null && (!packet.announceOnly || !_listenOnly))
                {
                    // 用本次查询的实际来源回信。列表可能已选择了对方另一张网卡，不能用那条路线回复这一个查询。
                    byte[] reply = _utf8.GetBytes(JsonUtility.ToJson(MakePacket("hello", packet.id, string.Empty)));
                    string error = SendDatagram(reply, remote);
                    if (!string.IsNullOrEmpty(error))
                    {
                        LastError = error;
                    }
                }
                return;
            }
            if (packet.target != LocalId || !Guid.TryParseExact(packet.ticket, "N", out _))
            {
                return;
            }
            string remoteAddress = remote.Address.ToString();
            bool matchesInvitation = _expectedPeer != null && !_expectedPeer.ViaBridge && _expectedPeer.Id == packet.id &&
                _expectedPeer.Address == remoteAddress && _expectedPeer.ControlPort == remote.Port;
            if (packet.kind == "invite" || packet.kind == DuelInviteKind)
            {
                if (matchesInvitation)
                {
                    HandleInvitation(packet, _expectedPeer);
                }
                else if (_observedEndpoints.TryGetValue((packet.id, remote.Address, remote.Port), out double seen) &&
                    Now - seen <= _options.PeerExpirySeconds)
                {
                    LanPeerInfo peer = _peers.Find(item => item.Id == packet.id);
                    if (peer != null && !peer.ViaBridge)
                    {
                        LanPeerInfo route = CopyPeer(peer);
                        route.Address = remoteAddress;
                        route.ControlPort = remote.Port;
                        HandleInvitation(packet, route);
                    }
                }
                return;
            }
            if (!matchesInvitation || packet.ticket != _ticket)
            {
                // UDP 撤回可能比邀请先到。只登记刚才发现过的来源，不能打断当前正在办理的另一张票据。
                if (packet.kind == "cancel" && _observedEndpoints.ContainsKey((packet.id, remote.Address, remote.Port)))
                {
                    RememberClosedInvitation(packet.ticket);
                }
                return;
            }
            if (packet.kind == "accept" && IsHost && !IsConnected && !_acceptedInvitation)
            {
                _acceptedInvitation = true;
                _deadline = Now + _options.ConnectTimeoutSeconds;
                Status = "对方已接受，正在建立局域网直连";
                Changed?.Invoke();
            }
            else if (packet.kind == "decline" || packet.kind == "busy" || packet.kind == "cancel")
            {
                string reason = packet.kind == "decline" ? "对方拒绝了邀请" : packet.kind == "busy" ? "对方正在处理其他邀请或对局" : "对方已取消邀请或离开局域网";
                ResetConnection(reason, true);
            }
        }

        /// <summary>记下新鲜来源用于收邀请。搜索行优先选择收过定向回复的路线，防止稍晚的广播改写邀请地址。</summary>
        private LanPeerInfo ObservePeer(DiscoveryPacket packet, IPEndPoint remote, bool directed)
        {
            LanPeerInfo peer = _peers.Find(item => item.Id == packet.id);
            if (peer?.ViaBridge == true)
            {
                return null;
            }
            double now = Now;
            var endpoint = (packet.id, remote.Address, remote.Port);
            if (_observedEndpoints.Count >= MaxObservedEndpoints && !_observedEndpoints.ContainsKey(endpoint))
            {
                return null;
            }
            if (peer == null)
            {
                if (_peers.Count >= MaxPeers)
                {
                    return null;
                }
                peer = new LanPeerInfo { Id = packet.id };
                _peers.Add(peer);
            }
            _observedEndpoints[endpoint] = now;
            string address = remote.Address.ToString();
            if (peer.HasDirectedReply && now - peer.SeenAt <= _options.PeerExpirySeconds && !directed &&
                (peer.Address != address || peer.ControlPort != remote.Port))
            {
                return peer;
            }
            if (peer.Address != address || peer.ControlPort != remote.Port)
            {
                peer.HasDirectedReply = false;
            }
            peer.HasDirectedReply |= directed;
            string name = SanitizeName(packet.name);
            string deviceName = SanitizeName(packet.deviceName);
            string deviceModel = SanitizeName(packet.deviceModel);
            bool changed = peer.Name != name || peer.DeviceName != deviceName || peer.DeviceModel != deviceModel ||
                peer.Address != address || peer.ControlPort != remote.Port || peer.Busy != packet.busy ||
                peer.SupportsDuelInvitation != packet.supportsDuelInvitation;
            peer.Name = name;
            peer.DeviceName = deviceName;
            peer.DeviceModel = deviceModel;
            peer.Address = address;
            peer.ControlPort = remote.Port;
            peer.Busy = packet.busy;
            peer.SupportsDuelInvitation = packet.supportsDuelInvitation;
            peer.SeenAt = now;
            if (changed)
            {
                Changed?.Invoke();
            }
            return peer;
        }

        /// <summary>收回过期的发现路线和设备行；正在办理的邀请继续使用它已经冻结的路线。</summary>
        private void ExpireDiscovery(double now)
        {
            foreach (var entry in _observedEndpoints)
            {
                if (now - entry.Value > _options.PeerExpirySeconds)
                {
                    _expiredEndpoints.Add(entry.Key);
                }
            }
            foreach (var endpoint in _expiredEndpoints)
            {
                _observedEndpoints.Remove(endpoint);
            }
            _expiredEndpoints.Clear();
            if (_peers.RemoveAll(peer => now - peer.SeenAt > _options.PeerExpirySeconds) > 0)
            {
                Changed?.Invoke();
            }
        }

        /// <summary>按最早失效顺序收回票据。仅在邀请控制包到达时查询，不给游戏逐帧路径增加扫描。</summary>
        private bool IsClosedInvitation(string ticket)
        {
            double now = Now;
            while (_closedInvitations.Count > 0 && _closedInvitations.Peek().Until <= now)
            {
                _closedInvitations.Dequeue();
            }
            foreach (var item in _closedInvitations)
            {
                if (item.Ticket == ticket)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>拒绝、超时和撤回都保护一个邀请周期，最多保留与可见设备数相同的记录。</summary>
        private void RememberClosedInvitation(string ticket)
        {
            if (IsClosedInvitation(ticket))
            {
                return;
            }
            if (_closedInvitations.Count >= MaxPeers)
            {
                _closedInvitations.Dequeue();
            }
            _closedInvitations.Enqueue((ticket, Now + _options.InvitationTimeoutSeconds));
        }

        /// <summary>保存来访邀请并按玩法和票据处理重发。只有原生直连需要临时端口，两条路线均需核对票据。</summary>
        private void HandleInvitation(DiscoveryPacket packet, LanPeerInfo peer)
        {
            if (!peer.ViaBridge && (packet.transportPort < 1 || packet.transportPort > 65535))
            {
                return;
            }
            bool duel = packet.kind == DuelInviteKind;
            if (IsClosedInvitation(packet.ticket) || (duel && !peer.SupportsDuelInvitation))
            {
                SendControl("decline", peer, packet.ticket);
                return;
            }
            if (_expectedPeer != null)
            {
                if (!IsHost && _ticket == packet.ticket && DuelInvitation == duel && _expectedPeer.Id == peer.Id &&
                    _expectedPeer.Address == peer.Address && _expectedPeer.ControlPort == peer.ControlPort)
                {
                    if (_acceptedInvitation || IsConnected)
                    {
                        SendControl("accept", peer, packet.ticket);
                    }
                    return;
                }
                // 另一轮邀约可能先于旧票撤回来。已回忙碌的票不能在旧票清理后因重发而重新弹窗。
                if (packet.ticket != _ticket)
                {
                    RememberClosedInvitation(packet.ticket);
                }
                SendControl("busy", peer, packet.ticket);
                return;
            }
            // 保存邀请时的地址副本：后续另一网卡广播更新列表，不能悄悄更改已获玩家同意的目标端点。
            _expectedPeer = CopyPeer(peer);
            _expectedPeer.DuelInvitation = duel;
            IncomingInvitation = _expectedPeer;
            IsHost = false;
            _ticket = packet.ticket;
            _transportPort = packet.transportPort;
            _deadline = Now + _options.InvitationTimeoutSeconds;
            Status = peer.Name + (duel ? " 邀请你决斗" : " 邀请你进行九路围棋对局");
            Changed?.Invoke();
        }

        /// <summary>复制设备身份、发现路线及能力。邀请玩法由本轮发件或收件单独冻结。</summary>
        private static LanPeerInfo CopyPeer(LanPeerInfo peer)
        {
            return new LanPeerInfo
            {
                Id = peer.Id,
                ViaBridge = peer.ViaBridge,
                Name = peer.Name,
                DeviceName = peer.DeviceName,
                DeviceModel = peer.DeviceModel,
                Address = peer.Address,
                ControlPort = peer.ControlPort,
                Busy = peer.Busy,
                SupportsDuelInvitation = peer.SupportsDuelInvitation,
                SeenAt = peer.SeenAt
            };
        }
    }
}
