using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>在固定图片框内播放选关预览的鼠标悬停缩放。框本身负责裁切和指针命中。</summary>
    internal sealed class ChapterPreviewHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        /// <summary>悬停时相对于原始图片的倍率。</summary>
        private const float Zoom = 1.06f;
        /// <summary>放大与恢复使用的非缩放时间，单位秒。</summary>
        private const float Duration = .16f;
        /// <summary>只有框内的图片参与动画，点击和布局仍使用外框尺寸。</summary>
        private RectTransform _picture;
        /// <summary>本图持有的缩放动画，切换方向或禁用时停止。</summary>
        private Tween _tween;

        /// <summary>围绕现有图片装配等大的固定裁切框，兼容原有预制体和已发布的资源包。</summary>
        internal static ChapterPreviewHover Attach(Image preview)
        {
            RectTransform picture = preview.rectTransform;
            Transform parent = picture.parent;
            int sibling = picture.GetSiblingIndex();
            var frame = new GameObject("chapterPreviewFrame", typeof(RectTransform), typeof(Image),
                typeof(RectMask2D), typeof(ChapterPreviewHover));
            frame.layer = preview.gameObject.layer;

            // 保留原画框的位置和顺序，框内只改变图片的缩放，指针判定不会随着图片变大。
            RectTransform bounds = (RectTransform)frame.transform;
            bounds.SetParent(parent, false);
            bounds.SetSiblingIndex(sibling);
            bounds.anchorMin = picture.anchorMin;
            bounds.anchorMax = picture.anchorMax;
            bounds.pivot = picture.pivot;
            bounds.sizeDelta = picture.sizeDelta;
            bounds.anchoredPosition3D = picture.anchoredPosition3D;
            bounds.localScale = picture.localScale;
            bounds.localRotation = picture.localRotation;

            // 透明图形只提供射线命中。点击仍沿层级交给章节按钮。
            Image surface = frame.GetComponent<Image>();
            surface.color = Color.clear;
            surface.raycastTarget = true;
            surface.canvasRenderer.cullTransparentMesh = true;
            picture.SetParent(bounds, false);
            picture.pivot = new Vector2(.5f, .5f);
            picture.localScale = Vector3.one;
            picture.localRotation = Quaternion.identity;
            GameMobileLayout.StretchToParent(picture);
            preview.raycastTarget = false;

            ChapterPreviewHover hover = frame.GetComponent<ChapterPreviewHover>();
            hover._picture = picture;
            return hover;
        }

        /// <summary>Unity 旧输入模块的负编号对应鼠标。触屏保留直接点击的体验。</summary>
        public void OnPointerEnter(PointerEventData eventData)
        {
            if (eventData.pointerId < 0)
            {
                AnimateTo(Zoom, Ease.OutCubic);
            }
        }

        /// <summary>鼠标离开图片框时从当前位置平滑回到原大小。</summary>
        public void OnPointerExit(PointerEventData eventData)
        {
            if (eventData.pointerId < 0)
            {
                AnimateTo(1f, Ease.OutQuad);
            }
        }

        /// <summary>替换本图旧动画。连续进出时从当前倍率接续，动画互不叠加。</summary>
        private void AnimateTo(float scale, Ease ease)
        {
            _tween?.Kill(false);
            _tween = _picture.DOScale(scale, Duration).SetEase(ease).SetUpdate(true).SetRecyclable(false);
        }

        /// <summary>离场时先停止持有的动画，再还原图片。复用面板从原大小开始。</summary>
        private void OnDisable()
        {
            _tween?.Kill(false);
            _tween = null;
            if (_picture != null)
            {
                _picture.localScale = Vector3.one;
            }
        }
    }
}
