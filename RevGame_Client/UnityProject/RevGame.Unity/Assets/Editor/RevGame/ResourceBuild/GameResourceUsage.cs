// 只在编辑器分析引用；不删除美术源文件，也不把“图集收了这张图”当作游戏需要这张图的证据。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RevGame.Data;
using Revolution.Editor;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;

namespace RevGame.Editor
{
    /// <summary>
    /// 项目的美术打包可达性检查。正式场景、可动态加载的预制体/配置/材质是入口，源图和图集不是入口。
    /// 每次配置AB都重新计算，新增引用会自动把图片纳回打包范围，取消引用后则自动剔除。
    /// 这里的“未使用”限定为当前项目入口不可达，不代表素材没有未来用途，所以始终保留源文件及GUID。
    /// </summary>
    public static class GameResourceUsage
    {
        /// <summary>只用于编辑器资产查询；正式游戏继续使用RevResManager的逻辑路径。</summary>
        private const string ResourceRoot = "Assets/GameRes";
        private const string ArtRoot = ResourceRoot + "/Art";
        private const string AtlasRoot = ResourceRoot + "/Atlases";
        /// <summary>内置决斗材质相对于 GameRes 的目录，供场景配方和分包排除共用。</summary>
        public const string DuelSceneMaterials = "Material/Pvp/DuelScene";
        /// <summary>内置决斗粒子模板相对于 GameRes 的目录，由场景序列化依赖持有。</summary>
        public const string DuelSceneEffects = "Effects/Pvp/DuelScene";

        /// <summary>一次扫描的独立快照；不静态缓存，避免改完预制体后仍用旧引用结果打包。</summary>
        public sealed class Snapshot
        {
            public readonly HashSet<string> Dependencies = new HashSet<string>(StringComparer.Ordinal);
            public readonly SortedDictionary<string, List<string>> Reasons = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
            public readonly List<string> Roots = new List<string>();

            /// <summary>记录真实使用者。报告保留入口路径，方便新手从图片反查哪个预制体/配置正在用它。</summary>
            internal void Add(string path, string owner)
            {
                Dependencies.Add(path);

                if (!Reasons.TryGetValue(path, out List<string> owners))
                {
                    owners = new List<string>();
                    Reasons.Add(path, owners);
                }
                if (!owners.Contains(owner))
                {
                    owners.Add(owner);
                }
            }
        }
        /// <summary>
        /// 获取Unity真实序列化依赖，并补齐代码按名字取Sprite的情况。
        /// 不能从Atlases/Art自身出发，否则每张闲置图片都会因为图集或自己引用自己而被误判为正在使用。
        /// 全部非图片GameRes资产保守地视为可动态加载入口，保护字符串加载的面板、棋子动画配置与共享材质。
        /// </summary>
        public static Snapshot Scan()
        {
            var snapshot = new Snapshot();
            snapshot.Roots.AddRange(EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path));
            snapshot.Roots.AddRange(AssetDatabase.FindAssets("", new[] { ResourceRoot }).Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !AssetDatabase.IsValidFolder(p) && !p.StartsWith(ArtRoot + "/", StringComparison.Ordinal)
                    && !p.StartsWith(AtlasRoot + "/", StringComparison.Ordinal) && !(AssetImporter.GetAtPath(p) is TextureImporter)
                    && !IsDuelSceneOnly(p) && !p.EndsWith(".cs", StringComparison.Ordinal)));
            foreach (string root in snapshot.Roots.Distinct().OrderBy(p => p, StringComparer.Ordinal))
            {
                foreach (string dependency in AssetDatabase.GetDependencies(root, true))
                {
                    snapshot.Add(dependency, root);
                }
            }
            GameGalResourceBuild.AddMediaDependencies(snapshot, ResourceRoot);
            AddPortraitDependencies(snapshot);
            // 当前唯一的GetSprite业务入口是第一章背景：名字写在代码和场景参数中，场景不直接引用Sprite。
            // 同时扫描其余业务源码的图片名/逻辑路径字面量，保护直接按名称动态加载的图片。
            // Generated目录是打包的输出，绝不能把生成的资源清单再当作输入，否则旧条目会永远删不掉。
            string[] textures = AssetDatabase.FindAssets("t:Texture2D", new[] { ResourceRoot }).Select(AssetDatabase.GUIDToAssetPath).ToArray();
            foreach (string source in Directory.GetFiles("Assets/GameScripts", "*.cs", SearchOption.AllDirectories))
            {
                string path = source.Replace('\\', '/');

                if (path.Contains("/Generated/"))
                {
                    continue;
                }
                string code = File.ReadAllText(path);
                foreach (string texture in textures)
                {
                    string name = Path.GetFileNameWithoutExtension(texture);
                    string logical = texture.Substring(ResourceRoot.Length + 1);
                    logical = logical.Substring(0, logical.Length - Path.GetExtension(logical).Length);

                    // 内置决斗美术不是 RevResManager 的短名资源。"Jab" 等 HUD 节点名不等于加载同名 PNG。
                    // 保留完整路径扫描和上面的 GUID 依赖，仍能拦住跨入口的真实引用。
                    if ((!IsDuelSceneArt(texture) && code.Contains("\"" + name + "\"")) || code.Contains("\"" + logical + "\""))
                    {
                        snapshot.Add(texture, "代码动态加载：" + path);
                    }
                }
            }
            return snapshot;
        }

        /// <summary>剧情与互动的选图只储存位置。扫描时显式纳入这些 Sprite，配置资产本身无需依赖纹理包。</summary>
        private static void AddPortraitDependencies(Snapshot snapshot)
        {
            foreach (string guid in AssetDatabase.FindAssets("t:StoryBook", new[] { ResourceRoot + "/Config/Story" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var book = AssetDatabase.LoadAssetAtPath<StoryBook>(path);
                Add(book.GuideReference, path);
                foreach (var reference in book.GuideFrameReferences)
                {
                    Add(reference, path);
                }
                foreach (var episode in book.Episodes)
                {
                    Add(episode.PortraitReference, path);
                    foreach (var line in episode.Lines)
                    {
                        Add(line.PortraitReference, path);
                    }
                }
            }
            foreach (string guid in AssetDatabase.FindAssets("t:YayaExpressionCatalog", new[] { ResourceRoot + "/Config/Yaya" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var catalog = AssetDatabase.LoadAssetAtPath<YayaExpressionCatalog>(path);
                foreach (var entry in catalog.Entries)
                {
                    Add(entry.Reference, path);
                }
            }

            void Add(GamePortraitReference reference, string owner)
            {
                if (!reference.IsSet)
                {
                    return;
                }
                if (StoryBook.EditorSprite(reference) == null)
                {
                    throw new InvalidOperationException("立绘配置引用失效：" + owner + " → " + reference.AssetGuid + " / " + reference.SpriteName);
                }
                snapshot.Add(AssetDatabase.GUIDToAssetPath(reference.AssetGuid), owner);
            }
        }
        /// <summary>只读审计结果，可经RevMCP取得。sourceBytes是PNG等源文件大小，不冒充压缩AB的实际节省。</summary>
        [Serializable]
        public sealed class AuditResult
        {
            public int roots, artTotal, artUsed, artExcluded, atlasTotal, atlasPacked;
            public long excludedSourceBytes;
            public AssetRow[] assets;
        }
        /// <summary>一行资源的去留及证据；markedBundle为空表示没有显式或继承的AB标记。</summary>
        [Serializable]
        public sealed class AssetRow
        {
            public string path, markedBundle;
            public bool required;
            public long sourceBytes;
            public string[] referencedBy;
        }
        /// <summary>输出逐资源清单，不以“设置成功”代替引用核查；未引用图集不会反过来保活其中的图片。</summary>
        public static AuditResult Audit()
        {
            Snapshot snapshot = Scan();
            var rows = new List<AssetRow>();
            string[] art = AssetDatabase.FindAssets("", new[] { ArtRoot }).Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !AssetDatabase.IsValidFolder(p)).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            var sceneOnly = AssetDatabase.GetAllAssetPaths().Where(path => IsDuelSceneOnly(path) && !AssetDatabase.IsValidFolder(path));
            foreach (string path in art.Concat(sceneOnly))
            {
                snapshot.Reasons.TryGetValue(path, out List<string> owners);
                rows.Add(new AssetRow
                {
                    path = path,
                    required = snapshot.Dependencies.Contains(path),
                    markedBundle = AssetDatabase.GetImplicitAssetBundleName(path),
                    sourceBytes = new FileInfo(path).Length,
                    referencedBy = owners == null ? Array.Empty<string>() : owners.ToArray()
                });
            }
            int packed = 0;
            string[] atlases = AssetDatabase.FindAssets("t:SpriteAtlas", new[] { AtlasRoot }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            foreach (string path in atlases)
            {
                SpriteAtlas atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path);
                string[] used = atlas.GetPackables().Select(AssetDatabase.GetAssetPath).Where(snapshot.Dependencies.Contains).ToArray();
                string bundle = AssetDatabase.GetImplicitAssetBundleName(path);

                if (!string.IsNullOrEmpty(bundle))
                {
                    packed++;
                }
                rows.Add(new AssetRow
                {
                    path = path,
                    required = used.Length > 0 || snapshot.Dependencies.Contains(path),
                    markedBundle = bundle,
                    sourceBytes = new FileInfo(path).Length,
                    referencedBy = used
                });
            }
            int usedArt = art.Count(snapshot.Dependencies.Contains);
            return new AuditResult
            {
                roots = snapshot.Roots.Count,
                artTotal = art.Length,
                artUsed = usedArt,
                artExcluded = art.Length - usedArt,
                atlasTotal = atlases.Length,
                atlasPacked = packed,
                assets = rows.ToArray(),
                excludedSourceBytes = rows.Where(r => r.path.StartsWith(ArtRoot + "/", StringComparison.Ordinal) && !r.required).Sum(r => r.sourceBytes)
            };
        }
        /// <summary>打包前逐行验证围棋表情与正式目录，报出错误台词编号，避免加载时才发现缺图。</summary>
        private static void ValidateGoExpressions()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<YayaExpressionCatalog>(ResourceRoot + "/Config/Yaya/YayaExpressionCatalog.asset");
            if (catalog == null)
            {
                throw new InvalidOperationException("缺少鸦鸦互动立绘目录");
            }
            catalog.Find(26);
            foreach (string line in File.ReadLines(ResourceRoot + "/Data/PvpYayaLine.txt"))
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }
                string[] cells = line.Split('\t');
                if (cells.Length != 5 || !int.TryParse(cells[4], out int id))
                {
                    throw new InvalidOperationException("鸦鸦台词表情列无效，台词编号 " + cells[0]);
                }
                try
                {
                    catalog.Find(id);
                }
                catch (InvalidOperationException error)
                {
                    throw new InvalidOperationException($"九路围棋鸦鸦台词.xlsx 编号 {cells[0]} 缺立绘 {id}", error);
                }
            }
        }

        /// <summary>
        /// 打包前检查真实标记和图集闭包。禁止只关闭框架漏标检查来消除警告：该进包的图片仍必须有标记，
        /// 不该进包的图片既不能有标记，也不能藏在已打包图集的packables中。
        /// </summary>
        public static string Validate()
        {
            ValidateGoExpressions();
            int materials = ValidateAssetLayout();
            AuditResult report = Audit();
            foreach (AssetRow row in report.assets)
            {
                bool marked = !string.IsNullOrEmpty(row.markedBundle);

                // 制作场景和分发预制体共用原始序列帧和擂台。禁止把这组图片再分进AB或接到其他入口，
                // 否则播放器会重复携带资源，擂台的 Shader 也会误把图集坐标当成原画坐标。
                if (IsDuelSceneArt(row.path) || IsDuelSceneOnly(row.path))
                {
                    if (marked || row.referencedBy.Any(owner => owner != DuelDelivery.ScenePath && owner != DuelDelivery.Prefab))
                    {
                        throw new InvalidOperationException("决斗专属资源只能用于制作场景与分包预制体：" + row.path);
                    }
                    continue;
                }

                if (row.required != marked)
                {
                    throw new InvalidOperationException("资源引用与AB标记不一致：" + row.path + "，需要=" + row.required + "，包=" + row.markedBundle);
                }
                if (marked && row.path.EndsWith(".spriteatlasv2", StringComparison.Ordinal))
                {
                    SpriteAtlas atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(row.path);

                    if (atlas.GetPackables().Length != row.referencedBy.Length)
                    {
                        throw new InvalidOperationException("已打包图集仍包含未引用源图：" + row.path);
                    }
                }
            }
            return materials + "个项目材质目录合规；保留" + report.artUsed + "/" + report.artTotal +
                "个Art资源，排除" + report.artExcluded + "个，打包" + report.atlasPacked + "/" + report.atlasTotal + "张图集";
        }

        /// <summary>在改写分包之前一次列出错放资产。第三方插件与 Revolution 快照沿用各自的目录。</summary>
        internal static int ValidateAssetLayout()
        {
            var invalid = new List<string>();
            int materialCount = 0;
            foreach (string path in AssetDatabase.GetAllAssetPaths())
            {
                if (!path.StartsWith("Assets/", StringComparison.Ordinal) || path.StartsWith("Assets/Plugins/", StringComparison.Ordinal) ||
                    path.StartsWith("Assets/Revolution/", StringComparison.Ordinal))
                {
                    continue;
                }
                string extension = Path.GetExtension(path);
                if (extension.Equals(".mat", StringComparison.OrdinalIgnoreCase))
                {
                    materialCount++;
                    if (!path.StartsWith(ResourceRoot + "/Material/", StringComparison.Ordinal))
                    {
                        invalid.Add(path + " → Assets/GameRes/Material");
                    }
                }
                else if (extension.Equals(".shader", StringComparison.OrdinalIgnoreCase) &&
                    !path.StartsWith("Assets/GameShader/", StringComparison.Ordinal))
                {
                    invalid.Add(path + " → Assets/GameShader");
                }
                else if (path.StartsWith("Assets/Scenes/", StringComparison.Ordinal) &&
                    (extension is ".anim" or ".controller" or ".overrideController" or ".spriteatlasv2"))
                {
                    invalid.Add(path + " → Assets/GameRes");
                }
            }
            if (invalid.Count != 0)
            {
                invalid.Sort(StringComparer.Ordinal);
                throw new InvalidOperationException("项目资源目录不合规\n" + string.Join("\n", invalid));
            }
            return materialCount;
        }

        // 场景自带的材质和粒子模板只通过序列化引用到达，不当成动态加载根。
        private static bool IsDuelSceneOnly(string path)
        {
            return path.StartsWith(ResourceRoot + "/" + DuelSceneMaterials + "/", StringComparison.Ordinal) ||
                path.StartsWith(ResourceRoot + "/" + DuelSceneEffects + "/", StringComparison.Ordinal);
        }

        /// <summary>识别由决斗预制体隐式携带的美术目录。它们不单独打标，但仍接受真实引用与包标记校验。</summary>
        internal static bool IsDuelSceneArt(string path)
        {
            return path.StartsWith(ArtRoot + "/Pvp/Duel/", StringComparison.Ordinal);
        }
    }
}
