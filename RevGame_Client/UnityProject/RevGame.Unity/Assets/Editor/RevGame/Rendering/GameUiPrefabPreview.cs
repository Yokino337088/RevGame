using System;
using System.Collections.Generic;
using RevGame.Core;
using RevGame.Data;
using RevGame.UI;
using RevGame.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RevGame.Editor
{
    /// <summary>在 Prefab Mode 为运行时动态槽预览实际美术。临时图形随编辑阶段销毁，保存时先移除。</summary>
    [InitializeOnLoad]
    public sealed partial class GameUiPrefabPreview : IDisposable
    {
        private const string Story = "Assets/GameRes/UI/Panel/Story/StoryPanel.prefab";
        private const string HandCard = "Assets/GameRes/UI/Item/Card/CardItem.prefab";
        private const string Prepare = "Assets/GameRes/UI/Panel/PreparePanel.prefab";
        private const string Reward = "Assets/GameRes/UI/Panel/RewardPanel.prefab";
        private static GameUiPrefabPreview _stagePreview;

        private readonly List<GameObject> _overlays = new List<GameObject>();
        private readonly List<(Image image, Sprite sprite)> _overrides = new List<(Image, Sprite)>();
        private readonly GameObject _root;
        private RawImage _backdrop;

        static GameUiPrefabPreview()
        {
            PrefabStage.prefabStageOpened += OnStageOpened;
            PrefabStage.prefabStageClosing += OnStageClosing;
            PrefabStage.prefabSaving += RemoveFromStage;
            PrefabStage.prefabSaved += OnStageSaved;
            AssemblyReloadEvents.beforeAssemblyReload += DetachStage;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            // 编译重载时用户可能已经在改这份 Prefab。
            EditorApplication.delayCall += RefreshStage;
        }

        private GameUiPrefabPreview(GameObject root)
        {
            _root = root;
        }

        private static void OnStageOpened(PrefabStage stage)
        {
            if (HasPreview(stage.assetPath))
            {
                EditorApplication.delayCall += RefreshStage;
            }
        }

        private static void OnStageClosing(PrefabStage stage)
        {
            RemoveFromStage(stage.prefabContentsRoot);
        }

        private static void RemoveFromStage(GameObject root)
        {
            if (_stagePreview != null && _stagePreview._root == root)
            {
                DetachStage();
            }
        }

        private static void OnStageSaved(GameObject root)
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.prefabContentsRoot == root && HasPreview(stage.assetPath))
            {
                EditorApplication.delayCall += RefreshStage;
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                DetachStage();
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                EditorApplication.delayCall += RefreshStage;
            }
        }

        private static void RefreshStage()
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (EditorApplication.isPlayingOrWillChangePlaymode || stage == null || !HasPreview(stage.assetPath) || _stagePreview != null)
            {
                return;
            }
            _stagePreview = Attach(stage.assetPath, stage.prefabContentsRoot);
            if (_stagePreview != null)
            {
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
            }
        }

        private static void DetachStage()
        {
            EditorApplication.delayCall -= RefreshStage;
            _stagePreview?.Dispose();
            _stagePreview = null;
        }

        /// <summary>同一份排版可挂到实际 Prefab Stage 或离屏验收实例。原控件的序列化属性保持原样。</summary>
        public static GameUiPrefabPreview Attach(string path, GameObject root)
        {
            if (!HasPreview(path))
            {
                return null;
            }

            var preview = new GameUiPrefabPreview(root);
            try
            {
                switch (path)
                {
                    case Story:
                        preview.ShowOpening();
                        break;
                    case HandCard:
                    case Prepare:
                        foreach (var card in root.GetComponentsInChildren<CardItem>(true))
                        {
                            preview.ShowCard(card);
                        }
                        break;
                    case Reward:
                        preview.ShowRewards();
                        break;
                }
                return preview;
            }
            catch
            {
                preview.Dispose();
                throw;
            }
        }

        private static bool HasPreview(string path)
        {
            return path is Story or HandCard or Prepare or Reward;
        }

        /// <summary>离屏大厅沿用正式按钮排版，借用小屋底画与待机首帧作为静态参照，随预览场景释放。</summary>
        public static void PrepareHome(GameObject root, bool showExtras, bool quit)
        {
            root.GetComponent<HomePanel>().PreviewMenuArt(showExtras);
            var backdrop = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/GameRes/Lobby/MagicCottage.png");
            var idle = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/GameRes/Art/Characters/Yaya/Idle24/frame_000.png");
            var frame = ((RectTransform)root.transform).rect.size;
            float cover = Mathf.Max(frame.x / backdrop.width, frame.y / backdrop.height);
            var scene = new GameObject("CottagePreview", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            scene.rectTransform.SetParent(root.transform, false);
            scene.rectTransform.SetAsFirstSibling();
            scene.rectTransform.sizeDelta = new Vector2(backdrop.width, backdrop.height) * cover;
            scene.texture = backdrop;
            var portrait = new GameObject("IdlePreview", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            portrait.rectTransform.SetParent(scene.transform, false);
            portrait.rectTransform.anchorMin = portrait.rectTransform.anchorMax = new Vector2(.255f, .195f);
            portrait.rectTransform.pivot = new Vector2(.5f, 0);
            portrait.rectTransform.anchoredPosition = Vector2.zero;
            portrait.rectTransform.sizeDelta = new Vector2(idle.width, idle.height) * Mathf.Min(frame.y * .76f / idle.height, frame.x * .38f / idle.width);
            portrait.texture = idle;
            if (quit)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameRes/UI/Panel/GameMessageBoxPanel.prefab");
                var dialog = Object.Instantiate(prefab, root.transform.parent, false);
                var rect = (RectTransform)dialog.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                dialog.GetComponent<GameMessageBoxPanel>().PreviewQuit(AssetDatabase.LoadAssetAtPath<Sprite>(
                    "Assets/GameRes/Art/Characters/Yaya/Expressions/YayaExpression_13.png"));
            }
        }

        /// <summary>在入口预览副本中补齐画境和决斗操作。</summary>
        public static void PreparePvpEntry(GameObject root)
        {
            root.GetComponent<RevGame.Pvp.PvpEntryPanel>().PreviewMenuControls();
        }

        /// <summary>只给预览场景里的局域网面板装配运行时双入口和设备行，不切换玩家实际搜索模式。</summary>
        public static void PrepareLan(GameObject root, string mode)
        {
            root.GetComponent<RevGame.Pvp.PvpLanPanel>().PreviewInvitations(mode);
        }

        /// <summary>同时覆盖选角和加载页面的实际名牌、倒计时与角色底板。</summary>
        public static void PrepareDuelFrames(GameObject root)
        {
            root.GetComponent<RevGame.Pvp.DuelPrepPanelBase>().FitPreparationFrames();
        }

        /// <summary>仅在离屏副本折去封面，观察书页导航和附加按钮，不触发翻页或外部链接。</summary>
        public static void PrepareReadingPage(GameObject root)
        {
            root.transform.Find("Cover").gameObject.SetActive(false);
            root.transform.Find("CoverTitle").gameObject.SetActive(false);
            if (root.TryGetComponent<YayaMemoryBookPanel>(out var memories))
            {
                memories.PreviewBookPlates();
                return;
            }
            root.transform.Find("Sponsor")?.gameObject.SetActive(false);
            root.transform.Find("Pages/Author").gameObject.SetActive(false);
            root.transform.Find("Pages/Overview").gameObject.SetActive(true);
        }

        /// <summary>离屏副本仅复用正式按钮排版，不启动战斗。无尽暂停页与三选一互斥显示。</summary>
        public static void PrepareBattleButtons(GameObject root)
        {
            if (root.TryGetComponent<PreparePanel>(out var prepare))
            {
                prepare.FitPreparationButtons();
                return;
            }
            root.GetComponent<RevGame.Endless.EndlessHudPanel>().FitChoiceButtons();
            root.transform.Find("pauseMenu")?.gameObject.SetActive(false);
            root.transform.Find("modal").gameObject.SetActive(true);
        }

        /// <summary>离屏教学询问复用正式动态底板和控件，不开启教学流程。</summary>
        public static void PrepareTutorialChoice(GameObject root)
        {
            root.GetComponent<RevGame.Pvp.PvpEntryPanel>().PreviewTutorialChoice();
        }

        /// <summary>在棋盘副本上比较双方聊天底板的边角。</summary>
        public static void PrepareChatFrames(GameObject root)
        {
            root.GetComponent<RevGame.Pvp.PvpPanel>().PreviewChatFrames();
        }

        /// <summary>调用正式的棋盘按钮排版，邀请示例只在离屏副本上显示。</summary>
        public static void PrepareBoardButtons(GameObject root, bool invitation)
        {
            root.GetComponent<RevGame.Pvp.PvpPanel>().PreviewActionButtons(invitation);
        }

        /// <summary>在离屏副本中读取项目真实六章标题，示例状态只影响本次预览。</summary>
        public static void PrepareChapters(GameObject root, bool progress, int entryChapter, int entryRound)
        {
            var book = AssetDatabase.LoadAssetAtPath<StoryBook>("Assets/GameRes/Config/Story/StoryBook.asset");
            var levels = root.GetComponent<LevelSelectPanel>();
            levels.PreviewChapterArt(book, progress);
            if (entryChapter == 0)
            {
                return;
            }
            if (entryChapter < 1 || entryChapter > Consts.ChapterCount || entryRound < -1)
            {
                throw new ArgumentOutOfRangeException(nameof(entryChapter), "请指定实际章节和合法的示例回合");
            }
            // 只在隔离预览画布上叠放现有通用弹窗，不加载关卡也不触碰存档。
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameRes/UI/Panel/GameMessageBoxPanel.prefab");
            var dialog = Object.Instantiate(prefab, root.transform.parent, false);
            var rect = (RectTransform)dialog.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            dialog.GetComponent<GameMessageBoxPanel>().PreviewChapterEntry(levels, entryChapter, entryRound, entryRound == -1);
        }

        private void ShowOpening()
        {
            var backgroundSlot = _root.transform.Find("storyBackdrop")?.GetComponent<RawImage>();
            Transform view = _root.transform.Find("storyView");
            var book = AssetDatabase.LoadAssetAtPath<StoryBook>("Assets/GameRes/Config/Story/StoryBook.asset");
            var opening = book?.Find("opening");
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/GameRes/Lobby/MagicCottage.png");
            if (backgroundSlot != null && backgroundSlot.texture == null && texture != null)
            {
                _backdrop = AddOverlay<RawImage>(backgroundSlot.rectTransform);
                _backdrop.texture = texture;
                _backdrop.color = Color.white;
            }
            if (view == null || opening?.Lines == null || opening.Lines.Length == 0)
            {
                return;
            }

            var line = opening.Lines[0];
            ShowSprite(view.Find("guide")?.GetComponent<Image>(), book.ResolvePortrait(opening, line, out _));
            Transform card = view.Find("DialogueCard");
            ShowIfEmpty(card, "title", opening.Title);
            ShowIfEmpty(card, "speaker", line.Speaker);
            ShowIfEmpty(card, "dialogue", line.Text);
            ShowIfEmpty(card, "counter", "1 / " + opening.Lines.Length + "    点击任意处 · 下一句");
        }

        private void ShowCard(CardItem item)
        {
            var card = new SerializedObject(item);
            var art = card.FindProperty("artConfig").objectReferenceValue as PieceArtConfig;
            var frames = art?.Find(PieceKind.Swordman, StarTier.One, GameSide.Player)?.idleFrames;
            if (frames != null && frames.Length > 0)
            {
                ShowSprite(card.FindProperty("portrait").objectReferenceValue as Image, frames[0]);
            }
        }

        /// <summary>只给离屏渲染副本装配奖励袋，保留编辑阶段原始预制体。</summary>
        public static void PrepareRewardBags(GameObject root, string sample)
        {
            root.GetComponent<RewardPanel>().PreviewRewardBags(sample);
        }

        /// <summary>预制体编辑阶段维持原图标的非侵入式预览。</summary>
        private void ShowRewards()
        {
            var icons = new SerializedObject(_root.GetComponent<RewardPanel>()).FindProperty("rewardIcons");
            for (int i = 0; i < Mathf.Min(3, icons.arraySize); i++)
            {
                var icon = _root.transform.Find("choice" + i + "/icon")?.GetComponent<Image>();
                ShowSprite(icon, icons.GetArrayElementAtIndex(i).objectReferenceValue as Sprite);
            }
        }

        private void ShowSprite(Image image, Sprite sprite)
        {
            if (image != null && image.overrideSprite == null && sprite != null)
            {
                image.overrideSprite = sprite;
                _overrides.Add((image, sprite));
            }
        }

        private T AddOverlay<T>(RectTransform parent) where T : Graphic
        {
            // 作为原控件的子级跟随锚点移动。隐藏节点不参与编辑器选中、输入或资产保存。
            var overlay = new GameObject("界面版式预览", typeof(RectTransform)) { hideFlags = HideFlags.HideAndDontSave };
            _overlays.Add(overlay);
            var rect = (RectTransform)overlay.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var graphic = overlay.AddComponent<T>();
            graphic.raycastTarget = false;
            return graphic;
        }

        private void ShowIfEmpty(Transform card, string node, string value)
        {
            var source = card?.Find(node)?.GetComponent<Text>();
            if (source == null || !string.IsNullOrEmpty(source.text))
            {
                return;
            }
            Text example = AddOverlay<Text>(source.rectTransform);
            EditorUtility.CopySerialized(source, example);
            example.text = value;
            example.raycastTarget = false;
        }

        /// <summary>读取当前打开的 Prefab Stage 与临时纹理绑定，供编辑态回归确认资产没有被写回。</summary>
        public static object InspectStage()
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            var preview = _stagePreview;
            return new StageState
            {
                prefab = stage?.assetPath,
                dirty = stage != null && stage.scene.isDirty,
                backdrop = preview?._backdrop?.texture?.name,
                spriteOverrides = preview?._overrides.Count ?? 0,
                overlays = preview?._overlays.Count ?? 0
            };
        }

        [Serializable]
        private sealed class StageState
        {
            public string prefab, backdrop;
            public bool dirty;
            public int overlays, spriteOverrides;
        }

        /// <summary>撤下预览层与临时精灵，并在相机释放前归还奖励材质。</summary>
        public void Dispose()
        {
            if (_root != null && _root.TryGetComponent(out RewardPanel reward) && _root.transform.Find("RewardVista") != null)
            {
                reward.ReleaseRewardPreview();
            }
            foreach (var (image, sprite) in _overrides)
            {
                if (image != null && image.overrideSprite == sprite)
                {
                    image.overrideSprite = null;
                }
            }
            _overrides.Clear();
            foreach (GameObject overlay in _overlays)
            {
                if (overlay != null)
                {
                    Object.DestroyImmediate(overlay);
                }
            }
            _overlays.Clear();
        }
    }
}
