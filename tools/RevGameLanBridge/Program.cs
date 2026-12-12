using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using RevGame.LanBridge;

// 桥接只服务本机和选中的直连私网。多网卡机器可用 --lan-ip 选定实际 Wi-Fi 地址。
const int bridgePort = 47780;
const string gameOrigin = "https://yokino337088.github.io";
var network = LanNetwork.Select(args);
var builder = WebApplication.CreateSlimBuilder(Array.Empty<string>());
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxConcurrentConnections = 64;
    options.Limits.MaxConcurrentUpgradedConnections = 64;
    options.Listen(IPAddress.Loopback, bridgePort);
    if (!IPAddress.IsLoopback(network.Address))
    {
        options.Listen(network.Address, bridgePort);
    }
});
var app = builder.Build();
var room = new BridgeRoom();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(10) });

// 浏览器受 Origin 约束。原生连接没有 Origin，只能从绑定网段或本机进入。
app.MapGet("/revgame/lan/v1", async (HttpContext context) =>
{
    string origin = context.Request.Headers.Origin.ToString();
    bool browser = origin.Length != 0;
    bool trustedOrigin = origin == gameOrigin || origin == $"http://{network.Address}:{bridgePort}" ||
        origin == $"http://127.0.0.1:{bridgePort}" ||
        (Uri.TryCreate(origin, UriKind.Absolute, out Uri? local) && local.IsLoopback &&
         (local.Scheme == "http" || local.Scheme == "https"));
    if (!network.Contains(context.Connection.RemoteIpAddress) || (browser && !trustedOrigin) ||
        !context.WebSockets.IsWebSocketRequest || !context.WebSockets.WebSocketRequestedProtocols.Contains("revgame-lan-v1"))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    using var socket = await context.WebSockets.AcceptWebSocketAsync("revgame-lan-v1");
    await room.RunAsync(socket, browser, context.RequestAborted);
});

// 网页玩家有连接后才宣告本地桥。固定端口的信标只含协议和随机实例标识，不公开玩家名单。
await app.StartAsync();
Console.WriteLine($"同机网页入口  {gameOrigin}/RevGame/");
Console.WriteLine($"同网网页入口  {gameOrigin}/RevGame/?lanBridge={network.Address}");
using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(app.Lifetime.ApplicationStopping);
var announcements = network.AnnounceAsync(room, bridgePort, lifetime.Token);
await app.WaitForShutdownAsync();
await lifetime.CancelAsync();
await announcements;

/// <summary>一个桥进程只绑定一张网卡和本机环回，避免把两个网络的玩家放进同一局。</summary>
internal sealed record LanNetwork(IPAddress Address, IPAddress Mask)
{
    /// <summary>优先选带默认网关的私网 IPv4；显式指定时必须是本机可用的直连地址。</summary>
    internal static LanNetwork Select(string[] args)
    {
        if (args.Length != 0 && (args.Length != 2 || args[0] != "--lan-ip"))
        {
            throw new ArgumentException("用法：RevGameLanBridge [--lan-ip 本机私网IPv4]");
        }

        string? selected = args.Length == 2 ? args[1] : null;
        if (selected == "127.0.0.1")
        {
            return new LanNetwork(IPAddress.Loopback, IPAddress.Parse("255.0.0.0"));
        }
        var candidates = NetworkInterface.GetAllNetworkInterfaces()
            .Where(item => item.OperationalStatus == OperationalStatus.Up)
            .Select(item => item.GetIPProperties())
            .OrderByDescending(item => item.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            .SelectMany(item => item.UnicastAddresses);
        foreach (var item in candidates)
        {
            if (item.Address.AddressFamily != AddressFamily.InterNetwork || item.IPv4Mask == null ||
                (selected != null && item.Address.ToString() != selected))
            {
                continue;
            }
            byte[] ip = item.Address.GetAddressBytes();
            if (ip[0] == 10 || (ip[0] == 172 && ip[1] >= 16 && ip[1] <= 31) || (ip[0] == 192 && ip[1] == 168))
            {
                return new LanNetwork(item.Address, item.IPv4Mask);
            }
        }
        throw new InvalidOperationException("未找到可用的私网 IPv4，请连接局域网或用 --lan-ip 选择网卡。");
    }

    /// <summary>核对实际 TCP 来源与绑定网段，只接受直接连接的客户端。</summary>
    internal bool Contains(IPAddress? remote)
    {
        if (remote == null || remote.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }
        if (IPAddress.IsLoopback(remote))
        {
            return true;
        }
        var mask = Mask.GetAddressBytes();
        var ip = Address.GetAddressBytes();
        var other = remote.GetAddressBytes();
        for (int i = 0; i < 4; ++i)
        {
            if ((ip[i] & mask[i]) != (other[i] & mask[i]))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>使用原发现端口发送一跳组播及网卡定向广播，掉线时下一轮重试。</summary>
    internal async Task AnnounceAsync(BridgeRoom room, int port, CancellationToken token)
    {
        const int discoveryPort = 47779;
        byte[] ip = Address.GetAddressBytes();
        byte[] mask = Mask.GetAddressBytes();
        for (int i = 0; i < 4; ++i)
        {
            ip[i] = (byte)(ip[i] | ~mask[i]);
        }

        var targets = new List<IPEndPoint> { new(new IPAddress(ip), discoveryPort) };
        if (!IPAddress.IsLoopback(Address))
        {
            targets.Add(new IPEndPoint(IPAddress.Parse("239.255.77.77"), discoveryPort));
        }
        byte[] notice = JsonSerializer.SerializeToUtf8Bytes(new
        {
            magic = "RevGame.Go9.LAN", version = 1, kind = "web-bridge",
            id = Guid.NewGuid().ToString("N"), controlPort = port
        });
        using var sender = new UdpClient(new IPEndPoint(Address, port));
        sender.EnableBroadcast = true;
        sender.MulticastLoopback = true;
        sender.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                if (!room.HasBrowser)
                {
                    continue;
                }
                foreach (var target in targets)
                {
                    try
                    {
                        await sender.SendAsync(notice, target, token);
                    }
                    catch (SocketException error)
                    {
                        Console.Error.WriteLine($"无法发送同网宣告 {error.SocketErrorCode}");
                    }
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // 退出时按作用域释放端口和定时器。
        }
    }
}
