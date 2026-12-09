using System;
using System.Collections.Generic;
using System.IO;
using Revolution.Editor;
using UnityEditor;
using UnityEngine;

namespace RevGame.Editor
{
    /// <summary>编辑态局部更新加载面板，转发到场景装配配方并返回真实保存回执。</summary>
    public static class GameLoadingUiAutomation
    {
        /// <summary>选择 3840×2160 的原生 Game View。调用方先用 editor.wiki-view 保存原选项，验收后按同一入口恢复。</summary>
        [RevAutomationAction("game.background-quality.4k-view", Environment = "edit", Keys = new string[0], Description = "选择 3840×2160 游戏画布供大厅与转场验收")]
        public static object Select4kView(RevAutomationRequest request)
        {
            PlayModeWindow.SetCustomRenderingResolution(3840, 2160, "RevGame 4K");
            PlayModeWindow.GetRenderingResolution(out uint width, out uint height);
            return new Dictionary<string, object> { ["width"] = width, ["height"] = height };
        }

        /// <summary>把下一张真实 Game View 写入本机 Temp，避开 MCP 内联 PNG 的大小上限。回执中的路径在帧末写入。</summary>
        [RevAutomationAction("game.background-quality.capture", Environment = "play", Keys = new string[0], Description = "将下一帧原生大画幅截图写入本机 Temp")]
        public static object CaptureNativeFrame(RevAutomationRequest request)
        {
            const string folder = "Temp/RevGameBackgroundQuality";
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".png");
            ScreenCapture.CaptureScreenshot(path);
            return new Dictionary<string, object>
            {
                ["path"] = Path.GetFullPath(path),
                ["width"] = Screen.width,
                ["height"] = Screen.height
            };
        }

        /// <summary>装配新资源并写回 LoadingPanel。缺少素材或保存失败时返回配方的错误。</summary>
        [RevAutomationAction("game.loading.progress-art", Environment = "edit", Keys = new string[0], Description = "更新正式加载面板进度条")]
        public static object UpdateProgressArt(RevAutomationRequest request)
        {
            return RunRecipe("UpdateLoadingProgress");
        }

        /// <summary>装配和保存新版背景，保留原漩涡和进度 UI。</summary>
        [RevAutomationAction("game.loading.backdrop-art", Environment = "edit", Keys = new string[0], Description = "更新正式加载面板背景")]
        public static object UpdateBackdropArt(RevAutomationRequest request)
        {
            return RunRecipe("UpdateLoadingBackdrop");
        }

        /// <summary>按正式大厅配方重导原画和遮罩。仅处理三张现有资源。</summary>
        [RevAutomationAction("game.background-quality.import-lobby", Environment = "edit", Keys = new string[0], Description = "配置大厅原画与罩图的 Windows 和 WebGL 原像素导入")]
        public static object ImportLobbyArtwork(RevAutomationRequest request)
        {
            return new Result { text = GameLobbyArtBuild.ConfigureOriginalTextures() };
        }

        /// <summary>调用本类固定登记的场景配方并转交异常，回执只在保存成功后返回。</summary>
        private static Result RunRecipe(string method)
        {
            Type type = Type.GetType("RevGame.Editor.GameSceneBuild, Assembly-CSharp-Editor", true);
            try
            {
                return new Result { text = (string)type.GetMethod(method).Invoke(null, null) };
            }
            catch (System.Reflection.TargetInvocationException error)
            {
                throw new InvalidOperationException(error.InnerException?.Message ?? error.Message, error.InnerException ?? error);
            }
        }

        /// <summary>一次实际保存的结果。</summary>
        [Serializable]
        private sealed class Result
        {
            /// <summary>本次更新的加载面板配置。</summary>
            public string text;
        }
    }
}
