using RevGame.Patches;
using DG.Tweening;
using RevGame.Core;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>登场弹幕消费主将快照，闪烁只作用本横幅，不让整个屏幕白闪；不参与战斗或资源加载。</summary>
    [RevUIPanel("UI/Panel/Victory", RevUILayer.Guide, InBackStack = false, CacheMode = RevUICacheMode.DestroyOnClose, Mask = RevUIMaskMode.ClickBlock)]
    public sealed class BossIntroPanel : RevUIPanel<BossDefeatedInfo>
    {
        /// <summary>由面板绑定阶段填入的标题控件引用。</summary>
        [RevBind] private Text _headline;
        /// <summary>由面板绑定阶段填入的副标题控件引用。</summary>
        [RevBind] private Text _subtitle;
        /// <summary>由面板绑定阶段填入的横幅控件引用。</summary>
        [RevBind] private RectTransform _banner;
        /// <summary>由面板绑定阶段填入的耀斑控件引用。</summary>
        [RevBind] private Image _flare;
        /// <summary>保存动画的动画引用，供远征战斗界面停止或替换本次播放。</summary>
        private Sequence _animation;
        /// <summary>绑定预制体控件，在面板开始接收数据前完成事件和初始显示装配。</summary>
        protected override void OnBindView()
        {
            RevGame.UI.GameMobileLayout.EnableSafePanel(transform);
        }
        /// <summary>把当前面板数据同步到已经绑定的控件，供本帧显示。</summary>
        protected override void OnRefreshView()
        {
            if (Data == null)
            {
                return;
            }
            _headline.text = "第 " + Data.Chapter + " 章 · BOSS 已出现！";
            _subtitle.text = "强敌降临 · 布阵迎战";
        }
        /// <summary>入场时一次性读取表现规则，保留玩家的震动开关、设备保护和原有的完成通知。</summary>
        protected override void PlayOpenTransition(System.Action onDone)
        {
            _banner.localScale = Vector3.one * .4f;
            const bool victory = false;
            float scale = Mathf.Clamp(GameRulesPatch.IntroScale(victory), .5f, 1.5f);
            float approach = Mathf.Clamp(GameRulesPatch.BannerSeconds(victory, 0), .05f, 2f);
            float pause = Mathf.Clamp(GameRulesPatch.BannerSeconds(victory, 1), .05f, 2f);
            float settle = Mathf.Clamp(GameRulesPatch.BannerSeconds(victory, 2), .05f, 2f);
            _animation = DOTween.Sequence().SetUpdate(true)
                .Append(_banner.DOScale(scale, approach).SetEase(Ease.OutBack));
            if (RevGame.Services.GameDisplaySettings.Budget.Enabled(Revolution.RevVisualMute.Shake)
                && Data != null && GameRulesPatch.BannerShake(victory, Data.Chapter))
            {
                _animation.Append(_banner.DOShakeAnchorPos(pause, new Vector2(18, 8), 14, 80, false, true));
            }
            else
            {
                _animation.AppendInterval(pause);
            }
            _animation
                .Append(_banner.DOScale(1f, settle)).OnComplete(() => { _animation = null; onDone(); });
        }
        /// <summary>0～1由入场序列传入。文字每秒约两次轻闪，黑底保持半透明，缩放让提示更有冲击。</summary>
        public void SetFlashProgress(float progress)
        {
            float flash = !RevGame.Services.GameDisplaySettings.Budget.Enabled(Revolution.RevVisualMute.Flash) ? 0f : .5f + .5f * Mathf.Sin(progress * Mathf.PI * 10);
            _flare.color = Color.clear;
            _headline.color = Color.Lerp(new Color(.85f, .9f, 1f), Color.white, flash);
            _banner.localScale = Vector3.one * (1 + flash * .035f);
        }
        /// <summary>开始关闭转场，在可释放界面时通知面板框架。</summary>
        protected override void PlayCloseTransition(System.Action onDone)
        {
            RevUIAnim.Play(this, RevUIAnimPreset.FadeOut, .2f, onDone, owner: this);
        }
        /// <summary>面板关闭时收尾本页持有的显示状态和监听。</summary>
        protected override void OnClose()
        {
            _animation?.Kill(false);
            _animation = null;
        }
        /// <summary>组件停用时撤销本次启用留下的状态。</summary>
        private void OnDisable()
        {
            _animation?.Kill(false);
            _animation = null;
        }
    }
}
