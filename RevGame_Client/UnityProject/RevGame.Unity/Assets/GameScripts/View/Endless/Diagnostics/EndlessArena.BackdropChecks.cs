#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System.Collections.Generic;
using RevGame.View;
using UnityEngine;

namespace RevGame.Endless
{
    /// <summary>只读观察竞技场已经挂载的着色器、线性光场和实际相机保护区。</summary>
    public sealed partial class EndlessArena
    {
        /// <summary>读取实际背景、换景前景、棋盘统一进度和相机保护区。目标编号依次对应麦田、荒野和浅海。</summary>
        internal Dictionary<string, object> BackdropForCheck()
        {
            Material material = backgroundRenderer?.sharedMaterial;
            Texture2D bake = ChapterBackgroundMotionBake.GetAtlas(material, endless: true);
            // 仅在 GM 查询时逐个核对实例，防止同名贴图被装载多份。内存按共享对象计一次。
            bool shared = bake != null && landscapes?.Length == 3;
            for (int i = 0; shared && i < landscapes.Length; ++i)
            {
                shared = ChapterBackgroundMotionBake.GetAtlas(landscapes[i], endless: true) == bake;
            }
            Material gridMaterial = gridRenderer.sharedMaterial;
            Vector4 board = _backgroundProperties?.GetVector(BackgroundBoardId) ?? Vector4.zero;
            bool baked = bake != null && material.GetFloat(ChapterBackgroundMotionBake.EnabledId) > .5f;
            Vector4 grid = _gridProperties?.GetVector(PassageId) ?? Vector4.zero;
            return new Dictionary<string, object>
            {
                ["bossKills"] = _landKills,
                ["land"] = material != null && material.HasProperty("_Landscape") ? material.GetFloat("_Landscape") : -1f,
                ["stage"] = _landStage,
                ["crossing"] = CrossingActive,
                ["curtain"] = _curtain != null && _curtain.isActiveAndEnabled,
                // 预制体首次取用时贴图槽可能是 Unity 的空引用占位对象，必须走引擎的判空。
                ["crest"] = _curtain != null && _curtain.texture != null ? _curtain.texture.name : "",
                ["gridTiles"] = gridMaterial.HasProperty("_Tiles") ? gridMaterial.GetTexture("_Tiles")?.name ?? "" : "",
                ["gridShader"] = gridMaterial.shader.name,
                ["gridFrom"] = grid.x, ["gridTo"] = grid.y, ["cover"] = grid.z, ["reveal"] = grid.w,
#if UNITY_EDITOR
                ["captureDirectory"] = _landCaptureDirectory,
                ["captureFrames"] = _landFrame,
                ["capturing"] = _captureLand,
#endif
                ["shader"] = material?.shader.name ?? "",
                ["art"] = material != null && material.HasProperty("_ChapterTex") ? material.GetTexture("_ChapterTex")?.name ?? "" : "",
                ["mask"] = material != null && material.HasProperty("_MotionMask") ? material.GetTexture("_MotionMask")?.name ?? "" : "",
                ["baked"] = baked,
                ["atlas"] = bake != null ? bake.name : "",
                ["sharedAtlas"] = shared,
                ["atlasRuntimeBytes"] = bake != null ? UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(bake) : 0L,
                ["format"] = bake != null ? bake.format.ToString() : "",
                ["width"] = bake != null ? bake.width : 0,
                ["height"] = bake != null ? bake.height : 0,
                ["effectSeconds"] = _backgroundProperties?.GetFloat(BackgroundTimeId) ?? 0f,
                ["boardRect"] = new[] { board.x, board.y, board.z, board.w },
                ["cameraShakeOffsetX"] = _shakeOffset,
                ["cameraFrames"] = _arenaCameraFrames,
                ["layoutBuilds"] = _arenaLayoutBuilds
            };
        }

#if UNITY_EDITOR
        /// <summary>隔离取景期间按画面帧推进动作，不改玩家存档或全局时钟。</summary>
        private bool _captureLand;
        /// <summary>仅写仓库的忽略目录。每次取景独立分配路径，避免覆盖上次画面。</summary>
        private string _landCaptureDirectory;
        /// <summary>已提交的帧数，含开场与揭幕后首帧。编码器须核对实际落盘文件。</summary>
        private int _landFrame;

        /// <summary>在隔离局走真实领奖入口，连拍下一次换景，正式局和未完成的转场拒绝重复操作。</summary>
        internal object CaptureNextLandscape(EndlessService service)
        {
            if (!_active || !Ready || !service.Isolated || service.Run == null || !service.CanArrange() ||
                LandscapePending(service.Run) || _captureLand || _landRunner == null || _curtain == null ||
                Revolution.RevServices.GetRequired<RevGame.Flow.GameFlow>().IsGameplayBlocked)
            {
                throw new System.InvalidOperationException("请先进入已就绪的隔离无尽局，等上一轮演出结束");
            }
            // 与 EndlessVisualCapture 共用编辑器工程的相对工作目录，采帧保存在仓库忽略目录。
            _landCaptureDirectory = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                "../../../.codex/work/endless-lands", "shots-" + System.Guid.NewGuid().ToString("N")));
            System.IO.Directory.CreateDirectory(_landCaptureDirectory);
            _landFrame = 0;
            _captureLand = service.DebugBossReward();
            return new Dictionary<string, object>
            {
                ["directory"] = _landCaptureDirectory, ["accepted"] = _captureLand, ["bossKills"] = service.Run.bossKills
            };
        }

        /// <summary>帧末采集含 HUD 的真实画面，每个演出采样步为 1/30 秒。输出故障只终止取景。</summary>
        private void CaptureLandFrame()
        {
            if (!_captureLand)
            {
                return;
            }
            try
            {
                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(_landCaptureDirectory, $"frame_{_landFrame:D3}.png"));
                ++_landFrame;
                _captureLand = CrossingActive && _landFrame < 100;
            }
            catch (System.Exception error)
            {
                _captureLand = false;
                Revolution.RevLog.Exception(error, "无尽换景取景失败", "RevGame");
            }
        }
#endif
    }
}
#endif
