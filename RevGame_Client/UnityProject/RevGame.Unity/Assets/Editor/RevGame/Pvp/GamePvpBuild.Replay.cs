using System;
using System.IO;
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

        /// <summary>回放页独占的美术子目录，图集随本次档案打开和关闭。</summary>
        private const string ReplayArt = "PvpDuelReplay/";

        /// <summary>仅导入溪谷回放矢量切片并重制档案，保留玩家对战入口和结算面板原有配置。</summary>
        public static void ImportReplayArt()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode ||
                UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage()?.assetPath == ReplayDirectory + "/DuelReplayLibraryPart.prefab")
            {
                throw new InvalidOperationException("请在编辑态关闭回放档案预制体后制作");
            }
            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../美术/6.3astra生成素材/矢量作图/07_决斗对局回放"));
            ImportPaperSprite(ReplayArt + "DuelReplayArchivePlate", File.ReadAllBytes(Path.Combine(folder, "DuelReplayArchivePlate.png")), Vector4.zero);
            ImportPaperSprite(ReplayArt + "DuelReplayClose", File.ReadAllBytes(Path.Combine(folder, "DuelReplayClose.png")), Vector4.zero, 256);
            ImportPaperSprite(ReplayArt + "DuelReplayEmpty", File.ReadAllBytes(Path.Combine(folder, "DuelReplayEmpty.png")), Vector4.zero, 1024);
            ImportPaperSprite(ReplayArt + "DuelReplayHeading", File.ReadAllBytes(Path.Combine(folder, "DuelReplayHeading.png")), Vector4.zero);
            // 仅拉伸中央留给日期和玩家名的区域，播放章与沙漏保持原比例。
            ImportPaperSprite(ReplayArt + "DuelReplayRow", File.ReadAllBytes(Path.Combine(folder, "DuelReplayRow.png")), new Vector4(196, 0, 196, 0));
            _font = GameAssetBuilder.Font();
            BuildReplayArchive();
            AssetDatabase.SaveAssets();
        }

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
                // 根节点透明拦截穿透点击，原画单独铺屏，前景只在设计框内等比布局。
                root.GetComponent<Image>().color = Color.clear;
                Image artwork = Plate(Rect("Artwork", root.transform, 0, 0, 1, 1), ReplayArt + "DuelReplayArchivePlate", Color.white);
                artwork.type = Image.Type.Simple;
                artwork.gameObject.AddComponent<RevUIArtworkLayout>().Configure(RevUIArtworkFit.Cover);
                RectTransform frame = Rect("SafeFrame", root.transform, 0, 0, 1, 1);
                frame.gameObject.AddComponent<RevUIAdaptiveLayout>()
                    .Configure(RevUIAdaptiveLayoutMode.FitDesignFrame, GameBattleLayout.DesignResolution);
                RectTransform card = Rect("Card", frame, 0, 0, 1, 1);
                // 标题跟随安全框，宽屏裁切背景时保留两侧星芒和完整文字。
                Image heading = Plate(Rect("Heading", card, 0, 0, 1, 1), ReplayArt + "DuelReplayHeading", Color.white);
                heading.raycastTarget = false;
                PlaceDay(heading.rectTransform, 960, 90, 1080, 142);
                // 空目录的插画与保存引导整体显隐，不占用列表滚动空间。
                RectTransform empty = Rect("Empty", card, 0, 0, 1, 1);
                Image book = Plate(Rect("Book", empty, 0, 0, 1, 1), ReplayArt + "DuelReplayEmpty", Color.white);
                book.type = Image.Type.Simple;
                book.preserveAspect = true;
                PlaceDay(book.rectTransform, 960, 455, 708, 354);
                ReplayLabel(empty, "Title", "还没有保存的决斗回放", 704, 950, 82, 40, new Color32(18, 63, 61, 255));
                ReplayLabel(empty, "Hint", "决斗结束后，点击“保存决斗回放”即可在这里查看。", 783, 1000, 72, 30, new Color32(67, 108, 99, 255));
                ReplayLabel(card, "Message", "", 963, 1040, 112, 30, new Color32(13, 65, 62, 255));

                RectTransform close = Rect("Close", card, 0, 0, 1, 1);
                PlaceDay(close, 1797, 117, 112, 112);
                Image closeImage = Plate(close, ReplayArt + "DuelReplayClose", Color.white, true);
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

        /// <summary>把动态提示限制在中央浅色留白中；读档错误也按普通文字显示。</summary>
        private static void ReplayLabel(Transform parent, string name, string content, int y, int width, int height, int size, Color color)
        {
            Label(name, parent, content, 0, 0, 1, 1, size, true);
            Text label = NetText(parent, name, 960, y, width, height, size, color);
            label.supportRichText = false;
            label.verticalOverflow = VerticalWrapMode.Truncate;
        }

        /// <summary>列表仅接收拖动，不绘制底色。真实行才各自绘制一张可播放的横条。</summary>
        private static void BuildReplayRows(Transform card)
        {
            RectTransform area = Rect("Replays", card, 0, 0, 1, 1);
            PlaceDay(area, 960, 554, 1216, 5 * DuelReplayLibraryPart.RowHeight);
            area.gameObject.AddComponent<Image>().color = Color.clear;
            var scroll = area.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.viewport = Rect("Viewport", area, 0, 0, 1, 1);
            scroll.viewport.gameObject.AddComponent<RectMask2D>();
            scroll.content = Rect("Content", scroll.viewport, 0, 1, 1, 1);
            scroll.content.pivot = new Vector2(.5f, 1f);
            // 左右图标等比保留，时间和双方昵称排在两道分隔线之间。
            RectTransform row = Rect("Row", scroll.content, 0, 1, 1, 1);
            row.pivot = new Vector2(.5f, 1f);
            row.sizeDelta = new Vector2(0, DuelReplayLibraryPart.RowHeight - 8f);
            Image image = Plate(row, ReplayArt + "DuelReplayRow", Color.white, true);
            FitMenuSlices(image, row.sizeDelta.y);
            row.gameObject.AddComponent<Button>().targetGraphic = image;

            Text caption = Label("label", row, "", .17f, .11f, .83f, .89f, 30, true);
            caption.color = new Color32(18, 63, 61, 255);
            caption.supportRichText = false;
            caption.resizeTextForBestFit = true;
            caption.resizeTextMinSize = 16;
            caption.resizeTextMaxSize = 30;
            caption.verticalOverflow = VerticalWrapMode.Truncate;
            caption.lineSpacing = 1.08f;
            row.gameObject.SetActive(false);
        }
    }
}
