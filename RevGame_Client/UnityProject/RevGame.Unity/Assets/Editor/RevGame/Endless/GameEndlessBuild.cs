using System;
using RevGame.Core;
using RevGame.UI;
using System.Collections.Generic;
using System.IO;
using RevGame.Endless;
using RevGame.View;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
namespace RevGame.Editor
{
    /// <summary>固定资产配方，由RevCLI注册动作调用；所有Prefab/材质/场景通过Unity API保存，保留旧GUID。</summary>
    public static partial class GameEndlessBuild
    {
        /// <summary>复用项目已审核的发布方法，只复制已构建PC资源，不重新构建。</summary>
        public static string Publish()
        {
            return GameResourceBuild.PublishBuilt(BuildTarget.StandaloneWindows64);
        }
        private static Font _font;
        private static readonly Color Ink = new Color(0.025f, 0.065f, 0.12f, 0.96f);
        private static readonly Color Teal = new Color(0.025f, 0.32f, 0.36f, 0.98f);
        public static string Build()
        {
            if (EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("无尽资产制作需要编辑态");
            }
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                if (SceneManager.GetSceneAt(i).isDirty)
                {
                    throw new InvalidOperationException("当前场景有未保存修改，已保留现场");
                }
            }
            Directory.CreateDirectory("Assets/GameRes/Endless");
            Directory.CreateDirectory("Assets/GameRes/Material/Endless");
            Directory.CreateDirectory("Assets/GameRes/UI/Panel/Endless");
            AssetDatabase.Refresh();
            _font = GameAssetBuilder.Font();
            ConfigureTempleArt();
            ConfigureHeartFrames();
            ConfigureEndlessAudio();
            BuildArena();
            BuildHud();
            BuildEntry();
            AddHomeButton();
            AssertNoWhiteImages();
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var camera = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
                camera.tag = "MainCamera";
                Camera c = camera.GetComponent<Camera>();
                c.orthographic = true;
                c.orthographicSize = 6.4f;
                c.clearFlags = CameraClearFlags.SolidColor;
                c.backgroundColor = new Color(0.01f, 0.02f, 0.05f);
                camera.transform.position = new Vector3(4, 4, -10);
                EditorSceneManager.SaveScene(scene, "Assets/Scenes/EndlessScene.unity");
                var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
                if (!scenes.Exists(s => s.path == "Assets/Scenes/EndlessScene.unity"))
                {
                    scenes.Add(new EditorBuildSettingsScene("Assets/Scenes/EndlessScene.unity", true));
                }
                EditorBuildSettings.scenes = scenes.ToArray();
            }
            finally
            {
                EditorSceneManager.RestoreSceneManagerSetup(setup);
            }
            AssetDatabase.SaveAssets();
            return "无尽资产制作完成；下一步生成字库，再执行资源门禁、AB构建和发布";
        }
        // 无尽的共享材质从独立目录读取，资源配置把它们编进竞技场包。
        private static Material Material(string name, string shader)
        {
            string path = "Assets/GameRes/Material/Endless/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader found = Shader.Find(shader);
            if (found == null)
            {
                throw new InvalidOperationException("无尽Shader缺失：" + shader);
            }
            if (material == null)
            {
                material = new Material(found);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = found;
            EditorUtility.SetDirty(material);
            return material;
        }
        private static MeshRenderer Quad(Transform parent, string name, Material material, Vector3 position, Vector3 scale)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localScale = scale;
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }
        /// <summary>装配竞技场与三套连续换景资源。完整重建和单独换背景共用同一份接线。</summary>
        private static void BuildArena()
        {
            var root = new GameObject("EndlessArena", typeof(EndlessArena));
            try
            {
                var arena = new SerializedObject(root.GetComponent<EndlessArena>());
                string[] configs = AssetDatabase.FindAssets("t:PieceArtConfig");
                arena.FindProperty("art").objectReferenceValue = AssetDatabase.LoadAssetAtPath<PieceArtConfig>(AssetDatabase.GUIDToAssetPath(configs[0]));
                arena.FindProperty("backgroundRenderer").objectReferenceValue = Quad(root.transform, "EndlessLandscape",
                    GameEndlessBackdropBuild.ArenaMaterial(), new Vector3(4, 4, 5), new Vector3(25.6f, 14.4f, 1));
                arena.FindProperty("gridRenderer").objectReferenceValue = Quad(root.transform, "象牙金圣坛棋盘", Material("EndlessGrid", "RevGame/Endless/StarGrid"), new Vector3(4, 4, 2), new Vector3(9, 9, 1));
                arena.FindProperty("hordeRenderer").objectReferenceValue = Quad(root.transform, "外围敌潮批次", Material("EndlessHorde", "RevGame/Endless/Horde"), Vector3.zero, Vector3.one);
                // 战斗反馈不再用自制的“攻击脉冲批次”网格，统一复用六章 BattleEffect / PieceView（见 EndlessArena.CombatFx）。
                // 落子提示复用六章 BoardCell 高亮层的原图和 PlacementMagic 共享材质（见 EndlessArena.Placement）。
                arena.FindProperty("placementSprite").objectReferenceValue = RequireAsset<Sprite>(PlacementSpritePath);
                arena.FindProperty("placementMaterial").objectReferenceValue = RequireAsset<Material>(PlacementMaterialPath);
                // 近战剑气与外围血条：各一张动态批量网格，整场各 1 次绘制调用（见 EndlessArena.Feel）。
                arena.FindProperty("auraRenderer").objectReferenceValue = Quad(root.transform, "近战剑气批量", SwordAuraMaterial(), Vector3.zero, Vector3.one);
                arena.FindProperty("hpBarRenderer").objectReferenceValue = Quad(root.transform, "外围血条批量", Material("EndlessHpBar", "RevGame/Endless/HpBar"), Vector3.zero, Vector3.one);
                // 盾战/刺客的四种表现（见 EndlessArena.Guard）：三张批量网格 + 一块覆盖 9×9 棋盘的防御区面片（z=1.8 在棋盘网格之上、落子提示之下）。
                Material orbit = SampledMaterial("EndlessShieldOrbit", "RevGame/Endless/ShieldOrbit", "_ShieldTex", ShieldIconTexture);
                // 盾牌公转半径约 1 格（方块半宽 1.35 × 0.72）、盾牌半宽约 0.32 格：内沿离棋子身体留出明显空隙，不贴身。
                orbit.SetFloat("_Orbit", .72f);
                orbit.SetFloat("_Scale", .24f);
                arena.FindProperty("shieldOrbitRenderer").objectReferenceValue = Quad(root.transform, "盾战环绕盾牌批量", orbit, Vector3.zero, Vector3.one);
                arena.FindProperty("shieldZoneRenderer").objectReferenceValue = Quad(root.transform, "盾战防御区", Material("EndlessShieldZone", "RevGame/Endless/ShieldZone"), new Vector3(4, 4, 1.8f), new Vector3(9, 9, 1));
                arena.FindProperty("bubbleRenderer").objectReferenceValue = Quad(root.transform, "防御区护盾泡泡批量", Material("EndlessShieldBubble", "RevGame/Endless/ShieldBubble"), Vector3.zero, Vector3.one);
                arena.FindProperty("thrustRenderer").objectReferenceValue = Quad(root.transform, "刺客突刺批量", SampledMaterial("EndlessThrust", "RevGame/Endless/Thrust", "_TrailTex", ThrustTrailTexture), Vector3.zero, Vector3.one);
                BuildHeart(root.transform, arena);
                GameEndlessBackdropBuild.BindLandscapes(arena);
                arena.ApplyModifiedPropertiesWithoutUndo();
                ((MeshRenderer)arena.FindProperty("hordeRenderer").objectReferenceValue).sortingOrder = 8;
                ((MeshRenderer)arena.FindProperty("thrustRenderer").objectReferenceValue).sortingOrder = 20;
                // 完整重建和局部交互配方共用装配，防止以后重建竞技场丢失手牌升级目标与大爆发材质。
                InstallUpgradeFeedback(root);
                PrefabUtility.SaveAsPrefabAsset(root, "Assets/GameRes/Endless/EndlessArena.prefab");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
        /// <summary>六章 BoardCell 预制体高亮层（highlightRenderer）使用的原图与材质，两边必须是同一份资产。</summary>
        private const string PlacementSpritePath = "Assets/GameRes/Art/Board/BoardSprite_736665ce.png";
        private const string PlacementMaterialPath = "Assets/GameRes/Material/Board/PlacementMagic.mat";
        /// <summary>读取必需资产，缺了就让生成失败，不生成引用为空的预制体。</summary>
        private static T RequireAsset<T>(string path) where T : UnityEngine.Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null)
            {
                throw new InvalidOperationException("无尽复用的六章资产缺失：" + path);
            }
            return asset;
        }
        private static GameObject Rect(string name, Transform parent, float x0, float y0, float x1, float y1)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = new Vector2(x0, y0);
            r.anchorMax = new Vector2(x1, y1);
            r.offsetMin = r.offsetMax = Vector2.zero;
            return go;
        }
        private static GameObject Panel(string name, Transform parent, float x0, float y0, float x1, float y1)
        {
            GameObject go = Rect(name, parent, x0, y0, x1, y1);
            ApplyTempleImage(go.AddComponent<Image>(), name);
            return go;
        }
        private static Text Label(string name, Transform parent, string text, float x0, float y0, float x1, float y1, int size = 22)
        {
            var go = Rect(name, parent, x0, y0, x1, y1);
            Text label = go.AddComponent<Text>();
            label.font = _font;
            label.text = text;
            label.fontSize = size;
            label.color = new Color(0.24f, 0.17f, 0.12f);
            label.alignment = TextAnchor.MiddleCenter;
            label.raycastTarget = false;
            return label;
        }
        private static void Button(string name, Transform parent, string text, float x0, float y0, float x1, float y1, int size = 22)
        {
            GameObject go = Panel(name, parent, x0, y0, x1, y1);
            Image image = go.GetComponent<Image>();
            Button button = go.AddComponent<Button>();
            button.targetGraphic = image;
            if (text.Length > 0)
            {
                Label("label", go.transform, text, 0.06f, 0.06f, 0.94f, 0.94f, size);
            }
        }
        private static GameObject Root(string name, Type component)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup), component);
            ((RectTransform)go.transform).sizeDelta = new Vector2(1920, 1080);
            return go;
        }
        /// <summary>
        /// 战斗 HUD（2026-11-02 重做，沿用六章“顶部标题条 + 角落信息 + 棋盘零遮挡”的思路）。
        ///
        /// 【版面】参考分辨率 1920×1080：棋盘占屏幕横向 30%~70%、纵向 17%~85%，左右两侧 13%~30%/70%~87% 是敌潮通道。
        /// 所以 HUD 只放在三个地方，绝不压到棋盘和敌潮：
        ///   顶部条（y≥87%）：中间奶油色长条 = 棋心血量 + 时间 + 击杀，下方细线 = 经验条，左侧小木牌 = 等级，右上角齿轮 = 暂停；
        ///   左上角（领主在场时）：深色小面板 = 领主名字 + 血条；
        ///   底部条（y≤15%）：中间一排木纹手牌，左下角深色面板 = 一句提示，右下角棕色按钮 = 开战。
        /// 暂停使用云庭沙漏，升级、事件与结算保留圣坛底板。两套界面均按从上到下的顺序提交操作。
        ///
        /// 【素材】全部是用户指定的项目原图：UI_achieveItem_imgBK（奶油长条）、UI_Buy_btnClose（圆形叉）、
        /// UI_Tip_imgBK（深色面板）、UI_Tavern_imgBK（木纹竖卡）、UI_Tavern_btnClose（棕色圆角按钮）。
        /// </summary>
        /// <summary>生成无尽操作界面，换景图层与刘海安全区使用同一套全屏适配。</summary>
        private static void BuildHud()
        {
            GameObject root = Root("EndlessHudPanel", typeof(EndlessHudPanel));
            try
            {
                // 顶部：棋心条。文字在上半，血条嵌在长条下半。
                Transform top = Panel("top", root.transform, .34f, .912f, .66f, .99f).transform;
                Label("status", top, "棋心", .06f, .44f, .94f, .94f, 28);
                Transform heart = Panel("heartTrack", top, .07f, .16f, .93f, .42f).transform;
                Panel("heartFill", heart, 0, 0, 1, 1);
                // 经验条：棋心条正下方一根细线，和六章标题下的进度线同一位置感。
                Transform xp = Panel("xpTrack", root.transform, .3f, .884f, .7f, .904f).transform;
                Panel("xpFill", xp, 0, 0, 1, 1);
                Transform level = Panel("level", root.transform, .255f, .912f, .332f, .99f).transform;
                Label("label", level, "Lv 1", .08f, .1f, .92f, .9f, 30).color = Cream;
                Button("pause", root.transform, "", .945f, .905f, .99f, .99f);
                // 左上角领主面板：只在领主在场时显示。
                Transform boss = Panel("boss", root.transform, .012f, .875f, .235f, .99f).transform;
                Label("name", boss, "领主", .08f, .5f, .92f, .92f, 26).color = Cream;
                Transform bossTrack = Panel("bossTrack", boss, .08f, .16f, .92f, .44f).transform;
                Panel("bossFill", bossTrack, 0, 0, 1, 1).GetComponent<Image>().color = new Color(1f, .42f, .3f);
                // 底部四张手牌居中在棋盘正下方的空白里，底图与圣坛选阵牌共用。
                Transform bottom = Rect("bottom", root.transform, .358f, .008f, .642f, .148f).transform;
                for (int i = 0; i < 4; i++)
                {
                    float x0 = i / 4f + .01f;
                    GameObject card = Panel("card" + i, bottom, x0, 0, x0 + 1 / 4f - .02f, 1);
                    UnityEngine.UI.Button button = card.AddComponent<UnityEngine.UI.Button>();
                    button.targetGraphic = card.GetComponent<Image>();
                    Panel("icon", card.transform, .16f, .3f, .84f, .92f).GetComponent<Image>().raycastTarget = false;
                    Label("label", card.transform, "手牌", .04f, .04f, .96f, .3f, 20);
                }
                var hud = new SerializedObject(root.GetComponent<EndlessHudPanel>());
                hud.FindProperty("cardNormal").objectReferenceValue = RequireAsset<Sprite>(TempleArt + "UI_roleItem_imgBK.png");
                hud.FindProperty("cardSelected").objectReferenceValue = SelectedCardFace();
                hud.ApplyModifiedPropertiesWithoutUndo();
                // 右上角横幅（棋心条和齿轮之间的空位）：自动升级/自动事件的一句话提示，默认隐藏。
                Transform banner = Panel("banner", root.transform, .672f, .912f, .935f, .99f).transform;
                Label("text", banner, "", .05f, .08f, .95f, .92f, 22).color = Cream;
                banner.gameObject.SetActive(false);
                // 大横幅（领主来袭 / 领主奖励）：最右侧的装饰柱区域没有敌人经过（敌人在棋盘两侧 x≈0.2~0.3 / 0.7~0.8），
                // 放一张深色奖励竖卡（与横幅同底图），不遮挡任何棋子。标题金色、正文颜色由运行时按 Excel 染色。
                Transform boon = Panel("boon", root.transform, .832f, .28f, .994f, .84f).transform;
                Text boonTitle = Label("title", boon, "", .08f, .66f, .92f, .94f, 36);
                boonTitle.color = new Color(1f, .86f, .42f);
                Text boonText = Label("text", boon, "", .08f, .08f, .92f, .64f, 30);
                boonText.color = Cream;
                // 奖励文字长短不一（增益名 + 效果），竖卡又窄：自动缩字号保证整句放得下，不被截断或硬折成半个词。
                foreach (Text text in new[] { boonTitle, boonText })
                {
                    text.resizeTextForBestFit = true;
                    text.resizeTextMinSize = 18;
                    text.resizeTextMaxSize = text.fontSize;
                }
                boon.gameObject.SetActive(false);
                Transform tip = Panel("tip", root.transform, .012f, .015f, .235f, .13f).transform;
                Label("text", tip, "", .07f, .1f, .93f, .9f, 22).color = Cream;
                Button("start", root.transform, "开战", .84f, .02f, .985f, .12f, 36);
                // 面板先生成原绑定节点，再统一换装浅色竖排按钮。
                Transform modal = Panel("modal", root.transform, .2f, .17f, .8f, .83f).transform;
                Label("title", modal, "升级！选一个", .08f, .76f, .92f, .95f, 38).color = Cream;
                for (int i = 0; i < 3; i++)
                {
                    Button("choice" + i, modal, "选择", .1f + i * .28f, .2f, .34f + i * .28f, .74f, 26);
                }
                Button("reroll", modal, "换一批", .38f, .04f, .62f, .15f, 26);
                Button("modalClose", modal, "", .925f, .87f, .985f, .975f);
                // 棕色按钮上的字用奶油色，深棕字压在棕底上看不清。
                root.transform.Find("start/label").GetComponent<Text>().color = Cream;
                modal.Find("reroll/label").GetComponent<Text>().color = Cream;
                // 与六章面板同一套共享材质：底板/按钮流光（ArcanePanel）、手牌与升级卡光泽（CardGleam）。
                GameArcaneArtBuilder.StyleGeneratedPanel(root);
                ConfigureModalArt(root.transform);
                ConfigureExperienceBar(root.transform);
                GameCombatUiBuild.ApplyEndlessHud(root.transform);
                InstallCardDrag(root);
                GameEndlessBackdropBuild.InstallCurtain(root);
                PrefabUtility.SaveAsPrefabAsset(root, "Assets/GameRes/UI/Panel/Endless/EndlessHudPanel.prefab");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
        /// <summary>深色面板上的文字颜色（奶油色），浅色底上沿用 Label 默认的深棕色。</summary>
        private static readonly Color Cream = new Color(.96f, .9f, .78f);
        /// <summary>生成选阵入口、全幅流彩背景和正式操作按钮。</summary>
        private static void BuildEntry()
        {
            GameObject root = Root("EndlessEntryPanel", typeof(EndlessEntryPanel));
            try
            {
                // 选阵只用全幅 UV，局内原画和遮罩随另一包加载。
                Rect("templeArt", root.transform, 0, 0, 1, 1).AddComponent<RawImage>();
                Label("title", root.transform, "无尽圣坛", .2f, .74f, .8f, .85f, 56);
                Label("best", root.transform, "", .2f, .68f, .8f, .74f, 28);
                for (int i = 0; i < Formations.Length; i++)
                {
                    Button("formation" + i, root.transform, Formations[i].Title, 0, 0, 1, 1, 36);
                }
                Button("start", root.transform, "开始", .38f, .17f, .62f, .32f, 44);
                Button("resume", root.transform, "继续上局", .635f, .185f, .79f, .305f, 28);
                Button("close", root.transform, "", .94f, .88f, .99f, .97f);
                GameArcaneArtBuilder.StyleGeneratedPanel(root);
                ConfigureEntryArt(root.transform);
                PrefabUtility.SaveAsPrefabAsset(root, "Assets/GameRes/UI/Panel/Endless/EndlessEntryPanel.prefab");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
        /// <summary>只保存阵名和定位。代表棋子由实际开局手牌决定，避免在配方里维护另一张棋种表。</summary>
        private static readonly (string Title, string Role)[] Formations =
        {
            ("弩雨", "远程穿透"), ("炎环", "燃烧爆炸"), ("守眼", "稳扎稳打")
        };

        /// <summary>选阵的渐变层与手牌的选中态引用同一张金底。</summary>
        private static Sprite SelectedCardFace()
        {
            return RequireAsset<Sprite>(TempleArt + "UI_roleItem_roleItem.png");
        }

        /// <summary>让标题和战绩给竖牌留出空间，开局说明、按钮和全幅背景沿用原有布局。</summary>
        internal static void ConfigureEntryArt(Transform root)
        {
            // 战绩下沿为选中牌的上浮、放大、最大俯仰和外圈光晕同时留空。
            SetEntryRect(root.Find("title"), .2f, .84f, .8f, .95f);
            SetEntryRect(root.Find("best"), .2f, .79f, .8f, .85f);
            var art = RequireAsset<PieceArtConfig>("Assets/GameRes/Config/Art/PieceArt.asset");
            var foil = RequireAsset<Material>("Assets/GameRes/Material/Cards/CardGleam.mat");
            for (int i = 0; i < Formations.Length; i++)
            {
                ConfigureFormation(root.Find("formation" + i), i, art, foil);
            }
            Transform start = root.Find("start");
            Transform resume = root.Find("resume");
            StyleMenuButton(start, "EndlessAction");
            StyleMenuButton(resume, "EndlessChoiceRow");
            FitEntryButton(start, new Vector2(.5f, .242f), 424f);
            FitEntryButton(resume, new Vector2(.718f, .242f), 372f);
            ConfigureEntryFormationPreview(root);
            ConfigureEntryBackdropLayout(root);
        }

        /// <summary>用父节点比例统一定位新旧子层，重复制作不会累加之前的偏移。</summary>
        private static void SetEntryRect(Transform node, float left, float bottom, float right, float top)
        {
            var rect = (RectTransform)node;
            rect.anchorMin = new Vector2(left, bottom);
            rect.anchorMax = new Vector2(right, top);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        /// <summary>棋子取局内手牌相同的一星我方待机首帧。只把首帧写进预制体，入口不引用整套棋子配置。</summary>
        private static void ConfigureFormation(Transform tile, int index, PieceArtConfig art, Material foil)
        {
            PieceKind primary = EndlessService.OpeningHand(index).Primary;
            Sprite[] frames = art.Find(primary, StarTier.One, GameSide.Player)?.idleFrames;
            if (frames == null || frames.Length == 0 || frames[0] == null)
            {
                throw new InvalidOperationException("无尽选阵缺少我方一星棋子首帧：" + primary);
            }
            // 用局内手牌的宽高比放大成竖牌。固定命中矩形，左右留出倾斜和金边的空间。
            var rect = (RectTransform)tile;
            rect.anchorMin = rect.anchorMax = new Vector2(.34f + index * .16f, .595f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(246f, 296f);
            Image face = tile.GetComponent<Image>();
            ApplyTempleImage(face, "card");
            face.material = foil;
            face.raycastTarget = true;
            face.preserveAspect = false;
            if (!face.TryGetComponent(out ArcaneImageCoordinates _))
            {
                tile.gameObject.AddComponent<ArcaneImageCoordinates>();
            }
            // 金底在普通底板之上、棋子和文字之下淡入。共享木面材质，点击仍只由原按钮接收。
            Image highlight = tile.Find("selection")?.GetComponent<Image>();
            if (highlight == null)
            {
                highlight = Rect("selection", tile, 0, 0, 1, 1).AddComponent<Image>();
                highlight.gameObject.AddComponent<ArcaneImageCoordinates>();
                highlight.gameObject.AddComponent<AtlasImageBinding>();
            }
            highlight.transform.SetAsFirstSibling();
            highlight.sprite = SelectedCardFace();
            highlight.material = foil;
            highlight.type = Image.Type.Sliced;
            highlight.raycastTarget = false;
            highlight.enabled = false;
            // 独立棋子层保留原比例和图集 UV。点击与触摸穿过它，交给木牌按钮处理。
            Image icon = tile.Find("icon")?.GetComponent<Image>();
            if (icon == null)
            {
                icon = Rect("icon", tile, 0, 0, 1, 1).AddComponent<Image>();
                icon.gameObject.AddComponent<AtlasImageBinding>();
            }
            SetEntryRect(icon.transform, .14f, .36f, .86f, .96f);
            icon.sprite = frames[0];
            icon.preserveAspect = true;
            icon.raycastTarget = false;

            // 阵名和定位分两级，字不盖在棋子上，二者仍跟木牌处在同一平面。
            Text title = tile.Find("label").GetComponent<Text>();
            title.text = Formations[index].Title;
            title.fontSize = 36;
            title.resizeTextForBestFit = false;
            // 字库的整行高度包含上下留白。阵名只有两字，保持居中，避免整行被截掉。
            title.verticalOverflow = VerticalWrapMode.Overflow;
            title.color = GameCombatUiBuild.Ink;
            title.raycastTarget = false;
            SetEntryRect(title.transform, .06f, .17f, .94f, .4f);
            Text role = tile.Find("role")?.GetComponent<Text>() ?? Label("role", tile, "", 0, 0, 1, 1, 25);
            role.font = title.font;
            role.text = Formations[index].Role;
            role.color = new Color32(103, 54, 27, 255);
            role.verticalOverflow = VerticalWrapMode.Overflow;
            SetEntryRect(role.transform, .06f, .058f, .94f, .2f);
        }

        /// <summary>保留已有控件引用，移除旧底板并让关闭按钮贴右上安全边缘。</summary>
        internal static void ConfigureEntryBackdropLayout(Transform root)
        {
            GameEndlessBackdropBuild.ApplyPortal(root.Find("templeArt").GetComponent<RawImage>());
            Transform plate = root.Find("entry");
            if (plate != null)
            {
                UnityEngine.Object.DestroyImmediate(plate.gameObject);
            }

            var close = (RectTransform)root.Find("close");
            close.anchorMin = close.anchorMax = Vector2.one;
            close.sizeDelta = new Vector2(84f, 84f);
            close.anchoredPosition = new Vector2(-75f, -69f);
            foreach (string path in new[] { "title", "best", "formationPreview" })
            {
                // 淡色笔画边让墨色文字在换景亮度变化时仍有局部对比。
                Text label = root.Find(path).GetComponent<Text>();
                label.color = GameCombatUiBuild.Ink;
                if (!label.TryGetComponent(out Outline outline))
                {
                    outline = label.gameObject.AddComponent<Outline>();
                }
                outline.effectColor = new Color32(255, 246, 219, 242);
                outline.effectDistance = new Vector2(2f, -2f);
                outline.useGraphicAlpha = true;
            }
        }

        /// <summary>用设计画布宽度和 Sprite 宽高比设置等比矩形，让图像、标签和点击区域共享同一尺寸。</summary>
        private static void FitEntryButton(Transform button, Vector2 center, float width)
        {
            Image image = button.GetComponent<Image>();
            Rect source = image.sprite.rect;
            RectTransform rect = image.rectTransform;
            rect.anchorMin = rect.anchorMax = center;
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(width, width * source.height / source.width);
            image.preserveAspect = true;
        }

        /// <summary>更新已发布入口的棋阵预览与等比排版，保留按钮绑定和原预制体 GUID。</summary>
        public static string AddEntryFormationPreview()
        {
            const string path = "Assets/GameRes/UI/Panel/Endless/EndlessEntryPanel.prefab";
            if (UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage()?.assetPath == path)
            {
                throw new InvalidOperationException("请先关闭无尽入口正在编辑的 Prefab Stage。");
            }
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                ConfigureEntryArt(root.transform);
                if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                {
                    throw new InvalidOperationException("无尽棋阵预览保存失败。");
                }
                return "无尽入口已保存等比棋阵卡、操作按钮和开局预览区域";
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>在卡片和操作按钮之间保留三行开局预览。预览层不拦截点击。</summary>
        private static void ConfigureEntryFormationPreview(Transform root)
        {
            Text preview = root.Find("formationPreview")?.GetComponent<Text>() ?? Label("formationPreview", root, "", 0, 0, 1, 1, 25);
            // 炎环有七种开局棋子，横向留足一行，切换阵型时三行说明不跳动。
            SetEntryRect(preview.transform, .112f, .322f, .888f, .454f);
            // 单独迁移预制体时没有运行整套生成配方，直接沿用本页已引用的中文字体。
            preview.font = root.Find("best").GetComponent<Text>().font;
            preview.color = GameCombatUiBuild.Ink;
            preview.alignment = TextAnchor.MiddleCenter;
            preview.horizontalOverflow = HorizontalWrapMode.Wrap;
            preview.resizeTextForBestFit = true;
            preview.resizeTextMinSize = 20;
            preview.resizeTextMaxSize = 25;
            preview.raycastTarget = false;
        }

        /// <summary>完整重建与局部更新都保留暂停专用画稿，旧弹层继续用原三行布局。</summary>
        internal static void ConfigureModalArt(Transform root)
        {
            ConfigurePauseMenu(root);
            Transform modal = root.Find("modal");
            GameCombatUiBuild.ApplyArt(modal.GetComponent<Image>(), "EndlessMenu/EndlessSanctuaryPlate", true);
            var title = modal.Find("title").GetComponent<Text>();
            title.color = GameCombatUiBuild.Ink;
            title.resizeTextForBestFit = true;
            title.resizeTextMinSize = 21;
            title.resizeTextMaxSize = 38;
            for (int i = 0; i < 3; i++)
            {
                var choice = (RectTransform)modal.Find("choice" + i);
                float lower = .55f - i * .19f;
                choice.anchorMin = new Vector2(.19f, lower);
                choice.anchorMax = new Vector2(.81f, lower + .16f);
                choice.offsetMin = choice.offsetMax = Vector2.zero;
                StyleMenuButton(choice, "EndlessChoiceRow");
            }
            StyleMenuButton(modal.Find("reroll"), "EndlessChoiceRow");
        }

        /// <summary>浅色按钮使用正式插画和深墨字，文字长时在内边距之间适度缩小。</summary>
        private static void StyleMenuButton(Transform button, string sprite)
        {
            GameCombatUiBuild.ApplyArt(button.GetComponent<Image>(), "EndlessMenu/" + sprite, true);
            Text label = button.Find("label").GetComponent<Text>();
            label.color = GameCombatUiBuild.Ink;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 19;
            label.resizeTextMaxSize = label.fontSize;
        }

        /// <summary>补齐或更新大厅的无尽入口，沿用大厅图集和现有点击绑定。</summary>
        private static void AddHomeButton()
        {
            const string path = "Assets/GameRes/UI/Panel/HomePanel.prefab";
            GameObject home = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Transform entry = home.transform.Find("btnEndless");
                if (entry == null)
                {
                    Button("btnEndless", home.transform, GameLobbyButtonBuild.EndlessTitle, .72f, .14f, .97f, .23f, 56);
                    entry = home.transform.Find("btnEndless");
                }
                // 只用大厅的入口插画，打开大厅无需加载无尽战斗图集。
                GameLobbyButtonBuild.Apply(entry.GetComponent<Button>());
                PrefabUtility.SaveAsPrefabAsset(home, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(home);
            }
        }
    }
}
