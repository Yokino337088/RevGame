using System;

namespace RevGame.Pvp.Networking
{
    /// <summary>局域网连接参数由 PvP 配置提供；时间单位全部是现实秒，不受游戏暂停和倍速影响。</summary>
    public sealed class LanPeerOptions
    {
        // 同一局域网所有端点监听的发现端口。邀请和对局另用各自独占端口。
        public readonly int DiscoveryPort;
        // 每隔多少现实秒广播一次本机可发现信息。
        public readonly double AnnounceSeconds;
        // 多少秒未收到更新就从搜索列表移除设备，必须比广播间隔长。
        public readonly double PeerExpirySeconds;
        // 玩家接受或拒绝邀请的最长等待秒数。
        public readonly double InvitationTimeoutSeconds;
        // 接受邀请后建立 UTP 连接的最长等待秒数，也用于连接超时。
        public readonly double ConnectTimeoutSeconds;

        // 同机验收只选回环地址，避免两端发现时各取一张不同网卡。普通玩家仍按所有网卡搜索。
        internal readonly bool LoopbackOnly;

        // 创建发现与超时配置。参数不合法时在创建 Socket 前失败，避免半初始化的端点。
        public LanPeerOptions(int discoveryPort, double announceSeconds, double peerExpirySeconds, double invitationTimeoutSeconds, double connectTimeoutSeconds, bool loopbackOnly = false)
        {
            if (discoveryPort < 1024 || discoveryPort > 65535 || announceSeconds <= 0 || peerExpirySeconds <= announceSeconds || invitationTimeoutSeconds <= 0 || connectTimeoutSeconds <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(discoveryPort), "局域网端口或超时配置无效。");
            }
            DiscoveryPort = discoveryPort;
            AnnounceSeconds = announceSeconds;
            PeerExpirySeconds = peerExpirySeconds;
            InvitationTimeoutSeconds = invitationTimeoutSeconds;
            ConnectTimeoutSeconds = connectTimeoutSeconds;
            LoopbackOnly = loopbackOnly;
        }
    }

    /// <summary>一次发现的设备；Id 是本次运行的随机标识，不使用硬件标识，也不保存到玩家存档。</summary>
    public sealed class LanPeerInfo
    {
        /// <summary>提供对战会话中标识的当前值。</summary>
        public string Id { get; internal set; }
        /// <summary>提供对战会话中名称的当前值。</summary>
        public string Name { get; internal set; }
        /// <summary>提供对战会话中设备名称的当前值。</summary>
        public string DeviceName { get; internal set; }
        /// <summary>提供对战会话中设备数据模型的当前值。</summary>
        public string DeviceModel { get; internal set; }
        /// <summary>提供对战会话中地址的当前值。</summary>
        public string Address { get; internal set; }
        /// <summary>提供对战会话中控制端口的当前值。</summary>
        public int ControlPort { get; internal set; }
        /// <summary>跟踪对战会话的忙碌是否成立。</summary>
        public bool Busy { get; internal set; }
        /// <summary>设备在发现名片中明确声明能处理独立决斗邀请，旧端未声明时只可约棋。</summary>
        public bool SupportsDuelInvitation
        {
            get;
            internal set;
        }
        /// <summary>仅在冻结的邀请副本上记录本次约战类型，普通设备行不受对方搜索偏好影响。</summary>
        public bool DuelInvitation
        {
            get;
            internal set;
        }
        /// <summary>对战会话用来判定已见时刻的时间点。</summary>
        internal double SeenAt;
        /// <summary>当前展示路线已经给本机发过定向回复，普通广播仅在换路或过期时替代它。</summary>
        internal bool HasDirectedReply;
        /// <summary>这条路线是否来自本次局域网桥接会话，邀请后随身份一起冻结。</summary>
        public bool ViaBridge { get; internal set; }
    }
}
