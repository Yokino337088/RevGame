using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>为面板显式选中的按钮提供悬停和按压反馈，随原按钮一起启停和回收。</summary>
    [DisallowMultipleComponent]
    internal sealed class ButtonFeedback : BaseMeshEffect, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, ISubmitHandler
    {
        /// <summary>按钮负责可交互状态和点击处理，动效只读取其状态。</summary>
        private Button _button;
        /// <summary>当前图形相对于原绘制尺寸的倍率，1 表示原尺寸。</summary>
        private float _scale = 1f;
        /// <summary>当前图形的唯一动效，接到新输入或禁用时终止。</summary>
        private Tween _tween;

        /// <summary>按预制体原始路径安装反馈。较早的资源包没有对应节点时跳过。</summary>
        internal static void Attach(Transform root, params string[] paths)
        {
            foreach (string path in paths)
            {
                Attach(root.Find(path)?.GetComponent<Button>());
            }
        }

        /// <summary>仅给图形和按钮同节点的普通按钮装配，保证事件继续由原按钮接收。</summary>
        internal static void Attach(Button button)
        {
            if (button == null || button.targetGraphic == null || button.targetGraphic.gameObject != button.gameObject
                || button.transition == Selectable.Transition.Animation || button.TryGetComponent<ButtonFeedback>(out _))
            {
                return;
            }

            button.gameObject.AddComponent<ButtonFeedback>();
        }

        /// <summary>读取当前实例的按钮，包含从已装配控件复制的实例。</summary>
        protected override void Awake()
        {
            base.Awake();
            _button = GetComponent<Button>();
        }

        /// <summary>鼠标进入后短暂放大按钮底图，触屏由按压事件给反馈。</summary>
        public void OnPointerEnter(PointerEventData eventData)
        {
            if (eventData.pointerId < 0)
            {
                Pulse(1.04f, .11f);
            }
        }

        /// <summary>鼠标离开时从当前尺寸直接回落，快速划过多个按钮时及时收尾。</summary>
        public void OnPointerExit(PointerEventData eventData)
        {
            if (eventData.pointerId < 0 && isActiveAndEnabled)
            {
                _tween?.Kill(false);
                _tween = null;
                if (_scale != 1f)
                {
                    _tween = AnimateTo(1f, .12f).SetUpdate(true).SetRecyclable(false);
                }
            }
        }

        /// <summary>鼠标左键或手指按下时压缩底图，点击时机继续由 uGUI 决定。</summary>
        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
            {
                Pulse(.96f, .065f);
            }
        }

        /// <summary>键盘或手柄提交时提供同样的按压反馈。</summary>
        public void OnSubmit(BaseEventData eventData)
        {
            Pulse(.96f, .065f);
        }

        /// <summary>在原始矩形中心缩放底图顶点，保持布局、文字和射线命中范围稳定。</summary>
        public override void ModifyMesh(VertexHelper vertices)
        {
            if (!IsActive() || _scale == 1f)
            {
                return;
            }

            Vector3 center = graphic.rectTransform.rect.center;
            UIVertex vertex = default;
            for (int i = 0; i < vertices.currentVertCount; i++)
            {
                vertices.PopulateUIVertex(ref vertex, i);
                vertex.position = center + (vertex.position - center) * _scale;
                vertices.SetUIVertex(vertex, i);
            }
        }

        /// <summary>关闭、隐藏或回池时终止动画，下一次可见前恢复底图原始尺寸。</summary>
        protected override void OnDisable()
        {
            _tween?.Kill(false);
            _tween = null;
            ApplyScale(1f);
            base.OnDisable();
        }

        /// <summary>短动画从当前倍率开始，回到 1 后结束。暂停菜单使用非缩放时间。</summary>
        private void Pulse(float peak, float duration)
        {
            // 提交可能先执行原按钮的点击并关闭面板，此时回调不能再启动 Tween。
            if (!isActiveAndEnabled || !_button.IsInteractable())
            {
                return;
            }

            _tween?.Kill(false);
            _tween = DOTween.Sequence().SetUpdate(true).SetRecyclable(false)
                .Append(AnimateTo(peak, duration))
                .Append(AnimateTo(1f, .14f));
        }

        /// <summary>使用不受暂停影响的时钟，让按钮反馈从当前倍率接续。</summary>
        private Tween AnimateTo(float scale, float duration)
        {
            return DOTween.To(() => _scale, ApplyScale, scale, duration).SetEase(Ease.OutQuad);
        }

        /// <summary>大厅矢量层在原按钮下方单独绘制。只缩放其画面，保留原按钮的文字和输入范围。</summary>
        private void ApplyScale(float value)
        {
            _scale = value;
            if (_button != null && _button.targetGraphic is SettingsInk ink && ink.transform.parent == transform)
            {
                ink.rectTransform.localScale = Vector3.one * value;
            }
            else if (graphic != null && isActiveAndEnabled)
            {
                graphic.SetVerticesDirty();
            }
        }
    }
}
