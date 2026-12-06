// ============================================================
// RevTaFrameAnalysis.cs —— 将真实帧事件还原为着色器、关联资源和渲染状态
//
// 【为什么】对象上的材质值可能被批处理、相机或属性块覆盖，
// 帧调试器选中事件返回的绑定才对应实际提交给该次绘制的数据。
// ============================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Revolution.Editor
{
    /// <summary>选择本轮抓帧中要读取的事件，以及返回的事件页、绑定数量和颜色预览。</summary>
    [Serializable]
    public sealed class RevTaFrameAnalyzeInput
    {
        /// <summary>从零计数的事件号。-1 根据 query 或默认绘制顺序选择。</summary>
        [RevAutomationOptional] public int eventIndex = -1;

        /// <summary>匹配事件类型、阶段、对象名或层级路径，不区分大小写。和事件号同传时用于核对当前事件。</summary>
        [RevAutomationOptional] public string query = "";

        /// <summary>事件列表从哪个顺序号开始返回，不影响所选事件。</summary>
        [RevAutomationOptional] public int offset;

        /// <summary>事件列表最多返回多少条，范围 1..128。</summary>
        [RevAutomationOptional] public int limit = 32;

        /// <summary>每类绑定最多返回多少条，范围 1..64。每类另行返回真实的总数。</summary>
        [RevAutomationOptional] public int bindingLimit = 24;

        /// <summary>可选项目 Shader 或材质路径。只有其中的 Shader 名与实际绘制一致才作为源码候选。</summary>
        [RevAutomationOptional] public string source = "";

        /// <summary>请求选中事件的可读二维颜色目标 PNG。原始格式和尺寸始终以 renderTarget 为准。</summary>
        [RevAutomationOptional] public bool preview;
    }

    /// <summary>一份事件数据缓冲随单次 Frame Debugger 工单持有，不在抓帧结束后保存 Unity 原生对象。</summary>
    internal sealed class RevTaFrameAnalysis
    {
        /// <summary>一次预览宽高的共同上限，等比缩小高分辨率的颜色目标。</summary>
        private const int PreviewAxis = 1024;

        /// <summary>真实帧数据格式由 Unity 所在版本定义，在使用前先验证已知入口。</summary>
        private const BindingFlags Native = BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>等待 Game 视图渲染更新后读取的实际事件数据对象。</summary>
        private readonly object _eventData;

        /// <summary>Unity 的事件明细读取方法，返回当前缓存的数据是否属于请求下标。</summary>
        private readonly MethodInfo _readEvent;

        /// <summary>事件号字段在申请新读数时设为 -1，避免首次默认零值冒充事件零。</summary>
        private readonly FieldInfo _eventIndex;

        /// <summary>本轮请求的纹理预览及每类绑定的返回上限。</summary>
        private readonly RevTaFrameAnalyzeInput _input;

        /// <summary>预览只写入本轮工单的图片位置，由客户端领取和清理。</summary>
        private readonly string _job;

        /// <summary>用户指定的源码候选在暂停游戏前完成资产验证。</summary>
        private readonly Shader _sourceHint;

        /// <summary>在改变播放状态前校验事件明细接口、请求范围和可选源码。</summary>
        internal RevTaFrameAnalysis(Type utility, RevTaFrameAnalyzeInput input, string job)
        {
            if (input.eventIndex < -1 || input.bindingLimit < 1 || input.bindingLimit > 64 || (input.query?.Length ?? 0) > 160)
            {
                throw new ArgumentException("eventIndex 必须是 -1 或非负事件号，bindingLimit 可取 1..64，query 最长 160 字符。");
            }
            Type dataType = utility.Assembly.GetType("UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerEventData");
            if (dataType == null)
            {
                throw new InvalidOperationException("此 Unity 版本未公开已知的帧事件明细格式。");
            }
            _readEvent = utility.GetMethod("GetFrameEventData", Native | BindingFlags.Static, null, new[] { typeof(int), dataType }, null);
            _eventIndex = dataType.GetField("m_FrameEventIndex", Native | BindingFlags.Instance);
            if (_readEvent?.ReturnType != typeof(bool) || _eventIndex?.FieldType != typeof(int))
            {
                throw new InvalidOperationException("此 Unity 版本未提供可核对下标的帧事件明细接口。");
            }
            _input = input;
            _job = job;
            _eventData = Activator.CreateInstance(dataType, true);
            if (!string.IsNullOrWhiteSpace(input.source))
            {
                _sourceHint = RevTaShaderSource.Load(input.source);
            }
        }

        /// <summary>仅在 Unity 确认数据属于选中事件时提交回执，尚未更新的下一帧继续等待。</summary>
        internal bool IsReady(int index)
        {
            _eventIndex.SetValue(_eventData, -1);
            try
            {
                return _readEvent.Invoke(null, new[] { (object)index, _eventData }) is bool ready && ready
                    && (int)_eventIndex.GetValue(_eventData) == index;
            }
            catch (TargetInvocationException error)
            {
                throw error.InnerException ?? error;
            }
        }

        /// <summary>在回放限制仍停在所选事件时复制证据。对象、路径及数值在释放调试器前转成独立值。</summary>
        internal Dictionary<string, object> Capture(RevTaFrameResult frame, RevTaFrameEvent selected, string objectPath, int frameHash, int frameNumber)
        {
            var shader = Fields(_eventData, ("name", "m_RealShaderName"), ("original", "m_OriginalShaderName"),
                ("pass", "m_PassName"), ("lightMode", "m_PassLightMode"), ("subShaderIndex", "m_SubShaderIndex"),
                ("passIndex", "m_ShaderPassIndex"), ("compute", "m_ComputeShaderName"), ("kernel", "m_ComputeShaderKernelName"),
                ("dispatchX", "m_ComputeShaderThreadGroupsX"), ("dispatchY", "m_ComputeShaderThreadGroupsY"),
                ("dispatchZ", "m_ComputeShaderThreadGroupsZ"));
            var target = Fields(_eventData, ("name", "m_RenderTargetName"), ("width", "m_RenderTargetWidth"),
                ("height", "m_RenderTargetHeight"), ("count", "m_RenderTargetCount"), ("backBuffer", "m_RenderTargetIsBackBuffer"),
                ("hasDepthTexture", "m_RenderTargetHasDepthTexture"));
            EnumField<GraphicsFormat>(target, "format", "m_RenderTargetFormat");
            EnumField<TextureDimension>(target, "dimension", "m_RenderTargetDimension");
            EnumField<RenderBufferLoadAction>(target, "colorLoad", "m_RenderTargetLoadAction");
            EnumField<RenderBufferStoreAction>(target, "colorStore", "m_RenderTargetStoreAction");
            EnumField<RenderBufferLoadAction>(target, "depthLoad", "m_RenderTargetDepthLoadAction");
            EnumField<RenderBufferStoreAction>(target, "depthStore", "m_RenderTargetDepthStoreAction");

            var capture = new Dictionary<string, object>
            {
                ["frame"] = frame,
                ["frameHash"] = frameHash,
                ["frameNumber"] = frameNumber,
                ["unityVersion"] = Application.unityVersion,
                ["pipeline"] = GraphicsSettings.currentRenderPipeline == null ? "Built-in" : GraphicsSettings.currentRenderPipeline.GetType().FullName,
                ["selected"] = selected,
                ["objectPath"] = objectPath,
                ["shader"] = shader,
                ["renderTarget"] = target,
                ["geometry"] = Fields(_eventData, ("drawCalls", "m_DrawCallCount"), ("vertices", "m_VertexCount"),
                    ("indices", "m_IndexCount"), ("instances", "m_InstanceCount"), ("subset", "m_MeshSubset"), ("mesh", "m_Mesh")),
                ["blend"] = Fields(Field(_eventData, "m_BlendState"), ("colorWriteMask", "m_WriteMask"),
                    ("sourceColor", "m_SrcBlend"), ("destinationColor", "m_DstBlend"), ("colorOperation", "m_BlendOp"),
                    ("sourceAlpha", "m_SrcBlendAlpha"), ("destinationAlpha", "m_DstBlendAlpha"), ("alphaOperation", "m_BlendOpAlpha")),
                ["raster"] = Fields(Field(_eventData, "m_RasterState"), ("cull", "m_CullMode"), ("depthBias", "m_DepthBias"),
                    ("slopeBias", "m_SlopeScaledDepthBias"), ("clipDepth", "m_DepthClip"), ("conservative", "m_Conservative")),
                ["depth"] = Fields(Field(_eventData, "m_DepthState"), ("write", "m_DepthWrite"), ("compare", "m_DepthFunc")),
                ["stencil"] = Fields(Field(_eventData, "m_StencilState"), ("enabled", "m_StencilEnable"),
                    ("readMask", "m_ReadMask"), ("writeMask", "m_WriteMask"), ("frontCompare", "m_StencilFuncFront"),
                    ("frontPass", "m_StencilPassOpFront"), ("frontFail", "m_StencilFailOpFront"), ("frontDepthFail", "m_StencilZFailOpFront"),
                    ("backCompare", "m_StencilFuncBack"), ("backPass", "m_StencilPassOpBack"),
                    ("backFail", "m_StencilFailOpBack"), ("backDepthFail", "m_StencilZFailOpBack")),
                ["stencilReference"] = Field(_eventData, "m_StencilRef"),
                ["bindings"] = Bindings(Field(_eventData, "m_ShaderInfo")),
                ["batchBreakCause"] = Field(_eventData, "m_BatchBreakCause")
            };
            if (selected.kind.StartsWith("Clear", StringComparison.Ordinal))
            {
                capture["clear"] = Fields(_eventData, ("red", "m_ClearColorR"), ("green", "m_ClearColorG"),
                    ("blue", "m_ClearColorB"), ("alpha", "m_ClearColorA"), ("depth", "m_ClearDepth"), ("stencil", "m_ClearStencil"));
            }

            // 先完成所选事件的数据读取；源码和 PNG 失败各自给出诊断，保留真实的帧状态。
            string shaderName = Field(_eventData, "m_RealShaderName") as string;
            Shader shaderObject = EditorUtility.InstanceIDToObject(Field(_eventData, "m_ShaderInstanceID") is int id ? id : 0) as Shader;
            capture["source"] = RevTaShaderSource.ForEvent(shaderName, shaderObject, _sourceHint, Field(_eventData, "m_SubShaderIndex") as int?,
                Field(_eventData, "m_ShaderPassIndex") as int?, Field(_eventData, "m_PassName") as string,
                Field(_eventData, "m_PassLightMode") as string);
            AppendPreview(capture);
            return capture;
        }

        /// <summary>仅读取白名单中的 Unity 字段。某个版本缺字段时省略该项，避免用默认值冒充实测。</summary>
        private static Dictionary<string, object> Fields(object source, params (string key, string field)[] fields)
        {
            var result = new Dictionary<string, object>();
            foreach (var (key, field) in fields)
            {
                object value = Field(source, field);
                if (value != null)
                {
                    result[key] = DataValue(value);
                }
            }
            return result;
        }

        /// <summary>用本版本公开枚举表示引擎的数值字段，同时保留未知枚举的原值。</summary>
        private void EnumField<T>(Dictionary<string, object> target, string key, string field) where T : Enum
        {
            if (Field(_eventData, field) is int number)
            {
                target[key] = Enum.ToObject(typeof(T), number).ToString();
            }
        }

        /// <summary>按 2022 LTS 的字段读取资源和常量。未提供的类别和空数组分别呈现。</summary>
        private Dictionary<string, object> Bindings(object info)
        {
            return new Dictionary<string, object>
            {
                ["keywords"] = Group(info, "m_Keywords"),
                ["textures"] = Group(info, "m_Textures"),
                ["floats"] = Group(info, "m_Floats"),
                ["integers"] = Group(info, "m_Ints"),
                ["vectors"] = Group(info, "m_Vectors"),
                ["matrices"] = Group(info, "m_Matrices"),
                ["buffers"] = Group(info, "m_Buffers"),
                ["constantBuffers"] = Group(info, "m_CBuffers")
            };
        }

        /// <summary>每类绑定保留总数、实际返回值及截断标记。纹理使用 Unity 返回的对象和名称。</summary>
        private Dictionary<string, object> Group(object info, string field)
        {
            Array entries = Field(info, field) as Array;
            int total = entries?.Length ?? 0;
            var values = new Dictionary<string, object>[Math.Min(total, _input.bindingLimit)];
            for (int index = 0; index < values.Length; index++)
            {
                values[index] = Fields(entries.GetValue(index), ("name", "m_Name"), ("flags", "m_Flags"),
                    ("textureName", "m_TextureName"), ("value", "m_Value"), ("global", "m_IsGlobal"), ("dynamic", "m_IsDynamic"));
            }
            return new Dictionary<string, object>
            {
                ["available"] = info != null && info.GetType().GetField(field, Native | BindingFlags.Instance) != null,
                ["total"] = total,
                ["truncated"] = values.Length < total,
                ["items"] = values
            };
        }

        /// <summary>转换 Unity 值对象，传输中保留可查的纹理信息，并把 NaN 或无穷表示成 null。</summary>
        private static object DataValue(object value)
        {
            switch (value)
            {
                case Texture texture when texture != null:
                    return new Dictionary<string, object>
                    {
                        ["name"] = texture.name,
                        ["asset"] = AssetDatabase.GetAssetPath(texture),
                        ["width"] = texture.width,
                        ["height"] = texture.height,
                        ["format"] = texture.graphicsFormat.ToString(),
                        ["dimension"] = texture.dimension.ToString()
                    };
                case Object obj:
                    return obj == null ? null : obj.name;
                case Vector4 vector:
                    return new[] { Finite(vector.x), Finite(vector.y), Finite(vector.z), Finite(vector.w) };
                case Matrix4x4 matrix:
                    var rows = new object[4][];
                    for (int row = 0; row < rows.Length; row++)
                    {
                        rows[row] = (object[])DataValue(matrix.GetRow(row));
                    }
                    return rows;
                case Enum state:
                    return state.ToString();
                case float number:
                    return Finite(number);
                default:
                    return value;
            }
        }

        /// <summary>JSON 无法表示的浮点状态不转换成零，留空供调用者检查。</summary>
        private static object Finite(float number) => float.IsNaN(number) || float.IsInfinity(number) ? (object)null : number;

        /// <summary>从已知布局读取指定字段。Unity 改变布局时由返回中的可用性和总数表明。</summary>
        private static object Field(object owner, string field) => owner?.GetType().GetField(field, Native | BindingFlags.Instance)?.GetValue(owner);

        /// <summary>取本事件真实输出的二维颜色纹理作为预览，失败时只标记预览，不替换成其它画面。</summary>
        private void AppendPreview(Dictionary<string, object> capture)
        {
            if (!_input.preview)
            {
                capture["previewStatus"] = "notRequested";
                return;
            }
            RenderTexture source = Field(_eventData, "m_RenderTargetRenderTexture") as RenderTexture;
            if (source == null || !source.IsCreated() || source.dimension != TextureDimension.Tex2D || source.graphicsFormat == GraphicsFormat.None
                || GraphicsFormatUtility.IsDepthFormat(source.graphicsFormat))
            {
                capture["previewStatus"] = "unavailable";
                capture["previewReason"] = "Unity 未提供此事件可读的二维颜色目标。仍可查看实际目标描述和管线状态。";
                return;
            }

            RenderTexture previous = RenderTexture.active;
            RenderTexture copy = null;
            Texture2D image = null;
            try
            {
                float scale = Mathf.Min(1f, PreviewAxis / (float)Math.Max(source.width, source.height));
                int width = Math.Max(1, Mathf.RoundToInt(source.width * scale));
                int height = Math.Max(1, Mathf.RoundToInt(source.height * scale));
                // 副本仅用于显示，可解析多采样并将 HDR 目标转换为 RGBA8。目标本身由 Unity 持有。
                copy = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(source, copy);
                RenderTexture.active = copy;
                image = new Texture2D(width, height, TextureFormat.RGBA32, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                byte[] png = image.EncodeToPNG();
                if (png == null || png.Length == 0 || png.Length > RevRuntimeScreenshot.MaxPngBytes)
                {
                    throw new InvalidOperationException("选中目标未能编码成有界 PNG。");
                }
                string work = RevAutomationBridge.JobDirectory(_job);
                Directory.CreateDirectory(work);
                string path = Path.Combine(work, "ta-frame-" + Guid.NewGuid().ToString("N") + ".png");
                try
                {
                    File.WriteAllBytes(path, png);
                }
                catch
                {
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                    throw;
                }
                capture["previewStatus"] = "available";
                capture["captureKind"] = "frame-event-color-preview";
                capture["path"] = path;
                capture["bytes"] = png.Length;
                capture["mimeType"] = "image/png";
                capture["width"] = width;
                capture["height"] = height;
            }
            catch (Exception error) when (error is UnityException || error is IOException || error is UnauthorizedAccessException || error is InvalidOperationException)
            {
                capture["previewStatus"] = "unavailable";
                capture["previewReason"] = error.Message;
            }
            finally
            {
                RenderTexture.active = previous;
                if (copy != null)
                {
                    RenderTexture.ReleaseTemporary(copy);
                }
                if (image != null)
                {
                    Object.DestroyImmediate(image);
                }
            }
        }
    }
}
