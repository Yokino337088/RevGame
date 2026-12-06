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

        /// <summary>保持同一画幅、同一人物坐标。只有环境和各特效图层由 Shader 取样移动。</summary>
        public Texture Draw(Material compositor, float now)
        {
            if (_handle?.Content is not YayaMemoryPageArt art || art.Backdrop == null || art.Cast == null)
            {
                return null;
            }
            if (_image != null && now < _nextDraw)
            {
                return _image;
            }
            if (_image == null)
            {
                int width = Application.isMobilePlatform ? 960 : 1440;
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
