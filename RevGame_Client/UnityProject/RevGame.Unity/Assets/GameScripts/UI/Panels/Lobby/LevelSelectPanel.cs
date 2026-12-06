// ============================================================
// LevelSelectPanel.cs —— 六章选关。
// 每个按钮固定提交章号；是否解锁由服务判定，禁用外观只是提示，不能替代规则校验。
// ============================================================
using RevGame.Data;
using RevGame.Flow;
using RevGame.Services;
using Revolution;

using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>关卡选择面板负责装配显示与按钮，业务状态从所属流程读取。</summary>
    [RevUIPanel(RevResPath.UI_Panel, RevUILayer.Normal)]
    public sealed class LevelSelectPanel : RevUIPanel
    {
        /// <summary>由面板绑定阶段填入的大厅按钮控件引用。</summary>
        [RevBind]
        private Button _btnHome;
        /// <summary>由面板绑定阶段填入的提示控件引用。</summary>
        [RevBind]
        private Text _hint;
        /// <summary>保存章节的一组值，由大厅按索引使用。</summary>
        private Button[] _chapters;
        // 六个固定章节按钮由方法特性接线，数组只用于刷新可交互状态。
        protected override void OnBindView()
        {
            RevGame.UI.GameMobileLayout.EnableSafePanel(transform, "screenBackground");
            _chapters = new Button[Core.Consts.ChapterCount];
            for (int i = 0; i < _chapters.Length; i++)
            {
                _chapters[i] = transform.Find("chapter" + (i + 1)).GetComponent<Button>();
            }
        }
        /// <summary>把当前面板数据同步到已经绑定的控件，供本帧显示。</summary>
        protected override void OnRefreshView()
        {
            int unlocked = RevServices.GetRequired<IBattleService>().UnlockedChapter;
            for (int i = 0; i < _chapters.Length; i++)
            {
                _chapters[i].interactable = i < unlocked;
                _chapters[i].GetComponentInChildren<Text>().text = "第 " + (i + 1) + " 章\n" + (i < unlocked ? "开始挑战" : "通关前章解锁");
            }
            _hint.text = $"每章 {Balance.NormalRoundsPerChapter} 个普通回合 + 1 个 Boss 回合，回合间继承棋盘\n战败退回上一回合，首回合原地重试；离场需重开本章。";
        }
        /// <summary>在章节回调中更新大厅相关状态。</summary>
        private void OnChapter(int chapter)
        {
            var flow = RevServices.GetRequired<GameFlow>();

            if (!flow.EnterBattle(chapter))
            {
                _hint.text = flow.LastError;
            }
        }

        /// <summary>收到章节 1 后把操作转交 OnChapter，由它统一推进大厅。</summary>
        [RevButtonClick("chapter1")]
        private void OnChapter1()
        {
            OnChapter(1);
        }
        /// <summary>收到章节 2 后把操作转交 OnChapter，由它统一推进大厅。</summary>
        [RevButtonClick("chapter2")]
        private void OnChapter2()
        {
            OnChapter(2);
        }
        /// <summary>收到章节 3 后把操作转交 OnChapter，由它统一推进大厅。</summary>
        [RevButtonClick("chapter3")]
        private void OnChapter3()
        {
            OnChapter(3);
        }
        /// <summary>收到章节 4 后把操作转交 OnChapter，由它统一推进大厅。</summary>
        [RevButtonClick("chapter4")]
        private void OnChapter4()
        {
            OnChapter(4);
        }
        /// <summary>收到章节 5 后把操作转交 OnChapter，由它统一推进大厅。</summary>
        [RevButtonClick("chapter5")]
        private void OnChapter5()
        {
            OnChapter(5);
        }
        /// <summary>收到章节 6 后把操作转交 OnChapter，由它统一推进大厅。</summary>
        [RevButtonClick("chapter6")]
        private void OnChapter6()
        {
            OnChapter(6);
        }
        /// <summary>在大厅回调中更新大厅相关状态。</summary>
        [RevButtonClick("btnHome")]
        private void OnHome()
        {
            RevServices.GetRequired<GameFlow>().ReturnHome();
        }
        /// <summary>在设置回调中更新大厅相关状态。</summary>
        [RevButtonClick("btnSettings")]
        private void OnSettings()
        {
            RevServices.GetRequired<GameFlow>().OpenAudioSettings();
        }
    }
}
