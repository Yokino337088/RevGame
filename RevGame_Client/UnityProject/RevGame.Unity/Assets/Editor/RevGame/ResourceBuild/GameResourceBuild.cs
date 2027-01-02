// ============================================================
// GameResourceBuild.cs —— 项目资源分包约定与Revolution打包入口。
// 这里只给项目资源设标记、串联框架已有工具；不复制打包算法、不修改Revolution快照。
// 文件夹名表达用途，AB名表达加载边界；共享UI图片和大字体单独打包，避免每个面板重复包含它们。
// ============================================================
using System;
using System.Collections.Generic;
using System.IO;
using Revolution.Editor;
using UnityEditor;
using UnityEngine;

namespace RevGame.Editor
{
    /// <summary>维护业务资源的分包规则和局部制作入口，将核对过的资源交给框架生成映射与发布包。</summary>
    public static class GameResourceBuild
    {
        /// <summary>按首次使用位置登记可选材质依赖和书页，两本书只共享阅读室和翻页效果。</summary>
        internal static void AssignOptionalBundles(Dictionary<string, string> desired)
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Shader", new[] { "Assets/GameShader/Endless" }))
            {
                // 多个技能材质和着色器同名，分开承载以保留两个原有逻辑地址。
                string path = AssetDatabase.GUIDToAssetPath(guid);
                desired[path] = path == EndlessCrossingShader || path == EndlessArenaShader ? "endless_arena" : "endless_shaders";
            }
            // 擂台和棋盘都用到的背景着色器跟随对战公共层，避免打开棋盘即加载决斗角色。
            const string pvp = "Assets/GameShader/Pvp/";
            desired[pvp + "PvpArenaBackdrop.shader"] = "pvp_arena";
            desired[pvp + "PvpGoBoard.shader"] = "pvp_arena";
            desired[pvp + "PvpDuelStrike.shader"] = "pvp_duel_arena";
            desired[pvp + "PvpDuelArenaEnergy.shader"] = "pvp_duel_arena";
            desired[pvp + "DuelTerrace.shader"] = DuelDelivery.Bundle;
            desired["Assets/GameShader/UI/YayaDuelFeather.shader"] = "pvp_duel_arena";
            desired["Assets/GameShader/UI/DuelPreparationRift.shader"] = "ui_pvp_duelprep";
            desired["Assets/GameShader/UI/DuelPreparationSigil.shader"] = "ui_pvp_duelprep";
            desired["Assets/GameShader/YayaMemories/YayaMemoryScene.shader"] = "ui_yaya_memories";
            const string art = "Assets/GameRes/UI/Panel/YayaMemories/Book/";
            foreach (string picture in new[] { "ProjectFront", "ProjectPaper", "SponsorCard", "WeChatSponsor" })
            {
                desired[art + picture + ".png"] = "ui_project_open_source";
            }
            desired[art + "ReadingRoom.png"] = "ui_book_shared";
            desired["Assets/GameRes/Material/UI/YayaMemories/BookCoverFace.mat"] = "ui_book_shared";
            desired["Assets/GameRes/Material/UI/YayaMemories/BookPaper.mat"] = "ui_book_shared";
            desired["Assets/GameShader/YayaMemories/YayaBookPaper.shader"] = "ui_book_shared";
        }

        /// <summary>加载过场 RawImage 独立采样的完整原画，图集工具据此排除单张全幅背景。</summary>
        internal const string LoadingPortalBackdrop = "Assets/GameRes/Art/UI/Loading/LoadingPortalBackdrop.png";

        /// <summary>供加载页制作配方和 AB 标记共用的晴川图层名称。</summary>
        public static readonly IReadOnlyList<string> LoadingLayers = Array.AsReadOnly(new[] { "Mist", "River", "Shore", "Birch", "Flowers", "Light", "Wind", "Title" });
        /// <summary>沿用逻辑地址的选关预制体，单独分包。</summary>
        public const string ChapterSelectPrefab = "Assets/GameRes/UI/Panel/LevelSelectPanel.prefab";
        /// <summary>选关传送门的专用着色器路径。文件名与同包材质区分，供 AB 生成独立短名。</summary>
        public const string ChapterSelectShader = "Assets/GameShader/UI/ChapterPortal.shader";
        /// <summary>选关画布序列化取用的传送门材质路径。</summary>
        public const string ChapterSelectMaterial = "Assets/GameRes/Material/UI/ChapterPortalBackdrop.mat";
        /// <summary>完整画幅的传送门原画，材质按 sRGB 颜色采样。</summary>
        public const string ChapterSelectBackdrop = "Assets/GameRes/Art/UI/ChapterSelect/ChapterPortalPlate.png";
        /// <summary>与原画共用 UV 的 RGBA 线性数据，仅门的材质会读取。</summary>
        public const string ChapterSelectMotionMask = "Assets/GameRes/Art/UI/ChapterSelect/ChapterPortalMask.png";
        /// <summary>选关预制体、材质、着色器和两张贴图共同所属的资源包。</summary>
        private const string ChapterSelectBundle = "ui_chapterselect";
        /// <summary>局部制作和整包配置共用同一份选关资源清单。</summary>
        private static readonly string[] ChapterSelectAssets =
        {
            ChapterSelectPrefab, ChapterSelectShader, ChapterSelectMaterial, ChapterSelectBackdrop, ChapterSelectMotionMask
        };

        /// <summary>无尽局内三套原画、线性遮罩和透明转场插画所在目录。</summary>
        public const string EndlessLandRoot = "Assets/GameRes/Endless/Backdrop/";
        /// <summary>按领主击破次序排列。每个名字同时是底图、遮罩和浪头的文件名前缀。</summary>
        public static readonly string[] EndlessLandNames = { "EndlessWheat", "EndlessMesa", "EndlessShoal" };
        /// <summary>三套场景共用的六秒循环扰动场，只保存低频数据。</summary>
        public const string EndlessArenaMotion = "Assets/GameRes/Endless/Backdrop/SunwindArenaMotion.png";
        /// <summary>全屏换景的透明绘制程序，仅随无尽竞技场加载。</summary>
        public const string EndlessCrossingShader = "Assets/GameShader/Endless/EndlessCrossing.shader";
        /// <summary>换景时由本局借用一次的共享模板。</summary>
        public const string EndlessCrossingMaterial = "Assets/GameRes/Material/Endless/EndlessCrossingMaterial.mat";
        /// <summary>局内独立背景材质。</summary>
        public const string EndlessArenaMaterial = "Assets/GameRes/Material/Endless/EndlessBackground.mat";
        /// <summary>沿用资产 GUID 的局内背景 Shader。</summary>
        public const string EndlessArenaShader = "Assets/GameShader/Endless/EndlessField.shader";
        /// <summary>选阵使用的专用材质。</summary>
        public const string EndlessPortalMaterial = "Assets/GameRes/Material/UI/EndlessPortalBackdrop.mat";
        /// <summary>只随无尽菜单加载的三地流彩 Shader。</summary>
        public const string EndlessPortalShader = "Assets/GameShader/UI/EndlessPortal.shader";
        /// <summary>竞技场的公共动效依赖。按主题命名的资源在同一收集入口追加。</summary>
        private static readonly string[] EndlessArenaAssets =
        {
            EndlessArenaMotion, EndlessArenaMaterial, EndlessArenaShader, EndlessCrossingShader, EndlessCrossingMaterial
        };
        /// <summary>选阵只收集程序化材质和着色器，不带局内三地原画。</summary>
        private static readonly string[] EndlessPortalAssets =
        {
            EndlessPortalMaterial, EndlessPortalShader
        };

        /// <summary>静玉左右各占半张贴图，随棋盘材质目录进入对战包。</summary>
        public const string JingYuPair = "Assets/GameRes/Material/Pvp/Board/JingYuPair.png";

        /// <summary>九路围棋的绢本原画由网格直接采样，必须保留完整 UV。</summary>
        public const string PvpInkLandscape = "Assets/GameRes/Material/Pvp/Board/PvpInkLandscape.png";

        /// <summary>按整盘 UV 采样，随棋盘材质进入 pvp_arena。</summary>
        public const string PvpInkBoard = "Assets/GameRes/Material/Pvp/Board/PvpInkBoard.png";

        /// <summary>菜单和对局共用的固定 UV 控件合图，随两个面板进入 ui_pvp。</summary>
        public const string PvpThemeSheet = "Assets/GameRes/UI/Panel/Pvp/PvpTheme.png";

        /// <summary>小屋讲解面板按图名取用的讲稿、场景和讲板，整组只在进入小屋后读取。</summary>
        private const string LectureFolder = "CottageLecture";
        /// <summary>独立于大厅小屋入口和既有表情图集，精简版跟随 Cottage 下载。</summary>
        private const string LectureBundle = "cottage_lecture";
        /// <summary>编辑器导入和图集排除使用同一目录，避免透明讲板被裁边或旋转。</summary>
        private const string LectureRoot = "Assets/GameRes/" + LectureFolder;

        /// <summary>局部重做小屋的纹理与分包标记，随后按当前平台验证映射，不重建其他模式的图集。</summary>
        [RevAutomationAction("game.resources.cottage", Environment = "edit", Keys = new string[0],
            Description = "配置小屋讲解贴图与分包，核对当前平台依赖并生成映射")]
        public static object PrepareCottageLecture(RevAutomationRequest request)
        {
            GameResourceUsage.ValidateAssetLayout();
            GameFontSubsetBuild.ValidateAssetBundleFont();
            int count = ConfigureLectureTextures();
            SetBundleIfChanged(AssetImporter.GetAtPath(LectureRoot), LectureBundle);
            AssetDatabase.SaveAssets();
            string report = ValidateAndGenerate(EditorUserBuildSettings.activeBuildTarget, removeUnusedNames: false);
            return new RevAutomationActions.RevAutomationText($"小屋讲解 {count} 张图，{report}");
        }

        /// <summary>保持讲板的原始像素与透明边，只有不含文字的整幅背景使用块压缩。重复制作跳过未改变的图片。</summary>
        private static int ConfigureLectureTextures()
        {
            if (AssetDatabase.LoadAssetAtPath<TextAsset>(LectureRoot + "/Book.json") == null)
            {
                throw new InvalidOperationException("小屋讲稿未导入：" + LectureRoot + "/Book.json");
            }
            string[] images = AssetDatabase.FindAssets("t:Texture2D", new[] { LectureRoot });
            foreach (string guid in images)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter
                    ?? throw new InvalidOperationException("小屋贴图导入失败：" + path);
                string before = EditorJsonUtility.ToJson(importer);
                bool background = Path.GetFileNameWithoutExtension(path).StartsWith("Bg", StringComparison.Ordinal);
                // RawImage 直接使用纹理坐标。保持非二次幂尺寸，避免讲板细字和互动选框错位。
                importer.textureType = TextureImporterType.Default;
                importer.spriteImportMode = SpriteImportMode.None;
                importer.sRGBTexture = true;
                importer.alphaSource = background ? TextureImporterAlphaSource.None : TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = !background;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Bilinear;
                importer.mipmapEnabled = false;
                importer.isReadable = false;
                importer.maxTextureSize = 2048;
                importer.textureCompression = background ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Uncompressed;
                if (background)
                {
                    // 大幅渐变在电脑使用 BC7，安卓保持原生 RGB 压缩，避免额外常驻透明通道。
                    importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings { name = "Standalone", overridden = true, maxTextureSize = 2048, format = TextureImporterFormat.BC7 });
                    importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings { name = "Android", overridden = true, maxTextureSize = 2048, format = TextureImporterFormat.ETC2_RGB4 });
                }
                if (EditorJsonUtility.ToJson(importer) != before)
                {
                    importer.SaveAndReimport();
                }
            }
            return images.Length;
        }

        /// <summary>全幅 UI、棋子、山水背景和棋盘光照贴图由对应资源包直接收集，保持完整采样坐标。</summary>
        internal static bool IsStandaloneTexture(string path)
        {
            if (path.StartsWith(LectureRoot + "/", StringComparison.Ordinal) ||
                path.StartsWith(GameRewardFoilBuild.Root, StringComparison.Ordinal))
            {
                return true;
            }
            // 按世界坐标采样的光照图需要完整 UV，不能旋转、裁边或合并到 Sprite 图集。
            if (path.StartsWith("Assets/GameRes/Material/Board/Chapter", StringComparison.Ordinal) &&
                path.EndsWith("_Frames.png", StringComparison.Ordinal))
            {
                return true;
            }
            return path.StartsWith("Assets/GameRes/Art/UI/Loading/Kamchatka", StringComparison.Ordinal) ||
                path == PvpInkBoard || path == PvpThemeSheet || path == PvpInkLandscape || path == JingYuPair || path == LoadingPortalBackdrop || path == ChapterSelectBackdrop || path == ChapterSelectMotionMask;
        }

        /// <summary>局部制作使用全量分包配置的同一份无尽背景清单，保留其他模块状态。</summary>
        public static void ConfigureEndlessBackdropAssets()
        {
            var desired = new Dictionary<string, string>();
            CollectEndlessBackdropBundles(desired);
            foreach (var pair in desired)
            {
                SetBundleIfChanged(AssetImporter.GetAtPath(pair.Key), pair.Value);
            }
        }

        /// <summary>将已导入的无尽背景分别归给选阵和局内消费者，覆盖共享 Shader 规则。</summary>
        private static void CollectEndlessBackdropBundles(Dictionary<string, string> desired)
        {
            foreach (string name in EndlessLandNames)
            {
                desired[EndlessLandRoot + name + ".png"] = "endless_arena";
                desired[EndlessLandRoot + name + "Mask.png"] = "endless_arena";
                desired[EndlessLandRoot + name + "Crest.png"] = "endless_arena";
                desired[EndlessLandMaterial(name)] = "endless_arena";
            }
            foreach (string path in EndlessArenaAssets)
            {
                if (AssetImporter.GetAtPath(path) != null)
                {
                    desired[path] = "endless_arena";
                }
            }
            foreach (string path in EndlessPortalAssets)
            {
                if (AssetImporter.GetAtPath(path) != null)
                {
                    desired[path] = "ui_endless";
                }
            }
        }

        /// <summary>麦田复用原材质 GUID，另外两地各用一份绑定了正确图和遮罩的材质。</summary>
        public static string EndlessLandMaterial(string name)
        {
            return name == EndlessLandNames[0] ? EndlessArenaMaterial : "Assets/GameRes/Material/Endless/" + name + "Material.mat";
        }

        /// <summary>为本次选关素材标记分包，再更新两个界面自己的图集。其它资源不参与制作。</summary>
        public static void ConfigureChapterUiAssets()
        {
            foreach (string path in ChapterSelectAssets)
            {
                SetBundleIfChanged(AssetImporter.GetAtPath(path), ChapterSelectBundle);
            }
            GameSpriteAtlasBuild.ConfigureChapterUiAtlases();
        }

        /// <summary>从资源工具入口调用现有编辑器程序集中的 UI 制作配方，保留底层资源程序集的依赖边界。</summary>
        [RevAutomationAction("game.ui.chapter-art", Environment = "edit", Keys = new string[0],
            Description = "装配选关传送门、六章小图及奖励徽章，并配置对应分包图集")]
        public static object PrepareChapterUiArtwork(RevAutomationRequest request)
        {
            Type recipe = Type.GetType("RevGame.Editor.GameChapterUiArtwork, Assembly-CSharp-Editor", true);
            try
            {
                return recipe.GetMethod("Prepare").Invoke(null, null);
            }
            catch (System.Reflection.TargetInvocationException error)
            {
                throw new InvalidOperationException(error.InnerException?.Message ?? error.Message, error);
            }
        }

        /// <summary>按目录继承的分包标记。Data 仅存导表结果，手工配置归 Config/Art，讲稿和讲板归小屋专属包。</summary>
        private static readonly string[,] Groups =
        {
            { "UI/Panel", "ui_chapters_shared" }, { "UI/Item", "ui_items" },
            // 过场只依赖字体/程序星雾；单独分包，不能为显示加载条先拉入所有战斗界面的依赖。
            { "UI/Panel/Loading", "ui_loading" },
            { "UI/Panel/Story", "ui_story" }, { "Config/Story", "config_story" },
            { "UI/Panel/YayaMemories", "ui_yaya_memories" },
            { "UI/Panel/ProjectOpenSource", "ui_project_open_source" },
            { "UI/Panel/Settings", "ui_settings" },
            { "UI/Panel/Diagnostics", "ui_diagnostics" },
            { "UI/Panel/Victory", "ui_victory" },
            { "UI/Panel/Endless", "ui_endless" }, { "Endless", "endless_arena" },
            { "UI/Panel/Pvp", "ui_pvp" }, { "UI/Panel/Pvp/DuelPrep", "ui_pvp_duelprep" },
            // 档案由两个宿主按需打开，单独分包以免入口菜单预载大底图。
            { "UI/Panel/Pvp/DuelReplay", "ui_pvp_duelreplay" },
            { "UI/Panel/Pvp/DuelHud", "ui_pvp_duelhud" }, { "Pvp", "pvp_arena" },
            { "Characters/Yaya", "character_yaya" },
            { "Characters/Yaya/Reaction", "yaya_reaction" }, { "Config/Yaya", "config_yaya" },
            { "Lobby", "lobby_cottage" },
            { LectureFolder, LectureBundle },
            { "Fonts/CJK", "font_cjk" },
            { "Board", "battle_board" }, { "Pieces/Unit", "battle_units" },
            { "Pieces/Boss", "battle_boss" }, { "Config/Art", "config_piece_art" },
            { "Effects/Combat", "battle_feedback" }, { "Data", "data_tables" },
            { "Material/Cards", "material_cards" }, { "Material/UI", "material_ui" },
            { "Material/UI/YayaMemories", "ui_yaya_memories" },
            // 材质集中在 Material 下。模式专属材质继续跟随原来的包和加载寿命。
            { "Material/UI/PvpDuelPrep", "ui_pvp_duelprep" }, { "Material/Pvp/Board", "pvp_arena" },
            { "Material/Endless", "endless_arena" }, { "Material/Lobby", "lobby_cottage" },
            { "Material/Background", "material_background" },
            { "Material/Pieces", "material_pieces" }, { "Material/Combat", "material_combat" },
            { "Audio/Bgm", "audio_bgm" }, { "Audio/Sfx", "audio_sfx" }, { "Audio/Sfx/Pvp", "audio_pvp" },
            { "Audio/Sfx/Helper", "audio_helper" }, { "Audio/Sfx/Boss/Common", "audio_boss_common" },
            { "Audio/Sfx/Boss/Chapter01", "audio_boss_chapter01" }, { "Audio/Sfx/Boss/Chapter02", "audio_boss_chapter02" },
            { "Audio/Sfx/Boss/Chapter03", "audio_boss_chapter03" }, { "Audio/Sfx/Boss/Chapter04", "audio_boss_chapter04" },
            { "Audio/Sfx/Boss/Chapter05", "audio_boss_chapter05" }, { "Audio/Sfx/Boss/Chapter06", "audio_boss_chapter06" },
            // 无尽模式专用的割草打击音效（Kenney CC0），只在无尽里加载，不拖进六章的公共音效包。
            { "Audio/Sfx/Endless", "audio_endless" }
        };

        /// <summary>幂等标记并用框架生成ResMap、路径和音效目录常量；有漏标/重名/非法名就中止，不掩盖错误。</summary>
        public static string Configure()
        {
            if (EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("请退出Play再更改分包");
            }
            GameResourceUsage.ValidateAssetLayout();
            // 资源制作约定随正式构建执行，防止旧导入菜单或重建预制体再次带回未压缩背景/旧字体。
            GameResourceCompressionBuild.Configure();
            ConfigureLectureTextures();
            // 今天新增的数据场装配挂在既有构建总入口，确保菜单/自动化/重新构建都得到相同绑定和导入规则。
            GameBackgroundFieldBuild.Configure();
            GameLobbyArtBuild.Configure();
            // 文案或配置变化后必须先重新制作字库；不能继续使用旧子集发布缺字版本。
            GameFontSubsetBuild.Validate();
            ABBuildConfig config = ABBuildConfig.Instance;
            config.resRoot = "Assets/GameRes";
            config.markMode = ABMarkMode.ScanExisting;
            config.checkUnmarkedAssets = true;
            // Art/Atlases是素材库，不再要求每个闲置文件都进包。ScanExisting仍会收集其中明确打标的使用中资产；
            // 此排除只免除素材库的“无标记即报错”，不能代替下面GameResourceUsage的逐张引用/图集闭包校验。
            foreach (string folder in new[] { "Art", "Atlases", GameResourceUsage.DuelSceneMaterials, GameResourceUsage.DuelSceneEffects })
            {
                if (!config.excludeFolders.Contains(folder))
                {
                    config.excludeFolders.Add(folder);
                }
            }
            EditorUtility.SetDirty(config);
            // 先计算最终标记再一次写入，避免旧流程先清空再恢复数百个meta，减少重复保存与资源重导入。
            // 不变的资产完全不写；Art/Atlases由下方唯一归属配置负责增删，不经历临时空包名。
            var desired = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string guid in AssetDatabase.FindAssets("", new[] { config.resRoot }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                AssetImporter importer = AssetImporter.GetAtPath(path);

                if (importer != null && !path.StartsWith("Assets/GameRes/Art/", StringComparison.Ordinal)
                    && !path.StartsWith("Assets/GameRes/Atlases/", StringComparison.Ordinal))
                {
                    desired[path] = string.Empty;
                }
            }
            for (int i = 0; i < Groups.GetLength(0); i++)
            {
                string path = config.resRoot + "/" + Groups[i, 0];
                AssetImporter importer = AssetImporter.GetAtPath(path);

                if (importer == null)
                {
                    throw new InvalidOperationException("分包目录不存在：" + path);
                }
                desired[path] = Groups[i, 1];
            }
            GameGalResourceBuild.Configure(desired, config.resRoot);
            // 大型角色序列帧随单独的表现预制体交付，棋盘打开时无需加载。
            desired[DuelDelivery.Prefab] = DuelDelivery.Bundle;
            foreach (var table in DuelDelivery.OptionalTables())
            {
                desired[table.Key] = table.Value;
            }
            // 六章出场、退场和施法都引用同一份逐帧表面数据，重算包标记时保留其独立归属。
            desired[GameBossShowcaseBuild.MaskPath] = GameBossShowcaseBuild.MaskBundle;
            desired[GameBossShowcaseBuild.FieldPath] = GameBossShowcaseBuild.MaskBundle;
            // 每章回忆原画与纹理形成独立包，书页和材质在公共规则之后单独分组。
            for (int chapter = 1; chapter <= 6; chapter++)
            {
                string suffix = chapter.ToString("D2");
                desired["Assets/GameRes/YayaMemories/Chapter" + suffix] = "yaya_memories_chapter" + suffix;
            }
            // 章节大图由背景 Shader 独立采样、逐章加载，不进常驻 SpriteAtlas，也不共包拖入其它章节。
            const string chapterRoot = "Assets/GameRes/ChapterBackground";

            if (AssetDatabase.IsValidFolder(chapterRoot))
            {
                foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { chapterRoot }))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    // 第一章迁入同一目录后仍由 SpriteAtlas 管理，其余五章的材质+Default纹理逐章同包。
                    var textureImporter = AssetImporter.GetAtPath(path) as UnityEditor.TextureImporter;

                    if (textureImporter == null || textureImporter.textureType == UnityEditor.TextureImporterType.Sprite)
                    {
                        continue;
                    }
                    // 噪声/冰胞场是背景内部数据，不能按其文件名创建额外场景背景或独立全局包。
                    // 按用途显式归第四/第五章背景包；不能套“文件名→独立背景”的一般规则，否则会创建不存在的噪声背景材质。
                    // 随对应章资源加载，而不是放入全局包或所有Sprite图集。
                    if (path.EndsWith("Chapter04_SwampNoise.png", StringComparison.Ordinal))
                    {
                        desired[path] = "background_chapter04_swamp";
                        continue;
                    }
                    if (path.EndsWith("Chapter05_IceField.png", StringComparison.Ordinal))
                    {
                        desired[path] = "background_chapter05_ice";
                        continue;
                    }
                    if (path.EndsWith("/EndlessTemple.png", StringComparison.Ordinal))
                    {
                        // 围棋保留神殿原画，继续沿用已有逻辑地址和包。
                        desired[path] = "background_temple_shared";
                        continue;
                    }
                    string artName = Path.GetFileNameWithoutExtension(path);
                    const string motionSuffix = RevGame.View.ChapterBackgroundMotionBake.Suffix;
                    if (artName.EndsWith(motionSuffix, StringComparison.Ordinal))
                    {
                        // 只给图集分配同章包。它由原材质引用，不另生成背景入口。
                        string sourceName = artName.Substring(0, artName.Length - motionSuffix.Length);
                        desired[path] = sourceName == RevGame.View.ChapterBackgroundMotionBake.TutorialArtwork
                            ? "background_chapter01_tutorial" : "background_" + sourceName.ToLowerInvariant();
                        continue;
                    }
                    string bundle = "background_" + artName.ToLowerInvariant();
                    desired[path] = bundle;
                    string materialPath = "Assets/GameRes/Material/Background/" + artName + "_Material.mat";
                    AssetImporter materialImporter = AssetImporter.GetAtPath(materialPath);

                    if (materialImporter == null)
                    {
                        throw new InvalidOperationException("章节图片缺少对应的独立材质：" + path);
                    }
                    desired[materialPath] = bundle;
                }
            }

            // 无尽 BGM 一首一个包：这样才能做到“快播完才加载下一首、切完就卸载上一首”。
            // 如果打进同一个包，加载任意一首都会把三首一起装进内存，轮播就失去了意义。
            foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/GameRes/Audio/Bgm/Endless" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                desired[path] = "audio_bgm_endless_" + Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            }
            // 大厅独立于六章战斗UI；跨章节共享面板只保留一份，专属面板按章独立归包。
            desired["Assets/GameRes/UI/Panel/HomePanel.prefab"] = "ui_lobby";
            for (int chapter = 1; chapter <= 6; chapter++)
            {
                string folder = "Assets/GameRes/UI/Panel/Chapter" + chapter.ToString("D2");
                if (AssetDatabase.IsValidFolder(folder))
                {
                    desired[folder] = "ui_chapter" + chapter.ToString("D2");
                }
            }
            // Shader仍按用户要求放在GameShader，而不是复制到每个材质目录。
            // 显式归入共享包后，依赖它的材质/预制体只引用一份编译结果，避免Shader再次隐式重复。
            foreach (string guid in AssetDatabase.FindAssets("t:Shader", new[] { "Assets/GameShader" }))
            {
                desired[AssetDatabase.GUIDToAssetPath(guid)] = "shared_shaders";
            }
            // 专属规则必须最后写入，否则公共 Shader 默认值会把它们带回首包。
            AssignOptionalBundles(desired);
            // 第一章结束即需离线选奖，材质和着色器跟随面板，避免把纹理带入其他模块。
            desired[GameRewardFoilBuild.ShaderPath] = GameRewardFoilBuild.Bundle;
            desired[GameRewardFoilBuild.MaterialPath] = GameRewardFoilBuild.Bundle;
            // 选关专用 Shader 在共享规则之后覆盖标记，原画和遮罩也只随选关面板加载。
            foreach (string path in ChapterSelectAssets)
            {
                desired[path] = ChapterSelectBundle;
            }
            CollectEndlessBackdropBundles(desired);
            // 专用材质、Shader 和原画与加载页同包，冷启动不必先拉入整个公共材质或图集。
            desired["Assets/GameShader/UI/LoadingPortalEffect.shader"] = "ui_loading";
            desired["Assets/GameRes/Material/UI/LoadingPortal.mat"] = "ui_loading";
            foreach (string layer in LoadingLayers)
            {
                desired["Assets/GameRes/Art/UI/Loading/Kamchatka" + layer + ".png"] = "ui_loading";
            }
            if (AssetImporter.GetAtPath(LoadingPortalBackdrop) != null)
            {
                string[] loadingDependencies = AssetDatabase.GetDependencies("Assets/GameRes/UI/Panel/Loading/LoadingPanel.prefab", false);
                desired[LoadingPortalBackdrop] = Array.IndexOf(loadingDependencies, LoadingPortalBackdrop) >= 0 ? "ui_loading" : string.Empty;
            }
            // 每章的图/材质/Shader归同一个包。UI使用的ArcaneBackdrop保留在公共Shader包，
            // 第一章改用Chapter01_Tutorial，避免大厅因共享Shader把第一章包作为依赖带入。
            string[] chapterShaders = { "Chapter01_Tutorial", "Chapter02_Village", "Chapter03_Lake", "Chapter04_Swamp", "Chapter05_Ice", "Chapter06_Temple" };
            for (int i = 0; i < chapterShaders.Length; i++)
            {
                string bundle = "background_" + chapterShaders[i].ToLowerInvariant();
                string shaderPath = "Assets/GameShader/Background/" + chapterShaders[i] + "_Shader.shader";
                string materialName = i == 0 ? "ArcaneScene" : chapterShaders[i] + "_Material";
                string materialPath = "Assets/GameRes/Material/Background/" + materialName + ".mat";
                foreach (string path in new[] { shaderPath, materialPath })
                {
                    AssetImporter importer = AssetImporter.GetAtPath(path);

                    if (importer == null)
                    {
                        throw new InvalidOperationException("章节独立资源缺失：" + path);
                    }
                    desired[path] = bundle;
                }
            }
            // 棋盘常驻材质与专属Shader随同章背景打包；预制体只在运行时借当前章，不硬引用六章。
            for (int i = 0; i < chapterShaders.Length; i++)
            {
                string name = chapterShaders[i];
                string bundle = "background_" + name.ToLowerInvariant();
                desired["Assets/GameShader/Board/" + name + "_SurfaceShader.shader"] = bundle;
                desired["Assets/GameRes/Material/Board/" + name + "_Surface.mat"] = bundle;
                // 光照数据与本章材质同包，不进入通用 Sprite 图集。
                desired["Assets/GameRes/Material/Board/" + name + "_Frames.png"] = bundle;
            }
            desired["Assets/GameRes/Material/Board/PlacementMagic.mat"] = "material_board";
            // 棋盘深度材质按正式路径取得，Shader 沿已有 GameShader 规则归到共享 Shader 包。
            desired["Assets/GameRes/Material/Board/BackgroundDepthMask.mat"] = "material_board";
            // 章间纸片由场景临时借用，和棋盘遮挡共用已有包，避免把相邻两章的原画互相引入。
            desired["Assets/GameRes/Material/Board/ChapterPassage.mat"] = "material_board";
            // 长BGM逐曲独立分包：选择一章不会把其它歌曲一起装进内存。原MP3保留，由Unity只转码一次。
            desired["Assets/GameRes/Pieces/Helper"] = "battle_helper";
            desired["Assets/GameRes/Effects/Helper"] = "battle_helper_fx";
            desired["Assets/GameRes/HelperTextures"] = "battle_helper_fx";
            desired["Assets/GameRes/Material/Helper/HelperBlueBeam.mat"] = "battle_helper_fx";
            desired["Assets/GameShader/Helper/HelperBlueBeam_Shader.shader"] = "battle_helper_fx";
            desired["Assets/GameRes/Material/Helper/HelperGoldReflect.mat"] = "battle_helper";
            desired["Assets/GameShader/Helper/HelperGoldReflect_Shader.shader"] = "battle_helper";
            desired["Assets/GameRes/Material/Helper/HelperRune.mat"] = "battle_helper_fx";
            desired["Assets/GameShader/Helper/HelperRune_Shader.shader"] = "battle_helper_fx";
            desired["Assets/GameRes/Material/Helper/HelperBeamImpact.mat"] = "battle_helper_fx";
            desired["Assets/GameRes/Material/Helper/HelperStorm.mat"] = "battle_helper_fx";
            desired["Assets/GameShader/Helper/HelperStorm_Shader.shader"] = "battle_helper_fx";
            desired["Assets/GameShader/Helper/HelperBeamImpact_Shader.shader"] = "battle_helper_fx";
            // 治疗线与蘑菇云是共享短效，单独归帮手特效包，不把六章背景一起拉入内存。
            foreach (string effect in new[] { "HelperHealingBeam", "HelperHealingImpact", "HelperMushroomImpact" })
            {
                desired["Assets/GameRes/Material/Helper/" + effect + ".mat"] = "battle_helper_fx";
                desired["Assets/GameShader/Helper/" + effect + "_Shader.shader"] = "battle_helper_fx";
            }
            for (int i = 0; i < chapterShaders.Length; i++)
            {
                string name = "HelperChapter" + (i + 1).ToString("00");
                string bundle = "background_" + chapterShaders[i].ToLowerInvariant();
                desired["Assets/GameRes/Material/Helper/" + name + ".mat"] = bundle;
                desired["Assets/GameShader/Helper/" + name + "_Shader.shader"] = bundle;
            }
            GameChapterAudioBuild.Configure(desired);
            // 全部使用中的音效/BGM沿统一用途规则；后续新增文件在正式构建自动获得平台压缩覆盖。
            GameAudioCompressionBuild.ConfigureAll();
            // 每章Boss配置只引用该章8帧，配置和图集同包；普通棋子预制体不能引用六章配置。
            for (int chapter = 1; chapter <= 6; chapter++)
            {
                desired["Assets/GameRes/Config/Boss/BossChapter" + chapter.ToString("D2") + ".asset"]
                    = "atlas_bosschapter" + chapter.ToString("D2") + "frames";
                // 死亡Shader与身体/光晕材质随本章Boss同包，避免一场Boss把六章特效全加载。
                string[] deathNames = { "Chapter01_Stardust", "Chapter02_Sunlight", "Chapter03_Water", "Chapter04_Swamp", "Chapter05_Ice", "Chapter06_Cross" };
                string deathName = deathNames[chapter - 1];
                string bossBundle = "atlas_bosschapter" + chapter.ToString("D2") + "frames";
                desired["Assets/GameShader/BossDeath/" + deathName + ".shader"] = bossBundle;
                desired["Assets/GameRes/Material/BossDeath/" + deathName + "_Body.mat"] = bossBundle;
                desired["Assets/GameRes/Material/BossDeath/" + deathName + "_Aura.mat"] = bossBundle;
            }
            foreach (var pair in desired)
            {
                SetBundleIfChanged(AssetImporter.GetAtPath(pair.Key), pair.Value);
            }
            // 图集必须在目录默认打标之后执行：源图和图集归同一个包，不能被粗目录标记覆盖。
            GameSpriteAtlasBuild.Configure();
            GameStoryPortraitBuild.Configure();
            return ValidateAndGenerate(BuildTarget.Android, removeUnusedNames: true);
        }

        /// <summary>检查实际图集归属、资源标记、目标 Shader 与依赖，再生成运行时映射和路径常量。</summary>
        internal static string ValidateAndGenerate(BuildTarget target, bool removeUnusedNames)
        {
            string atlasReport = GameSpriteAtlasBuild.Validate();
            string usageReport = GameResourceUsage.Validate();
            if (removeUnusedNames)
            {
                AssetDatabase.RemoveUnusedAssetBundleNames();
                AssetDatabase.SaveAssets();
            }
            ABCollectResult collect = ABCollector.Collect();
            ABValidateResult validation = ABValidator.Validate(collect);
            ABValidator.ValidateAndroidShaders(collect, validation, target);

            if (!validation.CanBuild)
            {
                throw new InvalidOperationException(string.Join("\n", validation.errors));
            }
            ABDependencyReport dependencies = ABDependencyAnalyzer.AnalyzeFromDatabase(collect);

            if (dependencies.HasIssue)
            {
                throw new InvalidOperationException("分包依赖门禁：隐式重复" + dependencies.sharedAssets.Count + "，循环依赖" + dependencies.circularBundles.Count);
            }
            int count = ABManifestWriter.WriteResMap(collect);
            ABResPathGenerator.Generate();
            ABSoundPathGenerator.Generate();
            AssetDatabase.SaveAssets();
            return count + "条映射，" + validation.bundleCount + "个包，" + atlasReport + "；" + usageReport + "；隐式重复/循环/漏标/重名或目标 Shader 错误均0条";
        }
        /// <summary>项目侧幂等打标；不改框架，不关闭漏标/重复依赖校验。</summary>
        internal static void SetBundleIfChanged(AssetImporter importer, string bundle)
        {
            if (importer.assetBundleName != bundle || !string.IsNullOrEmpty(importer.assetBundleVariant))
            {
                importer.SetAssetBundleNameAndVariant(bundle, string.Empty);
            }
        }

        /// <summary>实际构建二进制并记录清单。供MCP调用，不调用会退出Unity的CI入口。</summary>
        public static string Build(BuildTarget target)
        {
            Configure();
            return BuildPrepared(target);
        }

        /// <summary>使用已校验的资源归属构建目标 AB，复核章节依赖、音频预算并写出文件摘要。</summary>
        private static string BuildPrepared(BuildTarget target)
        {
            ABBuildResult built = ABBuilderCore.Build(target);

            if (!built.success)
            {
                throw new InvalidOperationException("AB构建失败：" + target);
            }
            ValidateChapterBundleClosure(built.manifest.raw);
            PruneObsoleteBundles(built);
            string audioReport = GameAudioCompressionBuild.ValidateBundleBudget(Path.GetFullPath(built.outputDir), target);
            ABManifestWriter.WriteBuildManifest(built);
            return target + "：" + built.manifest.allBundles.Length + "个包；六章背景包依赖为0，其它包不引用背景包；" + audioReport + " → " + Path.GetFullPath(built.outputDir);
        }

        /// <summary>供 GameCI 在独立检出中用已提交的资源和导入设置补建一个平台，并沿 RevAB 发布入口生成可入库的成品。</summary>
        public static void BuildForCi()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            int flag = Array.IndexOf(arguments, "-revGameAbTarget");
            BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
            if (!Application.isBatchMode || EditorUtility.scriptCompilationFailed || flag < 0 || flag + 1 >= arguments.Length
                || arguments[flag + 1] != target.ToString()
                || (target != BuildTarget.StandaloneWindows64 && target != BuildTarget.Android && target != BuildTarget.WebGL))
            {
                throw new InvalidOperationException("云端 AB 需要已完成编译、且与请求一致的 Windows、Android 或 WebGL 编辑器目标。");
            }
            if (ABBuildConfig.Instance.markMode != ABMarkMode.ScanExisting)
            {
                throw new InvalidOperationException("云端 AB 使用已入库的项目分包标记，请先提交 RevGame 的资源配置。");
            }

            // 使用提交中的资源制作结果。平台构建共享映射、章节依赖及音频预算检查。
            GameResourceUsage.ValidateAssetLayout();
            Debug.Log(GameFontSubsetBuild.ValidateAssetBundleFont());
            Debug.Log(ValidateAndGenerate(target, removeUnusedNames: false));
            Debug.Log(BuildPrepared(target));
            RevAutomationActions.Execute(new RevAutomationRequest
            {
                action = "ab.check-map",
                payloadJson = "{\"target\":\"" + target + "\"}"
            });

            // 框架负责清单校验、增量复制与回滚，完成导入后宿主再核对配对的 .meta。
            Debug.Log(ABBuilderCore.PublishToAssets(target).ToString());
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }
        /// <summary>查真正构建出来的Manifest，而非仅看编辑器标记，防止图集/材质隐式把其它章节一起带入。</summary>
        private static void ValidateChapterBundleClosure(AssetBundleManifest manifest)
        {
            string[] chapterBundles = { "background_chapter01_tutorial", "background_chapter02_village", "background_chapter03_lake", "background_chapter04_swamp", "background_chapter05_ice", "background_chapter06_temple" };
            var expected = new HashSet<string>(chapterBundles, StringComparer.Ordinal);
            int chapters = 0;
            foreach (string bundle in manifest.GetAllAssetBundles())
            {
                string[] dependencies = manifest.GetAllDependencies(bundle);

                if (expected.Contains(bundle))
                {
                    chapters++;

                    if (dependencies.Length != 0)
                    {
                        throw new InvalidOperationException("章节包必须自包含：" + bundle + " → " + string.Join(",", dependencies));
                    }
                }

                else
                {
                    foreach (string dependency in dependencies)
                    {
                        if (expected.Contains(dependency))
                        {
                            throw new InvalidOperationException("非章节资源包不应依赖背景：" + bundle + " → " + dependency);
                        }
                    }
                }
            }
            if (chapters != chapterBundles.Length)
            {
                throw new InvalidOperationException("实际构建未包含全部六个章节背景包");
            }
        }

        /// <summary>
        /// 增量构建不会自动删除已改名的旧包。若直接复制整个目录，旧散图包仍占安装空间。
        /// 这里只清理“输出目录内、有同名.manifest、但不在本次主清单”的文件对；不递归删除目录。
        /// </summary>
        private static void PruneObsoleteBundles(ABBuildResult built)
        {
            string output = Path.GetFullPath(built.outputDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string allowed = Path.GetFullPath("AssetBundles") + Path.DirectorySeparatorChar;

            if (!output.StartsWith(allowed, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("旧包清理只允许项目AssetBundles平台子目录：" + output);
            }
            var keep = new HashSet<string>(built.manifest.allBundles, StringComparer.OrdinalIgnoreCase);
            keep.Add(Path.GetFileName(output)); // PC/Android主Manifest不是普通业务包，必须保留。
            foreach (string candidate in Directory.GetFiles(output))
            {
                string name = Path.GetFileName(candidate);

                if (Path.HasExtension(name) || keep.Contains(name) || !File.Exists(candidate + ".manifest"))
                {
                    continue;
                }
                // candidate来自已验证目录的非递归枚举，不能带外部用户路径；仅删除可再生成的旧二进制和清单。
                File.Delete(candidate);
                File.Delete(candidate + ".manifest");
            }
        }
        /// <summary>构建并使用框架工具发布到允许入库的StreamingAssets；外部AssetBundles仍是可再生成产物。</summary>
        public static string BuildAndCopy(BuildTarget target)
        {
            string result = Build(target);
            return result + PublishBuilt(target);
        }
        /// <summary>按框架构建清单仅发布变化文件。构建与发布分开，发布失败后可直接重试。</summary>
        public static string PublishBuilt(BuildTarget target)
        {
            string output = ABBuildSetting.GetOutputDir(target);
            ABPublishResult result = ABBuilderCore.PublishToAssets(output);
            return "；" + result;
        }
    }
}
