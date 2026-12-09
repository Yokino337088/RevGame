using System;
using RevGame.Core;
using RevGame.Services;
using Revolution;
using UnityEngine;

namespace RevGame.Bootstrap
{
    /// <summary>在整个玩家会话持有显示请求。切场和战斗档位不改帧率，退出归还本会话占用的设置。</summary>
    internal sealed class GameFramePacing : IDisposable
    {
        /// <summary>移动显示器的低频复查间隔，单位不受暂停影响的秒。</summary>
        private const float DisplayPollSeconds = 4f;
        /// <summary>此会话的帧调度宿主，桌面、手机和浏览器使用各自的 Unity 语义。</summary>
        private readonly GameBattlePlatform _platform;
        /// <summary>显示服务持有玩家偏好，帧调度只负责把它交给 Unity。</summary>
        private readonly GameDisplaySettings _display;
        /// <summary>进入会话前 Unity 的目标，供关闭游戏场景或退出编辑器 Play 时归还。</summary>
        private readonly int _originalTarget;
        /// <summary>进入会话前的垂直同步间隔。仅桌面会话占用它。</summary>
        private readonly int _originalSync;
        /// <summary>显式测量和无图形宿主由自己的入口管理，本服务只读取实际值。</summary>
        private readonly bool _ownsRequest;
        /// <summary>桌面和编辑器 Play 的引擎垂直同步由本服务持有。</summary>
        private readonly bool _ownsSync;
        /// <summary>本服务最后一次写入的同步间隔。用于退出时判断是否仍是本服务的设置。</summary>
        private int _appliedSync;
        /// <summary>是否需要在运行期间读取原生移动显示模式。</summary>
        private readonly bool _mobile;
#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>Android API 23 起能枚举同一物理尺寸的显示模式。更早的系统使用 Unity 的读数。</summary>
        private readonly int _androidApi;
#endif

        /// <summary>移动端当前可见的刷新周期，用于战斗采样归因，单位 Hz。</summary>
        public double ActiveRefresh { get; private set; }
        /// <summary>同物理尺寸找到的最大刷新率，单位 Hz。桌面和网页没有独立系统请求。</summary>
        public double PeakRefresh { get; private set; }
        /// <summary>交给 Unity 的实际目标。负一是桌面不限帧或浏览器按原生节奏。</summary>
        public int RequestedFrameRate { get; private set; }

        /// <summary>启动时立即执行宿主规则。移动显示状态变化在恢复和定时检查时重新确认。</summary>
        public GameFramePacing(GameBattlePlatform platform, bool benchmark, GameDisplaySettings display)
        {
            _platform = platform;
            _display = display;
            _originalTarget = Application.targetFrameRate;
            _originalSync = QualitySettings.vSyncCount;
            RequestedFrameRate = _originalTarget;
            _ownsRequest = !benchmark && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            _ownsSync = _ownsRequest && (Application.isEditor || Application.platform == RuntimePlatform.WindowsPlayer ||
                Application.platform == RuntimePlatform.OSXPlayer || Application.platform == RuntimePlatform.LinuxPlayer);
            _mobile = platform == GameBattlePlatform.Android || platform == GameBattlePlatform.Mobile;
#if UNITY_ANDROID && !UNITY_EDITOR
            _androidApi = _ownsRequest ? ReadAndroidApi() : 0;
#endif
            if (_ownsSync)
            {
                ApplyVerticalSync();
                if (_display.VerticalSyncAvailable)
                {
                    RevEvent.AddEventListener(GameDisplaySettings.ChangedEvent, ApplyVerticalSync, owner: this);
                }
            }

            Refresh();
            if (_ownsRequest && _mobile)
            {
                RevTimer.Every(DisplayPollSeconds, PollDisplay, domain: RevTimeDomain.Unscaled, owner: this);
                RevEvent.AddEventListener(RevAppLifecycle.Resumed, Refresh, owner: this);
            }
        }

        /// <summary>开启时每次显示刷新交帧，关闭时继续使用桌面的不限帧请求。</summary>
        private void ApplyVerticalSync()
        {
            _appliedSync = _display.VerticalSyncEnabled ? 1 : 0;
            if (QualitySettings.vSyncCount != _appliedSync)
            {
                QualitySettings.vSyncCount = _appliedSync;
            }
        }

        /// <summary>后台期间跳过 JNI 和设置写入；恢复时由生命周期事件主动读一次。</summary>
        private void PollDisplay()
        {
            if (Application.isFocused)
            {
                Refresh();
            }
        }

        /// <summary>先读当前显示尺寸与节律，再把最高可用刷新率发给移动引擎。相同请求无需重复写入。</summary>
        private void Refresh()
        {
            double current = Screen.currentResolution.refreshRateRatio.value;
            ActiveRefresh = current >= 1d && current <= int.MaxValue ? current : 0d;
            PeakRefresh = ActiveRefresh;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (_androidApi >= 23)
            {
                ReadAndroidDisplay();
            }
#endif
            if (!_ownsRequest)
            {
                return;
            }

            RequestedFrameRate = GameBattleDevicePolicy.FrameRateRequest(_platform, PeakRefresh);
            if (Application.targetFrameRate != RequestedFrameRate)
            {
                Application.targetFrameRate = RequestedFrameRate;
            }
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>读取系统接口级别。旧系统或暂未装配的 Bridge 使用 Unity 当前显示读数。</summary>
        private static int ReadAndroidApi()
        {
            try
            {
                using var version = new AndroidJavaClass("android.os.Build$VERSION");
                return version.GetStatic<int>("SDK_INT");
            }
            catch (AndroidJavaException)
            {
                return 0;
            }
        }

        /// <summary>只读当前 Activity 的显示模式。保留物理像素尺寸，最高请求仍由系统决定是否接纳。</summary>
        private void ReadAndroidDisplay()
        {
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var manager = activity?.Call<AndroidJavaObject>("getWindowManager");
                using var display = manager?.Call<AndroidJavaObject>("getDefaultDisplay");
                using var current = display?.Call<AndroidJavaObject>("getMode");
                if (current == null)
                {
                    return;
                }

                int width = current.Call<int>("getPhysicalWidth");
                int height = current.Call<int>("getPhysicalHeight");
                float actual = display.Call<float>("getRefreshRate");
                if (actual >= 1f && !float.IsInfinity(actual))
                {
                    ActiveRefresh = actual;
                }

                double peak = GameBattleDevicePolicy.PeakCompatibleRefresh(ActiveRefresh, width, height,
                    width, height, current.Call<float>("getRefreshRate"));
                var modes = display.Call<AndroidJavaObject[]>("getSupportedModes");
                if (modes != null)
                {
                    try
                    {
                        foreach (var mode in modes)
                        {
                            if (mode != null)
                            {
                                peak = GameBattleDevicePolicy.PeakCompatibleRefresh(peak, width, height,
                                    mode.Call<int>("getPhysicalWidth"), mode.Call<int>("getPhysicalHeight"),
                                    mode.Call<float>("getRefreshRate"));
                            }
                        }
                    }
                    finally
                    {
                        foreach (var mode in modes)
                        {
                            mode?.Dispose();
                        }
                    }
                }
                PeakRefresh = peak;
            }
            catch (AndroidJavaException)
            {
                // Activity 更换或厂商接口异常时继续用能读取的当前显示节律，下次恢复再确认。
                PeakRefresh = ActiveRefresh;
            }
        }
#endif

        /// <summary>先停止复查，再只归还仍由本服务持有的 Unity 设置，避免覆盖测量工具后来占用的设置。</summary>
        public void Dispose()
        {
            if (_ownsRequest && _mobile)
            {
                RevTimer.CancelAllOf(this);
            }
            RevEvent.RemoveAllByOwner(this);
            if (_ownsRequest && Application.targetFrameRate == RequestedFrameRate)
            {
                Application.targetFrameRate = _originalTarget;
            }
            if (_ownsSync && QualitySettings.vSyncCount == _appliedSync)
            {
                QualitySettings.vSyncCount = _originalSync;
            }
        }
    }
}
