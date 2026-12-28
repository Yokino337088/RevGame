using System;
using System.Collections.Generic;
using System.Text;
using Revolution;

namespace RevGame.Flow
{
    /// <summary>
    /// 大厅版本维护。和正常更新共享同一把操作锁，统计与核验只读本机。
    /// 只有玩家确认修复才允许下载当前版本的缺失包，不能在启动、切场或战斗中自动发起。
    /// </summary>
    public sealed partial class GameUpdates
    {
        /// <summary>最后一项维护操作决定进度显示位置。正常检查和更新使用 None。</summary>
        private enum ResourceWork
        {
            /// <summary>当前显示联网版本、预览或回退的状态。</summary>
            None,
            /// <summary>读取资源缓存的总量、断点和可安全清理的历史占用。</summary>
            Cache,
            /// <summary>核对当前版本应有的资源文件，不发下载请求。</summary>
            Inspect,
            /// <summary>在已确认的缺口范围内修复当前资源。</summary>
            Repair,
            /// <summary>只清理当前、回退和其他受保护目录均不再使用的历史文件。</summary>
            ClearHistory,
            /// <summary>玩家明确要求从精简包卸下可选资源，保留核心、回退和断点。</summary>
            ClearOptional
        }

        /// <summary>最后一次维护类型，设置页切换时仍由同一个流程实例持有。</summary>
        private ResourceWork _maintenance;
        /// <summary>真实动作名。自动化用它区分相同序号下正在执行的操作。</summary>
        private string _job = "idle";
        /// <summary>跨帧动作结果，接单后为 running，结束后才能据此判断成功、取消或失败。</summary>
        private string _outcome = "idle";
        /// <summary>当前版本的本地核验结果。必须明确确认后才能把它的字节预算交给修复请求。</summary>
        private RevBundleUpdatePlan _repairPlan;
        /// <summary>上一次读取到的资源缓存总字节，已包含断点。未读或失效时显示横线。</summary>
        private long _cacheBytes = -1;
        /// <summary>实际变更已完成、只剩重新统计时，不再接受会让用户误以为可以撤销的取消请求。</summary>
        private bool _finishing;
        /// <summary>资源断点字节，始终是资源缓存总量的子集。</summary>
        private long _partialBytes = -1;
        /// <summary>当前不受任何保留目录占用的历史资源字节。</summary>
        private long _reclaimableBytes = -1;
        /// <summary>只记录框架实际清理返回的字节，未清理时为负数。</summary>
        private long _freedBytes = -1;
        /// <summary>维护操作独立于版本说明，查看缓存不会吞掉上一次下载完成的提示。</summary>
        private string _maintenanceNote = "先检查本机文件，确认后才下载缺少的内容。";

        /// <summary>有候选也能查询本地占用。试运行确认前不允许维护目录。</summary>
        public bool CanInspectCache => Enabled && !Busy && !_delivery.IsTrial;
        /// <summary>修复和清理不与待启用版本抢占本机文件。</summary>
        public bool CanMaintain => CanInspectCache && !Pending;
        /// <summary>只有核验明确发现缺口时才显示修复确认按钮。</summary>
        public bool CanRepair => CanMaintain && _repairPlan != null && _repairPlan.Bytes > 0;
        /// <summary>可回收数量未知或为零时不允许误点清理。</summary>
        public bool CanTrim => CanMaintain && _reclaimableBytes > 0;
        /// <summary>缓存统计只展示分包系统持有的资源，逻辑补丁由自己的版本目录管理。</summary>
        public string CacheSize => Bytes(_cacheBytes);
        /// <summary>已保留、供下次网络请求续传的部分数据。</summary>
        public string PartialSize => Bytes(_partialBytes);
        /// <summary>本次统计中允许释放的旧文件大小，清理完成后重新读取。</summary>
        public string ReclaimableSize => Bytes(_reclaimableBytes);
        /// <summary>展示本机核验结果和维护进度，远端说明不参与本地修复决策。</summary>
        public string MaintenanceNote => Plain(_maintenanceNote);
        /// <summary>当前是否显示独立的维护进度，用于同时打开 GM 和设置窗口时共享状态。</summary>
        public bool Maintaining => Busy && _maintenance != ResourceWork.None;
        /// <summary>清理或修复已经提交时只等待统计完成，不把“收尾中”画成可取消。</summary>
        public bool Finishing => _finishing;
        /// <summary>回执中的缓存值来自后台查询，UI 不按帧遍历磁盘。</summary>
        public bool HasRepairPlan => _repairPlan != null;
        /// <summary>已经查询到本机有变化的版本，允许打开方法与资源明细。</summary>
        public bool HasChanges => _plan?.Available == true;
        /// <summary>复用更新的三类预算格式。修复当前资源不会重新发布或下载规则。</summary>
        public string RepairSizes => _repairPlan == null ? string.Empty :
            Breakdown(_repairPlan.CoreBytes, _repairPlan.InstalledBytes, 0, _repairPlan.Bytes);

        /// <summary>使用稳定的两行显示，避免四个大小值挤占更新说明。已装玩法包含玩家已有的可选文件。</summary>
        private static string Breakdown(long core, long installed, long code, long total)
        {
            return $"核心 {Bytes(core)}    已装玩法 {Bytes(installed)}\n逻辑 {Bytes(code)}    合计 {Bytes(total)}";
        }

        /// <summary>更新摘要只按这一台设备的实际目录统计。缓存命中或恢复内置也会改变内容。</summary>
        private string UpdateSummary()
        {
            int needed = 0;
            int optional = 0;
            foreach (var item in _plan.Changes)
            {
                if (!item.Required)
                {
                    optional++;
                }
                else if (item.Bytes > 0)
                {
                    needed++;
                }
            }
            string installed = needed > 0 ? $"需补 {needed} 个资源包" : "资源无需下载";
            string deferred = optional > 0 ? $"，{optional} 个按需保留" : "";
            return $"{installed}，{_plan.ChangedMethods} 条逻辑变化{deferred}。\n{_target.notes}";
        }

        /// <summary>每次操作先换代，旧确认即使仍在弹窗队列里也不能提交本次计划。</summary>
        private void StartRequest(string job, ResourceWork maintenance = ResourceWork.None)
        {
            ++OperationId;
            Busy = true;
            _job = job;
            _outcome = "running";
            _maintenance = maintenance;
            _cancel = false;
            _lastPercent = -1;
            _freedBytes = -1;
            if (maintenance != ResourceWork.Repair && maintenance != ResourceWork.Cache)
            {
                _repairPlan = null;
            }
        }

        /// <summary>文件实际发生变化后，旧的下载量与弹窗许可均失效。重新检查才能继续。</summary>
        private void DropPlan()
        {
            _target = null;
            _plan = null;
            _repairPlan = null;
        }

        /// <summary>清理、修复、版本下载和回退都会影响受保护的资源，不能继续显示过期的磁盘数字。</summary>
        private void ForgetCacheStats()
        {
            _cacheBytes = -1;
            _partialBytes = -1;
            _reclaimableBytes = -1;
        }

        /// <summary>取消与下载进度分别送给发起它的页面，不覆盖另一个页面仍需展示的信息。</summary>
        private void SetProgressMessage(string message)
        {
            if (_maintenance == ResourceWork.None)
            {
                _message = message;
            }
            else
            {
                _maintenanceNote = message;
            }
        }

        /// <summary>只统计本机资源缓存，允许有待启用版本。此入口不访问版本索引。</summary>
        public string InspectCache()
        {
            return BeginMaintenance(ResourceWork.Cache);
        }

        /// <summary>主动复核当前版核心与已装玩法所需的外部文件，完整核对摘要，只列出缺口，不下载。</summary>
        public string CheckRepair()
        {
            return BeginMaintenance(ResourceWork.Inspect);
        }

        /// <summary>仅在玩家或 GM 已明确核对缺口后修复，未安装组仍按需获取。</summary>
        public string RepairInstalled()
        {
            return BeginMaintenance(ResourceWork.Repair);
        }

        /// <summary>清理未使用的历史资源。由交付会话提供需要保护的清单，业务不自行删除文件。</summary>
        public string ClearHistoryCache()
        {
            return BeginMaintenance(ResourceWork.ClearHistory);
        }

        /// <summary>卸下精简包当前非保护的可选文件，不能同时删除正在使用的核心覆盖。</summary>
        public string ClearOptional()
        {
            return BeginMaintenance(ResourceWork.ClearOptional);
        }

        /// <summary>检查资格后先占用同一会话，再异步读取或维护。拒绝时保留原下载的进度和确认对象。</summary>
        private string BeginMaintenance(ResourceWork action)
        {
            if (!Available() || !CanInspectCache || (action != ResourceWork.Cache && !CanMaintain))
            {
                return Refuse();
            }
            if (action == ResourceWork.Repair && !CanRepair)
            {
                return "请先检查修复并核对本机缺少的资源大小。";
            }
            if (action == ResourceWork.ClearOptional && !CanClear)
            {
                return "只有空闲大厅的精简包能清理可选资源。";
            }
            StartRequest(action.ToString(), action);
            if (action == ResourceWork.Cache)
            {
                // 统计上次关闭后可能已经变化的磁盘，旧数字不能当成当前仍可清理的承诺。
                ForgetCacheStats();
            }
            _maintenanceNote = action switch
            {
                ResourceWork.Cache => "正在统计本机资源缓存…",
                ResourceWork.Inspect => "正在校验核心和已装玩法的外部文件，不会自动下载…",
                ResourceWork.Repair => "正在准备修复当前资源…",
                ResourceWork.ClearHistory => "正在清理不再使用的历史缓存…",
                _ => "正在清理可选资源，保留核心和回退版本…"
            };
            MaintainAsync(action).Forget();
            Changed?.Invoke();
            return Status();
        }

        /// <summary>读取交付会话统计的保护范围，实际释放量另取清理回执，不能直接拿估算值当结果。</summary>
        private async RevTask ReadCacheAsync()
        {
            var stats = await _delivery.GetCacheStatsAsync();
            if (_cancel || !Ready)
            {
                throw new OperationCanceledException();
            }
            _cacheBytes = stats.Bytes;
            _partialBytes = stats.PartialBytes;
            _reclaimableBytes = stats.ReclaimableBytes;
        }

        /// <summary>
        /// 核验、修复、清理各自成一次操作。修复提交前仍由资源系统重算缺口，超过同意的字节数就停止。
        /// 保留历史和断点的集合由框架统一判定。无论失败、取消还是离场都等框架收尾后才归还操作权。
        /// </summary>
        private async RevTask MaintainAsync(ResourceWork action)
        {
            bool Stop() => _cancel || !Ready;
            bool mutate = action == ResourceWork.Repair || action == ResourceWork.ClearHistory || action == ResourceWork.ClearOptional;
            try
            {
                if (action == ResourceWork.Cache)
                {
                    await ReadCacheAsync();
                    _maintenanceNote = Pending ? "有待启用版本。重启或撤销后才能清理和修复。" : "只统计资源缓存，断点已计入总量。";
                }
                else if (action == ResourceWork.Inspect)
                {
                    var plan = await RevBundleGroups.PlanRepairAsync(Stop);
                    if (Stop())
                    {
                        throw new OperationCanceledException();
                    }
                    _repairPlan = plan;
                    _maintenanceNote = plan.Bytes == 0 ? "当前所需的外部资源已核对，无需下载。" : "发现缺少或损坏的资源。请核对明细和大小后再修复。";
                }
                else
                {
                    long approved = _repairPlan?.Bytes ?? 0;
                    DropPlan();
                    ForgetCacheStats();
                    if (action == ResourceWork.Repair)
                    {
                        await RevBundleGroups.RepairInstalledAsync(Progress, Stop, approved);
                        _maintenanceNote = "当前资源已修复。已加载的画面请重启后复查。";
                    }
                    else
                    {
                        _freedBytes = action == ResourceWork.ClearHistory
                            ? await _delivery.ClearUnusedAsync(Stop)
                            : await _delivery.ClearOptionalAsync(Stop);
                        _maintenanceNote = $"清理完成，移除的资源文件共 {Bytes(_freedBytes)}。";
                    }
                    // 本次维护已提交。统计失败不能反过来把真实完成的清理报告成失败。
                    if (!Stop())
                    {
                        _finishing = true;
                        Changed?.Invoke();
                        try
                        {
                            await ReadCacheAsync();
                        }
                        catch (Exception error)
                        {
                            RevLog.Warn("维护完成，缓存占用稍后再查。" + error.Message, "RevPatch");
                        }
                    }
                }
                _outcome = "completed";
            }
            catch (OperationCanceledException)
            {
                _outcome = "cancelled";
                _maintenanceNote = mutate ? "维护已停止，已完成的文件操作会保留。请重新检查本机状态。" : "已取消本次本地检查。";
            }
            catch (Exception error)
            {
                _outcome = "failed";
                _maintenanceNote = Explain(error);
                RevLog.Warn(error.Message, "RevPatch");
            }
            finally
            {
                _finishing = false;
                if (mutate)
                {
                    _message = _maintenanceNote + " 更新前请重新检查版本。";
                }
                Busy = false;
                if (!_disposed)
                {
                    Changed?.Invoke();
                }
            }
        }

        /// <summary>只在点击明细时整理完整清单。名字来自已核验目录，展示不改变任何下载计划。</summary>
        public string ChangeDetails(bool repair)
        {
            if (repair)
            {
                if (_repairPlan == null)
                {
                    return MaintenanceNote + "\n检查修复逐个核对当前版必需的外部文件，不会自动下载。"
                        + "\n清理历史保留当前和上个可用版本，不清除断点。"
                        + (RevBundleGroups.Enabled ? "\n清理可选会卸下非保护的已装玩法文件。" : string.Empty);
                }
                var rows = new StringBuilder(MaintenanceNote);
                rows.Append('\n').Append(RepairSizes);
                DescribeFiles(rows, _repairPlan.Changes);
                return rows.ToString();
            }
            if (!HasChanges)
            {
                string diagnostic = string.IsNullOrEmpty(StartupError) || Message.Contains(StartupError)
                    ? string.Empty : "\n启动诊断 " + StartupError;
                return Message + diagnostic + "\n检查更新只查签名清单，确认后才下载。"
                    + "\n核心包含正式加载画面、大厅和第一章。"
                    + "\n已装玩法只补需要的文件，未安装的内容仍按需下载。"
                    + "\n新版本在下次启动时启用。";
            }

            var output = new StringBuilder(Sizes);
            foreach (string id in _plan.ChangedIds)
            {
                output.Append("\n逻辑   ").Append(id);
            }
            DescribeFiles(output, _plan.Changes);
            if (!string.IsNullOrWhiteSpace(_target.notes))
            {
                output.Append("\n更新说明\n").Append(Plain(_target.notes));
            }
            return output.ToString();
        }

        /// <summary>列出每个逻辑包。下载器已把相同内容的预算归到唯一条目，统计临时空间时也只取这些非零值。</summary>
        private static void DescribeFiles(StringBuilder output, IEnumerable<RevBundleChange> files)
        {
            var sizes = new List<long>();
            var rows = new StringBuilder();
            foreach (var item in files)
            {
                bool core = item.Groups.Length == 0;
                string kind = core ? "核心" : item.Required ? "已装" : "按需";
                string use = !item.Required ? "本次跳过" :
                    item.Bytes > 0 ? Bytes(item.Bytes) : item.Builtin ? "使用内置" : "内容复用";
                rows.Append('\n').Append(kind).Append("   ").Append(item.Name).Append("   ").Append(use);
                if (item.Bytes > 0)
                {
                    sizes.Add(item.Bytes);
                }
            }
            if (sizes.Count > 0)
            {
                long space = RevBundleStorage.RequiredSpaceBytes(sizes.ToArray());
                output.Append("\n资源预留空间 ").Append(Bytes(space)).Append("，含临时文件");
            }
            output.Append(rows);
        }

        /// <summary>GM 同时返回原始字节和简短状态。负数仅表示还没有查询本机缓存。</summary>
        private string StatusDetails()
        {
            long core = _plan?.CoreBytes ?? 0;
            long installed = _plan?.InstalledBytes ?? 0;
            long code = _plan?.CodeBytes ?? 0;
            return $"coreBytes={core} installedBytes={installed} codeBytes={code} totalBytes={_plan?.TotalBytes ?? 0} " +
                $"canRepair={CanRepair} repairCoreBytes={_repairPlan?.CoreBytes ?? 0} repairInstalledBytes={_repairPlan?.InstalledBytes ?? 0} " +
                $"repairBytes={_repairPlan?.Bytes ?? 0} cacheBytes={_cacheBytes} partialBytes={_partialBytes} " +
                $"reclaimableBytes={_reclaimableBytes} freedBytes={_freedBytes} " +
                (_maintenance == ResourceWork.None ? Message : MaintenanceNote);
        }
    }
}
