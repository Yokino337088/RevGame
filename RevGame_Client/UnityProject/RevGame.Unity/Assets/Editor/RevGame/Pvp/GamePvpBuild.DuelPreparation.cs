using System;
using RevGame.Pvp;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    // 静态日月山水主题的选角与加载由同一配方重建，只写两张目标 Prefab、纹理导入参数。
    public static partial class GamePvpBuild
    {
        // 本地项目美术进入独立图集，两个面板不引用决斗内置场景的散图。
        private const string PrepArt = "Assets/GameRes/Art/UI/PvpDuelPrep/";
        private const string PrepPanels = "Assets/GameRes/UI/Panel/Pvp/DuelPrep";
        // 准备页两席共用的鸦鸦立绘尺寸，单位为 1920×1080 画布像素。
        private const float SelectYayaPortraitSize = 680f;
        // 浅色底板上的主文字使用深青色。
        private static readonly Color PrepInk = new Color32(23, 63, 60, 255);
        // 次级提示与数字使用玉绿色。
        private static readonly Color PrepJade = new Color32(18, 104, 94, 255);
        // 深色按钮和黑方铭牌上的文字保持浅色。
        private static readonly Color PrepLight = new Color32(255, 250, 233, 255);

        // 只重建选角与载入预制体，背景和底座直接使用图集中的静态图。
        [MenuItem("RevGame/PvP/制作决斗准备面板")]
        public static string BuildDuelPreparationPanels()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("请退出 Play 再制作决斗准备面板。");
            }
            string[] names = System.IO.Directory.GetFiles(PrepArt, "*.png");
            foreach (string name in names)
            {
                ImportPrepSprite(System.IO.Path.GetFileNameWithoutExtension(name));
            }
            if (!AssetDatabase.IsValidFolder(PrepPanels))
            {
                AssetDatabase.CreateFolder("Assets/GameRes/UI/Panel/Pvp", "DuelPrep");
            }
            Font font = GameAssetBuilder.Font();
            SavePrepPanel<DuelSelectPanel>(false, font);
            SavePrepPanel<DuelLoadingPanel>(true, font);
            AssetDatabase.SaveAssets();
            GameSpriteAtlasBuild.ConfigureDuelPrepAtlas();
            return "鸦鸦准备页和双席加载 Prefab 已保存。";
        }

        // 配置准备页 PNG 的单 Sprite 导入参数。透明轮廓关闭 Mipmap，立绘使用 1024 上限。
        private static void ImportPrepSprite(string name, string folder = PrepArt)
        {
            string path = folder + name + ".png";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                throw new InvalidOperationException("缺少决斗准备素材：" + path);
            }
            Vector4 border = Vector4.zero;
            int maxSize = name == "DuelYaya" ? 1024 : 2048;
            if (importer.textureType != TextureImporterType.Sprite || importer.spriteImportMode != SpriteImportMode.Single ||
                importer.mipmapEnabled || importer.npotScale != TextureImporterNPOTScale.None || importer.spriteBorder != border ||
                importer.maxTextureSize != maxSize)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.spriteBorder = border;
                importer.maxTextureSize = maxSize;
                importer.SaveAndReimport();
            }
        }

        // 两个面板共用设计安全区、鸦鸦立绘与席位颜色。准备页确认后才进入加载页。
        private static void SavePrepPanel<T>(bool loading, Font font) where T : DuelPrepPanelBase
        {
            string name = typeof(T).Name;
            var root = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
            try
            {
                RectTransform rect = (RectTransform)root.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                var panel = root.AddComponent<T>();
                Sprite yaya = PrepSprite("DuelYaya");
                // 保存设计尺寸，Prefab Stage 与 RevUI 都通过同一个组件将整个设计框等比缩放。
                Image background = PrepImage(PrepAt("screenBackground", rect, .5f, .5f, 1920, 1080),
                    "DuelAtrium", Color.white, raycast: true);
                RectTransform layout = PrepAt("layout", rect, .5f, .5f, 1920, 1080);
                var fit = root.AddComponent<DuelPreparationLayout>();
                using (var settings = new SerializedObject(fit))
                {
                    settings.FindProperty("design").objectReferenceValue = layout;
                    settings.FindProperty("backdrop").objectReferenceValue = background;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }
                // 白羽画稿按原始像素对齐，只有真实读数、席位状态与可按控件独立覆盖。
                PrepImage(PrepAt("title", layout, .5f, 1 - 80f/1080, 716, 124), loading ? "LoadHeading" : "DuelTitleLine", Color.white);
                PrepButton(PrepAt("cancel", layout, 152f/1920, 1 - 79f/1080, 248, 96), "ExitPrep");
                panel.BlackSeat = BuildPrepSeat(layout, false, loading, font, yaya);
                panel.WhiteSeat = BuildPrepSeat(layout, true, loading, font, yaya);
                float promptY = 1 - (loading ? 717f : 798f)/1080;
                PrepImage(PrepAt("promptPlate", layout, .5f, promptY, 450, 64), "DuelPlate", Color.white);
                PrepText(layout, "prompt", "", .5f, promptY, 390, 50, 27, font, PrepInk);
                if (loading)
                {
                    panel.Accent = PrepAt("versusSigil", layout, .5f, 1 - 457f/1080, 534, 274);
                    PrepImage(panel.Accent, "DuelVersus", Color.white);
                    PrepText(layout, "hint", "两席准备完成后，决斗才会开始", .5f, 292f/1080, 600, 44, 23, font, PrepInk);
                }
                else
                {
                    panel.Accent = PrepAt("timerSigil", layout, .5f, 832f/1080, 400, 200);
                    PrepImage(panel.Accent, "DuelSigil", Color.white);
                    Image arc = PrepImage(PrepAt("arc", layout, .5f, 832f/1080, 150, 150), "TimerArc", PrepJade);
                    arc.type = Image.Type.Filled;
                    arc.fillOrigin = (int)Image.Origin360.Top;
                    PrepText(layout, "timer", "—", .5f, 832f/1080, 160, 90, 64, font, PrepJade);
                    PrepImage(PrepAt("yaya", PrepStretch("roster", layout), .5f, 539f/1080, 560, 430), "RoleInfo", Color.white);
                    PrepButton(PrepAt("confirm", layout, .5f, 159f/1080, 426, 134), "DuelButton");
                }
                string path = PrepPanels + "/" + name + ".prefab";
                if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                {
                    throw new InvalidOperationException("保存决斗准备面板失败：" + path);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // 两席都保留鸦鸦立绘的原始朝向，通过席位色和编号区别。加载页另外预留进度条。
        private static DuelPrepSeatView BuildPrepSeat(RectTransform layout, bool white, bool loading, Font font, Sprite sprite)
        {
            // 两席均保留原画方向，只改变横坐标和铭牌颜色。
            string tone = white ? "Peach" : "Mint";
            RectTransform seat = PrepAt(white ? "whiteSeat" : "blackSeat", layout, white ? 1496f/1920 : 424f/1920, .5f, 520, 1080);
            var portrait = PrepAt("portrait", seat, .5f, 538f/1080, 510, SelectYayaPortraitSize).gameObject.AddComponent<Image>();
            portrait.sprite = sprite;
            portrait.raycastTarget = false;
            var view = new DuelPrepSeatView();
            view.Player = PrepText(seat, "player", "", .696f, 915f/1080, 176, 56, 30, font, PrepInk);
            view.Player.resizeTextForBestFit = true;
            view.Player.resizeTextMinSize = 16;
            view.Player.resizeTextMaxSize = 30;
            view.Plate = PrepImage(PrepAt("namePlate", seat, .5f, 124f/1080, 520, 130), loading ? "DuelLoadTrack" : tone + "Pending", Color.white);
            if (loading)
            {
                view.Status = PrepText(seat, "status", "", .39f, 143f/1080, 286, 42, 25, font, PrepInk);
                view.Percent = PrepText(seat, "percent", "0%", .783f, 143f/1080, 105, 40, 25, font, PrepInk);
                view.Meter = PrepImage(PrepAt("progress", seat, .5f, 113.5f/1080, 405, 13), white ? "PeachMeter" : "DuelMeter", Color.white);
                view.Meter.type = Image.Type.Filled;
                view.Meter.fillMethod = Image.FillMethod.Horizontal;
                view.Meter.fillAmount = 0;
            }
            else
            {
                view.Locked = PrepSprite(tone + "Ready");
            }
            return view;
        }

        /// <summary>确认状态由服务决定，禁用时使用独立灰绿底板。</summary>
        private static void PrepButton(RectTransform rect, string name)
        {
            Image image = PrepImage(rect, name, Color.white, false, true);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.SpriteSwap;
            if (name == "DuelButton")
            {
                button.spriteState = new SpriteState { disabledSprite = PrepSprite("ReadyWait") };
            }
        }

        // 唯一 Sprite 路径校验，缺图时不保存白色底板。
        private static Sprite PrepSprite(string name)
        {
            return AssetDatabase.LoadAssetAtPath<Sprite>(PrepArt + name + ".png") ??
                throw new InvalidOperationException("决斗准备 Sprite 导入失败：" + name);
        }

        // 图片默认不接收射线；全屏底图和按钮按用途显式开启。
        private static Image PrepImage(RectTransform rect, string asset, Color tint, bool sliced = false, bool raycast = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = PrepSprite(asset);
            image.color = tint;
            image.raycastTarget = raycast;
            image.type = sliced ? Image.Type.Sliced : Image.Type.Simple;
            return image;
        }

        // 文案在 Unity 中绘制，字号和安全边距可独立于美术调整。
        private static Text PrepText(Transform parent, string name, string value, float x, float y, float width, float height, int size, Font font, Color tint)
        {
            var text = PrepAt(name, parent, x, y, width, height).gameObject.AddComponent<Text>();
            text.font = font;
            text.text = value;
            text.fontSize = size;
            text.fontStyle = FontStyle.Bold;
            text.alignment = TextAnchor.MiddleCenter;
            // Noto 的行高大于字号，不能用默认 Truncate 把标题、数字和百分比整行裁掉。
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.color = tint;
            text.raycastTarget = false;
            return text;
        }

        // 按归一化锚点摆放，尺寸使用项目 1920x1080 设计单位。
        private static RectTransform PrepAt(string name, Transform parent, float x, float y, float width, float height)
        {
            RectTransform rect = Rect(name, parent, x, y, x, y);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        // 全铺层用于背景、容器和卡片。
        private static RectTransform PrepStretch(string name, Transform parent)
        {
            return Rect(name, parent, 0, 0, 1, 1);
        }
    }
}
