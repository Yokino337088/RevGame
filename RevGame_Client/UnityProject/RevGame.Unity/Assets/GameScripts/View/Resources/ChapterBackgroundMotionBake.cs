using RevGame.Core;
using UnityEngine;

namespace RevGame.View
{
    /// <summary>章节动效图集的制作和加载约定。尺寸与 ChapterBakedMotion.cginc 内的寻址一致。</summary>
    public static class ChapterBackgroundMotionBake
    {
        /// <summary>第一章的原画标识。原画由教程 Sprite Atlas 提供，动效图由同章材质绑定。</summary>
        public const string TutorialArtwork = "SceneBackdrop_0fc7e394";
        /// <summary>在原画逻辑名后追加的后缀，同章材质引用这张线性数据图。</summary>
        public const string Suffix = "_MotionBake";
        /// <summary>每帧有效像素宽，高频原画由另外的现有纹理提供。</summary>
        public const int FrameWidth = 256;
        /// <summary>每帧有效像素高，与正式背景的 16:9 画幅一致。</summary>
        public const int FrameHeight = 144;
        /// <summary>每边复制 4 像素，防止双线性过滤、4×4 压缩块读到相邻帧。</summary>
        public const int Padding = 4;
        /// <summary>图集从左到右存放六个时间点，再开始下一行。</summary>
        public const int Columns = 6;
        /// <summary>图集从底到顶存放四行，总共存放 24 个时间点。</summary>
        public const int Rows = 4;
        /// <summary>原 Shader 固定预览时钟从第 8 秒开始取样。</summary>
        public const float SourceStart = 8f;
        /// <summary>每 6 秒循环一次，材质仍按其制作时速度解算原特效。</summary>
        public const float LoopSeconds = 6f;
        /// <summary>材质持有图集引用，与章节原画和 Shader 进入同一个资源包。</summary>
        private static readonly int AtlasId = Shader.PropertyToID("_MotionBake");
        /// <summary>只写到世界渲染器的属性块。共享材质默认使用原 Shader 路径。</summary>
        public static readonly int EnabledId = Shader.PropertyToID("_MotionBakeEnabled");

        /// <summary>只认已经绑定且尺寸符合合同的图集。旧版材质、默认黑图或缺失资源都返回空。</summary>
        public static Texture2D GetAtlas(Material material)
        {
            if (material == null || !material.HasProperty(AtlasId))
            {
                return null;
            }
            var atlas = material.GetTexture(AtlasId) as Texture2D;
            return atlas != null && atlas.width == Columns * (FrameWidth + 2 * Padding)
                && atlas.height == Rows * (FrameHeight + 2 * Padding) && atlas.mipmapCount == 1 ? atlas : null;
        }

        /// <summary>场景入场时为真正的 Player 选择光场图集。先验目标格式，再确认设备能按压缩格式采样。</summary>
        public static bool ShouldUseInWorld(RuntimePlatform platform, GameBattleDeviceTier tier, Texture2D atlas)
        {
            if (atlas == null)
            {
                return false;
            }

            TextureFormat format = atlas.format;
            bool dxt = format == TextureFormat.DXT1 || format == TextureFormat.DXT5;
            bool etc2 = format == TextureFormat.ETC2_RGB || format == TextureFormat.ETC2_RGBA8;
            // 浏览器缺压缩扩展时，Unity 可能将图集展开。它仍是有效资产，但走原 Shader 更符合纹理读取预算。
            bool formatMatchesPlatform = platform switch
            {
                RuntimePlatform.WindowsPlayer => format == TextureFormat.BC7 || dxt,
                RuntimePlatform.WebGLPlayer => dxt || etc2,
                RuntimePlatform.Android => tier == GameBattleDeviceTier.Economy && etc2,
                _ => false
            };
            return formatMatchesPlatform && SystemInfo.SupportsTextureFormat(format);
        }
    }
}
