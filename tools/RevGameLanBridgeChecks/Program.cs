using System.Net.WebSockets;
using System.Text.Json;

// CI 中桥只监听环回。用真实 WebSocket 分别作网页端与原生端，让双方轮流单独发起搜索。
using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
foreach (bool webSearches in new[] { true, false })
{
    using var waiting = await Endpoint.ConnectAsync(!webSearches, limit.Token);
    using var searching = await Endpoint.ConnectAsync(webSearches, limit.Token);
    await waiting.AnnounceAsync(false);
    await searching.AnnounceAsync(true, duel: true);
    await searching.ExpectAsync("peer", waiting.Id);
    await waiting.ExpectAsync("peer", searching.Id);

    // 旧端没有声明决斗能力。桥必须拒绝，受邀方收到的第一张票据仍应是普通围棋。
    string unsupported = Guid.NewGuid().ToString("N");
    await searching.SendAsync("duel-invite", waiting, unsupported);
    await searching.ExpectAsync("decline", waiting.Id, unsupported);
    string ticket = Guid.NewGuid().ToString("N");
    await searching.SendAsync("invite", waiting, ticket);
    await waiting.ExpectAsync("invite", searching.Id, ticket);
    await waiting.SendAsync("decline", searching, ticket);
    await searching.ExpectAsync("decline", waiting.Id, ticket);

    // 新版主动端和被动端均支持决斗。用同一票据换成围棋必须被忽略，重新搜索才能换一张票。
    await waiting.AnnounceAsync(false, duel: true);
    await searching.ExpectAsync("peer", waiting.Id, duel: true);
    string cancelled = Guid.NewGuid().ToString("N");
    await searching.SendAsync("duel-invite", waiting, cancelled);
    await waiting.ExpectAsync("duel-invite", searching.Id, cancelled);
    await searching.SendAsync("invite", waiting, cancelled);
    await searching.SendAsync("cancel", waiting, cancelled);
    await waiting.ExpectAsync("cancel", searching.Id, cancelled);

    // 两轮分别验证决斗与普通围棋都能在撤回后接通，并沿用可靠传输。
    string second = Guid.NewGuid().ToString("N");
    string invitation = webSearches ? "duel-invite" : "invite";
    await searching.SendAsync(invitation, waiting, second);
    await waiting.ExpectAsync(invitation, searching.Id, second);
    // 过期票据和未接受前的业务消息都不能进入下一条真实握手。
    await waiting.SendAsync("accept", searching, ticket);
    await searching.SendAsync("data", waiting, second, "提前发送");
    await waiting.SendAsync("accept", searching, second);
    await searching.ExpectAsync("accept", waiting.Id, second);
    await waiting.SendAsync("auth", searching, second);
    await searching.ExpectAsync("auth", waiting.Id, second);
    await searching.SendAsync("welcome", waiting, second);
    await waiting.ExpectAsync("welcome", searching.Id, second);

    await searching.SendAsync("data", waiting, second, "黑棋落子");
    await searching.SendAsync("data", waiting, second, "同步棋谱");
    await waiting.ExpectAsync("data", searching.Id, second, "黑棋落子");
    await waiting.ExpectAsync("data", searching.Id, second, "同步棋谱");
    await waiting.SendAsync("data", searching, second, "白棋回执");
    await searching.ExpectAsync("data", waiting.Id, second, "白棋回执");
    waiting.Dispose();
    await searching.ExpectAsync("cancel", waiting.Id, second);
    await searching.ExpectAsync("gone", waiting.Id);
    // 下一轮会交换终端类型，必须等旧搜索端注销，避免它的离线广播进入下一轮。
    await searching.CloseAsync();
    Console.WriteLine(webSearches ? "网页单端搜索和邀请通过" : "原生单端搜索和邀请通过");
}

/// <summary>按正式协议接入的测试端点，Origin 决定模拟浏览器还是原生来源。</summary>
internal sealed class Endpoint(ClientWebSocket socket, CancellationToken token) : IDisposable
{
    /// <summary>每次接入都使用新的会话身份。</summary>
    internal string Id { get; } = Guid.NewGuid().ToString("N");

    /// <summary>等待 CI 中启动的桥就绪，每次失败都释放旧套接字。</summary>
    internal static async Task<Endpoint> ConnectAsync(bool browser, CancellationToken token)
    {
        while (true)
        {
            var connection = new ClientWebSocket();
            connection.Options.AddSubProtocol("revgame-lan-v1");
            if (browser)
            {
                connection.Options.SetRequestHeader("Origin", "https://yokino337088.github.io");
            }
            try
            {
                await connection.ConnectAsync(new Uri("ws://127.0.0.1:47780/revgame/lan/v1"), token);
                return new Endpoint(connection, token);
            }
            catch (WebSocketException)
            {
                connection.Dispose();
                await Task.Delay(200, token);
            }
        }
    }

    /// <summary>显式启用新版能力时才发送字段，缺省仍使用旧版发现包。</summary>
    internal async Task AnnounceAsync(bool searching, bool duel = false)
    {
        if (duel)
        {
            await SendPacketAsync(new { version = 1, kind = "hello", id = Id, name = "棋友", announceOnly = !searching, busy = false, supportsDuelInvitation = true });
        }
        else
        {
            await SendPacketAsync(new { version = 1, kind = "hello", id = Id, name = "棋友", announceOnly = !searching, busy = false });
        }
        await ExpectAsync("ready", Id);
    }

    /// <summary>向测试对端发出有指定票据的控制或业务消息。</summary>
    internal Task SendAsync(string kind, Endpoint other, string ticket, string body = "")
    {
        return SendPacketAsync(new { version = 1, kind, id = Id, target = other.Id, ticket, body });
    }

    /// <summary>按游戏真实二进制帧编码，保留中文负载。</summary>
    private Task SendPacketAsync(object packet)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(packet);
        return socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Binary, true, token);
    }

    /// <summary>按顺序读取一个完整信封，忽略重复名片，逐项核对发送者、票据、业务正文和指定的决斗能力。</summary>
    internal async Task ExpectAsync(string kind, string id, string? ticket = null, string? body = null, bool? duel = null)
    {
        var buffer = new byte[16384];
        while (true)
        {
            int length = 0;
            ValueWebSocketReceiveResult frame;
            do
            {
                frame = await socket.ReceiveAsync(buffer.AsMemory(length), token);
                if (frame.MessageType != WebSocketMessageType.Binary || frame.Count == 0)
                {
                    throw new InvalidDataException("桥接连接提前关闭或返回空帧");
                }
                length += frame.Count;
            } while (!frame.EndOfMessage);

            using var json = JsonDocument.Parse(buffer.AsMemory(0, length));
            var packet = json.RootElement;
            string? received = packet.GetProperty("kind").GetString();
            if (received == "peer" && kind != "peer")
            {
                continue;
            }
            if (received != kind || packet.GetProperty("id").GetString() != id ||
                (duel.HasValue && packet.GetProperty("supportsDuelInvitation").GetBoolean() != duel.Value) ||
                (ticket != null && (packet.GetProperty("ticket").GetString() != ticket || packet.GetProperty("target").GetString() != Id)) ||
                (body != null && packet.GetProperty("body").GetString() != body))
            {
                bool samePeer = packet.GetProperty("id").GetString() == id;
                throw new InvalidDataException($"预期 {kind}，收到 {received}，来源一致={samePeer}，请核对消息顺序、票据、目标和正文");
            }
            return;
        }
    }

    /// <summary>等待桥在注销后回送关闭帧，沿用整组检查的超时限制。</summary>
    internal Task CloseAsync()
    {
        return socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "", token);
    }

    /// <summary>关闭连接触发桥上的会话回收。</summary>
    public void Dispose()
    {
        socket.Dispose();
    }
}
