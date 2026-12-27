using System;
using RevGame.Pvp.Duel;
using RevGame.Pvp.Networking;
using UnityEngine;

namespace RevGame.Pvp
{
    /// <summary>管理跨页被动发现和局域网邀约。接受邀请才将传输移交对局，玩法由已冻结的邀请决定。</summary>
    public sealed partial class PvpService
    {
        /// <summary>授权只记录在当前设备，默认关闭。</summary>
        private const string LobbyLanPermissionKey = "RevGame.Pvp.LobbyLanAllowed.v1";
        /// <summary>被发现时使用玩家在局域网界面填写的昵称。</summary>
        private const string LobbyLanNameKey = "RevGame.Pvp.LobbyLanName.v1";
        /// <summary>只标识独立决斗的握手结构。原生规则仍核对联网指纹，无需围棋场次与棋钟一致。</summary>
        private const string LanDuelProtocolVersion = "revduel-1";
        /// <summary>大厅持有的空闲接收器。被对局接管后此处立即清空。</summary>
        private LanPeerTransport _lobbyLan;
        /// <summary>可靠通道建立后等待对端规则握手的截止秒数，使用服务单调时钟。</summary>
        private double _lanHelloDeadline;
        /// <summary>仅邀请方在建立决斗连接时生成新局号，与网络票据分开，下一次握手重新生成。</summary>
        private string _invitedDuelId;

        /// <summary>跨页监听是否已持有端口。</summary>
        internal bool LobbyLanListening => _lobbyLan != null;

        /// <summary>玩家是否允许在前台各页面被同网棋友发现。</summary>
        internal static bool LobbyLanAllowed => PlayerPrefs.GetInt(LobbyLanPermissionKey, 0) == 1;

        /// <summary>大厅监听和局域网页共用玩家上一次明确保存的昵称。</summary>
        internal static string LobbyLanNickname => PlayerPrefs.GetString(LobbyLanNameKey, "棋友");

        /// <summary>尚未决定的来访邀请。大厅只读取这一个有票据校验的请求。</summary>
        internal LanPeerInfo LobbyLanInvitation => _lobbyLan?.IncomingInvitation;

        /// <summary>由玩家在局域网页明确开关授权，同时保存本机昵称。</summary>
        internal static void SetLobbyLanPermission(bool allowed, string nickname)
        {
            PlayerPrefs.SetInt(LobbyLanPermissionKey, allowed ? 1 : 0);
            if (allowed)
            {
                PlayerPrefs.SetString(LobbyLanNameKey, CleanName(nickname));
            }
            PlayerPrefs.Save();
        }

        /// <summary>打开大厅的被动接收端口。失败只写诊断，玩家仍可玩其它模式。</summary>
        internal void StartLobbyLan(PvpConfig config)
        {
            if (_lobbyLan != null || !LobbyLanAllowed)
            {
                return;
            }
            var options = new LanPeerOptions(config.discoveryPort, config.announceSeconds, config.peerExpirySeconds,
                config.invitationTimeoutSeconds, config.connectTimeoutSeconds);
            var listener = new LanPeerTransport(options);
            if (listener.StartDiscovery(LobbyLanNickname, out string reason, listenOnly: true, resumeListener: true))
            {
                _lobbyLan = listener;
            }
            else
            {
                listener.Dispose();
                Revolution.RevLog.Warn("大厅局域网接收不可用：" + reason, "Pvp");
            }
        }

        /// <summary>大厅低频观察调用。只有持有接收器时才读取本地网络。</summary>
        internal void PollLobbyLan()
        {
            _lobbyLan?.Poll();
        }

        /// <summary>拒绝当前邀请，保留本机可被发现的授权和监听。</summary>
        internal void DeclineLobbyLanInvitation()
        {
            _lobbyLan?.ReplyInvitation(false, out _);
        }

        /// <summary>只在玩家明确接受后取得原接收器，避免切场释放仍需回复的邀请票据。</summary>
        internal LanPeerTransport TakeLobbyLanInvitation()
        {
            if (LobbyLanInvitation == null)
            {
                return null;
            }
            LanPeerTransport listener = _lobbyLan;
            _lobbyLan = null;
            return listener;
        }

        /// <summary>转交已有票据给本轮对战服务，保留收到的玩法类型，继续走接受、连接和规则握手。</summary>
        internal bool AdoptLobbyLanInvitation(LanPeerTransport listener)
        {
            Mode = PvpConnectionMode.Lan;
            Nickname = LobbyLanNickname;
            AttachLan(listener);
            if (!listener.ReplyInvitation(true, out string reason))
            {
                Lan = null;
                listener.Dispose();
                Status = reason;
                Revision++;
                return false;
            }
            return true;
        }

        /// <summary>退出大厅或结束服务时关闭仍由大厅持有的端口。</summary>
        internal void StopLobbyLan()
        {
            LanPeerTransport listener = _lobbyLan;
            _lobbyLan = null;
            listener?.Dispose();
        }

        /// <summary>独立决斗不建立棋盘。双方交换各自的联网指纹，只有邀请方有权分配新局号。</summary>
        private void BeginLanDuelHandshake(bool isHost)
        {
            _invitedDuelId = isHost ? Guid.NewGuid().ToString("N") : string.Empty;
            var hello = new PvpLanMessage
            {
                type = "duel-hello",
                name = Nickname,
                version = LanDuelProtocolVersion,
                rules = _invitedDuelId,
                duelRequest = DuelRequestFor(DuelAuthority.Read)
            };
            if (!SendLan(hello))
            {
                Lan.RejectHandshake("无法发送决斗握手，请重新邀请");
                return;
            }
            Status = "正在核对双方决斗版本…";
            Revision++;
        }

        /// <summary>只处理独立决斗专用握手、双席输入与退出。即使收到棋谱同步或挑战指令，也不会创建围棋对局。</summary>
        private void ReceiveInvitedDuel(PvpLanMessage message)
        {
            if (_lanHello)
            {
                if (message.type == "leave")
                {
                    OnNetworkError("对方已离开决斗");
                }
                else if (Connected && (message.type == "duel-input" || message.type == "duel-frame"))
                {
                    ReceiveLanDuel(message);
                }
                return;
            }

            // 对端未声明同一玩法或原生规则不同，直接释放本轮连接，禁止降级成约棋。
            bool host = MySide == GoSide.Black;
            bool validId = host ? string.IsNullOrEmpty(message.rules) : Guid.TryParseExact(message.rules, "N", out _);
            if (message.type != "duel-hello" || message.version != LanDuelProtocolVersion || !validId ||
                message.duelRequest?.fingerprint != DuelAuthority.NetworkFingerprint || Core != null || DuelId.Length != 0)
            {
                throw new InvalidOperationException("双方决斗邀请或版本不一致，请更新后重新邀请");
            }
            string id = host ? _invitedDuelId : message.rules;
            // 邀请方拥有联网封帧器，双方使用同一局号创建本地副本。两端依旧要完成正式选角、预加载和就绪屏障。
            if (host)
            {
                _duelAuthority = new DuelAuthority(id, networked: true, now: _clock.ElapsedMilliseconds);
            }
            ActivateDuel(id);
            if (DuelId != id)
            {
                string error = DuelError;
                ResetDuel();
                throw new InvalidOperationException("无法启动决斗：" + error);
            }
            BlackName = host ? Nickname : CleanName(message.name);
            WhiteName = host ? CleanName(message.name) : Nickname;
            _lanHello = true;
            Connected = true;
            Status = "已连接，进入决斗选角";
            Revision++;
        }
    }
}
