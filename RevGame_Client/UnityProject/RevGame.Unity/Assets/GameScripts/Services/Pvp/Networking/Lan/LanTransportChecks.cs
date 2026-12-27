#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace RevGame.Pvp.Networking
{
    /// <summary>
    /// 开发态真实传输夹具：同一 Unity 进程创建两份独立 Socket/UTP 驱动，实际走操作系统 UDP 与 UTP 可靠流水线。
    /// 不修改玩家棋局，也不模拟 Send 的结果；外层自动化每帧 Tick，并在 finally 调用 Dispose。
    /// 这证明同机端点链路，不能代替另一台手机的路由器、防火墙或系统权限验收。
    /// </summary>
    public sealed class LanTransportChecks : IDisposable
    {
        /// <summary>保存可选项，供对战会话读取。</summary>
        private readonly LanPeerOptions _options;
        /// <summary>收集对战会话当前使用的主方已收到条目。</summary>
        private readonly List<string> _hostReceived = new List<string>();
        /// <summary>收集对战会话当前使用的客方已收到条目。</summary>
        private readonly List<string> _guestReceived = new List<string>();
        /// <summary>保存主方，供对战会话读取。</summary>
        private LanPeerTransport _host;
        /// <summary>保存客方，供对战会话读取。</summary>
        private LanPeerTransport _guest;
        /// <summary>保存截止时间，供对战会话读取。</summary>
        private double _deadline;
        /// <summary>白方下一次空闲宣告前，主动查询的黑方必须收到定向回复。</summary>
        private double _replyDeadline;
        /// <summary>保存步骤，供对战会话读取。</summary>
        private int _step;
        /// <summary>跟踪对战会话的客方已关闭是否成立。</summary>
        private bool _guestClosed;
        /// <summary>跟踪对战会话的主方已见断开是否成立。</summary>
        private bool _hostSawDisconnect;
        /// <summary>保存长消息，供对战会话读取。</summary>
        private string _longMessage;

        /// <summary>跟踪对战会话的完成是否成立。</summary>
        public bool Complete { get; private set; }
        /// <summary>跟踪对战会话的已通过是否成立。</summary>
        public bool Passed { get; private set; }
        /// <summary>读取当前详情，由所属对象在状态变化时更新。</summary>
        public string Detail { get; private set; } = "尚未开始";
        /// <summary>读取当前断言，由所属对象在状态变化时更新。</summary>
        public int Assertions { get; private set; }

        /// <summary>用给定的可选项建立局域网传输检查的初始状态。</summary>
        public LanTransportChecks(LanPeerOptions options)
        {
            _options = options;
        }

        /// <summary>先启用白方空闲可见性，错开白方宣告与黑方搜索，验证无需两端点击搜索。</summary>
        public bool Start(out string reason)
        {
            if (_host != null || Complete)
            {
                reason = "传输夹具只能启动一次。";
                return false;
            }
            _host = new LanPeerTransport(_options);
            var guestOptions = new LanPeerOptions(_options.DiscoveryPort, _options.AnnounceSeconds + _options.PeerExpirySeconds,
                _options.AnnounceSeconds + 2 * _options.PeerExpirySeconds, _options.InvitationTimeoutSeconds,
                _options.ConnectTimeoutSeconds, _options.LoopbackOnly);
            _guest = new LanPeerTransport(guestOptions);
            _host.PayloadReceived += message => _hostReceived.Add(message);
            _guest.PayloadReceived += message => _guestReceived.Add(message);
            _host.Disconnected += message => _hostSawDisconnect = true;
            if (!_guest.StartDiscovery("局域网测试白方", out reason, listenOnly: true))
            {
                Fail(reason);
                return false;
            }
            _replyDeadline = Now + _options.PeerExpirySeconds;
            _guest.Poll();
            if (!_host.StartDiscovery("局域网测试黑方", out reason))
            {
                Fail(reason);
                return false;
            }
            _deadline = Now + _options.InvitationTimeoutSeconds + _options.ConnectTimeoutSeconds + _options.PeerExpirySeconds;
            Detail = "等待单端主动搜索发现空闲接收端";
            reason = string.Empty;
            return true;
        }

        /// <summary>轮询两个真实 UDP 端口，验证单端搜索、围棋拒绝、决斗撤回、重新约棋与可靠握手。</summary>
        public void Tick()
        {
            if (Complete || _host == null)
            {
                return;
            }
            _host.Poll();
            if (!_guestClosed)
            {
                _guest.Poll();
            }
            if (_step == 0 && Now >= _replyDeadline)
            {
                Fail("黑方没有在白方下一次空闲宣告前发现它，请检查空闲端响应。");
                return;
            }
            if (Now >= _deadline)
            {
                Fail("步骤 " + _step + " 超时：" + Detail + "；黑方=" + _host.Status + "；白方=" + _guest.Status);
                return;
            }
            switch (_step)
            {
                case 0:
                    if (FindPeer(_host, _guest.LocalId) == null || FindPeer(_guest, _host.LocalId) == null)
                    {
                        return;
                    }
                    Assertions += 2;
                    if (!Check(!_guest.IsSearching, "只打开接收的一端被切换成了主动搜索"))
                    {
                        return;
                    }
                    if (!Check(_host.Invite(_guest.LocalId, out string inviteReason), inviteReason))
                    {
                        return;
                    }
                    Next("等待收到邀请并拒绝");
                    break;
                case 1:
                    if (_guest.IncomingInvitation == null)
                    {
                        return;
                    }
                    if (!Check(!_guest.IncomingInvitation.DuelInvitation, "普通搜索发出的邀请不应显示决斗") ||
                        !Check(_guest.ReplyInvitation(false, out string declineReason), declineReason))
                    {
                        return;
                    }
                    Next("等待拒绝送达后切换决斗搜索");
                    break;
                case 2:
                    LanPeerInfo peer = FindPeer(_host, _guest.LocalId);
                    if (!_hostSawDisconnect || peer == null || peer.Busy)
                    {
                        return;
                    }
                    if (!Check(!_host.IsConnected && !_guest.IsConnected, "拒绝邀请后意外建立连接"))
                    {
                        return;
                    }
                    _hostSawDisconnect = false;
                    if (!Check(_host.StartSearching("局域网测试黑方", out string duelReason, duel: true), duelReason) ||
                        !Check(_host.SearchDuel && _host.Peers.Count == 0, "决斗重搜需要清除旧列表"))
                    {
                        return;
                    }
                    Next("等待决斗模式重新发现同一台设备");
                    break;
                case 3:
                    LanPeerInfo opponent = FindPeer(_host, _guest.LocalId);
                    if (opponent == null || opponent.Busy)
                    {
                        return;
                    }
                    if (!Check(opponent.SupportsDuelInvitation, "新版本必须声明能接收决斗邀请") ||
                        !Check(_host.Invite(opponent.Id, out string duelInviteReason), duelInviteReason))
                    {
                        return;
                    }
                    Next("等待空闲接收端收到决斗票据");
                    break;
                case 4:
                    if (_guest.IncomingInvitation == null)
                    {
                        return;
                    }
                    if (!Check(_guest.IncomingInvitation.DuelInvitation && _host.PendingPeerId == _guest.LocalId &&
                        !_guest.CanSearch && !_guest.SearchDuel, "来访决斗应冻结玩法且不改变接收端搜索模式"))
                    {
                        return;
                    }
                    // 原搜索按钮在已发出但未获接受时可撤回决斗，只有新搜索返回的名片才能再次邀约。
                    if (!Check(_host.StartSearching("局域网测试黑方", out string goReason), goReason) ||
                        !Check(!_host.SearchDuel && !_host.PendingOutgoingInvitation && _host.Peers.Count == 0, "围棋重搜没有撤回决斗"))
                    {
                        return;
                    }
                    Next("等待撤回已送达，再次邀请围棋");
                    break;
                case 5:
                    LanPeerInfo refreshed = FindPeer(_host, _guest.LocalId);
                    if (_guest.IncomingInvitation != null || refreshed == null || refreshed.Busy)
                    {
                        return;
                    }
                    if (!Check(_host.Invite(_guest.LocalId, out string retryReason), retryReason))
                    {
                        return;
                    }
                    Next("重新邀请后等待接受");
                    break;
                case 6:
                    if (_guest.IncomingInvitation == null)
                    {
                        return;
                    }
                    if (!Check(!_guest.IncomingInvitation.DuelInvitation && !_host.DuelInvitation, "围棋重搜后不应复用决斗邀请") ||
                        !Check(_guest.ReplyInvitation(true, out string acceptReason), acceptReason))
                    {
                        return;
                    }
                    Next("等待 UTP 连接和随机票据握手");
                    break;
                case 7:
                    if (!_host.IsConnected || !_guest.IsConnected)
                    {
                        return;
                    }
                    if (!Check(_host.IsHost && !_guest.IsHost, "邀请者/受邀者连接角色错误"))
                    {
                        return;
                    }
                    // 中文 UTF8 大于单个 MTU，确保测试实际覆盖 UTP 分片与可靠有序流水线。
                    _longMessage = new string('棋', 1500);
                    for (int index = 0; index < 3; index++)
                    {
                        string value = index == 1 ? _longMessage : "move:" + index;
                        if (!Check(_host.Send(value, out string hostReason), hostReason) || !Check(_guest.Send(value, out string guestReason), guestReason))
                        {
                            return;
                        }
                    }
                    Next("等待双向可靠有序消息与大包分片");
                    break;
                case 8:
                    if (_hostReceived.Count < 3 || _guestReceived.Count < 3)
                    {
                        return;
                    }
                    for (int index = 0; index < 3; index++)
                    {
                        string expected = index == 1 ? _longMessage : "move:" + index;
                        if (!Check(_hostReceived[index] == expected && _guestReceived[index] == expected, "消息顺序或 UTF8 分片内容不一致"))
                        {
                            return;
                        }
                    }
                    _guest.Dispose();
                    _guestClosed = true;
                    Next("等待对方退出通知和端口释放");
                    break;
                case 9:
                    if (!_hostSawDisconnect)
                    {
                        return;
                    }
                    if (!Check(!_host.IsConnected && _host.IsDiscovering && !_guest.IsDiscovering, "退出后连接/发现生命周期错误"))
                    {
                        return;
                    }
                    _host.Dispose();
                    if (!Check(!_host.IsDiscovering, "房主发现端口未关闭"))
                    {
                        return;
                    }
                    Complete = true;
                    Passed = true;
                    Detail = "真实 UDP 双端发现、围棋拒绝、决斗撤回、切回围棋、UTP 双向有序分片、掉线提示和释放全部通过";
                    break;
            }
        }

        /// <summary>执行下一个，处理本次对战会话操作。</summary>
        private void Next(string detail)
        {
            _step++;
            Detail = detail;
        }

        /// <summary>检查当前对战会话。</summary>
        private bool Check(bool condition, string reason)
        {
            if (!condition)
            {
                Fail(reason);
                return false;
            }
            Assertions++;
            return true;
        }

        /// <summary>执行失败，处理本次对战会话操作。</summary>
        private void Fail(string reason)
        {
            Complete = true;
            Passed = false;
            Detail = reason;
            Dispose();
        }

        /// <summary>查找对端。</summary>
        private static LanPeerInfo FindPeer(LanPeerTransport owner, string id)
        {
            foreach (LanPeerInfo peer in owner.Peers)
            {
                if (peer.Id == id)
                {
                    return peer;
                }
            }
            return null;
        }

        /// <summary>对战会话读取的当前时刻，由当前实例提供。</summary>
        private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        /// <summary>结束当前实例的使用并收回它持有的资源。</summary>
        public void Dispose()
        {
            _host?.Dispose();
            _guest?.Dispose();
        }
    }
}
#endif
