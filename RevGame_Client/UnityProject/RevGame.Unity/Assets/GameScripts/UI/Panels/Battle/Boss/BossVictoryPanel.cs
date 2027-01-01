using RevGame.Core;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>胜利弹幕只显示服务快照：击败章节和章节累计积分；动画用非缩放时钟，不在UI计分。</summary>
    [RevUIPanel("UI/Panel/Victory", RevUILayer.Guide, InBackStack = false, CacheMode = RevUICacheMode.DestroyOnClose, Mask = RevUIMaskMode.ClickBlock)]
    public sealed class BossVictoryPanel : RevUIPanel<BossDefeatedInfo>
    {
        /// <summary>由面板绑定阶段填入的标题控件引用。</summary>
        [RevBind] private Text _headline;
        /// <summary>由面板绑定阶段填入的章节积分控件引用。</summary>
        [RevBind] private Text _chapterScore;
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
            _headline.text = "第 " + Data.Chapter + " 章 · BOSS 已击败！";
            _chapterScore.text = "本章总积分  " + Data.ChapterScore.ToString("N0");
        }
        /// <summary>只弹入胜利横幅，分数与胜利判定仍由原有流程提供。</summary>
        protected override void PlayOpenTransition(System.Action onDone)
        {
            FrontMotion.Open(transform, "banner", onDone);
        }

        /// <summary>沿上方淡出，倒计时和结算不参与弹簧计算。</summary>
        protected override void PlayCloseTransition(System.Action onDone)
        {
            FrontMotion.Close(transform, "banner", onDone);
        }
    }
}
