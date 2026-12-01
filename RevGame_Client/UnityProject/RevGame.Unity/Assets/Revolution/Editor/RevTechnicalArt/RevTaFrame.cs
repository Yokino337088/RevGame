// ============================================================
// RevTaFrame.cs —— Unity 帧调试器事件的自动化读取
//
// 【为什么】PNG 能看出画错了，帧事件才能说明哪步绘制、清屏或合成先发生。
// 【边界】编辑器内部接口只在这里适配，版本不兼容时保留手工 Frame Debugger 入口。
// ============================================================
using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Revolution.Editor
{
    /// <summary>读一帧中从零开始的有限范围；总计始终对应整个捕获帧。</summary>
    [Serializable]
    public sealed class RevTaFrameInput
    {
        /// <summary>要返回的首个事件编号，默认为零。</summary>
        [RevAutomationOptional] public int offset;

        /// <summary>事件页长度，默认 64，最多 128。</summary>
        [RevAutomationOptional] public int limit = 64;
    }

    /// <summary>Unity 帧调试器捕获的一条图形事件。</summary>
    [Serializable]
    public sealed class RevTaFrameEvent
    {
        /// <summary>当前捕获帧中的事件顺序，从零编号。</summary>
        public int index;

        /// <summary>Unity 报告的事件分类，例如 DrawMesh 或 Clear。</summary>
        public string kind;

        /// <summary>Unity 报告的渲染阶段或事件名称。</summary>
        public string scope;

        /// <summary>Unity 能关联对象时返回该对象名。</summary>
        public string objectName;
    }

    /// <summary>单个事件类型在当前捕获帧中的总数。</summary>
    [Serializable]
    public sealed class RevTaFrameCount
    {
        /// <summary>帧调试器原始事件类型。</summary>
        public string kind;

        /// <summary>该类型出现的次数。</summary>
        public int count;
    }

    /// <summary>帧事件摘要与有界的逐条证据。多次调用各自抓取一帧。</summary>
    [Serializable]
    public sealed class RevTaFrameResult
    {
        /// <summary>实际图形设备的 API 名称。</summary>
        public string graphicsApi;

        /// <summary>捕获时的 Unity Play 状态。</summary>
        public bool playing;

        /// <summary>整帧事件总数，包含 Clear、设置渲染目标等事件。</summary>
        public int total;

        /// <summary>本次返回起始事件号，从零计数。</summary>
        public int offset;

        /// <summary>请求范围后还有事件时为真。</summary>
        public bool truncated;

        /// <summary>按类型计数的整帧结果。</summary>
        public RevTaFrameCount[] counts;

        /// <summary>按捕获顺序返回的指定范围。</summary>
        public RevTaFrameEvent[] events;
    }

    /// <summary>暂时占用本地 Frame Debugger。成功、超时和域重载都还原这次更改的状态。</summary>
    internal sealed class RevTaFrame : RevAutomationOperation
    {
        /// <summary>Unity 2022 LTS 的帧调试器实现类型名。使用反射限制对内部 API 的依赖范围。</summary>
        private const string UtilityName = "UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerUtility";

        /// <summary>本次请求的事件范围。</summary>
        private readonly RevTaFrameInput _input;

        /// <summary>Unity 真实事件入口所属类型。</summary>
        private readonly Type _utility;

        /// <summary>要重绘并抓取的实际 Game 视图，使用已打开窗口。</summary>
        private readonly EditorWindow _view;

        /// <summary>Unity 实际驱动捕获的窗口；直接启用数据接口不会填入帧事件。</summary>
        private EditorWindow _debugger;

        /// <summary>本轮自己打开的窗口才由本轮关闭。</summary>
        private bool _openedDebugger;

        /// <summary>抓帧可能切换标签。结束后将焦点还给原窗口。</summary>
        private readonly EditorWindow _originalWindow;

        /// <summary>等待渲染器填入事件的截止时间，单位为编辑器启动后的秒。</summary>
        private readonly double _deadline;

        /// <summary>是否由本轮暂停 Play；只有本轮变更的暂停才恢复。</summary>
        private bool _pausedByUs;

        /// <summary>是否由本轮启用了本地调试器。</summary>
        private bool _enabledByUs;

        /// <summary>预检编辑器与图形 API，抓本地 Game 帧，不修改远程连接。</summary>
        internal RevTaFrame(RevTaFrameInput input)
        {
            if (input.offset < 0 || input.limit < 1 || input.limit > 128)
            {
                throw new ArgumentException("offset 必须非负，limit 可取 1..128。");
            }
            if (Application.isBatchMode || FrameDebugger.enabled || RevTaProfile.IsMeasuring)
            {
                throw new InvalidOperationException("抓帧需要在线 Unity，且须先关闭 Frame Debugger 和 GPU 计时。");
            }
            if (!EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("帧调试抓取需要 Editor Play。编辑态可用 scene.capture 或 ta.render 预览。");
            }
            RevTaRender.RequireGraphics();
            _input = input;
            _utility = typeof(EditorWindow).Assembly.GetType(UtilityName);
            if (_utility == null || !(_utility.GetProperty("locallySupported")?.GetValue(null) is bool supported && supported))
            {
                throw new InvalidOperationException("当前 Unity/渲染 API 不支持自动读取此帧。可从 Window/Analysis/Frame Debugger 检查支持情况。");
            }
            int connection = ProfilerDriver.connectedProfiler;
            if (!IsEditorConnection(connection))
            {
                throw new InvalidOperationException("Profiler 正连接其它目标。请选择本地 Editor，再抓 Game 视图。");
            }
            Type gameView = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            if (gameView != null)
            {
                _view = Resources.FindObjectsOfTypeAll(gameView).OfType<EditorWindow>().FirstOrDefault();
            }
            if (_view == null)
            {
                throw new InvalidOperationException("请先打开并显示 Unity 的 Game 视图，再抓帧。");
            }

            Type debuggerType = typeof(EditorWindow).Assembly.GetType("UnityEditor.FrameDebuggerWindow");
            if (debuggerType == null)
            {
                throw new InvalidOperationException("当前 Unity 没有可连接的 Frame Debugger 窗口。");
            }
            _originalWindow = EditorWindow.focusedWindow;
            _deadline = EditorApplication.timeSinceStartup + 6;
            try
            {
                AssemblyReloadEvents.beforeAssemblyReload += Dispose;
                _openedDebugger = Resources.FindObjectsOfTypeAll(debuggerType).Length == 0;
                _debugger = InvokeOn(debuggerType, null, "OpenWindow") as EditorWindow;
                if (_debugger == null)
                {
                    throw new InvalidOperationException("Unity 未能打开内置 Frame Debugger。");
                }

                // 由 Unity 自带窗口启动和驱动捕获。只调用底层 SetEnabled 没有窗口推进，得不到事件。
                _pausedByUs = EditorApplication.isPlaying && !EditorApplication.isPaused;
                _enabledByUs = true;
                InvokeOn(debuggerType, _debugger, "EnableFrameDebugger");
                if (!IsLocalEnabled())
                {
                    throw new InvalidOperationException("Unity 未启用本地帧调试器。请将 Game 与 Frame Debugger 分到不同的窗格。");
                }
                RequestRepaint();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>等真实渲染器填入事件列表。空列表在截止后作为抓取失败返回。</summary>
        public override bool Tick()
        {
            if (!IsLocalEnabled())
            {
                throw new InvalidOperationException("本地 Frame Debugger 在读回前关闭了。");
            }
            var list = Invoke("GetFrameEvents") as Array;
            if (list != null && list.Length > 0)
            {
                Result = Collect(list);
                return true;
            }
            if (EditorApplication.timeSinceStartup >= _deadline)
            {
                throw new TimeoutException("Unity 没返回帧事件。请让 Game 标签可见，并确保当前画面由有效相机绘制。");
            }
            RequestRepaint();
            return false;
        }

        /// <summary>本地连接 ID 以 Unity 的判定为准，版本未公开方法时再检查连接名。</summary>
        private static bool IsEditorConnection(int connection)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo method = typeof(ProfilerDriver).GetMethod("IsConnectionEditor", flags, null, new[] { typeof(int) }, null);
            return method?.Invoke(null, new object[] { connection }) is bool local
                ? local : ProfilerDriver.GetConnectionIdentifier(connection) == "Editor";
        }

        /// <summary>确认帧调试器实际抓本地渲染。内部接口变更后拒绝操作，保留 Unity 自带的窗口入口。</summary>
        private static bool IsLocalEnabled()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo method = typeof(FrameDebugger).GetMethod("IsLocalEnabled", flags);
            return FrameDebugger.enabled && (method == null || method.Invoke(null, null) is bool local && local);
        }

        /// <summary>保持 Unity 编辑器在同一视图请求实际渲染，直到 Frame Debugger 提供事件。</summary>
        private void RequestRepaint()
        {
            EditorApplication.QueuePlayerLoopUpdate();
            _view.Repaint();
            _debugger?.Repaint();
        }

        /// <summary>只对请求范围读取事件详情，计数仍包含该帧中的每条记录。</summary>
        private RevTaFrameResult Collect(Array list)
        {
            FieldInfo kind = list.GetType().GetElementType()?.GetField("m_Type", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (kind == null)
            {
                throw new InvalidOperationException("当前 Unity 的帧事件格式已变化。请使用内置 Frame Debugger。");
            }
            string[] types = list.Cast<object>().Select(item => kind.GetValue(item).ToString()).ToArray();
            var events = new RevTaFrameEvent[Math.Min(_input.limit, Math.Max(0, types.Length - _input.offset))];
            for (int i = 0; i < events.Length; i++)
            {
                int index = _input.offset + i;
                Object obj = Invoke("GetFrameEventObject", index) as Object;
                events[i] = new RevTaFrameEvent
                {
                    index = index, kind = types[index], scope = Invoke("GetFrameEventInfoName", index) as string,
                    objectName = obj != null ? obj.name : ""
                };
            }
            return new RevTaFrameResult
            {
                graphicsApi = SystemInfo.graphicsDeviceType.ToString(), playing = EditorApplication.isPlaying, total = types.Length,
                offset = _input.offset, truncated = (long)_input.offset + events.Length < types.Length, events = events,
                counts = types.GroupBy(type => type).OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.Ordinal)
                    .Select(group => new RevTaFrameCount { kind = group.Key, count = group.Count() }).ToArray()
            };
        }

        /// <summary>集中访问固定的一组 Unity 内部方法，缺少接口时报告清楚的版本差异。</summary>
        private object Invoke(string method, params object[] arguments)
        {
            return InvokeOn(_utility, null, method, arguments);
        }

        /// <summary>允许的内部接口可读窗口和真实事件。Unity 改接口时返回清楚的诊断。</summary>
        private static object InvokeOn(Type type, object instance, string method, params object[] arguments)
        {
            BindingFlags scope = instance == null ? BindingFlags.Static : BindingFlags.Instance;
            MethodInfo api = type.GetMethod(method, scope | BindingFlags.Public | BindingFlags.NonPublic);
            if (api == null)
            {
                throw new InvalidOperationException("此 Unity 缺少帧调试接口：" + method);
            }
            try
            {
                return api.Invoke(instance, arguments);
            }
            catch (TargetInvocationException error)
            {
                throw error.InnerException ?? error;
            }
        }

        /// <summary>归还本轮占用的帧调试器和播放状态，允许失败后马上重试。</summary>
        public override void Dispose()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
            try
            {
                if (_enabledByUs)
                {
                    _enabledByUs = false;
                    if (IsLocalEnabled())
                    {
                        if (_debugger != null)
                        {
                            InvokeOn(_debugger.GetType(), _debugger, "DisableFrameDebugger");
                        }
                        else
                        {
                            Invoke("SetEnabled", false, Invoke("GetRemotePlayerGUID"));
                        }
                    }
                }
            }
            finally
            {
                if (_pausedByUs)
                {
                    _pausedByUs = false;
                    if (EditorApplication.isPlaying)
                    {
                        EditorApplication.isPaused = false;
                    }
                }
                if (_view != null)
                {
                    RequestRepaint();
                }
                bool restoreFocus = EditorWindow.focusedWindow == _view || EditorWindow.focusedWindow == _debugger;
                if (_openedDebugger && _debugger != null)
                {
                    _openedDebugger = false;
                    _debugger.Close();
                }
                if (restoreFocus && _originalWindow != null)
                {
                    _originalWindow.Focus();
                }
                _debugger = null;
            }
        }
    }
}
