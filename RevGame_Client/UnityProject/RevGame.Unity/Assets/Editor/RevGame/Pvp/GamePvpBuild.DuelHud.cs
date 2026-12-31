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
    /// <summary>决斗 HUD 预制体的唯一制作配方，设计坐标与 GameBattleLayout 一致。</summary>
    public static partial class GamePvpBuild
    {
        // 两种控件素材归到同一个决斗 HUD 图集，场景直接持有的角色切片独立。
        private const string DuelHudArt = "Assets/GameRes/Art/UI/PvpDuelHud/";
        // RevUIPanel 的逻辑根和此生成目录对应。
        private const string DuelHudPrefabPath = "Assets/GameRes/UI/Panel/Pvp/DuelHud/DuelHudPanel.prefab";
        // 胜利立绘由专用图集与 HUD 同时加载。
        private const string DuelVictoryArtPath = DuelHudArt + "DuelVictoryArt.png";
        // 深色底板上的暖白文本，与技能图标的冷色光效拉开明度。
        private static readonly Color HudLight = new Color32(255, 249, 223, 255);

        /// <summary>仅导入 HUD 控件。原尺寸的异形轨道和圆形图标不切片，只有伸缩键帽与菜单按钮使用九宫格。</summary>
        private static void PrepareDuelHudSprites()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { DuelHudArt + "Controls" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                string key = System.IO.Path.GetFileNameWithoutExtension(path);
                Vector4 border = key switch
                {
                    "DuelHudIvory" => new Vector4(27, 0, 27, 0),
                    "MeterFill" or "HealthFrame" or "AmberFill" => new Vector4(16, 0, 16, 0),
                    "EnergyFrame" => new Vector4(6, 0, 6, 0),
                    "Keycap" => Vector4.one * 10,
                    _ => Vector4.zero
                };
                if (importer.textureType != TextureImporterType.Sprite || importer.spriteImportMode != SpriteImportMode.Single ||
                    importer.mipmapEnabled || importer.npotScale != TextureImporterNPOTScale.None || !importer.alphaIsTransparency ||
                    importer.wrapMode != TextureWrapMode.Clamp || importer.spriteBorder != border)
                {
                    importer.textureType = TextureImporterType.Sprite;
                    importer.spriteImportMode = SpriteImportMode.Single;
                    importer.npotScale = TextureImporterNPOTScale.None;
                    importer.mipmapEnabled = false;
                    importer.alphaIsTransparency = true;
                    importer.wrapMode = TextureWrapMode.Clamp;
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

        /// <summary>保存全屏 RevUI 预制体和席位徽记，再从正式引用重算 HUD 图集。</summary>
        private static void BuildDuelHud()
        {
            PrepareDuelHudSprites();
            if (!AssetDatabase.IsValidFolder("Assets/GameRes/UI/Panel/Pvp/DuelHud"))
            {
                AssetDatabase.CreateFolder("Assets/GameRes/UI/Panel/Pvp", "DuelHud");
            }
            RectTransform root = Rect("DuelHudPanel", null, 0, 0, 1, 1);
            try
            {
                var panel = root.gameObject.AddComponent<DuelHudPanel>();
                using var data = new SerializedObject(panel);
                data.FindProperty("SeatFrame").objectReferenceValue = LoadHudSprite("SeatFrame");
                data.FindProperty("PeachSeat").objectReferenceValue = LoadHudSprite("FeatherSeat");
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
            GameSpriteAtlasBuild.ConfigureDuelHudAtlas();
        }

        /// <summary>仅更新现有 HUD 的结算页和默认生命，场景及已有控件的 GUID 和布局保持原样。</summary>
        public static object UpdateDuelResultAssets()
        {
            _font = GameAssetBuilder.Font();
            PrepareDuelHudSprites();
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

            // 用同一个全幅背景托住三套独立的角色与结算章。文字和徽章采用白羽矢量稿原尺寸。
            HudImage(Rect("Hall", result, 0, 0, 1, 1), "FeatherHall");
            string[] names = { "Victory", "Defeat", "Draw" };
            for (int i = 0; i < names.Length; i++)
            {
                RectTransform group = Rect(names[i], result, 0, 0, 1, 1);
                HudImage(HudBox("Halo", group, 0, 0, 990, 1080), "Halo" + (i + 1));
                if (i == 2)
                {
                    HudImage(HudBox("Art", group, 0, 0, 990, 1080), "DrawPair");
                }
                else
                {
                    float height = i == 0 ? 906 : 854;
                    float x = i == 0 ? 503 : 494;
                    float width = height * (i == 0 ? .75f : 16f / 9);
                    float y = i == 0 ? 111 : 98;
                    MakeResultArt(group, i == 0 ? DuelVictoryArtPath : "Assets/GameRes/Art/UI/PvpDefeat/PvpDefeatArt.png",
                        (x - width / 2) / 1920, y / 1080, (x + width / 2) / 1920, (y + height) / 1080);
                }
                HudImage(HudBox("Panel", group, 904, 56, 962, 956), "EndPanel" + (i + 1));
            }
            EndButton(result, "Back", "FeatherHome", 1065, 322, 640, 134);
            Button save = EndButton(result, "SaveDuelReplay", "FeatherSave", 1083, 214, 302, 110);
            save.spriteState = new SpriteState { disabledSprite = LoadHudSprite("FeatherSaved") };
            EndButton(result, "DuelReplays", "FeatherLibrary", 1385, 214, 302, 110);
            Text status = Label("ReplayStatus", result, "", .552f, .164f, .89f, .223f, 25);
            status.color = PrepInk;
            status.resizeTextForBestFit = true;
            status.resizeTextMinSize = 15;
            status.resizeTextMaxSize = 25;
            status.supportRichText = false;
            status.raycastTarget = false;
            result.gameObject.SetActive(false);
        }

        /// <summary>将操作固定在结算章下方，按压仅影响本按钮的显示。</summary>
        private static Button EndButton(Transform parent, string name, string art, int x, int y, int w, int h)
        {
            Image image = HudImage(HudBox(name, parent, x, y, w, h), art, true);
            Button button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.SpriteSwap;
            return button;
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

        /// <summary>上层装配两席与居中时钟。底部和顶部的渐变只覆盖边缘，移动设备按整屏边界延展。</summary>
        private static void BuildDuelHeader(Transform hud)
        {
            RectTransform shade = Rect("StageShade", hud, 0, 0, 1, 1);
            HudImage(Rect("Sky", shade, 0, .782f, 1, 1), "SkyFade");
            HudImage(Rect("Ground", shade, 0, 0, 1, .34f), "GroundFade");
            BuildHudSeat(hud, false);
            BuildHudSeat(hud, true);
            HudImage(HudBox("ClockPlate", hud, 830, 930, 260, 150), "ClockFrame");
            HudText("Clock", hud, "∞", 908, 958, 104, 98, 58).enabled = false;
            HudText("Banner", hud, "", 425, 814, 1070, 92, 40);
            HudImage(HudBox("Knockout", hud, 658, 556, 604, 242), "Knockout").gameObject.SetActive(false);
        }

        /// <summary>两侧使用相同设计坐标，图案沿中轴镜像。文字排版独立翻转对齐方向，确保白方也正向阅读。</summary>
        private static void BuildHudSeat(Transform hud, bool white)
        {
            string prefix = white ? "White" : "Black";
            Color accent = white ? new Color32(255, 188, 117, 255) : new Color32(131, 255, 233, 255);
            Vector3 facing = new Vector3(white ? -1 : 1, 1, 1);
            HudImage(HudBox(prefix + "Plate", hud, white ? 1020 : 40, 936, 860, 138), white ? "FeatherPeach" : "DuelHudPlate")
                .rectTransform.localScale = facing;

            // 损失层在真实生命下方，先更新真值再让露出的浅色残段追上。镜像父节点统一两侧的填充原点。
            RectTransform health = HudBox(prefix + "Health", hud, white ? 1084 : 151, 984, 685, 30);
            health.localScale = facing;
            AddMeterFill(health, "Loss", "HealthFrame");
            AddMeterFill(health, "Fill", white ? "AmberFill" : "MeterFill");
            RectTransform energy = HudBox(prefix + "Energy", hud, white ? 1115 : 157, 964, 648, 12);
            energy.localScale = facing;
            AddMeterFill(energy, "Fill", "EnergyFrame");
            HudImage(Rect("Segments", health, 0, -22f / 30f, 1, 1), "Dividers");

            // 头像沿用表情表。仅用一层圆形模板裁去原图四角，圆框与头部左右装饰共享镜像。
            HudImage(HudBox(prefix + "PortraitFrame", hud, white ? 1727 : 13, 920, 180, 160), white ? "FeatherPortrait" : "PortraitFrame")
                .rectTransform.localScale = facing;
            RectTransform portrait = HudBox(prefix + "Portrait", hud, white ? 1761 : 47, 944, 112, 112);
            portrait.localScale = facing;
            HudImage(portrait, "PortraitMask").color = white ? new Color32(163, 97, 90, 255) : new Color32(57, 130, 125, 255);
            portrait.gameObject.AddComponent<Mask>();
            Image face = Rect("Face", portrait, -.035f, -.035f, 1.035f, 1.035f).gameObject.AddComponent<Image>();
            face.sprite = LoadYayaDuelPortrait(YayaPortraitExpressions[0]);
            face.raycastTarget = false;

            // 两席的文字正向排版，长昵称先缩放，棋子和生命数字不受影响。
            RectTransform badge = HudBox(prefix + "PortraitBadge", hud, white ? 1681 : 182, 1019, 57, 28);
            Text seat = Label("Seat", badge, white ? "2P" : "1P", 0, 0, 1, 1, 19);
            seat.color = HudLight;
            seat.fontStyle = FontStyle.Bold;
            Text player = HudText(prefix + "Name", hud, "鸦鸦", white ? 1400 : 253, 1015, 267, 38, 24,
                white ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft);
            player.supportRichText = false;
            player.resizeTextForBestFit = true;
            player.resizeTextMinSize = 16;
            player.resizeTextMaxSize = 24;
            HudImage(HudBox(prefix + "Stone", hud, white ? 1365 : 533, 1023, 22, 22), white ? "FeatherStone" : "PlayerTag");
            Text faction = Label("Side", badge, white ? "白方" : "黑方", white ? -6.72f : 6.72f, 0, white ? -5.72f : 7.72f, 1, 20);
            faction.color = new Color32(61, 91, 79, 255);
            HudText(prefix + "Hp", hud, DuelConfig.Health.ToString(), white ? 1085 : 747, 1005, 88, 58, 29);

            // 连击底板和数字一起弹出，不覆盖可按的重连或操作区。
            RectTransform combo = HudBox(prefix + "Combo", hud, white ? 1525 : 95, 697, 300, 180);
            HudImage(combo, "ComboWing");
            Text count = Label("Count", combo, "", .095f, .23f, .445f, .845f, 96);
            count.alignment = TextAnchor.MiddleRight;
            count.color = new Color32(255, 217, 140, 255);
            Text hit = Label("Hit", combo, "HIT", .45f, .25f, .9f, .79f, 55);
            hit.alignment = TextAnchor.MiddleLeft;
            hit.color = new Color32(24, 115, 100, 255);
            foreach (Text label in new[] { count, hit })
            {
                label.fontStyle = FontStyle.BoldAndItalic;
                label.rectTransform.localRotation = Quaternion.Euler(0, 0, 6);
                Outline outline = label.gameObject.AddComponent<Outline>();
                outline.effectColor = label == hit ? HudLight : new Color32(31, 78, 70, 255);
                outline.effectDistance = new Vector2(2, -2);
            }
            combo.gameObject.SetActive(false);
        }

        /// <summary>轨道和受损残影共享一个水平填充模式，由 HUD 读取权威数值刷新。</summary>
        private static void AddMeterFill(Transform parent, string name, string sprite)
        {
            Image fill = HudImage(Rect(name, parent, 0, 0, 1, 1), sprite);
            fill.type = Image.Type.Sliced;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = (int)Image.OriginHorizontal.Left;
        }

        /// <summary>保留双手分区与原有按钮路径，圆形命中区固定，缩放反馈只应用于按钮内的绘制层。</summary>
        private static void BuildDuelControls(Transform hud)
        {
            RectTransform stick = HudBox("MoveStick", hud, 60, 66, 248, 248);
            HudImage(stick, "StickBase", true);
            stick.gameObject.AddComponent<DuelCircleHitArea>();
            var movement = stick.gameObject.AddComponent<DuelMoveStick>();
            movement.Knob = HudBox("Knob", stick, 54, 54, 140, 140, 248, 248);
            HudImage(movement.Knob, "StickKnob");

            MakeRoundAction(hud, "Jump", "Jump", "跳跃", 353, 315, 124);
            MakeRoundAction(hud, "Jab", "YayaFx_Toe", "普攻", 1736, 179, 216);
            MakeRoundAction(hud, "Skill", "YayaFx_Talon", "鸦袭", 1506, 145, 148);
            MakeRoundAction(hud, "SkillTwo", "YayaFx_Raven", "掠羽", 1532, 332, 150);
            MakeRoundAction(hud, "Ultimate", "YayaFx_Flock", "鸦宴", 1746, 415, 168);
            MakeHudLink(hud, "Back", "返回大厅", 40);
            MakeHudLink(hud, "Reconnect", "重连", 206).gameObject.SetActive(false);

            RectTransform guide = HudBox("KeyboardGuide", hud, 520, 34, 880, 66);
            HudImage(guide, "DuelHudJade");
            AddKeycap(guide, "A D", "移动", 67, 53);
            AddKeycap(guide, "SPACE", "跳跃", 205, 74);
            AddKeycap(guide, "J", "普攻", 375, 32);
            AddKeycap(guide, "K", "鸦袭", 487, 32);
            AddKeycap(guide, "L", "掠羽", 599, 32);
            AddKeycap(guide, "I", "鸦宴", 711, 32);
            HudImage(HudBox("FeedbackPlate", hud, 850, 111, 220, 50), "DuelHudIvory").enabled = false;
            HudText("InputFeedback", hud, "", 480, 110, 960, 51, 22);
        }

        /// <summary>桌面键位和说明独立排版，键帽只在中段拉伸。</summary>
        private static void AddKeycap(Transform guide, string key, string caption, int x, int width)
        {
            RectTransform cap = HudBox(key, guide, x, 16, width, 34, 880, 66);
            HudImage(cap, "Keycap");
            Label("Key", cap, key, 0, 0, 1, 1, 18).color = PrepInk;
            Label("Action", cap, caption, 1 + 8f / width, 0, 1 + 56f / width, 1, 19).color = PrepInk;
        }

        /// <summary>圆形底板只负责触点。图标、可用光圈、能量环和按下高光按层合成。</summary>
        private static void MakeRoundAction(Transform hud, string name, string glyph, string caption, float centerX, float centerY, float diameter)
        {
            RectTransform rect = HudBox(name, hud, centerX - diameter * .5f, centerY - diameter * .5f, diameter, diameter);
            Image disc = HudImage(rect, "Disc", true);
            disc.color = Color.clear;
            rect.gameObject.AddComponent<DuelCircleHitArea>();
            RectTransform art = Rect("Art", rect, 0, 0, 1, 1);
            HudImage(Rect("Icon", art, -.0625f, -.0625f, 1.0625f, 1.0625f), glyph);
            if (name is "Skill" or "SkillTwo" or "Ultimate")
            {
                Color color = name == "Ultimate" ? new Color32(227, 176, 255, 255) : new Color32(124, 243, 255, 255);
                Image rest = HudImage(Rect("Rest", art, -.0625f, -.0625f, 1.0625f, 1.0625f),
                    name == "Ultimate" ? "FeatherRest3" : name == "SkillTwo" ? "FeatherRest2" : "FeatherRest");
                rest.enabled = false;
                Image charge = HudImage(Rect("Charge", art, 0, 0, 1, 1), "Charge");
                charge.type = Image.Type.Filled;
                charge.fillMethod = Image.FillMethod.Radial360;
                charge.fillOrigin = (int)Image.Origin360.Top;
                charge.fillAmount = 0;
                charge.color = name == "Ultimate" ? new Color32(171, 120, 229, 255) :
                    name == "SkillTwo" ? new Color32(82, 167, 209, 255) : new Color32(54, 174, 155, 255);
                Image glow = HudImage(Rect("Glow", art, -.18f, -.18f, 1.18f, 1.18f), "Glow");
                glow.color = color;
                glow.enabled = false;
            }
            Text title = Label("Caption", art, caption, .06f, .1f, .94f, .41f, Mathf.RoundToInt(diameter * .165f));
            title.color = name switch
            {
                "Ultimate" => new Color32(87, 56, 131, 255),
                "SkillTwo" => new Color32(29, 81, 124, 255),
                "Jab" => new Color32(133, 66, 30, 255),
                _ => new Color32(16, 87, 73, 255)
            };
            title.fontStyle = FontStyle.Bold;
            HudImage(Rect("Ring", art, -.04f, -.04f, 1.04f, 1.04f), "Ring").enabled = false;
            Button button = rect.gameObject.AddComponent<DuelPressButton>();
            button.targetGraphic = disc;
            button.transition = Selectable.Transition.None;
        }

        /// <summary>返回和重连位于左上头像下方，保留各自的点击路径和连接条件。</summary>
        private static Button MakeHudLink(Transform hud, string name, string label, float x)
        {
            bool back = name == "Back";
            RectTransform rect = HudBox(name, hud, x, 872, 150, 52);
            Image image = HudImage(rect, back ? "SmallFrame" : "DuelHudIvory", true);
            Text title = Label("Label", rect, label, back ? .28f : 0, 0, 1, 1, 21);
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

        /// <summary>HUD 文字独立控制对齐和可读性。超长昵称在本席位边界内截断。</summary>
        private static Text HudText(string name, Transform parent, string value, float x, float y, float width, float height, int size, TextAnchor alignment = TextAnchor.MiddleCenter)
        {
            Text text = Label(name, parent, value, x / 1920, y / 1080, (x + width) / 1920, (y + height) / 1080, size);
            text.alignment = alignment;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            // 小号姓名与生命数字在浅色天空、血条和残影上都应可读。
            if (name is "InputFeedback" or "Clock" or "BlackName" or "WhiteName" or "BlackHp" or "WhiteHp")
            {
                text.fontStyle = FontStyle.Bold;
                if (name is "BlackHp" or "WhiteHp")
                {
                    // 三位数沿用独立阅读区，避免字体行高或空白边距触发整行截断。
                    text.horizontalOverflow = HorizontalWrapMode.Overflow;
                    text.verticalOverflow = VerticalWrapMode.Overflow;
                }
                text.color = name == "WhiteHp" ? new Color32(162, 79, 57, 255) : PrepInk;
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
