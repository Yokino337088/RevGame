using System.Net.Sockets;
using UnityEngine;

namespace RevGame.Pvp.Networking
{
    /// <summary>发现会话持有的系统接收能力。启用发生在打开套接字时，停用与会话释放成对。</summary>
    public sealed partial class LanPeerTransport
    {
        /// <summary>公开给联机页面的 Web 能力边界。此页使用的 UDP 协议需要原生套接字。</summary>
        internal const string WebDiscoveryUnavailable = "网页版无法收发同网设备的 UDP 广播。请用 Windows 或安卓客户端进行局域网直连。";

        /// <summary>当前运行环境能否创建原生 UDP 发现会话。Unity 编辑器始终走本机能力。</summary>
        internal static bool SupportsDiscovery
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return false;
#else
                return true;
#endif
            }
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        /// <summary>同一进程内共用的前台切换租约数，最后一个发现会话离开时恢复原设置。</summary>
        private static int _windowsDiscoveryCount;
        /// <summary>首个发现会话打开之前的 Windows 后台运行选项。</summary>
        private static bool _windowsPreviouslyRunsInBackground;
        /// <summary>本发现会话是否已经计入 Windows 后台运行租约。</summary>
        private bool _windowsBackgroundHeld;
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>Android Wi-Fi 接收组播的系统锁，只在本发现会话存续期间使用。</summary>
        private AndroidJavaObject _wifiMulticastLock;
#endif

        /// <summary>玩家明确打开原生发现时提示系统处理范围，操作系统拒绝则按真实套接字错误汇报。</summary>
        internal static string DiscoveryHint
        {
            get
            {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
                return "若 Windows 弹出防火墙提示，请允许专用网络。";
#elif UNITY_ANDROID && !UNITY_EDITOR
                return "请保持 RevGame 在前台，并连接同一 Wi‑Fi。";
#else
                return "请连接同一局域网。";
#endif
            }
        }

        /// <summary>打开系统接收能力。Android 可用组播时返回真，无法取得锁时仍保留 UDP 广播。</summary>
        private bool AcquirePlatformDiscovery()
        {
            if (_options.LoopbackOnly)
            {
                return false;
            }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            // 防火墙授权由 Windows 在应用实际监听/通信时处理。这里保持游戏窗口失去焦点后仍能执行发现轮询。
            if (_windowsDiscoveryCount++ == 0)
            {
                _windowsPreviouslyRunsInBackground = Application.runInBackground;
                Application.runInBackground = true;
            }
            _windowsBackgroundHeld = true;
#elif UNITY_ANDROID && !UNITY_EDITOR
            AndroidJavaObject wifiLock = null;
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var context = activity?.Call<AndroidJavaObject>("getApplicationContext");
                using var wifi = context?.Call<AndroidJavaObject>("getSystemService", "wifi");
                if (wifi == null || !wifi.Call<bool>("isWifiEnabled"))
                {
                    return false;
                }

                // AndroidManifest 声明的是安装时授予的网络与 Wi-Fi 权限，系统锁解除本会话期间的组播帧过滤。
                wifiLock = wifi.Call<AndroidJavaObject>("createMulticastLock", "RevGame.LanDiscovery");
                if (wifiLock == null)
                {
                    return false;
                }
                wifiLock.Call("setReferenceCounted", false);
                wifiLock.Call("acquire");
                _wifiMulticastLock = wifiLock;
                wifiLock = null;
            }
            catch (AndroidJavaException)
            {
                return false;
            }
            finally
            {
                wifiLock?.Dispose();
            }
#endif
            return true;
        }

        /// <summary>套接字关闭或启动失败时归还系统接收能力，重复调用安全。</summary>
        private void ReleasePlatformDiscovery()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (_windowsBackgroundHeld)
            {
                _windowsBackgroundHeld = false;
                if (--_windowsDiscoveryCount == 0)
                {
                    Application.runInBackground = _windowsPreviouslyRunsInBackground;
                }
            }
#elif UNITY_ANDROID && !UNITY_EDITOR
            AndroidJavaObject wifiLock = _wifiMulticastLock;
            _wifiMulticastLock = null;
            if (wifiLock != null)
            {
                try
                {
                    if (wifiLock.Call<bool>("isHeld"))
                    {
                        wifiLock.Call("release");
                    }
                }
                catch (AndroidJavaException)
                {
                    // 系统可能已收回 Wi-Fi 或销毁应用上下文，Unity 侧仍清理这次 JNI 引用。
                }
                finally
                {
                    wifiLock.Dispose();
                }
            }
#endif
        }

        /// <summary>把系统拒绝与普通传输错误分开，让玩家知道实际需要检查的权限。</summary>
        private static string DiscoverySocketError(SocketError error)
        {
            if (error == SocketError.AccessDenied)
            {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
                return "Windows 拒绝局域网通信，请在防火墙中允许 RevGame 通过专用网络。";
#elif UNITY_ANDROID && !UNITY_EDITOR
                return "Android 拒绝局域网通信，请检查 RevGame 的系统网络权限。";
#else
                return "操作系统拒绝局域网通信，请检查网络权限。";
#endif
            }
            return "局域网通信失败：" + error;
        }
    }
}
