using System;
using RevGame.Pvp;
using RevGame.UI;
using Revolution;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>玩家对战入口和本机回放档案的固定美术配方，编辑态生成正式预制体。</summary>
    public static partial class GamePvpBuild
    {
        /// <summary>档案目录单独分包，供大厅和决斗结算按需借用。</summary>
        private const string ReplayDirectory = "Assets/GameRes/UI/Panel/Pvp/DuelReplay";

        /// <summary>只重新制作玩家对战入口和档案，保留服务器、局域网和对局场景。</summary>
        public static string BuildReplayUiAssets()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("请先退出 Play 再制作回放 UI");
            }
            _font = GameAssetBuilder.Font();
            BuildEntryAndReplay();
            AssetDatabase.SaveAssets();
            return "已保存玩家对战入口和回放档案";
        }

        /// <summary>制作已有进入方式和底部入口，回放档案作为两处可复用的独立资产保存。</summary>
        private static void BuildEntryAndReplay()
        {
            const string tutorialArt = "PvpMenu/PvpGoTutorialButton";
            const string replayArt = "PvpMenu/PvpDuelReplayButton";
            // 保留左圈和两侧圆端，只伸缩无文字的纸面，避免不同入口宽度把图标压成椭圆。
            var buttonBorder = new Vector4(386, 0, 166, 0);
            SetBorder(tutorialArt, buttonBorder, fullRect: true);
            SetBorder(replayArt, buttonBorder, fullRect: true);
            Menu("PvpEntryPanel", typeof(PvpEntryPanel), root =>
            {
                Label("heading", root, "玩家对战", .19f, .82f, .81f, .94f, 43, true);
                Label("subtitle", root, "选择一种方式，与棋友相遇", .16f, .74f, .84f, .82f, 25, true);
                string[] names = { "server", "lan", "computer", "local" };
                string[] labels = { "服务器匹配", "局域网联机", "本地人机对局", "本地双人对局" };
                string[] art = { "PvpServerButton", "PvpLanButton", "PvpComputerButton", "PvpLocalButton" };
                for (int i = 0; i < names.Length; i++)
                {
                    float y = .61f - i * .125f;
                    Button choice = Button(names[i], root, labels[i], .24f, y, .76f, y + .105f, 30, "PvpMenu/" + art[i], .08f);
                    ((Image)choice.targetGraphic).preserveAspect = true;
                }
                Button agent = Button("agentSettings", root, "Agent设置", .4894f, .0585f, .698f, .15f, 25,
                    "PvpMenu/PvpAgentButton", .12f);
                ((Image)agent.targetGraphic).preserveAspect = true;
                ReplayFooter("tutorialReplay", root, "围棋教学", .25f, .459f, tutorialArt);
                ReplayFooter("duelReplays", root, "决斗对局回放", .729f, .952f, replayArt);
            });
            BuildReplayArchive();
        }

        /// <summary>按菜单底板坐标放置入口，文字排在图标右侧的留白中央。</summary>
        private static void ReplayFooter(string name, Transform parent, string caption, float left, float right, string sprite)
        {
            const float bottom = .0585f;
            const float top = .15f;
            Button button = Button(name, parent, caption, left, bottom, right, top, 27, sprite, .31f);
            FitMenuSlices((Image)button.targetGraphic, (top - bottom) * MenuPlateRatio * GameBattleLayout.DesignResolution.y);
        }

        /// <summary>把资产、控件和安全区保存在回放 Part 上，运行时只绑定列表内容。</summary>
        private static void BuildReplayArchive()
        {
            if (!AssetDatabase.IsValidFolder(ReplayDirectory))
            {
                AssetDatabase.CreateFolder("Assets/GameRes/UI/Panel/Pvp", "DuelReplay");
            }
            var root = new GameObject(nameof(DuelReplayLibraryPart), typeof(RectTransform), typeof(Image), typeof(DuelReplayLibraryPart));
            try
            {
                StretchRoot(root);
                // 遮罩随宿主占满可交互区域，内容仍居中内接到安全设计框中。
                root.GetComponent<Image>().color = new Color(.045f, .04f, .045f, .88f);
                RectTransform frame = Rect("SafeFrame", root.transform, 0, 0, 1, 1);
                frame.gameObject.AddComponent<RevUIAdaptiveLayout>()
                    .Configure(RevUIAdaptiveLayoutMode.FitDesignFrame, GameBattleLayout.DesignResolution);
                RectTransform card = Rect("Card", frame, .12f, .12f, .88f, .88f);
                Image plate = Plate(card, "PvpDuelReplay/DuelReplayArchivePlate", Color.white);
                plate.type = Image.Type.Simple;
                plate.preserveAspect = true;
                Label("Heading", card, "决斗对局回放", .18f, .83f, .82f, .96f, 46, true);
                Label("Message", card, "", .22f, .075f, .78f, .185f, 26, true);

                // 关闭点独立占右上角，正方形框保留 X 的圆形轮廓和可点击面积。
                RectTransform close = Rect("Close", card, .945f, .895f, .945f, .895f);
                close.sizeDelta = new Vector2(72f, 72f);
                Image closeImage = Plate(close, "UI_Buy_btnClose", Color.white, true);
                closeImage.type = Image.Type.Simple;
                closeImage.preserveAspect = true;
                close.gameObject.AddComponent<Button>().targetGraphic = closeImage;
                BuildReplayRows(card);

                if (PrefabUtility.SaveAsPrefabAsset(root, ReplayDirectory + "/" + nameof(DuelReplayLibraryPart) + ".prefab") == null)
                {
                    throw new InvalidOperationException("无法保存决斗回放档案");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>搭好回放滚动视口和纸底模板。两行文字在底图中央排列，行间距由虚拟列表统一控制。</summary>
        private static void BuildReplayRows(Transform card)
        {
            RectTransform area = Rect("Replays", card, .11f, .22f, .89f, .80f);
            area.gameObject.AddComponent<Image>().color = new Color(.32f, .20f, .10f, .055f);
            var scroll = area.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.viewport = Rect("Viewport", area, 0, 0, 1, 1);
            scroll.viewport.gameObject.AddComponent<RectMask2D>();
            scroll.content = Rect("Content", scroll.viewport, 0, 1, 1, 1);
            scroll.content.pivot = new Vector2(.5f, 1f);
            // 用户给的纸底已有共享 Sprite 和切片边界。留出行间距并让文字区域两侧等宽。
            RectTransform row = Rect("Row", scroll.content, 0, 1, 1, 1);
            row.pivot = new Vector2(.5f, 1f);
            row.sizeDelta = new Vector2(0, DuelReplayLibraryPart.RowHeight - 8f);
            Image image = Plate(row, "UI_achieveItem_imgBK", Color.white, true);
            FitMenuSlices(image, row.sizeDelta.y);
            row.gameObject.AddComponent<Button>().targetGraphic = image;

            Text caption = Label("label", row, "", .05f, .09f, .95f, .91f, 30, true);
            caption.supportRichText = false;
            caption.resizeTextForBestFit = true;
            caption.resizeTextMinSize = 18;
            caption.resizeTextMaxSize = 30;
            caption.verticalOverflow = VerticalWrapMode.Truncate;
            caption.lineSpacing = 1.08f;
            row.gameObject.SetActive(false);
        }
    }
}
