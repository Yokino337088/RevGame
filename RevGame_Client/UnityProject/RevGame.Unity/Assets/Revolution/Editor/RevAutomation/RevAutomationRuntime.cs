// ============================================================
// RevAutomationRuntime —— Editor 工单到游戏注册表的轻量适配层。
// 【为什么】Editor 与 Player 必须测试同一份业务；这里不复制 UI/截图实现。
// 【生命周期】运行时跨帧操作由 Editor 每帧推进，取消与 Dispose 一起转发。
// ============================================================
// Editor 与开发版 Player 共用运行时注册表，避免 UI/状态执行逻辑出现两套行为。
using System;
using UnityEditor;
using UnityEngine;
// 适配层只负责把 Editor 工单转换为运行时调用。UI、截图、GM 不在这里再实现一份，
// 否则 Editor 测试通过而 Player 行为不同，很难知道到底验证了哪套业务。
namespace Revolution.Editor
{
    public static class RevAutomationRuntime
    {
        [Serializable] private sealed class StartOptions { public int port = 18766; }
        [Serializable] private sealed class Endpoint { public string endpointFile; }
        /// <summary>只有运行时显式标记的观察操作可以脱离排他槽，普通跨帧业务仍串行。</summary>
        internal static bool IsObservation(RevAutomationOperation operation) => operation is Adapter adapter && adapter.Passive;


        private static object Wrap(object result) => result is RevRuntimeOperation operation ? new Adapter(operation) : result;
        private static object Invoke(RevAutomationRequest request) => Wrap(RevRuntimeAutomation.Invoke(request.action, request.payloadJson ?? "{}", request.confirm));
        /// <summary>让 Editor 工单跟随发起它的 Play。在退出时停止业务推进，由桥完成结果交付。</summary>
        private sealed class Adapter : RevAutomationOperation
        {
            /// <summary>当前工单持有的运行期操作，归适配器取消和释放。</summary>
            private readonly RevRuntimeOperation _operation;
            /// <summary>原 Play 已退出，后续 Tick 只交回最终回执。</summary>
            private bool _playExited;
            /// <summary>仅观察等待可暂停，不能把普通运行期命令变成并发任务。</summary>
            internal bool Passive => _operation.IsObservation;

            /// <summary>接管运行期操作并监听该次 Play 的退出。</summary>
            public Adapter(RevRuntimeOperation operation)
            {
                _operation = operation;
                EditorApplication.playModeStateChanged += OnPlayModeChanged;
            }

            /// <summary>推进本轮操作，退出后返回已经完成的取消结果。</summary>
            public override bool Tick()
            {
                if (_playExited)
                {
                    return true;
                }
                bool done = _operation.Tick();
                Success = _operation.Success;
                Message = _operation.Message;
                Result = _operation.Result;
                return done;
            }

            /// <summary>调用方主动取消时转发给本轮操作。退出时发起的取消只执行一次。</summary>
            public override void Cancel()
            {
                if (_playExited)
                {
                    return;
                }
                _operation.Cancel();
                Success = _operation.Success;
                Message = _operation.Message;
                Result = _operation.Result;
            }

            /// <summary>在场景对象销毁前结束运行期操作，异常写进本次工单回执。</summary>
            private void OnPlayModeChanged(PlayModeStateChange state)
            {
                if (state != PlayModeStateChange.ExitingPlayMode || _playExited)
                {
                    return;
                }
                _playExited = true;
                Success = false;
                Message = "Play 会话已结束，运行期工单已停止";
                try
                {
                    _operation.Cancel();
                    Result = _operation.Result;
                }
                catch (Exception exception)
                {
                    Message += "，取消回调失败：" + exception.Message;
                }
            }

            /// <summary>先解绑 Editor 回调，再归还运行期操作。</summary>
            public override void Dispose()
            {
                EditorApplication.playModeStateChanged -= OnPlayModeChanged;
                _operation.Dispose();
            }
        }
        [RevAutomationAction("runtime.start", Environment = "play", Keys = new[] { "port" }, Description = "显式启动开发态本机 HTTP 服务；返回凭据文件路径")]
        public static object Start(RevAutomationRequest request) => new Endpoint { endpointFile = RevRuntimeAutomation.Start(JsonUtility.FromJson<StartOptions>(request.payloadJson ?? "{}").port) };
        [RevAutomationAction("runtime.stop", Environment = "play", Keys = new string[0], Description = "停止运行时 HTTP 服务并取消其未完成工单")]
        public static object Stop(RevAutomationRequest request) { RevRuntimeAutomation.Stop(); return new RevAutomationActions.RevAutomationText("运行时服务已停止"); }
        [RevAutomationAction("runtime.capabilities", Environment = "play", Keys = new string[0], Description = "游戏本局实际注册的 GM 参数契约与自定义能力")]
        public static object Capabilities(RevAutomationRequest request) => RevRuntimeAutomation.Capabilities();
        /// <summary>在调用真实运行时入口前检查目录代际并按 Schema 校验参数。</summary>
        [RevAutomationAction("runtime.call", Environment = "play", Keys = new[] { "runtimeAction", "argumentsJson", "catalogRevision" }, Description = "调用显式注册的游戏能力；参数由其 JSON Schema 验证")]
        public static object Call(RevAutomationRequest request)
        {
            var p = RevAutomationEditorOptions.Read(request);
            RevRuntimeAutomation.RequireCatalogRevision(p.catalogRevision);
            return Wrap(RevRuntimeAutomation.Invoke(p.runtimeAction, p.argumentsJson ?? "{}", request.confirm));
        }
        [RevAutomationAction("runtime.state", Environment = "play", Keys = new string[0], Description = "当前场景、框架域/服务/UI 状态与面板列表")]
        public static object State(RevAutomationRequest request) => Invoke(request);
        [RevAutomationAction("ui.dump", Environment = "play", Keys = new[] { "query", "offset", "limit", "includeInactive" }, Description = "UGUI 可交互控件、文本、屏幕位置和遮挡情况")]
        public static object Dump(RevAutomationRequest request) => Invoke(request);
        [RevAutomationAction("ui.click", Environment = "play", Keys = new[] { "id", "objectPath", "scene" }, Description = "校验遮挡与 interactable 后经 EventSystem 注入真实指针事件")]
        public static object Click(RevAutomationRequest request) => Invoke(request);
        [RevAutomationAction("ui.raycast", Environment = "play", Keys = new[] { "id", "objectPath", "scene", "screenPoint", "offset", "limit" },
            Description = "只读查询实际 EventSystem 射线命中顺序及点击接收者")]
        public static object Raycast(RevAutomationRequest request) => Invoke(request);
        [RevAutomationAction("ui.drag", Environment = "play", InputType = typeof(RevUIDragInput),
            Description = "从 EventSystem 实际命中点按 Unity 帧拖动 UI")]
        /// <summary>转交与开发版 Player 相同的拖动操作，并跟随该次 Play 取消。</summary>
        public static object Drag(RevAutomationRequest request) => Invoke(request);

        [RevAutomationAction("ui.scroll", Environment = "play", InputType = typeof(RevUIScrollInput),
            Description = "向当前命中的 UGUI 路径投递滚轮事件")]
        /// <summary>转交同一运行期滚轮实现。</summary>
        public static object Scroll(RevAutomationRequest request) => Invoke(request);
        [RevAutomationAction("ui.input", Environment = "play", Keys = new[] { "id", "objectPath", "scene", "text", "submit" }, Description = "填写 UGUI/TMP 输入框，触发公开文本变更事件")]
        public static object Input(RevAutomationRequest request) => Invoke(request);
        [RevAutomationAction("ui.back", Environment = "play", Keys = new string[0], Description = "调用框架 RevUI.Back 返回上一层界面")]
        public static object Back(RevAutomationRequest request) => Invoke(request);
        [RevAutomationAction("ui.close", Environment = "play", Keys = new[] { "id", "objectPath", "scene" }, Description = "经 RevUI.Close 关闭指定框架面板")]
        public static object Close(RevAutomationRequest request) => Invoke(request);
        [RevAutomationAction("runtime.screenshot", Environment = "play", ReadOnly = true, InputType = typeof(RevScreenshotInput),
            Description = "等待指定实际帧并捕获游戏 PNG，返回同帧镜头和渲染上下文")]
        /// <summary>使用运行期同一帧末捕获，包含 Screen Space Overlay 界面。</summary>
        public static object Screenshot(RevAutomationRequest request) => Invoke(request);

        [RevAutomationAction("render.inspect", Environment = "either", ReadOnly = true, InputType = typeof(RevRenderInspectInput),
            Description = "读取真实相机、渲染器、共享材质、贴图和 UGUI Sprite 绑定")]
        /// <summary>编辑和运行模式复用同一只读诊断，不切换场景或创建材质。</summary>
        public static object InspectRender(RevAutomationRequest request) =>
            RevRenderInspection.Inspect(JsonUtility.FromJson<RevRenderInspectInput>(request.payloadJson ?? "{}"));
    }
}
