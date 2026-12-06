// ============================================================
// RevTaActions.cs —— RevCLI 与 RevMCP 的技术美术入口
//
// 【为什么】静态清单从 Unity 的参数契约生成。自动化走和编辑器窗口相同的渲染与烘焙。
// ============================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Revolution.Editor
{
    /// <summary>技术美术动作的声明和传输接线。</summary>
    public static class RevTaActions
    {
        /// <summary>返回素材的 Shader 支持情况、活动关键字、Pass 和当前编译消息。</summary>
        [RevAutomationAction("ta.inspect", Environment = "either", ReadOnly = true, InputType = typeof(RevTaSourceInput),
            Description = "检查 Shader 或材质的 Pass、关键字、当前图形 API 支持情况和 Shader 编译消息")]
        public static object Inspect(RevAutomationRequest request)
        {
            var input = Read<RevTaSourceInput>(request);
            Material material = RevTaRender.OpenMaterial(RevTaRender.LoadSource(input.source));
            try
            {
                Shader shader = material.shader;
                return new Dictionary<string, object>
                {
                    ["source"] = input.source, ["shader"] = shader.name, ["supported"] = shader.isSupported,
                    ["hasErrors"] = ShaderUtil.ShaderHasError(shader), ["graphicsApi"] = SystemInfo.graphicsDeviceType.ToString(),
                    ["renderQueue"] = material.renderQueue, ["keywords"] = material.shaderKeywords,
                    ["passes"] = Enumerable.Range(0, material.passCount).Select(index =>
                        new Dictionary<string, object> { ["index"] = index, ["name"] = material.GetPassName(index) }).ToArray(),
                    ["messages"] = ShaderUtil.GetShaderMessages(shader).Select(item => new Dictionary<string, object>
                    {
                        ["message"] = item.message, ["file"] = item.file, ["line"] = item.line,
                        ["severity"] = item.severity.ToString(), ["platform"] = item.platform.ToString()
                    }).ToArray()
                };
            }
            finally
            {
                Object.DestroyImmediate(material);
            }
        }

        /// <summary>渲染一张 PNG，写到当前工单的唯一临时文件，由 RevCLI 或 MCP 领取后删除。</summary>
        [RevAutomationAction("ta.render", ReadOnly = true, InputType = typeof(RevTaRenderInput),
            Description = "在独立 UV 平面离屏渲染 Shader Pass，返回实际 PNG，不编辑场景或原材质")]
        public static object Render(RevAutomationRequest request)
        {
            var input = Read<RevTaRenderInput>(request);
            using var surface = new RevTaRender(input);
            surface.Draw(input.time);
            Texture2D image = surface.Read(false);
            try
            {
                byte[] png = image.EncodeToPNG();
                if (png.Length > RevRuntimeScreenshot.MaxPngBytes)
                {
                    throw new InvalidOperationException("预览 PNG 超过 8 MiB。请缩小预览，或用 ta.bake 保存原尺寸。");
                }
                string work = RevAutomationBridge.JobDirectory(request.id);
                Directory.CreateDirectory(work);
                string path = Path.Combine(work, "ta-render-" + Guid.NewGuid().ToString("N") + ".png");
                File.WriteAllBytes(path, png);
                return new Dictionary<string, object>
                {
                    ["path"] = path, ["bytes"] = png.Length, ["mimeType"] = "image/png", ["width"] = input.width, ["height"] = input.height,
                    ["source"] = input.source, ["pass"] = input.pass, ["time"] = input.time, ["linear"] = input.linear, ["captureKind"] = "shader-pass"
                };
            }
            finally
            {
                Object.DestroyImmediate(image);
            }
        }

        /// <summary>经用户授权把一帧或从左下排起的动画图集保存并导入项目。</summary>
        [RevAutomationAction("ta.bake", Confirm = true, InputType = typeof(RevTaBakeInput), OutputType = typeof(RevTaBakeResult),
            Description = "将 Shader 或材质的指定 Pass 烘焙为 Assets 下 PNG，支持单帧或有边距的循环动画图集")]
        public static object Bake(RevAutomationRequest request) => RevTaRender.Bake(Read<RevTaBakeInput>(request));

        /// <summary>在固定尺寸和时间点下开始真实 GPU 标记录制。返回跨帧操作，桥在结束时释放它。</summary>
        [RevAutomationAction("ta.profile", InputType = typeof(RevTaProfileInput), OutputType = typeof(RevTaProfileResult),
            Description = "用 Windows DX11 的 GPU 时间戳测离屏 Shader Pass，可做同尺寸 A/B，返回样本数和毫秒 P50/P95")]
        public static RevAutomationOperation Profile(RevAutomationRequest request) => new RevTaProfile(Read<RevTaProfileInput>(request));

        /// <summary>读取一帧真实 Unity 绘制事件。Play 中会暂时暂停，结束后恢复。</summary>
        [RevAutomationAction("ta.frame-events", Environment = "live", Confirm = true,
            InputType = typeof(RevTaFrameInput), OutputType = typeof(RevTaFrameResult),
            Description = "在 Editor Play 抓取本地 Game 视图的 Frame Debugger 事件及类型统计，结束后恢复播放状态")]
        public static RevAutomationOperation FrameEvents(RevAutomationRequest request) => new RevTaFrame(Read<RevTaFrameInput>(request));

        /// <summary>在一次本地帧调试中读取事件表与选中事件的真实状态，结束后归还播放和窗口。</summary>
        [RevAutomationAction("ta.frame-analyze", Environment = "live", Confirm = true, InputType = typeof(RevTaFrameAnalyzeInput),
            Description = "在 Editor Play 抓一帧并读取选中事件的 Pass、管线状态、资源绑定和 Shader 源码，可返回事件颜色目标 PNG")]
        public static RevAutomationOperation AnalyzeFrame(RevAutomationRequest request) => new RevTaFrame(Read<RevTaFrameAnalyzeInput>(request), request.id);

        /// <summary>仅查看 ShaderLab 资产现有的声明、Pass 和源行，不修改着色器或材质。</summary>
        [RevAutomationAction("ta.shader-source", Environment = "either", ReadOnly = true, InputType = typeof(RevTaShaderSourceInput),
            Description = "按 Shader 或材质资产读取 ShaderLab 源码，定位 SubShader、Pass、渲染状态声明、pragma 和 include")]
        public static object ShaderSource(RevAutomationRequest request) => RevTaShaderSource.Inspect(Read<RevTaShaderSourceInput>(request));

        /// <summary>先创建带默认值的参数，再用工单的显式字段覆盖，窗口和 CLI 的默认值保持相同。</summary>
        private static T Read<T>(RevAutomationRequest request) where T : new()
        {
            var input = new T();
            JsonUtility.FromJsonOverwrite(request.payloadJson ?? "{}", input);
            return input;
        }
    }
}
