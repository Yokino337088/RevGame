using System;
using RevGame.UI;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine.U2D;
using UnityEngine;
using UnityEngine.UI;

namespace RevGame.Editor
{
    /// <summary>装配对局按钮、战况牌和无尽菜单，供原配方和局部更新共用。</summary>
    internal static partial class GameCombatUiBuild
    {
        /// <summary>正式 UI 插画的根目录，图集与包由项目分包规则管理。</summary>
        private const string Art = "Assets/GameRes/Art/UI/";
        /// <summary>浅色文字区使用的深墨色。</summary>
        internal static readonly Color32 Ink = new Color32(0x14, 0x29, 0x30, 255);

        /// <summary>局部更新现有界面，沿用各节点的名字、业务绑定和预制体 GUID。</summary>
        public static string Configure()
        {
            Update("Pvp/PvpPanel", GamePvpBuild.ConfigureMatchButtons);
            ConfigureBattleInfo();
            Update("Endless/EndlessEntryPanel", GameEndlessBuild.ConfigureEntryArt);
            Update("Endless/EndlessHudPanel", GameEndlessBuild.ConfigureModalArt);
            AssetDatabase.SaveAssets();
            return "已装配对局按钮、战况信息牌与无尽菜单";
        }

        /// <summary>只更新普通战斗 HUD，避免联动重制大厅和无尽界面。</summary>
        public static void ConfigureBattleInfo()
        {
            Update("BattleHudPanel", StyleBattleInfo);
        }

        /// <summary>复用暖褐属性底板，属性、敌我人数和主将血量统一使用不透明白字。</summary>
        internal static void StyleBattleInfo(Transform root)
        {
            Image plate = root.Find("infoPlate").GetComponent<Image>();
            ApplyCampaignPlate(plate, "Stats");
            plate.raycastTarget = false;
            root.Find("countText").GetComponent<Text>().color = Color.white;
            root.Find("bossText").GetComponent<Text>().color = Color.white;
        }

        /// <summary>按原图透明度显示暖褐底板，图集晚到时仍能刷新。</summary>
        internal static void ApplyCampaignPlate(Image image, string key)
        {
            ApplyPlainPlate(image, "BattleHud/CampaignPlate_" + key);
        }

        /// <summary>半透明底图保留节点的命中设置，仅使用默认材质和图集刷新。</summary>
        private static void ApplyPlainPlate(Image image, string name)
        {
            ApplyArt(image, name, image.raycastTarget);
            // ApplyArt 已恢复默认 UI 材质，旧预制体不再需要为流光生成第二套纹理坐标。
            if (image.TryGetComponent<ArcaneImageCoordinates>(out var coordinates))
            {
                UnityEngine.Object.DestroyImmediate(coordinates);
            }
            if (!image.TryGetComponent<AtlasImageBinding>(out _))
            {
                image.gameObject.AddComponent<AtlasImageBinding>();
            }
        }

        /// <summary>仅更新远征信息框，不重制无尽、教学白底、按钮、进度条和卡牌。</summary>
        public static void ConfigureCampaignPlates()
        {
            const string source = "../../../美术/6.3astra生成素材/矢量作图/14_远征半透明底板/03_PNG素材/B_暖褐";
            // 固定清单避免导入待审稿。先完成全部贴图导入，再统一更新预制体。
            foreach (string key in new[] { "Stats", "Assist", "Score", "Notice", "Prepare", "Intro", "Victory", "Event" })
            {
                string name = "BattleHud/CampaignPlate_" + key;
                string path = Art + name + ".png";
                System.IO.File.Copy(System.IO.Path.Combine(Application.dataPath, source, key + ".png"), path, true);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                ImportHudSprite(name, Vector4.zero);
            }
            Update("BattleHudPanel", root =>
            {
                ApplyCampaignPlate(root.Find("infoPlate").GetComponent<Image>(), "Stats");
                ApplyCampaignPlate(root.Find("assistPlate").GetComponent<Image>(), "Assist");
                ApplyCampaignPlate(root.Find("scoreFrame").GetComponent<Image>(), "Score");
                ApplyCampaignPlate(root.Find("notice").GetComponent<Image>(), "Notice");
            });
            Update("PreparePanel", root => ApplyCampaignPlate(root.Find("hintPlate").GetComponent<Image>(), "Prepare"));
            Update("Victory/BossIntroPanel", root => ApplyCampaignPlate(root.Find("banner").GetComponent<Image>(), "Intro"));
            Update("Victory/BossVictoryPanel", root => ApplyCampaignPlate(root.Find("banner").GetComponent<Image>(), "Victory"));
            Update("Notice/BattleEventNotice", root => ApplyCampaignPlate(root.GetComponent<Image>(), "Event"), "Item");
        }

        /// <summary>用整图显示准备好的圆角透明 Sprite，去掉旧材质和颜色覆盖，按用途设置点击。</summary>
        internal static void ApplyArt(Image image, string name, bool raycast)
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(Art + name + ".png");
            if (image == null || sprite == null)
            {
                throw new InvalidOperationException("缺少战斗 UI 图层或素材：" + name);
            }
            image.sprite = sprite;
            image.overrideSprite = null;
            image.material = null;
            image.type = Image.Type.Simple;
            image.preserveAspect = false;
            image.color = Color.white;
            image.raycastTarget = raycast;
        }

        /// <summary>无尽战斗控件独立存放，避免改动普通战斗、领主和弹窗共用的底板。</summary>
        private const string HudArt = "EndlessMenu/Wheat/Wheat_Hud";

        /// <summary>无尽暖褐与 GM 青白矢量素材仅从本组无字 PNG 导入。</summary>
        private const string WarmSource = "../../../美术/6.3astra生成素材/矢量作图/15_无尽暖褐与GM青白/03_PNG素材";

        /// <summary>导入无尽三块独立底板，旧版战斗 HUD 的七张控件不重复导入。</summary>
        public static void ImportWarmPlates()
        {
            foreach (string key in new[] { "Boss", "Banner", "Boon" })
            {
                string name = "EndlessMenu/Wheat/Wheat_Plate" + key;
                ImportWarmSprite(key, Art + name + ".png", 0);
            }
            Update("Endless/EndlessHudPanel", ApplyWarmPlates);
        }

        /// <summary>按原版画幅分别绑定领主、战斗提示、恩赐，文字与血量动画仍由 HUD 管理。</summary>
        private static void ApplyWarmPlates(Transform root)
        {
            ApplyPlainPlate(root.Find("boss").GetComponent<Image>(), "EndlessMenu/Wheat/Wheat_PlateBoss");
            ApplyPlainPlate(root.Find("banner").GetComponent<Image>(), "EndlessMenu/Wheat/Wheat_PlateBanner");
            ApplyPlainPlate(root.Find("boon").GetComponent<Image>(), "EndlessMenu/Wheat/Wheat_PlateBoon");
        }

        /// <summary>保留已有 GUID，配置完整矩形和九宫格。无尽使用原尺寸，GM 控件共用可拉伸切片。</summary>
        private static Sprite ImportWarmSprite(string key, string path, int border)
        {
            System.IO.File.Copy(System.IO.Path.Combine(Application.dataPath, WarmSource, key + ".png"), path, true);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            ConfigureSprite(path, Vector4.one * border);
            return AssetDatabase.LoadAssetAtPath<Sprite>(path) ?? throw new InvalidOperationException(path);
        }

        /// <summary>测试面板走原 Resources 入口，预制体直接持有切片，无需运行时查找或加载战斗包。</summary>
        public static void ImportGmSkin()
        {
            const string folder = "Assets/Resources/RevGameTest/";
            const string path = folder + "GameGmPanel.prefab";
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var data = new SerializedObject(root.GetComponent<GameGmPanel>());
                string[] keys = { "Card", "Entry", "Well", "Row", "Close", "Execute" };
                var textures = new UnityEngine.Object[keys.Length];
                for (int i = 0; i < keys.Length; i++)
                {
                    string key = keys[i];
                    string asset = folder + "GmSkin" + key + ".png";
                    var sprite = ImportWarmSprite("Gm" + key, asset, key == "Card" ? 34 : 20);
                    data.FindProperty("_skin" + key).objectReferenceValue = sprite;
                    textures[i] = AssetDatabase.LoadAssetAtPath<Texture2D>(asset);
                }
                data.ApplyModifiedPropertiesWithoutUndo();
                SaveGmAtlas(folder + "GmSkin.spriteatlasv2", textures);
                if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                {
                    throw new InvalidOperationException(path);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>内置指令面板独立打成一张小图集，禁用旋转与紧密裁切，保证九宫格拉伸。</summary>
        private static void SaveGmAtlas(string path, UnityEngine.Object[] textures)
        {
            var atlas = new SpriteAtlasAsset();
            try
            {
                atlas.Add(textures);
                SpriteAtlasAsset.Save(atlas, path);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(atlas);
            }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (SpriteAtlasImporter)AssetImporter.GetAtPath(path);
            importer.includeInBuild = true;
            importer.packingSettings = new SpriteAtlasPackingSettings { enableRotation = false, enableTightPacking = false, padding = 4 };
            importer.textureSettings = new SpriteAtlasTextureSettings { readable = false, generateMipMaps = false, sRGB = true, filterMode = FilterMode.Bilinear };
            importer.SetPlatformSettings(new TextureImporterPlatformSettings { name = "DefaultTexturePlatform", maxTextureSize = 512, textureCompression = TextureImporterCompression.Uncompressed });
            importer.SaveAndReimport();
        }

        /// <summary>只导入审定的七张无字控件，暂停常态沿用原 GUID。导入完成后只保存无尽战斗面板。</summary>
        public static void ImportEndlessHud()
        {
            const string source = "../../../美术/6.3astra生成素材/矢量作图/无尽模式/06_战斗HUD/03_PNG素材";
            foreach (string key in new[] { "Level", "Status", "Track", "Fill", "Tutorial", "Pause", "Pause_Pressed" })
            {
                string name = key == "Pause" ? "EndlessMenu/EndlessPause" : HudArt + key;
                string path = Art + name + ".png";
                System.IO.File.Copy(System.IO.Path.Combine(Application.dataPath, source, key + ".png"), path, true);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                ImportHudSprite(name, key == "Fill" ? new Vector4(6, 0, 6, 0) : Vector4.zero);
            }
            Update("Endless/EndlessHudPanel", ApplyEndlessHud);
        }

        /// <summary>复用原有安全区、棋心动画和动态文本。整图移除旧流光，棋心填充按左右端帽切片。</summary>
        internal static void ApplyEndlessHud(Transform root)
        {
            ApplyWarmPlates(root);
            ApplyArt(root.Find("level").GetComponent<Image>(), HudArt + "Level", false);
            ApplyArt(root.Find("top").GetComponent<Image>(), HudArt + "Status", false);
            ApplyArt(root.Find("tip").GetComponent<Image>(), HudArt + "Tutorial", false);
            var track = root.Find("top/heartTrack").GetComponent<Image>();
            ApplyArt(track, HudArt + "Track", false);
            track.rectTransform.anchorMin = new Vector2(38f / 716f, 16f / 96f);
            track.rectTransform.anchorMax = new Vector2(678f / 716f, 34f / 96f);
            var fill = track.transform.Find("heartFill").GetComponent<Image>();
            ApplyArt(fill, HudArt + "Fill", false);
            fill.type = Image.Type.Sliced;
            // 动画直接写横向锚点，只收窄上下边距并让零血量时宽度归零。
            fill.rectTransform.offsetMin = new Vector2(0, 2.5f);
            fill.rectTransform.offsetMax = new Vector2(0, -2.5f);

            var ink = new Color32(0x15, 0x4e, 0x45, 255);
            root.Find("top/status").GetComponent<Text>().color = ink;
            var tip = root.Find("tip/text").GetComponent<Text>();
            tip.color = ink;
            // 左侧四分之一留给书本和分隔线，长引导仍能缩小显示两行。
            tip.rectTransform.anchorMin = new Vector2(.265f, .1f);
            tip.rectTransform.anchorMax = new Vector2(.965f, .94f);
            tip.resizeTextForBestFit = true;
            tip.resizeTextMinSize = 16;
            tip.resizeTextMaxSize = 24;

            var pause = root.Find("pause").GetComponent<Button>();
            ApplyArt(pause.image, "EndlessMenu/EndlessPause", true);
            pause.transition = Selectable.Transition.SpriteSwap;
            pause.spriteState = new SpriteState
            {
                pressedSprite = AssetDatabase.LoadAssetAtPath<Sprite>(Art + HudArt + "Pause_Pressed.png")
                    ?? throw new InvalidOperationException("缺少暂停按下态")
            };
        }

        /// <summary>局部更新战斗和教学控件，按节点换图，避免牵连共用旧图的卡牌及其他模式。</summary>
        public static void ConfigureHudArt()
        {
            const string paper = "BattleHud/JadeHudPaper";
            const string track = "BattleHud/JadeHudTrack";
            const string fill = "BattleHud/JadeHudFill";
            const string button = "Jade/Jade_Choice";
            // 底板四角保留叶饰，条槽只保护两端，允许窄血条纵向压缩。
            ImportHudSprite(paper, new Vector4(39, 39, 39, 39));
            ImportHudSprite(track, new Vector4(21, 0, 21, 0));
            ImportHudSprite(fill, new Vector4(21, 0, 21, 0));
            ImportHudSprite("BattleHud/JadeHudCheck", Vector4.zero);
            Update("Endless/EndlessHudPanel", root =>
            {
                ApplyEndlessHud(root);
                BindHud(root, track, "boss/bossTrack");
                BindHud(root, fill, "boss/bossTrack/bossFill");
                BindHud(root, button, "start");
                root.Find("start/label").GetComponent<Text>().color = Ink;
                BindHud(root, "Jade/Jade_Close", "modal/modalClose");
            });
            Update("BattleHudPanel", root =>
            {
                BindHud(root, paper, "phaseIcon");
                BindHud(root, track, "progressBar", "bossFrame");
                BindHud(root, fill, "progressFill", "bossBar");
                BindHud(root, button, "btnRemovePiece");
            });
            Update("PreparePanel", root =>
            {
                BindHud(root, button, "btnEye", "btnSkip");
            });
            Update("SettlePanel", root =>
            {
                BindHud(root, button, "btnContinue");
                BindHud(root, "Jade/Jade_Dialog", "background");
            });
            Update("RewardPanel", root => BindHud(root, "Jade/Jade_Dialog", "background"));
            ConfigureCommonControls();
            ConfigureCampaignPlates();
            Update("Notice/BattleEventNotice", root =>
            {
                BindHud(root, "BattleHud/JadeHudCheck", "icon");
            }, "Item");
        }

        /// <summary>只配置本批新增的独立控件，整矩形网格保留透明边距和九宫格切片。</summary>
        private static void ImportHudSprite(string name, Vector4 border)
        {
            ConfigureSprite(Art + name + ".png", border);
        }

        /// <summary>两种资源入口都按完整矩形导入透明底图，切片边距由调用方指定。</summary>
        private static void ConfigureSprite(string path, Vector4 border)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                throw new InvalidOperationException("缺少战斗控件源图 " + path);
            }
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spriteBorder = border;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
        }

        /// <summary>仅切换图和适配方式。保留原材质、射线设置、血量染色和横向填充进度。</summary>
        private static void BindHud(Transform root, string name, params string[] paths)
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(Art + name + ".png");
            if (sprite == null)
            {
                throw new InvalidOperationException("找不到战斗控件素材 " + name);
            }
            foreach (string path in paths)
            {
                Transform node = path.Length == 0 ? root : root.Find(path);
                if (node == null || !node.TryGetComponent(out Image image))
                {
                    throw new InvalidOperationException("找不到战斗控件 " + root.name + "/" + path);
                }
                image.sprite = sprite;
                if (image.type != Image.Type.Filled)
                {
                    image.type = sprite.border == Vector4.zero ? Image.Type.Simple : Image.Type.Sliced;
                }
            }
        }

        /// <summary>打开一个预制体副本并装配。装配成功后保存，再归还临时预览场景。</summary>
        private static void Update(string name, Action<Transform> apply, string folder = "Panel")
        {
            string path = "Assets/GameRes/UI/" + folder + "/" + name + ".prefab";
            UpdateAtPath(path, apply);
        }

        /// <summary>兼容角色对白等面板目录以外的预制体，统一负责加载和异常时的收尾。</summary>
        private static void UpdateAtPath(string path, Action<Transform> apply)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                apply(root.transform);
                if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                {
                    throw new InvalidOperationException("战斗 UI 保存失败：" + path);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}
