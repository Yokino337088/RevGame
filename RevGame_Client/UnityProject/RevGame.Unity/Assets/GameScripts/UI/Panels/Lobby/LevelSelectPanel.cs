// ============================================================
// LevelSelectPanel.cs —— 六章选关。
// 每个按钮固定提交章号；是否解锁由服务判定，禁用外观只是提示，不能替代规则校验。
// ============================================================
using RevGame.Patches;
using RevGame.Data;
using RevGame.Flow;
using RevGame.Services;
using Revolution;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>关卡选择面板负责装配显示与按钮，业务状态从所属流程读取。</summary>
    [RevUIPanel(RevResPath.UI_Panel, RevUILayer.Normal, ExclusiveGroup = "ChapterGrid")]
    public sealed class LevelSelectPanel : RevUIPanel
    {
        /// <summary>由面板绑定阶段填入的大厅按钮控件引用。</summary>
        [RevBind]
        private Button _btnHome;
        /// <summary>由面板绑定阶段填入的提示控件引用。</summary>
        [RevBind]
        private Text _hint;
        /// <summary>六章卡片的控件引用。较早资源包可以只有原标签，选关仍可操作。</summary>
        private (Button Button, Text Title, Image Preview, Text Status, ChapterPreviewHover Hover, SettingsInk Art)[] _chapters;

        /// <summary>让本轮数据与可见控件在首帧就绪，再显露内部图面，避免先看到缓存的旧文字。</summary>
        protected override void PlayOpenTransition(System.Action onDone)
        {
            onDone();
            if (this != null && IsOpened)
            {
                FrontMotion.Open(transform, "grid", null);
                _warmup = new FrontPanelWarmup(this);
            }
        }

        /// <summary>退场时保留原布局，由框架回收面板。</summary>
        protected override void PlayCloseTransition(System.Action onDone)
        {
            FrontMotion.Close(transform, "grid", onDone);
        }

        /// <summary>归还本次选关里已经关闭并保留的设置实例。</summary>
        protected override void OnClose()
        {
            _warmup?.Dispose();
            _warmup = null;
            AudioSettingsPart.ReleaseRetained(this);
        }

        /// <summary>让传送门背景铺满视口，再绑定六个章节入口及各自独立的图片悬停动效。</summary>
        protected override void OnBindView()
        {
            ButtonFeedback.Attach(transform, "btnHome", "btnSettings");
            GameMobileLayout.EnableSafePanel(transform, "screenBackground");
            FrontFrameTrace.Mark("levelBind");
        }

        /// <summary>该实例的装饰和指针监听只创建一次。进度文案每次都由当前服务刷新。</summary>
        private bool _cardsReady;
        /// <summary>选关页持有的确认框、剧情和教学预制体。</summary>
        private FrontPanelWarmup _warmup;

        /// <summary>隐藏状态下每帧最多装配两张卡，六张齐备后再读取进度，避免中途看到半页。</summary>
        protected override async RevTask<bool> PrepareFirstScreenAsync(RevCancellationToken token)
        {
            if (!_cardsReady)
            {
                await RevTaskScheduler.NextFrame();
                if (token.IsCancelled || this == null)
                {
                    return false;
                }
                BeginChapterCards();
                for (int first = 0; first < _chapters.Length; first += 2)
                {
                    if (first != 0)
                    {
                        await RevTaskScheduler.NextFrame();
                        if (token.IsCancelled || this == null)
                        {
                            return false;
                        }
                    }
                    int end = Mathf.Min(first + 2, _chapters.Length);
                    BindChapterCards(first, end);
                    for (int index = first; index < end; ++index)
                    {
                        // 卡片的遮罩和层级固定之后再预备；实际进度只在最后一次刷新时读取。
                        FrontMotionPlayer.PrepareGrid(transform, _chapters[index].Button.transform);
                    }
                    FrontFrameTrace.Mark("chapterBatch");
                }
                _cardsReady = true;
                RefreshView();
            }
            FrontFrameTrace.Mark("levelReady");
            return !token.IsCancelled;
        }

        /// <summary>先装配页头和导航，再建立与原章节顺序一致的引用表。</summary>
        private void BeginChapterCards()
        {
            SettingsInk.DressChapterPage(transform, _hint);
            _chapters = new (Button, Text, Image, Text, ChapterPreviewHover, SettingsInk)[Core.Consts.ChapterCount];
        }

        /// <summary>预览和正式面板共用同一份装配方法，保留原坐标与章节顺序。</summary>
        private void BindChapterCards(int first, int end)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var budget = Revolution.RevFrameBudget.Measure(Revolution.RevFramePhase.RenderPreparation, "RevGame.UI.Grid.ChapterCards");
#endif
            for (int i = first; i < end; i++)
            {
                Transform card = transform.Find("chapter" + (i + 1));
                Image preview = card.Find("chapterPreview")?.GetComponent<Image>();
                var button = card.GetComponent<Button>();
                var title = card.Find("label").GetComponent<Text>();
                var status = card.Find("chapterStatus")?.GetComponent<Text>();
                var hover = preview != null ? ChapterPreviewHover.Attach(preview) : null;
                var art = hover != null && status != null
                    ? SettingsInk.DressChapter(button, (RectTransform)hover.transform, title, status) : null;
                _chapters[i] = (button, title, preview, status, hover, art);
            }
        }

        /// <summary>使用真实章名、解锁边界和已通关记录。首次可挑战的章节用金边提示。</summary>
        protected override void OnRefreshView()
        {
            if (!_cardsReady)
            {
                return;
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
            using var budget = Revolution.RevFrameBudget.Measure(Revolution.RevFramePhase.RenderPreparation, "RevGame.UI.Grid.ChapterRefresh");
#endif
            int unlocked = RevServices.GetRequired<IBattleService>().UnlockedChapter;
            int cleared = RevServices.GetRequired<YayaMemoryProgress>().Cleared;
            var book = RevServices.GetRequired<GameFlow>().StoryContent;
            RenderChapters(book, unlocked, cleared, Balance.NormalRoundsPerChapter);
        }

        /// <summary>由同一份进度得出按钮许可和状态文字，换肤只使用计算结果。</summary>
        private void RenderChapters(StoryBook book, int unlocked, int cleared, int rounds)
        {
            bool foundNext = false;
            for (int i = 0; i < _chapters.Length; i++)
            {
                var card = _chapters[i];
                bool available = i < unlocked;
                bool completed = (cleared & (1 << i)) != 0;
                // 推荐规则只影响这个标记。未解锁不能点，同时最多推荐一章。
                bool next = available && !completed && !foundNext &&
                    GameRulesPatch.Recommend(i + 1, unlocked, available, completed, foundNext);
                foundNext |= next;
                card.Button.interactable = available;
                string title = book.Find("chapter" + (i + 1)).Title;
                string status = !available ? $"通关第 {i} 章解锁" : completed ? "已通关 · 重玩" : next ? "推荐挑战" : "开始挑战";
                if (card.Status == null || card.Preview == null)
                {
                    card.Title.text = title + "\n" + status;
                    continue;
                }
                card.Title.text = title;
                card.Status.text = status;
                card.Art.ShowChapter(card.Title, card.Status, available, completed, next);
                card.Preview.color = available ? Color.white : new Color32(158, 171, 194, 255);
            }
            _hint.text = $"每章 {rounds} 个普通回合 + 1 个 Boss 回合，回合间继承棋盘\n战败退回上一回合，首回合原地重试。离场后可续玩存档。";
        }

#if UNITY_EDITOR
        /// <summary>用正式章节文案和示例进度绘制离屏副本，跳过服务注册、存档写入与战斗初始化。</summary>
        public void PreviewChapterArt(StoryBook book, bool progress)
        {
            _hint = transform.Find("hint").GetComponent<Text>();
            BeginChapterCards();
            BindChapterCards(0, _chapters.Length);
            RenderChapters(book, progress ? 3 : _chapters.Length, progress ? 3 : 0, 9);
        }
#endif

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>开发态将指针进出事件投递给实际图片框。返回失败时说明没有可操作的图片。</summary>
        internal bool PreviewPointerForCheck(int chapter, bool enter, bool mouse)
        {
            if (!IsOpened || chapter < 1 || chapter > _chapters.Length || EventSystem.current == null)
            {
                return false;
            }
            ChapterPreviewHover hover = _chapters[chapter - 1].Hover;
            if (hover == null)
            {
                return false;
            }
            var pointer = new PointerEventData(EventSystem.current) { pointerId = mouse ? -1 : 0 };
            if (enter)
            {
                return ExecuteEvents.Execute(hover.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
            }
            return ExecuteEvents.Execute(hover.gameObject, pointer, ExecuteEvents.pointerExitHandler);
        }

        /// <summary>从实际画布读取背景、卡面、解锁和图片倍率。旧资源包缺少新贴图时返回空名称。</summary>
        internal object ArtworkForCheck()
        {
            Image background = transform.Find("screenBackground").GetComponent<Image>();
            Material material = background.materialForRendering;
            Shader shader = material.shader;
            Texture backdrop = material.HasProperty("_BackdropTex") ? material.GetTexture("_BackdropTex") : null;
            Texture mask = material.HasProperty("_MotionMask") ? material.GetTexture("_MotionMask") : null;
            var cards = new object[_chapters.Length];
            for (int i = 0; i < _chapters.Length; i++)
            {
                var card = _chapters[i];
                cards[i] = new System.Collections.Generic.Dictionary<string, object>
                {
                    ["title"] = card.Title.text, ["status"] = card.Status == null ? "" : card.Status.text,
                    ["preview"] = card.Preview == null || card.Preview.sprite == null ? "" : card.Preview.sprite.name,
                    ["available"] = card.Button.interactable,
                    ["previewZoomPercent"] = card.Preview != null ? Mathf.RoundToInt(card.Preview.rectTransform.localScale.x * 100f) : 0
                };
            }
            return new System.Collections.Generic.Dictionary<string, object>
            {
                ["shader"] = shader.name, ["supported"] = shader.isSupported,
                ["backdrop"] = backdrop == null ? "" : backdrop.name, ["motionMask"] = mask == null ? "" : mask.name,
                ["backgroundRaycast"] = background.raycastTarget, ["cards"] = cards
            };
        }
#endif

        /// <summary>向当前确认框借出已装配的章节标题与预览图，随选关页的资源租约一起结束。</summary>
        internal (string title, Sprite picture) ChapterHeading(int chapter)
        {
            if (_chapters == null || chapter < 1 || chapter > _chapters.Length)
            {
                return default;
            }
            var card = _chapters[chapter - 1];
            return (card.Status != null ? card.Title.text : null, card.Preview != null ? card.Preview.overrideSprite : null);
        }

        /// <summary>点选章节后先显示存档状态，由二次确认提交进入请求。</summary>
        private void OnChapter(int chapter)
        {
            var flow = RevServices.GetRequired<GameFlow>();

            if (!flow.RequestCampaignChapter(chapter))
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
