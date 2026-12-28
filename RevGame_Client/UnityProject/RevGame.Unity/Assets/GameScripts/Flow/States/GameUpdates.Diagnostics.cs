#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
using System;
using System.Collections.Generic;
using System.Text;
using Revolution;

namespace RevGame.Flow
{
    /// <summary>开发态诊断与游戏设置使用同一个版本会话。自动化快照只读内存，查询实际分包时才构造资源目录。</summary>
    public sealed partial class GameUpdates
    {
        /// <summary>每页最多十个对象。完整列表可以传 0，普通 GM 面板按页查看。</summary>
        private const int RowsPerPage = 10;

        /// <summary>供 game.snapshot 观察真实操作。负数表示尚未统计缓存或没执行过清理，不能解读为占用零字节。</summary>
        public Dictionary<string, object> Snapshot()
        {
            return new Dictionary<string, object>
            {
                ["enabled"] = Enabled,
                ["startup"] = StartupMode,
                ["startupError"] = StartupError,
                ["operation"] = OperationId,
                ["job"] = _job,
                ["outcome"] = _outcome,
                ["busy"] = Busy,
                ["pending"] = Pending,
                ["trial"] = _delivery?.IsTrial == true,
                ["livePreview"] = LiveTrial,
                ["canDownload"] = CanDownload,
                ["canRepair"] = CanRepair,
                ["canRollback"] = CanRollback,
                ["canRestore"] = CanRestore,
                ["platform"] = _installed?.platform,
                ["channel"] = _installed?.channel,
                ["generation"] = _installed?.generation ?? 0,
                ["codeVersion"] = _installed?.codeVersion,
                ["resourceVersion"] = _installed?.resourceVersion,
                ["targetCodeVersion"] = _plan == null ? null : _target?.codeVersion,
                ["targetResourceVersion"] = _plan == null ? null : _target?.resourceVersion,
                ["changedMethods"] = _plan?.ChangedMethods ?? 0,
                ["resourceChanges"] = _plan?.Changes.Count ?? 0,
                ["coreBytes"] = _plan?.CoreBytes ?? 0,
                ["installedBytes"] = _plan?.InstalledBytes ?? 0,
                ["codeBytes"] = _plan?.CodeBytes ?? 0,
                ["resourceBytes"] = _plan?.ResourceBytes ?? 0,
                ["totalBytes"] = _plan?.TotalBytes ?? 0,
                ["repairCoreBytes"] = _repairPlan?.CoreBytes ?? 0,
                ["repairInstalledBytes"] = _repairPlan?.InstalledBytes ?? 0,
                ["repairBytes"] = _repairPlan?.Bytes ?? 0,
                ["cacheBytes"] = _cacheBytes,
                ["partialBytes"] = _partialBytes,
                ["reclaimableBytes"] = _reclaimableBytes,
                ["freedBytes"] = _freedBytes,
                ["progress"] = Busy ? _lastPercent : -1
            };
        }

        /// <summary>按当前计划列出精确字节和组名。只读上次确认过的清单，不重新请求网络索引。</summary>
        public string ChangeList(bool repair, int page)
        {
            if (repair ? _repairPlan == null : _plan == null)
            {
                return repair ? "请先执行 热更新/检查修复。" : "请先执行 热更新/检查更新。";
            }
            IReadOnlyList<RevBundleChange> changes = repair ? _repairPlan.Changes : _plan.Changes;
            var rows = new List<string>();
            if (!repair)
            {
                foreach (string id in _plan.ChangedIds)
                {
                    rows.Add("逻辑 " + id);
                }
            }
            foreach (var file in changes)
            {
                string groups = file.Groups.Length == 0 ? "核心" : string.Join(",", file.Groups);
                rows.Add($"{file.Name} 组={groups} required={file.Required} builtin={file.Builtin} bytes={file.Bytes} size={file.Size}");
            }
            string title = repair
                ? $"当前版核验 coreBytes={_repairPlan.CoreBytes} installedBytes={_repairPlan.InstalledBytes} totalBytes={_repairPlan.Bytes}"
                : $"候选版本 coreBytes={_plan.CoreBytes} installedBytes={_plan.InstalledBytes} codeBytes={_plan.CodeBytes} totalBytes={_plan.TotalBytes}";
            return Page(title, rows, page);
        }

        /// <summary>按真实挂载的物理文件统计，核心模式只列未就绪项，覆盖模式只列已挂载的外部版本。</summary>
        public string ResourceCatalog(bool coreOnly, bool overridesOnly, int page)
        {
            var snapshot = RevBundleGroups.GetCurrentSnapshot();
            if (!snapshot.Ready)
            {
                return "未挂载版本资源目录，请使用带更新基线的电脑或安卓客户端。";
            }
            var rows = new List<string>();
            int count = 0;
            int missing = 0;
            long bytes = 0;
            foreach (var file in snapshot.Files)
            {
                bool core = file.Groups.Length == 0;
                if ((coreOnly && !core) || (overridesOnly && (!file.Mounted || file.Builtin)))
                {
                    continue;
                }
                count++;
                bytes += file.Size;
                if (file.Required && (!file.Verified || !file.Mounted))
                {
                    missing++;
                }
                if (!coreOnly || !file.Verified || !file.Mounted)
                {
                    rows.Add($"{file.Name} {(core ? "核心" : "可选")} 来源={file.Source} size={file.Size} required={file.Required} " +
                        $"mounted={file.Mounted} verified={file.Verified}");
                }
            }
            string kind = coreOnly ? "核心资源" : overridesOnly ? "当前覆盖" : "资源目录";
            string title = $"{kind} schema={snapshot.Schema} platform={snapshot.Platform} full={snapshot.Full} version={snapshot.Version}\n" +
                $"mapCount={snapshot.MapCount} files={count} bytes={bytes} missing={missing} installedGroups={string.Join(",", snapshot.InstalledGroups)}";
            return Page(title, rows, page);
        }

        /// <summary>只接受目录中的物理包名。外部输入不能成为路径或下载地址。来源、详情和依赖复用相同的诊断快照。</summary>
        public string ResourceInfo(string name, bool sourceOnly, bool dependenciesOnly)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "请提供物理包名，例如 ui_loading。";
            }
            var snapshot = RevBundleGroups.GetCurrentSnapshot();
            if (!snapshot.Ready)
            {
                return "未挂载版本资源目录，请使用带更新基线的电脑或安卓客户端。";
            }
            foreach (var file in snapshot.Files)
            {
                if (!string.Equals(file.Name, name, StringComparison.Ordinal))
                {
                    continue;
                }
                string title = $"name={file.Name} platform={snapshot.Platform} version={snapshot.Version}";
                if (dependenciesOnly)
                {
                    return title + $"\n直接依赖={string.Join(",", file.Dependencies)}\n全部依赖={string.Join(",", file.AllDependencies)}";
                }
                string source = $"source={file.Source} builtin={file.Builtin} required={file.Required} mounted={file.Mounted} verified={file.Verified}";
                if (sourceOnly)
                {
                    return title + "\n" + source;
                }
                string groups = file.Groups.Length == 0 ? "核心" : string.Join(",", file.Groups);
                return title + "\n" + source + $"\ngroups={groups} size={file.Size} cachedBytes={file.CachedBytes} partialBytes={file.PartialBytes}" +
                    $"\nsha256={file.Sha256}\n直接依赖={string.Join(",", file.Dependencies)}";
            }
            return "当前资源目录没有这个包，请用 热更新/资源目录 核对实际名称。";
        }

        /// <summary>页码从一开始，0 返回完整清单。越界给出当前页数，避免误以为该目录没有内容。</summary>
        private static string Page(string title, List<string> rows, int number)
        {
            int pages = Math.Max(1, (rows.Count + RowsPerPage - 1) / RowsPerPage);
            if (number < 0 || number > pages)
            {
                return $"页码应为 1 到 {pages}，查看全部可传 0。";
            }
            int first = number == 0 ? 0 : (number - 1) * RowsPerPage;
            int end = number == 0 ? rows.Count : Math.Min(first + RowsPerPage, rows.Count);
            var output = new StringBuilder(title);
            output.Append($" rows={rows.Count} page={number}/{pages}");
            for (int i = first; i < end; i++)
            {
                output.Append('\n').Append(rows[i]);
            }
            return output.ToString();
        }
    }
}
#endif
