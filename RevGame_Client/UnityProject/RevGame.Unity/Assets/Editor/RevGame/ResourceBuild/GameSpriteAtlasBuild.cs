// 项目图集入口：编辑器只负责归组/校验，真正AB构建仍交给Revolution。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RevGame.Core;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;

namespace RevGame.Editor
{
    /// <summary>
    /// 把AB可达的图片和场景背景统一纳入SpriteAtlas。
    /// 图集是“共用一张GPU贴图”的布局，不是把PNG文件简单放到同一个AB文件里。
    /// 源图和所属图集归同一个包，预制体/配置只引用它，避免多个包各带一份源图。
    /// </summary>
    public static class GameSpriteAtlasBuild
    {
        /// <summary>图集资产存放位置；运行时通过生成的RevResPath.Atlases加载，不能使用此编辑器路径。</summary>
        private const string AtlasRoot = "Assets/GameRes/Atlases";
        /// <summary>保持旧编辑器配方仍能找到已迁移资源；移动必须由AssetDatabase完成以保留GUID。</summary>
        private const string MigrationFile = "Assets/Editor/RevGame/SpriteMigration.tsv";

        /// <summary>
        /// 收集真实依赖、迁移旧散图、创建分组图集并打标。重复执行不会创建第二份资源。
        /// 在GameResourceBuild计算并应用目录标记后调用；不能在Play里改资源布局。
        /// </summary>
        public static void Configure()
        {
            if (EditorApplication.isPlaying)
            {
                throw new InvalidOperationException("图集配置必须退出Play");
            }
            EnsureFolder(AtlasRoot);
            // 工程使用Unity 2022的Sprite Atlas V2；必须保存.spriteatlasv2源资产并让Importer烘焙。
            // 仅CreateAsset(new SpriteAtlas)会得到V1原生对象，不能把空的打包数据当作V2图集交付。
            EditorSettings.spritePackerMode = SpritePackerMode.SpriteAtlasV2;
            var groups = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (string original in CollectTextures())
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(original);

                if (importer.textureType != TextureImporterType.Sprite)
                {
                    // 法线图/LUT/字体运行时生成的纹理不能冒充Sprite打包。新增这类资产须单独评审用途。
                    throw new InvalidOperationException("AB图片不是Sprite，需明确采样方式后再接入：" + original);
                }
                string path = MigrateLegacyTexture(original);
                importer = (TextureImporter)AssetImporter.GetAtPath(path);

                // GPU负责采样，C#不读像素；关Read/Write避免CPU常驻副本，2D固定视图不用mipmap链。
                if (importer.isReadable || importer.mipmapEnabled)
                {
                    importer.isReadable = false;
                    importer.mipmapEnabled = false;
                    importer.SaveAndReimport();
                }
                string group = GroupFor(path);
                List<string> paths;

                if (!groups.TryGetValue(group, out paths))
                {
                    paths = new List<string>();
                    groups.Add(group, paths);
                }
                paths.Add(path);
            }
            // 先批量调整源图导入规格，再烘焙图集。逐张重导会反复压缩同一图集页。
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var pair in groups.Where(pair => YayaPortraitGroups.IsPortraitAtlas(pair.Key)))
                {
                    foreach (string path in pair.Value)
                    {
                        ConfigureExpressionSource((TextureImporter)AssetImporter.GetAtPath(path));
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            foreach (var pair in groups)
            {
                ConfigureAtlas(pair.Key, pair.Value);
            }
            // 旧的备用图集保留文件供以后复用，但不能保留包标记或Include In Build，否则仍可能增加包体。
            // 这里也支持单独调用Configure，不依赖外层恰好已经清过标记。
            var included = new HashSet<string>(groups.Keys, StringComparer.Ordinal);
            var assignedSources = new HashSet<string>(groups.Values.SelectMany(paths => paths), StringComparer.Ordinal);
            foreach (string guid in AssetDatabase.FindAssets("t:SpriteAtlas", new[] { AtlasRoot }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);

                if (included.Contains(Path.GetFileNameWithoutExtension(path)))
                {
                    continue;
                }
                // 备用素材转为在用后，必须从旧备用图集移除：即使旧图集不进包，重复归属也会令Unity绑定和审计不确定。
                // 只移除已经分到新图集的源图，其余备用素材及GUID继续保留。
                var oldAtlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path);
                string[] oldSources = oldAtlas.GetPackables().Select(AssetDatabase.GetAssetPath).ToArray();
                string[] remaining = oldSources.Where(source => !assignedSources.Contains(source)).ToArray();

                if (remaining.Length != oldSources.Length)
                {
                    ConfigureAtlas(Path.GetFileNameWithoutExtension(path), remaining.ToList());
                }
                var importer = (SpriteAtlasImporter)AssetImporter.GetAtPath(path);
                GameResourceBuild.SetBundleIfChanged(importer, string.Empty);

                if (importer.includeInBuild)
                {
                    importer.includeInBuild = false;
                    importer.SaveAndReimport();
                }
            }
            // 图集归属变化后剔除闲置源图旧标记，不能因跳过“全量清空”而把无引用图片继续带进包。
            var usedSources = new HashSet<string>(groups.Values.SelectMany(paths => paths), StringComparer.Ordinal);
            foreach (string guid in AssetDatabase.FindAssets("", new[] { "Assets/GameRes/Art" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);

                // 全幅背景及数据遮罩由面板分包配方管理，图集只清理普通闲置源图的标记。
                if (!GameResourceBuild.IsStandaloneTexture(path) && !usedSources.Contains(path))
                {
                    GameResourceBuild.SetBundleIfChanged(AssetImporter.GetAtPath(path), string.Empty);
                }
            }
            WriteCatalog(groups.Keys);
            AssetDatabase.SaveAssets();
        }
        /// <summary>生成白名单与场景预热名单。运行时不扫目录，不相信任意atlasRequested标签。</summary>
        private static void WriteCatalog(IEnumerable<string> names)
        {
            string[] all = names.ToArray();
            string quoted = string.Join(", ", all.Select(n => "\"" + n + "\""));
            string scenes = string.Join(", ", all.Where(n => n.StartsWith("SceneBackdrop_", StringComparison.Ordinal)).Select(n => "\"" + n + "\""));
            string source = "// 自动生成：GameSpriteAtlasBuild。只改图集归组规则，不手改此清单。\nnamespace RevGame.Generated\n{\n    public static class GameSpriteAtlases\n    {\n        /// <summary>打包允许加载的图集标签，与文件名一一对应。</summary>\n        public static readonly string[] Names = { " + quoted + " };\n        /// <summary>场景背景可能早于Awake请求绑定，因此启动时主动预热。</summary>\n        public static readonly string[] SceneNames = { " + scenes + " };\n    }\n}\n";
            const string path = "Assets/GameScripts/Generated/GameSpriteAtlases.cs";

            if (!File.Exists(path) || File.ReadAllText(path) != source)
            {
                File.WriteAllText(path, source);
            }
        }

        /// <summary>只收业务入口可达的图片；图集和图片自身不作为入口，避免备用素材永久被打回来。</summary>
        public static string[] CollectTextures()
        {
            return GameResourceUsage.Scan().Dependencies
                // 章节背景是独立 GPU 纹理（显式 _ChapterTex 采样），按需租约，不纳入 Sprite 图集预热。
                // 第一章也归档进 ChapterBackground，但仍是 Sprite，必须保留图集；其余五章是独立采样的 Default 纹理。
                .Where(p => AssetImporter.GetAtPath(p) is TextureImporter importer
                    // 决斗场景直接持有序列帧与全 UV 擂台图，由决斗表现预制体隐式打包；引用边界由 GameResourceUsage.Validate 检查。
                    && !GameResourceUsage.IsDuelSceneArt(p)
                    // 激光是LineRenderer非Sprite采样纹理，保持完整0～1UV；禁止误归Sprite图集。
                    && !p.StartsWith("Assets/GameRes/HelperTextures/", StringComparison.Ordinal)
                    // 大厅小屋原画和RGB遮罩由专用Shader采样完整UV，非Sprite，随lobby_cottage独立包交付。
                    && !p.StartsWith("Assets/GameRes/Lobby/", StringComparison.Ordinal)
                    // 加载、选关与棋盘的全幅图由专用材质采样，保持独立纹理及原有的面板包。
                    && !GameResourceBuild.IsStandaloneTexture(p)
                    // 主将材质按八列六行的完整坐标读取逐帧表面数据；只将普通 Sprite 编入图集。
                    && p != GameBossShowcaseBuild.MaskPath
                    && p != GameBossShowcaseBuild.FieldPath
                    // 收藏的各层与书本纸面以全画幅UV采样，由独立包加载。
                    && !p.StartsWith("Assets/GameRes/YayaMemories/", StringComparison.Ordinal)
                    && !p.StartsWith("Assets/GameRes/UI/Panel/YayaMemories/Book/", StringComparison.Ordinal)
                    // 无尽剑气刃贴图由SwordAura Shader旋转采样，同样需要完整0～1UV；随endless_arena目录包加载，不进图集。
                    && !p.StartsWith("Assets/GameRes/Endless/Textures/", StringComparison.Ordinal)
                    // 无尽原画、位置遮罩和循环光场由局内 Shader 直接寻址，不能再次打进 Sprite Atlas。
                    && !p.StartsWith("Assets/GameRes/Endless/Backdrop/", StringComparison.Ordinal)
                    && (!p.StartsWith("Assets/GameRes/ChapterBackground/", StringComparison.Ordinal) || importer.textureType == TextureImporterType.Sprite))
                .Distinct().OrderBy(p => p, StringComparer.Ordinal).ToArray();
        }

        /// <summary>新增入口底图和返回键沿用已有的公共图集，不改变大厅的预热列表。</summary>
        internal static void ConfigurePvpEntryAtlas()
        {
            RefreshUsedAtlas("UIBattle");
            RefreshUsedAtlas("PvpMenu");
            WriteCatalog(RevGame.Generated.GameSpriteAtlases.Names.Concat(new[] { "PvpMenu" })
                .Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal));
        }

        /// <summary>回放从菜单和决斗结算按需打开，四张图只进入档案图集。</summary>
        internal static void ConfigureReplayAtlas()
        {
            RefreshUsedAtlas("DuelReplay");
            AssetDatabase.SaveAssets();
        }

        /// <summary>单独制作决斗 HUD 时只重装它使用的图集，其他进行中的资源组仍由各自配方负责。</summary>
        public static void ConfigureDuelHudAtlas()
        {
            const string name = "DuelHud";
            ConfigureAtlas(name, CollectTextures().Where(path => GroupFor(path) == name).ToList());
            AssetDatabase.SaveAssets();
        }

        /// <summary>仅重装选角与载入共用图集，让新增的圆章、进度槽和标题装饰沿用原包。</summary>
        public static void ConfigureDuelPrepAtlas()
        {
            RefreshUsedAtlas("DuelPrep");
            AssetDatabase.SaveAssets();
        }

        /// <summary>选阵卡换图时只更新无尽菜单，棋子和木牌继续由原图集提供。</summary>
        internal static void ConfigureEndlessMenuAtlas()
        {
            RefreshUsedAtlas("EndlessMenu");
        }

        /// <summary>同步设置页与胜率条的图集，移除已由新输入框取代的独立鲸鱼图标。</summary>
        internal static void ConfigureAgentAtlases()
        {
            ConfigurePvpEntryAtlas();
            RefreshUsedAtlas("PvpAgent");
        }

        /// <summary>按实际使用情况重建指定图集，只清理没有其他消费者的旧资源标记。</summary>
        internal static void RefreshUsedAtlas(string name)
        {
            string[] used = CollectTextures();
            var members = used.Where(path => GroupFor(path) == name).ToList();
            // 从旧图集中取出已经没有消费者的图片，保留转入其他分组的在用图片。
            var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(AtlasRoot + "/" + name + ".spriteatlasv2");
            string[] retired = atlas == null ? Array.Empty<string>() : atlas.GetPackables()
                .Where(asset => asset != null).Select(AssetDatabase.GetAssetPath).Except(used).ToArray();
            ConfigureAtlas(name, members);
            foreach (string path in retired)
            {
                GameResourceBuild.SetBundleIfChanged(AssetImporter.GetAtPath(path), string.Empty);
            }
        }

        /// <summary>重装选关与奖励的新图集。局部制作只更新这两组与它们的目录登记。</summary>
        internal static void ConfigureChapterUiAtlases()
        {
            string[] groups = { "UIChapterReward", "UIChapterSelect" };
            string[] sources = CollectTextures();
            foreach (string group in groups)
            {
                ConfigureAtlas(group, sources.Where(path => GroupFor(path) == group).ToList());
            }
            WriteCatalog(RevGame.Generated.GameSpriteAtlases.Names.Concat(groups)
                .Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal));
            AssetDatabase.SaveAssets();
        }
        /// <summary>归组即生命周期边界。大背景独占图集，避免打开一个小按钮却加载整幅背景。</summary>
        private static string GroupFor(string path)
        {
            // 续篇控件、常驻角色和当章互动各自归包，打开设置或大厅时不拖入整章大图。
            // 旧通用名不代表实际共享，按现有面板的首个消费者拆出独占图。
            if (path == "Assets/GameRes/Art/UI/InkCommonStatus.png")
            {
                return "PvpMenu";
            }
            if (path == "Assets/GameRes/Art/UI/UI_Setting_Background.png")
            {
                return "EndlessMenu";
            }
            if (path == "Assets/GameRes/Art/UI/UI_ChooseLevel_btnSetting.png" || path.Contains("/Art/UI/Gal/"))
            {
                return "UIGalCottage";
            }
            if (path.Contains("/Art/Gal/Portraits/"))
            {
                return "GalCottagePortraits";
            }
            if (path.Contains("/Art/Gal/Interactions/"))
            {
                return "GalCottage" + Path.GetFileName(Path.GetDirectoryName(path));
            }
            // PVP供应商标识只随PVP面板使用，不能因为一个小Logo扩大大厅或章节常用图集寿命。
            if (path.Contains("/Art/UI/PvpDefeat/"))
            {
                return "PvpDefeat";
            }
            if (path.Contains("/Art/UI/PvpDuelHud/"))
            {
                return "DuelHud";
            }
            if (path.Contains("/Art/UI/PvpDuelReplay/"))
            {
                return "DuelReplay";
            }
            if (path.Contains("/Art/UI/PvpDuelPrep/"))
            {
                return "DuelPrep";
            }
            if (path.Contains("/Art/UI/Pvp/"))
            {
                return "PvpAgent";
            }
            if (path.Contains("/Art/Endless/CardArrow/"))
            {
                return "EndlessCardArrow";
            }
            if (path.Contains("/Art/Endless/HeartEye/"))
            {
                return "EndlessHeartEye";
            }
            if (path.Contains("/Art/Pieces/Helper/Storm/"))
            {
                return "HelperStormFrames";
            }
            if (path.Contains("/Art/Pieces/Helper/"))
            {
                return "HelperFrames";
            }
            if (path.Contains("/Art/Boss/"))
            {
                // 每章8帧独立图集，默认棋子/手牌配置不引用它，普通回合不预加载Boss美术。
                string folder = Path.GetFileName(Path.GetDirectoryName(path));
                return folder.Substring(0, 9).Replace("Chapter", "BossChapter") + "Frames";
            }
            if (path.Contains("/Background/") || path.Contains("/ChapterBackground/"))
            {
                return Path.GetFileNameWithoutExtension(path) + "Atlas";
            }
            if (path.Contains("/Art/Characters/Yaya/Expressions/"))
            {
                string logical = path.Substring("Assets/GameRes/".Length);
                logical = logical.Substring(0, logical.Length - Path.GetExtension(logical).Length);
                return YayaPortraitGroups.AtlasFor(logical) ?? "YayaStoryJourney";
            }
            if (path.Contains("/Art/Characters/Yaya/"))
            {
                return "YayaIdle24";
            }
            if (path.Contains("/Art/Story/"))
            {
                return "StoryGuide";
            }
            if (path.Contains("/Art/Pieces/"))
            {
                return "PieceFrames";
            }
            if (path.Contains("/Art/Combat/"))
            {
                return "CombatFrames";
            }
            if (path.Contains("/Art/Board/") || path.Contains("/Art/Status/"))
            {
                return "BoardStatus";
            }
            if (path.Contains("/Art/UI/"))
            {
                // 章节预览与奖励徽章随所在界面分别交付，避免占用大厅的常驻图集。
                if (path.StartsWith("Assets/GameRes/Art/UI/ChapterSelect/", StringComparison.Ordinal))
                {
                    return "UIChapterSelect";
                }
                if (path.StartsWith("Assets/GameRes/Art/UI/ChapterReward/", StringComparison.Ordinal))
                {
                    return "UIChapterReward";
                }
                // 加载用的两张小图随单独的图集装载，冷过场无需借用大厅或战斗的图集。
                if (path.StartsWith("Assets/GameRes/Art/UI/Loading/", StringComparison.Ordinal))
                {
                    return "UILoading";
                }
                if (path.StartsWith("Assets/GameRes/Art/UI/YayaMemories/", StringComparison.Ordinal))
                {
                    return "UIYayaMemories";
                }
                if (path.StartsWith("Assets/GameRes/Art/UI/ProjectOpenSource/", StringComparison.Ordinal))
                {
                    return "UIProjectOpenSource";
                }
                // 对战按钮和战况牌沿用各自首屏已经预热的公共战斗图集。
                if (path.StartsWith("Assets/GameRes/Art/UI/PvpMenu/", StringComparison.Ordinal))
                {
                    // 大厅匹配入口和远征备战共用六张切片，不能从首包反向依赖整套棋局。
                    return Path.GetFileNameWithoutExtension(path) switch
                    {
                        "PvpMatchButton" or "Go_Btn_muted_356" or "Go_Btn_jade_270" or "Go_Btn_jade_270_Down"
                            or "Go_Btn_ivory_356_Down" or "Go_Btn_ivory_356" => "UIBattle",
                        _ => "PvpMenu"
                    };
                }
                if (path.StartsWith("Assets/GameRes/Art/UI/BattleHud/", StringComparison.Ordinal))
                {
                    return "UIBattle";
                }
                // 无尽圣坛和升级页在进入无尽时才使用，避免把大底板和阵型图常驻到其它玩法。
                if (path.StartsWith("Assets/GameRes/Art/UI/EndlessMenu/", StringComparison.Ordinal))
                {
                    return "EndlessMenu";
                }
                string name = Path.GetFileNameWithoutExtension(path);

                // 未在战斗使用的长竖棋盘图与酒馆大底板不能拖大六张手牌的常驻贴图。
                if (name == "UI_chessBoard_chessBoard" || name == "UI_Tavern_imgBK")
                {
                    return name + "Atlas";
                }
                if (name.StartsWith("UI_roleItem") || name.StartsWith("UI_Game") || name.StartsWith("UI_Pvp") || name.StartsWith("UI_Setting"))
                {
                    return "UIBattle";
                }
                return "UIMenus";
            }
            throw new InvalidOperationException("图片缺少图集归组规则：" + path);
        }
        /// <summary>旧中文路径仅在编辑器迁移一次。名字带稳定GUID短码避免重名，旧序列帧内部Sprite名不变。</summary>
        private static string MigrateLegacyTexture(string original)
        {
            if (original.StartsWith("Assets/GameRes/", StringComparison.Ordinal))
            {
                return original;
            }
            string category = original.Contains("/特效/") ? "Combat" : original.Contains("/背景/") ? "Background" : "Board";
            string folder = "Assets/GameRes/Art/" + category;
            EnsureFolder(folder);
            string guid = AssetDatabase.AssetPathToGUID(original);
            string name = category == "Background" ? "SceneBackdrop_" : category == "Combat" ? "CombatFrame_" : "BoardSprite_";
            string destination = folder + "/" + name + guid.Substring(0, 8) + Path.GetExtension(original);
            string error = AssetDatabase.MoveAsset(original, destination);

            if (!string.IsNullOrEmpty(error))
            {
                throw new InvalidOperationException(error);
            }
            File.AppendAllText(MigrationFile, original + "\t" + destination + "\t" + guid + "\n");
            return destination;
        }
        /// <summary>
        /// 图集源图与图集同包。禁旋转/紧密裁切保证九宫格Image、矩形弹道和背景UV保持正确。
        /// 鸦鸦表情在图集阶段压缩，PC 用 BC7，Android 用保留透明的 ASTC。
        /// </summary>
        private static void ConfigureAtlas(string name, List<string> paths)
        {
            string atlasPath = AtlasRoot + "/" + name + ".spriteatlasv2";
            string legacy = AtlasRoot + "/" + name + ".spriteatlas";

            if (AssetDatabase.LoadAssetAtPath<SpriteAtlas>(legacy) != null)
            {
                string error = AssetDatabase.MoveAsset(legacy, atlasPath);

                if (!string.IsNullOrEmpty(error))
                {
                    throw new InvalidOperationException(error);
                }
            }

            SpriteAtlas existing = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(atlasPath);
            // 内容相同就保留V2源文件。每次新建再保存会触发Importer重建，既增加导入时间，也会覆盖正在保存的包标记。
            string[] members = existing == null ? Array.Empty<string>() : existing.GetPackables().Select(AssetDatabase.GetAssetPath).OrderBy(p => p, StringComparer.Ordinal).ToArray();

            if (!members.SequenceEqual(paths.OrderBy(p => p, StringComparer.Ordinal)))
            {
                var atlas = new SpriteAtlasAsset();
                try
                {
                    atlas.Add(paths.Select(p => AssetDatabase.LoadAssetAtPath<Texture2D>(p)).Cast<UnityEngine.Object>().ToArray());
                    SpriteAtlasAsset.Save(atlas, atlasPath);
                }
                finally { UnityEngine.Object.DestroyImmediate(atlas); }
                AssetDatabase.ImportAsset(atlasPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            }
            // 2160高的备用竖棋盘图独占4096页；常规图集仍限制2048，不能为一张大图放大全部常驻页。
            int maxSize = name == "YayaIdle24" ? 4096 : paths.Any(p => { var t = AssetDatabase.LoadAssetAtPath<Texture2D>(p); return t.width + 8 > 2048 || t.height + 8 > 2048; }) ? 4096 : 2048;
            // 第一章图片必须保留图集，但整个图集同样属于第一章独立包，不能留在常驻公共资源里。
            string bundle = name == "SceneBackdrop_0fc7e394Atlas" ? "background_chapter01_tutorial" : "atlas_" + name.ToLowerInvariant();
            // V2以Importer设置为准；只改源资产而不改Importer，旧.meta会在导入时覆盖Include In Build等设置。
            var atlasImporter = (SpriteAtlasImporter)AssetImporter.GetAtPath(atlasPath);
            string before = EditorJsonUtility.ToJson(atlasImporter);
            atlasImporter.includeInBuild = false;
            atlasImporter.packingSettings = new SpriteAtlasPackingSettings { enableRotation = false, enableTightPacking = false, padding = 4 };
            atlasImporter.textureSettings = new SpriteAtlasTextureSettings { readable = false, generateMipMaps = false, sRGB = true, filterMode = FilterMode.Bilinear };
            atlasImporter.SetPlatformSettings(new TextureImporterPlatformSettings { name = "DefaultTexturePlatform", maxTextureSize = maxSize, textureCompression = TextureImporterCompression.Compressed });
            bool expression = YayaPortraitGroups.IsPortraitAtlas(name);
            atlasImporter.SetPlatformSettings(new TextureImporterPlatformSettings
            {
                name = "Standalone", overridden = true, maxTextureSize = maxSize,
                format = expression ? TextureImporterFormat.BC7 : TextureImporterFormat.DXT5,
                compressionQuality = expression ? 100 : 50
            });
            // 大幅角色序列帧占用的像素最多。只改块压缩格式，保留原尺寸、切片、帧序和透明通道。
            TextureImporterFormat androidFormat = name == "YayaIdle24" || expression
                ? TextureImporterFormat.ASTC_6x6
                : TextureImporterFormat.ETC2_RGBA8;
            atlasImporter.SetPlatformSettings(new TextureImporterPlatformSettings
            {
                name = "Android", overridden = true, maxTextureSize = maxSize, format = androidFormat, compressionQuality = 100
            });

            if (name == "HelperFrames" || name == "HelperStormFrames")
            {
                // 帮手四帧使用512图集；放大的导弹/水母帧使用独立2048图集，避免块压缩破坏透明细边。
                // RGBA32会增加这两组的纹理内存，因此只对它们启用，其余图集继续平台压缩并按需加载。
                int helperSize = name == "HelperFrames" ? 512 : 2048;
                atlasImporter.SetPlatformSettings(new TextureImporterPlatformSettings { name = "DefaultTexturePlatform", maxTextureSize = helperSize, textureCompression = TextureImporterCompression.Uncompressed });
                atlasImporter.SetPlatformSettings(new TextureImporterPlatformSettings { name = "Standalone", overridden = true, maxTextureSize = helperSize, format = TextureImporterFormat.RGBA32 });
                atlasImporter.SetPlatformSettings(new TextureImporterPlatformSettings { name = "Android", overridden = true, maxTextureSize = helperSize, format = TextureImporterFormat.RGBA32 });
            }
            if (before != EditorJsonUtility.ToJson(atlasImporter))
            {
                atlasImporter.SaveAndReimport();
            }
            // 导入完成后重新取Importer，再写最终AB标记，避免旧Importer的保存覆盖标记。
            GameResourceBuild.SetBundleIfChanged(AssetImporter.GetAtPath(atlasPath), bundle);
            foreach (string path in paths)
            {
                GameResourceBuild.SetBundleIfChanged(AssetImporter.GetAtPath(path), bundle);
            }
        }

        /// <summary>共享表情与 Gal 补充差分统一按 1024 长边导入。保留完整透明画幅，颜色与透明度只在最终图集做块压缩。</summary>
        private static void ConfigureExpressionSource(TextureImporter importer)
        {
            const int ExpressionMaxSize = 1024;
            bool changed = false;
            foreach (string platform in new[] { "DefaultTexturePlatform", "Standalone", "Android" })
            {
                TextureImporterPlatformSettings settings = importer.GetPlatformTextureSettings(platform);
                bool overridden = platform != "DefaultTexturePlatform";
                TextureImporterFormat format = overridden ? TextureImporterFormat.RGBA32 : TextureImporterFormat.Automatic;
                if (settings.maxTextureSize == ExpressionMaxSize && settings.overridden == overridden &&
                    settings.format == format && settings.textureCompression == TextureImporterCompression.Uncompressed)
                {
                    continue;
                }
                settings.maxTextureSize = ExpressionMaxSize;
                settings.overridden = overridden;
                settings.format = format;
                settings.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SetPlatformTextureSettings(settings);
                changed = true;
            }
            if (changed)
            {
                importer.SaveAndReimport();
            }
        }
        /// <summary>每张待打包图片必须恰好属于一张图集，并且源图/图集包名一致；漏图会中止构建。</summary>
        public static string Validate()
        {
            var membership = new Dictionary<string, int>(StringComparer.Ordinal);
            int atlases = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:SpriteAtlas", new[] { AtlasRoot }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);

                // 未打标备用图集不参与打包唯一性统计；否则它保存的历史packables会干扰使用中图片的归属。
                if (string.IsNullOrEmpty(AssetDatabase.GetImplicitAssetBundleName(path)))
                {
                    continue;
                }
                SpriteAtlas atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path);

                if (atlas.IsIncludeInBuild() || atlas.GetPackingSettings().enableRotation || atlas.GetTextureSettings().readable)
                {
                    throw new InvalidOperationException("图集设置不符合项目约定：" + path);
                }
                foreach (UnityEngine.Object item in atlas.GetPackables())
                {
                    string source = AssetDatabase.GetAssetPath(item);
                    int count;
                    membership.TryGetValue(source, out count);
                    membership[source] = count + 1;

                    if (AssetDatabase.GetImplicitAssetBundleName(source) != AssetDatabase.GetImplicitAssetBundleName(path))
                    {
                        throw new InvalidOperationException("源图和图集必须同包：" + source);
                    }
                }
                atlases++;
            }
            foreach (string path in CollectTextures())
            {
                int count;

                if (!membership.TryGetValue(path, out count) || count != 1)
                {
                    throw new InvalidOperationException("图片图集归属不是唯一：" + path);
                }
            }
            return atlases + "张图集，" + membership.Count + "张图片唯一覆盖";
        }
        /// <summary>按层创建目录，所有资产操作通过AssetDatabase保留Unity的GUID与导入状态。</summary>
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
