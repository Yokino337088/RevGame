// ============================================================
// PreparePanel.cs —— 准备阶段的手牌与准备按钮。
// 装配、显示、操作分开：OnBindView 接线，OnRefreshView 读服务画屏，点击只向 Logic 提交请求。
// 服务统一扣牌，避免「界面扣了牌，但棋盘没有落子」的两份数据不一致。
// ============================================================
using System;
using RevGame.Core;
using RevGame.Data;
using RevGame.Flow;
using RevGame.Services;
using Revolution;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>准备面板负责装配显示与按钮，业务状态从所属流程读取。</summary>
    [RevUIPanel(RevResPath.UI_Panel, RevUILayer.Normal, CacheMode = RevUICacheMode.DestroyOnClose)]
    public sealed class PreparePanel : RevUIPanel
    {
        /// <summary>由面板绑定阶段填入的提示文字控件引用。</summary>
        [RevBind]
        private Text _hintText;
        /// <summary>普通提示的底板，教学时与普通提示一起隐藏。</summary>
        private UnityEngine.GameObject _hintPlate;
        /// <summary>复用的禁用手牌点击反馈，和准备面板同寿命。</summary>
        private Action<int> _rejectedTutorialCard;
        /// <summary>由面板绑定阶段填入的就绪按钮控件引用。</summary>
        [RevBind]
        private Button _btnReady;
        /// <summary>由面板绑定阶段填入的跳过按钮控件引用。</summary>
        [RevBind]
        private Button _btnSkip;
        /// <summary>缓存末轮跳过按钮的标题，按业务许可与实际加成更新。</summary>
        private Text _skipLabel;
        /// <summary>由面板绑定阶段填入的眼位按钮控件引用。</summary>
        [RevBind]
        private Button _btnEye;
        // RevBind 按字段名寻找 btnRefresh 节点，预制体由项目 MCP 装配工具生成。
        [RevBind] private Button _btnRefresh;
        // 仅本次重画使用翻牌；普通血量/选择刷新不能反复重启动画。
        private bool _refreshAnimation;
        /// <summary>保存手牌的一组值，由远征战斗界面按索引使用。</summary>
        private CardItem[] _cards;
        /// <summary>开始战斗按钮的文字，绑定时从现有预制体取一次。</summary>
        private Text _readyLabel;
        /// <summary>刷新手牌按钮的文字，绑定时从现有预制体取一次。</summary>
        private Text _refreshLabel;
        /// <summary>眼位石按钮的文字，节点可能隐藏，绑定时一并取到。</summary>
        private Text _eyeLabel;
        /// <summary>上次提示的剩余次数、操作文案和错误。默认值要求首次刷新。</summary>
        private (int remaining, string prompt, string error) _hintStamp;
        /// <summary>上次的准备提示状态。-2 缺少棋子，-1 等待教学，0 可开战，正数为剩余秒数。</summary>
        private int _shownReadySeconds = int.MinValue;
        /// <summary>上次在开战按钮上展示的剩余可布置枚数，零表示无需提示。</summary>
        private int _shownReadyRemaining;
        /// <summary>上次展示的手牌数，未绘制时是 int.MinValue。</summary>
        private int _shownHandCount = int.MinValue;
        /// <summary>上次显示的眼位石数量，未绘制时是 int.MinValue。</summary>
        private int _shownEyeStones = int.MinValue;
        /// <summary>跟踪远征战斗界面的任一手牌翻动中是否成立。</summary>
        private bool AnyCardFlipping
        {
            get
            {
                foreach (CardItem card in _cards)
                {
                    if (card.IsFlipping)
                    {
                        return true;
                    }
                }
                return false;
            }
        }
        /// <summary>准备和刷新共用侧栏宽度，保留两端圆角和短高光。编辑器也能在离屏副本上应用此排版。</summary>
        public void FitPreparationButtons()
        {
            AgentButtonCaps.Fit(transform.Find("btnReady"), .55f);
            AgentButtonCaps.Fit(transform.Find("btnRefresh"), .55f);
        }

        /// <summary>先保护按钮端帽，再装配按压反馈、设计框和卡槽，后续刷新复用同一组节点。</summary>
        protected override void OnBindView()
        {
            FitPreparationButtons();
            ButtonFeedback.Attach(transform, "btnReady", "btnRefresh", "btnEye", "btnSkip");
            // 左侧课题提示靠上，右侧准备按钮靠下。手牌跟随棋盘设计框。
            GameMobileLayout.EnableBoardFrame(transform, leftNodes: null, rightNodes: null,
                topNodes: new[] { "hintPlate", "hintText" },
                bottomNodes: new[] { "btnReady", "btnRefresh", "btnEye", "btnSkip" });
            _cards = GetComponentsInChildren<CardItem>(true);
            foreach (CardItem card in _cards)
            {
                card.BindFoil();
            }
            _hintPlate = transform.Find("hintPlate")?.gameObject;
            _rejectedTutorialCard = OnRejectedTutorialCard;
            _readyLabel = _btnReady.GetComponentInChildren<Text>(true);
            _readyLabel.resizeTextMinSize = 22;
            _readyLabel.resizeTextMaxSize = _readyLabel.fontSize;
            _readyLabel.resizeTextForBestFit = true;
            _skipLabel = _btnSkip.GetComponentInChildren<Text>(true);
            _refreshLabel = _btnRefresh.GetComponentInChildren<Text>(true);
            _eyeLabel = _btnEye.GetComponentInChildren<Text>(true);
            // 六槽按钮随预制体一同装配，由方法特性接线；点击时读取当前 CardId。
        }
        /// <summary>每次打开从真实准备状态重新绘制文字，计时和事件仍跟随当前面板。</summary>
        protected override void OnOpen()
        {
            _hintStamp = default;
            _shownReadySeconds = _shownHandCount = _shownEyeStones = int.MinValue;
            ResetRoundCards();
            RevTimer.Every(0.25f, RefreshView, owner: this);
            // ★ Close 会自动摘掉 owner 事件，复用时 OnBindView 不重跑，因此每次打开重新订阅。
            RevEvent.AddEventListener(Events.HandRerolled, OnHandRerolled, owner: this);
            RevEvent.AddEventListener(Events.HandChanged, RefreshView, owner: this);
            RevEvent.AddEventListener(Events.SelectionChanged, RefreshView, owner: this);
            RevEvent.AddEventListener<int>(Events.PhaseEnterPrepare, OnPrepare, owner: this);
        }
        /// <summary>复位回合手牌。</summary>
        private void ResetRoundCards()
        {
            _refreshAnimation = false;
            // 保留 OnBindView 中“含隐藏项”的全部六槽，不因旧回合只剩一张而缩短缓存。
            // 每次开面板都主动清旧动画并逐槽重新绘制，不能等待某个旧翻牌回调来刷新。
            foreach (CardItem card in _cards)
            {
                card.ResetForRound();
            }
        }
        /// <summary>在准备回调中更新远征战斗界面相关状态。</summary>
        private void OnPrepare(int round)
        {
            ResetRoundCards();
            RefreshView();
        }
        /// <summary>面板关闭时收尾本页持有的显示状态和监听。</summary>
        protected override void OnClose()
        {
            RevTimer.CancelAllOf(this);
            ResetRoundCards();
        }
        /// <summary>根据实际手牌和准备状态更新显示，相同文字输入直接沿用上次的结果。</summary>
        protected override void OnRefreshView()
        {
            IBattleService battle = RevServices.GetRequired<IBattleService>();
            var lesson = RevLogic.Get<TutorialLogic>();
            bool guided = lesson != null && lesson.Active;
            if (_hintText.gameObject.activeSelf == guided)
            {
                _hintText.gameObject.SetActive(!guided);
            }
            if (_hintPlate != null && _hintPlate.activeSelf == guided)
            {
                _hintPlate.SetActive(!guided);
            }
            if (!guided)
            {
                RefreshHint(battle);
            }

            // 教学浮层和真实按钮共用同一张可用手牌，点其他牌只显示本步提示。
            int tutorialCard = guided ? lesson.SelectableCardId : 0;
            for (int i = 0; i < _cards.Length; i++)
            {
                var card = i < battle.Hand.Count ? battle.Hand[i] : null;

                if (_refreshAnimation && card != null)
                {
                    _cards[i].FlipTo(card, battle.SelectedCardId, i * 0.055f, RefreshView);
                }
                else
                {
                    _cards[i].Show(card, battle.SelectedCardId);
                }
                _cards[i].SetSelectionAllowed(!guided || (card != null && card.Id == tutorialCard),
                    guided ? _rejectedTutorialCard : null);
            }
            bool flipping = AnyCardFlipping;
            // 教学由域内计时器开战。普通准备期继续显示服务计算的实际增益等待。
            int readySeconds = guided ? (lesson.Step == TutorialStep.Ready ? -3 : -1)
                : !battle.HasDeployedPlayerPieces ? -2 : battle.PreparationWaitSeconds;
            _btnReady.interactable = battle.Phase == GamePhase.Prepare && !flipping && readySeconds == 0;
            // 翻牌也会切换禁用底色，不能只跟随倒计时刷新字色。
            _readyLabel.color = _btnReady.interactable ? new UnityEngine.Color32(255,249,223,255) : new UnityEngine.Color32(55,85,76,255);
            int readyRemaining = readySeconds == 0 && battle.Chapter == 1 && battle.Round == 1
                ? Math.Min(battle.CardsRemaining, battle.Hand.Count) : 0;
            if (_shownReadySeconds != readySeconds || _shownReadyRemaining != readyRemaining)
            {
                _readyLabel.text = readySeconds switch
                {
                    -3 => "1 秒后自动开战",
                    -2 => "先落一颗棋子",
                    -1 => "完成引导后开战",
                    0 => readyRemaining > 0 ? $"开始战斗\n还可布置 {readyRemaining} 枚棋子" : "开始战斗",
                    _ => "增益抵达 " + readySeconds + "秒"
                };
                _shownReadySeconds = readySeconds;
                _shownReadyRemaining = readyRemaining;
            }

            int handCount = battle.Hand.Count;
            _btnRefresh.interactable = !guided && handCount > 0 && !flipping;
            if (_shownHandCount != handCount)
            {
                _refreshLabel.text = handCount == 0 ? "手牌已用完" : "刷新手牌（" + handCount + "张）";
                _shownHandCount = handCount;
            }

            bool showSkip = battle.Round == Balance.NormalRoundsPerChapter && battle.Phase == GamePhase.Prepare && !guided;
            _btnSkip.gameObject.SetActive(showSkip);
            if (showSkip)
            {
                bool allowed = battle.SkipRoundBlockReason.Length == 0;
                _btnSkip.interactable = allowed && !flipping;
                string label = allowed ? "直达 Boss · 攻击 +" + ConfigText.Percent(Balance.RoundSkipAttackBonus) : "已落子 · 无法跳过";
                if (_skipLabel.text != label)
                {
                    _skipLabel.text = label;
                }
            }
            int eyeStones = battle.EyeStones;
            _btnEye.gameObject.SetActive(eyeStones > 0);
            if (_shownEyeStones != eyeStones)
            {
                _eyeLabel.text = "眼位石 ×" + eyeStones;
                _shownEyeStones = eyeStones;
            }
        }

        /// <summary>触摸禁用的教学牌时复用选牌门禁，由教学逻辑显示当前操作提示。</summary>
        private void OnRejectedTutorialCard(int id)
        {
            RevLogic.Get<BattleLogic>()?.SelectCard(id);
        }

        /// <summary>按业务输入构造准备提示，额度或手牌用尽后引导换位和开战。</summary>
        private void RefreshHint(IBattleService battle)
        {
            bool eye = battle.EyeStoneSelected;
            bool handUnavailable = battle.CardsRemaining <= 0 || battle.Hand.Count == 0;
            string prompt = eye ? "点击金色亮格补眼；没有亮格时可保留眼位石"
                : battle.SelectedPieceId != 0 ? "点空格调整位置（免费）"
                : handUnavailable ? "可以调整棋子位置，准备好后开战"
                : battle.SelectedCardId == 0 ? "先选手牌，再点棋盘；也可以点己方棋子换位" : FirstPlacementHint(battle);
            var stamp = (remaining: eye ? 0 : battle.CardsRemaining, prompt, error: eye ? "" : battle.LastError ?? "");
            if (_hintStamp == stamp)
            {
                return;
            }

            string text = eye ? prompt : "剩余落子 " + stamp.remaining + " 次  ·  " + prompt;
            if (stamp.error.Length > 0)
            {
                text += "\n" + stamp.error;
            }
            _hintText.text = text;
            _hintStamp = stamp;
        }

        /// <summary>首章首次落子前按当前手牌给一句站位建议，落子后恢复通用绿圈说明。</summary>
        private static string FirstPlacementHint(IBattleService battle)
        {
            const string fallback = "点可落子的绿色亮格放置棋子";
            // 回合增益可以预放棋子，仍以玩家是否消耗落子额度判断第一次布阵。
            if (battle.Chapter != 1 || battle.Round != 1 || battle.CardsRemaining != Consts.MaxCardsPerRound)
            {
                return fallback;
            }
            foreach (var card in battle.Hand)
            {
                if (card.Id != battle.SelectedCardId)
                {
                    continue;
                }
                return card.Kind switch
                {
                    PieceKind.Shield => "鸦鸦：点绿色亮格，把盾战放在靠敌人的前排",
                    PieceKind.MageFire => "鸦鸦：点绿色亮格，把火法放在前排身后",
                    PieceKind.Archer or PieceKind.Crossbow => "鸦鸦：点绿色亮格，让远程棋子从后排攻击",
                    PieceKind.Swordman or PieceKind.HeavySword => "鸦鸦：点绿色亮格，让近战棋子和前排互相照应",
                    _ => fallback
                };
            }
            return fallback;
        }

        /// <summary>在手牌已重抽回调中更新远征战斗界面相关状态。</summary>
        private void OnHandRerolled()
        {
            _refreshAnimation = true;
            RefreshView();
            _refreshAnimation = false;
        }
        /// <summary>在刷新点击回调中更新远征战斗界面相关状态。</summary>
        [RevButtonClick("btnRefresh")]
        private void OnRefreshClick()
        {
            if (!AnyCardFlipping)
            {
                RevLogic.Get<BattleLogic>().RefreshHand();
            }
        }

        /// <summary>六个固定槽位由框架反射接线；读取槽内当前牌编号，不捕获上一轮的手牌数据。</summary>
        [RevButtonClick("card0")]
        private void OnCard0(string nodeName)
        {
            SelectCardSlot(nodeName);
        }
        /// <summary>收到手牌 1 后把操作转交 SelectCardSlot，由它统一推进远征战斗界面。</summary>
        [RevButtonClick("card1")]
        private void OnCard1(string nodeName)
        {
            SelectCardSlot(nodeName);
        }
        /// <summary>收到手牌 2 后把操作转交 SelectCardSlot，由它统一推进远征战斗界面。</summary>
        [RevButtonClick("card2")]
        private void OnCard2(string nodeName)
        {
            SelectCardSlot(nodeName);
        }
        /// <summary>收到手牌 3 后把操作转交 SelectCardSlot，由它统一推进远征战斗界面。</summary>
        [RevButtonClick("card3")]
        private void OnCard3(string nodeName)
        {
            SelectCardSlot(nodeName);
        }
        /// <summary>收到手牌 4 后把操作转交 SelectCardSlot，由它统一推进远征战斗界面。</summary>
        [RevButtonClick("card4")]
        private void OnCard4(string nodeName)
        {
            SelectCardSlot(nodeName);
        }
        /// <summary>收到手牌 5 后把操作转交 SelectCardSlot，由它统一推进远征战斗界面。</summary>
        [RevButtonClick("card5")]
        private void OnCard5(string nodeName)
        {
            SelectCardSlot(nodeName);
        }
        /// <summary>只把真实卡号交给战斗逻辑，服务接受后由选中事件驱动金边，不提前移动按钮。</summary>
        private void SelectCardSlot(string nodeName)
        {
            foreach (CardItem card in _cards)
            {
                if (card.name == nodeName && card.CardId != 0 && !card.IsFlipping)
                {
                    RevLogic.Get<BattleLogic>().SelectCard(card.CardId);
                    return;
                }
            }
        }
        /// <summary>在就绪点击回调中更新远征战斗界面相关状态。</summary>
        [RevButtonClick("btnReady")]
        private void OnReadyClick()
        {
            if (!AnyCardFlipping)
            {
                RevLogic.Get<BattleLogic>().BeginBattle();
            }
        }

        /// <summary>提交末轮跳过；动画及业务门禁在真实点击时仍然复核。</summary>
        [RevButtonClick("btnSkip")]
        private void OnSkipClick()
        {
            if (!AnyCardFlipping)
            {
                RevLogic.Get<BattleLogic>().SkipRound();
            }
        }
        /// <summary>在眼位点击回调中更新远征战斗界面相关状态。</summary>
        [RevButtonClick("btnEye")]
        private void OnEyeClick()
        {
            RevLogic.Get<BattleLogic>().SelectEyeStone();
        }
        /// <summary>面板释放时归还自己持有的资源并解除绑定。</summary>
        protected override void OnRelease()
        {
            foreach (CardItem card in _cards)
            {
                card.Release();
            }
        }
    }
}
