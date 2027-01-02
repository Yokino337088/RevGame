// ============================================================
// RewardPanel.cs —— 章节结束的三选一。
// 数据由服务在打开面板前确定；这里只读标题、说明和图标，点击只提交选项编号。
// ============================================================
using System;
using DG.Tweening;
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
    public sealed partial class RewardPanel : RevUIPanel<RewardPanel.RewardData>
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
        /// <summary>用奖励类型索引查找专用图标，装配路径与配置中的类型顺序一致。</summary>
        [SerializeField]
        private Sprite[] rewardIcons;
        /// <summary>成功领取时在所选卡片上显示的对勾。</summary>
        [SerializeField] private Sprite claimedIcon;
        /// <summary>三张卡片的已绑定控件，刷新奖励时直接写入图标和各行文案。</summary>
        private (Image Icon, Text Title, Text Scope, Text Detail)[] _cards;
        /// <summary>首次请求的卡片下标。规则拒绝时清除，正常退场时用来展示领取反馈。</summary>
        private int _selected = -1;

        /// <summary>领取卡在退场中仍然可见，章间转场或独立对白会等待这段反馈结束。</summary>
        internal bool ShowingReceipt => _selected >= 0 && gameObject.activeInHierarchy && State != RevUIPanelState.Closed;

        /// <summary>让本轮数据与可见控件在首帧就绪，再显露内部图面，避免先看到缓存的旧文字。</summary>
        protected override void PlayOpenTransition(System.Action onDone)
        {
            onDone();
            if (this != null && IsOpened)
            {
                if (_bags == null)
                {
                    FrontMotion.Open(transform, "grid", null);
                }
                else
                {
                    _motion = DOVirtual.Float(0, 1, .54f, EnterBags).SetEase(Ease.Linear)
                        .SetUpdate(true).SetRecyclable(false).OnComplete(() => _motion = null);
                }
            }
        }

        /// <summary>奖励卡在安全框内落屏。每张卡分别布置奖励名称、影响范围和具体效果。</summary>
        protected override void OnBindView()
        {
            GameMobileLayout.SeparateViewportVeil(transform, showBackground: false);
            _cards = new[] { BindCard(_choice0), BindCard(_choice1), BindCard(_choice2) };
            if (rewardVista != null && rewardWrap != null && rewardTrim != null &&
                rewardFoil != null && rewardFoil.shader.isSupported && rewardFoil.GetTexture("_Crests") != null)
            {
                BuildFoil();
                return;
            }
            ButtonFeedback.Attach(transform, "choice0", "choice1", "choice2");
            GameMobileLayout.EnableSafePanel(transform, GameMobileLayout.ViewportVeil);
        }

        /// <summary>复用预制体的图标和字体，独立摆放三行文字，长描述限制在卡片正文区。</summary>
        private static (Image Icon, Text Title, Text Scope, Text Detail) BindCard(Button button)
        {
            Image icon = button.transform.Find("icon").GetComponent<Image>();
            Text detail = button.transform.Find("label").GetComponent<Text>();
            Text title = Instantiate(detail, button.transform, false);
            Text scope = Instantiate(detail, button.transform, false);
            title.name = "rewardTitle";
            scope.name = "rewardScope";
            icon.preserveAspect = true;
            Place(icon.rectTransform, .27f, .62f, .73f, .96f);
            SetupCaption(title, .46f, .62f, 36);
            SetupCaption(scope, .33f, .46f, 25);
            scope.color = new Color32(19, 85, 78, 255);
            SetupCaption(detail, .07f, .31f, 27);
            return (icon, title, scope, detail);
        }

        /// <summary>让该行文字随卡片缩放。长文案允许在预设字号范围内缩小。</summary>
        private static void SetupCaption(Text text, float bottom, float top, int size)
        {
            Place(text.rectTransform, .07f, bottom, .93f, top);
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.fontSize = size;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = size - 6;
            text.resizeTextMaxSize = size;
            text.raycastTarget = false;
        }

        /// <summary>按卡片归一化坐标定位一个控件，不依赖屏幕像素。</summary>
        private static void Place(RectTransform rect, float left, float bottom, float right, float top)
        {
            rect.anchorMin = new Vector2(left, bottom);
            rect.anchorMax = new Vector2(right, top);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        /// <summary>用类型提示区分当章选择、后续手牌和永久成长；实际数值来自现有奖励定义。</summary>
        protected override void OnRefreshView()
        {
            if (Data == null || Data.Options == null)
            {
                return;
            }
            for (int i = 0; i < _cards.Length; i++)
            {
                RewardDef reward = Data.Options[i];
                int category = (int)reward.Kind;
                var card = _cards[i];
                Sprite icon = rewardIcons != null && category < rewardIcons.Length ? rewardIcons[category] : null;
                card.Icon.sprite = icon;
                // 旧资源包里的通用对勾不能当成尚未领取的奖励图标。
                card.Icon.enabled = icon != null && icon != claimedIcon && icon.name != "UI_Setting_Checkmark";
                card.Title.text = reward.Title;
                card.Scope.text = reward.Kind switch
                {
                    RewardKind.TeamBoost => "远征永久强化",
                    RewardKind.DuplicateCard => "下一章获得",
                    RewardKind.NewPiece => "加入手牌池",
                    _ => "消耗道具"
                };
                card.Detail.text = reward.Description;
                if (_bags != null)
                {
                    RefreshBag(i, reward);
                }
            }
        }

        /// <summary>成功选牌触发下一章时，让对应卡片带着领取反馈离场。普通关闭立即结束。</summary>
        protected override void PlayCloseTransition(Action onDone)
        {
            if (_selected < 0)
            {
                onDone();
                return;
            }
            var card = _cards[_selected];
            card.Scope.text = "已领取";
            if (claimedIcon != null)
            {
                card.Icon.sprite = claimedIcon;
                card.Icon.enabled = true;
            }
            if (_bags != null)
            {
                OpenSeal(onDone);
                return;
            }
            RevUIAnim.Play(this, RevUIAnimPreset.FadeOut, .34f, onDone, owner: this);
        }

        /// <summary>退场完成或战斗域回收时，把领取反馈的生命周期交还给章节流程。</summary>
        protected override void OnClose()
        {
            _motion?.Kill(false);
            _motion = null;
            RevServices.Get<GameFlow>()?.ClearChapterRewardReceipt(this);
        }

        /// <summary>领取奖励前先查下一章存档。有旧档时由玩家决定是否继续当前旅程。</summary>
        private void Claim(int index)
        {
            if (_selected >= 0)
            {
                return;
            }
            if (!RevServices.GetRequired<GameFlow>().RequestCampaignContinuation(() => CommitClaim(index)))
            {
                CommitClaim(index);
            }
        }

        /// <summary>先登记领取反馈，再交给远征流程安排换章。接单失败时恢复卡片选择。</summary>
        private void CommitClaim(int index)
        {
            if (RevUI.Get<RewardPanel>() != this || _selected >= 0)
            {
                return;
            }
            _selected = index;
            var flow = RevServices.GetRequired<GameFlow>();
            flow.ShowChapterRewardReceipt(this);
            if (!RevLogic.Get<BattleLogic>().ChooseReward(index))
            {
                _selected = -1;
                flow.ClearChapterRewardReceipt(this);
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>回读实际包装、三张图标与选择锁。只读状态不会推进对局。</summary>
        internal string FoilStatus()
        {
            return _bags == null ? "fallback" : $"ready={IsOpened}, selected={_selected}, " +
                $"crests={_bags[0].Crest}/{_bags[1].Crest}/{_bags[2].Crest}, receipt={ShowingReceipt}";
        }

        /// <summary>读取包装实际图标格或旧版精灵及标签，供剧情状态 GM 检查。</summary>
        internal object CardsForCheck()
        {
            var items = new object[_cards.Length];
            for (int i = 0; i < items.Length; i++)
            {
                var card = _cards[i];
                items[i] = new Dictionary<string, object>
                {
                    ["icon"] = _bags != null ? "RewardCrests_" + _bags[i].Crest :
                        card.Icon.isActiveAndEnabled && card.Icon.sprite != null ? card.Icon.sprite.name : "",
                    ["title"] = card.Title.text, ["scope"] = card.Scope.text
                };
            }
            return items;
        }
#endif

        /// <summary>领取左侧奖励。</summary>
        [RevButtonClick("choice0")]
        private void OnFirst()
        {
            Claim(0);
        }
        /// <summary>领取中间奖励。</summary>
        [RevButtonClick("choice1")]
        private void OnSecond()
        {
            Claim(1);
        }
        /// <summary>领取右侧奖励。</summary>
        [RevButtonClick("choice2")]
        private void OnThird()
        {
            Claim(2);
        }
    }
}
