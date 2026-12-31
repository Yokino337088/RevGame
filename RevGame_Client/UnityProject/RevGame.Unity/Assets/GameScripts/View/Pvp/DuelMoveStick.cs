using System;
using UnityEngine;
using UnityEngine.EventSystems;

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
        // 视图仅在技巧局订阅。轴值按半径归一，正常松手也送一次零轴。
        internal event Action<Vector2, bool> MotionSampled;
        // 触点被取消或控件禁用时告知视图清除旧方向串。
        internal event Action MotionInterrupted;
        // 是否启用技巧局的二维圆帽表现，由当前视图管理。
        internal bool TechniqueMotion { get; set; }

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
            MotionSampled?.Invoke(axes, acquired);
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
