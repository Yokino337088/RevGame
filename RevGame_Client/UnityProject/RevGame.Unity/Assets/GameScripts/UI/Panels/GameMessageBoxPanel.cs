using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>通用提示与二次确认视图。覆盖剧情引导和普通面板，只渲染队列交付的当前请求。</summary>
    [RevUIPanel("UI/Panel", RevUILayer.Top)]
    public sealed class GameMessageBoxPanel : RevUIPanel<GameConfirmation>
    {
        /// <summary>预制体标题文字。</summary>
        [RevBind("card/title")] private Text _title;
        /// <summary>预制体正文文字。</summary>
        [RevBind("card/message")] private Text _message;
        /// <summary>右侧确认按钮，只在有确认动作时出现。</summary>
        [RevBind("card/confirm")] private Button _confirm;
        /// <summary>左侧取消按钮，单按钮提示时移到中央。</summary>
        [RevBind("card/cancel")] private Button _cancel;
        /// <summary>确认动作的按钮文案。</summary>
        [RevBind("card/confirm/label")] private Text _confirmLabel;
        /// <summary>取消或关闭动作的按钮文案。</summary>
        [RevBind("card/cancel/label")] private Text _cancelLabel;
        /// <summary>本次开窗接管的导航系统，关窗后清空。</summary>
        private EventSystem _events;
        /// <summary>开窗之前的选中对象，仍可用时在关窗时恢复。</summary>
        private GameObject _previousSelection;
        /// <summary>取消按钮的设计位置，关闭单按钮窗口后下一次仍能恢复双按钮排布。</summary>
        private Vector2 _cancelPosition;

        /// <summary>覆盖实际视口，并保留安全区内的卡片和原有按钮反馈。</summary>
        protected override void OnBindView()
        {
            GameMobileLayout.EnableSafePanel(transform, "veil");
            ButtonFeedback.Attach(_confirm);
            ButtonFeedback.Attach(_cancel);
            _cancelPosition = ((RectTransform)_cancel.transform).anchoredPosition;
        }

        /// <summary>把键盘或手柄的默认焦点交给取消侧，打开窗口不会自动确认。</summary>
        protected override void OnOpen()
        {
            _events = EventSystem.current;
            if (_events != null)
            {
                _previousSelection = _events.currentSelectedGameObject;
                _events.SetSelectedGameObject(_cancel.gameObject);
            }
        }

        /// <summary>只更新本次请求的文字、按钮和导航；支持从上一次单按钮模式恢复。</summary>
        protected override void OnRefreshView()
        {
            if (Data == null)
            {
                return;
            }
            bool twoButtons = Data.NeedsConfirmation;
            _title.text = Data.Title;
            _message.text = Data.Message;
            _confirmLabel.text = Data.ConfirmLabel;
            _cancelLabel.text = Data.CancelLabel;
            _confirm.gameObject.SetActive(twoButtons);
            ((RectTransform)_cancel.transform).anchoredPosition = twoButtons ? _cancelPosition : new Vector2(0f, _cancelPosition.y);
            _cancel.navigation = twoButtons
                ? new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = _confirm }
                : new Navigation { mode = Navigation.Mode.None };
            _confirm.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = _cancel };
        }

        /// <summary>确认按钮只交付这个窗口持有的票据。</summary>
        [RevButtonClick("confirm")]
        private void Confirm()
        {
            Data?.Choose(true);
        }

        /// <summary>取消及单按钮关闭共用拒绝出口。</summary>
        [RevButtonClick("cancel")]
        private void Cancel()
        {
            Data?.Choose(false);
        }

        /// <summary>返回栈关闭或退场时撤销当前票据，并让宿主继续使用原来的焦点。</summary>
        protected override void OnClose()
        {
            GameObject selection = _events == null ? null : _events.currentSelectedGameObject;
            if (selection != null && selection.transform.IsChildOf(transform))
            {
                _events.SetSelectedGameObject(_previousSelection != null && _previousSelection.activeInHierarchy ? _previousSelection : null);
            }
            _events = null;
            _previousSelection = null;
            Data?.Dismiss();
        }

        /// <summary>只有已打开且正在画对应请求才判定可见。</summary>
        internal bool Displays(GameConfirmation request)
        {
            return IsOpened && ReferenceEquals(Data, request);
        }
    }
}
