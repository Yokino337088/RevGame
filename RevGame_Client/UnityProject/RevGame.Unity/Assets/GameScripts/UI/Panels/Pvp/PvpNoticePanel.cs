using RevGame.UI;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Pvp
{
    /// <summary>匹配/邀请/失败统一顶部提示。DOTween使用非缩放时间，关闭时终止动画和定时器。</summary>
    [RevUIPanel("UI/Panel/Pvp/Menu", RevUILayer.Top, InBackStack = false, Mask = RevUIMaskMode.None)]
    public sealed class PvpNoticePanel : RevUIPanel<string>
    {
        /// <summary>绑定预制体控件，在面板开始接收数据前完成事件和初始显示装配。</summary>
        protected override void OnBindView()
        {
            RevGame.UI.GameMobileLayout.EnableSafePanel(transform);
            // 视图由RevBind装配；控件路由使用RevButtonClick，不在刷新时重复注册。
        }

        /// <summary>预制体中 banner 对应的横幅节点，由面板在绑定阶段取得。</summary>
        [RevBind("banner")] private RectTransform _banner;
        /// <summary>预制体中 banner/text 的文字控件，用来显示。</summary>
        [RevBind("banner/text")] private Text _text;
        /// <summary>同一条幅收到新文案时只换文字与寿命，不重复播放开场。</summary>
        private bool _showing;
        /// <summary>跟踪对战界面的队列模式是否成立。</summary>
        private bool _queueMode;
        /// <summary>对战界面读取的可见消息，由当前实例提供。</summary>
        internal string VisibleMessage => isActiveAndEnabled && _banner.anchoredPosition.y < 145f ? _text.text : "";
        /// <summary>更新匹配中的等待提示。切走页面导致打开取消时，不再登记动画或计时器。</summary>
        public static void ShowQueue(int seconds)
        {
            string text = "正在匹配棋友  ·  已等待 " + (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
            var current = RevUI.Get<PvpNoticePanel>();
            if (current != null && current.gameObject.activeInHierarchy && current._queueMode)
            {
                current.SetData(text);
                return;
            }
            RevUI.Open<PvpNoticePanel>(panel =>
            {
                if (panel == null)
                {
                    return;
                }
                panel.ShowMessageNow(text);
                panel._queueMode = true;
                RevTimer.CancelAllOf(panel);
            });
        }
        /// <summary>提示条打开后才展示消息。退场关闭作用域时，框架以空面板通知取消。</summary>
        public static void ShowMessage(string message, float seconds = 3f)
        {
            RevUI.Open<PvpNoticePanel>(panel =>
            {
                if (panel != null)
                {
                    panel.ShowMessageNow(message, seconds);
                }
            });
        }
        /// <summary>持续显示时只续期，若正在收起则从当前画面接续入场。</summary>
        private void ShowMessageNow(string message, float seconds = 3f)
        {
            _queueMode = false;
            SetData(message);
            RevTimer.CancelAllOf(this);
            if (!_showing)
            {
                _showing = true;
                _banner.anchoredPosition = new Vector2(0, -26);
                FrontMotion.Enter(_banner, "float");
            }
            RevTimer.After(seconds, Hide, domain: RevTimeDomain.Unscaled, owner: this);
        }
        /// <summary>隐藏当前对战界面。</summary>
        private void Hide()
        {
            _showing = false;
            FrontMotion.Exit(_banner, "float", FinishHide);
        }

        /// <summary>排队或下一条通知已复用当前面板时不再关闭。</summary>
        private void FinishHide()
        {
            if (!_showing && IsOpened)
            {
                CloseSelf();
            }
        }
        /// <summary>把当前面板数据同步到已经绑定的控件，供本帧显示。</summary>
        protected override void OnRefreshView()
        {
            _text.text = Data ?? "";
        }
        /// <summary>面板关闭时收尾本页持有的显示状态和监听。</summary>
        protected override void OnClose()
        {
            _queueMode = false;
            _showing = false;
            FrontMotion.Reset(_banner);
            _banner.anchoredPosition = new Vector2(0, 150);
            RevTimer.CancelAllOf(this);
        }
    }
}
