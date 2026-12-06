using DG.Tweening;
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
        /// <summary>保存动作的动画引用，供对战界面停止或替换本次播放。</summary>
        private Tween _motion;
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
        /// <summary>显示消息当前时刻。</summary>
        private void ShowMessageNow(string message, float seconds = 3f)
        {
            _queueMode = false;
            SetData(message);
            _motion?.Kill(false);
            RevTimer.CancelAllOf(this);
            _banner.anchoredPosition = new Vector2(0, 150);
            _motion = _banner.DOAnchorPosY(-26, .38f).SetEase(Ease.OutCubic).SetUpdate(true);
            RevTimer.After(seconds, Hide, domain: RevTimeDomain.Unscaled, owner: this);
        }
        /// <summary>隐藏当前对战界面。</summary>
        private void Hide()
        {
            _motion?.Kill(false);
            _motion = _banner.DOAnchorPosY(150, .25f).SetEase(Ease.InCubic).SetUpdate(true).OnComplete(() => CloseSelf());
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
            _motion?.Kill(false);
            _motion = null;
            RevTimer.CancelAllOf(this);
        }
    }
}
