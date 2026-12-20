using System;
using System.Collections.Generic;
using RevGame.Pvp.Duel;
using RevGame.UI;
using RevGame.View;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    // 决斗 HUD 预制体的唯一制作配方，设计坐标与 GameBattleLayout 一致。
    public static partial class GamePvpBuild
    {
        // 两种控件素材归到同一个决斗 HUD 图集，场景直接持有的角色切片独立。
        private const string DuelHudArt = "Assets/GameRes/Art/UI/PvpDuelHud/";
        // RevUIPanel 的逻辑根和此生成目录对应。
        private const string DuelHudPrefabPath = "Assets/GameRes/UI/Panel/Pvp/DuelHud/DuelHudPanel.prefab";
        private const string DuelVictoryArtPath = DuelHudArt + "DuelVictoryArt.png";
        // 黑方标识和血条使用青绿色。
        private static readonly Color BlackHud = new Color32(26, 142, 121, 255);
        // 白方标识和血条使用暖金色。
        private static readonly Color WhiteHud = new Color32(247, 174, 63, 255);
        // 双方能量使用同一浅青色，和血量明确区分。
        private static readonly Color EnergyHud = new Color32(104, 220, 196, 255);
        // 仅长条和斜角底板切九宫格。尺寸以实际源图为上限，圆键保留原有轮廓。
        private static void PrepareDuelHudBorders()
        {
            foreach (string sprite in new[] { "HealthFrame", "EnergyFrame", "SmallFrame" })
            {
                string path = DuelHudArt + "Controls/" + sprite + ".png";
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.GetSourceTextureWidthAndHeight(out int width, out int height);
                float horizontal = Mathf.Min(24, width / 4);
                float vertical = Mathf.Min(16, height / 4);
                var border = new Vector4(horizontal, vertical, horizontal, vertical);
                if (importer.spriteBorder != border)
                {
                    importer.spriteBorder = border;
                    importer.SaveAndReimport();
                }
            }
        }

        /// <summary>仅重装战斗 HUD 和当前棋盘内的计分、挑战控件，不重建场景或替换棋盘。</summary>
        public static string RefreshDuelUi()
        {
            _font = GameAssetBuilder.Font();
            BuildDuelHud();
            GameSpriteAtlasBuild.ConfigureDuelHudAtlas();
            const string path = "Assets/GameRes/UI/Panel/Pvp/PvpPanel.prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                ApplyDuelBoardInk(root.transform);
                if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                {
                    throw new InvalidOperationException("保存局内挑战与计分控件失败。");
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
            return "已更新决斗 HUD 和棋盘内控件。";
        }

        // 在原有业务节点上按底板明暗设置文字，保留计分状态、按钮回调和挑战显示条件。
        private static void ApplyDuelBoardInk(Transform root)
        {
            root.Find("controls/DuelChallenge/label").GetComponent<Text>().color = PrepInk;
            root.Find("scoring/text").GetComponent<Text>().color = PrepInk;
            root.Find("scoring/resume/label").GetComponent<Text>().color = PrepInk;
            root.Find("scoring/confirmScore/label").GetComponent<Text>().color = PrepLight;
        }

        // 保存全屏 RevUI 预制体并装配两席共用的鸦鸦头像差分。
        private static void BuildDuelHud()
        {
            // 导入设计稿拆出的原尺寸底板，长条提示只拉伸中段。
            foreach (string key in new[] { "DuelHudPlate", "DuelHudJade", "DuelHudIvory" })
            {
                ImportPrepSprite(key, DuelHudArt + "Controls/");
            }
            PrepareDuelHudBorders();
            if (!AssetDatabase.IsValidFolder("Assets/GameRes/UI/Panel/Pvp/DuelHud"))
            {
                AssetDatabase.CreateFolder("Assets/GameRes/UI/Panel/Pvp", "DuelHud");
            }
            RectTransform root = Rect("DuelHudPanel", null, 0, 0, 1, 1);
            try
            {
                var panel = root.gameObject.AddComponent<DuelHudPanel>();
                using var data = new SerializedObject(panel);
                SerializedProperty portraits = data.FindProperty("YayaPortraits");
                portraits.arraySize = YayaPortraitExpressions.Length;
                for (int index = 0; index < YayaPortraitExpressions.Length; index++)
                {
                    portraits.GetArrayElementAtIndex(index).objectReferenceValue = LoadYayaDuelPortrait(YayaPortraitExpressions[index]);
                }
                data.ApplyModifiedPropertiesWithoutUndo();
                BuildDuelHeader(root);
                BuildDuelControls(root);
                BuildDuelResult(root);
                if (PrefabUtility.SaveAsPrefabAsset(root.gameObject, DuelHudPrefabPath) == null)
                {
                    throw new InvalidOperationException("无法保存决斗 HUD 预制体。");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }

        /// <summary>仅更新现有 HUD 的结算页和默认生命，场景及已有控件的 GUID 和布局保持原样。</summary>
        public static object UpdateDuelResultAssets()
        {
            _font = GameAssetBuilder.Font();
            GameObject root = PrefabUtility.LoadPrefabContents(DuelHudPrefabPath);
            try
            {
                Transform old = root.transform.Find("Result");
                if (old != null)
                {
                    UnityEngine.Object.DestroyImmediate(old.gameObject);
                }
                BuildDuelResult(root.transform);
                root.transform.Find("BlackHp").GetComponent<Text>().text = DuelConfig.Health.ToString();
                root.transform.Find("WhiteHp").GetComponent<Text>().text = DuelConfig.Health.ToString();
                if (PrefabUtility.SaveAsPrefabAsset(root, DuelHudPrefabPath) == null)
                {
                    throw new InvalidOperationException("无法保存决斗结算界面。");
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
            GameSpriteAtlasBuild.ConfigureDuelHudAtlas();
            return new Dictionary<string, object>
            {
                ["prefab"] = DuelHudPrefabPath, ["victoryArt"] = DuelVictoryArtPath, ["health"] = DuelConfig.Health
            };
        }

        /// <summary>建立决斗结算的纯黑底、结果插画和操作。运行时底色和内容各自控制显隐。</summary>
        private static void BuildDuelResult(Transform hud)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(DuelVictoryArtPath);
            if (importer == null)
            {
                throw new InvalidOperationException("缺少鸦鸦胜利原画。");
            }
            if (importer.textureType != TextureImporterType.Sprite || !importer.alphaIsTransparency || importer.mipmapEnabled)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.SaveAndReimport();
            }
            RectTransform result = Rect("Result", hud, 0, 0, 1, 1);
            result.gameObject.AddComponent<CanvasGroup>();
            Rect("Backdrop", result, 0, 0, 1, 1).gameObject.AddComponent<Image>().color = Color.black;

            RectTransform victory = Rect("Victory", result, 0, 0, 1, 1);
            MakeResultArt(victory, DuelVictoryArtPath, .13f, .055f, .53f, .945f);
            HudText("Title", victory, "决斗胜利", 1010, 571, 805, 128, 82).color = new Color(1f, .75f, .37f);
            Text line = HudText("Line", victory, "强者会得到本鸦的奖励", 1010, 473, 805, 80, 50);
            line.horizontalOverflow = HorizontalWrapMode.Overflow;

            RectTransform defeat = Rect("Defeat", result, 0, 0, 1, 1);
            MakeResultArt(defeat, "Assets/GameRes/Art/UI/PvpDefeat/PvpDefeatArt.png", 0, 0, 1, 1);
            HudText("Title", defeat, "决斗败北", 1240, 725, 585, 105, 64);
            Text defeatLine = HudText("Line", defeat, "弱者就应该被本鸦踩在脚下狠狠地羞辱一番", 1240, 497, 585, 198, 44);
            defeatLine.resizeTextForBestFit = true;
            defeatLine.resizeTextMinSize = 25;
            defeatLine.resizeTextMaxSize = 44;

            HudText("Draw", result, "决斗平局", 560, 456, 800, 175, 82);
            Button("Back", result, "返回大厅", .032f, .895f, .158f, .966f, 32);
            GameCombatUiBuild.StyleResultBack(result);
            result.gameObject.SetActive(false);
        }

        // 宽屏与安全区只改变画框，立绘始终按原图比例显示。
        private static void MakeResultArt(Transform parent, string path, float left, float bottom, float right, float top)
        {
            var image = Rect("Art", parent, left, bottom, right, top).gameObject.AddComponent<Image>();
            image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path) ??
                throw new InvalidOperationException("缺少决斗结算立绘：" + path);
            image.preserveAspect = true;
            image.raycastTarget = false;
        }

        // 上方从外向内排布头像、玩家名、生命和能量，时钟保持居中。
        private static void BuildDuelHeader(Transform hud)
        {
            // 设计稿坐标以左上角为原点，HudBox 使用左下角。两侧数值始终在完整轨道中心。
            HudImage(HudBox("BlackPlate", hud, 145, 923, 730, 144), "DuelHudPlate");
            HudImage(HudBox("WhitePlate", hud, 1045, 923, 730, 144), "DuelHudPlate");
            MakePortrait(hud, "BlackPortrait", 19, false);
            MakePortrait(hud, "WhitePortrait", 1765, true);
            MakePlayerName(hud, "BlackName", 160, TextAnchor.MiddleCenter, PrepInk);
            MakePlayerName(hud, "WhiteName", 1060, TextAnchor.MiddleCenter, PrepInk);
            MakeMeter(hud, "BlackHealth", 160, 964, BlackHud, false, false);
            MakeMeter(hud, "WhiteHealth", 1060, 964, WhiteHud, true, false);
            MakeMeter(hud, "BlackEnergy", 160, 937, EnergyHud, false, true);
            MakeMeter(hud, "WhiteEnergy", 1060, 937, EnergyHud, true, true);
            HudText("BlackHp", hud, DuelConfig.Health.ToString(), 160, 964, 700, 49, 27).color = PrepLight;
            HudText("WhiteHp", hud, DuelConfig.Health.ToString(), 1060, 964, 700, 49, 27).color = PrepInk;
            HudImage(HudBox("ClockPlate", hud, 877, 935, 166, 127), "ClockFrame");
            HudText("Clock", hud, "∞", 877, 946, 166, 126, 73);
            HudText("BlackCombo", hud, "", 174, 804, 290, 79, 52, TextAnchor.MiddleLeft).color = BlackHud;
            HudText("WhiteCombo", hud, "", 1456, 804, 290, 79, 52, TextAnchor.MiddleRight).color = WhiteHud;
            HudText("Banner", hud, "", 410, 767, 1100, 107, 52);
        }

        // 左手只负责走位与跳跃。右手以最大普攻为中心，上方和左侧分布三种技能。
        private static void BuildDuelControls(Transform hud)
        {
            RectTransform stick = HudBox("MoveStick", hud, 57, 65, 244, 244);
            HudImage(stick, "StickBase", true);
            stick.gameObject.AddComponent<DuelCircleHitArea>();
            var movement = stick.gameObject.AddComponent<DuelMoveStick>();
            movement.Knob = HudBox("Knob", stick, 74, 74, 96, 96, 244, 244);
            HudImage(movement.Knob, "StickKnob");

            MakeRoundAction(hud, "Jump", "Jump", "跳跃", 320, 288, 104);
            MakeRoundAction(hud, "Jab", "YayaFx_Toe", "普攻", 1738, 157, 196);
            MakeRoundAction(hud, "Skill", "YayaFx_Talon", "鸦袭", 1525, 142, 132);
            MakeRoundAction(hud, "SkillTwo", "YayaFx_Raven", "掠羽", 1560, 309, 132);
            MakeRoundAction(hud, "Ultimate", "YayaFx_Flock", "鸦宴", 1746, 370, 132);
            MakeHudLink(hud, "Back", "返回大厅", 18);
            MakeHudLink(hud, "Reconnect", "重连", 204).gameObject.SetActive(false);

            // 快捷键集中在桌面提示条，触摸按钮只保留图标和动作名称。
            RectTransform guide = HudBox("KeyboardGuide", hud, 460, 18.5f, 1000, 65);
            HudImage(guide, "DuelHudJade");
            Text keys = Label("Keys", guide, "A / D 移动    SPACE 跳跃    J 普攻    K 鸦袭    L 掠羽    I 鸦宴",
                .025f, 0, .975f, 1, 26);
            keys.color = PrepLight;
            keys.fontStyle = FontStyle.Bold;
            HudText("InputFeedback", hud, "", 460, 82, 960, 58, 30);
        }

        // 保留表情切换使用的根节点路径，头像内缩七像素，席位标识由人物上方的铭牌承担。
        private static void MakePortrait(Transform hud, string name, float x, bool mirror)
        {
            HudImage(HudBox(name + "Frame", hud, x, 926, 136, 136), "PortraitFrame");
            Image art = HudBox(name, hud, x + 7, 937, 122, 119).gameObject.AddComponent<Image>();
            art.sprite = LoadYayaDuelPortrait(YayaPortraitExpressions[0]);
            art.raycastTarget = false;
            art.rectTransform.localScale = new Vector3(mirror ? -1 : 1, 1, 1);
        }

        // 两席先显示鸦鸦，进局后补上玩家昵称，按单行缩放适配可用宽度。
        private static Text MakePlayerName(Transform hud, string name, float x, TextAnchor alignment, Color tint)
        {
            Text label = HudText(name, hud, "鸦鸦", x, 1012, 700, 50, 28, alignment);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 17;
            label.resizeTextMaxSize = 28;
            label.color = tint;
            return label;
        }

        // 生命与能量从两侧镜像填充，能量分格纹理盖在填充之上。
        private static Image MakeMeter(Transform hud, string name, float x, float y, Color tint, bool mirror, bool energy)
        {
            RectTransform box = HudBox(name, hud, x, y, 700, energy ? 20 : 49);
            HudImage(box, energy ? "EnergyFrame" : "HealthFrame").type = Image.Type.Simple;
            RectTransform strip = Rect("Fill", box, energy ? .0057f : .0071f, energy ? .15f : .102f, energy ? .9943f : .9929f, energy ? .85f : .898f);
            Image fill = HudImage(strip, "MeterFill");
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = mirror ? 1 : 0;
            fill.color = tint;
            if (energy)
            {
                HudImage(Rect("Segments", box, 0, 0, 1, 1), "Dividers");
            }
            return fill;
        }

        // 圆键的图标和名称均不接收射线，底板负责整个可见圆的命中。
        private static Button MakeRoundAction(Transform hud, string name, string glyph, string caption, float centerX, float centerY, float diameter)
        {
            RectTransform rect = HudBox(name, hud, centerX - diameter * .5f, centerY - diameter * .5f, diameter, diameter);
            Image disc = HudImage(rect, "Disc", true);
            rect.gameObject.AddComponent<DuelCircleHitArea>();
            HudImage(Rect("Ring", rect, 0, 0, 1, 1), "Ring");
            HudImage(Rect("Icon", rect, .205f, .335f, .795f, .925f), glyph).preserveAspect = true;
            Text title = Label("Caption", rect, caption, .06f, .10f, .94f, .42f, Mathf.RoundToInt(diameter * .18f));
            title.color = PrepInk;
            title.fontStyle = FontStyle.Bold;
            Button button = rect.gameObject.AddComponent<DuelPressButton>();
            button.targetGraphic = disc;
            return button;
        }

        // 返回和重连属于状态操作，收在头像下方的小型斜角底板中。
        private static Button MakeHudLink(Transform hud, string name, string label, float x)
        {
            RectTransform rect = HudBox(name, hud, x, 850.5f, 170, 57);
            Image image = HudImage(rect, "DuelHudIvory", true);
            Text title = Label("Label", rect, label, 0, 0, 1, 1, 26);
            title.color = PrepInk;
            title.fontStyle = FontStyle.Bold;
            Button button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            return button;
        }

        // 将按像素阅读的布局映射到固定比例设计框，不在运行中重新摆放各控件。
        private static RectTransform HudBox(string name, Transform parent, float x, float y, float width, float height, float designWidth = 1920, float designHeight = 1080)
        {
            return Rect(name, parent, x / designWidth, y / designHeight, (x + width) / designWidth, (y + height) / designHeight);
        }

        // HUD 文字独立控制对齐和可读性。超长昵称在本席位边界内截断。
        private static Text HudText(string name, Transform parent, string value, float x, float y, float width, float height, int size, TextAnchor alignment = TextAnchor.MiddleCenter)
        {
            Text text = Label(name, parent, value, x / 1920, y / 1080, (x + width) / 1920, (y + height) / 1080, size);
            text.alignment = alignment;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            // 浅底时钟和昵称使用实色文字，只有叠在场景或血条上的文字需要描边。
            if (name is "Clock" or "BlackName" or "WhiteName" or "BlackHp" or "WhiteHp")
            {
                text.fontStyle = FontStyle.Bold;
                text.color = PrepInk;
                return text;
            }
            var outline = text.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0, 0, 0, .88f);
            outline.effectDistance = new Vector2(1.6f, -1.6f);
            return text;
        }

        // 将已导入的 Sprite 直接序列化到场景，运行时无需查找散图。
        private static Image HudImage(RectTransform rect, string sprite, bool raycast = false)
        {
            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = LoadHudSprite(sprite);
            if (image.sprite.border.sqrMagnitude > 0)
            {
                image.type = Image.Type.Sliced;
            }
            image.raycastTarget = raycast;
            return image;
        }

        // 缺图时中止生成配方，防止正式场景保存无 Sprite 的控件。
        private static Sprite LoadHudSprite(string name)
        {
            return AssetDatabase.LoadAssetAtPath<Sprite>(DuelHudArt + "Controls/" + name + ".png") ??
                throw new InvalidOperationException("决斗 HUD 素材未导入：" + name);
        }
    }
}
