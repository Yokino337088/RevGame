using System;
using System.Collections.Generic;
using System.Linq;
using RevGame.Data;
using RevGame.Flow;
using RevGame.Pvp.Networking;
using RevGame.UI;
using RevGame.View;
using Revolution;
using UnityEngine;
using UnityEngine.UI;
using DG.Tweening;

namespace RevGame.Pvp
{
    /// <summary>
    /// 九路围棋对局HUD。四选一入口、服务器匹配和局域网发现由独立面板承载。
    /// 装配、落屏、交互转发各守一个职责；规则、配对、时钟和棋谱都由 PvpService 持有。
    /// 面板只拥有棋盘的对象池租约和刷新计时器；退出后迟到的加载回调必须归还，不能污染下一次进入。
    /// </summary>
    [RevUIPanel("UI/Panel/Pvp", RevUILayer.Normal)]
    public sealed partial class PvpPanel : RevUIPanel
    {
        /// <summary>面板随包持有的画境控件合图。</summary>
        [SerializeField] private Texture2D themeSheet;
        /// <summary>背景选择器与本面板同寿命，复用时只需收起窗口。</summary>
        private PvpThemePicker _themePicker;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>只允许从当前可见入口检查或切换主题。</summary>
        internal string ThemeControl(int command)
        {
            return _themePicker != null && _themePicker.Launcher.activeInHierarchy
                ? _themePicker.Inspect(command) : "背景入口未显示";
        }
#endif

        // 对局两侧各自使用实际安全宽度；顶部计时与棋盘下方的三个操作留在设计框内。
        private static readonly string[] LeftSidebarPaths =
        {
            "controls/back", "controls/reconnect", "controls/agent", "controls/agentSettings",
            "controls/DuelChallenge", "controls/DuelTest", "boardToast", "tutorialControls/tutorialExit", "tutorialControls/tutorialRetry"
        };
        /// <summary>保存右侧 Sidebar 路径的一组值，由对战界面按索引使用。</summary>
        private static readonly string[] RightSidebarPaths =
        {
            "themeSettings", "controls/toggleHints", "yayaPortrait", "yayaBubble", "scoring", "result"
        };
        /// <summary>随安全顶边定位的棋局状态栏，棋盘和讲解继续共用中间设计框。</summary>
        private static readonly string[] TopAnchorPaths = { "top", "themeSettings" };
        /// <summary>玩家常按的按钮和胜率栏随安全底边定位，保持同组间距。</summary>
        private static readonly string[] BottomAnchorPaths =
        {
            "winRate", "controls/back", "controls/agent", "controls/agentSettings", "controls/toggleHints",
            "controls/pass", "controls/pass", "controls/resign", "controls/hint",
            "tutorialControls/tutorialExit", "tutorialControls/tutorialRetry",
            "tutorialControls/tutorialPass", "tutorialControls/tutorialConfirmScore"
        };

        /// <summary>联机邀请专用卡片，由对局预制体引用对战图集中的正式图片。</summary>
        [SerializeField] private Sprite dialogCardSprite;

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>验收时检查实际参与四边适配的围棋控件，角落节点只测一次。</summary>
        private static readonly string[] MatchLayoutPaths = LeftSidebarPaths.Concat(RightSidebarPaths)
            .Concat(TopAnchorPaths).Concat(BottomAnchorPaths).Distinct().ToArray();

        /// <summary>只读对局的实际控制区。菜单或切场时没有可测棋盘，直接返回空。</summary>
        internal object BoardLayoutSnapshot()
        {
            return _battleVisible && _board != null ? _board.InspectControls(transform, MatchLayoutPaths) : null;
        }
#endif

        /// <summary>绑定结果底色和联机邀请小窗，再读取设计坐标和全屏背景路径。</summary>
        protected override void OnBindView()
        {
            FitActionButtons();
            RevGame.UI.ButtonFeedback.Attach(transform, "controls/pass", "controls/resign", "controls/hint", "controls/toggleHints",
                "scoring/resume", "result/replayPrevious", "result/replayNext", "result/replayExit", "result/newGame",
                "controls/back", "controls/agentSettings", "controls/agent");
            GameMobileLayout.UseBlackBackdrop(_defeat.transform.Find("backdrop").GetComponent<Image>());
            BindOutcomeTitle();
            _leftSeat = new SeatDisplay(transform.Find("top/leftSeat"));
            _rightSeat = new SeatDisplay(transform.Find("top/rightSeat"));
            _rail = transform.Find("controls/rail").gameObject;
            if (themeSheet != null)
            {
                _themePicker = new PvpThemePicker(transform, themeSheet, ink => _board?.SwitchTheme(ink));
                _themePicker.Launcher.SetActive(false);
            }
            BindAnalysisHud();
            BindTutorialHud();
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            BindDuelTestButton();
#endif
            BindDialogCard(_invite, _invitationText, dialogCardSprite);
            // 动态按钮先创建，再捕获设计锚点。横向仍按侧栏展开，平板多出的高度由上下边缘控件使用。
            GameMobileLayout.EnableBoardFrame(transform, LeftSidebarPaths, RightSidebarPaths,
                TopAnchorPaths, BottomAnchorPaths, "outcomeBackdrop", "defeat/backdrop",
                "themeOverlay/" + GameMobileLayout.ViewportVeil, "invite/" + GameMobileLayout.ViewportVeil);
        }

        /// <summary>邀请、数子与败局按钮随父节点变化，保留底板圆角。挑战按钮含棋子图案，整图等比适配。</summary>
        private void FitActionButtons()
        {
            // 数子卡原画四角过圆，改用同一张图的直边和中央装饰拼成矩形，按钮仍独立绘制。
            transform.Find("scoring").gameObject.AddComponent<PvpScoreFrame>();
            PvpRoundedSprite.Fit(transform.Find("invite/accept").GetComponent<Image>());
            PvpRoundedSprite.Fit(transform.Find("invite/decline").GetComponent<Image>());
            PvpRoundedSprite.Fit(transform.Find("defeat/closeDefeat").GetComponent<Image>());
            PvpRoundedSprite.Fit(transform.Find("scoring/resume").GetComponent<Image>());
            PvpRoundedSprite.Fit(transform.Find("scoring/confirmScore").GetComponent<Image>());
            transform.Find("controls/DuelChallenge").GetComponent<Image>().preserveAspect = true;
        }

#if UNITY_EDITOR
        /// <summary>在离屏副本上复用正式按钮与邀请卡排版，不建立实际对局。</summary>
        public void PreviewActionButtons(bool invitation)
        {
            FitActionButtons();
            if (invitation)
            {
                Transform dialog = transform.Find("invite");
                Text label = dialog.Find("text").GetComponent<Text>();
                BindDialogCard(dialog.gameObject, label, dialogCardSprite);
                label.text = "来自 小满 的围棋邀请";
                dialog.gameObject.SetActive(true);
                dialog.SetAsLastSibling();
            }
        }
#endif

        /// <summary>在小窗的正文和按钮后放置新版卡片，框外由全屏透明面拦截对棋盘的点击。</summary>
        private static void BindDialogCard(GameObject dialog, Text label, Sprite paper)
        {
            if (dialog == null || !dialog.TryGetComponent(out Image _))
            {
                return;
            }

            GameMobileLayout.SeparateViewportVeil(dialog.transform, showBackground: false);
            var card = new GameObject("card", typeof(RectTransform), typeof(Image)) { layer = dialog.layer };
            var picture = card.GetComponent<Image>();
            picture.rectTransform.SetParent(dialog.transform, false);
            PvpTutorialControls.SetRect(picture.rectTransform, .215f, .24f, .785f, .755f);
            picture.sprite = paper;
            picture.preserveAspect = true;
            // 老资源包还没有新版引用，使用 Unity 自带的米白色矩形维持正文对比度。
            picture.color = paper == null ? new Color32(244, 227, 200, 255) : Color.white;
            picture.raycastTarget = false;
            label.color = new Color32(59, 36, 22, 255);
            // 画在透明输入面上方、文字和按钮下方，原有控件位置和绑定路径继续使用。
            picture.transform.SetSiblingIndex(1);
        }

        /// <summary>左侧强制决斗按钮。仅当业务允许且没有其它弹窗遮挡时显示。</summary>
        [RevBind("controls/DuelChallenge")] private Button _duelButton;
        /// <summary>本次提示的弹出和短震动，隐藏或关窗时终止。</summary>
        private Sequence _duelEntrance;
        /// <summary>只在提示可见时循环的轻微呼吸动画。</summary>
        private Tween _duelPulse;

        /// <summary>请求当前房间权威切入决斗。拒绝时保留当前棋盘，让玩家可以继续操作。</summary>
        [RevButtonClick("controls/DuelChallenge")]
        private void ChallengeDuelFromPanel()
        {
            if (!Service.ChallengeDuel())
            {
                PopToast("当前无法发起决斗，请稍后重试");
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        // 开发测试控件和面板同寿命，不写入正式 AB 或影响原战术挑战控件。
        private Button _duelTestButton;

        /// <summary>绑定决斗测试按钮。</summary>
        private void BindDuelTestButton()
        {
            _duelTestButton = Instantiate(_resign, _resign.transform.parent);
            PvpRoundedSprite.Fit(_duelTestButton.image);
            _duelTestButton.name = "DuelTest";
            _duelTestButton.onClick = new Button.ButtonClickedEvent();
            _duelTestButton.onClick.AddListener(TestDuelFromPanel);
            _duelTestButton.GetComponentInChildren<Text>().text = "决斗测试";
            var rect = (RectTransform)_duelTestButton.transform;
            // 放在左侧联机重连按钮上方，避开棋盘、Agent 按钮和原有战术挑战。
            rect.anchorMin = new Vector2(.025f, .56f);
            rect.anchorMax = new Vector2(.20f, .64f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            _duelTestButton.gameObject.SetActive(false);
        }

        // 面板转发测试动作，只有权威回执才能触发换场。
        private void TestDuelFromPanel()
        {
            if (!Service.TestDuel())
            {
                PopToast(Service.DuelError.Length == 0 ? "决斗请求未发出，请检查连接后重试" : Service.DuelError);
                return;
            }
            PopToast("正在请求决斗…");
        }
#endif

        /// <summary>资格变化时启动一次出现动画，之后保持一个呼吸 Tween，状态相同不重启。</summary>
        private void RefreshDuelChallenge()
        {
            bool visible = _opening && !IsModalOpen && !ChatCoversControls && Service.CanChallengeDuel;
            if (_duelButton == null || _duelButton.gameObject.activeSelf == visible)
            {
                return;
            }
            StopDuelChallenge();
            _duelButton.gameObject.SetActive(visible);
            if (visible)
            {
                Transform target = _duelButton.transform;
                target.localScale = Vector3.one * .72f;
                // 震动只驱动局部旋转，窗口调整安全区时仍可独立写入锚点位置。
                _duelEntrance = DOTween.Sequence()
                    .Append(target.DOScale(1, .28f).SetEase(Ease.OutBack))
                    .Join(target.DOShakeRotation(.30f, new Vector3(0, 0, 7), 12))
                    .SetUpdate(true).SetRecyclable(false);
                _duelPulse = target.DOScale(1.055f, .65f).SetDelay(.31f)
                    .SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true).SetRecyclable(false);
            }
        }

        /// <summary>隐藏、关闭和销毁共用清理。结束后恢复原比例和角度，下次打开从同一姿态开始。</summary>
        private void StopDuelChallenge()
        {
            _duelEntrance?.Kill(false);
            _duelEntrance = null;
            _duelPulse?.Kill(false);
            _duelPulse = null;
            if (_duelButton != null)
            {
                _duelButton.transform.localScale = Vector3.one;
                _duelButton.transform.localRotation = Quaternion.identity;
            }
        }

        /// <summary>预制体中 top/title 的文字控件，用来显示标题。</summary>
        [RevBind("top/title")] private Text _title;
        /// <summary>预制体中 top/black 的文字控件，用来显示黑方。</summary>
        [RevBind("top/black")] private Text _black;
        /// <summary>预制体中 top/white 的文字控件，用来显示白方。</summary>
        [RevBind("top/white")] private Text _white;
        /// <summary>预制体中 top/turn 的文字控件，用来显示手番。</summary>
        [RevBind("top/turn")] private Text _turn;
        /// <summary>预制体中 controls/pass 对应的虚手按钮，面板绑定时装配。</summary>
        [RevBind("controls/pass")] private Button _pass;
        /// <summary>当前停手是让出回合还是进入数子的按钮文字。</summary>
        [RevBind("controls/pass/label")] private Text _passLabel;
        /// <summary>返回按钮在退房进行期间按房间快照禁用。</summary>
        [RevBind("controls/back")] private Button _back;
        /// <summary>预制体中 controls/resign 对应的认输按钮，面板绑定时装配。</summary>
        [RevBind("controls/resign")] private Button _resign;
        /// <summary>预制体中 controls/hint 对应的提示按钮，面板绑定时装配。</summary>
        [RevBind("controls/hint")] private Button _hint;
        /// <summary>预制体中 controls/hint/label 的文字控件，用来显示提示标签。</summary>
        [RevBind("controls/hint/label")] private Text _hintLabel;
        /// <summary>预制体中 controls/toggleHints 对应的切换提示按钮，面板绑定时装配。</summary>
        [RevBind("controls/toggleHints")] private Button _toggleHints;
        /// <summary>预制体中 controls/toggleHints/label 的文字控件，用来显示切换标签。</summary>
        [RevBind("controls/toggleHints/label")] private Text _toggleLabel;
        /// <summary>预制体中 controls/reconnect 对应的重连按钮，面板绑定时装配。</summary>
        [RevBind("controls/reconnect")] private Button _reconnect;
        /// <summary>预制体中 invite 对应的邀请节点，由面板在绑定阶段取得。</summary>
        [RevBind("invite")] private GameObject _invite;
        /// <summary>预制体中 invite/text 的文字控件，用来显示邀请。</summary>
        [RevBind("invite/text")] private Text _invitationText;
        /// <summary>预制体中 scoring 对应的数子节点，由面板在绑定阶段取得。</summary>
        [RevBind("scoring")] private GameObject _scoring;
        /// <summary>预制体中 scoring/text 的文字控件，用来显示数子。</summary>
        [RevBind("scoring/text")] private Text _scoringText;
        /// <summary>预制体中 scoring/confirmScore 对应的确认积分按钮，面板绑定时装配。</summary>
        [RevBind("scoring/confirmScore")] private Button _confirmScore;
        /// <summary>数子按钮展示当前要确认的座位，和服务的棋局快照同步。</summary>
        [RevBind("scoring/confirmScore/label")] private Text _confirmScoreLabel;
        /// <summary>预制体中 scoring/resume 对应的续接按钮，面板绑定时装配。</summary>
        [RevBind("scoring/resume")] private Button _resume;
        /// <summary>预制体中 result 对应的结果节点，由面板在绑定阶段取得。</summary>
        [RevBind("result")] private GameObject _result;
        /// <summary>预制体中 result/text 的文字控件，用来显示结果文案。</summary>
        [RevBind("result/text")] private Text _resultText;
        /// <summary>预制体中 result/replayPrevious 对应的上一个按钮，面板绑定时装配。</summary>
        [RevBind("result/replayPrevious")] private Button _previous;
        /// <summary>终局时提供独立的复盘入口，进入复盘后才显示上一步。</summary>
        [RevBind("result/replayPrevious/label")] private Text _previousLabel;
        /// <summary>预制体中 result/replayNext 对应的下一个按钮，面板绑定时装配。</summary>
        [RevBind("result/replayNext")] private Button _next;
        /// <summary>复盘到末步时随按钮禁用底切换字色。</summary>
        [RevBind("result/replayNext/label")] private Text _nextLabel;
        /// <summary>预制体中 result/replayExit 对应的回放退出按钮，面板绑定时装配。</summary>
        [RevBind("result/replayExit")] private Button _replayExit;
        /// <summary>预制体中 result/newGame 对应的新游戏按钮，面板绑定时装配。</summary>
        [RevBind("result/newGame")] private Button _newGame;
        /// <summary>终局左侧按钮标题，按当前是否复盘和是否为本地对局更新。</summary>
        [RevBind("result/replayExit/label")] private Text _replayExitLabel;
        /// <summary>终局右侧按钮标题，和可复用的对战类型保持一致。</summary>
        [RevBind("result/newGame/label")] private Text _newGameLabel;

        /// <summary>预制体中 controls/agent/label 的文字控件，用来显示 AI 助手标签。</summary>
        [RevBind("controls/agent/label")] private Text _agentLabel;
        /// <summary>预制体中 controls/agent 对应的 AI 助手按钮，面板绑定时装配。</summary>
        [RevBind("controls/agent")] private Button _agent;

        /// <summary>打开 AI 助手设置。</summary>
        [RevButtonClick("agentSettings")]
        private void OpenAgentSettings()
        {
            PvpAgentSettingsPanel.OpenSettings();
        }

        /// <summary>执行切换 AI 助手，处理本次对战界面操作。</summary>
        [RevButtonClick("agent")]
        private void ToggleAgent()
        {
            Run(() =>
            {
                if (Service.ModelMatch)
                {
                    Service.PauseModels(!Service.ModelPaused);
                }
                else
                {
                    Service.SetAgentControl(!Service.AgentControlsHumanSeat);
                }
                PopToast(Service.AgentStatus);
            });
        }

        /// <summary>保存棋盘，供对战界面读取。</summary>
        private PvpBoardView _board;
        /// <summary>保存立绘配置目录，供对战界面读取。</summary>
        [SerializeField] private YayaExpressionCatalog portraitCatalog;
        // 持有双眼和正式表情图集的租约，关闭面板时成对释放。
        private readonly List<GameSpriteAtlasService.ScopedAtlasLease> _matchAtlases = new List<GameSpriteAtlasService.ScopedAtlasLease>();
        /// <summary>保存匹配立绘，供对战界面读取。</summary>
        private GamePortraitScope _matchPortraits;
        /// <summary>棋局确认窗口由当前 PvP 域持有，串行处理不同来源的确认。</summary>
        private RevPopupQueue _confirmationQueue;
        /// <summary>当前确认窗口的唯一请求，过期按钮不能完成下一项。</summary>
        private RevPopupRequest _visibleConfirmation;
        /// <summary>当前对局票据持有的共用确认窗口，阶段变化和对局退场会撤销它。</summary>
        private GameConfirmation _confirmationDialog;
        /// <summary>跟踪对战界面的开场是否成立。</summary>
        private bool _opening;
        /// <summary>保存租约版本，供对战界面读取。</summary>
        private int _leaseVersion;
        /// <summary>保存反馈，供对战界面读取。</summary>
        private string _feedback = string.Empty;

        /// <summary>供对战界面执行业务操作和读取状态的服务引用。</summary>
        private PvpService Service
        {
            get
            {
                return RevServices.GetRequired<PvpService>();
            }
        }

        /// <summary>棋盘输入查询此值，确认框和全屏结算出现时阻止底层操作。</summary>
        public bool IsModalOpen
        {
            get
            {
                return _themePicker?.BlocksBoard == true || _pickerLayer != null || IsModalExceptPicker();
            }
        }

        /// <summary>本轮面板持有的房间显示与命令，框架关窗时自动解绑。</summary>
        private RevUIStateBinding<PvpService.PvpRoomSnapshot> _roomBinding;

        /// <summary>初始化这一轮 PvP 视图以及随域结束的确认队列。</summary>
        protected override void OnOpen()
        {
            _opening = true;
            _battleVisible = false;
            _battleTransition = false;
            _seenStatus = "";
            _leaseVersion++;
            _feedback = string.Empty;
            _confirmationQueue = new RevPopupQueue();
            _visibleConfirmation = null;
            ResetMatchFeedback();
            BindRoomCommands();
            // 文字每秒五次足够读秒显示；网络收包由独立的 PvP Logic 轮询，不能依赖面板是否显示。
            RevTimer.Every(.2f, TickPresentation, domain: RevTimeDomain.Unscaled, owner: this);
        }

        /// <summary>开始打开转场，在转场准备完成时通知面板框架。</summary>
        protected override void PlayOpenTransition(Action onDone)
        {
            RevUIAnim.Play(this, RevUIAnimPreset.FadeIn, .2f, onDone, owner: this);
        }

        /// <summary>开始关闭转场，在可释放界面时通知面板框架。</summary>
        protected override void PlayCloseTransition(Action onDone)
        {
            RevUIAnim.Play(this, RevUIAnimPreset.FadeOut, .15f, onDone, owner: this);
        }

        /// <summary>GameFlow 的过场屏障等待真实 AB 棋盘就绪；加载失败抛回流程，不假装已经可操作。</summary>
        public async RevTask PrepareAsync()
        {
            int version = _leaseVersion;
            var atlases = RevServices.GetRequired<GameSpriteAtlasService>();
            // 面板持有本局实际用到的图集。先等像素就绪，再让 GameFlow 撤掉转场遮挡。
            if (portraitCatalog == null)
            {
                throw new InvalidOperationException("九路围棋缺少鸦鸦表情目录");
            }
            var eyeAtlas = atlases.AcquireScopedAtlas("BoardStatus");
            _matchAtlases.Add(eyeAtlas);
            var agentAtlas = atlases.AcquireScopedAtlas("PvpAgent");
            _matchAtlases.Add(agentAtlas);
            _matchAtlases.Add(atlases.AcquireScopedAtlas("PvpDefeat"));
            for (int i = 0; i < _matchAtlases.Count; i++)
            {
                await _matchAtlases[i].WaitReadyAsync();
                if (!_opening || version != _leaseVersion)
                {
                    throw new OperationCanceledException("九路围棋资源加载已取消");
                }
            }
            var portraits = new GamePortraitScope();
            _matchPortraits = portraits;
            // PvP 只预载台词表和默认站姿用到的表情；策划新增表情仍由同一个目录校验编号。
            bool legacy = false;
            double portraitStart = Time.realtimeSinceStartupAsDouble;
            foreach (int id in RevDataTableManager.Get<PvpYayaLineTable>().All.Select(row => row.Expression).Append(26).Distinct())
            {
                var entry = portraitCatalog.Find(id);
                if (entry.Reference.IsSet)
                {
                    await portraits.WarmAsync(entry.Reference);
                }
                else
                {
                    legacy = true;
                }
                if (Time.realtimeSinceStartupAsDouble - portraitStart >= .0015)
                {
                    await RevTask.Yield();
                    portraitStart = Time.realtimeSinceStartupAsDouble;
                }
                if (!_opening || version != _leaseVersion)
                {
                    throw new OperationCanceledException("九路围棋立绘加载已取消");
                }
            }
            if (legacy)
            {
                foreach (string name in portraitCatalog.AtlasNames)
                {
                    await portraits.WarmAtlasAsync(name);
                }
            }
            if (!_opening || version != _leaseVersion)
            {
                throw new OperationCanceledException("九路围棋立绘加载已取消");
            }
            FrontFrameTrace.Mark("pvpPortraits");
            _idlePortrait = GetMatchPortrait(26);
            _portrait.sprite = _idlePortrait;
            bool returned = false;
            GamePoolRequests.GetAsync<PvpBoardView>(board =>
            {
                if (!_opening || version != _leaseVersion)
                {
                    if (board != null)
                    {
                        RevPool.Return(board);
                    }
                }
                else
                {
                    _board = board;
                }
                returned = true;
            });
            float deadline = Time.realtimeSinceStartup + 30;
            while (_opening && version == _leaseVersion && (!returned || (_board != null && !_board.Ready)))
            {
                if (Time.realtimeSinceStartup > deadline)
                {
                    throw new InvalidOperationException("九路围棋棋盘加载超时，请返回后重试。");
                }
                await RevTask.Yield();
            }
            if (!_opening || version != _leaseVersion || _board == null || !_board.Ready)
            {
                throw new InvalidOperationException("九路围棋棋盘未就绪或本次进入已取消。");
            }
            // 棋盘实例交付和首屏装饰分开提交，仍由原场景遮挡到内容全部可用。
            await RevTask.Yield();
            if (!_opening || version != _leaseVersion || _board == null)
            {
                throw new OperationCanceledException("九路围棋首屏已撤销");
            }
            _board.BindEyeFrames(eyeAtlas);
            BindAnalysisSkin(agentAtlas);
            // 棋盘就绪后才展示托管按钮，图集切片由当前面板管理。
            _mintButton = agentAtlas.GetPackedSprite("PvpAiMint");
            _board.gameObject.SetActive(false);
            _yayaLines = new PvpYayaLines(portraitCatalog);
            PrepareMatchSound();
            RefreshView();
        }

        /// <summary>读取匹配立绘。</summary>
        private Sprite GetMatchPortrait(int id)
        {
            var entry = portraitCatalog.Find(id);
            return entry.Reference.IsSet ? _matchPortraits.Get(entry.Reference) : entry.Sprite;
        }

        /// <summary>关闭时先解除立绘显示，再归还本次对局持有的图集租约。</summary>
        private void ReleaseMatchPortraits()
        {
            if (_matchPortraits == null)
            {
                return;
            }
            _portrait.sprite = null;
            _idlePortrait = null;
            _matchPortraits.Dispose();
            _matchPortraits = null;
        }

        /// <summary>依据对战或教学快照落屏，并区分终局入口、复盘导航和正式对局的操作许可。</summary>
        protected override void OnRefreshView()
        {
            // 结算、邀请和换场优先，窗口关闭时不影响服务端计时。
            if (_themePicker != null)
            {
                bool showTheme = !IsModalExceptPicker() && _pickerLayer == null && Menu != "Tutorial";
                Show(_themePicker.Launcher, showTheme);
                if (!showTheme)
                {
                    _themePicker.Close();
                }
            }
            if (_battleVisible && Menu == "Tutorial" && Service.Tutorial != null)
            {
                ShowSeats(false);
                RefreshTutorialHud(Service.Tutorial);
                return;
            }
            HideTutorialHud();
            RefreshDuelChallenge();
            PvpService service = Service;
            PvpService.PvpRoomSnapshot room = service.RoomSnapshot;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            _presentedRoom = room;
            Show(_duelTestButton.gameObject, !IsModalOpen && !ChatCoversControls && service.CanTestDuel);
#endif
            _roomBinding?.Refresh();
            bool hasGame = room.HasGame;
            transform.Find("top").gameObject.SetActive(hasGame);
            bool playing = room.Phase == GoPhase.Playing;
            bool expanding = room.Phase == GoPhase.Expanding;
            bool scoring = room.Phase == GoPhase.Scoring;
            bool finished = room.Phase == GoPhase.Finished;
            bool localGame = service.Mode == PvpConnectionMode.Local;
            Show(_agent.gameObject, !ChatCoversControls && (localGame ? service.ModelMatch && !finished : service.CanChat && !IsModalExceptPicker()));
            Show(transform.Find("controls/agentSettings").gameObject, !ChatCoversControls && !service.ModelMatch && !service.AgentSettings.Ready);
            RefreshModelPicker();
            _agent.interactable = room.Allows(PvpRoomAction.Agent);
            Set(_agentLabel, room.AgentLabel);
            RefreshMatchFeedback(service, playing || expanding || (service.ModelMatch && finished && service.ReplayStep < 0 && (!ReferenceEquals(_countCore, service.Core) || _settling)));
            FitSpeechBelowModel();
            RefreshAnalysisHud(service, _battleVisible && playing);
            Set(_turn, service.ModelPaused ? service.AgentStatus : room.MissingCriticalState ? room.TurnText : _counting ? "终局 · 正在清点" : _settling ? "终局" : room.TurnText);
            bool enterScore = !_scoring.activeSelf;
            bool enterResult = !_result.activeSelf;
            Show(_scoring, _battleVisible && scoring);
            Show(_result, _battleVisible && finished && (_counting || !_settling));
            if (enterScore && _scoring.activeSelf)
            {
                FrontMotion.Enter(_scoring.transform, "dialog");
            }
            Show(_pass.gameObject, !service.ModelMatch && (playing || expanding));
            Set(_passLabel, room.PassLabel);
            Set(_confirmScoreLabel, room.ConfirmScoreLabel);
            Show(_resign.gameObject, !service.ModelMatch && hasGame && !finished);
            Show(_hint.gameObject, !service.ModelMatch && (playing || expanding));
            Show(_toggleHints.gameObject, !service.ModelMatch && hasGame);
            Show(_reconnect.gameObject, room.ShowReconnect && !ChatCoversControls);
            _back.interactable = room.Allows(PvpRoomAction.Leave);
            ShowSeats(true);
            Show(_rail, !service.ModelMatch && (playing || expanding));
            if (hasGame)
            {
                var turn = service.DisplayCore.Turn;
                _leftSeat.Paint(!localGame ? (service.MySide == GoSide.Black ? "我" : "对手") : room.BlackName, room.BlackText, !finished && turn == GoSide.Black);
                _rightSeat.Paint(!localGame ? (service.MySide == GoSide.White ? "我" : "对手") : room.WhiteName, room.WhiteText, !finished && turn == GoSide.White);
            }
            Alternate(_toggleHints, !service.HintsVisible);
            // 联机底板包含机器人，模型赛沿用原图标。
            Show(_agent.transform.Find("glyph").gameObject, localGame && !service.AgentControlsHumanSeat);
            Show(_agent.transform.Find("alternate").gameObject, localGame && service.AgentControlsHumanSeat);
            Alternate(_hint, !_hint.interactable);
            _resign.interactable = room.Allows(PvpRoomAction.Resign);
            _hint.interactable = room.Allows(PvpRoomAction.Hint);
            // 等待或非己方回合使用浅色禁用底，保持图标与文字对比度。
            _hintLabel.color = _hint.interactable ? new Color32(255,249,223,255) : new Color32(80,111,100,255);
            Set(_hintLabel, room.HintLabel);
            Set(_toggleLabel, service.HintsVisible ? "隐藏辅助" : "显示辅助");
            Set(_scoringText, room.ResultText);
            _resume.interactable = room.Allows(PvpRoomAction.Resume);
            bool replaying = service.ReplayStep >= 0;
            if (_result.activeSelf)
            {
                RefreshScoreCard(service, replaying);
                if (enterResult)
                {
                    // 首次清点才出现的底板与数字必须在构建后采集，后续刷新只更新数据。
                    FrontMotion.Enter(_result.transform, _counting ? "dialog" : "result");
                }
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>最后应用到 HUD 的只读房间快照，供 Play 验收用来对齐显示版本。</summary>
        private PvpService.PvpRoomSnapshot _presentedRoom;

        /// <summary>与同源模型对齐房间与版本，再读取实际控件文本和禁用状态。</summary>
        internal object RoomDisplayEvidence(PvpService.PvpRoomSnapshot current)
        {
            return new Dictionary<string, object>
            {
                ["ready"] = BattleReady && _presentedRoom != null,
                ["applied"] = BattleReady && _presentedRoom?.RoomId == current.RoomId && _presentedRoom.Revision == current.Revision,
                ["roomId"] = _presentedRoom?.RoomId ?? string.Empty,
                ["revision"] = _presentedRoom?.Revision ?? 0,
                ["title"] = _title.text,
                ["black"] = _black.text,
                ["white"] = _white.text,
                ["blackTitle"] = _black.text.Split('\n')[0],
                ["whiteTitle"] = _white.text.Split('\n')[0],
                ["turn"] = _turn.text,
                ["aiVisible"] = _agent.gameObject.activeInHierarchy,
                ["aiLabel"] = _agentLabel.text,
                ["duelTestVisible"] = _duelTestButton.gameObject.activeInHierarchy,
                ["pass"] = BattleReady && _pass.gameObject.activeInHierarchy && _pass.IsInteractable(),
                ["resign"] = BattleReady && _resign.gameObject.activeInHierarchy && _resign.IsInteractable(),
                ["reconnect"] = BattleReady && _reconnect.gameObject.activeInHierarchy && _reconnect.IsInteractable(),
                ["leave"] = BattleReady && _back.gameObject.activeInHierarchy && _back.IsInteractable()
            };
        }
#endif

        /// <summary>声明房间快照与共用命令。停手按钮依据显示阶段请求虚手或跳过扩张。</summary>
        private void BindRoomCommands()
        {
            _roomBinding = CreateStateBinding(() => Service.RoomSnapshot);
            _roomBinding.Bind(room => room.Title, value => Set(_title, value));
            _roomBinding.Bind(room => room.BlackText, value => Set(_black, value));
            _roomBinding.Bind(room => room.WhiteText, value => Set(_white, value));
            _roomBinding.BindCommand("pass", _pass, room => room.Allows(PvpRoomAction.Pass),
                (room, token) => SubmitBoundCommand(room.Phase == GoPhase.Expanding ? GoAction.SkipExpansion : GoAction.Pass, token), PresentBoundCommandError);
            _roomBinding.BindCommand("confirmScore", _confirmScore, room => room.Allows(PvpRoomAction.ConfirmScore),
                (_, token) => SubmitBoundCommand(GoAction.ConfirmScore, token), PresentBoundCommandError);
            _roomBinding.BindCommand("reconnect", _reconnect, room => room.Allows(PvpRoomAction.Reconnect),
                (_, token) => Service.ReconnectAsync(token), PresentBoundCommandError, timeoutSeconds: 30);
        }

        /// <summary>业务提交沿原有棋局入口，状态与界面根据同一房间快照刷新。</summary>
        private RevTask<bool> SubmitBoundCommand(GoAction action, RevCancellationToken token)
        {
            token.ThrowIfCancelled();
            bool accepted = Service.Submit(action);
            RefreshView();
            return RevTask<bool>.FromResult(accepted);
        }

        /// <summary>把异步工具与服务错误归到 PvP 当前界面提示。</summary>
        private void PresentBoundCommandError(Exception error)
        {
            _feedback = "操作未完成：" + error.Message;
            RevLog.Warn(_feedback, "Pvp");
            PopToast(_feedback);
        }

        /// <summary>按钮只有意图转发；失败文案留在本屏，不抛到大厅，不改变单机流程。</summary>
        private void Run(Action action)
        {
            _feedback = string.Empty;
            try
            {
                action();
            }
            catch (Exception error)
            {
                _feedback = "操作未完成：" + error.Message;
                RevLog.Warn(_feedback, "Pvp");
            }
            PopToast(_feedback);
            RefreshView();
        }

        /// <summary>对局确认排队，仅玩家确认且面板仍属同一次打开时执行业务。</summary>
        private void Ask(string key, string text, Action action, int priority = 0)
        {
            EnqueueConfirmation(key, text, action, priority, "Battle", 10).Forget();
        }

        /// <summary>保留对局的优先级与阶段校验，使用共用窗口收答；两层票据都按自己的身份结案。</summary>
        private async RevTask<RevPopupStatus> EnqueueConfirmation(string key, string text, Action action,
            int priority, string phase, double waitSeconds)
        {
            int version = _leaseVersion;
            RevPopupRequest request = _confirmationQueue.Enqueue(key, phase, priority, waitSeconds, shown =>
            {
                _visibleConfirmation = shown;
                RevPopupQueue queue = _confirmationQueue;
                _confirmationDialog = new GameConfirmation("确认操作", text, "确定", "继续对局",
                    () => queue.TryComplete(shown, true),
                    () => queue.TryComplete(shown, false),
                    () => queue.Cancel(shown));
            }, hidden =>
            {
                if (_visibleConfirmation == hidden)
                {
                    _visibleConfirmation = null;
                    _confirmationDialog?.Dispose();
                    _confirmationDialog = null;
                }
            });
            RevPopupStatus status = await request.WaitAsync();
            if (status == RevPopupStatus.Confirmed && action != null && _opening && _leaseVersion == version)
            {
                Run(action);
            }
            return status;
        }

        /// <summary>提交认输确认，玩家确定后重新走业务提交。</summary>
        [RevButtonClick("resign")]
        private void Resign()
        {
            Ask("resign", "确认认输并结束这局围棋？", () => Service.Submit(GoAction.Resign));
        }

        /// <summary>把提示操作交给 Run，复用对战界面的原有处理。</summary>
        [RevButtonClick("hint")]
        private void Hint()
        {
            Run(() => Service.RequestHint());
        }

        /// <summary>把切换提示操作交给 Run，复用对战界面的原有处理。</summary>
        [RevButtonClick("toggleHints")]
        private void ToggleHints()
        {
            Run(() => Service.ToggleHints());
        }

        /// <summary>恢复当前对战界面。</summary>
        [RevButtonClick("resume")]
        private void Resume()
        {
            Run(() => Service.Submit(GoAction.Resume));
        }

        /// <summary>进入复盘从空棋盘开始；已在复盘时退回前一条记录。</summary>
        [RevButtonClick("replayPrevious")]
        private void Previous()
        {
            Run(() => Service.Replay(Service.ReplayStep < 0 ? 0 : Service.ReplayStep - 1));
        }

        /// <summary>把下一个操作交给 Run，复用对战界面的原有处理。</summary>
        [RevButtonClick("replayNext")]
        private void Next()
        {
            Run(() => Service.Replay(Service.ReplayStep + 1));
        }

        /// <summary>复盘时回原终局，本地终局左侧按钮可主动切换模式。</summary>
        [RevButtonClick("replayExit")]
        private void ExitReplay()
        {
            Run(() =>
            {
                if (Service.ReplayStep >= 0)
                {
                    Service.ExitReplay();
                }
                else if (Service.Core?.Phase == GoPhase.Finished && Service.Mode == PvpConnectionMode.Local)
                {
                    OpenModeMenu();
                }
            });
        }

        /// <summary>结束的本地对局沿用原方式和当前规则开新棋局；联网终局可返回模式选择。</summary>
        [RevButtonClick("newGame")]
        private void NewGame()
        {
            Run(() =>
            {
                PvpService service = Service;
                if (service.Core?.Phase != GoPhase.Finished)
                {
                    return;
                }
                if (service.Mode != PvpConnectionMode.Local)
                {
                    OpenModeMenu();
                }
                else if (service.ModelMatch)
                {
                    service.SwapModelMatch();
                }
                else if (service.IsComputerGame)
                {
                    service.StartComputer();
                }
                else
                {
                    service.StartLocal();
                }
            });
        }

        /// <summary>通过既有退房和界面交割路径再次选择对战方式。</summary>
        private void OpenModeMenu()
        {
            Service.LeaveRoom();
            ShowDestination("Entry");
        }

        /// <summary>对局中按实际模式说明退场后果；无进行中的棋局可直接返回。</summary>
        [RevButtonClick("back")]
        private void Back()
        {
            if (Service.Core != null && Service.Core.Phase != GoPhase.Finished)
            {
                string consequence = Service.Mode == PvpConnectionMode.Local
                    ? "离开后，本地棋局将结束。"
                    : "离开后，将退出当前房间。";
                Ask("leave", "确认离开当前对局并返回大厅？\n" + consequence, ReturnHome, priority: 1);
            }
            else
            {
                Run(ReturnHome);
            }
        }

        /// <summary>归还大厅。</summary>
        private void ReturnHome()
        {
            Service.LeaveRoom();
            GameFlow flow = RevServices.GetRequired<GameFlow>();
            if (!flow.ReturnHome())
            {
                _feedback = flow.LastError;
            }
        }

        /// <summary>设置当前对战界面。</summary>
        private static void Set(Text target, string value)
        {
            if (target.text != value)
            {
                target.text = value;
            }
        }

        /// <summary>显示当前对战界面。</summary>
        private static void Show(GameObject target, bool visible)
        {
            if (target.activeSelf != visible)
            {
                target.SetActive(visible);
            }
        }

        /// <summary>关闭已显示界面时先撤销确认与挂载，再归还棋盘和图集。</summary>
        /// <summary>关闭本轮对局界面时清理动画、确认队列和画面资源。</summary>
        protected override void OnClose()
        {
            _themePicker?.Close();
            ResetOnlineHud();
            _blackFeedback?.Kill();
            _whiteFeedback?.Kill();
            _shownBlack = _shownWhite = null;
            DismissModels(true);
            HideTutorialHud();
            StopDuelChallenge();
            if (_duelButton != null)
            {
                _duelButton.gameObject.SetActive(false);
            }
            _roomBinding = null;
            CloseMenus();
            RevUI.Close<PvpNoticePanel>();
            _opening = false;
            _leaseVersion++;
            _confirmationQueue?.Dispose();
            _confirmationQueue = null;
            RevTimer.CancelAllOf(this);
            RevUIAnim.StopAllOf(this);
            ResetMatchFeedback();
            ReleaseMatchPortraits();
            ReleaseAnalysisSkin();
            if (_mintButton != null)
            {
                Destroy(_mintButton);
                _mintButton = null;
            }
            ReleaseMatchSound();
            _yayaLines = null;
            if (_board != null)
            {
                _board.ReleaseEyeFrames();
                RevPool.Return(_board);
                _board = null;
            }
            foreach (var atlas in _matchAtlases)
            {
                atlas.Dispose();
            }
            _matchAtlases.Clear();
        }

        /// <summary>直接销毁界面时撤销确认与结算资源，版本变化会阻止异步回调再次显示。</summary>
        protected override void OnRelease()
        {
            StopDuelChallenge();
            _opening = false;
            _leaseVersion++;
            _confirmationQueue?.Dispose();
            _confirmationQueue = null;
            _countTween?.Kill(false);
            ReleaseVictoryArt();
        }
    }
}
