using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

namespace RevGame.LanBridge;

/// <summary>单一局域网的在线表。只中转网页与原生端之间已登记的游戏消息，原生之间仍走 UDP。</summary>
internal sealed class BridgeRoom
{
    /// <summary>沿用游戏线协议的总字节上限。</summary>
    private const int MaxWireBytes = 16384;
    /// <summary>一次串行提交在线表与邀请变化。实际网络读写在锁外进行。</summary>
    private readonly object _gate = new();
    /// <summary>仅用当前 WebSocket 会话的随机标识寻址，关闭时立即注销。</summary>
    private readonly Dictionary<string, Member> _members = new(StringComparer.Ordinal);

    /// <summary>有网页玩家时才需要唤起同网原生端的桥接通道。</summary>
    internal bool HasBrowser
    {
        get
        {
            lock (_gate)
            {
                return _members.Values.Any(item => item.Browser);
            }
        }
    }

    /// <summary>连接拥有自己的有界写队列，一个写者保持邀请、握手和对局消息的顺序。</summary>
    private sealed class Member(bool browser, CancellationTokenSource lifetime)
    {
        /// <summary>由 HTTP 握手来源决定，客户端不能在游戏信封里改写。</summary>
        internal readonly bool Browser = browser;
        /// <summary>登记时绑定的随机会话 ID。</summary>
        internal string Id = "";
        /// <summary>最近的公开名片，不含对局消息、网络地址或设备硬件标识。</summary>
        internal byte[] Card = [];
        /// <summary>主动搜索才可以邀请，空闲接收只展示给正在搜索的棋友。</summary>
        internal bool Searching;
        /// <summary>当前是否在处理另一场直连或邀请。</summary>
        internal bool Busy;
        /// <summary>只有明确声明支持决斗的双方可以使用独立决斗邀请，旧版默认只能约棋。</summary>
        internal bool SupportsDuelInvitation;
        /// <summary>同一份配对记录由双方共享，接受后允许发送握手与对局数据。</summary>
        internal Pair? Match;
        /// <summary>每条连接最多积压 64 条消息，超出时关闭慢连接以免丢失顺序。</summary>
        internal readonly Channel<byte[]> Output = Channel.CreateBounded<byte[]>(64);

        /// <summary>无阻塞地提交一条已校验的消息；队列饱和会取消本连接。</summary>
        internal void Post(byte[] payload)
        {
            if (!Output.Writer.TryWrite(payload))
            {
                lifetime.Cancel();
            }
        }
    }

    /// <summary>一条有效邀请将双方、票据、玩法绑定在一起，重发不得更换玩法，只有受邀方能接受。</summary>
    private sealed record Pair(Member Host, Member Guest, string Ticket, string InvitationKind)
    {
        /// <summary>从等待玩家确认到两端完成原有票据握手，状态只能按顺序前进。</summary>
        internal PairStage Stage;
    }

    /// <summary>桥只转发本阶段允许的消息。两端的游戏规则版本仍由 PvpService 校验。</summary>
    private enum PairStage
    {
        /// <summary>等待被邀请的玩家作出决定。</summary>
        Invited,
        /// <summary>受邀方已经接受，等待它出示票据。</summary>
        Accepted,
        /// <summary>等待发起方核对票据并返回欢迎消息。</summary>
        Authenticated,
        /// <summary>双方都完成握手，可以传递规则和棋步。</summary>
        Connected
    }

    /// <summary>每条连接独立读写，所有掉线、超时和取消都沿一个出口回收。</summary>
    internal async Task RunAsync(WebSocket socket, bool browser, CancellationToken stopped)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stopped);
        var member = new Member(browser, lifetime);
        Task sender = SendLoopAsync(socket, member, lifetime);
        try
        {
            var buffer = new byte[MaxWireBytes];
            while (!lifetime.IsCancellationRequested)
            {
                // 要求持续的会话心跳，禁止半包一直占住连接。
                lifetime.CancelAfter(TimeSpan.FromSeconds(15));
                int count = 0;
                ValueWebSocketReceiveResult frame;
                do
                {
                    if (count >= buffer.Length)
                    {
                        return;
                    }
                    frame = await socket.ReceiveAsync(buffer.AsMemory(count), lifetime.Token);
                    if (frame.MessageType != WebSocketMessageType.Binary)
                    {
                        return;
                    }
                    count += frame.Count;
                } while (!frame.EndOfMessage);

                using var json = JsonDocument.Parse(buffer.AsMemory(0, count), new JsonDocumentOptions { MaxDepth = 4 });
                lock (_gate)
                {
                    if (!Route(member, json.RootElement, buffer.AsSpan(0, count)))
                    {
                        return;
                    }
                }
            }
        }
        catch (Exception error) when (error is JsonException or WebSocketException or OperationCanceledException or IOException)
        {
            // 拒绝损坏报文，或释放已断开的连接。日志不记录玩家输入和邀请票据。
        }
        finally
        {
            lock (_gate)
            {
                Remove(member);
            }
            lifetime.Cancel();
            member.Output.Writer.TryComplete();
            await sender;
            // 注销并等唯一写者退出后再应答正常关闭，让对端能确认旧会话已经移出在线表。
            if (socket.State == WebSocketState.CloseReceived)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopped);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
                }
                catch (Exception error) when (error is WebSocketException or IOException or OperationCanceledException)
                {
                    // 对端中途离开或服务停止时，仍按异常断线释放连接。
                }
            }
            if (socket.State != WebSocketState.Closed)
            {
                socket.Abort();
            }
        }
    }

    /// <summary>顺序写出，网络故障同步取消读循环。</summary>
    private static async Task SendLoopAsync(WebSocket socket, Member member, CancellationTokenSource lifetime)
    {
        try
        {
            await foreach (byte[] item in member.Output.Reader.ReadAllAsync(lifetime.Token))
            {
                await socket.SendAsync(item.AsMemory(), WebSocketMessageType.Binary, true, lifetime.Token);
            }
        }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException or IOException)
        {
            lifetime.Cancel();
        }
    }

    /// <summary>只读现有协议的字符串字段，非法类型以空值进入拒绝分支。</summary>
    private static string Text(JsonElement packet, string key)
    {
        return packet.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
    }

    /// <summary>首包登记身份，后续每包校验实际来源、目标及配对。只允许转发明确支持的消息种类。</summary>
    private bool Route(Member source, JsonElement packet, ReadOnlySpan<byte> bytes)
    {
        if (packet.ValueKind != JsonValueKind.Object || !packet.TryGetProperty("version", out var version) ||
            version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number) || number != 1)
        {
            return false;
        }
        string id = Text(packet, "id");
        string kind = Text(packet, "kind");
        if (!Guid.TryParseExact(id, "N", out _) || (source.Id != "" && source.Id != id))
        {
            return false;
        }
        if (kind == "hello")
        {
            return Register(source, id, packet);
        }
        string ticket = Text(packet, "ticket");
        if (source.Id == "" || !Guid.TryParseExact(ticket, "N", out _))
        {
            return false;
        }
        if (!_members.TryGetValue(Text(packet, "target"), out var peer) || peer.Browser == source.Browser)
        {
            return true;
        }
        Pair? pair = source.Match;
        if ((kind == "invite" || kind == "duel-invite") && pair == null)
        {
            if (kind == "duel-invite" && (!source.SupportsDuelInvitation || !peer.SupportsDuelInvitation))
            {
                source.Post(Control("decline", peer, source, ticket));
                return true;
            }
            if (!source.Searching || peer.Busy || peer.Match != null)
            {
                source.Post(Control("busy", peer, source, ticket));
                return true;
            }
            peer.Post(source.Card);
            pair = new Pair(source, peer, ticket, kind);
            source.Match = peer.Match = pair;
        }
        if (pair == null || peer.Match != pair || pair.Ticket != ticket)
        {
            return true;
        }

        switch (kind)
        {
            case "invite" or "duel-invite" when source == pair.Host && pair.Stage == PairStage.Invited && pair.InvitationKind == kind:
                break;
            case "accept" when source == pair.Guest && pair.Stage == PairStage.Invited:
                pair.Stage = PairStage.Accepted;
                break;
            case "cancel":
            case "decline" when source == pair.Guest && pair.Stage == PairStage.Invited:
            case "busy" when pair.Stage == PairStage.Invited:
                source.Match = peer.Match = null;
                break;
            case "auth" when source == pair.Guest && pair.Stage == PairStage.Accepted:
                pair.Stage = PairStage.Authenticated;
                break;
            case "welcome" when source == pair.Host && pair.Stage == PairStage.Authenticated:
                pair.Stage = PairStage.Connected;
                break;
            case "data" when pair.Stage == PairStage.Connected:
                // 只转发游戏的原始二进制信封，保留中文、分片长度和顺序。
                peer.Post(bytes.ToArray());
                return true;
            default:
                return true;
        }
        peer.Post(Control(kind, source, peer, ticket));
        return true;
    }

    /// <summary>把昵称、搜索状态及决斗能力登记为名片。刷新只发送给异类终端，双空闲时不互相推送。</summary>
    private bool Register(Member source, string id, JsonElement packet)
    {
        string nickname = Text(packet, "name");
        if (nickname.Length is < 1 or > 24)
        {
            return false;
        }
        if (source.Id.Length == 0)
        {
            if (_members.Count >= 64 || !_members.TryAdd(id, source))
            {
                return false;
            }
            source.Id = id;
        }
        source.Searching = packet.TryGetProperty("announceOnly", out var passive) && passive.ValueKind == JsonValueKind.False;
        source.Busy = packet.TryGetProperty("busy", out var busy) && busy.ValueKind == JsonValueKind.True;
        source.SupportsDuelInvitation = packet.TryGetProperty("supportsDuelInvitation", out var duel) && duel.ValueKind == JsonValueKind.True;
        source.Card = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1, kind = "peer", id, name = nickname, busy = source.Busy || source.Match != null,
            supportsDuelInvitation = source.SupportsDuelInvitation,
            deviceName = source.Browser ? "网页版" : "客户端",
            deviceModel = source.Browser ? "WebGL" : Text(packet, "deviceModel") == "Android" ? "Android" : "Windows"
        });
        source.Post(JsonSerializer.SerializeToUtf8Bytes(new { version = 1, kind = "ready", id }));
        foreach (Member other in _members.Values)
        {
            if (other.Browser != source.Browser && (source.Searching || other.Searching))
            {
                other.Post(source.Card);
                source.Post(other.Card);
            }
        }
        return true;
    }

    /// <summary>控制包只使用桥已核对的两端身份和票据。</summary>
    private static byte[] Control(string kind, Member source, Member target, string ticket)
    {
        return JsonSerializer.SerializeToUtf8Bytes(new { version = 1, kind, id = source.Id, target = target.Id, ticket });
    }

    /// <summary>注销时主动通知对手和仍在搜索的设备。最后一个网页离开后原生端可退回纯 UDP。</summary>
    private void Remove(Member source)
    {
        if (source.Id == "" || !_members.Remove(source.Id))
        {
            return;
        }
        if (source.Match is { } pair)
        {
            Member other = source == pair.Host ? pair.Guest : pair.Host;
            other.Match = null;
            other.Post(Control("cancel", source, other, pair.Ticket));
        }

        byte[] gone = JsonSerializer.SerializeToUtf8Bytes(new { version = 1, kind = "gone", id = source.Id });
        foreach (Member other in _members.Values)
        {
            if (other.Browser != source.Browser)
            {
                other.Post(gone);
            }
        }
    }
}
