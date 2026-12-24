using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Fantasy.Platform.Net;

namespace Fantasy;

/// <summary>在 Fantasy 加载机器配置后、开启监听前，为默认单机部署补齐对外公布的地址。</summary>
public sealed class CloudNetworkStartup : IEntryInitializeHook
{
    /// <summary>部署时可设置此环境变量，值为客户端可访问的 IPv4 或域名。</summary>
    private const string PublicHostVariable = "REVGAME_PUBLIC_HOST";

    /// <summary>解析使用 auto 的机器地址，保留显式配置的地址与监听端口。无效的公布地址会使启动失败。</summary>
    public Task OnInitialize()
    {
        foreach (var machine in MachineConfigData.Instance.List)
        {
            if (machine.OuterIP != "auto")
            {
                continue;
            }

            // 云上 NAT 映射的公网地址可由部署环境提供，默认只从本机网卡取值。
            var publicHost = Environment.GetEnvironmentVariable(PublicHostVariable)?.Trim();
            if (string.IsNullOrEmpty(publicHost))
            {
                publicHost = FindLocalIPv4().ToString();
            }

            if (Uri.CheckHostName(publicHost) is not (UriHostNameType.Dns or UriHostNameType.IPv4) ||
                IPAddress.TryParse(publicHost, out var ip) && ip.Equals(IPAddress.Any))
            {
                throw new InvalidOperationException($"{PublicHostVariable} 需要填写可访问的 IPv4 或域名，不能附带端口。");
            }

            machine.OuterIP = publicHost;
            Log.Info($"[RevGame] Machine {machine.Id} advertised host: {machine.OuterIP}");
        }

        DuelGateway.Install();
        return Task.CompletedTask;
    }

    /// <summary>返回启用网卡的 IPv4，优先使用有 IPv4 网关的网卡。离线开发环境使用回环地址。</summary>
    private static IPAddress FindLocalIPv4()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up && adapter.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(adapter => adapter.GetIPProperties())
            .OrderByDescending(properties => properties.GatewayAddresses.Any(gateway =>
                gateway.Address.AddressFamily == AddressFamily.InterNetwork && !gateway.Address.Equals(IPAddress.Any)))
            .SelectMany(properties => properties.UnicastAddresses)
            .Select(address => address.Address)
            .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
            ?? IPAddress.Loopback;
    }
}
