// ============================================================
// RevBundleGroups.Updates.cs —— 检查和下载只准备文件，装配整版资源的权力留给冷启动交付者。
// 位置：Assets/Revolution/Runtime/RevResourceSystem/Facade
// V1 兼容旧包名和依赖。V2 以安装包为基线，同时核对全部映射、依赖以及玩家已经装过的组。
// ============================================================
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Revolution
{
    /// <summary>资源检查中一项可读的差异。界面持有副本，修改组名不会改变加载器或下载授权。</summary>
    public sealed class RevBundleChange
    {
        /// <summary>目标目录里的物理包名。</summary>
        public readonly string Name;
        /// <summary>所属可选组，空数组表示核心。</summary>
        public readonly string[] Groups;
        /// <summary>实际需要下载的文件字节预算。同一内容只在一个条目上计费，断点可能继续减少实际传输。</summary>
        public readonly long Bytes;
        /// <summary>此文件在目标资源目录中的完整字节数。</summary>
        public readonly long Size;
        /// <summary>完整包、核心或已安装组需要此文件。未安装的可选组只更新目录信息。</summary>
        public readonly bool Required;
        /// <summary>当前安装包已含同名且同内容的文件，无需写入下载目录。</summary>
        public readonly bool Builtin;

        /// <summary>按本次检查结果冻结用于展示的数值，不保留可修改当前安装状态的入口。</summary>
        internal RevBundleChange(RevBundleFile file, long bytes, bool required, bool builtin)
        {
            Name = file.name;
            Groups = (string[])file.groups.Clone();
            Bytes = bytes;
            Size = file.size;
            Required = required;
            Builtin = builtin;
        }
    }

    /// <summary>按文件摘要去重后的缺失量与改动说明。安装前会重新检查真实缓存，不能直接用这份副本开始传输。</summary>
    public sealed class RevBundleUpdatePlan
    {
        /// <summary>核心差异文件需要传输的字节数。</summary>
        public readonly long CoreBytes;
        /// <summary>已经安装的可选组或完整包中可选内容需要传输的字节数。</summary>
        public readonly long InstalledBytes;
        /// <summary>前两项相加后的实际缺口预算。</summary>
        public readonly long Bytes;
        /// <summary>按目标目录排序的变化项，包含可以复用缓存和暂不下载的新内容。</summary>
        public readonly RevBundleChange[] Changes;

        /// <summary>复制条目集合，不允许外部更新计划改变内部待下载文件。</summary>
        internal RevBundleUpdatePlan(long bytes, long core, List<RevBundleChange> changes)
        {
            Bytes = bytes;
            CoreBytes = core;
            InstalledBytes = bytes - core;
            Changes = changes.ToArray();
        }
    }

    /// <summary>资源只管理本地目录与物理包，不解释业务代码，也不自行写入联合版本指针。</summary>
    public static partial class RevBundleGroups
    {
        /// <summary>完整包以全部内置资源为底，不把已内置的可选组展示成用户需要额外下载的内容。</summary>
        private static bool _updateFull;

        /// <summary>本次启动装配的可信基线，禁止用后续下载的清单替代它。</summary>
        private static Delivery _updateBase;

        /// <summary>检查或下载操作独占的内部计划，只保存本次确实需要的物理文件。</summary>
        private sealed class UpdatePlan
        {
            /// <summary>已经验签并确认兼容的目标目录。</summary>
            internal Delivery Target;
            /// <summary>安装意图快照，不让同一个文件是否存在替玩家决定要下载哪些组。</summary>
            internal HashSet<string> Installed;
            /// <summary>按摘要去重的待下载集合。</summary>
            internal readonly List<RevBundleFile> Missing = new List<RevBundleFile>();
            /// <summary>目标版本相对当前版本的变化说明。</summary>
            internal readonly List<RevBundleChange> Changes = new List<RevBundleChange>();
            /// <summary>所有确实缺少的文件按完整大小预留字节数。</summary>
            internal long Bytes;
            /// <summary>核心变化占总量的字节数，优先于同内容可选项计算。</summary>
            internal long CoreBytes;

            /// <summary>只向界面与代码交付者公开本次检查结果的只读字段。</summary>
            internal RevBundleUpdatePlan Describe()
            {
                return new RevBundleUpdatePlan(Bytes, CoreBytes, Changes);
            }
        }

        /// <summary>
        /// 离线缓存和 InitializePlayerAsync 完成后、首次 RevInitialize 之前调用。
        /// json 来自随包交付的可信身份。V2 的两个包型均持有完整目录，Lite 另有内置分包清单。
        /// </summary>
        public static void ConfigureUpdates(string json, string platform, string version)
        {
            if (Busy || (platform != "PC" && platform != "Android"))
            {
                throw new InvalidOperationException("当前不能装配资源更新。");
            }
            var plan = JsonUtility.FromJson<Manifest>(json)?.delivery;
            if (plan == null || plan.files == null || plan.version != version || !RevOfflineBundles.IsHash(version)
                || !RevOfflineBundles.IsHash(plan.compatibility) || string.IsNullOrEmpty(plan.modulus) || plan.schema < 0 || plan.schema > 2)
            {
                throw new InvalidDataException("内置资源更新清单不完整。");
            }
            if (_updateBase != null)
            {
                if (_updateBase.version != version || _updateBase.modulus != plan.modulus || _updateBase.schema != plan.schema
                    || (plan.schema == 2 && (plan.platform != platform || !SameCatalog(_updateBase, plan))))
                {
                    throw new InvalidOperationException("不能在游戏运行中切换安装包基线。");
                }
                return;
            }
            if (plan.schema == 2)
            {
                ConfigureCatalog(plan, platform);
                return;
            }
            if (_activeV2 != null)
            {
                throw new InvalidDataException("不能对完整资源目录装配旧版联合基线");
            }
            // V1 Lite 的内置目录已由 InitializePlayerAsync 校验，旧客户端沿用同名可选目录。
            if (Enabled)
            {
                if (_builtin.version != version || _builtin.compatibility != plan.compatibility || _builtin.modulus != plan.modulus)
                {
                    throw new InvalidDataException("分包和代码的安装基线不一致。");
                }
                _updateFull = false;
                _updateBase = _builtin;
            }
            else
            {
                _folder = platform == "PC" && !Application.isEditor
                    ? Path.Combine(Path.GetDirectoryName(Application.dataPath), "HotUpdate", "PC")
                    : Path.Combine(Application.persistentDataPath, "HotUpdate", platform);
                _updateFull = true;
                _builtin = _updateBase = plan;
                _previous = RevABLoader.BundlePathResolver;
                RevABLoader.BundlePathResolver = Resolve;
            }
            RestoreBuiltin();
        }

        /// <summary>旧接口只返回总量，使用和详细检查完全相同的去重及验证流程。</summary>
        public static async RevTask<long> PlanUpdateAsync(string resources, string version, Func<bool> cancel)
        {
            var details = await PlanUpdateDetailsAsync(resources, version, cancel);
            return details.Bytes;
        }

        /// <summary>检查应安装的核心和已安装组，返回逐项变化。只核对目录及本机文件，绝不发起资源下载。</summary>
        public static async RevTask<RevBundleUpdatePlan> PlanUpdateDetailsAsync(string resources, string version, Func<bool> cancel)
        {
            BeginUpdate();
            try
            {
                var plan = await BuildUpdatePlanAsync(resources, version, cancel);
                return plan.Describe();
            }
            finally
            {
                Busy = false;
            }
        }

        /// <summary>按确认过的目录重新检查磁盘缺口，所有文件均到位后仅记录安装意图，资源和代码仍由上层一起提交。</summary>
        public static async RevTask StageUpdateAsync(string resources, string version, Action<long, long> progress, Func<bool> cancel,
            long approvedBytes = long.MaxValue)
        {
            BeginUpdate();
            try
            {
                var plan = await BuildUpdatePlanAsync(resources, version, cancel);
                if (plan.Bytes > approvedBytes)
                {
                    throw new InvalidDataException("本地文件已变化，请重新检查更新用量");
                }
                await FetchBatchAsync(plan.Target.root, plan.Missing, plan.Bytes, progress, cancel);
                CheckCancel(cancel);
                if (plan.Target.schema == 2)
                {
                    await RevOfflineBundles.DiskAsync(() =>
                    {
                        VerifyRequired(plan);
                        if (!_updateFull)
                        {
                            SaveGroups(plan.Target, plan.Installed);
                        }
                    });
                    CheckCancel(cancel);
                }
                progress?.Invoke(plan.Bytes, plan.Bytes);
            }
            finally
            {
                Busy = false;
#if UNITY_EDITOR
                _abort = false;
#endif
            }
        }

        /// <summary>冷启动时只读本地。V2 整版通过后才交接依赖和地址。核心与 Full 不能读取同名旧包。</summary>
        public static async RevTask MountUpdateAsync(string resources, string version)
        {
            BeginUpdate();
            try
            {
                if (_updateBase.schema == 2)
                {
                    RequireCatalogWindow();
                    Delivery candidate = null;
                    await RevOfflineBundles.DiskAsync(() =>
                    {
                        candidate = ReadUpdate(resources, version);
                        InspectCatalog(candidate, _updateBase, _updateFull);
                    });
                    PublishCatalog(candidate);
                    return;
                }
                var target = ReadUpdate(resources, version);
                var mounted = new Dictionary<string, string>(StringComparer.Ordinal);
                await RevOfflineBundles.DiskAsync(() =>
                {
                    for (int i = 0; i < target.files.Length; i++)
                    {
                        var file = target.files[i];
                        if (_updateFull && file.sha256 == _updateBase.files[i].sha256)
                        {
                            continue;
                        }
                        string path = Local(file);
                        if (ReuseOrVerify(path, file))
                        {
                            mounted.Add(file.name, path);
                        }
                        else if (_updateFull)
                        {
                            throw new InvalidDataException("完整包的更新文件缺失或损坏，已拒绝启用 " + file.name);
                        }
                    }
                });
                Routes = mounted;
                _delivery = _updateFull ? null : target;
            }
            finally
            {
                Busy = false;
            }
        }

        /// <summary>只在冷启动恢复安装包基线。V2 要同时复位地址、依赖和路由，保留所有可回退版本文件。</summary>
        public static void RestoreBuiltin()
        {
            if (_updateBase == null)
            {
                return;
            }
            if (Busy)
            {
                throw new InvalidOperationException("下载中不能恢复资源基线。");
            }
            if (_updateBase.schema == 2)
            {
                RequireCatalogWindow();
                // 候选试装时原来的可选文件可能已被移除，不能把首次检查的旧路径直接挂回。
                RefreshRoutes(_updateBase, _updateBase.Installed);
                PublishCatalog(_updateBase);
                return;
            }
            Routes.Clear();
            _delivery = _updateFull ? null : _updateBase;
        }

        /// <summary>沿用原有分包锁，防止预取、下载页和版本更新同时写同一断点。</summary>
        private static void BeginUpdate()
        {
            if (_updateBase == null || Busy)
            {
                throw new InvalidOperationException("资源基线未准备好，或另一个下载任务正在运行。");
            }
            Busy = true;
        }

        /// <summary>代码清单精确指定资源版本，资源文件和来源独立通过安装包内的资源公钥检查。</summary>
        private static Delivery ReadUpdate(string resources, string version)
        {
            var target = Verify(resources);
            if (target.version != version || !RevOfflineBundles.IsHash(version) || !ValidDownloadRoot(target.root))
            {
                throw new InvalidDataException("联合版本与资源签名目录不一致。");
            }
            return target;
        }

        /// <summary>目录校验、缓存复核和传输量计算在工作线程完成，取消回调只在主线程调用。</summary>
        private static async RevTask<UpdatePlan> BuildUpdatePlanAsync(string resources, string version, Func<bool> cancel)
        {
            CheckCancel(cancel);
            var plan = new UpdatePlan();
            await RevOfflineBundles.DiskAsync(() =>
            {
                // 发布端可能恢复到与安装包一致的资源。仍要把当前已装组补到基线版本，不能丢掉这些选择。
                plan.Target = UsesCatalogV2 && version == _updateBase.version ? _updateBase : ReadUpdate(resources, version);
                if (plan.Target.schema == 2)
                {
                    CollectCatalogChanges(plan);
                    return;
                }
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < plan.Target.files.Length; i++)
                {
                    var next = plan.Target.files[i];
                    // V1 的签名检查要求同名同序，完整包对比内置摘要，旧 Lite 保持原有按文件统计。
                    if (_updateFull ? next.sha256 == _updateBase.files[i].sha256 : !File.Exists(Local(_delivery.files[i])))
                    {
                        continue;
                    }
                    if (seen.Add(next.sha256) && !ReuseOrVerify(Local(next), next))
                    {
                        plan.Bytes = checked(plan.Bytes + next.size);
                        plan.Missing.Add(next);
                        plan.Changes.Add(new RevBundleChange(next, next.size, true, false));
                    }
                }
            });
            CheckCancel(cancel);
            return plan;
        }

        /// <summary>V2 按整组保留玩家安装意图。先去重并优先把共享缺口记到核心，第二遍按目录顺序输出明细。</summary>
        private static void CollectCatalogChanges(UpdatePlan plan)
        {
            var current = _activeV2;
            plan.Installed = new HashSet<string>(current.Installed, StringComparer.Ordinal);
            var needed = new Dictionary<string, RevBundleFile>(StringComparer.Ordinal);
            foreach (var file in plan.Target.files)
            {
                if (!Required(file, _updateFull, plan.Installed) || UsesBuiltin(file))
                {
                    continue;
                }
                if (needed.TryGetValue(file.sha256, out var existing))
                {
                    if (existing.groups.Length > 0 && file.groups.Length == 0)
                    {
                        needed[file.sha256] = file;
                    }
                }
                else if (!ReuseOrVerify(Local(file), file))
                {
                    needed.Add(file.sha256, file);
                }
            }

            foreach (var file in plan.Target.files)
            {
                bool missing = needed.TryGetValue(file.sha256, out var counted) && ReferenceEquals(file, counted);
                bool changed = !current.Catalog.Files.TryGetValue(file.name, out var before) || before.sha256 != file.sha256
                    || !SameMembers(before.groups, file.groups) || !SameMembers(before.dependencies, file.dependencies);
                if (missing)
                {
                    plan.Missing.Add(file);
                    plan.Bytes = checked(plan.Bytes + file.size);
                    if (file.groups.Length == 0)
                    {
                        plan.CoreBytes = checked(plan.CoreBytes + file.size);
                    }
                }
                if (missing || changed)
                {
                    plan.Changes.Add(new RevBundleChange(file, missing ? file.size : 0, Required(file, _updateFull, plan.Installed), UsesBuiltin(file)));
                }
            }
        }

        /// <summary>下载完成后按同一份安装意图确认所需文件全部可用，不完整时不产生待启用版本。</summary>
        private static void VerifyRequired(UpdatePlan plan)
        {
            foreach (var file in plan.Target.files)
            {
                if (Required(file, _updateFull, plan.Installed) && !UsesBuiltin(file) && !ReuseOrVerify(Local(file), file))
                {
                    throw new InvalidDataException("准备完成前检测到文件缺失或已变化 " + file.name);
                }
            }
        }
    }
}
