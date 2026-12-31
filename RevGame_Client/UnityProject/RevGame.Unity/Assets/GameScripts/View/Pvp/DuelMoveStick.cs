using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RevGame.View
{
    /// <summary>左杆独占一个触点，水平走位保留原阈值。视图订阅二维偏转即可采集技巧输入。</summary>
    public sealed class DuelMoveStick : MonoBehaviour, IPointerDownHandler, IInitializePotentialDragHandler,
        IDragHandler, IPointerUpHandler, IEndDragHandler
    {
        // 启动阈值，按底座半径的比例计算。竖直滑动不会启动左右移动。
        private const float PressThreshold = .24f;
        // 已经移动时缩小回中阈值，避免临界处轻微抖动造成反复停走。
        private const float ReleaseThreshold = .14f;
        // 允许旋钮移动的最大距离，按底座半径的比例计算。
        private const float KnobTravel = .55f;
        // 预绑定的旋钮。技巧模式在原行程内沿二维移动。
        public RectTransform Knob;
        // 本次按下至松手期间由同一触点持有，第二根手指可以独立点技能。
        private int? _owner;
        // 供决斗视图每帧采样的横向意图。
        public int Direction { get; private set; }
        // 实战视图订阅二维偏转。正常松手也送一次零轴。
        internal event Action<Vector2, bool> MotionSampled;
        // 触点被取消或控件禁用时告知视图清除旧方向串。
        internal event Action MotionInterrupted;
        // 实战两种方案都支持下压，回放和未绑定控件保留原水平表现。
        internal bool TechniqueMotion { get; set; }
        // 当前方案是否允许显示下方三向刻度和短尾迹。
        internal bool GuideVisible { get; set; }
        // 左杆实际持有时显示的非交互引导层，跟随控件销毁。
        private RectTransform _guide;
        // 沿圆帽运动反向显示的一条短线，只在二维拖动时提交位置。
        private RectTransform _guideTail;

        /// <summary>用现有白羽色值生成三个小刻度与一条尾迹，不引用新增纹理，不介入触控射线。</summary>
        internal void PrepareDirectionGuide()
        {
            if (_guide != null)
            {
                return;
            }
            _guide = (RectTransform)new GameObject("DirectionGuide", typeof(RectTransform)).transform;
            _guide.SetParent(transform, false);
            _guide.anchorMin = Vector2.zero;
            _guide.anchorMax = Vector2.one;
            _guide.offsetMin = _guide.offsetMax = Vector2.zero;
            _guide.SetSiblingIndex(Knob.GetSiblingIndex());
            AddGuideLine(new Vector2(.24f, .24f), -45, new Vector2(16, 4));
            AddGuideLine(new Vector2(.5f, .16f), 0, new Vector2(16, 4));
            AddGuideLine(new Vector2(.76f, .24f), 45, new Vector2(16, 4));
            _guideTail = AddGuideLine(new Vector2(.5f, .5f), 0, new Vector2(4, 4));
            _guideTail.GetComponent<Image>().color = new Color32(25, 103, 91, 112);
            _guide.gameObject.SetActive(false);
        }

        /// <summary>按既有摇杆底座归一化位置放一个青绿刻度，圆形触点仍由原组件负责。</summary>
        private RectTransform AddGuideLine(Vector2 anchor, float angle, Vector2 size)
        {
            var line = new GameObject("GuideLine", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)line.transform;
            rect.SetParent(_guide, false);
            rect.anchorMin = rect.anchorMax = anchor;
            rect.sizeDelta = size;
            rect.localRotation = Quaternion.Euler(0, 0, angle);
            Image ink = line.GetComponent<Image>();
            ink.color = new Color32(25, 103, 91, 185);
            ink.raycastTarget = false;
            return rect;
        }

        // 首个左键或触摸触点获取摇杆。位置相对于固定圆心换算。
        public void OnPointerDown(PointerEventData eventData)
        {
            if (_owner.HasValue || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }
            _owner = eventData.pointerId;
            Sample(eventData, acquired: true);
        }

        // 达到摇杆自身死区就可以走动，UGUI 不再额外等待通用拖拽阈值。
        public void OnInitializePotentialDrag(PointerEventData eventData)
        {
            eventData.useDragThreshold = false;
        }

        // 拖出圆形区域后仍由原触点控制，直到它松开。
        public void OnDrag(PointerEventData eventData)
        {
            if (_owner == eventData.pointerId)
            {
                Sample(eventData, acquired: false);
            }
        }

        /// <summary>只释放当前持有触点。系统取消与正常松手分别走硬中断和回中。</summary>
        public void OnPointerUp(PointerEventData eventData)
        {
            if (_owner == eventData.pointerId)
            {
                if (TechniqueMotion && IsCanceledTouch(eventData.pointerId))
                {
                    ResetInput();
                    return;
                }
                Release();
                MotionSampled?.Invoke(Vector2.zero, false);
            }
        }

        // 系统结束拖拽时同样复位，重复收到抬手事件也安全。
        public void OnEndDrag(PointerEventData eventData)
        {
            OnPointerUp(eventData);
        }

        /// <summary>先更新水平移动电平，再把屏幕位置的二维偏转送给订阅者。</summary>
        private void Sample(PointerEventData eventData, bool acquired)
        {
            var rect = (RectTransform)transform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position, eventData.pressEventCamera, out Vector2 point))
            {
                return;
            }
            float radius = Mathf.Max(1, rect.rect.width * .5f);
            float horizontal = Mathf.Clamp((point.x - rect.rect.center.x) / radius, -1, 1);
            float rightThreshold = Direction == 1 ? ReleaseThreshold : PressThreshold;
            float leftThreshold = Direction == -1 ? ReleaseThreshold : PressThreshold;
            Direction = horizontal >= rightThreshold ? 1 : horizontal <= -leftThreshold ? -1 : 0;
            if (!TechniqueMotion)
            {
                Knob.anchoredPosition = new Vector2(horizontal * radius * KnobTravel, 0);
                return;
            }
            float vertical = Mathf.Clamp((point.y - rect.rect.center.y) / radius, -1, 1);
            var axes = new Vector2(horizontal, vertical);
            Knob.anchoredPosition = Vector2.ClampMagnitude(axes, 1) * (radius * KnobTravel);
            PaintDirectionGuide(Knob.anchoredPosition);
            MotionSampled?.Invoke(axes, acquired);
        }

        /// <summary>技巧拖动时只更新一条尾迹的矩形。归中及经典模式收起整组。</summary>
        private void PaintDirectionGuide(Vector2 offset)
        {
            if (_guide == null)
            {
                return;
            }
            bool visible = GuideVisible && offset.sqrMagnitude > 36;
            _guide.gameObject.SetActive(visible);
            if (visible)
            {
                float length = offset.magnitude;
                float cap = Knob.rect.width * .36f;
                float trail = Mathf.Clamp(length - 24, 0, 30);
                // 尾迹从圆帽边缘向中心延伸，避免完全被不透明圆帽盖住。
                _guideTail.gameObject.SetActive(trail > 0);
                _guideTail.anchoredPosition = offset / length * (length - cap - trail * .5f);
                _guideTail.sizeDelta = new Vector2(trail, 4);
                _guideTail.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg);
            }
        }

        /// <summary>硬复位不留下尾键宽限。后续触点必须重新按下才能接管。</summary>
        public void ResetInput()
        {
            Release();
            MotionInterrupted?.Invoke();
        }

        /// <summary>视图已经清理过采集代次时静默释放本控件，避免回调重复清空服务。</summary>
        internal void Release()
        {
            _owner = null;
            Direction = 0;
            PaintDirectionGuide(Vector2.zero);
            if (Knob != null)
            {
                Knob.anchoredPosition = Vector2.zero;
            }
        }

        /// <summary>旧版 EventSystem 会将取消触摸也派发为 PointerUp。仅在松手时分辨该情况。</summary>
        private static bool IsCanceledTouch(int pointerId)
        {
            for (int i = 0; i < Input.touchCount; i++)
            {
                Touch touch = Input.GetTouch(i);
                if (touch.fingerId == pointerId)
                {
                    return touch.phase == TouchPhase.Canceled;
                }
            }
            return false;
        }

        // 场景销毁或对象禁用时归中，避免快速重进带入上局状态。
        private void OnDisable()
        {
            ResetInput();
        }
    }
}
