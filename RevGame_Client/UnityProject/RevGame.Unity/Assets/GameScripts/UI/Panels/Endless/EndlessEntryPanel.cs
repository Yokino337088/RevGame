using System;
using System.Collections.Generic;
using System.Text;
using DG.Tweening;
using RevGame.Core;
using RevGame.Data;
using RevGame.Flow;
using RevGame.Services;
using RevGame.UI;
using Revolution;
using UnityEngine;
using UnityEngine.UI;
namespace RevGame.Endless
{
    /// <summary>
    /// 无尽入口：选一个棋阵，点开始。只收集输入，实际加载与存档恢复由唯一的 GameFlow 执行。
    /// 入口继续未完成的局，或在大厅内查看已结算战绩。
    /// 打开与关闭沿用框架弹窗动画，阵型卡按选择状态平滑抬升并显出金边。
    /// </summary>
    [RevUIPanel("UI/Panel/Endless", RevUILayer.Popup, ExclusiveGroup = "EndlessEntry")]
    public sealed class EndlessEntryPanel : RevUIPanel
    {
        /// <summary>入口固定普通难度：难度选择对第一次玩的人没有意义。</summary>
        private const int NormalDifficulty = 0;
        /// <summary>三种开局的定位与战术要点，编号与真实开局棋阵相同。</summary>
        private static readonly string[] FirstWaveTips =
        {
            "弩雨适合打直线来敌。盾战、剑士守外侧，让重弩朝向来路；先补漏怪的一侧。",
            "炎环适合对付成群敌人。盾战先挡住来路，火法放在内侧；等敌人聚拢再发挥范围伤害。",
            "守眼适合稳守棋心。在外围分散布防，保留眼位石，让牧师留在内侧支援。"
        };
        /// <summary>开局 HUD 的紧凑提示，避免在布阵期间遮挡手牌和棋盘。</summary>
        internal static string FormationReminder(int formation)
        {
            return formation switch
            {
                0 => "外侧挡敌\n重弩对准来路",
                1 => "盾战守外侧\n火法留内侧",
                2 => "保住眼位石\n牧师内侧支援",
                _ => "点手牌，再点棋盘\n摆好后点开战"
            };
        }
        /// <summary>预制体中 best 的文字控件，用来显示最优。</summary>
        [RevBind("best")] private Text _best;
        /// <summary>预制体中 resume 对应的续接节点，由面板在绑定阶段取得。</summary>
        [RevBind("resume")] private GameObject _resume;
        /// <summary>当前入口的替换确认或战绩查看窗，关闭入口时立即销毁。</summary>
        private GameConfirmation _entryDialog;
        /// <summary>读取存档时生成的入口摘要，入口关闭后随面板丢弃。</summary>
        private (string Description, bool Settled) _savedRun;
        /// <summary>续玩和查看上局战绩共用的现有按钮标题。</summary>
        private Text _resumeLabel;
        /// <summary>选阵下方的开局预览，早期预制体没有此节点。</summary>
        private Text _formationPreview;
        /// <summary>保留完整三行描述给现有诊断入口。</summary>
        private string _description;
        /// <summary>上次显示的棋阵编号，重开时重新读取正式表。</summary>
        private int _shownFormation = -1;
        /// <summary>隔离 Play 的新开和续玩都走内存槽，界面不会写玩家存档。</summary>
        private static bool Isolated => RevServices.GetRequired<StoryProgress>().IsIsolated;
        /// <summary>三个牌面各自保留鼠标倾角，面板只提交选中程度。</summary>
        private readonly CardFoilInteraction[] _formations = new CardFoilInteraction[3];
        /// <summary>切换前的实际权重，连点时从上一段停下的位置接续。</summary>
        private readonly float[] _selectionStart = new float[3];
        /// <summary>三张牌共用一次选阵过渡，重入、关闭或销毁时由面板停止。</summary>
        private Tween _selectionTween;
        /// <summary>当前选中的棋阵序号。</summary>
        private int _formation;
        /// <summary>本次打开时读取的个人战绩，用于入口展示历史最高分。</summary>
        private EndlessRecordBook _records;
        /// <summary>麦田、荒野、浅海、荒野各占四分之一圈，时间只属于当前选阵页。</summary>
        internal const float CycleSeconds = 24f;
        /// <summary>只给 Shader 送一个归一化时间，颜色和形状都由 GPU 计算。</summary>
        private static readonly int CycleId = RevShader.Id("_Cycle");
        /// <summary>沿用原来的全幅节点和安全区布局，不再依赖背景图。</summary>
        [RevBind("templeArt")] private RawImage _portal;
        /// <summary>预制体共享的初始材质，关窗时恢复，绝不写入进度。</summary>
        private Material _portalTemplate;
        /// <summary>本次显示期间独占的画布材质，回池前解除引用并释放。</summary>
        private RevShaderMaterial _portalPaint;
        /// <summary>独立于战斗暂停的循环时钟，退出或重新打开前终止。</summary>
        private Tween _portalClock;

        /// <summary>本轮快照先落屏，再开始弹入，让动画中可见的按钮已经对应当前续档。</summary>
        protected override void PlayOpenTransition(Action onDone)
        {
            FrontFrameTrace.Mark("endlessReveal");
            // 从真正露出面板时起算，后台预热的时间不能吃掉金色麦田的开场。
            _portalClock = DOVirtual.Float(0f, 1f, CycleSeconds, PaintPortal)
                .SetEase(Ease.Linear).SetLoops(-1, LoopType.Restart).SetUpdate(true).SetRecyclable(false);
            RevGame.UI.FrontMotion.Open(transform, "grid", onDone);
        }

        /// <summary>每帧只写一个浮点数，时间首尾在 Shader 内对应相同的麦浪。</summary>
        private void PaintPortal(float cycle)
        {
            _portalPaint.Material.SetFloat(CycleId, cycle);
        }

        /// <summary>先停止写入，再摘下并释放材质。取消打开和正常关闭共用这条路径。</summary>
        private void ReleasePortal()
        {
            _portalClock?.Kill();
            _portalClock = null;
            if (_portalPaint == null)
            {
                return;
            }
            if (_portal != null)
            {
                _portal.material = _portalTemplate;
            }
            _portalPaint.Dispose();
            _portalPaint = null;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>供开发态定帧。零到二十四秒定位并暂停，负一从原位置继续，关闭后自动恢复。</summary>
        internal void PreviewPortal(float seconds)
        {
            if (_portalClock == null || !IsOpened || !(seconds == -1f || seconds >= 0f && seconds <= CycleSeconds))
            {
                throw new RevGMUsageException("请打开无尽选阵页，输入 0～24 秒定帧或 -1 继续。");
            }
            if (seconds == -1f)
            {
                _portalClock.Play();
            }
            else
            {
                _portalClock.Goto(seconds, false);
            }
        }
#endif

        /// <summary>阵容与操作区同时收回，麦田只淡出。</summary>
        protected override void PlayCloseTransition(Action onDone)
        {
            RevGame.UI.FrontMotion.Close(transform, "grid", onDone);
        }
        /// <summary>绑定棋阵光泽、续玩标题与全幅背景，关闭按钮跟随视口安全区的右上边缘。</summary>
        protected override void OnBindView()
        {
            _portalTemplate = _portal.material;
            RevGame.UI.ButtonFeedback.Attach(transform, "start", "resume", "close");
            RevGame.UI.GameMobileLayout.EnableBoardFrame(transform, leftNodes: null, rightNodes: new[] { "close" },
                topNodes: new[] { "close" }, bottomNodes: null, fullBleedPaths: new[] { "templeArt" });
            _resumeLabel = _resume.GetComponentInChildren<Text>(true);
            _formationPreview = transform.Find("formationPreview")?.GetComponent<Text>();
            if (_formationPreview != null)
            {
                _formationPreview.resizeTextForBestFit = true;
                _formationPreview.resizeTextMinSize = 19;
                _formationPreview.resizeTextMaxSize = _formationPreview.fontSize;
            }
            FrontFrameTrace.Mark("endlessBind");
        }

        /// <summary>每轮入场都等到本次存档结果就绪，避免缓存状态提前落屏。</summary>
        private bool _ready;

        /// <summary>读档与装配并行。每帧最多创建一张牌的光泽与交互，不改选中时钟和点击矩形。</summary>
        protected override async RevTask<bool> PrepareFirstScreenAsync(RevCancellationToken token)
        {
            var lobby = RevUI.Get<HomePanel>();
            var standby = lobby != null ? lobby.EntryWarmup : null;
            bool reserved = standby?.ReservingGrid == true;
            // 预备只建立表现。没有预备窗口时沿用原本并行读档的路径。
            var snapshot = reserved ? default : ReadSnapshot(token);
            _shownFormation = -1;
            // 独立材质在隐藏阶段完成初始化；背景循环仍只在真正露出时启动。
            ReleasePortal();
            _portalPaint = RevShader.OwnMaterial(_portalTemplate);
            _portal.material = _portalPaint.Material;
            PaintPortal(0f);
            FrontMotionPlayer.PrepareGrid(transform, _portal.transform);
            for (int i = 0; i < _formations.Length; i++)
            {
                if (_formations[i] != null)
                {
                    continue;
                }
                await RevTaskScheduler.NextFrame();
                if (token.IsCancelled || this == null)
                {
                    return false;
                }
                FrontFrameTrace.Mark("cardBegin");
                var tile = transform.Find("formation" + i);
                // 确认选阵和悬停是两个独立的状态。指针离开时，已经选中的牌仍保持抬升。
                _formations[i] = CardFoilInteraction.Attach(tile.GetComponent<Button>(), tile.GetComponent<Image>(),
                    tile.Find("icon").GetComponent<Image>(), tile.Find("selection").GetComponent<Image>());
                _formations[i].SetSelection(i == _formation ? 1f : 0f);
                FrontMotionPlayer.PrepareGrid(transform, tile);
                FrontFrameTrace.Mark("cardEnd");
                if (i == 0)
                {
                    // 避免最后一张牌、动态字号和整页动效在交割时集中更新。
                    if (reserved)
                    {
                        PrepareFirstLabels();
                    }
                    else
                    {
                        UpdateFormationCopy();
                    }
                    FrontMotionPlayer.PrepareGrid(transform, _formationPreview != null ? _formationPreview.transform : null);
                    FrontMotionPlayer.PrepareGrid(transform, transform.Find("handRow"));
                    FrontMotionPlayer.PrepareGrid(transform, transform.Find("tipRow"));
                }
            }
            if (reserved)
            {
                // 先让最后一张牌在隐藏画布生成网格，等待期间归还共享缓冲，不能占住其他窗口的预算。
                await RevTaskScheduler.NextFrame();
                if (token.IsCancelled || this == null)
                {
                    return false;
                }
                FrontMotion.Reset(transform);
                if (!await standby.WaitForClick(token) || token.IsCancelled || this == null)
                {
                    return false;
                }
                snapshot = ReadSnapshot(token);
                UpdateFormationCopy();
            }
            var data = await snapshot;
            if (token.IsCancelled || this == null)
            {
                return false;
            }
            var home = RevUI.Get<HomePanel>();
            if (home == null || !home.IsOpened || home.IsCovered || RevServices.GetRequired<GameFlow>().IsGameplayBlocked)
            {
                return false;
            }
            FrontFrameTrace.Mark("entryData");
            _savedRun = (data.Description, data.Settled);
            _records = data.Records;
            _ready = true;
            ApplySelection(1f);
            FrontFrameTrace.Mark("entrySelected");
            RefreshView();
            FrontFrameTrace.Mark("endlessReady");
            // 等本轮排版真正提交过一次，再开始淡入。取消期间仍归还本轮材质和借用网格。
            await RevTaskScheduler.NextFrame();
            return !token.IsCancelled && this != null && home != null && home.IsOpened && !home.IsCovered &&
                !RevServices.GetRequired<GameFlow>().IsGameplayBlocked;
        }

        /// <summary>只在玩家请求已接单时读取当前存档，不复用上一轮的记录。</summary>
        private static RevTask<(string Description, bool Settled, EndlessRecordBook Records)> ReadSnapshot(RevCancellationToken token)
        {
            FrontFrameTrace.Mark("entryRead");
            return RevServices.GetRequired<EndlessService>().ReadEntryAsync(Isolated, token);
        }

        /// <summary>在原控件上使用真实尺寸排字。首行和提示仅作字形准备，交割前必定以本次业务结果覆盖。</summary>
        private void PrepareFirstLabels()
        {
            if (_formationPreview == null)
            {
                return;
            }
            _formationPreview.text = FrontPanelWarmup.FormationGlyphs();
            if (transform.Find("tipRow") is Transform tip)
            {
                tip.GetComponent<Text>().text = FirstWaveTips[0];
            }
            if (_best.font != null && _best.font.dynamic)
            {
                int size = Mathf.Max(1, Mathf.RoundToInt(_best.fontSize * _best.pixelsPerUnit));
                _best.font.RequestCharactersInTexture("最高战绩 0123456789", size, _best.fontStyle);
            }
        }

        /// <summary>文案跟随实际选择立即切换，牌面进度只交给选阵过渡，普通刷新不打断它。</summary>
        protected override void OnRefreshView()
        {
            if (!_ready)
            {
                return;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var budget = Revolution.RevFrameBudget.Measure(Revolution.RevFramePhase.RenderPreparation, "RevGame.UI.Grid.EndlessRefresh");
#endif
            UpdateFormationCopy();
            bool hasSave = !string.IsNullOrEmpty(_savedRun.Description);
            if (_resume.activeSelf != hasSave)
            {
                _resume.SetActive(hasSave);
            }
            if (hasSave)
            {
                _resumeLabel.text = _savedRun.Settled ? "查看上局战绩" : "继续上局";
            }
            long best = BestScore();
            var trophy = transform.Find("trophy");
            if (trophy != null)
            {
                // 无续档时把唯一操作居中。首局提示使用整块战绩栏。
                trophy.gameObject.SetActive(best > 0);
                _best.rectTransform.anchoredPosition = new Vector2(best > 0 ? 30 : 0, 350);
                _best.rectTransform.sizeDelta = new Vector2(best > 0 ? 320 : 382, 53);
                ((RectTransform)transform.Find("start")).anchoredPosition = new Vector2(hasSave ? -198 : 0, -397);
                _resume.transform.Find("continueIcon").gameObject.SetActive(!_savedRun.Settled);
                _resume.transform.Find("recordsIcon").gameObject.SetActive(_savedRun.Settled);
            }
            string text = best > 0 ? "最高战绩 " + best : hasSave ? "选择棋阵，开始新的挑战" : "第一次挑战，选一个棋阵吧";
            if (_best.text != text)
            {
                _best.text = text;
            }
        }

        /// <summary>只在真实打开或选择变化时生成说明，预热字形不执行开局顺序规则。</summary>
        private void UpdateFormationCopy()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var budget = Revolution.RevFrameBudget.Measure(Revolution.RevFramePhase.RenderPreparation, "RevGame.UI.Grid.FormationCopy");
#endif
            if (_formationPreview != null && _shownFormation != _formation)
            {
                _description = DescribeFormation(_formation);
                FrontFrameTrace.Mark("entryDescription");
                var hand = transform.Find("handRow");
                if (hand != null)
                {
                    // 每次换阵只更新一次三行，列名由新版预制体持有。
                    var rows = _description.Split('\n');
                    _formationPreview.text = rows[0].Replace("开局棋子  ", "");
                    hand.GetComponent<Text>().text = rows.Length > 1 ? rows[1].Replace("起手手牌  ", "") : "";
                    transform.Find("tipRow").GetComponent<Text>().text = rows.Length > 2 ? rows[2].Replace("首波打法  ", "") : "";
                }
                else
                {
                    _formationPreview.text = _description;
                }
                _shownFormation = _formation;
            }
        }

        /// <summary>按正式开局表统计已上盘棋种。眼位石单列，并从实际开局规则取手牌。</summary>
        private static string DescribeFormation(int formation)
        {
            var table = RevDataTableManager.Get<EndlessFormationTable>();
            if (table == null)
            {
                return "棋阵资料未加载";
            }
            var text = FormationPieces(table, formation);
            var hand = EndlessService.OpeningHand(formation);
            text.Append("\n起手手牌  ").Append(PieceCatalog.Get(hand.Primary, StarTier.One).DisplayName)
                .Append(" · ").Append(PieceCatalog.Get(hand.Guard, StarTier.One).DisplayName)
                .Append(" · ").Append(PieceCatalog.Get(hand.Ranged, StarTier.One).DisplayName);
            return text.Append("\n首波打法  ").Append(FirstWaveTips[formation]).ToString();
        }

        /// <summary>预备阶段只取棋阵里已有的棋子名和首波提示，不查玩家档案、不预判手牌顺序。</summary>
        internal static string FirstFormationGlyphs(EndlessFormationTable table)
        {
            return FormationPieces(table, 0).ToString().Replace("开局棋子  ", "");
        }

        /// <summary>从同一份配置生成上盘棋子行，字形预取与点击后的实际说明共用这段格式化。</summary>
        private static StringBuilder FormationPieces(EndlessFormationTable table, int formation)
        {
            var counts = new Dictionary<PieceKind, int>();
            int stones = 0;
            foreach (EndlessFormation row in table.All)
            {
                if (row.Formation != formation)
                {
                    continue;
                }
                if (row.Stone != 0)
                {
                    stones++;
                    continue;
                }
                PieceKind kind = EndlessConfig.FormationKind(row);
                counts.TryGetValue(kind, out int count);
                counts[kind] = count + 1;
            }

            var text = new StringBuilder(128).Append("开局棋子  ");
            bool first = true;
            foreach (var pair in counts)
            {
                if (!first)
                {
                    text.Append(" · ");
                }
                text.Append(PieceCatalog.Get(pair.Key, StarTier.One).DisplayName).Append('×').Append(pair.Value);
                first = false;
            }
            if (stones > 0)
            {
                if (!first)
                {
                    text.Append(" · ");
                }
                text.Append("眼位石×").Append(stones);
            }
            return text;
        }
        /// <summary>从本地纪录里找普通难度的最高分。</summary>
        private long BestScore()
        {
            long best = 0;
            if (_records == null)
            {
                return best;
            }
            if (_records.bestByDifficulty != null && _records.bestByDifficulty.Length > NormalDifficulty)
            {
                EndlessRecord record = _records.bestByDifficulty[NormalDifficulty];
                if (record != null && record.version == 1)
                {
                    best = record.score;
                }
            }
            for (int i = 0; i < _records.records.Count; i++)
            {
                EndlessRecord record = _records.records[i];
                if (record.version == 1 && record.difficulty == NormalDifficulty)
                {
                    best = Math.Max(best, record.score);
                }
            }
            return best;
        }
        /// <summary>玩家按钮与 GM 共用。先提交实际阵型，过渡途中点开始也会使用刚选的阵型。</summary>
        internal void Pick(int index)
        {
            if (index == _formation)
            {
                return;
            }
            // 不跳到旧动画终点。快速跨过三张牌时，尚未落平的第一张也从当前高度回落。
            _selectionTween?.Kill();
            for (int i = 0; i < _formations.Length; i++)
            {
                _selectionStart[i] = _formations[i].Selection;
            }
            _formation = index;
            RefreshView();
            _selectionTween = DOVirtual.Float(0f, 1f, CardFoilInteraction.SelectionSeconds, ApplySelection)
                .SetEase(Ease.InOutSine).SetUpdate(true).SetRecyclable(false);
        }

        /// <summary>同一条缓动曲线同时交接旧牌和新牌的视觉权重，不会出现两张都完全亮起的中间帧。</summary>
        private void ApplySelection(float progress)
        {
            for (int i = 0; i < _formations.Length; i++)
            {
                float target = i == _formation ? 1f : 0f;
                _formations[i].SetSelection(Mathf.Lerp(_selectionStart[i], target, progress));
            }
        }

        /// <summary>先停止过渡，再将网格和金底还原。兼容预热取消、关闭回池和直接释放。</summary>
        private void ReleaseSelection()
        {
            _selectionTween?.Kill();
            _selectionTween = null;
            foreach (CardFoilInteraction card in _formations)
            {
                if (card != null)
                {
                    card.SetSelection(0f);
                }
            }
        }

        /// <summary>开发态读取已显示的阵型文案，旧预制体缺少节点时返回空串。</summary>
        internal string FormationPreviewText => _description ?? string.Empty;
        /// <summary>把阵型 0 操作交给 Pick，复用无尽界面的原有处理。</summary>
        [RevButtonClick("formation0")] private void Formation0()
        {
            Pick(0);
        }
        /// <summary>把阵型 1 操作交给 Pick，复用无尽界面的原有处理。</summary>
        [RevButtonClick("formation1")] private void Formation1()
        {
            Pick(1);
        }
        /// <summary>把阵型 2 操作交给 Pick，复用无尽界面的原有处理。</summary>
        [RevButtonClick("formation2")] private void Formation2()
        {
            Pick(2);
        }
        /// <summary>准备新局。活动续档需要确认替换，已结算战绩允许直接开始新挑战。</summary>
        [RevButtonClick("start")]
        private void StartRun()
        {
            if (_entryDialog?.IsOpen == true)
            {
                return;
            }
            bool isolated = Isolated;
            int formation = _formation;
            if (string.IsNullOrEmpty(_savedRun.Description) || _savedRun.Settled)
            {
                BeginNewRun(formation, isolated);
                return;
            }

            _entryDialog = new GameConfirmation("开始新的无尽挑战？",
                _savedRun.Description + "\n新局成功进入战场后会替换这份续档。",
                "开始新局", "取消", () => BeginNewRun(formation, isolated));
        }

        /// <summary>把确认时选定的棋阵交给流程，旧槽由流程在新首屏就绪后替换。</summary>
        private static void BeginNewRun(int formation, bool isolated)
        {
            RevServices.GetRequired<GameFlow>().EnterEndless(formation, NormalDifficulty, Environment.TickCount, isolated: isolated);
        }

        /// <summary>未结算时提交续玩；已结算时直接在大厅展示保存的战绩。</summary>
        [RevButtonClick("resume")]
        private void Resume()
        {
            if (_entryDialog?.IsOpen == true || string.IsNullOrEmpty(_savedRun.Description))
            {
                return;
            }
            if (_savedRun.Settled)
            {
                _entryDialog = new GameConfirmation("上局战绩", _savedRun.Description, null, "关闭");
                return;
            }
            RevServices.GetRequired<GameFlow>().EnterEndless(0, NormalDifficulty, 1, resume: true, isolated: Isolated);
        }

        /// <summary>退出入口时停止流彩和选阵过渡，释放确认框及其点击遮挡。</summary>
        protected override void OnClose()
        {
            ReleasePortal();
            _ready = false;
            ReleaseSelection();
            _entryDialog?.Dispose();
            _entryDialog = null;
        }
        /// <summary>直接销毁或取消打开时，也要归还面板的流彩材质和选阵过渡。</summary>
        protected override void OnRelease()
        {
            ReleaseSelection();
            ReleasePortal();
        }
        /// <summary>把返回操作交给 CloseSelf，复用无尽界面的原有处理。</summary>
        [RevButtonClick("close")] private void Back()
        {
            CloseSelf();
        }
    }
}
