using System;
using Revolution;
using UnityEngine;

namespace RevGame.Services
{
    /// <summary>桌面显示服务负责窗口切换及 Windows 垂直同步偏好，生效的同步由帧调度宿主写入。</summary>
    public sealed class GameDisplaySettings : IDisposable
    {
        /// <summary>窗口状态或同步偏好变化时刷新设置页与帧调度。</summary>
        public const string ChangedEvent = "RevGame.Settings.DisplayChanged";

        /// <summary>一个显示会话共享同一份画面偏好，场景只读取有效快照。</summary>
        public static RevVisualSettings Visuals { get; private set; }

        /// <summary>旧场景独立预览或启动器未装配时，零值保留原效果。</summary>
        public static RevVisualOptions Budget => Visuals?.Effective ?? default;

        /// <summary>设备识别后初始化，首次沿用旧无尽震屏偏好。隔离会话不读写玩家键。</summary>
        public void ConfigureVisuals(RevVisualLevel recommended, bool isolated)
        {
            Visuals?.Dispose();
            bool shake = isolated || PlayerPrefs.GetInt("RevGame.Settings.Endless.v1.ScreenShake", 1) == 1;
            Visuals = new RevVisualSettings(isolated ? null : "RevGame.Settings.Visual.v1", recommended,
                default(RevVisualOptions).WithEnabled(RevVisualMute.Shake, shake));
        }

        /// <summary>独立的 Windows 同步键，旧设置里缺少这个键时按关闭处理。</summary>
        private const string VerticalSyncKey = "RevGame.Settings.Display.v1.VerticalSync";

        /// <summary>Windows 持有一份布尔偏好，其他宿主和固定基准不装配此模型。</summary>
        private readonly RevModelStore<bool> _verticalSync;

        /// <summary>Windows Player 与 Windows Editor 预览可修改同步偏好。</summary>
        public bool VerticalSyncAvailable => _verticalSync != null;

        /// <summary>读取当前请求的同步值。首次使用为关闭。</summary>
        public bool VerticalSyncEnabled => _verticalSync?.Read() ?? false;

#if UNITY_STANDALONE && !UNITY_EDITOR
        /// <summary>桌面 Player 可调整独立窗口大小。</summary>
        public static bool Available => true;

        /// <summary>现有桌面设置键前缀。宽高及全屏值沿用旧类型。</summary>
        private const string Key = "RevGame.Settings.Display.v1";

        /// <summary>已观察到的全屏与上次窗口尺寸，保存时从同一个值读取。</summary>
        private readonly struct DisplayPreferences : IEquatable<DisplayPreferences>
        {
            /// <summary>当前由操作系统或 Unity 确认的全屏标记。</summary>
            public readonly bool Fullscreen;

            /// <summary>上一次正常窗口的客户区宽高，单位为像素。</summary>
            public readonly Vector2Int WindowSize;

            /// <summary>创建一份可保留尺寸的显示偏好。</summary>
            public DisplayPreferences(bool fullscreen, Vector2Int windowSize)
            {
                Fullscreen = fullscreen;
                WindowSize = windowSize;
            }

            /// <summary>两项均相同才无需标脏。</summary>
            public bool Equals(DisplayPreferences other)
            {
                return Fullscreen == other.Fullscreen && WindowSize == other.WindowSize;
            }
        }

        /// <summary>常驻服务的显示偏好，测试会话使用内存模型。</summary>
        private readonly RevModelStore<DisplayPreferences> _preferences;

        /// <summary>待确认的 Unity 模式，空表示没有正在切换。</summary>
        private FullScreenMode? _pendingMode;

        /// <summary>待确认的显示尺寸，只在切换在途时读取。</summary>
        private Vector2Int _pendingSize;

        /// <summary>确认当前请求的非缩放时间截止点，单位为秒。</summary>
        private float _deadline;
#else
        /// <summary>Editor、Android 和 WebGL 的尺寸由各自宿主控制。</summary>
        public static bool Available => false;
#endif

        /// <summary>系统当前已确认的全屏状态，桌面版以外返回初始值。</summary>
        public bool Fullscreen
        {
            get
            {
#if UNITY_STANDALONE && !UNITY_EDITOR
                return _preferences.Read().Fullscreen;
#else
                return false;
#endif
            }
        }

        /// <summary>Unity 在帧末应用请求，待确认期间屏蔽重复点击。</summary>
        public bool Switching { get; private set; }

        /// <summary>常驻宿主恢复窗口和同步偏好；隔离 Play 使用自己的同步模型。</summary>
        public GameDisplaySettings(Vector2Int defaultWindowSize)
        {
#if UNITY_STANDALONE || UNITY_EDITOR_WIN
            string[] arguments = Environment.GetCommandLineArgs();
#endif
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (Array.IndexOf(arguments, "-revBenchmark") < 0 &&
                SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                bool persistSync = !Application.isEditor && Array.IndexOf(arguments, "-revTestSession") < 0 &&
                    RevServices.Get<StoryProgress>()?.IsIsolated != true;
                _verticalSync = persistSync ? CreateVerticalSyncPreferences(VerticalSyncKey) : RevModel.Create(false);
            }
#endif
#if UNITY_STANDALONE && !UNITY_EDITOR
            bool persist = Array.IndexOf(arguments, "-revTestSession") < 0;
            bool fullscreen = Screen.fullScreenMode != FullScreenMode.Windowed;
            Vector2Int fallback = fullscreen ? defaultWindowSize : new Vector2Int(Screen.width, Screen.height);
            _preferences = persist
                ? RevModel.CreatePersistent(() => ReadPreferences(fullscreen, fallback, defaultWindowSize), WritePreferences,
                    RevModelSaveMode.Checkpoint, flushOnPause: false)
                : RevModel.Create(new DisplayPreferences(fullscreen, ValidWindowSize(fallback, defaultWindowSize)));

            // 显式启动参数由 Unity 处理，供玩家启动器和不同窗口尺寸的验收使用。
            if (Array.IndexOf(arguments, "-screen-fullscreen") < 0 &&
                Array.IndexOf(arguments, "-screen-width") < 0 && Array.IndexOf(arguments, "-screen-height") < 0)
            {
                bool saved = persist ? PlayerPrefs.GetInt(Key + ".Fullscreen", fullscreen ? 1 : 0) != 0 : fullscreen;
                RequestMode(saved);
            }
            RevMono.AddUpdate(ObserveScreen, owner: this);
            RevEvent.AddEventListener(RevAppLifecycle.Quitting, Save, owner: this);
#endif
        }

        /// <summary>用独立槽位恢复同步偏好。生产设置和临时存档验收共用同一个适配器。</summary>
        private static RevModelStore<bool> CreateVerticalSyncPreferences(string key)
        {
            return RevModel.CreatePersistent(() => PlayerPrefs.GetInt(key, 0) == 1,
                (in bool value) =>
                {
                    PlayerPrefs.SetInt(key, value ? 1 : 0);
                    PlayerPrefs.Save();
                });
        }

        /// <summary>先提交偏好，再同步通知帧调度和设置页。其他宿主拒绝该请求。</summary>
        public bool SetVerticalSync(bool enabled)
        {
            if (_verticalSync == null)
            {
                return false;
            }
            if (_verticalSync.Set(enabled))
            {
                RevEvent.DispatchEvent(ChangedEvent);
            }
            return true;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>用一次性 PlayerPrefs 槽位验证默认、保存开启和保存关闭。始终清理本轮测试键。</summary>
        public static object CheckVerticalSyncPersistence()
        {
            var key = VerticalSyncKey + ".Check." + Guid.NewGuid().ToString("N");
            try
            {
                using (var first = CreateVerticalSyncPreferences(key))
                {
                    if (first.Read())
                    {
                        throw new InvalidOperationException("无设置的槽位应默认关闭垂直同步。");
                    }
                    first.Set(true);
                    first.Flush();
                }
                using (var enabled = CreateVerticalSyncPreferences(key))
                {
                    if (!enabled.Read())
                    {
                        throw new InvalidOperationException("新模型未恢复已开启的垂直同步。");
                    }
                    enabled.Set(false);
                    enabled.Flush();
                }
                using var disabled = CreateVerticalSyncPreferences(key);
                if (disabled.Read() || PlayerPrefs.GetInt(key, -1) != 0)
                {
                    throw new InvalidOperationException("关闭后应将布尔值保存为零并能重新读取。");
                }
                return new System.Collections.Generic.Dictionary<string, object>
                {
                    ["defaultsToOff"] = true, ["restoredOn"] = true, ["restoredOff"] = true
                };
            }
            finally
            {
                PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
            }
        }
#endif

        /// <summary>设置页切换窗口与原生分辨率无边框全屏。切换前保留当前可用窗口尺寸。</summary>
        public void SetFullscreen(bool fullscreen)
        {
#if UNITY_STANDALONE && !UNITY_EDITOR
            DisplayPreferences current = _preferences.Read();
            if (Switching || fullscreen == current.Fullscreen)
            {
                return;
            }
            if (Screen.fullScreenMode == FullScreenMode.Windowed)
            {
                var size = new Vector2Int(Screen.width, Screen.height);
                _preferences.Set(new DisplayPreferences(current.Fullscreen, ValidWindowSize(size, current.WindowSize)));
            }
            RequestMode(fullscreen);
#endif
        }

#if UNITY_STANDALONE && !UNITY_EDITOR
        /// <summary>复用旧版 PlayerPrefs 宽高。已确认的模式来自 Unity，保存的模式用于发起首次请求。</summary>
        private static DisplayPreferences ReadPreferences(bool fullscreen, Vector2Int fallback, Vector2Int defaultWindowSize)
        {
            var size = new Vector2Int(PlayerPrefs.GetInt(Key + ".Width", fallback.x), PlayerPrefs.GetInt(Key + ".Height", fallback.y));
            return new DisplayPreferences(fullscreen, ValidWindowSize(size, defaultWindowSize));
        }

        /// <summary>实际窗口报告了非正尺寸时沿用此前有效大小。</summary>
        private static Vector2Int ValidWindowSize(Vector2Int size, Vector2Int fallback)
        {
            return size.x > 0 && size.y > 0 ? size : fallback;
        }

        /// <summary>把一个确认过的快照写入既有槽位。由模型管理脏标记和写入时机。</summary>
        private static void WritePreferences(in DisplayPreferences value)
        {
            PlayerPrefs.SetInt(Key + ".Fullscreen", value.Fullscreen ? 1 : 0);
            PlayerPrefs.SetInt(Key + ".Width", value.WindowSize.x);
            PlayerPrefs.SetInt(Key + ".Height", value.WindowSize.y);
            PlayerPrefs.Save();
        }

        /// <summary>向操作系统发起切换，把尺寸控制在显示器可用范围，并通知按钮进入等待状态。</summary>
        private void RequestMode(bool fullscreen)
        {
            DisplayInfo display = Screen.mainWindowDisplayInfo;
            Vector2Int resolution = new Vector2Int(display.width, display.height);
            if (resolution.x <= 0 || resolution.y <= 0)
            {
                Resolution fallback = Screen.currentResolution;
                resolution = new Vector2Int(fallback.width, fallback.height);
            }
            Vector2Int workArea = display.workArea.size;
            if (workArea.x <= 0 || workArea.y <= 0)
            {
                workArea = resolution;
            }
            FullScreenMode mode = fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
            Vector2Int size = fullscreen ? resolution : FitWindow(_preferences.Read().WindowSize, workArea);
            if (size.x <= 0 || size.y <= 0 || (mode == Screen.fullScreenMode && size.x == Screen.width && size.y == Screen.height))
            {
                return;
            }
            _pendingMode = mode;
            _pendingSize = size;
            _deadline = Time.unscaledTime + 2f;
            Switching = true;
            Screen.SetResolution(size.x, size.y, mode);
            RevEvent.DispatchEvent(ChangedEvent);
        }

        /// <summary>在已有桌面观测入口读取实际状态。只存稳定窗口尺寸，模式与尺寸一并提交。</summary>
        private void ObserveScreen()
        {
            FullScreenMode mode = Screen.fullScreenMode;
            var size = new Vector2Int(Screen.width, Screen.height);
            bool wasSwitching = Switching;
            if (Switching && ((mode == _pendingMode && size == _pendingSize) || Time.unscaledTime >= _deadline))
            {
                _pendingMode = null;
                Switching = false;
            }

            DisplayPreferences previous = _preferences.Read();
            bool fullscreen = mode != FullScreenMode.Windowed;
            Vector2Int window = !fullscreen && !Switching ? ValidWindowSize(size, previous.WindowSize) : previous.WindowSize;
            bool modeChanged = fullscreen != previous.Fullscreen;
            if (modeChanged || window != previous.WindowSize)
            {
                _preferences.Set(new DisplayPreferences(fullscreen, window));
            }
            if (modeChanged || wasSwitching != Switching)
            {
                RevEvent.DispatchEvent(ChangedEvent);
            }
        }
#endif

        /// <summary>窗口放不下时等比缩小，在当前显示器工作区留出标题栏与边框的空间。</summary>
        internal static Vector2Int FitWindow(Vector2Int requested, Vector2Int workArea)
        {
            // 工作区预留 6% 边距供窗口边框和标题栏。
            const float UsableRatio = .94f;
            float scale = Mathf.Min(1f, Mathf.Min(workArea.x * UsableRatio / requested.x, workArea.y * UsableRatio / requested.y));
            return new Vector2Int(Mathf.Max(1, Mathf.FloorToInt(requested.x * scale)), Mathf.Max(1, Mathf.FloorToInt(requested.y * scale)));
        }

        /// <summary>关面板或退出进程时显式保存窗口与同步偏好。</summary>
        public void Save()
        {
            Visuals?.Flush();
            _verticalSync?.Flush();
#if UNITY_STANDALONE && !UNITY_EDITOR
            _preferences.Flush();
#endif
        }

        /// <summary>解除桌面观测，并归还模型、保存本轮未落盘的偏好。</summary>
        public void Dispose()
        {
            Visuals?.Dispose();
            Visuals = null;
            _verticalSync?.Dispose();
#if UNITY_STANDALONE && !UNITY_EDITOR
            RevMono.RemoveAllOf(this);
            RevEvent.RemoveAllByOwner(this);
            _preferences.Dispose();
#endif
        }
    }
}
