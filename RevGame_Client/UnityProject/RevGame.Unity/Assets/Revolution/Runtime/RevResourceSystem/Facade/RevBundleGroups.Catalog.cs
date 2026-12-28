// ============================================================
// RevBundleGroups.Catalog.cs —— V2 整版切换必须早于首次资源策略。内置首屏已打开时只能补登记同版分包。
// 位置：Assets/Revolution/Runtime/RevResourceSystem/Facade
// 不允许在业务已经读到旧映射之后，只替换路径或依赖。候选校验和网络下载不会改变本次加载器。
// ============================================================
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Revolution
{
    /// <summary>在冷启动窗口发布整版资源目录，之后只允许补齐该版本已声明的可选文件。</summary>
    public static partial class RevBundleGroups
    {
        /// <summary>是否已经完成整版 V2 目录装配，供联合更新识别“恢复内置资源也要保留已安装组”的情况。</summary>
        public static bool UsesCatalogV2
        {
            get
            {
                return _activeV2 != null;
            }
        }

        /// <summary>Full 不启用玩法下载页，但同样需要当前 V2 目录的地址、依赖与本地差异包。</summary>
        private static Delivery _activeV2;
        /// <summary>资源策略已经拿到映射引用时关闭整版切换窗口。新会话由资源引导统一复位。</summary>
        private static bool _resourcesInitialized;

        /// <summary>已用随包映射打开首屏。整个会话都不能再替换地址、依赖或挂载外部版本。</summary>
        private static bool _installedOnly;

        /// <summary>资源系统开始新会话前清除旧的安装基线和路由，不接触持久缓存和可回退版本。</summary>
        internal static void ResetSession()
        {
            _resourcesInitialized = false;
            _installedOnly = false;
            Busy = false;
            _activeV2 = null;
            _updateBase = null;
            _updateFull = false;
            _builtin = null;
            _delivery = null;
            _folder = null;
            _previous = null;
            Routes = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        /// <summary>首次资源策略注册成功后只能下载、检验、准备候选，不能在使用过程中换掉整个目录。</summary>
        internal static void MarkResourcesInitialized()
        {
            _resourcesInitialized = true;
        }

        /// <summary>
        /// 宿主已用安装包打开 Loading，接下来只登记该安装包的可选组及更新基线。
        /// 这个选择不可撤销。后续下载仍能准备候选，但只能等下一次冷启动才可装配。
        /// </summary>
        public static void LockInstalledCatalog()
        {
            if (!_resourcesInitialized || _installedOnly || Busy || _builtin != null || _activeV2 != null ||
                RevResBootstrap.ResolvedResMapSnapshot != null || RevResBootstrap.ResMapSnapshot != null ||
                RevResBootstrap.ResMapOverride != null || RevABLoader.DependenciesOverride != null)
            {
                throw new InvalidOperationException("只有首次使用随包资源策略后才能登记同版分包");
            }
            _installedOnly = true;
        }

        /// <summary>本地联合版本装配抛错时只撤销本模块安装的钩子。已有资源策略或下载任务时绝不改写路由。</summary>
        public static void AbortLocalStartup()
        {
            if (_resourcesInitialized || Busy)
            {
                throw new InvalidOperationException("已有资源在使用，无法撤销启动装配");
            }
            if (RevABLoader.BundlePathResolver == Resolve)
            {
                // 如果已准备 Android LZ4 缓存，保留下层解析器供内置首屏继续读取。
                RevABLoader.BundlePathResolver = _previous;
            }
            if (RevABLoader.DependenciesOverride == CurrentDependencies)
            {
                RevABLoader.DependenciesOverride = null;
            }
            if (RevResBootstrap.ResolvedResMapSnapshot == CurrentMap)
            {
                RevResBootstrap.ResolvedResMapSnapshot = null;
            }
            ResetSession();
        }

        /// <summary>只给来自安装包的首次登记放行。签名候选始终走下面的整版窗口检查。</summary>
        private static void RequireInstallWindow()
        {
            if (!_installedOnly)
            {
                RequireCatalogWindow();
                return;
            }
            if (!_resourcesInitialized || (_updateBase != null && _activeV2 != null) ||
                RevResBootstrap.ResolvedResMapSnapshot != null || RevResBootstrap.ResMapSnapshot != null ||
                RevResBootstrap.ResMapOverride != null || RevABLoader.DependenciesOverride != null)
            {
                throw new InvalidOperationException("当前不能重新登记内置分包");
            }
        }

        /// <summary>独立热更扩展如果已接管映射或依赖，本模块不能擅自覆盖，也不能偷偷混用不同版本。</summary>
        private static void RequireCatalogWindow()
        {
            if (_resourcesInitialized)
            {
                throw new InvalidOperationException("资源策略已初始化，完整资源目录必须在下次冷启动前装配");
            }
            if ((RevResBootstrap.ResolvedResMapSnapshot != null && RevResBootstrap.ResolvedResMapSnapshot != CurrentMap)
                || (RevABLoader.DependenciesOverride != null && RevABLoader.DependenciesOverride != CurrentDependencies))
            {
                throw new InvalidOperationException("资源映射或依赖已经由其他扩展接管");
            }
        }

        /// <summary>验签后仍只准从不带凭据、查询或片段的 HTTPS 目录下载。地址中许可摘要与安装目录版本分开验证。</summary>
        private static bool ValidDownloadRoot(string root)
        {
            return Uri.TryCreate(root, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
                uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 && uri.Query.Length == 0 &&
                root.EndsWith("/", StringComparison.Ordinal) && root.IndexOf('\\') < 0;
        }

        /// <summary>安装版来自可信包内，后续目录已由其公钥验签；二者均校验平台、格式和全部依赖。</summary>
        private static void BuildCatalog(Delivery plan, string platform, Delivery baseline, bool requireRoot)
        {
            if (plan == null || plan.schema != 2 || plan.platform != platform || plan.generation < 0
                || !RevBundleCatalog.IsHash(plan.version) || !RevBundleCatalog.IsHash(plan.compatibility)
                || (baseline != null && (baseline.schema != 2 || plan.compatibility != baseline.compatibility))
                || ((requireRoot || !string.IsNullOrEmpty(plan.root)) && !ValidDownloadRoot(plan.root)))
            {
                throw new InvalidDataException("V2 资源协议、平台、能力摘要或下载根目录不兼容");
            }
            plan.Catalog = RevBundleCatalog.Create(platform, plan.map, plan.files, baseline?.Catalog);
        }

        /// <summary>比较已经规定为序号升序的组名或依赖名，明确区分缺失数组和合法的空数组。</summary>
        private static bool SameMembers(string[] first, string[] second)
        {
            if (first == null || second == null || first.Length != second.Length)
            {
                return false;
            }
            for (int i = 0; i < first.Length; i++)
            {
                if (first[i] != second[i])
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Lite 分包目录和 RevPatch 随包身份必须来自同一份发布产物，拒绝复用版本号却改变内容的基线。</summary>
        private static bool SameCatalog(Delivery first, Delivery second)
        {
            if (first == null || second == null || first.schema != second.schema || first.version != second.version
                || first.compatibility != second.compatibility || first.platform != second.platform || first.map != second.map
                || first.modulus != second.modulus || first.root != second.root || first.files == null || second.files == null
                || first.files.Length != second.files.Length)
            {
                return false;
            }
            for (int i = 0; i < first.files.Length; i++)
            {
                var left = first.files[i];
                var right = second.files[i];
                if (left == null || right == null || left.name != right.name || left.size != right.size || left.sha256 != right.sha256
                    || !SameMembers(left.groups, right.groups) || !SameMembers(left.dependencies, right.dependencies))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>读取 Lite 内置完整目录并恢复整组缓存。只使用本机文件，绝不读取旧独立更新的 active.json。</summary>
        private static async RevTask InitializeLiteCatalogAsync(Delivery plan, string platform, string folder)
        {
            RequireInstallWindow();
            if (Busy || string.IsNullOrEmpty(plan.modulus))
            {
                throw new InvalidOperationException("分包初始化被占用或缺少资源信任根");
            }
            Busy = true;
            try
            {
                // 旧包的清理只认根目录的哈希文件，V2 使用子目录，双方都不能误删另一代的离线内容。
                _folder = Path.GetFullPath(Path.Combine(folder, "v2"));
                await RevOfflineBundles.DiskAsync(() =>
                {
                    BuildCatalog(plan, platform, null, true);
                    InspectCatalog(plan, plan, false);
                });
                RequireInstallWindow();
                _updateFull = false;
                _builtin = plan;
                _previous = RevABLoader.BundlePathResolver;
                PublishCatalog(plan);
            }
            finally
            {
                Busy = false;
            }
        }

        /// <summary>正式交付配置来自安装包。Full 只在有外部差异时使用可写目录，未变文件仍走离线缓存和首包。</summary>
        private static void ConfigureCatalog(Delivery plan, string platform)
        {
            RequireInstallWindow();
            if (_builtin != null)
            {
                if (_builtin.Catalog == null || _builtin.platform != platform || !SameCatalog(_builtin, plan))
                {
                    throw new InvalidDataException("分包和联合更新的完整安装目录不一致");
                }
                _updateFull = false;
                _updateBase = _builtin;
                return;
            }

            BuildCatalog(plan, platform, null, false);
            _folder = platform == "PC" && !Application.isEditor
                ? Path.Combine(Path.GetDirectoryName(Application.dataPath), "HotUpdate", "PC", "v2")
                : Path.Combine(Application.persistentDataPath, "HotUpdate", platform, "v2");
            _updateFull = true;
            _builtin = _updateBase = plan;
            _previous = RevABLoader.BundlePathResolver;
            plan.Installed = new HashSet<string>(plan.Catalog.Groups, StringComparer.Ordinal);
            plan.Mounted = new Dictionary<string, string>(StringComparer.Ordinal);
            PublishCatalog(plan);
        }

        /// <summary>完整挂载一次交接三张表。内置首屏已打开时，只登记安装包自身的可选文件位置。</summary>
        private static void PublishCatalog(Delivery plan)
        {
            if (_installedOnly)
            {
                RequireInstallWindow();
                if (plan == null || !ReferenceEquals(plan, _builtin) || _activeV2 != null)
                {
                    throw new InvalidOperationException("首屏打开后不得更换资源版本");
                }
            }
            else
            {
                RequireCatalogWindow();
            }
            _activeV2 = plan;
            _delivery = _updateFull ? null : plan;
            Routes = plan.Mounted;
            if (_installedOnly)
            {
                // 不碰首屏持有的 ResMap 和 Unity 主清单。Full 没有按需包，连路径也不必接管。
                if (!_updateFull)
                {
                    RevABLoader.BundlePathResolver = Resolve;
                }
                return;
            }
            RevABLoader.BundlePathResolver = Resolve;
            RevABLoader.DependenciesOverride = CurrentDependencies;
            RevResBootstrap.ResolvedResMapSnapshot = CurrentMap;
        }

        /// <summary>交给本次资源策略的完整地址表，生效后不再通过旧版文本逐项覆盖。</summary>
        private static RevResMap CurrentMap()
        {
            return _activeV2.Catalog.Map;
        }

        /// <summary>已知叶子也返回空数组，明确阻止引擎回查过期的包内主清单。</summary>
        private static string[] CurrentDependencies(string name)
        {
            return _activeV2.Catalog.Dependencies(name);
        }

        /// <summary>只有真正存在于安装包内且内容不变的同名文件才能回落到离线来源。</summary>
        private static bool UsesBuiltin(RevBundleFile file, Delivery baseline, bool full)
        {
            return baseline.Catalog.Files.TryGetValue(file.name, out var initial)
                && (full || initial.groups.Length == 0) && file.sha256 == initial.sha256 && file.size == initial.size;
        }

        /// <summary>玩法入口与诊断都相对安装基线判断，不能把上一次更新版当作安装包内容。</summary>
        private static bool UsesBuiltin(RevBundleFile file)
        {
            return UsesBuiltin(file, _builtin, _updateFull);
        }

        /// <summary>核心和完整包无条件需要；可选文件至少有一个已安装的所属组才纳入交付范围。</summary>
        private static bool Required(RevBundleFile file, bool full, HashSet<string> installed)
        {
            if (full || file.groups.Length == 0)
            {
                return true;
            }
            foreach (string group in file.groups)
            {
                if (installed.Contains(group))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>按本次签名版本保存安装意图。记录只包含已知组名，能否读取仍需逐项验证对应的物理文件。</summary>
        private static string GroupRecord(Delivery plan)
        {
            return Path.Combine(_folder, "groups-" + plan.version + ".txt");
        }

        /// <summary>读取非可信的本地选择。缺少记录时只从每个组全部成员的验证结果迁移旧缓存。</summary>
        private static HashSet<string> ReadGroups(Delivery plan)
        {
            string path = GroupRecord(plan);
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > 8192 || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    return null;
                }
                var installed = new HashSet<string>(StringComparer.Ordinal);
                foreach (string name in File.ReadAllLines(path))
                {
                    if (!plan.Catalog.Groups.Contains(name) || !installed.Add(name))
                    {
                        return null;
                    }
                }
                return installed;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                // 安装记录不可靠时按整组实际验证。清理路径则保守保护该版本的全部文件。
                return null;
            }
        }

        /// <summary>文件先完整落地，再替换单个版本的组记录。中断不会导致其他已启用版本失去自己的选择。</summary>
        private static void SaveGroups(Delivery plan, HashSet<string> installed)
        {
            string path = GroupRecord(plan);
            Directory.CreateDirectory(_folder);
            string temporary = path + ".tmp";
            File.WriteAllLines(temporary, new SortedSet<string>(installed, StringComparer.Ordinal));
            if (File.Exists(path))
            {
                File.Replace(temporary, path, null);
            }
            else
            {
                File.Move(temporary, path);
            }
        }

        /// <summary>在工作线程生成候选路由。核心与 Full 少一份覆盖就拒绝，缺少的可选组保留修复意图但不能放行。</summary>
        private static void InspectCatalog(Delivery plan, Delivery baseline, bool full)
        {
            var requested = full ? null : ReadGroups(plan);
            var ready = new HashSet<string>(requested ?? (IEnumerable<string>)plan.Catalog.Groups, StringComparer.Ordinal);
            foreach (var file in plan.files)
            {
                if (!Required(file, full, ready) || UsesBuiltin(file, baseline, full))
                {
                    continue;
                }
                bool valid;
                try
                {
                    valid = ReuseOrVerify(Local(file), file);
                }
                catch (Exception error) when (!full && file.groups.Length != 0 && (error is IOException || error is UnauthorizedAccessException))
                {
                    valid = false;
                }
                if (!valid)
                {
                    if (full || file.groups.Length == 0)
                    {
                        throw new InvalidDataException("核心或完整包的必需更新文件缺失或损坏 " + file.name);
                    }
                    ready.ExceptWith(file.groups);
                }
            }
            plan.Mounted = MakeRoutes(plan, baseline, full, ready);
            // 当前 V2 目录缺少明确记录时，只有完整且通过验证的组才可恢复为已装。
            plan.Installed = requested ?? ready;
        }

        /// <summary>只把已完成组和必需核心加入新路由。未变化的内置文件由原离线加载器接手。</summary>
        private static Dictionary<string, string> MakeRoutes(Delivery plan, Delivery baseline, bool full, HashSet<string> ready)
        {
            var mounted = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var file in plan.files)
            {
                if (Required(file, full, ready) && !UsesBuiltin(file, baseline, full))
                {
                    mounted.Add(file.name, Local(file));
                }
            }
            return mounted;
        }

        /// <summary>冷启动退回内置与手动移除可选组时，按当前文件记录重新核对。只读属性，不在主线程重算大包摘要。</summary>
        private static void RefreshRoutes(Delivery plan, HashSet<string> installed)
        {
            var ready = new HashSet<string>(installed, StringComparer.Ordinal);
            foreach (var file in plan.files)
            {
                if (!Required(file, _updateFull, ready) || UsesBuiltin(file))
                {
                    continue;
                }
                if (!IsVerified(Local(file), file))
                {
                    if (_updateFull || file.groups.Length == 0)
                    {
                        throw new InvalidDataException("当前核心文件已变化，请修复后重试 " + file.name);
                    }
                    ready.ExceptWith(file.groups);
                }
            }
            plan.Mounted = MakeRoutes(plan, _builtin, _updateFull, ready);
            plan.Installed = installed;
            if (ReferenceEquals(plan, _activeV2))
            {
                Routes = plan.Mounted;
            }
        }

        /// <summary>V2 玩法下载仅覆盖有问题的文件，组中最后一项也验证成功后才记录已安装并开放本版本路由。</summary>
        private static async RevTask EnsureCatalogGroupAsync(string group, List<RevBundleFile> entries, Action<long, long> progress, Func<bool> cancel)
        {
            var plan = _activeV2;
            var missing = new List<RevBundleFile>();
            // 入口看见零缺口时只能做本地登记，不允许检查与提交之间的磁盘变化触发意外下载。
            long approved = MissingBytes(group);
            long bytes = 0;
            await RevOfflineBundles.DiskAsync(() =>
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var file in entries)
                {
                    if (!UsesBuiltin(file) && seen.Add(file.sha256) && !ReuseOrVerify(Local(file), file))
                    {
                        missing.Add(file);
                        bytes += file.size;
                    }
                }
            });
            CheckCancel(cancel);
            if (bytes > approved)
            {
                throw new InvalidDataException("本地文件已变化，请重新检查分包下载量");
            }
            await FetchBatchAsync(plan.root, missing, bytes, progress, cancel);
            CheckCancel(cancel);
            var installed = new HashSet<string>(plan.Installed, StringComparer.Ordinal);
            if (string.IsNullOrEmpty(group))
            {
                installed.UnionWith(plan.Catalog.Groups);
            }
            else
            {
                installed.Add(group);
            }
            await RevOfflineBundles.DiskAsync(() =>
            {
                foreach (var file in entries)
                {
                    if (!UsesBuiltin(file) && !ReuseOrVerify(Local(file), file))
                    {
                        throw new InvalidDataException("分包成员尚未完成校验 " + file.name);
                    }
                }
                SaveGroups(plan, installed);
            });
            foreach (var file in entries)
            {
                if (!UsesBuiltin(file))
                {
                    Routes[file.name] = Local(file);
                }
            }
            plan.Installed = installed;
            progress?.Invoke(bytes, bytes);
        }
    }
}
