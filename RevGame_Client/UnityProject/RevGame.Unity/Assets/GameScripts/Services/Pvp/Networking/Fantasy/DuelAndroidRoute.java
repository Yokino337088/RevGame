package com.revgame.duel;

import android.content.Context;
import android.net.ConnectivityManager;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.NetworkRequest;
import android.os.Build;
import android.os.SystemClock;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.util.concurrent.atomic.AtomicBoolean;

// 每个服务器对局独占一个路由器。只绑定本局 UDP，不改进程默认网络。
public final class DuelAndroidRoute
{
    // Android 系统连接服务，只持有应用上下文。
    private final ConnectivityManager manager;
    // 目标由现有登录入口提供，不允许本地数据包指定任意转发目标。
    private final String host;
    // 与主链相同的网关端口。
    private final int port;
    // 初始主链使用的默认网络，第一次换网前用它识别系统默认路由变化。
    private final Network initial;
    // 已完成身份接管的通道，退出或再次接管后关闭。
    private Path active;
    // 尚在申请网络或验证 KCP 的候选通道。
    private Path pending;
    // 上次失败或切换后的防抖截止时间，单位为单调毫秒。
    private long retryAt;
    // 默认 WiFi 连续可用的起点，避免信号边缘反复切回。
    private long wifiSince;
    // 持续异常才申请另一张网卡，单次乱序仍由原通道修复。
    private long badSince;

    // API 23 起能查询应用当前默认网络。低版本由宿主保留原有双会话。
    public DuelAndroidRoute(Context context, String host, int port)
    {
        manager = (ConnectivityManager) context.getApplicationContext().getSystemService(Context.CONNECTIVITY_SERVICE);
        this.host = host;
        this.port = port;
        initial = manager.getActiveNetwork();
    }

    // 只接受已验证、无 VPN 的网络，蜂窝网还要求非漫游、未启用流量节省限制。
    private int kind(Network network)
    {
        NetworkCapabilities c = network == null ? null : manager.getNetworkCapabilities(network);
        if (c == null || !c.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN) ||
            !c.hasCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED))
        {
            return -1;
        }
        if (c.hasTransport(NetworkCapabilities.TRANSPORT_WIFI))
        {
            return NetworkCapabilities.TRANSPORT_WIFI;
        }
        if (c.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) && Build.VERSION.SDK_INT >= 28 &&
            c.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_ROAMING) &&
            manager.getRestrictBackgroundStatus() != ConnectivityManager.RESTRICT_BACKGROUND_STATUS_ENABLED)
        {
            return NetworkCapabilities.TRANSPORT_CELLULAR;
        }
        return -1;
    }

    // 主线程低频轮询。正数为可连接的环回端口，负数要求宿主撤销旧候选。
    public int poll(boolean trouble)
    {
        long now = SystemClock.elapsedRealtime();
        Network current = active == null ? initial : active.network;
        Network def = manager.getActiveNetwork();
        int primary = kind(current);
        int preferred = kind(def);
        NetworkCapabilities defaults = def == null ? null : manager.getNetworkCapabilities(def);
        // 默认 VPN 不允许另选底层网络。WiFi 仅丢失互联网验证时仍可申请蜂窝候选。
        if (defaults != null && !defaults.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN))
        {
            wifiSince = badSince = 0;
            if (active != null)
            {
                active.close();
                active = null;
            }
            return pending == null ? 0 : -1;
        }
        wifiSince = preferred == 1 ? (wifiSince == 0 ? now : wifiSince) : 0;
        badSince = trouble ? (badSince == 0 ? now : badSince) : 0;
        boolean lost = primary < 0 || (active != null && active.failed.get());
        boolean restore = primary == 0 && wifiSince != 0 && now - wifiSince >= 5000;
        boolean weak = badSince != 0 && now - badSince >= 350;
        int fallback = defaults != null && defaults.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) ? 0 : 1;
        int target = lost ? (preferred < 0 ? fallback : preferred) : 1 - primary;
        if (pending != null)
        {
            // 主链已经自行恢复或目标变化，丢弃旧探测，避免一次短抖动触发迟到换网。
            if ((!lost && !restore && !weak) || target != pending.transport ||
                pending.failed.get() || now - pending.start > 6000)
            {
                return -1;
            }
            return pending.local == null || kind(pending.network) != pending.transport ? 0 : pending.local.getLocalPort();
        }
        if (now >= retryAt && (lost || restore || weak) && (target == 1 || Build.VERSION.SDK_INT >= 28))
        {
            pending = new Path(target);
            try
            {
                manager.requestNetwork(new NetworkRequest.Builder().addTransportType(target)
                    .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
                    .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN).build(), pending);
            }
            catch (RuntimeException denied)
            {
                pending.failed.set(true);
            }
        }
        return 0;
    }

    // 只在主线程确认新 KCP 有效后交接，旧路由不再接收请求。
    public void promote()
    {
        if (active != null)
        {
            active.close();
        }
        active = pending;
        pending = null;
        retryAt = SystemClock.elapsedRealtime() + 2500;
        wifiSince = badSince = 0;
    }

    // 返回实际绑定的传输类型，负数表示默认路径未知或不可用。
    public int primary()
    {
        return kind(active == null ? initial : active.network);
    }

    // 候选失败不动主通道，延后下一次网络申请。
    public void cancel()
    {
        if (pending != null)
        {
            pending.close();
            pending = null;
            retryAt = SystemClock.elapsedRealtime() + 3000;
        }
    }

    // 关闭套接字解除阻塞并归还系统网络请求。
    public void close()
    {
        cancel();
        if (active != null)
        {
            active.close();
            active = null;
        }
    }

    // 每条路径一对 UDP 套接字。环回侧只接本地 KCP，外侧仅连接当前网关。
    private final class Path extends ConnectivityManager.NetworkCallback
    {
        // 申请的传输类型。
        final int transport;
        // 从发起网络请求开始计时，包含域名解析和握手阶段。
        final long start = SystemClock.elapsedRealtime();
        // 任何收发线程或系统回调都可标记失效。
        final AtomicBoolean failed = new AtomicBoolean();
        // 只接纳首次可用的网络实例。
        volatile Network network;
        // 向宿主发布前必须已完成外网绑定。
        volatile DatagramSocket local;
        // 已绑定到指定网络的外侧连接。
        private DatagramSocket remote;
        // 与异步初始化互斥，避免释放后重新发布套接字。
        private boolean closed;

        // 传输类型在请求期间固定。
        Path(int type)
        {
            transport = type;
        }

        // 系统回调线程不做解析与阻塞收发。
        @Override public synchronized void onAvailable(Network value)
        {
            if (!closed && network == null)
            {
                network = value;
                new Thread(this::open, "DuelRouteOut").start();
            }
        }

        // 系统撤销网络时由宿主决定下一次重连。
        @Override public void onLost(Network value)
        {
            if (value.equals(network))
            {
                failed.set(true);
            }
        }

        // 在指定网络解析域名并先绑定再连接。环回只接受第一个 KCP 客户端的来源。
        private void open()
        {
            try
            {
                InetAddress address = network.getByName(host);
                DatagramSocket inside;
                DatagramSocket outside;
                synchronized (this)
                {
                    if (closed)
                    {
                        return;
                    }
                    remote = outside = new DatagramSocket();
                    network.bindSocket(outside);
                    outside.connect(address, port);
                    local = inside = new DatagramSocket(new InetSocketAddress("127.0.0.1", 0));
                }
                DatagramPacket first = new DatagramPacket(new byte[65535], 65535);
                inside.receive(first);
                inside.connect(first.getSocketAddress());
                first.setSocketAddress(outside.getRemoteSocketAddress());
                outside.send(first);
                new Thread(() -> pump(outside, inside), "DuelRouteIn").start();
                pump(inside, outside);
            }
            catch (Exception error)
            {
                failed.set(true);
            }
        }

        // 每个方向复用一个包。每次恢复容量，短 ACK 不能截断后续整帧。
        private void pump(DatagramSocket from, DatagramSocket to)
        {
            DatagramPacket packet = new DatagramPacket(new byte[65535], 65535);
            try
            {
                while (!failed.get())
                {
                    packet.setLength(65535);
                    from.receive(packet);
                    packet.setSocketAddress(to.getRemoteSocketAddress());
                    to.send(packet);
                }
            }
            catch (Exception error)
            {
                failed.set(true);
            }
        }

        // 先标记关闭再撤销回调。未成功登记的请求允许直接收尾。
        synchronized void close()
        {
            closed = true;
            failed.set(true);
            if (local != null)
            {
                local.close();
            }
            if (remote != null)
            {
                remote.close();
            }
            try
            {
                manager.unregisterNetworkCallback(this);
            }
            catch (IllegalArgumentException | SecurityException ignored)
            {
                // 申请尚未被系统接纳，无需再释放。
            }
        }
    }
}
