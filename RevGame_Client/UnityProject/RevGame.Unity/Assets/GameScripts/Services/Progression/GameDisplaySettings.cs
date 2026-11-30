using System;
using Revolution;
using UnityEngine;

namespace RevGame.Services
{
    /// <summary>桌面显示服务负责请求 Unity 切换窗口，RevModel 持有已确认模式和上次窗口大小。</summary>
    public sealed class GameDisplaySettings : IDisposable
    {
        /// <summary>实际模式或请求状态变化时通知设置页更新按钮。</summary>
        public const string ChangedEvent = "RevGame.Settings.DisplayChanged";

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

        /// <summary>常驻宿主恢复尺寸、尊重显式启动参数，并开始观测桌面窗口。</summary>
        public GameDisplaySettings(Vector2Int defaultWindowSize)
        {
#if UNITY_STANDALONE && !UNITY_EDITOR
            string[] arguments = Environment.GetCommandLineArgs();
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

        /// <summary>关面板或退出进程时显式保存最新确认的显示偏好。</summary>
        public void Save()
        {
#if UNITY_STANDALONE && !UNITY_EDITOR
            _preferences.Flush();
#endif
        }

        /// <summary>先停止接收窗口和退出事件，再收回模型并提交未保存的尺寸。</summary>
        public void Dispose()
        {
#if UNITY_STANDALONE && !UNITY_EDITOR
            RevMono.RemoveAllOf(this);
            RevEvent.RemoveAllByOwner(this);
            _preferences.Dispose();
#endif
        }
    }
}
