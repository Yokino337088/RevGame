using System;
using RevGame.Data;
using Revolution;
using UnityEngine;

namespace RevGame.UI
{
    /// <summary>单章原画租约。相邻章可先加载，只有当前页和正在翻到的一页才分配合成图。</summary>
    internal sealed class YayaMemoryIllustration : IDisposable
    {
        /// <summary>根节点使用的固定文字或标识。</summary>
        internal const string Root = "YayaMemories/";
        /// <summary>查找资源名称时使用的固定键值。</summary>
        internal const string AssetName = "Illustration";
        /// <summary>保存章节，供收藏书读取。</summary>
        private readonly int _chapter;
        /// <summary>保存根节点，供收藏书读取。</summary>
        private readonly string _root;
        /// <summary>保存截止时间，供收藏书读取。</summary>
        private readonly float _deadline;
        /// <summary>保存处理，供收藏书读取。</summary>
        private RevResHandle _handle;
        /// <summary>保存图像，供收藏书读取。</summary>
        private RenderTexture _image;
        /// <summary>保存下一个绘制，供收藏书读取。</summary>
        private float _nextDraw;

        /// <summary>用给定的章节、已解锁建立鸦鸦收藏 Illustration 的初始状态。</summary>
        public YayaMemoryIllustration(int chapter, bool unlocked)
        {
            _chapter = chapter;
            _root = Root + "Chapter" + chapter.ToString("D2") + "/";
            Unlocked = unlocked;
            if (unlocked)
            {
                // 插画跟随这一页的临时持有，翻页时提前归还。
                _handle = RevResManager.LoadAsync(_root, AssetName, typeof(YayaMemoryPageArt), null, RevResGroup.UI, lifetime: RevResLifetime.Manual);
                _deadline = Time.realtimeSinceStartup + 10f;
            }
        }

        /// <summary>跟踪收藏书的已解锁是否成立。</summary>
        public bool Unlocked { get; }
        /// <summary>收藏书读取的等待，由当前实例提供。</summary>
        public bool Waiting => _handle?.IsLoading == true && Time.realtimeSinceStartup < _deadline;
        /// <summary>收藏书读取的图像，由当前实例提供。</summary>
        public Texture Image => _image;

        /// <summary>维持 16:9 合成，每 64 个横向像素换一档，避免拖动窗口时逐像素重建显存。</summary>
        private const int WidthStep = 64;

        /// <summary>按书页实际占用的屏幕宽度合成原画，保留图层坐标和动画，但不生成超过原画的像素。</summary>
        public Texture Draw(Material compositor, float now, float photoPixels)
        {
            if (_handle?.Content is not YayaMemoryPageArt art || art.Backdrop == null || art.Cast == null)
            {
                return null;
            }
            if (photoPixels <= 0f)
            {
                return _image;
            }

            // 输出覆盖插画的屏幕像素。原画或 GPU 尺寸更小时，以上限继续做一次等比采样。
            int sourceWidth = Mathf.Min(Mathf.Min(art.Backdrop.width, art.Cast.width), SystemInfo.maxTextureSize);
            int width = Mathf.Min(Mathf.CeilToInt(photoPixels / WidthStep) * WidthStep, sourceWidth);
            width = width / 16 * 16;
            if (_image != null && _image.width == width && _image.IsCreated() && now < _nextDraw)
            {
                return _image;
            }
            if (_image == null || _image.width != width)
            {
                // 只重建本页的合成图，当前页与翻页目标由面板在本帧重新绑定。
                ReleaseImage();
                _image = new RenderTexture(width, width * 9 / 16, 0, RenderTextureFormat.ARGB32)
                {
                    name = "Yaya memories " + _chapter, filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
            }
            _nextDraw = now + 1f / 30f;
            compositor.SetTexture("_Atmosphere", art.Atmosphere);
            compositor.SetTexture("_Contact", art.ContactShadow);
            compositor.SetTexture("_Cast", art.Cast);
            compositor.SetTexture("_Foreground", art.Foreground);
            compositor.SetVector("_Layers", new Vector4(art.Atmosphere != null ? 1f : 0f,
                art.ContactShadow != null ? 1f : 0f, art.Foreground != null ? 1f : 0f, 0f));
            compositor.SetFloat("_Chapter", _chapter);
            compositor.SetFloat("_EffectClock", now);
            Graphics.Blit(art.Backdrop, _image, compositor, 0);
            // 共享合成材质不留上一次的资源引用，离页时租约即可独立回收。
            compositor.SetTexture("_Atmosphere", null);
            compositor.SetTexture("_Contact", null);
            compositor.SetTexture("_Cast", null);
            compositor.SetTexture("_Foreground", null);
            return _image;
        }

        /// <summary>归还图像。</summary>
        public void ReleaseImage()
        {
            if (_image != null)
            {
                _image.Release();
                UnityEngine.Object.Destroy(_image);
                _image = null;
            }
        }

        /// <summary>结束当前实例的使用并收回它持有的资源。</summary>
        public void Dispose()
        {
            ReleaseImage();
            if (_handle != null)
            {
                RevResManager.Release(_root, AssetName, RevResLifetime.Manual);
                _handle = null;
            }
        }
    }
}
