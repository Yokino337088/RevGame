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
        private const float SelectYayaPortraitSize = 648f;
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
            string[] names = { "DuelAtrium", "DuelYaya", "DuelPlate", "DuelButton", "DuelSigil", "DuelMeter", "DuelVersus", "DuelTitleLine", "DuelLoadTrack" };
            foreach (string name in names)
            {
                ImportPrepSprite(name);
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
            Vector4 border = name is "DuelPlate" or "DuelButton" ? Vector4.one * 24 :
                name is "DuelHudJade" or "DuelHudIvory" ? Vector4.one * 15 : Vector4.zero;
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
                if (loading)
                {
                    PrepImage(PrepAt("titleLine", layout, .5f, .90648f, 720, 48), "DuelTitleLine", Color.white);
                }
                PrepText(layout, "title", loading ? "决 斗 载 入" : "决 斗 准 备", .5f, .909f, 660, 96, 64, font, PrepInk);
                RectTransform cancel = loading ? PrepAt("cancel", layout, 148f / 1920, 1006f / 1080, 200, 64)
                    : PrepAt("cancel", layout, .1f, .92f, 154, 52);
                PrepButton(cancel, loading);
                PrepText(cancel, "text", loading ? "‹  退出准备" : "退出准备", .5f, .5f, loading ? 194 : 144, 46,
                    loading ? 26 : 24, font, loading ? PrepInk : PrepLight);
                panel.BlackSeat = BuildPrepSeat(layout, false, loading, font, yaya);
                panel.WhiteSeat = BuildPrepSeat(layout, true, loading, font, yaya);
                if (loading)
                {
                    // 圆形 VS 和提示底板各自独立，不把文字烘焙到背景里。
                    var sigil = PrepImage(PrepAt("versusSigil", layout, .5f, 584f / 1080, 248, 248), "DuelVersus", Color.white);
                    panel.Accent = sigil.rectTransform;
                    PrepText(layout, "versus", "VS", .5f, 588f / 1080, 220, 150, 96, font, PrepJade);
                    PrepImage(PrepAt("promptPlate", layout, .5f, 232f / 1080, 446, 82), "DuelButton", Color.white, true);
                    PrepText(layout, "prompt", "正在准备决斗", .5f, 234f / 1080, 424, 64, 34, font, PrepLight);
                    PrepText(layout, "hint", "两席准备完成后，决斗才会开始", .5f, .125f, 700, 42, 25, font, PrepInk);
                }
                else
                {
                    var sigil = PrepImage(PrepAt("timerSigil", layout, .5f, .741f, 216, 154), "DuelSigil", Color.white);
                    panel.Accent = sigil.rectTransform;
                    PrepText(layout, "timer", "—", .5f, .742f, 176, 90, 66, font, PrepJade);
                    RectTransform roster = PrepStretch("roster", layout);
                    BuildPrepRoleCard(roster, font);
                    PrepText(layout, "prompt", "等待双方进入准备页", .5f, .309f, 510, 44, 27, font, PrepInk);
                    RectTransform confirm = PrepAt("confirm", layout, .5f, .203f, 342, 98);
                    PrepButton(confirm);
                    PrepText(confirm, "text", "确认参战", .5f, .5f, 284, 64, 35, font, PrepLight);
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

        // 两席用相同鸦鸦立绘，通过朝向、席位色和编号区别。加载页另外预留进度条。
        private static DuelPrepSeatView BuildPrepSeat(RectTransform layout, bool white, bool loading, Font font, Sprite sprite)
        {
            // 两页共用同一组脚底位置，日月分居左右，倒计时区域保持留白。
            float x = white ? .775f : .225f;
            RectTransform seat = PrepAt(white ? "whiteSeat" : "blackSeat", layout, x, .5f, 540, 1000);
            var facing = new Vector3(white ? 1 : -1, 1, 1);
            PrepImage(PrepAt("sigil", seat, .5f, .17f, 410, 68), "DuelSigil", Color.white);
            RectTransform portraitRect = PrepAt("portrait", seat, .5f, .149f, 486, SelectYayaPortraitSize);
            portraitRect.pivot = new Vector2(.5f, 0);
            var portrait = portraitRect.gameObject.AddComponent<Image>();
            portrait.sprite = sprite;
            portrait.preserveAspect = true;
            portrait.raycastTarget = false;
            portraitRect.localScale = facing;
            float badgeY = .855f;
            PrepImage(PrepAt("seatBadge", seat, .5f, badgeY, 425, 68), white ? "DuelPlate" : "DuelButton", Color.white, true);
            var player = PrepText(seat, "player", white ? "2P · 白方  /  白方棋友" : "1P · 黑方  /  你",
                .5f, badgeY, 390, 48, loading ? 29 : 25, font, white ? PrepInk : PrepLight);
            player.resizeTextForBestFit = true;
            player.resizeTextMinSize = 16;
            player.resizeTextMaxSize = loading ? 29 : 25;
            // 加载页用单行状态铭牌，选角页仍保留上下两行。
            RectTransform caption = PrepAt("namePlate", seat, .5f, loading ? .089f : .09f, 384, loading ? 83 : 92);
            PrepImage(caption, "DuelPlate", Color.white, true);
            if (!loading)
            {
                PrepText(caption, "roleName", "鸦鸦", .5f, .70f, 320, 45, 34, font, PrepInk);
            }
            var status = loading
                ? PrepText(caption, "status", "鸦鸦 · 正在载入", .5f, .52f, 364, 56, 32, font, PrepInk)
                : PrepText(caption, "status", "待确认", .5f, .27f, 350, 34, 23, font, PrepJade);
            var view = new DuelPrepSeatView
            {
                Player = player, Status = status
            };
            if (loading)
            {
                PrepImage(PrepAt("track", seat, .5f, .0215f, 340, 23), "DuelLoadTrack", Color.white);
                view.Meter = PrepImage(PrepAt("meter", seat, .5f, .0215f, 334, 17), "DuelMeter", Color.white);
                view.Meter.type = Image.Type.Filled;
                view.Meter.fillMethod = Image.FillMethod.Horizontal;
                view.Meter.fillAmount = 0;
                view.Percent = PrepText(seat, "percent", "0%", .9111f, .021f, 100, 38, 25, font, PrepInk);
            }
            return view;
        }

        // 居中展示唯一可用的角色，参战交由下方独立的确认按钮提交。
        private static void BuildPrepRoleCard(RectTransform parent, Font font)
        {
            RectTransform card = PrepAt("yaya", parent, .5f, .505f, 438, 133);
            PrepImage(card, "DuelPlate", Color.white, true);
            var icon = PrepImage(PrepAt("icon", card, .187f, .51f, 150, 126), "DuelYaya", Color.white);
            icon.preserveAspect = true;
            PrepText(card, "name", "鸦鸦", .626f, .646f, 200, 56, 39, font, PrepInk);
            PrepText(card, "style", "夜羽", .626f, .32f, 120, 34, 22, font, PrepJade);
        }

        // 按钮仅把背景设为射线目标，文字和图层不吞触点。
        private static void PrepButton(RectTransform rect, bool light = false)
        {
            Image skin = PrepImage(rect, light ? "DuelPlate" : "DuelButton", Color.white, true, true);
            Button button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = skin;
            var colors = button.colors;
            colors.highlightedColor = new Color(1f, .94f, .74f);
            colors.pressedColor = new Color(.78f, .83f, .81f);
            colors.disabledColor = new Color(.52f, .56f, .57f);
            button.colors = colors;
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
