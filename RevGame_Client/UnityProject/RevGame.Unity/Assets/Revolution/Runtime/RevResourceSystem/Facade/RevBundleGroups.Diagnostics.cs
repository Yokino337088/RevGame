// ============================================================
// RevBundleGroups.Diagnostics.cs —— 只在设置和 GM 主动查询时构造只读目录副本，不把磁盘扫描放进游戏循环。
// 位置：Assets/Revolution/Runtime/RevResourceSystem/Facade
// “已安装”“当前可读”和“缓存中有文件”分别给出，不能根据单个文件或下载百分比判断一整个玩法已就绪。
// ============================================================
using System;
using System.Collections.Generic;
using System.IO;

namespace Revolution
{
    /// <summary>一项物理资源的诊断副本。客户端只读取字段，所有数组都与活动目录隔离。</summary>
    public sealed class RevBundleInfo
    {
        /// <summary>物理包名。</summary>
        public readonly string Name;
        /// <summary>目标文件的 SHA-256 摘要，完整包内置文件以发布基线为准。</summary>
        public readonly string Sha256;
        /// <summary>当前使用的来源。Builtin 为安装包，Offline 为离线缓存，Cache 为已挂载下载，Missing 为尚不可读。</summary>
        public readonly string Source;
        /// <summary>可取得该文件的所有入口，空数组表示核心。</summary>
        public readonly string[] Groups;
        /// <summary>本版声明的直接依赖。</summary>
        public readonly string[] Dependencies;
        /// <summary>去重、排序后的全部传递依赖，与加载器实际使用的顺序一致。</summary>
        public readonly string[] AllDependencies;
        /// <summary>与安装包内同名文件的原始内容一致，不需要可写目录覆盖。</summary>
        public readonly bool Builtin;
        /// <summary>当前有可用来源，缺损文件即使尚有旧路由也报告未挂载。</summary>
        public readonly bool Mounted;
        /// <summary>内置信任或已验文件的大小与写入时间仍匹配。此查询不重算内容摘要。</summary>
        public readonly bool Verified;
        /// <summary>当前必须保有的核心资源、完整包内容或已选择安装的玩法文件。</summary>
        public readonly bool Required;
        /// <summary>原始发布文件大小，单位字节。</summary>
        public readonly long Size;
        /// <summary>本机更新目录中最终文件所占字节，不保证文件有效，不能用于判定就绪。</summary>
        public readonly long CachedBytes;
        /// <summary>已保存的分片和未合并传输段占用，单位字节，不重复算作已下载的完整文件。</summary>
        public readonly long PartialBytes;

        /// <summary>复制一次目录和本地状态。缓存可能被多个条目共享，汇总空间要用专门的缓存统计。</summary>
        internal RevBundleInfo(RevBundleFile file, string[] allDependencies, string source, bool verified, bool required,
            long cachedBytes, long partialBytes)
        {
            Name = file.name;
            Sha256 = file.sha256;
            Source = source;
            Groups = (string[])file.groups.Clone();
            Dependencies = (string[])file.dependencies.Clone();
            AllDependencies = allDependencies;
            Builtin = source == "Builtin" || source == "Offline";
            Mounted = source != "Missing";
            Verified = verified;
            Required = required;
            Size = file.size;
            CachedBytes = cachedBytes;
            PartialBytes = partialBytes;
        }
    }

    /// <summary>当前活动 V2 目录的低频观察结果。没有装配时返回空数组，不用安装包数据冒充新版本。</summary>
    public sealed class RevBundleSnapshot
    {
        /// <summary>是否已有可检查的完整目录。各组就绪还要单独看文件的 Mounted 信息。</summary>
        public readonly bool Ready;
        /// <summary>当前为完整包时，所有玩法都视为已安装。</summary>
        public readonly bool Full;
        /// <summary>当前活动目录协议版本，未装配为零。</summary>
        public readonly int Schema;
        /// <summary>这份逻辑地址索引的总条数。</summary>
        public readonly int MapCount;
        /// <summary>完整资源版本，未装配时为空串。</summary>
        public readonly string Version;
        /// <summary>本次发布针对的平台目录 PC 或 Android。</summary>
        public readonly string Platform;
        /// <summary>已选择安装的组。组内文件丢失时保留此选择，供手动修复。</summary>
        public readonly string[] InstalledGroups;
        /// <summary>所有物理包的本机状态，含核心和未下载的可选包。</summary>
        public readonly RevBundleInfo[] Files;

        /// <summary>由主线程一次构造完成，旧副本不会随下次下载而变化。</summary>
        internal RevBundleSnapshot(bool full, int schema, int mapCount, string version, string platform, string[] installed, RevBundleInfo[] files)
        {
            Ready = schema == 2;
            Full = full;
            Schema = schema;
            MapCount = mapCount;
            Version = version;
            Platform = platform;
            InstalledGroups = installed;
            Files = files;
        }
    }

    /// <summary>活动资源的诊断和手动修复入口，所有文件操作都复用正式目录及下载器。</summary>
    public static partial class RevBundleGroups
    {
        /// <summary>诊断只取文件属性，遇到并行清理或访问受限时按当前不可见处理，不要求游戏联网。</summary>
        private static long VisibleLength(string path)
        {
            try
            {
                var info = new FileInfo(path);
                return info.Exists ? info.Length : 0;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                return 0;
            }
        }

        /// <summary>供设置和 GM 主动调用，不保留磁盘内容或扫描历史版本。下载中的临时字节只代表取样瞬间。</summary>
        public static RevBundleSnapshot GetCurrentSnapshot()
        {
            var plan = _activeV2;
            if (plan == null)
            {
                return new RevBundleSnapshot(false, 0, 0, "", "", Array.Empty<string>(), Array.Empty<RevBundleInfo>());
            }
            var files = new RevBundleInfo[plan.files.Length];
            var installed = new string[plan.Installed.Count];
            plan.Installed.CopyTo(installed);
            Array.Sort(installed, StringComparer.Ordinal);
            for (int i = 0; i < files.Length; i++)
            {
                var file = plan.files[i];
                string path = Local(file);
                bool builtin = UsesBuiltin(file);
                bool verified = builtin || HasVerification(path, file);
                string source = "Missing";
                if (builtin)
                {
                    source = string.IsNullOrEmpty(BuiltinPath(file.name)) ? "Builtin" : "Offline";
                }
                else if (verified && plan.Mounted.TryGetValue(file.name, out string mounted) && mounted == path && IsVerified(path, file))
                {
                    source = "Cache";
                }
                long partial = checked(VisibleLength(path + ".part") + VisibleLength(path + ".part.range"));
                files[i] = new RevBundleInfo(file, plan.Catalog.Dependencies(file.name), source, verified,
                    Required(file, _updateFull, plan.Installed), VisibleLength(path), partial);
            }
            return new RevBundleSnapshot(_updateFull, plan.schema, plan.Catalog.Map.Count, plan.version, plan.platform, installed, files);
        }

        /// <summary>诊断、修复和清理只能处理已经被完整版本装配的目录。老客户端沿用旧接口。</summary>
        private static void BeginCatalogOperation()
        {
            if (_activeV2 == null)
            {
                throw new InvalidOperationException("尚未装配 V2 资源目录");
            }
            BeginUpdate();
        }

        /// <summary>后台按当前已安装组核实缺口，不比较远端版本，也不引入从未选择的可选玩法。</summary>
        private static async RevTask<UpdatePlan> BuildRepairPlanAsync(Func<bool> cancel)
        {
            CheckCancel(cancel);
            var plan = new UpdatePlan { Target = _activeV2 };
            await RevOfflineBundles.DiskAsync(() => CollectCatalogChanges(plan));
            CheckCancel(cancel);
            return plan;
        }

        /// <summary>
        /// 玩家明确点击检查修复时才从磁盘重新读内容。普通启动、进玩法和检查更新继续复用下载收据。
        /// 逐个流式读取已装对象，回到主线程轮询取消，不能在后台访问 Unity 界面。
        /// </summary>
        private static async RevTask InspectInstalledAsync(Func<bool> cancel)
        {
            var plan = _activeV2;
            var checkedFiles = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var file in plan.files)
            {
                CheckCancel(cancel);
                if (UsesBuiltin(file) || !Required(file, _updateFull, plan.Installed))
                {
                    continue;
                }
                if (checkedFiles.TryGetValue(file.sha256, out long ticks))
                {
                    file.verifiedTicks = ticks;
                    continue;
                }
                // 即使长度和时间没有改变，显式修复也要发现内容错误。保留原文件，真正下载仍需确认。
                string path = Local(file);
                await RevOfflineBundles.DiskAsync(() =>
                {
                    var info = new FileInfo(path);
                    long before = info.Exists ? info.LastWriteTimeUtc.Ticks : 0;
                    if (before != 0 && Valid(path, file))
                    {
                        info.Refresh();
                        if (info.Exists && info.Length == file.size && info.LastWriteTimeUtc.Ticks == before)
                        {
                            RememberVerified(path, file, before);
                            return;
                        }
                    }
                    file.verifiedTicks = 0;
                    // 必须先使旧收据失效，否则确认时重新报价可能再次接受同长度、同时间的坏包。
                    if (File.Exists(path + ".verified"))
                    {
                        File.Delete(path + ".verified");
                    }
                });
                checkedFiles.Add(file.sha256, file.verifiedTicks);
            }
        }

        /// <summary>只做本机检查，缺损的可写覆盖文件才会列入修复计划。未变的安装包本体受原平台保护。</summary>
        public static async RevTask<RevBundleUpdatePlan> PlanRepairAsync(Func<bool> cancel)
        {
            BeginCatalogOperation();
            try
            {
                await InspectInstalledAsync(cancel);
                var plan = await BuildRepairPlanAsync(cancel);
                return plan.Describe();
            }
            finally
            {
                Busy = false;
            }
        }

        /// <summary>用户确认后重新核算传输预算。修复只补回当前版本的字节，不替换已发布的地址或依赖。</summary>
        public static async RevTask RepairInstalledAsync(Action<long, long> progress, Func<bool> cancel, long approvedBytes = long.MaxValue)
        {
            BeginCatalogOperation();
            try
            {
                var plan = await BuildRepairPlanAsync(cancel);
                if (approvedBytes < 0 || plan.Bytes > approvedBytes)
                {
                    throw new InvalidDataException("本地文件已变化，请重新检查修复用量");
                }
                if (plan.Missing.Count > 0 && !ValidDownloadRoot(plan.Target.root))
                {
                    throw new InvalidDataException("当前资源目录没有可用的修复来源");
                }
                await FetchBatchAsync(plan.Target.root, plan.Missing, plan.Bytes, progress, cancel);
                CheckCancel(cancel);
                await RevOfflineBundles.DiskAsync(() => VerifyRequired(plan));
                CheckCancel(cancel);
                // 只允许登记刚才验证过的本版本文件，失败或取消时绝不把部分修复当作整组已就绪。
                RefreshRoutes(plan.Target, plan.Installed);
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
    }
}
