// ============================================================
// RewardPanel.cs —— 章节结束的三选一。
// 数据由服务在打开面板前确定；这里只读标题、说明和图标，点击只提交选项编号。
// ============================================================
using System.Collections.Generic;
using RevGame.Data;
using RevGame.Flow;
using Revolution;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>奖励面板负责装配显示与按钮，业务状态从所属流程读取。</summary>
    [RevUIPanel(RevResPath.UI_Panel, RevUILayer.Popup, CacheMode = RevUICacheMode.DestroyOnClose)]
    public sealed class RewardPanel : RevUIPanel<RewardPanel.RewardData>
    {
        /// <summary>集中保存奖励数据所需的数据，供远征战斗界面在入口或结果中传递。</summary>
        public sealed class RewardData
        {
            /// <summary>收集远征战斗界面当前使用的可选项条目。</summary>
            public IReadOnlyList<RewardDef> Options;
        }
        /// <summary>由面板绑定阶段填入的选项 0 控件引用。</summary>
        [RevBind]
        private Button _choice0;
        /// <summary>由面板绑定阶段填入的选项 1 控件引用。</summary>
        [RevBind]
        private Button _choice1;
        /// <summary>由面板绑定阶段填入的选项 2 控件引用。</summary>
        [RevBind]
        private Button _choice2;
        /// <summary>保存奖励图标的一组值，由远征战斗界面按索引使用。</summary>
        [SerializeField]
        private Sprite[] rewardIcons;
        /// <summary>奖励卡在安全框内落屏，框外输入继续由全屏透明层接收。</summary>
        protected override void OnBindView()
        {
            GameMobileLayout.SeparateViewportVeil(transform, showBackground: false);
            GameMobileLayout.EnableSafePanel(transform, GameMobileLayout.ViewportVeil);
        }

        /// <summary>把当前面板数据同步到已经绑定的控件，供本帧显示。</summary>
        protected override void OnRefreshView()
        {
            if (Data == null || Data.Options == null)
            {
                return;
            }
            Button[] buttons =
            {
                _choice0,
                _choice1,
                _choice2
            };
            for (int i = 0; i < buttons.Length; i++)
            {
                RewardDef reward = Data.Options[i];
                buttons[i].transform.Find("label").GetComponent<Text>().text = reward.Title + "\n\n" + reward.Description;
                buttons[i].transform.Find("icon").GetComponent<Image>().sprite = rewardIcons[(int)reward.Kind];
            }
        }
        /// <summary>在首次回调中更新远征战斗界面相关状态。</summary>
        [RevButtonClick("choice0")]
        private void OnFirst()
        {
            RevLogic.Get<BattleLogic>().ChooseReward(0);
        }
        /// <summary>在第二回调中更新远征战斗界面相关状态。</summary>
        [RevButtonClick("choice1")]
        private void OnSecond()
        {
            RevLogic.Get<BattleLogic>().ChooseReward(1);
        }
        /// <summary>在第三回调中更新远征战斗界面相关状态。</summary>
        [RevButtonClick("choice2")]
        private void OnThird()
        {
            RevLogic.Get<BattleLogic>().ChooseReward(2);
        }
    }
}
