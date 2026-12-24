using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Fantasy.Async;
using Fantasy.Platform.Net;
using Fantasy.Network;
using Fantasy.Network.Interface;
using RevGame.Pvp.Duel;

namespace Fantasy;

/// <summary>保留唯一公网 UDP 入口。KCP 对端各占一个回环映射，实时包经认证后回 Gate 场景处理。</summary>
internal sealed class DuelGateway : IDisposable
{
    // 同一进程只为既有的单 Gate 部署注册一个入口。
    internal static DuelGateway? Live;
    // 公网上监听原配置的地址与端口。
    private readonly UdpClient _front;
    // 仅本机可以访问 Fantasy 内层 KCP。
    private readonly IPEndPoint _internal;
    // KCP 映射只在接收循环增删，超时回收。
    private readonly Dictionary<IPEndPoint, Relay> _peers = new();
    // 停机后取消异步接收。
    private readonly CancellationTokenSource _exit = new();
    // 尚未交由 Gate 的实时包数，避免无限积压。
    private int _posted;
    // 在场景创建完成时赋值。
    internal volatile Action<Action>? Dispatch;
    // 仅 Gate 线程访问的路由表。
    private readonly Dictionary<long, Link> _links = new();
    // 控制连接对应的唯一授权。
    private readonly Dictionary<Session, Link> _owners = new();

    // 一个公网源地址对应一个回环套接字，保留 Fantasy 自身的端点检查。
    private sealed class Relay : IDisposable
    {
        // 不让其他进程向这个回程套接字注入回复。
        internal readonly UdpClient Socket = new(AddressFamily.InterNetwork);
        // 本机单调时间戳。
        internal long Last;
        // 关闭时终止接收。
        public void Dispose()
        {
            Socket.Dispose();
        }
    }

    // 在网络框架绑定前安装分流器，未知拓扑和显式关闭时不修改配置。
    internal static void Install()
    {
        var machines = MachineConfigData.Instance.List;
        var gates = SceneConfigData.Instance.List.Where(x => x.SceneTypeString == "Gate" && x.OuterPort > 0).ToArray();
        if (machines.Count != 1 || gates.Length != 1 || gates[0].NetworkProtocol != "KCP" ||
            SceneConfigData.Instance.List.Count(x => x.OuterPort != 0) != 1 ||
            Environment.GetEnvironmentVariable("REVGO_REALTIME") == "0")
        {
            return;
        }
        var machine = machines[0];
        var gate = gates[0];
        var endpoint = new IPEndPoint(IPAddress.Parse(machine.OuterBindIP), gate.OuterPort);
        var gateway = new DuelGateway(endpoint);
        machine.OuterBindIP = "127.0.0.1";
        gate.OuterPort = gateway._internal.Port;
        Live = gateway;
        Log.Info($"[RevGame] UDP mux Listen {endpoint} KCP loopback {gateway._internal}");
    }

    // 选择一个本机临时端口留给 Fantasy，公网端口一直由当前实例持有。
    private DuelGateway(IPEndPoint endpoint)
    {
        _front = new UdpClient(endpoint);
        using var local = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        _internal = (IPEndPoint)local.Client.LocalEndPoint!;
        _ = Route();
    }

    // 将连接和实时数据分开处理；只允许 KCP 请求连接包创建映射。
    private async Task Route()
    {
        long sweep = 0;
        int opened = 0;
        long period = 0;
        try
        {
            while (!_exit.IsCancellationRequested)
            {
                try
                {
                    var packet = await _front.ReceiveAsync(_exit.Token).ConfigureAwait(false);
                    byte[] data = packet.Buffer;
                    var remote = packet.RemoteEndPoint;
                    long now = Environment.TickCount64;
                    if (now >= sweep)
                    {
                        sweep = now + 5000;
                        foreach (var item in _peers.Where(x => now - x.Value.Last > 60000).ToArray())
                        {
                            _peers.Remove(item.Key);
                            item.Value.Dispose();
                        }
                    }
                    if (data.Length < 5 || data.Length > 2048)
                    {
                        continue;
                    }
                    if (data[0] == DuelWire.Magic)
                    {
                        var post = Dispatch;
                        if (post == null || data.Length < 48 || data.Length > DuelWire.MaxBytes ||
                            Volatile.Read(ref _posted) >= 512)
                        {
                            continue;
                        }
                        Interlocked.Increment(ref _posted);
                        post(() =>
                        {
                            try
                            {
                                Receive(data, remote, null);
                            }
                            finally
                            {
                                Interlocked.Decrement(ref _posted);
                            }
                        });
                        continue;
                    }
                    if (!_peers.TryGetValue(remote, out var peer))
                    {
                        if (now >= period)
                        {
                            opened = 0;
                            period = now + 1000;
                        }
                        if (data[0] != 1 || data.Length != 5 || _peers.Count >= 2048 || opened >= 128)
                        {
                            continue;
                        }
                        opened++;
                        peer = new Relay();
                        peer.Socket.Connect(_internal);
                        _peers.Add(remote, peer);
                        _ = Reply(peer, remote);
                    }
                    peer.Last = now;
                    peer.Socket.Send(data, data.Length);
                }
                catch (SocketException)
                {
                    // 单份数据报失败交给原 KCP 超时策略处理。
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            foreach (var peer in _peers.Values)
            {
                peer.Dispose();
            }
            _peers.Clear();
        }
    }

    // 向原始端点回送 KCP，不改变数据报边界。
    private async Task Reply(Relay peer, IPEndPoint target)
    {
        try
        {
            while (!_exit.IsCancellationRequested)
            {
                try
                {
                    var packet = await peer.Socket.ReceiveAsync(_exit.Token).ConfigureAwait(false);
                    _front.Client.SendTo(packet.Buffer, target);
                }
                catch (SocketException) when (!_exit.IsCancellationRequested)
                {
                    await Task.Delay(10, _exit.Token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    // 每席持有独立签名、回程地址和已发布历史，不共享其他玩家的回执。
    private sealed class Link
    {
        // 玩家已经认证的控制连接。
        internal required Session Owner;
        // 连接实例代次，防止池化后复用。
        internal required long Generation;
        // 已获得挑战资格的房间号。
        internal required string Room;
        // 绑定时的座位代次。
        internal required long Epoch;
        // 控制链握手材料，绝不写日志。
        internal required string Grant;
        // 双向鉴权和防重放窗口。
        internal required DuelWire Wire;
        // 最近认证成功的实时 UDP 端点。
        internal IPEndPoint? Remote;
        // 实验用第二 KCP 会话。
        internal Session? Second;
        // 第二连接的代次。
        internal long SecondId;
        // 只有最近验证过双向的席位才切换下行。
        internal long ActiveUntil;
        // 实时输入路由的上次选择性确认基线。
        internal int Through;
        // 基线之后已收到的三十二帧。
        internal int Mask;
        // 端点要求的冗余上限。
        internal int Copies = 3;
        // 每席缓存最近一百二十八个已经完成日志提交的帧字。
        internal readonly (int Frame, int Word)[] History = new (int, int)[128];
        // 限制探测包和输入包总频率。
        internal long Period;
        // 本秒已验证的报文数。
        internal int Count;
        // 每次重发缺段之间保留间隔。
        internal long RepairAt;
    }

    // 只在已验证的主链就绪时授权，重复就绪不重置序号。
    internal string Grant(Session owner, string room, long epoch)
    {
        if (_owners.TryGetValue(owner, out var previous))
        {
            if (previous.Room == room && previous.Epoch == epoch && previous.Generation == owner.RuntimeId)
            {
                return previous.Grant;
            }
            Revoke(owner);
        }
        var grant = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(40));
        var link = new Link { Owner = owner, Generation = owner.RuntimeId, Room = room, Epoch = epoch,
            Grant = grant, Wire = new DuelWire(grant, true) };
        _owners.Add(owner, link);
        _links.Add(link.Wire.Id, link);
        return grant;
    }

    // 主链失效后实时链不能继续独立提交。
    internal void Revoke(Session owner)
    {
        if (_owners.Remove(owner, out var link))
        {
            _links.Remove(link.Wire.Id);
            link.Wire.Dispose();
        }
    }

    // 校验当前房间、主链和席位，双 KCP 和 UDP 共用相同认证。
    internal void Receive(byte[] data, IPEndPoint? remote, Session? second)
    {
        if (data == null || data.Length < 48 || data.Length > DuelWire.MaxBytes ||
            !_links.TryGetValue(BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(4)), out var link))
        {
            return;
        }
        var owner = link.Owner;
        var player = owner.IsDisposed || owner.RuntimeId != link.Generation ? null :
            owner.Scene.GetComponent<GoLobbyComponent>()?.Player(owner);
        if (player?.Room is not { } room || room.RoomId != link.Room || player.Side is < 1 or > 2 ||
            room.DuelSeatEpochs[player.Side - 1] != link.Epoch || room.ClosedAt != 0)
        {
            return;
        }
        Span<int> words = stackalloc int[10];
        if (!link.Wire.Open(data, data.Length, words, out byte kind, out int count))
        {
            return;
        }
        long now = Environment.TickCount64;
        if (now >= link.Period)
        {
            link.Count = 0;
            link.Period = now + 1000;
        }
        if (++link.Count > 60)
        {
            return;
        }
        if (link.Wire.Newest)
        {
            link.Remote = remote;
            link.Second = second;
            link.SecondId = second?.RuntimeId ?? 0;
        }
        if (kind == 1 && count == 3)
        {
            Send(link, link.Wire.Seal(1, words.Slice(0, 2)));
            return;
        }
        if (kind != 2 || count != 10 || words[0] < 4 || words[1] < 0 || words[6] < 0)
        {
            return;
        }
        if (link.Wire.Newest)
        {
            link.ActiveUntil = now + 450;
            link.Through = words[6];
            link.Mask = words[7];
            link.Copies = Math.Clamp(words[8], 2, 6);
        }
        // 不允许数据报指定身份、操作类型或对账结果。复用 Gate 的校验和 Battle 唯一封帧路径。
        var request = new C2G_GoDuelRequest { RoomId = link.Room, Operation = DuelAuthority.Input,
            Fingerprint = DuelAuthority.NetworkFingerprint, MotionStamp = words[0], InputFrame = words[1],
            ButtonsA = (uint)words[2] | ((long)words[3] << 32), ButtonsB = (uint)words[4] | ((long)words[5] << 32),
            AfterFrame = words[6], PushHealthy = true };
        Submit(owner, request).Coroutine();
    }

    // 不创建客户端 RPC 等待项，后续权威结果统一通过帧回执交付。
    private static async FTask Submit(Session owner, C2G_GoDuelRequest request)
    {
        using (request)
        using (var response = new G2C_GoDuelResponse())
        {
            await C2G_GoDuelRequestHandler.Exchange(owner, request, response);
        }
    }

    // 按席选择当前通道，失败后下一批回到 KCP。
    private bool Send(Link link, byte[] data)
    {
        try
        {
            if (link.Second is { IsDisposed: false } channel && channel.RuntimeId == link.SecondId)
            {
                channel.Send(new G2C_DuelStream { Data = data });
                return true;
            }
            if (link.Remote != null)
            {
                _front.Client.SendTo(data, link.Remote);
                return true;
            }
        }
        catch (SocketException) { }
        return false;
    }

    // 仅接受原推送处理器已经核对的本席持久帧。终局仍走可靠链。
    internal bool Push(Session owner, G2C_DuelPush push, long epoch)
    {
        if (!_owners.TryGetValue(owner, out var link) || link.Generation != owner.RuntimeId ||
            link.Epoch != epoch || link.Room != push.State.DuelId || push.State.Result != 0)
        {
            return false;
        }
        var state = push.State;
        int end = state.InputAckFrame;
        for (int i = 0; i < state.Frames.Count; i++)
        {
            int frame = state.AfterFrame + i + 1;
            link.History[frame % 128] = (frame, state.Frames[i]);
        }
        long now = Environment.TickCount64;
        if (link.ActiveUntil <= now)
        {
            return false;
        }
        Span<int> words = stackalloc int[16] { end, state.InputAckSequence, push.Received,
            state.PendingActionSequence, state.PendingActionUntil, push.MotionStamp, push.MotionFrame,
            push.CommitMs, push.SealGapMs, push.DiskLag, 0, 0, 0, 0, 0, 0 };
        int start = end;
        while (start > 1 && end - start + 1 < link.Copies && link.History[(start - 1) % 128].Frame == start - 1)
        {
            start--;
        }
        for (int frame = start; frame <= end; frame++)
        {
            words[10 + frame - start] = link.History[frame % 128].Word;
        }
        if (end <= 0 || !Send(link, link.Wire.Seal(3, words.Slice(0, 11 + end - start))))
        {
            link.ActiveUntil = 0;
            return false;
        }
        // 仅当位图证明后续帧已经到达时补发第一个连续缺段，杜绝把正常在途误判为丢失。
        if (link.Mask != 0 && now >= link.RepairAt && link.Through < start - 1 && end - link.Through <= 128)
        {
            words.Clear();
            int count = 0;
            for (; count < 6 && (link.Mask >> count & 1) == 0; count++)
            {
                int frame = link.Through + count + 1;
                if (frame >= start || link.History[frame % 128].Frame != frame)
                {
                    break;
                }
                words[10 + count] = link.History[frame % 128].Word;
            }
            if (count > 0)
            {
                words[0] = link.Through + count;
                Send(link, link.Wire.Seal(4, words.Slice(0, 10 + count)));
                link.RepairAt = now + 100;
            }
        }
        return true;
    }

    // 退出时关闭套接字和全部授权。
    public void Dispose()
    {
        Dispatch = null;
        _exit.Cancel();
        _front.Dispose();
        foreach (var link in _links.Values)
        {
            link.Wire.Dispose();
        }
        _links.Clear();
        _owners.Clear();
        Live = null;
    }
}

/// <summary>独立 KCP 战斗链的消息入口，不能凭连接本身取得主链权限。</summary>
public sealed class C2G_DuelStreamHandler : Message<C2G_DuelStream>
{
    // 和 UDP 相同的签名检查及序号窗口。
    protected override async FTask Run(Session session, C2G_DuelStream message)
    {
        DuelGateway.Live?.Receive(message.Data, null, session);
        await FTask.CompletedTask;
    }
}
