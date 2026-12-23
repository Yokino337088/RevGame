using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace RevGame.Pvp
{
    /// <summary>列表外的独立点击层接收鼠标和触摸，避免把关闭手势传给下方输入框。</summary>
    internal sealed class AgentDropdownDismiss : MonoBehaviour, IPointerDownHandler
    {
        // 由所属设置页绑定，随面板一起销毁。
        internal Action Dismiss;

        /// <summary>按下即收起，即使松手时指针移到其他控件也能完成关闭。</summary>
        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
            {
                eventData.Use();
                Dismiss?.Invoke();
            }
        }
    }
}
