using UnityEngine;
using UnityEngine.UI;

namespace RevGame.UI
{
    /// <summary>大厅与通用弹窗用同一套矢量绘制。预制体持有静态图层，运行时只切换状态。</summary>
    public sealed partial class SettingsInk
    {
        /// <summary>根据实际面板宽高绘制青瓷圆角、金边和远山，退出时为左侧立绘留出夕阳。</summary>
        private void DrawDialog(VertexHelper vh, Vector2 size)
        {
            float bottom = -size.y * .5f + 10;
            float half = size.x * .5f - 24;
            Box(vh, Vector2.down * 7, size, 40, new Color32(10, 48, 40, 115), rim: 12);
            Box(vh, Vector2.zero, size, 40, Ink, Jade, 8);
            Box(vh, Vector2.zero, size - Vector2.one * 12, 34, new Color32(230, 181, 91, 255), Cream, 5);
            Box(vh, Vector2.zero, size - Vector2.one * 18, 31, new Color32(228, 242, 222, 255), Cream);
            Ridge(vh, -half, 110, bottom, 64, new Color32(74, 154, 128, 122), 2);
            Ridge(vh, -140, half, bottom, 58, new Color32(91, 166, 138, 112), 4);
            if (!_selected)
            {
                return;
            }

            // 夕阳与山脊仅作立绘衬景，文案区域保持干净。
            Disc(vh, -350, 29, 184, new Color32(255, 231, 167, 188));
            Disc(vh, -350, 29, 165, new Color32(255, 247, 211, 245));
            Ridge(vh, -half, -30, bottom, 220, new Color32(101, 183, 148, 120), 1);
            Ridge(vh, -half, -70, bottom, 140, new Color32(47, 130, 108, 122), 3);
            Spark(vh, new Vector2(-492, 116), 15, Amber);
            Spark(vh, new Vector2(-180, 152), 10, Amber);
            for (int side = -1; side <= 1; side += 2)
            {
                Triangle(vh, new Vector2(205 + side * 48, 163), new Vector2(205 + side * 48, 168),
                    new Vector2(205 + side * 208, 165), new Color32(205, 158, 76, 255));
                Spark(vh, new Vector2(205 + side * 228, 165), 9, Amber);
            }
            Disc(vh, 193, 170, 20, Ink);
            Disc(vh, 187, 177, 6, new Color32(105, 149, 127, 255));
            Disc(vh, 219, 160, 20, Ink);
            Disc(vh, 219, 160, 17, Cream);
            Spark(vh, new Vector2(228, 187), 9, Amber);
        }

        /// <summary>取预制体已有的图形。旧包没有图层时即时补一次，避免重复叠画。</summary>
        internal static SettingsInk Face(Transform parent, string name, Style style, bool selected = false)
        {
            var face = parent.Find(name)?.GetComponent<SettingsInk>();
            if (face == null)
            {
                var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
                rect.SetParent(parent, false);
                rect.SetAsFirstSibling();
                GameMobileLayout.StretchToParent(rect);
                face = rect.gameObject.AddComponent<SettingsInk>();
            }
            face.Configure(style, selected);
            face.raycastTarget = false;
            return face;
        }

#if UNITY_EDITOR
        /// <summary>制作阶段移除被矢量层替代的贴图。保留 Image 供原来的按钮事件和滑杆裁切使用。</summary>
        private static void Unlink(Image image)
        {
            image.overrideSprite = null;
            image.sprite = null;
            image.type = Image.Type.Simple;
            image.color = Color.clear;
            image.canvasRenderer.cullTransparentMesh = true;
        }

        /// <summary>从指定入口创建正式图层，编辑态保持按钮原本的目标便于克隆和装配按压反馈。</summary>
        public static void BakeEntry(Button button)
        {
            string key = button.name;
            Style style = key switch
            {
                "btnPlay" => Style.Campaign,
                "btnEndless" => Style.Hourglass,
                "btnPvP" => Style.Match,
                "btnQuit" => Style.Exit,
                "btnProjectOpenSource" => Style.Source,
                "btnMemories" => Style.Album,
                "btnCottageStory" => Style.Cottage,
                "btnSettings" => Style.Gear,
                "btnHome" => Style.Back,
                _ => throw new System.ArgumentException(key)
            };
            var original = button.GetComponent<Image>();
            Unlink(original);
            Face(button.transform, "LobbyInk", style);
            DressEntry(button.transform.parent, key, style);
            button.targetGraphic = original;
        }

        /// <summary>为指定的四个正式预制体保存图层。保留真实章画、徽章、背景和业务脚本。</summary>
        public static void BakePanel(GameObject root)
        {
            Transform panel = root.transform;
            if (root.GetComponent<HomePanel>() != null)
            {
                foreach (string name in new[] { "btnPlay", "btnEndless", "btnPvP", "btnQuit", "btnProjectOpenSource", "btnSettings", "btnCottageStory", "btnMemories" })
                {
                    BakeEntry(panel.Find(name).GetComponent<Button>());
                }
                DressTitle(panel);
            }
            else if (root.GetComponent<LevelSelectPanel>() != null)
            {
                BakeEntry(panel.Find("btnSettings").GetComponent<Button>());
                BakeEntry(panel.Find("btnHome").GetComponent<Button>());
                DressTitle(panel, true);
                for (int i = 1; i <= Core.Consts.ChapterCount; i++)
                {
                    Transform card = panel.Find("chapter" + i);
                    var image = card.GetComponent<Image>();
                    Unlink(image);
                    var art = DressChapter(card.GetComponent<Button>(), (RectTransform)card.Find("chapterPreview"),
                        card.Find("label").GetComponent<Text>(), card.Find("chapterStatus").GetComponent<Text>());
                    art.Configure(Style.Ready);
                    card.GetComponent<Button>().targetGraphic = image;
                }
            }
            else if (root.GetComponent<GameMessageBoxPanel>() != null)
            {
                Transform card = panel.Find("card");
                Unlink(card.GetComponent<Image>());
                Face(card, "DialogInk", Style.Dialog);
                foreach (string path in new[] { "confirm", "cancel" })
                {
                    Transform control = card.Find(path);
                    Unlink(control.GetComponent<Image>());
                    Face(control, "EntryButton", Style.Choice, path == "confirm");
                }
            }
            else if (root.GetComponent<AudioSettingsPanel>() != null)
            {
                foreach (var image in root.GetComponentsInChildren<Image>(true))
                {
                    if (!(image is SettingsInk) && image.sprite != null)
                    {
                        Unlink(image);
                    }
                }
                Transform card = panel.Find("card");
                Face(card, "VectorBase", Style.Landscape);
                Face(card.Find("tglMute"), "VectorSwitch", Style.Switch);
                foreach (var button in root.GetComponentsInChildren<Button>(true))
                {
                    Face(button.transform, "VectorFace", button.name == "btnClose" ? Style.Close :
                        button.name == "btnDefault" ? Style.Gold : Style.Choice);
                }
                foreach (var slider in root.GetComponentsInChildren<Slider>(true))
                {
                    Face(slider.transform, "VectorTrack", Style.Track);
                    Face(slider.fillRect.Find("fill"), "VectorTrack", Style.Track, true);
                    Face(slider.handleRect, "VectorKnob", Style.Knob);
                }
            }
        }
#endif
    }
}
