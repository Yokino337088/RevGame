using System;
using System.Net;
using System.Text;
using UnityEngine;

namespace RevGame.Pvp.Networking
{
    /// <summary>网页和原生共用的桥接会话。仅在局域网授权范围内登记，所有业务仍走原邀请、握手和规则裁决。</summary>
    public sealed partial class LanPeerTransport
    {
        /// <summary>本地桥固定端口。来包只能证明信标来源，不能指定其它目标地址或端口。</summary>
        private const int BridgePort = 47780;
        /// <summary>当前发现会话的桥接连接。原生 UDP 直连可以独立工作。</summary>
        private LanBridgeChannel _bridge;
        /// <summary>最后一次桥接回执的单调时钟时间，等待注册和心跳均有上限。</summary>
        private double _bridgeLastReply;
        /// <summary>下一次允许登记本机搜索、空闲及忙碌状态的时间。</summary>
        private double _nextBridgeHello;
        /// <summary>桥不可达后限制原生端对重复信标的连接尝试。</summary>
        private double _bridgeRetryAt;
        /// <summary>记住已授权的监听或已连通过的会话。首次连接未获许可时等待玩家再次操作。</summary>
        private bool _retryBrowser;

        /// <summary>桥已确认登记，供玩家界面和开发态诊断核对。</summary>
        public bool BridgeReady { get; private set; }
        /// <summary>网页已发起连接，等待浏览器许可及桥接回执时仍可撤销。</summary>
        public bool BridgePending => _bridge != null && !BridgeReady;
        /// <summary>已冻结对手是否走局域网桥，避免直连消息与桥接消息串用。</summary>
        public bool UsesBridge => _expectedPeer?.ViaBridge == true;

        /// <summary>只有浏览器在玩家请求时直接连桥。原生端等待本地游戏信标。</summary>
        private bool BeginBrowserDiscovery(out string reason)
        {
            _bridge = new LanBridgeChannel(null);
            if (_bridge.Closed)
            {
                _bridge = null;
                _retryBrowser = false;
                reason = "无法打开局域网桥，请检查网页入口和浏览器的本地网络权限";
                LastError = Status = reason;
                return false;
            }
            _bridgeLastReply = Now;
            _nextBridgeHello = 0;
            Status = "正在连接同网桥，请允许浏览器访问本地网络";
            LastError = reason = string.Empty;
            Changed?.Invoke();
            return true;
        }

        /// <summary>只对确属本地网段的私网信标建立连接，固定路径、固定端口，跳过回环夹具。</summary>
        private void ReceiveBridgeNotice(IPEndPoint remote)
        {
            if (_options.LoopbackOnly || _bridge != null || Now < _bridgeRetryAt || remote.Port != BridgePort ||
                !IsBridgeNeighbor(remote.Address))
            {
                return;
            }
            _bridgeLastReply = Now;
            _nextBridgeHello = 0;
            try
            {
                _bridge = new LanBridgeChannel(remote.Address.ToString());
            }
            catch (Exception error) when (error is NotSupportedException || error is InvalidOperationException)
            {
                // 原生平台缺少 WebSocket 支持时仍保持已有 UDP 发现。
                _bridgeRetryAt = Now + 30;
                LastError = "当前系统未能打开局域网桥连接";
            }
        }

        /// <summary>用采集广播地址时记录的本机掩码检查来源，防止把外网或其它子网当作局域网服务。</summary>
        private bool IsBridgeNeighbor(IPAddress remote)
        {
            if (IPAddress.IsLoopback(remote))
            {
                return true;
            }
            byte[] ip = remote.GetAddressBytes();
            if (ip.Length != 4 || !(ip[0] == 10 || (ip[0] == 192 && ip[1] == 168) ||
                (ip[0] == 172 && ip[1] >= 16 && ip[1] <= 31)))
            {
                return false;
            }
            foreach (var network in _localNetworks)
            {
                bool matches = true;
                for (int index = 0; index < 4; index++)
                {
                    if ((ip[index] & network.Mask[index]) != network.Prefix[index])
                    {
                        matches = false;
                        break;
                    }
                }
                if (matches)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>每次只消费有界数量的消息。登记后保持心跳，超时撤掉网页设备，原生端仍能继续 UDP。</summary>
        private void PollBridge(double now)
        {
            if (_retryBrowser && _bridge == null && now >= _bridgeRetryAt)
            {
                BeginBrowserDiscovery(out _);
            }
            LanBridgeChannel channel = _bridge;
            if (channel == null)
            {
                return;
            }
            for (int index = 0; index < MaxPacketsPerPoll; index++)
            {
                byte[] bytes = channel.Read();
                if (bytes == null)
                {
                    break;
                }
                try
                {
                    HandleBridgeMessage(bytes);
                }
                catch (Exception error) when (error is ArgumentException || error is DecoderFallbackException)
                {
                    channel.Dispose();
                }
                if (_bridge != channel || _disposed)
                {
                    return;
                }
            }

            if (channel.Closed || now - _bridgeLastReply > (BridgeReady ? 10.0 : 15.0))
            {
                DropBridge();
                return;
            }
            if (!channel.Open)
            {
                return;
            }
            if (now >= _nextBridgeHello)
            {
                var hello = new DiscoveryPacket
                {
                    version = ProtocolVersion,
                    kind = "hello",
                    id = LocalId,
                    name = _name,
                    deviceModel = Application.platform == RuntimePlatform.Android ? "Android" : "Windows",
                    announceOnly = _listenOnly,
                    supportsDuelInvitation = true,
                    busy = _expectedPeer != null
                };
                if (!channel.Send(_utf8.GetBytes(JsonUtility.ToJson(hello))))
                {
                    DropBridge();
                    return;
                }
                _nextBridgeHello = now + _options.AnnounceSeconds;
            }
            if (BridgeReady && UsesBridge)
            {
                while (_outbox.Count > 0)
                {
                    if (!channel.Send(_outbox.Peek()))
                    {
                        DropBridge();
                        return;
                    }
                    _outbox.Dequeue();
                }
            }
        }

        /// <summary>只有桥登记过的设备才可发邀请。接受后两端复用已有的 auth、welcome 和 data 信封。</summary>
        private void HandleBridgeMessage(byte[] bytes)
        {
            var packet = JsonUtility.FromJson<DiscoveryPacket>(_utf8.GetString(bytes));
            if (packet == null || packet.version != ProtocolVersion || !Guid.TryParseExact(packet.id, "N", out _))
            {
                return;
            }
            if (packet.kind == "ready" && packet.id == LocalId)
            {
                _bridgeLastReply = Now;
                if (!BridgeReady)
                {
                    BridgeReady = true;
                    _retryBrowser = false;
                    if (_control == null && _expectedPeer == null)
                    {
                        LastError = string.Empty;
                        Status = _listenOnly ? "已接入同网桥，等待邀请" : "已接入同网桥，正在搜索";
                    }
                    Changed?.Invoke();
                }
                return;
            }
            if (!BridgeReady || packet.id == LocalId)
            {
                return;
            }
            if (packet.kind == "peer")
            {
                ObserveBridgePeer(packet);
                return;
            }
            if (packet.kind == "gone")
            {
                if (UsesBridge && _expectedPeer.Id == packet.id)
                {
                    ResetConnection("对方已离开局域网桥", true);
                }
                if (_peers.RemoveAll(item => item.ViaBridge && item.Id == packet.id) > 0)
                {
                    Changed?.Invoke();
                }
                return;
            }
            if (packet.target != LocalId || !Guid.TryParseExact(packet.ticket, "N", out _))
            {
                return;
            }

            if (packet.kind == "invite" || packet.kind == DuelInviteKind)
            {
                LanPeerInfo caller = _peers.Find(item => item.ViaBridge && item.Id == packet.id);
                if (caller != null && Now - caller.SeenAt <= _options.PeerExpirySeconds)
                {
                    HandleInvitation(packet, caller);
                }
                return;
            }
            if (!UsesBridge || _expectedPeer.Id != packet.id || packet.ticket != _ticket)
            {
                return;
            }
            if (packet.kind == "accept" && IsHost && !_acceptedInvitation)
            {
                _acceptedInvitation = true;
                _deadline = Now + _options.ConnectTimeoutSeconds;
                Status = "对方已接受，正在核对桥接会话";
                Changed?.Invoke();
            }
            else if (packet.kind == "cancel" || packet.kind == "decline" || packet.kind == "busy")
            {
                ResetConnection(packet.kind == "busy" ? "对方正在处理邀请或对局" :
                    packet.kind == "decline" ? "对方拒绝了邀请" : "对方已离开局域网桥", true);
            }
            else if (_acceptedInvitation && (packet.kind == "auth" || packet.kind == "welcome" || packet.kind == "data"))
            {
                HandleWire(bytes);
            }
        }

        /// <summary>按会话标识合并名片。原生的 UDP 地址不能被同名桥接行覆盖。</summary>
        private void ObserveBridgePeer(DiscoveryPacket packet)
        {
            LanPeerInfo peer = _peers.Find(item => item.Id == packet.id);
            if (peer == null)
            {
                if (_peers.Count >= MaxPeers)
                {
                    return;
                }
                peer = new LanPeerInfo { Id = packet.id, ViaBridge = true, Address = "局域网桥" };
                _peers.Add(peer);
            }
            if (!peer.ViaBridge)
            {
                return;
            }
            peer.SeenAt = Now;
            string name = SanitizeName(packet.name);
            if (peer.Name == name && peer.Busy == packet.busy && peer.DeviceModel == packet.deviceModel &&
                peer.SupportsDuelInvitation == packet.supportsDuelInvitation)
            {
                return;
            }
            peer.Name = name;
            peer.DeviceName = SanitizeName(packet.deviceName);
            peer.DeviceModel = SanitizeName(packet.deviceModel);
            peer.Busy = packet.busy;
            peer.SupportsDuelInvitation = packet.supportsDuelInvitation;
            Changed?.Invoke();
        }

        /// <summary>断开或超时立即移除桥接名片。原生直连中的棋局和 UDP 监听继续由原所有者持有。</summary>
        private void DropBridge()
        {
            // 大厅可能早于桥启动。等待期间保留玩家的被动模式，首次连接失败且未授权的网页不循环请求。
            _retryBrowser = _control == null && !IsConnected && (BridgeReady || _retryBrowser);
            _bridgeRetryAt = Now + (BridgeReady ? 3.0 : 12.0);
            _bridge?.Dispose();
            _bridge = null;
            BridgeReady = false;
            _peers.RemoveAll(item => item.ViaBridge);
            if (UsesBridge)
            {
                ResetConnection("局域网桥已断开，请重新搜索并邀请", true);
            }
            else if (_control == null)
            {
                LastError = Status = _retryBrowser ? "等待局域网桥上线，请检查桥接程序和浏览器权限" : "连接失败，请检查局域网桥和浏览器权限后重试";
            }
            Changed?.Invoke();
        }
    }
}
