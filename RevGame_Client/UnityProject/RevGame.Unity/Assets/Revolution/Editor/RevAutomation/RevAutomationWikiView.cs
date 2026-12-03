#if UNITY_EDITOR
using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Revolution.Editor
{
    /// <summary>让 RevCLI 在编辑态临时选取 Wiki 的原生 Game View 画布，验证后恢复调用前的预设。</summary>
    public static class RevAutomationWikiView
    {
        /// <summary>原 Game View 预设索引，保留到退出本轮采集，横跨域重载。</summary>
        private const string PreviousSize = "Revolution.WikiView.PreviousSize";

        /// <summary>控制画布流程，缺省只读。prepare 选 1920×1080，restore 恢复原预设。</summary>
        [Serializable]
        public sealed class Input
        {
            /// <summary>read、prepare 或 restore。未提供时返回实际状态。</summary>
            [RevAutomationOptional] public string mode;
        }

        /// <summary>给调用方核对实际画布和本轮准备状态的可序列化回执。</summary>
        [Serializable]
        public sealed class Result
        {
            /// <summary>此刻实际选中画布的像素宽度。</summary>
            public int width;
            /// <summary>此刻实际选中画布的像素高度。</summary>
            public int height;
            /// <summary>为真表示已经保存原预设，需要在退出 Play 后执行 restore。</summary>
            public bool prepared;
        }

        /// <summary>在 2022.2 及以上设置原生 16:9 画布。采集后先退出 Play，再恢复原 Game View。</summary>
        [RevAutomationAction("editor.wiki-view", Description = "准备或恢复 1920×1080 原生 Game View；省略 mode 读取尺寸",
            Environment = "edit", InputType = typeof(Input), OutputType = typeof(Result))]
        public static object Configure(RevAutomationRequest request)
        {
            Input args = JsonUtility.FromJson<Input>(request.payloadJson) ?? new Input();
            string mode = string.IsNullOrEmpty(args.mode) ? "read" : args.mode;
            if (mode != "read" && mode != "prepare" && mode != "restore")
            {
                throw new ArgumentException("mode 只接受 read、prepare 或 restore");
            }
#if UNITY_2022_2_OR_NEWER
            if (mode != "read")
            {
                // 只作用于同一主 Game View；器件模拟器用自己的屏幕语义。
                if (PlayModeWindow.GetViewType() != PlayModeWindow.PlayModeViewTypes.GameView)
                {
                    throw new InvalidOperationException("请先用项目编辑器入口切到 Game View");
                }
                var type = typeof(EditorWindow).Assembly.GetType("UnityEditor.PlayModeView");
                var getter = type?.GetMethod("GetMainPlayModeView", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                var window = getter?.Invoke(null, null) as EditorWindow;
                var selectedSize = window?.GetType().GetProperty("selectedSizeIndex", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (window == null || selectedSize == null || !selectedSize.CanWrite)
                {
                    throw new InvalidOperationException("当前版本的主 Game View 预设不可保存与恢复");
                }

                int previous = SessionState.GetInt(PreviousSize, -1);
                if (mode == "prepare" && previous < 0)
                {
                    // 公开 API 会创建并选中可复用的命名预设。原选择索引保留至 restore。
                    previous = (int)selectedSize.GetValue(window);
                    SessionState.SetInt(PreviousSize, previous);
                    try
                    {
                        PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "Revolution Wiki");
                    }
                    catch
                    {
                        selectedSize.SetValue(window, previous);
                        SessionState.EraseInt(PreviousSize);
                        throw;
                    }
                }
                else if (mode == "restore" && previous >= 0)
                {
                    selectedSize.SetValue(window, previous);
                    window.Repaint();
                    SessionState.EraseInt(PreviousSize);
                }
            }
            PlayModeWindow.GetRenderingResolution(out uint width, out uint height);
            return new Result { width = (int)width, height = (int)height, prepared = SessionState.GetInt(PreviousSize, -1) >= 0 };
#else
            // 旧版仍可用普通画面采集，固定分辨率预设需要公开 PlayModeWindow 接口。
            throw new NotSupportedException("固定分辨率 Game View 预设控制需要 Unity 2022.2 或更高版本。");
#endif
        }
    }
}
#endif
