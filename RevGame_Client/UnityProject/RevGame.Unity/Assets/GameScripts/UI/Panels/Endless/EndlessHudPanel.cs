using System;
using System.Collections.Generic;
using System.Text;
using DG.Tweening;
using RevGame.Core;
using RevGame.Data;
using RevGame.Flow;
using RevGame.UI;
using RevGame.View;
using Revolution;
using UnityEngine;
using UnityEngine.UI;
namespace RevGame.Endless
{
    /// <summary>
    /// 无尽战斗 HUD（新手先读这段）。
    ///
    /// 【设计原则：手机上一眼看懂、一根手指玩】
    /// 平时屏幕上只有：棋心血条、暂停、手牌、等级；其余按钮只在用得上的时候才出现：
    ///   - “开战”只在布阵和整备时出现；
    ///   - 领主血条只在领主在场时出现；
    ///   - 提示框只在需要告诉玩家下一步时出现。
    /// 同名手牌升级一枚棋子，进化由规则自动完成，移动棋子只要点棋子，都不需要按钮。
    ///
    /// 【代码分工】OnBindView 只找节点，OnRefreshView 只把数据写到屏幕，按钮方法只转发给 EndlessService。
    /// 每秒刷新 5 次文字，不是每帧，这样不会频繁重建整块 Canvas。
    ///
    /// 【动画】和六章同一套手感：面板用 RevUIAnim 淡入/淡出；弹窗、提示、新发的牌用 PopIn 回弹弹入，
    /// 血条/经验条 0.28 秒缓动（BattleHudPanel 同款），升级/受击/选牌/击杀里程碑用 DOPunch/DOShake 给反馈。
    /// 动画只由“状态变了”触发，不改任何业务数据；关闭面板时统一停止并还原。
    /// 手牌沿用预制体的共享 CardGleam。这里仅绑定各槽位的鼠标姿态和插画层。
    /// </summary>
    [RevUIPanel("UI/Panel/Endless", RevUILayer.Normal)]
    public sealed partial class EndlessHudPanel : RevUIPanel
    {
        /// <summary>预制体中 top/status 的文字控件，用来显示状态。</summary>
        [RevBind("top/status")] private Text _status;
        /// <summary>预制体中 top/heartTrack/heartFill 对应的棋心填充节点，由面板在绑定阶段取得。</summary>
        [RevBind("top/heartTrack/heartFill")] private RectTransform _heartFill;
        /// <summary>预制体中 boss 对应的首领节点，由面板在绑定阶段取得。</summary>
        [RevBind("boss")] private GameObject _boss;
        /// <summary>预制体中 boss/bossTrack/bossFill 对应的首领填充节点，由面板在绑定阶段取得。</summary>
        [RevBind("boss/bossTrack/bossFill")] private RectTransform _bossFill;
        /// <summary>预制体中 boss/name 的文字控件，用来显示首领名称。</summary>
        [RevBind("boss/name")] private Text _bossName;
        /// <summary>预制体中 tip 对应的提示节点，由面板在绑定阶段取得。</summary>
        [RevBind("tip")] private GameObject _tip;
        /// <summary>预制体中 tip/text 的文字控件，用来显示提示。</summary>
        [RevBind("tip/text")] private Text _tipText;
        /// <summary>预制体中 start 对应的开始节点，由面板在绑定阶段取得。</summary>
        [RevBind("start")] private GameObject _start;
        /// <summary>预制体中 start/label 的文字控件，用来显示开始标签。</summary>
        [RevBind("start/label")] private Text _startLabel;
        /// <summary>预制体中 level/label 的文字控件，用来显示关卡。</summary>
        [RevBind("level/label")] private Text _level;
        /// <summary>经验条的填充图，渲染时按比例裁出纹理；旧版 AB 仍可按原来的宽度显示。</summary>
        [RevBind("xpTrack/xpFill")] private Image _xpFill;
        /// <summary>白棋跟随当前显示的经验进度。旧资源包没有此节点，仍可单独显示填充。</summary>
        private RectTransform _xpStone;
        /// <summary>现有预制体上的共用弹层节点。装配时把它交给节点级 Part。</summary>
        [RevBind("modal")] private GameObject _modal;

        /// <summary>原三选一面板保留升级、事件、巡回和结算的图文布局。</summary>
        private EndlessRunModalPart _choiceModal;
        /// <summary>暂停菜单与其它弹层沿用同一套操作编号，单独持有插画和震屏开关。</summary>
        private EndlessRunModalPart _pauseModal;
        /// <summary>当前唯一接收选择、返回键和遮挡判定的弹层。</summary>
        private EndlessRunModalPart _runModal;
        /// <summary>右上角横幅：自动获得的升级 / 自动处理的事件用它弹一句话，2.8 秒后自己收起，不打断战斗。</summary>
        [RevBind("banner")] private GameObject _banner;
        /// <summary>预制体中 banner/text 的文字控件，用来显示横幅。</summary>
        [RevBind("banner/text")] private Text _bannerText;
        /// <summary>
        /// 大横幅（领主来袭 / 领主击破后的强力增益）：右侧空白栏里一张木纹奖励卡，旋转回弹弹入、停留 4 秒再缩回。
        /// 放在棋盘右侧空栏，不遮挡任何棋子；颜色取自 Excel（EndlessBoon.ColorHex）。
        /// </summary>
        [RevBind("boon")] private GameObject _boon;
        /// <summary>预制体中 boon/title 的文字控件，用来显示领主恩赐标题。</summary>
        [RevBind("boon/title")] private Text _boonTitle;
        /// <summary>预制体中 boon/text 的文字控件，用来显示领主恩赐。</summary>
        [RevBind("boon/text")] private Text _boonText;
        /// <summary>手牌底图：平时用 UI_roleItem_imgBK，选中时换成带金光的 UI_roleItem_roleItem（由无尽资产生成器装配）。</summary>
        [SerializeField] private Sprite cardNormal;
        /// <summary>保存手牌已选，供无尽界面读取。</summary>
        [SerializeField] private Sprite cardSelected;
        /// <summary>横幅已显示到第几条、显示到什么时候（真实时间）。</summary>
        private int _bannerSerial;
        /// <summary>无尽界面用来判定横幅截止的时间点。</summary>
        private float _bannerUntil;
        /// <summary>横幅，单位为秒。</summary>
        private const float BannerSeconds = 2.8f;
        /// <summary>大横幅停留时间（真实秒，纯表现节奏）。</summary>
        private const float MajorSeconds = 4f;
        /// <summary>无尽界面用来判定领主恩赐截止的时间点。</summary>
        private float _boonUntil;
        /// <summary>保存主要序号，供无尽界面读取。</summary>
        private int _majorSerial;
        /// <summary>无尽界面场景或预制体中用于领主恩赐矩形的节点。</summary>
        private RectTransform _boonRect;
        /// <summary>大横幅默认的金色字（Excel 没给颜色时用，纯表现常量）。</summary>
        private static readonly Color BoonGold = new Color(1f, .86f, .42f);
        /// <summary>棋心血条的图片，危险时染红。</summary>
        private Image _heartImage;
        /// <summary>手牌的三部分：按钮本身、棋子头像、名字。下标就是手牌序号。</summary>
        /// <summary>手牌槽位：4 张（与 Excel HandLimit 对应的预制体结构，改上限需同时重建 HUD）。</summary>
        private readonly GameObject[] _cards = new GameObject[4];
        /// <summary>保存手牌图像的一组值，由无尽界面按索引使用；保存手牌图标的一组值，由无尽界面按索引使用。</summary>
        private readonly Image[] _cardImages = new Image[4], _cardIcons = new Image[4];
        /// <summary>固定牌槽的投影和选中态，点击、拖牌与定时刷新共用。</summary>
        private readonly CardFoilInteraction[] _cardFoils = new CardFoilInteraction[4];
        /// <summary>保存手牌名称的一组值，由无尽界面按索引使用。</summary>
        private readonly Text[] _cardNames = new Text[4];
        /// <summary>结束或离开未保存结算的确认，随本局 HUD 清理。</summary>
        private GameConfirmation _runConfirmation;

        /// <summary>复用暂停摘要的字符缓冲，只在模态状态变化时拼接。</summary>
        private readonly StringBuilder _text = new StringBuilder(256);
        /// <summary>保存场地，供无尽界面读取。</summary>
        private EndlessArena _arena;
        /// <summary>全屏近景，固定在 HUD 安全框之外，实际纹理由本局场地提供。</summary>
        [RevBind("landscapeCurtain")] private RawImage _landscapeCurtain;
        /// <summary>交给逻辑域的遮挡状态。奖励已经落账但画面尚未启动时也挡住下一步。</summary>
        internal bool LandscapeBusy => _arena != null && _arena.LandscapePending(Service.Run);
        /// <summary>跟踪无尽界面的开场是否成立。</summary>
        private bool _opening;
        /// <summary>保存版本，供无尽界面读取。</summary>
        private int _version;
        /// <summary>上一次看到的错误，以及这条错误显示到什么时候。错误只显示 2.5 秒，不长期占屏幕。</summary>
        private string _lastError = "";
        /// <summary>无尽界面用来判定错误截止的时间点。</summary>
        private float _errorUntil;
        /// <summary>面板已处理的拒绝序号，打开新局时以当前服务状态为起点。</summary>
        private int _seenRejectionSerial;
        /// <summary>上一次刷新看到的状态，只用来判断“变化了没有”以触发动画。</summary>
        private bool _bossShown, _startShown, _tipShown;
        /// <summary>最后显示的等级、手牌数和击杀数，用于只在实际变化时播放反馈。</summary>
        private int _shownLevel, _shownCards = -1, _shownKills;
        /// <summary>出牌成功即变化，即便补回同种棋子也要结束旧牌的选中状态。</summary>
        private int _shownPlaySerial;
        /// <summary>暂停等模态状态的落屏输入。状态相同直接返回，避免反复拼装祝福和选项说明。</summary>
        private (EndlessPhase phase, int first, int second, int third, int eventKind, int circuit, int rerolls,
            int level, long score, int kills, int bosses, bool runSavePending, bool recordSavePending, bool scoreStopped) _modalStamp;
        /// <summary>顶栏文字上次使用的波次、向上取整的棋心血量、整秒与击杀数，默认空值需要刷新。</summary>
        private (int wave, int heart, int seconds, int kills)? _statusStamp;
        /// <summary>保存已显示棋心，供无尽界面读取。</summary>
        private float _shownHeart = -1;
        /// <summary>领主名称只依赖章节与破阵状态，离场后清空。</summary>
        private (int chapter, bool broken)? _bossLabelStamp;
        /// <summary>只在阶段或可见倒计时变化时重建开战文字。</summary>
        private (bool timed, int seconds)? _startLabelStamp;
        /// <summary>等级标签第一次显示也要写入，独立于升级动画的判定。</summary>
        private int? _levelStamp;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>当前租期已实际格式化的领主、等级和开战标签总次数。</summary>
        public int LabelFormats { get; private set; }
#endif
        /// <summary>保存已显示提示，供无尽界面读取。</summary>
        private string _shownTip = "";
        /// <summary>三条进度条各自的缓动；新目标到来先停旧的，不叠加。</summary>
        private Tween _heartTween, _xpTween, _bossTween;
        /// <summary>各自持有顶栏和领主血条的位移抖动，关闭震屏或离场时只结束这两条动画。</summary>
        private Tween _topShake, _bossShake;
        /// <summary>开战按钮的呼吸动画（RevUIAnim.Breathe），按钮隐藏时停止。</summary>
        private RevUIAnimHandle _startBreath;
        /// <summary>无尽界面场景或预制体中用于顶部的节点；无尽界面场景或预制体中用于关卡矩形的节点；无尽界面场景或预制体中用于提示矩形的节点；无尽界面场景或预制体中用于首领矩形的节点；无尽界面场景或预制体中用于开始矩形的节点。</summary>
        private RectTransform _top, _levelRect, _tipRect, _bossRect, _startRect;
        /// <summary>保存暗化手牌，供无尽界面读取。</summary>
        private static readonly Color DimCard = new Color(.72f, .70f, .68f);
        /// <summary>保存突破名称的一组值，由无尽界面按索引使用。</summary>
        private static readonly string[] BreakthroughNames =
        {
            "多重弩阵", "灼尽再燃", "棋心回响", "临阵换锋"
        };
        /// <summary>保存词缀名称的一组值，由无尽界面按索引使用。</summary>
        private static readonly string[] AffixNames =
        {
            "双门奔袭", "碎盾潮", "潮汐冲锋", "断线精英"
        };
        /// <summary>返回无尽界面的性能快照结果。</summary>
        public object PerformanceSnapshot()
        {
            return _arena == null ? null : _arena.Metrics();
        }
        /// <summary>供无尽界面执行业务操作和读取状态的服务引用。</summary>
        private EndlessService Service
        {
            get
            {
                return RevServices.GetRequired<EndlessService>();
            }
        }
        /// <summary>打开：淡入（六章大厅/设置面板同款）。必须把 onDone 交给动画，框架才会结束“打开中”。</summary>
        protected override void PlayOpenTransition(Action onDone)
        {
            RevUIAnim.Play(this, RevUIAnimPreset.FadeIn, .25f, onDone, owner: this);
        }
        /// <summary>关闭：淡出播完才真正隐藏。</summary>
        protected override void PlayCloseTransition(Action onDone)
        {
            RevUIAnim.Play(this, RevUIAnimPreset.FadeOut, .15f, onDone, owner: this);
        }
        /// <summary>三条候选与短重抽键共用带星标的底图。两端各保护原图 128 像素，暂停页的独立插画不参与。</summary>
        public void FitChoiceButtons()
        {
            Transform choices = transform.Find("modal");
            if (choices == null)
            {
                return;
            }
            const float ends = 128f / 200f;
            RevGame.UI.AgentButtonCaps.Fit(choices.Find("choice0"), ends);
            RevGame.UI.AgentButtonCaps.Fit(choices.Find("choice1"), ends);
            RevGame.UI.AgentButtonCaps.Fit(choices.Find("choice2"), ends);
            RevGame.UI.AgentButtonCaps.Fit(choices.Find("reroll"), ends);
        }

        /// <summary>在弹层注册按压动画前修正底图，再绑定安全区、经验白棋和手牌。</summary>
        protected override void OnBindView()
        {
            FitChoiceButtons();
            RevGame.UI.ButtonFeedback.Attach(transform, "start", "pause");
            _xpStone = transform.Find("xpTrack/xpStone") as RectTransform;
            // 顶部状态和底部手牌分别使用对应安全边缘，中间棋盘与弹窗按设计框布局。
            RevGame.UI.GameMobileLayout.EnableBoardFrame(transform,
                leftNodes: new[] { "level", "boss", "tip" },
                rightNodes: new[] { "pause", "start", "boon", "banner" },
                topNodes: new[] { "top", "xpTrack", "level", "boss", "pause", "banner" },
                bottomNodes: new[] { "bottom", "tip", "start" }, fullBleedPaths: new[] { "landscapeCurtain" });
            _heartImage = _heartFill.GetComponent<Image>();
            _top = (RectTransform)transform.Find("top");
            _choiceModal = RevUIPart.Attach<EndlessRunModalPart>(this, _modal);
            Transform pauseMenu = transform.Find("pauseMenu");
            _pauseModal = pauseMenu != null
                ? RevUIPart.Attach<EndlessRunModalPart>(this, pauseMenu.gameObject)
                : _choiceModal;
            _runModal = _choiceModal;
            _levelRect = (RectTransform)transform.Find("level");
            _tipRect = (RectTransform)_tip.transform;
            _bossRect = (RectTransform)_boss.transform;
            _startRect = (RectTransform)_start.transform;
            _boonRect = (RectTransform)_boon.transform;
            for (int i = 0; i < _cards.Length; i++)
            {
                Transform card = transform.Find("bottom/card" + i);
                _cards[i] = card.gameObject;
                _cardImages[i] = card.GetComponent<Image>();
                _cardIcons[i] = card.Find("icon").GetComponent<Image>();
                _cardNames[i] = card.Find("label").GetComponent<Text>();
                _cardImages[i].sprite = cardNormal;
                _cardFoils[i] = CardFoilInteraction.AttachHand(card.GetComponent<Button>(), _cardImages[i],
                    _cardIcons[i], cardSelected, CardFoilInteraction.Layout.Endless);
            }
            BindCardDrag();
        }

        /// <summary>打开新一轮 HUD 并开始观察本轮提示。旧局的拒绝在新开时不再播放。</summary>
        protected override void OnOpen()
        {
            _opening = true;
            SetCardDragBinding(true);
            _version++;
            _lastError = "";
            _seenRejectionSerial = Service.RejectionSerial;
            _errorUntil = 0;
            ResetAnimationState();
            RevTimer.Every(0.2f, RefreshView, owner: this);
        }
        /// <summary>借到场地即交接全屏节点并按存档恢复主题，再等待图集、棋心和棋子可画。</summary>
        public async RevTask PrepareAsync(Action<float> progress)
        {
            int version = _version;
            bool returned = false;
            GamePoolRequests.GetAsync<EndlessArena>(arena =>
            {
                if (!_opening || version != _version)
                {
                    if (arena != null)
                    {
                        RevPool.Return(arena);
                    }
                }
                else
                {
                    _arena = arena;
                    _arena?.BindCurtain(_landscapeCurtain, Service.Run);
                }
                returned = true;
            }
            );
            int pieces = Service.Units.Count;
            float deadline = Time.realtimeSinceStartup + 30;
            while (_opening && (!returned || (_arena != null && !_arena.Ready && string.IsNullOrEmpty(_arena.Error))))
            {
                if (_arena != null)
                {
                    // 部分工作可并行，逐项计入实际完成的绘制资源和已绑定棋子。
                    float value = .36f + (_arena.IsPieceAtlasReady ? .15f : 0f) + (_arena.HeartReady ? .10f : 0f);
                    value += .34f * (pieces == 0 ? 1f : _arena.ReadyPieceCount / (float)pieces);
                    progress?.Invoke(value);
                }
                if (Time.realtimeSinceStartup > deadline)
                {
                    throw new InvalidOperationException("无尽棋盘资源就绪超时");
                }
                await RevTask.Yield();
            }
            if (_arena == null || !_arena.Ready)
            {
                throw new InvalidOperationException(_arena == null ? "无尽棋盘预制体加载失败" : _arena.Error);
            }
            // 图集预载不等于池预制体里的 Sprite 已经绑定。揭幕前借一份，避免第一轮齐射同时冷读。
            await PrepareFeedbackAsync(version);
            // 冷资源已交还对象池；只在接下来的整备帧补齐首轮用量，不延长揭幕等待。
            _arena.ScheduleFeedbackWarmup(Service.Run);
            RefreshView();
            progress?.Invoke(1f);
            await RevTask.Yield();
        }
        /// <summary>短暂等待 Unity 完成晚绑定。非关键视觉资源超时仍允许进入，取消时归还本次租借。</summary>
        private async RevTask PrepareFeedbackAsync(int version)
        {
            var completion = new RevTaskCompletionSource<BattleEffectView>();
            GamePoolRequests.GetAsync<BattleEffectView>(completion.SetResult);
            BattleEffectView feedback = await completion.Task;
            try
            {
                float deadline = Time.realtimeSinceStartup + 1f;
                while (feedback != null && _opening && version == _version && !feedback.ProjectileTexturesReady())
                {
                    if (Time.realtimeSinceStartup >= deadline)
                    {
                        RevLog.Warn("无尽弹道图集等待超时，发射时重新检查贴图", "RevGame");
                        break;
                    }
                    await RevTask.Yield();
                }
                if (!_opening || version != _version)
                {
                    throw new OperationCanceledException("无尽预热期间界面已关闭");
                }
            }
            finally
            {
                if (feedback != null)
                {
                    RevPool.Return(feedback, 0);
                }
            }
        }

        /// <summary>只在内容变化时才写文字：给 Text 赋值会让 Canvas 重建，能省则省。</summary>
        private static void Set(Text text, string value)
        {
            if (text.text != value)
            {
                text.text = value;
            }
        }
        /// <summary>只在状态变化时才切换显示，原因同上。</summary>
        private static void Show(GameObject target, bool visible)
        {
            if (target.activeSelf != visible)
            {
                target.SetActive(visible);
            }
        }
        /// <summary>同步当前局的控件，关闭震屏时先让尚未结束的 HUD 抖动回到原位。</summary>
        protected override void OnRefreshView()
        {
            EndlessRun run = Service.Run;
            if (run == null)
            {
                return;
            }
            if (!run.shake)
            {
                StopShakes();
            }
            RefreshTop(run);
            RefreshBoss(run);
            RefreshHand(run);
            RefreshTip(run);
            RefreshBanner();
            RefreshModal(run);
        }
        /// <summary>同步棋心血条与顶栏文字。掉血按玩家偏好抖动，每 25 个击杀保留原有缩放提示。</summary>
        private void RefreshTop(EndlessRun run)
        {
            float heartRatio = Mathf.Clamp01(run.heart / EndlessConfig.Value("HeartHp"));
            TweenBar(ref _heartTween, _heartFill, heartRatio, ClearHeartTween);
            // 血条图本身是金色：健康时不染色，危险时才染红，提示更醒目。
            _heartImage.color = heartRatio < 0.3f ? new Color(1, .3f, .22f) : Color.white;
            int kills = run.kills + run.invaderKills;
            var stamp = (wave: Service.WaveNumber, heart: Mathf.CeilToInt(run.heart), seconds: (int)run.seconds, kills);
            if (_statusStamp != stamp)
            {
                Set(_status, "第" + stamp.wave + "波   棋心 " + stamp.heart + "   " + (stamp.seconds / 60).ToString("00")
                    + ":" + (stamp.seconds % 60).ToString("00") + "   击杀 " + stamp.kills);
                _statusStamp = stamp;
            }
            if (_shownHeart >= 0 && run.heart < _shownHeart)
            {
                Shake(_top, new Vector2(16, 6), ref _topShake);
            }
            else if (kills / 25 > _shownKills / 25)
            {
                Punch(_top, .05f);
            }
            _shownHeart = run.heart;
            _shownKills = kills;
        }
        /// <summary>领主血条：只有领主在场时才显示。</summary>
        private void RefreshBoss(EndlessRun run)
        {
            EndlessUnit boss = Service.BossUnit();
            Show(_boss, boss != null);
            if (boss != null && !_bossShown)
            {
                // 领主登场：血条从左边滑进来再抖一下，和六章 Boss 登场横幅一个节奏。
                RevUIAnim.SlideIn(_bossRect, RevUISlideDirection.Left, .3f, BossBarArrived, this);
            }
            _bossShown = boss != null;
            if (boss != null)
            {
                TweenBar(ref _bossTween, _bossFill, boss.Piece.HpRatio, ClearBossTween);
                var label = (chapter: boss.BossChapter, broken: boss.BrokenUntil > run.seconds);
                if (_bossLabelStamp != label)
                {
                    Set(_bossName, label.broken ? "领主破阵！快打" : "第" + label.chapter + "章领主");
                    _bossLabelStamp = label;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                    LabelFormats++;
#endif
                }
            }
            else
            {
                _bossLabelStamp = null;
            }
        }
        /// <summary>每个手牌槽最近实际提交的棋种、可用状态和图集版本。空槽与未交付图标不写入。</summary>
        private readonly (PieceKind kind, bool playable, int atlas)?[] _cardStamps = new (PieceKind, bool, int)?[4];
        /// <summary>下一次完整复核的未缩放时间，兼顾外部恢复与场景重新启用。</summary>
        private float _nextHandReview;
        /// <summary>当前等级的经验需求，升级后重新取配置，经验动画仍在原时刻推进。</summary>
        private int _experienceRequired;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>已略过名称、图标与底色重绑的手牌槽次数。</summary>
        public int StableCardSlots { get; private set; }
#endif

        /// <summary>刷新底部手牌、等级、经验条和开战按钮。按服务的选中序号交接金边，空槽直接隐藏。</summary>
        private void RefreshHand(EndlessRun run)
        {
            // 开战按钮只在开局布阵时出现；手牌在布阵和战斗中都能随时打出（无尽全程不停顿）。
            bool arranging = run.phase == EndlessPhase.Formation || run.phase == EndlessPhase.Preparation;
            bool playable = arranging || run.phase == EndlessPhase.Fighting;
            // 消耗或移除后，后续手牌会前移。不能让新占用者带着上张牌的金边淡出。
            bool replaced = _shownCards < 0 || run.hand.Count < _shownCards || _shownPlaySerial != Service.CardPlaySerial;
            bool review = _shownCards < 0 || Time.unscaledTime >= _nextHandReview;
            if (review)
            {
                _nextHandReview = Time.unscaledTime + 1f;
            }
            int atlas = GameSpriteAtlasService.BindingVersion;
            for (int i = 0; i < _cards.Length; i++)
            {
                bool has = i < run.hand.Count;
                bool changed = _shownCards < 0 || has != (i < _shownCards);
                if (review || changed)
                {
                    Show(_cards[i], has);
                }
                if (!has)
                {
                    _cardStamps[i] = null;
                    continue;
                }
                if (_shownCards >= 0 && i >= _shownCards)
                {
                    // 新发到手的牌弹进来；进场后的第一次刷新不播，避免整排一起跳。
                    RevUIAnim.PopIn(_cards[i].transform, .28f, null, this);
                }
                var kind = (PieceKind)run.hand[i];
                var stamp = (kind, playable, atlas);
                if (!review && !replaced && !changed && _cardStamps[i] == stamp)
                {
                    // 触摸、悬停、拖放和选中淡入仍由控件持有。禁用后选中状态可能已经复位。
                    _cardFoils[i].ShowHandSelection(playable && run.selectedCard == i);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                    StableCardSlots++;
#endif
                    continue;
                }
                Set(_cardNames[i], PieceCatalog.Get(kind, StarTier.One).DisplayName);
                _cardFoils[i].ShowHandSelection(playable && run.selectedCard == i, replaced);
                _cardImages[i].color = playable ? Color.white : DimCard;
                Sprite icon = _arena == null ? null : _arena.PieceIcon(kind);
                if (icon != null && _cardIcons[i].sprite != icon)
                {
                    _cardIcons[i].sprite = icon;
                }
                // 图集还在交付时下一次继续尝试，不让空图标被当成稳定状态。
                _cardStamps[i] = icon == null ? null : stamp;
            }
            _shownCards = run.hand.Count;
            _shownPlaySerial = Service.CardPlaySerial;
            if (_levelStamp != run.level)
            {
                Set(_level, "Lv " + run.level);
                _levelStamp = run.level;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                LabelFormats++;
#endif
            }
            if (_shownLevel > 0 && run.level > _shownLevel)
            {
                Punch(_levelRect, .18f);
            }
            if (review || _shownLevel != run.level || _experienceRequired <= 0)
            {
                _experienceRequired = Mathf.Max(1, Service.ExperienceNeeded());
            }
            _shownLevel = run.level;
            TweenExperience(Mathf.Clamp01((float)run.xp / _experienceRequired));
            Show(_start, arranging);
            if (arranging && !_startShown)
            {
                RevUIAnim.PopIn(_startRect, .3f, StartBreathing, this);
            }
            else if (!arranging && _startShown)
            {
                StopBreathing();
            }
            _startShown = arranging;
            if (arranging)
            {
                bool timed = run.phase == EndlessPhase.Formation;
                int seconds = timed ? Mathf.CeilToInt(run.formationLeft) : 0;
                if (_startLabelStamp != (timed, seconds))
                {
                    Set(_startLabel, timed ? "开战 · " + seconds + "秒后自动" : "立即开战");
                    _startLabelStamp = (timed, seconds);
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
                    LabelFormats++;
#endif
                }
            }
            else
            {
                _startLabelStamp = null;
            }
        }
        /// <summary>显示棋盘操作提示及自动存档失败。暂停和结算界面自行显示保存状态。</summary>
        private void RefreshTip(EndlessRun run)
        {
            if (Service.RejectionSerial != _seenRejectionSerial)
            {
                _seenRejectionSerial = Service.RejectionSerial;
                _lastError = Service.LastError;
                _errorUntil = string.IsNullOrEmpty(_lastError) ? 0 : Time.unscaledTime + 2.5f;
            }
            string tip;
            if (Service.RunSavePending)
            {
                tip = run.phase == EndlessPhase.Paused || run.phase == EndlessPhase.Result
                    ? "" : "存档未写入\n暂停后可重试";
            }
            else if (Time.unscaledTime < _errorUntil)
            {
                tip = _lastError;
            }
            else if (!Service.CanArrange())
            {
                tip = "";
            }
            else if (Service.BossBanner.Length > 0)
            {
                tip = Service.BossBanner;
            }
            else if (run.selectedCard >= 0)
            {
                bool canUpgrade = Service.CardUpgradeTarget(run.selectedCard) != null;
                // 只有手牌真正被拖起才显示松手提示。点选保留指定和随机升星的规则。
                if (IsCardDragging)
                {
                    tip = canUpgrade ? "箭头指向升级目标\n松手升级高亮棋子" : "拖到棋盘空格出牌\n松手放置新棋子";
                }
                else
                {
                    tip = canUpgrade ? "点同名未满星棋子升星\n点可用空格则随机升星" : "点绿色亮格落子\n也可以拖动手牌";
                }
            }
            else if (run.selectedUnit >= 0)
            {
                tip = "点亮起的空格\n把棋子移过去";
            }
            else if (run.phase == EndlessPhase.Formation)
            {
                tip = EndlessEntryPanel.FormationReminder(run.formation);
            }
            else if (run.phase == EndlessPhase.Preparation)
            {
                tip = run.hand.Count > 0 ? "点手牌，再点棋盘\n摆好后点开战" : "点棋子可移动\n准备好就开战";
            }
            else
            {
                tip = "";
            }
            Show(_tip, tip.Length > 0);
            if (tip.Length > 0 && (!_tipShown || tip != _shownTip))
            {
                // 提示换了内容才弹一下，不会每 0.2 秒刷新都在动。
                RevUIAnim.PopIn(_tipRect, .22f, null, this);
            }
            _tipShown = tip.Length > 0;
            _shownTip = tip;
            Set(_tipText, tip);
        }
        /// <summary>
        /// 横幅：服务里每推一条（自动升级/自动事件），这里弹入显示 2.8 秒再收起。
        /// 换景期间保留最新横幅序号，揭幕后再启动奖励动画，玩家能看完增益说明。
        /// </summary>
        private void RefreshBanner()
        {
            if (LandscapeBusy)
            {
                return;
            }
            if (Service.BannerSerial != _bannerSerial)
            {
                _bannerSerial = Service.BannerSerial;
                Set(_bannerText, Service.Banner);
                Show(_banner, true);
                RevUIAnim.PopIn(_banner.transform, .3f, null, this);
                _bannerUntil = Time.unscaledTime + BannerSeconds;
            }
            if (Service.MajorBannerSerial != _majorSerial)
            {
                _majorSerial = Service.MajorBannerSerial;
                ShowMajor(Service.MajorBanner, Service.MajorBannerColor);
            }
            else if (_banner.activeSelf && Time.unscaledTime > _bannerUntil)
            {
                Show(_banner, false);
            }
            if (_boon.activeSelf && _boonUntil > 0 && Time.unscaledTime > _boonUntil)
            {
                _boonUntil = 0;
                // 缩回去再隐藏；InBack 先微微放大再收，像卡片被收走。
                _boonRect.DOKill(false);
                _boonRect.DOScale(0f, .22f).SetEase(Ease.InBack).SetUpdate(true).SetTarget(_boonRect).OnComplete(HideMajor);
            }
        }
        /// <summary>
        /// 大横幅弹入：从 0.35 倍、倾斜 -10° 回弹放大到 1.15 倍并摆正，再落回原大小，最后弹两下；
        /// 同时顶栏抖一下、标题文字跟着拉伸，强调“变强了 / 大的来了”。文案第一个“！”前当标题，其余当正文。
        /// </summary>
        private void ShowMajor(string text, string colorHex)
        {
            int split = text.IndexOf('！');
            Set(_boonTitle, split > 0 ? text.Substring(0, split + 1) : "");
            Set(_boonText, split > 0 ? text.Substring(split + 1) : text);
            _boonText.color = !string.IsNullOrEmpty(colorHex) && ColorUtility.TryParseHtmlString(colorHex, out Color color) ? color : BoonGold;
            Show(_boon, true);
            _boonRect.DOKill(false);
            _boonTitle.transform.DOKill(false);
            _boonRect.localScale = Vector3.one * .35f;
            _boonRect.localRotation = Quaternion.Euler(0, 0, -10);
            DOTween.Sequence()
                .Append(_boonRect.DOScale(1.15f, .3f).SetEase(Ease.OutBack))
                .Join(_boonRect.DOLocalRotate(Vector3.zero, .3f).SetEase(Ease.OutCubic))
                .Append(_boonRect.DOScale(1f, .16f).SetEase(Ease.OutQuad))
                .Append(_boonRect.DOPunchScale(Vector3.one * .07f, .45f, 5, .6f))
                .SetUpdate(true).SetTarget(_boonRect);
            _boonTitle.transform.localScale = Vector3.one;
            _boonTitle.transform.DOPunchScale(new Vector3(.25f, -.1f, 0), .5f, 6, .5f).SetDelay(.3f).SetUpdate(true);
            Shake(_top, new Vector2(18, 8), ref _topShake);
            _boonUntil = Time.unscaledTime + MajorSeconds;
        }
        /// <summary>隐藏主要。</summary>
        private void HideMajor()
        {
            Show(_boon, false);
            _boonRect.localScale = Vector3.one;
        }
        /// <summary>阶段切换时先隐藏上一套弹层及其点击面。暂停开关只刷新状态，不重播按钮动画。</summary>
        private void RefreshModal(EndlessRun run)
        {
            bool modal = run.phase == EndlessPhase.Upgrade || run.phase == EndlessPhase.Event || run.phase == EndlessPhase.Circuit || run.phase == EndlessPhase.Paused || run.phase == EndlessPhase.Result;
            if (!modal)
            {
                _runModal.Hide();
                return;
            }
            EndlessRunModalPart nextModal = run.phase == EndlessPhase.Paused ? _pauseModal : _choiceModal;
            if (_runModal != nextModal)
            {
                _runModal.Hide();
                _runModal = nextModal;
            }
            var stamp = (run.phase, run.choices[0], run.choices[1], run.choices[2], run.eventKind, run.circuit,
                run.rerolls, run.level, run.score, run.kills + run.invaderKills, run.bossKills,
                Service.RunSavePending, Service.RecordSavePending, run.scoreStopped);
            if (_runModal.IsVisible && _modalStamp.Equals(stamp))
            {
                if (run.phase == EndlessPhase.Paused)
                {
                    _runModal.SetScreenShakeLabel(run.shake);
                }
                return;
            }
            _modalStamp = stamp;
            string left = null, middle = null, right = null, title;
            if (run.phase == EndlessPhase.Upgrade)
            {
                title = "升级！选一个";
                left = Service.ChoiceText(run.choices[0]);
                middle = Service.ChoiceText(run.choices[1]);
                right = Service.ChoiceText(run.choices[2]);
            }
            else if (run.phase == EndlessPhase.Event)
            {
                string[] eventNames =
                {
                    "遗迹守阵", "暴走潮", "刻印交换", "救援棋手"
                };
                string[] safe =
                {
                    "获得一张同名牌", "回复棋心 " + EndlessConfig.Count("EventHeal"), "什么都不变", "免费补一张牌"
                };
                string[] risk =
                {
                    "保护棋心 " + EndlessConfig.Count("RiskSeconds") + " 秒\n成功得碎片和升级", "敌人暂时变多\n成功得碎片和同名牌", "交换一个辅印", "救援 " + EndlessConfig.Count("RiskSeconds") + " 秒\n成功得同名牌"
                };
                title = eventNames[run.eventKind];
                left = "稳一手\n" + safe[run.eventKind];
                right = "赌一把\n" + risk[run.eventKind];
            }
            else if (run.phase == EndlessPhase.Circuit)
            {
                int next = run.circuit % BreakthroughNames.Length;
                title = "巡回完成！\n继续将获得：" + BreakthroughNames[next] + "\n敌人新增：" + AffixNames[next];
                left = "继续挑战";
                right = "结算带走";
            }
            else if (run.phase == EndlessPhase.Paused)
            {
                string summary = Service.RunSavePending ? "存档未写入 · 可重试保存"
                    : Service.RecordSavePending ? "战绩未写入 · 结算时会重试"
                    : run.scoreStopped ? "本局已停止新增计分" : BuildSummary(run);
                // 新画稿把固定标题和可变祝福分行排版，旧包仍需合并显示。
                title = _pauseModal == _choiceModal ? "已暂停\n" + summary : summary;
                left = run.previousPhase switch
                {
                    EndlessPhase.Formation => "继续布阵",
                    EndlessPhase.Preparation => "继续整备",
                    EndlessPhase.Fighting => "继续战斗",
                    _ => "继续本局"
                };
                middle = Service.RunSavePending ? "重试保存并退出" : "保存并退出";
                right = "结束本局";
            }
            else
            {
                title = "本局结束\n战绩 " + run.score + "     击杀 " + (run.kills + run.invaderKills) + "     领主 " + run.bossKills;
                if (Service.HasPendingResultSave)
                {
                    title += "\n本次结算未完整保存";
                    left = "重试保存";
                }
                middle = "返回大厅";
            }
            _runModal.Present(title, left, middle, right,
                reroll: run.phase == EndlessPhase.Upgrade && run.rerolls > 0,
                canResume: run.phase == EndlessPhase.Paused,
                screenShake: run.shake, result: run.phase == EndlessPhase.Result);
        }
        /// <summary>暂停时显示已有祝福。第五项出现后在第三项后换行，避免分隔点或等级被单独挤到下一行。</summary>
        private string BuildSummary(EndlessRun run)
        {
            _text.Clear();
            int total = 0;
            for (int i = 0; i < 6; i++)
            {
                if (run.mains[i] > 0)
                {
                    total++;
                }
            }
            int count = 0;
            for (int i = 0; i < 6; i++)
            {
                if (run.mains[i] > 0)
                {
                    if (count > 0)
                    {
                        bool newLine = total > 4 && count == 3 && _pauseModal != _choiceModal;
                        _text.Append(newLine ? "\n" : " · ");
                    }
                    _text.Append(run.evolved[i] ? EndlessConfig.Route(i).Evolution : EndlessConfig.Route(i).Blessing + " Lv" + run.mains[i]);
                    count++;
                }
            }
            return _text.Length > 0 ? _text.ToString() : "还没有祝福";
        }
        /// <summary>转发当前阶段选项。暂停和结算分别处理保存重试与退场确认。</summary>
        private void Choice(int index)
        {
            if (_runConfirmation?.IsOpen == true)
            {
                return;
            }
            EndlessPhase phase = Service.Run.phase;
            if (phase == EndlessPhase.Upgrade)
            {
                Service.Choose(index);
            }
            else if (phase == EndlessPhase.Event)
            {
                Service.SelectEvent(index == 2);
            }
            else if (phase == EndlessPhase.Circuit)
            {
                if (index == 2)
                {
                    Service.Finish();
                }
                else
                {
                    // 突破和侵袭按巡回数自动轮换，玩家只决定“继续还是带走”。
                    int next = Service.Run.circuit % BreakthroughNames.Length;
                    Service.ContinueCircuit(next, next);
                }
            }
            else if (phase == EndlessPhase.Paused)
            {
                if (index == 0)
                {
                    Service.Pause();
                }
                else if (index == 1)
                {
                    SaveExit();
                }
                else
                {
                    ConfirmFinish();
                }
            }
            else if (phase == EndlessPhase.Result)
            {
                if (index == 0 && Service.HasPendingResultSave)
                {
                    Service.RetryResultSave();
                }
                else if (index == 1)
                {
                    LeaveResult();
                }
            }
            RefreshView();
        }
        /// <summary>先展示无法再续玩的后果。玩家确认时只结束这次暂停的同一局。</summary>
        private void ConfirmFinish()
        {
            EndlessRun run = Service.Run;
            _runConfirmation = new GameConfirmation("结算并结束本局？",
                "结算后会保留本局战绩，此局将无法继续。", "结算本局", "取消", () =>
                {
                    if (ReferenceEquals(Service.Run, run) && run.phase == EndlessPhase.Paused)
                    {
                        Service.Finish();
                        RefreshView();
                    }
                });
        }

        /// <summary>已写入的结算可直接返回。仍有待写文件时确认是否接受未完整保存的结果。</summary>
        private void LeaveResult()
        {
            var flow = RevServices.GetRequired<GameFlow>();
            if (!Service.HasPendingResultSave)
            {
                flow.ReturnHome();
                return;
            }
            EndlessRun run = Service.Run;
            _runConfirmation = new GameConfirmation("结算尚未保存完整",
                "现在返回大厅，可能无法在大厅查看本次完整战绩。", "返回大厅", "留在本页", () =>
                {
                    if (ReferenceEquals(Service.Run, run) && run.phase == EndlessPhase.Result)
                    {
                        flow.ReturnHome();
                    }
                });
        }

        /// <summary>保存成功后才返回。失败仍在暂停页，由刷新显示重试入口。</summary>
        private void SaveExit()
        {
            if (Service.Save())
            {
                RevServices.GetRequired<GameFlow>().ReturnHome();
            }
        }
        /// <summary>返回无尽界面的手牌结果。</summary>
        private void Card(int index)
        {
            if (_dragSuppressClick)
            {
                return;
            }
            Service.SelectCard(index);
            RefreshView();
        }
        /// <summary>启动波次。</summary>
        [RevButtonClick("start")] private void StartWave()
        {
            Service.StartWave();
            RefreshView();
        }
        /// <summary>执行暂停，处理本次无尽界面操作。</summary>
        [RevButtonClick("pause")] private void Pause()
        {
            Service.Pause();
            RefreshView();
        }
        /// <summary>将 Part 的同步按钮意图交回服务，震屏开关留在暂停页，确认弹层打开时不接收底层点击。</summary>
        protected override void OnPartChanged(RevUIPart part)
        {
            if (!ReferenceEquals(part, _runModal) || _runConfirmation?.IsOpen == true)
            {
                return;
            }

            switch (_runModal.RequestedCommand)
            {
                case EndlessModalCommand.Left:
                case EndlessModalCommand.Middle:
                case EndlessModalCommand.Right:
                    Choice((int)_runModal.RequestedCommand);
                    return;
                case EndlessModalCommand.Resume:
                    if (Service.Run.phase == EndlessPhase.Paused)
                    {
                        Service.Pause();
                    }
                    break;
                case EndlessModalCommand.Reroll:
                    Service.Reroll();
                    break;
                case EndlessModalCommand.ToggleScreenShake:
                    if (Service.Run?.phase == EndlessPhase.Paused)
                    {
                        Service.SetScreenShake(!Service.Run.shake);
                    }
                    break;
            }
            RefreshView();
        }
        /// <summary>把手牌 0 操作交给 Card，复用无尽界面的原有处理。</summary>
        [RevButtonClick("bottom/card0")] private void Card0()
        {
            Card(0);
        }
        /// <summary>把手牌 1 操作交给 Card，复用无尽界面的原有处理。</summary>
        [RevButtonClick("bottom/card1")] private void Card1()
        {
            Card(1);
        }
        /// <summary>把手牌 2 操作交给 Card，复用无尽界面的原有处理。</summary>
        [RevButtonClick("bottom/card2")] private void Card2()
        {
            Card(2);
        }
        /// <summary>把手牌 3 操作交给 Card，复用无尽界面的原有处理。</summary>
        [RevButtonClick("bottom/card3")] private void Card3()
        {
            Card(3);
        }
        /// <summary>领主血条滑入结束，只在启用震屏时加上位移动画。</summary>
        private void BossBarArrived()
        {
            Shake(_bossRect, new Vector2(14, 6), ref _bossShake);
        }
        /// <summary>开战按钮弹入后开始轻轻呼吸，提醒玩家“摆好就点这里”。</summary>
        private void StartBreathing()
        {
            if (_startShown)
            {
                _startBreath = RevUIAnim.Breathe(_startRect, .7f, .96f, 1.04f, true);
            }
        }
        /// <summary>停止呼吸。</summary>
        private void StopBreathing()
        {
            RevUIAnim.Stop(_startBreath);
            _startBreath = RevUIAnimHandle.None;
            RevUIAnim.RestoreBase(_startRect);
        }
        /// <summary>进度条缓动：0.28 秒 OutCubic，与六章 BattleHudPanel 一致；用不受战斗时间影响的真实时间。</summary>
        private static void TweenBar(ref Tween tween, RectTransform fill, float ratio, TweenCallback onKilled)
        {
            if (Mathf.Abs(fill.anchorMax.x - ratio) < .001f)
            {
                return;
            }
            tween?.Kill(false);
            tween = DOTween.To(() => fill.anchorMax.x, value => fill.anchorMax = new Vector2(value, 1), ratio, .28f)
                .SetEase(Ease.OutCubic).SetUpdate(true).OnKill(onKilled);
        }
        // 项目开启了 Tween 复用：自然结束后同一对象可能借给别人，所以结束/被停时必须清掉本面板的引用（同 BattleHudPanel）。
        private void ClearHeartTween()
        {
            _heartTween = null;
        }
        /// <summary>缓存面板自身的读写回调，连续击杀只重建补间，不反复创建闭包。</summary>
        private DG.Tweening.Core.DOGetter<float> _readXp;
        /// <summary>写当前绑定的填充图片，面板复用后不持有旧图片。</summary>
        private DG.Tweening.Core.DOSetter<float> _writeXp;
        /// <summary>经验动画结束或重定向时统一清理。</summary>
        private TweenCallback _xpKilled;
        /// <summary>清理经验值补间动画。</summary>
        private void ClearXpTween()
        {
            _xpTween = null;
        }

        /// <summary>水纹和白棋共用同一个缓动值。两端各保留 39 像素给装饰，经验值本身仍覆盖完整水面。</summary>
        private void SetExperienceProgress(float value)
        {
            _xpFill.fillAmount = value;
            if (_xpStone != null)
            {
                float x = Mathf.Clamp(12f + 744f * value, 39f, 729f);
                _xpStone.anchoredPosition = new Vector2(x, -1f);
            }
        }

        /// <summary>把经验百分比从左到右裁进固定槽位并带动白棋，已有九宫格资源仍按原矩形宽度推进。</summary>
        private void TweenExperience(float fraction)
        {
            _xpKilled ??= ClearXpTween;
            if (_xpFill.type != Image.Type.Filled)
            {
                TweenBar(ref _xpTween, _xpFill.rectTransform, fraction, _xpKilled);
                return;
            }
            if (Mathf.Abs(_xpFill.fillAmount - fraction) < .001f)
            {
                return;
            }
            _xpTween?.Kill(false);
            _readXp ??= () => _xpFill.fillAmount;
            _writeXp ??= SetExperienceProgress;
            _xpTween = DOTween.To(_readXp, _writeXp, fraction, .28f)
                .SetEase(Ease.OutCubic).SetUpdate(true).OnKill(_xpKilled);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>读取实际经验条素材和裁切量，并核对场景中的底槽与填充是否共用同一轮廓。</summary>
        internal object ExperienceViewForCheck()
        {
            var fill = _xpFill.rectTransform;
            Image well = fill.parent.Find("xpWell")?.GetComponent<Image>();
            bool aligned = well != null && well.sprite == _xpFill.sprite && well.type == _xpFill.type
                && well.fillMethod == _xpFill.fillMethod && well.fillOrigin == _xpFill.fillOrigin
                && well.preserveAspect == _xpFill.preserveAspect && Mathf.Approximately(well.fillAmount, 1f)
                && well.rectTransform.anchorMin == fill.anchorMin && well.rectTransform.anchorMax == fill.anchorMax
                && well.rectTransform.rect == fill.rect && well.rectTransform.anchoredPosition == fill.anchoredPosition
                && well.rectTransform.GetSiblingIndex() < fill.GetSiblingIndex();
            return new Dictionary<string, object>
            {
                ["track"] = fill.parent.GetComponent<Image>().sprite.name,
                ["fill"] = _xpFill.sprite.name,
                ["wellMatchesFill"] = aligned,
                ["fraction"] = _xpFill.type == Image.Type.Filled ? _xpFill.fillAmount : _xpFill.rectTransform.anchorMax.x
            };
        }
#endif
        /// <summary>清理首领补间动画。</summary>
        private void ClearBossTween()
        {
            _bossTween = null;
        }
        /// <summary>弹一下：先把上一次弹跳直接收尾，再从原尺寸开始，连续触发不会越弹越大。</summary>
        private static void Punch(Transform target, float strength)
        {
            target.DOKill(true);
            target.localScale = Vector3.one;
            target.DOPunchScale(Vector3.one * strength, .28f, 6, .5f).SetUpdate(true);
        }
        /// <summary>按本局偏好播放位置抖动。重复触发先让上一条回到起点，暂停期间也能收尾。</summary>
        private void Shake(RectTransform target, Vector2 strength, ref Tween shake)
        {
            if (Service.Run?.shake != true)
            {
                return;
            }
            shake?.Kill(true);
            // 保留独立句柄，关闭时只结束位移；动画回收后旧句柄不会被借给其它效果。
            shake = target.DOShakeAnchorPos(.25f, strength, 14, 80, false, true)
                .SetUpdate(true).SetRecyclable(false);
        }

        /// <summary>结束两条位置抖动并回到原位，保留血条滑入、击杀与按钮反馈。</summary>
        private void StopShakes()
        {
            _topShake?.Kill(true);
            _bossShake?.Kill(true);
            _topShake = _bossShake = null;
        }
        /// <summary>打开/关闭时清空“上次看到的状态”，停掉动画并还原尺寸，面板复用时不会带着上一局的缩放或位置。</summary>
        private void ResetAnimationState()
        {
            StopShakes();
            _runModal.Hide();
            _bossShown = _startShown = _tipShown = false;
            _bannerSerial = Service.BannerSerial;
            _bannerUntil = 0;
            _banner.SetActive(false);
            _boonUntil = 0;
            _majorSerial = Service.MajorBannerSerial;
            _boonRect.DOKill(false);
            _boonTitle.transform.DOKill(false);
            _boonRect.localScale = _boonTitle.transform.localScale = Vector3.one;
            _boonRect.localRotation = Quaternion.identity;
            _boon.SetActive(false);
            _modalStamp = default;
            _shownLevel = _shownKills = 0;
            _shownCards = -1;
            Array.Clear(_cardStamps, 0, _cardStamps.Length);
            _nextHandReview = 0;
            _experienceRequired = 0;
            _statusStamp = null;
            _bossLabelStamp = null;
            _startLabelStamp = null;
            _levelStamp = null;
#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
            LabelFormats = 0;
            StableCardSlots = 0;
#endif
            _shownHeart = -1;
            _shownTip = "";
            _heartTween?.Kill(false);
            _xpTween?.Kill(false);
            _bossTween?.Kill(false);
            // 同一 HUD 可能重用。先清空经验条并将白棋归位，再由新棋局第一次刷新落屏。
            if (_xpFill.type == Image.Type.Filled)
            {
                SetExperienceProgress(0f);
            }
            RevUIAnim.Stop(_startBreath);
            _startBreath = RevUIAnimHandle.None;
            RevUIAnim.StopAllOf(this);
            RectTransform[] animated =
            {
                _top, _levelRect, _tipRect, _bossRect, _startRect
            };
            for (int i = 0; i < animated.Length; i++)
            {
                // DOKill(true) 让抖动直接跳到终点（回到原位），再统一还原缩放。
                animated[i].DOKill(true);
                animated[i].localScale = Vector3.one;
            }
            for (int i = 0; i < _cards.Length; i++)
            {
                _cardFoils[i].ShowHandSelection(false, true);
                _cards[i].transform.DOKill(true);
                _cards[i].transform.localScale = Vector3.one;
            }
        }
        /// <summary>退出时先关闭确认遮挡，再停止输入、计时和持有的棋盘表现。</summary>
        protected override void OnClose()
        {
            _runConfirmation?.Dispose();
            _runConfirmation = null;
            CancelCardDrag();
            SetCardDragBinding(false);
            _opening = false;
            _version++;
            RevTimer.CancelAllOf(this);
            ResetAnimationState();
            if (_arena != null)
            {
                RevPool.Return(_arena);
                _arena = null;
            }
        }
    }
}
