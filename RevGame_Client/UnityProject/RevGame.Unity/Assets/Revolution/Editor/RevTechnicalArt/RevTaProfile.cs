// ============================================================
// RevTaProfile.cs —— 指定 Shader Pass 的 GPU 计时
//
// 【为什么】离屏提交很快不代表 GPU 算得快。用显卡时间戳围住绘制，再读取真实绘制时间。
// ============================================================
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Revolution.Editor
{
    /// <summary>给同一离屏负载设置预热、样本数及可选的对照素材。</summary>
    [Serializable]
    public sealed class RevTaProfileInput : RevTaRenderInput
    {
        /// <summary>GPU 样本数。每次离屏提交只为一个素材采一对时间戳。</summary>
        [RevAutomationOptional] public int samples = 24;

        /// <summary>开始保留样本前的预热帧数。</summary>
        [RevAutomationOptional] public int warmup = 8;

        /// <summary>一个 GPU 标记内提交的同 Pass 绘制次数，默认一次，范围 1..32。</summary>
        [RevAutomationOptional] public int draws = 1;

        /// <summary>可选的第二个材质或 Shader。与 A 共用尺寸、时间和可选的输入贴图。</summary>
        [RevAutomationOptional] public string compareSource;

        /// <summary>第二个素材的 Pass 编号，默认零。</summary>
        [RevAutomationOptional] public int comparePass;
    }

    /// <summary>一条素材在实测 GPU 标记处的统计。没有有效样本时不消费耗时数字。</summary>
    [Serializable]
    public sealed class RevTaGpuStats
    {
        /// <summary>被计时的材质或 Shader 路径。</summary>
        public string source;

        /// <summary>被计时的具体 Pass，从零计数。</summary>
        public int pass;

        /// <summary>获得的有效 GPU 样本数。</summary>
        public int samples;

        /// <summary>单次标记的 GPU 中位耗时，以毫秒计。标记可含多次绘制。</summary>
        public double medianMs;

        /// <summary>最近秩第 95 百分位 GPU 标记耗时，单位毫秒。</summary>
        public double p95Ms;
    }

    /// <summary>保留测量环境、GPU 样本数及读数可用性，供窗口和自动化判断比较证据。</summary>
    [Serializable]
    public sealed class RevTaProfileResult
    {
        /// <summary>达到请求样本数时为真。为假时不从耗时推算收益。</summary>
        public bool available;

        /// <summary>结果可用性说明。无原生计时支持或样本不足时包含实际原因。</summary>
        public string message;

        /// <summary>编辑器本次使用的图形 API。</summary>
        public string graphicsApi;

        /// <summary>当前实际渲染设备名称。</summary>
        public string device;

        /// <summary>GPU 操作的计时来源标识。</summary>
        public string clock = "D3D11 GPU timestamps";

        /// <summary>两组提交一致的目标宽度。</summary>
        public int width;

        /// <summary>两组提交一致的目标高度。</summary>
        public int height;

        /// <summary>每个标记内的绘制数。</summary>
        public int draws;

        /// <summary>第一组结果。</summary>
        public RevTaGpuStats a;

        /// <summary>提供 compareSource 时才包含第二组结果。</summary>
        public RevTaGpuStats b;
    }

    /// <summary>在编辑器跨帧采集 D3D11 GPU 时间戳。拥有离屏靶及当前一次原生查询，停止时全部收回。</summary>
    internal sealed class RevTaProfile : RevAutomationOperation
    {
        /// <summary>同一编辑器中的人工窗口和 MCP 共享渲染线程，只运行一次计时操作。</summary>
        private static RevTaProfile _owner;

        /// <summary>帧调试与 GPU 计时共享本机渲染过程，帧调试开始前查询是否有计时占用。</summary>
        internal static bool IsMeasuring => _owner != null;

        /// <summary>本轮固定的样本计数、分辨率和时间。</summary>
        private readonly RevTaProfileInput _input;

        /// <summary>向调用者交付的环境与采样结果。</summary>
        private readonly RevTaProfileResult _report;

        /// <summary>原生渲染线程的回调；非 DX11 环境保持为空。</summary>
        private readonly IntPtr _callback;

        /// <summary>第一组渲染目标和原始样本。</summary>
        private Lane _a;

        /// <summary>有对照素材时由同一操作创建并回收第二组目标和样本。</summary>
        private Lane _b;

        /// <summary>当前提交的是哪一组的着色器。</summary>
        private Lane _pending;

        /// <summary>正在渲染或等待读回的原生查询工单，零表示当前无查询。</summary>
        private int _ticket;

        /// <summary>已发出的对照轮次，按 A-B-B-A 交替提交。</summary>
        private int _turn;

        /// <summary>所有结果的实际截止时间，设备暂停时仍会交回所有资源。</summary>
        private double _deadline;

        /// <summary>是否已归还操作所有权，允许在超时和域重载等多处收尾。</summary>
        private bool _disposed;

        /// <summary>先检查图形 API，再创建本轮离屏靶。资源创建中途失败也会清理。</summary>
        internal RevTaProfile(RevTaProfileInput input)
        {
            if (input.samples < 5 || input.samples > 120 || input.warmup < 3 || input.warmup > 60 || input.draws < 1 || input.draws > 32)
            {
                throw new ArgumentException("samples 为 5..120，warmup 为 3..60，draws 为 1..32。");
            }
            if (_owner != null || FrameDebugger.enabled)
            {
                throw new InvalidOperationException("已有 GPU 计时或帧调试会话，请等它结束。");
            }

            _input = input;
            _report = new RevTaProfileResult
            {
                graphicsApi = SystemInfo.graphicsDeviceType.ToString(), device = SystemInfo.graphicsDeviceName,
                width = input.width, height = input.height, draws = input.draws
            };
            Result = _report;
            if (!RevTaGpuNative.TryOpen(out _callback, out string reason))
            {
                _report.message = reason;
                return;
            }

            _owner = this;
            try
            {
                _a = new Lane(input);
                if (!string.IsNullOrWhiteSpace(input.compareSource))
                {
                    var other = new RevTaRenderInput
                    {
                        source = input.compareSource, pass = input.comparePass, width = input.width, height = input.height,
                        linear = input.linear, inputTexture = input.inputTexture, textureProperty = input.textureProperty,
                        timeProperty = input.timeProperty, time = input.time
                    };
                    _b = new Lane(other);
                }
                _deadline = EditorApplication.timeSinceStartup + 45;
                AssemblyReloadEvents.beforeAssemblyReload += Dispose;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>持续提交和非阻塞读回，只收下有效 GPU 时间戳。对照轮换顺序，减少固定先后偏差。</summary>
        public override bool Tick()
        {
            if (_a == null)
            {
                return true;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode || FrameDebugger.enabled)
            {
                throw new InvalidOperationException("编辑器已改变渲染环境，结束本轮计时。");
            }
            if (_ticket != 0)
            {
                int status = RevTaGpuNative.RevTaGpuRead(_ticket, out double ms);
                if (status == 0)
                {
                    if (EditorApplication.timeSinceStartup < _deadline)
                    {
                        RevTaGpuNative.Poll(_callback, _ticket);
                        return false;
                    }
                    return Finish(false, "等待 GPU 时间戳超时。");
                }

                CloseTicket();
                if (status == -1)
                {
                    return Finish(false, "D3D11 驱动未能返回有效的 GPU 查询。");
                }
                if (status > 0)
                {
                    _pending.Accept(ms, _input.warmup);
                }
            }

            bool aDone = _a.Values.Count == _input.samples;
            bool bDone = _b == null || _b.Values.Count == _input.samples;
            if (aDone && bDone)
            {
                return Finish(true, "已取得 GPU 时间戳样本。P50 与 P95 覆盖同一个离屏绘制批次。");
            }
            if (EditorApplication.timeSinceStartup >= _deadline)
            {
                return Finish(false, "有效 GPU 时间戳数量不足，可能受驱动节能切换或其它 GPU 工作影响。");
            }

            int position = _turn++ % 4;
            bool preferA = position == 0 || position == 3;
            _pending = bDone || (preferA && !aDone) ? _a : _b;
            _ticket = RevTaGpuNative.RevTaGpuCreate(_pending.Texture);
            if (_ticket == 0)
            {
                return Finish(false, "无法创建原生图形计时查询。");
            }

            // 同一命令内的两个回调夹住这一组 DrawMesh。读回、清屏和窗口刷新不在计时范围内。
            _pending.Draw(_input.draws, _callback, _ticket);
            return false;
        }

        /// <summary>交付已取得的样本数，只有达到请求数时才将这批数据标为可比较。</summary>
        private bool Finish(bool available, string message)
        {
            _report.available = available;
            _report.a = _a.Stats();
            _report.b = _b?.Stats();
            _report.message = message;
            return true;
        }

        /// <summary>收回待处理 GPU 工单。已发出的原生回调只持整数，不依赖此托管对象。</summary>
        private void CloseTicket()
        {
            if (_ticket != 0)
            {
                RevTaGpuNative.RevTaGpuClose(_ticket);
                _ticket = 0;
            }
        }

        /// <summary>完成、超时、异常和域重载都回收本次原生查询、离屏目标和所有权。</summary>
        public override void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
            try
            {
                CloseTicket();
                _a?.Dispose();
                _b?.Dispose();
            }
            finally
            {
                if (_owner == this)
                {
                    _owner = null;
                }
            }
        }

        /// <summary>拥有单个素材的实际离屏目标、预热记录和 GPU 样本。</summary>
        private sealed class Lane : IDisposable
        {
            /// <summary>素材路径、Pass 和本轮固定的时间。</summary>
            private readonly RevTaRenderInput _settings;

            /// <summary>此素材专用的离屏渲染对象。</summary>
            private readonly RevTaRender _surface;

            /// <summary>已经预热且确认有效的样本数量。</summary>
            private int _warmed;

            /// <summary>交给原生时间戳注册的纹理指针，在本组渲染器销毁前有效。</summary>
            internal readonly IntPtr Texture;

            /// <summary>只保存预热之后通过频率有效性检查的 GPU 毫秒数。</summary>
            internal readonly List<double> Values = new List<double>();

            /// <summary>创建真实离屏目标，并保存 D3D11 纹理对应的设备入口。</summary>
            internal Lane(RevTaRenderInput settings)
            {
                _settings = settings;
                _surface = new RevTaRender(settings);
                Texture = _surface.NativeTexture();
            }

            /// <summary>在计时查询前后提交指定次数的同一份着色器绘制。</summary>
            internal void Draw(int draws, IntPtr callback, int ticket) => _surface.Draw(_settings.time, draws, callback, ticket);

            /// <summary>已通过驱动校验的样本先用来预热，再保留供统计计算。</summary>
            internal void Accept(double ms, int warmup)
            {
                if (_warmed < warmup)
                {
                    _warmed++;
                }
                else
                {
                    Values.Add(ms);
                }
            }

            /// <summary>对保留样本排序并计算中位数及最近秩 P95。</summary>
            internal RevTaGpuStats Stats()
            {
                Values.Sort();
                var stats = new RevTaGpuStats { source = _settings.source, pass = _settings.pass, samples = Values.Count };
                if (Values.Count > 0)
                {
                    int midpoint = Values.Count / 2;
                    stats.medianMs = (Values[midpoint] + Values[(Values.Count - 1) / 2]) * .5;
                    stats.p95Ms = Values[(int)Math.Ceiling(Values.Count * .95) - 1];
                }
                return stats;
            }

            /// <summary>归还此素材的独立离屏渲染器。</summary>
            public void Dispose() => _surface.Dispose();
        }
    }
}
