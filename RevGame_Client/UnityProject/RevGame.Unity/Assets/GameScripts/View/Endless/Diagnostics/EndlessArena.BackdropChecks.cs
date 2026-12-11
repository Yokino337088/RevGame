#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System.Collections.Generic;
using RevGame.View;
using UnityEngine;

namespace RevGame.Endless
{
    /// <summary>只读观察竞技场已经挂载的着色器、线性光场和实际相机保护区。</summary>
    public sealed partial class EndlessArena
    {
        /// <summary>读取已绑定的背景、实际镜头横向抖动偏移、保护区及重算次数，供震屏开关和多画幅验收。</summary>
        internal Dictionary<string, object> BackdropForCheck()
        {
            Material material = backgroundRenderer?.sharedMaterial;
            Texture2D bake = ChapterBackgroundMotionBake.GetAtlas(material);
            Vector4 board = _backgroundProperties?.GetVector(BackgroundBoardId) ?? Vector4.zero;
            bool baked = bake != null && material.GetFloat(ChapterBackgroundMotionBake.EnabledId) > .5f;
            return new Dictionary<string, object>
            {
                ["shader"] = material?.shader.name ?? "",
                ["art"] = material != null && material.HasProperty("_ChapterTex") ? material.GetTexture("_ChapterTex")?.name ?? "" : "",
                ["mask"] = material != null && material.HasProperty("_MotionMask") ? material.GetTexture("_MotionMask")?.name ?? "" : "",
                ["baked"] = baked,
                ["atlas"] = bake != null ? bake.name : "",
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
    }
}
#endif
