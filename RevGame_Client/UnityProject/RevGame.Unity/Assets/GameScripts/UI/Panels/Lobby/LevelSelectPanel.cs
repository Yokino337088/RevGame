// ============================================================
// LevelSelectPanel.cs —— 六章选关。
// 每个按钮固定提交章号；是否解锁由服务判定，禁用外观只是提示，不能替代规则校验。
// ============================================================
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
    [RevUIPanel(RevResPath.UI_Panel, RevUILayer.Normal)]
    public sealed class LevelSelectPanel : RevUIPanel
    {
        /// <summary>由面板绑定阶段填入的大厅按钮控件引用。</summary>
        [RevBind]
        private Button _btnHome;
        /// <summary>由面板绑定阶段填入的提示控件引用。</summary>
        [RevBind]
        private Text _hint;
        /// <summary>六章卡片的控件引用。较早资源包可以只有原标签，选关仍可操作。</summary>
        private (Button Button, Text Title, Image Preview, Text Status, ChapterPreviewHover Hover)[] _chapters;

        /// <summary>让传送门背景铺满视口，再绑定六个章节入口及各自独立的图片悬停动效。</summary>
        protected override void OnBindView()
        {
            ButtonFeedback.Attach(transform, "btnHome", "btnSettings");
            GameMobileLayout.EnableSafePanel(transform, "screenBackground");
            _chapters = new (Button, Text, Image, Text, ChapterPreviewHover)[Core.Consts.ChapterCount];
            for (int i = 0; i < _chapters.Length; i++)
            {
                Transform card = transform.Find("chapter" + (i + 1));
                Image preview = card.Find("chapterPreview")?.GetComponent<Image>();
                _chapters[i] = (card.GetComponent<Button>(), card.Find("label").GetComponent<Text>(),
                    preview, card.Find("chapterStatus")?.GetComponent<Text>(),
                    preview != null ? ChapterPreviewHover.Attach(preview) : null);
            }
        }

        /// <summary>使用真实章名、解锁边界和已通关记录。首次可挑战的章节用金边提示。</summary>
        protected override void OnRefreshView()
        {
            int unlocked = RevServices.GetRequired<IBattleService>().UnlockedChapter;
            int cleared = RevServices.GetRequired<YayaMemoryProgress>().Cleared;
            var book = RevServices.GetRequired<GameFlow>().StoryContent;
            bool foundNext = false;
            for (int i = 0; i < _chapters.Length; i++)
            {
                var card = _chapters[i];
                bool available = i < unlocked;
                bool completed = (cleared & (1 << i)) != 0;
                bool next = available && !completed && !foundNext;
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
                card.Status.color = next ? new Color32(255, 216, 132, 255) : new Color32(195, 209, 232, 255);
                card.Button.image.color = next ? new Color32(231, 182, 96, 255)
                    : available ? new Color32(126, 155, 179, 255) : new Color32(89, 106, 136, 255);
                card.Preview.color = available ? Color.white : new Color32(158, 171, 194, 255);
            }
            _hint.text = $"每章 {Balance.NormalRoundsPerChapter} 个普通回合 + 1 个 Boss 回合，回合间继承棋盘\n战败退回上一回合，首回合原地重试；离场后可续玩存档。";
        }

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
