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
