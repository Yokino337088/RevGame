using DG.Tweening;
using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>在固定图片框内播放选关预览的鼠标悬停缩放。框本身负责裁切和指针命中。</summary>
    internal sealed class ChapterPreviewHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        /// <summary>手指和锁定章节不缩放，网页缩小景深变化。</summary>
        private static float Zoom => FrontMotion.Web ? 1.025f : 1.06f;
        /// <summary>外框是否可操作由真实章节按钮决定。</summary>
        private Button _chapter;
        /// <summary>悬停期间才检查正在显示的章节是否被锁定。</summary>
        private bool _watching;
        /// <summary>记录真实鼠标是否仍在预览框，支持按下后抬起恢复。</summary>
        private bool _inside;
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
            hover._chapter = frame.GetComponentInParent<Button>(true);
            return hover;
        }

        /// <summary>保留固定的章节点击区，禁用、锁定、手机或主开关关闭时保持原图。</summary>
        private bool Available => isActiveAndEnabled && FrontMotion.Enabled && !FrontMotion.Phone &&
            _chapter != null && _chapter.isActiveAndEnabled && _chapter.IsInteractable();

        /// <summary>只接受鼠标进入，正在拖动其他控件时不触发缩略图。</summary>
        public void OnPointerEnter(PointerEventData eventData)
        {
            if (eventData.pointerId < 0 && eventData.pointerPress == null && Available)
            {
                _inside = true;
                if (!_watching)
                {
                    _watching = RevMono.AddUpdate(CheckChapter, this);
                }
                AnimateTo(Zoom);
            }
        }

        /// <summary>鼠标离开时恢复，保持原卡与相邻卡片的边界不变。</summary>
        public void OnPointerExit(PointerEventData eventData)
        {
            if (eventData.pointerId < 0 && _inside)
            {
                ExitHover();
                AnimateTo(1f);
            }
        }

        /// <summary>章节按钮仍负责接收按下和抬起，预览图只接收姿态通知。</summary>
        internal void SetPressed(bool pressed)
        {
            if (_inside && Available)
            {
                AnimateTo(pressed ? 1f : Zoom);
            }
        }

        /// <summary>关掉交互或主开关时，即使没有收到移出事件也应还原。</summary>
        private void CheckChapter()
        {
            if (!Available)
            {
                ResetPreview();
            }
        }

        /// <summary>取消自己的旧动画，缩略图始终从当前值接续，防止回落时露出空边。</summary>
        private void AnimateTo(float scale)
        {
            _tween?.Kill(false);
            _tween = null;
            if (!Available)
            {
                ResetPreview();
                return;
            }
            _tween = _picture.DOScale(scale, Duration).SetEase(Ease.InOutSine).SetUpdate(true).SetRecyclable(false);
        }

        /// <summary>框内没有鼠标时撤销状态检查，静止卡片不占用逐帧回调。</summary>
        private void ExitHover()
        {
            _inside = false;
            if (_watching)
            {
                RevMono.RemoveUpdate(CheckChapter);
                _watching = false;
            }
        }

        /// <summary>停止插值并把原图贴回固定图框。</summary>
        private void ResetPreview()
        {
            ExitHover();
            _tween?.Kill(false);
            _tween = null;
            if (_picture != null)
            {
                _picture.localScale = Vector3.one;
            }
        }

        /// <summary>切出浏览器或桌面窗口时释放静止悬停。</summary>
        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
            {
                ResetPreview();
            }
        }

        /// <summary>退出或隐藏时清除输入状态，下一次复用显示原图。</summary>
        private void OnDisable()
        {
            ResetPreview();
        }
    }
}
