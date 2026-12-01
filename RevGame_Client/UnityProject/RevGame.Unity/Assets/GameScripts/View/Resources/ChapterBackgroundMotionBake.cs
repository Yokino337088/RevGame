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
        /// <summary>网页色差图保留线性字节，在导入时色差图缩到此宽度以控制驻留与缓存压力。</summary>
        public const int WebDeltaWidth = 1024;
        /// <summary>材质持有图集引用，与章节原画和 Shader 进入同一个资源包。</summary>
        private static readonly int AtlasId = Shader.PropertyToID("_MotionBake");
        /// <summary>只写到世界渲染器的属性块。共享材质默认使用原 Shader 路径。</summary>
        public static readonly int EnabledId = Shader.PropertyToID("_MotionBakeEnabled");

        /// <summary>第 4、6 章存有符号颜色差。其他章存光场、波形或光照参数。</summary>
        public static bool UsesSignedColorDelta(int chapter)
        {
            return chapter == 4 || chapter == 6;
        }

        /// <summary>图集按比例缩小时仍使用同一套归一化坐标。网页色差图留出一像素高度舍入余量。</summary>
        public static bool IsAtlasLayout(Texture2D atlas)
        {
            if (atlas == null || atlas.mipmapCount != 1)
            {
                return false;
            }

            int width = Columns * (FrameWidth + 2 * Padding);
            int height = Rows * (FrameHeight + 2 * Padding);
            return (atlas.width == width && atlas.height == height) || IsWebDeltaLayout(atlas, width, height);
        }

        /// <summary>网页色差图用逐通道线性字节保留细小颜色变化。完整尺寸的源图按比例导入。</summary>
        private static bool IsWebDeltaLayout(Texture2D atlas, int sourceWidth, int sourceHeight)
        {
            return atlas.format == TextureFormat.RGBA32 && atlas.width == WebDeltaWidth
                && Mathf.Abs(atlas.height * sourceWidth - sourceHeight * WebDeltaWidth) <= sourceWidth;
        }

        /// <summary>只认已经绑定且尺寸符合合同的图集。旧版材质、默认黑图或缺失资源都返回空。</summary>
        public static Texture2D GetAtlas(Material material)
        {
            if (material == null || !material.HasProperty(AtlasId))
            {
                return null;
            }
            var atlas = material.GetTexture(AtlasId) as Texture2D;
            return IsAtlasLayout(atlas) ? atlas : null;
        }

        /// <summary>场景入场时选择图集路径。网页色差使用专用线性图，其他预烘路径核对实际压缩格式。</summary>
        public static bool ShouldUseInWorld(RuntimePlatform platform, GameBattleDeviceTier tier, int chapter, Texture2D atlas)
        {
            if (atlas == null)
            {
                return false;
            }

            TextureFormat format = atlas.format;
            bool dxt = format == TextureFormat.DXT1 || format == TextureFormat.DXT5;
            bool etc2 = format == TextureFormat.ETC2_RGB || format == TextureFormat.ETC2_RGBA8;
            // 网页上 DXT 色块会直接叠进原画的雾和光。色差只认专用的缩小线性图，旧包自动走原 Shader。
            bool formatMatchesPlatform = platform switch
            {
                RuntimePlatform.WindowsPlayer => format == TextureFormat.BC7 || dxt,
                RuntimePlatform.WebGLPlayer when UsesSignedColorDelta(chapter) => IsWebDeltaLayout(atlas,
                    Columns * (FrameWidth + 2 * Padding), Rows * (FrameHeight + 2 * Padding)),
                RuntimePlatform.WebGLPlayer => dxt || etc2,
                RuntimePlatform.Android => tier == GameBattleDeviceTier.Economy && etc2,
                _ => false
            };
            return formatMatchesPlatform && SystemInfo.SupportsTextureFormat(format);
        }
    }
}
