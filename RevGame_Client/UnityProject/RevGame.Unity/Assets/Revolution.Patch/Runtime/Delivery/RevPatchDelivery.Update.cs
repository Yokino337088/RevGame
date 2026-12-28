using System;
using System.Collections.Generic;
using System.IO;

namespace Revolution
{
    /// <summary>按一次检查、一次提交串联代码和资源下载。手动检查不会自动下载任何业务对象。</summary>
    public sealed partial class RevPatchDelivery
    {
        /// <summary>
        /// 新的联合版可以使用和安装包相同的资源内容。Lite 在上一版新装过的章节仍需准备，不能直接跳过。
        /// 只有本机和目标都在内置资源上时，才可以只检查方法。主动回退走历史快照，不在这里访问网络。
        /// </summary>
        private bool NeedsResourcePlan(RevPatchRelease target)
        {
            return target.resourceVersion != _trust.Builtin.resourceVersion ||
                (RevBundleGroups.UsesCatalogV2 && target.resourceVersion != _current.resourceVersion);
        }

        /// <summary>只查宿主固定的线上地址，返回可显示的版本差异和预计下载量。调用方决定是否继续。</summary>
        public RevTask<RevPatchUpdate> CheckAsync(Func<bool> cancel = null)
        {
            return CheckSourceAsync(_trust.Latest, false, cancel);
        }

        /// <summary>只接受测试包允许的局域网地址和独立预览签名，不会修改正常渠道的请求地址。</summary>
        public RevTask<RevPatchUpdate> CheckPreviewAsync(string url, Func<bool> cancel = null)
        {
            return CheckSourceAsync(url, true, cancel);
        }

        /// <summary>只取一次签名指针。后续下载绑定这一份目录，分支在点击确认期间推进也不会混入新版对象。</summary>
        private async RevTask<RevPatchUpdate> CheckSourceAsync(string url, bool preview, Func<bool> cancel)
        {
            RequireIdle(false);
            Busy = true;
            LastError = string.Empty;
            _checked = null;
            try
            {
                if (preview)
                {
                    _trust.PreviewUrl(url);
                }
                byte[] envelope = await RevPatchTransfer.IndexAsync(url, cancel);
                RevPatchDocument document = null;
                await RevPatchStore.Background(() =>
                {
                    document = _trust.Read(envelope, preview, url);
                    // 只有说明文档变动时不会重签资源。首次安装的基线可能比同一份内容的发布时间更新。
                    // 仅将已验签、完全等同内置、从未接受云端补丁的旧说明视为“无变化”。
                    // 不移动高水位，不写任何指针；有变化的候选在检查和提交时仍需两次通过批次检查。
                    bool oldNotice = !preview && IsBuiltin && _journal.generation == 0 &&
                        document.Release.generation < _current.generation &&
                        document.Release.codeVersion == _current.codeVersion &&
                        document.Release.resourceVersion == _current.resourceVersion;
                    if (!oldNotice)
                    {
                        _journal.CheckOrder(document, _trust.Builtin);
                    }
                });
                RevPatchTransfer.CheckCancel(cancel);
                var target = document.Release;
                var changed = new List<string>();
                for (int i = 0; i < target.files.Length; i++)
                {
                    if (target.files[i].sha256 != _current.files[i].sha256)
                    {
                        changed.Add(target.files[i].id);
                    }
                }

                // 比较的是整版内容。退回某个内置方法也属于有效的更新，即使没有一个文件需要下载。
                bool available = changed.Count > 0 || target.resourceVersion != _current.resourceVersion;
                RevBundleUpdatePlan resources = null;
                long codeBytes = 0;
                if (available)
                {
                    if (NeedsResourcePlan(target))
                    {
                        resources = await RevBundleGroups.PlanUpdateDetailsAsync(target.resources, target.resourceVersion, cancel);
                    }
                    await RevPatchStore.Background(() => codeBytes = FindMissing(target, null));
                    RevPatchTransfer.CheckCancel(cancel);
                }
                _checked = new RevPatchUpdate(document, available, changed, codeBytes, resources);
                return _checked;
            }
            catch (Exception exception)
            {
                LastError = exception is OperationCanceledException ? string.Empty : exception.Message;
                throw;
            }
            finally
            {
                Busy = false;
            }
        }

        /// <summary>计算缺失文件清单。检查和下载分别运行，防止两次点击之间目录被清理或另一操作补齐了缓存。</summary>
        private long FindMissing(RevPatchRelease target, List<RevPatchFile> missing)
        {
            long count = 0;
            foreach (var file in _store.Changes(target))
            {
                if (_store.ReadPatch(file) == null)
                {
                    count += file.size;
                    missing?.Add(file);
                }
            }
            return count;
        }

        /// <summary>
        /// 下载到独立的内容缓存。两种对象均验收通过后才发布待启用指针。
        /// progress 接收已完成和合计字节。取消抛 OperationCanceledException，已完成的文件下次继续复用。
        /// </summary>
        public async RevTask DownloadAsync(RevPatchUpdate update, Action<long, long> progress = null, Func<bool> cancel = null)
        {
            RequireIdle(false);
            if (update == null || !ReferenceEquals(update, _checked) || !update.Available)
            {
                throw new InvalidOperationException("请先检查并确认本次可用的更新");
            }
            Busy = true;
            LastError = string.Empty;
            try
            {
                RevPatchTransfer.CheckCancel(cancel);
                var document = update.Document;
                var target = document.Release;
                _journal.CheckOrder(document, _trust.Builtin);
                var missing = new List<RevPatchFile>();
                long codeBytes = 0;
                await RevPatchStore.Background(() =>
                {
                    _store.Trim(_journal, _current, target);
                    codeBytes = FindMissing(target, missing);
                });
                RevPatchTransfer.CheckCancel(cancel);
                if (codeBytes > update.CodeBytes)
                {
                    throw new IOException("补丁缓存已变化，请重新检查下载量");
                }

                // 先完整验证代码，避免无效程序触发大量资源传输。此时仍由旧程序提供游戏逻辑。
                long completed = 0;
                long total = checked(codeBytes + update.ResourceBytes);
                progress?.Invoke(0, total);
                foreach (var file in missing)
                {
                    string url = target.root + file.sha256 + ".rvp";
                    await RevPatchTransfer.FetchAsync(url, _store.ObjectPath(file), file, done => progress?.Invoke(completed + done, total), cancel);
                    completed += file.size;
                }
                RevPatchTransfer.CheckCancel(cancel);
                await RevPatchStore.Background(() => Prepare(target));
                RevPatchTransfer.CheckCancel(cancel);

                // 目标已内置时无需读取外部资源信封。其余情况必须让资源模块单独验签，不能只信代码发布者。
                if (NeedsResourcePlan(target))
                {
                    long planned = await RevBundleGroups.PlanUpdateAsync(target.resources, target.resourceVersion, cancel);
                    if (planned > update.ResourceBytes)
                    {
                        throw new IOException("已安装资源发生变化，请重新检查下载量");
                    }
                    await RevBundleGroups.StageUpdateAsync(target.resources, target.resourceVersion,
                        (done, size) => progress?.Invoke(completed + done, checked(completed + size)), cancel, update.ResourceBytes);
                    total = checked(completed + planned);
                }

                // 唯一提交点。在此之前取消、断网或退出，所有已落盘内容都只是未激活的缓存。
                RevPatchTransfer.CheckCancel(cancel);
                await RevPatchStore.Background(() => _store.Save(document));
                progress?.Invoke(total, total);
                RevPatchTransfer.CheckCancel(cancel);
                var next = _journal.Copy();
                next.Accept(document);
                next.pending = document.Key;
                Commit(next, "已下载 " + Version(target));
            }
            catch (Exception exception)
            {
                LastError = exception is OperationCanceledException ? string.Empty : exception.Message;
                throw;
            }
            finally
            {
                Busy = false;
            }
        }

        /// <summary>
        /// 仅供宿主授权的开发态预览。必须处于无战斗、无过场的安全位置，前后两版资源均为内置。
        /// 成功后宿主重新打开相关页面，再明确调用 ConfirmReady；未确认退出将按中断处理。
        /// </summary>
        public async RevTask ActivatePreviewAsync(Func<bool> safePoint)
        {
            RequireIdle(true);
            if (!_trust.PreviewEnabled || !Pending || _journal.pending[0] != 'p' ||
                _current.resourceVersion != _trust.Builtin.resourceVersion || safePoint == null)
            {
                throw new InvalidOperationException("只有使用内置资源的待启用局域网版本可以快速预览");
            }
            Busy = true;
            LastError = string.Empty;
            try
            {
                if (!safePoint())
                {
                    throw new InvalidOperationException("请回到空闲大厅后再预览");
                }
                string key = _journal.pending;
                RevPatchDocument document = null;
                RevPatchSet set = null;
                await RevPatchStore.Background(() =>
                {
                    document = _store.Open(key);
                    set = Prepare(document.Release);
                });

                // 验证期间可以切场或取消。再次确认后不再跨帧，整版替换且不触碰任何已加载资源。
                if (!safePoint() || RevBundleGroups.Busy)
                {
                    throw new OperationCanceledException("已离开预览允许的位置，本次补丁仍可在重启时启用");
                }
                BeginTrial();
                RevPatch.Activate(set);
                _current = document.Release;
            }
            catch (Exception exception)
            {
                LastError = exception is OperationCanceledException ? string.Empty : exception.Message;
                throw;
            }
            finally
            {
                Busy = false;
            }
        }
    }
}
