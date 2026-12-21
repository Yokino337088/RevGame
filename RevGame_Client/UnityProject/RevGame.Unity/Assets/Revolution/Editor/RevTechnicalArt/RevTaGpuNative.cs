// ============================================================
// RevTaGpuNative.cs —— 编辑器 D3D11 GPU 时间戳接线
//
// 【为什么】编辑态 Profiler Recorder 未必回传标记。原生插件只在 Unity 的实际渲染线程上插入时间戳。
// ============================================================
using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace Revolution.Editor
{
    /// <summary>复用技术美术工具的原生查询，提供按实际场景渲染器分组的独立批次测量。</summary>
    internal sealed class RevEditorBatchTimer : RevGpuBatchTimer
    {
        /// <summary>插件的渲染线程回调。</summary>
        private IntPtr _callback;
        /// <summary>零表示没有等待中的工单。</summary>
        private int _ticket;
        /// <summary>单次查询的最长等待期限。</summary>
        private double _deadline;

        /// <summary>编辑器加载时注册工厂，无需玩家包依赖原生插件。</summary>
        [UnityEditor.InitializeOnLoadMethod]
        private static void Install()
        {
            Create = () => new RevEditorBatchTimer();
            CompileTrial = CompileForProbe;
            CreateGlyphMask = BuildGlyphMask;
        }

        /// <summary>在独立线性图集中烘焙字形覆盖。输入顶点由宿主给出归一化图集位置，不改变正式字体或场景。</summary>
        private static Shader BuildGlyphMask()
        {
            const string source = @"Shader ""Hidden/Revolution/GlyphProbe"" {
                Properties { _MainTex (""Font"", 2D) = ""white"" {} }
                SubShader { Pass {
                    ZTest Always ZWrite Off Cull Off Blend One OneMinusSrcAlpha
                    CGPROGRAM
                    #pragma vertex vert
                    #pragma fragment frag
                    #include ""UnityCG.cginc""
                    sampler2D _MainTex;
                    struct Input { float4 vertex:POSITION; float2 uv:TEXCOORD0; };
                    struct Output { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; };
                    Output vert(Input v)
                    {
                        Output o;
                        o.vertex = float4(v.vertex.xy * 2 - 1, 0, 1);
                        #if UNITY_UV_STARTS_AT_TOP
                        o.vertex.y = -o.vertex.y;
                        #endif
                        o.uv = v.uv;
                        return o;
                    }
                    float4 frag(Output i) : SV_Target
                    {
                        float a = tex2Dlod(_MainTex, float4(i.uv,0,0)).a;
                        return a.xxxx;
                    }
                    ENDCG
                } }
            }";
            var shader = UnityEditor.ShaderUtil.CreateShaderAsset(source, false);
            if (shader == null || !shader.isSupported || UnityEditor.ShaderUtil.ShaderHasError(shader))
            {
                if (shader != null)
                {
                    UnityEngine.Object.Destroy(shader);
                }
                throw new InvalidOperationException("字形覆盖着色器不可用");
            }
            shader.hideFlags = HideFlags.HideAndDontSave;
            return shader;
        }

        /// <summary>只允许读取项目内已导入的着色器。变体在内存同步编译，不覆盖正式资产或映射。</summary>
        private static Shader CompileForProbe(string path, Func<string, string> transform)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal) || path.Contains("..") ||
                UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(path) == null)
            {
                throw new ArgumentException("请指定项目内已导入的 Shader");
            }
            string source = System.IO.File.ReadAllText(path);
            string trial = transform(source);
            if (string.IsNullOrWhiteSpace(trial) || trial == source)
            {
                throw new InvalidOperationException("未生成有效对照变体");
            }
            Shader shader = UnityEditor.ShaderUtil.CreateShaderAsset(trial, false);
            if (shader == null || !shader.isSupported || UnityEditor.ShaderUtil.ShaderHasError(shader))
            {
                if (shader != null)
                {
                    UnityEngine.Object.Destroy(shader);
                }
                throw new InvalidOperationException("离屏对照 Shader 编译失败，请检查控制台");
            }
            shader.hideFlags = HideFlags.HideAndDontSave;
            return shader;
        }

        /// <summary>正在观察的相机，跨帧读回前先移除事件，避免重复提交。</summary>
        private Camera _camera;
        /// <summary>相机前段时间戳。</summary>
        private CommandBuffer _begin;
        /// <summary>相机后段时间戳。</summary>
        private CommandBuffer _end;

        /// <summary>为原相机或离屏批次创建一张独立工单。</summary>
        private void Open(RenderTexture target)
        {
            if (_ticket != 0 || target == null)
            {
                throw new InvalidOperationException("已有待处理查询或绘制输入无效");
            }
            if (!RevTaGpuNative.TryOpen(out _callback, out string reason))
            {
                throw new InvalidOperationException(reason);
            }
            _ticket = RevTaGpuNative.RevTaGpuCreate(target.GetNativeTexturePtr());
            if (_ticket <= 0)
            {
                _ticket = 0;
                throw new InvalidOperationException("时间戳工单创建失败");
            }
            _deadline = Time.realtimeSinceStartupAsDouble + 5;
        }

        /// <summary>仅供内置前向相机。下一帧第一次轮询或取消时解除挂点。</summary>
        public override void ObserveCamera(Camera camera, RenderTexture anchor)
        {
            if (camera == null || camera.actualRenderingPath != RenderingPath.Forward || GraphicsSettings.currentRenderPipeline != null)
            {
                throw new InvalidOperationException("场内计时需要内置前向相机");
            }
            Open(anchor);
            _camera = camera;
            _begin = new CommandBuffer { name = "战斗相机计时开始" };
            _end = new CommandBuffer { name = "战斗相机计时结束" };
            _begin.IssuePluginEvent(_callback, RevTaGpuNative.BeginId(_ticket));
            _end.IssuePluginEvent(_callback, RevTaGpuNative.EndId(_ticket));
            camera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, _begin);
            camera.AddCommandBuffer(CameraEvent.AfterEverything, _end);
        }

        /// <summary>只解除本次申请的命令，保留相机上已有的其他渲染工作。</summary>
        private void Detach()
        {
            if (_camera != null && _begin != null)
            {
                _camera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, _begin);
            }
            if (_camera != null && _end != null)
            {
                _camera.RemoveCommandBuffer(CameraEvent.AfterEverything, _end);
            }
            _begin?.Release();
            _end?.Release();
            _begin = _end = null;
            _camera = null;
        }

        /// <summary>调用者已设置好目标和矩阵，仅给绘制部分插入时间戳。</summary>
        public override void Submit(RenderTexture target, CommandBuffer commands, Action draw)
        {
            if (commands == null || draw == null)
            {
                throw new ArgumentException("缺少绘制输入");
            }
            Open(target);
            commands.IssuePluginEvent(_callback, RevTaGpuNative.BeginId(_ticket));
            draw();
            commands.IssuePluginEvent(_callback, RevTaGpuNative.EndId(_ticket));
            Graphics.ExecuteCommandBuffer(commands);
        }

        /// <summary>等待 GPU 完成，拒绝无效频率、空读数或超时。</summary>
        public override bool Read(out double milliseconds)
        {
            if (_ticket == 0)
            {
                throw new InvalidOperationException("没有待处理查询");
            }
            Detach();
            int status = RevTaGpuNative.RevTaGpuRead(_ticket, out milliseconds);
            if (status == 0 && Time.realtimeSinceStartupAsDouble < _deadline)
            {
                RevTaGpuNative.Poll(_callback, _ticket);
                return false;
            }
            Dispose();
            if (status <= 0 || !(milliseconds > 0) || double.IsInfinity(milliseconds))
            {
                throw new InvalidOperationException("GPU 时间戳无效或超时，状态 " + status);
            }
            return true;
        }

        /// <summary>可以反复释放，原生端按已发出的渲染事件收尾。</summary>
        public override void Dispose()
        {
            Detach();
            if (_ticket > 0)
            {
                RevTaGpuNative.RevTaGpuClose(_ticket);
                _ticket = 0;
            }
        }
    }

    /// <summary>限制原生 D3D11 计时入口到 Windows x64 编辑器，不向 Player 编入此程序集。</summary>
    internal static class RevTaGpuNative
    {
        /// <summary>Unity 编辑器插件的文件名，不含系统扩展名。</summary>
        private const string Library = "RevolutionTaGpuD3D11";

        /// <summary>返回原生渲染线程回调地址，托管代码不在该线程执行。</summary>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr RevTaGpuRenderEvent();

        /// <summary>从本次真实离屏靶获取独立的原生计时工单。</summary>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int RevTaGpuCreate(IntPtr texture);

        /// <summary>读取终态以及 GPU 时间，等待阶段返回零，失效样本返回负值。</summary>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int RevTaGpuRead(int id, out double milliseconds);

        /// <summary>释放工单或安排原生已打开的查询在结束事件处归还。</summary>
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void RevTaGpuClose(int id);

        /// <summary>在支持的编辑器获取真实回调，给其它环境返回可显示的原因。</summary>
        internal static bool TryOpen(out IntPtr callback, out string reason)
        {
            callback = IntPtr.Zero;
            if (Application.platform != RuntimePlatform.WindowsEditor || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 ||
                RuntimeInformation.ProcessArchitecture != Architecture.X64)
            {
                reason = "当前 GPU 计时支持 Windows x64 编辑器的 Direct3D11。其它目标可用目标机 GPU Profiler。";
                return false;
            }
            try
            {
                callback = RevTaGpuRenderEvent();
            }
            catch (Exception error) when (error is DllNotFoundException || error is EntryPointNotFoundException || error is BadImageFormatException)
            {
                reason = "无法加载 Revolution 的 D3D11 时间戳组件；请确认编辑器插件已安装，并重启 Unity。";
                return false;
            }
            reason = callback == IntPtr.Zero ? "D3D11 插件未提供渲染回调。" : "";
            return callback != IntPtr.Zero;
        }

        /// <summary>同一工单的起点事件，必须位于实际 DrawMesh 之前。</summary>
        internal static int BeginId(int ticket) => ticket * 4;

        /// <summary>同一工单的终点事件，紧跟本批 DrawMesh。</summary>
        internal static int EndId(int ticket) => ticket * 4 + 1;

        /// <summary>请求渲染线程非阻塞读取本 GPU 样本，返回值从后续 Editor update 消费。</summary>
        internal static void Poll(IntPtr callback, int ticket) => GL.IssuePluginEvent(callback, ticket * 4 + 2);
    }
}
