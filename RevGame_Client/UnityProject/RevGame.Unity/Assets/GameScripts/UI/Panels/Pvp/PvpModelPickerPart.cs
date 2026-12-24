using System;
using DG.Tweening;
using Revolution;
using UnityEngine;

namespace RevGame.Pvp
{
    /// <summary>局内模型选择层。联机时跟随按钮，两席模式保留原位侧滑。</summary>
    internal sealed class PvpModelPickerPart : RevUIPart
    {
        /// <summary>可滚动面板的背景及交互根。</summary>
        [RevBind("drawer")] private RectTransform _panel;
        /// <summary>空白区域按下时关闭窗口。</summary>
        [RevBind("dismiss")] private AgentDropdownDismiss _outside;
        /// <summary>本层仅持有一个进退场动画。</summary>
        private Tween _motion;
        /// <summary>关闭期间拦截重复提交。</summary>
        private CanvasGroup _group;
        /// <summary>由宿主统一释放临时选择并恢复鸦鸦气泡。</summary>
        private Action _dismiss;
        /// <summary>联机弹窗固定横向边缘，仅做渐显。</summary>
        private bool _online;
        /// <summary>重复点击外部时不重启关闭动画。</summary>
        private bool _closing;

        /// <summary>节点全部就绪后再绑定点击，避免创建时覆盖宿主按钮。</summary>
        protected override void OnBindView()
        {
            _group = _panel.GetComponent<CanvasGroup>();
            _outside.Dismiss = RequestClose;
        }

        /// <summary>进入时就使用最终宽度，避免动画中拉伸文字或改变点击范围。</summary>
        internal void Present(RectTransform anchor, Action dismiss)
        {
            _dismiss = dismiss;
            _online = anchor != null;
            if (_online)
            {
                Align(anchor);
                // 小窗口下按双倍字号生成动态字形，再缩回原布局，避免小字号采样丢失笔画。
                foreach (var label in _panel.GetComponentsInChildren<UnityEngine.UI.Text>(true))
                {
                    if (label.font == null || !label.font.dynamic)
                    {
                        continue;
                    }
                    label.rectTransform.sizeDelta *= 2;
                    label.rectTransform.localScale *= .5f;
                    label.fontSize *= 2;
                    label.resizeTextMaxSize = label.fontSize;
                    label.resizeTextMinSize *= 2;
                }
                _group.alpha = 0;
                _motion = _group.DOFade(1, .16f).SetUpdate(true).SetLink(gameObject);
            }
            else
            {
                _motion = _panel.DOAnchorPosX(695, .22f).SetEase(Ease.OutCubic).SetUpdate(true).SetLink(gameObject);
            }
        }

        /// <summary>按钮与抽屉都在同一设计框的中心坐标系中，旋转和缩放不引入二次偏移。</summary>
        internal void Align(RectTransform anchor)
        {
            if (!_online)
            {
                return;
            }
            const float height = 692;
            _panel.sizeDelta = new Vector2(anchor.rect.width, height);
            _panel.anchoredPosition = anchor.anchoredPosition - Vector2.up * (anchor.rect.height / 2 + 12 + height / 2);
        }

        /// <summary>关闭按钮和空白热区调用相同的宿主回调。</summary>
        [RevButtonClick("close")]
        private void RequestClose()
        {
            _dismiss?.Invoke();
        }

        /// <summary>优先关闭选择器，保留棋局。</summary>
        protected override bool OnPartBack()
        {
            RequestClose();
            return true;
        }

        /// <summary>打断入场后从当前进度退场，结束后交回宿主。</summary>
        internal void Hide(TweenCallback done)
        {
            if (_closing)
            {
                return;
            }
            _closing = true;
            _group.interactable = false;
            _motion?.Kill();
            _motion = _online ? _group.DOFade(0, .12f) : _panel.DOAnchorPosX(1260, .16f).SetEase(Ease.InCubic);
            _motion.SetUpdate(true).SetLink(gameObject).OnComplete(done);
        }

        /// <summary>宿主关闭或换局时停止动画，不再消费前一局的外部点击。</summary>
        protected override void OnPartClose()
        {
            _motion?.Kill();
            _motion = null;
            _outside.Dismiss = null;
            _dismiss = null;
        }
    }
}
