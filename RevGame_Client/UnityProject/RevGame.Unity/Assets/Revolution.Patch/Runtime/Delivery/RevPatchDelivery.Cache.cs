using System;
using System.Collections.Generic;

namespace Revolution
{
    /// <summary>缓存维护与版本下载由同一个会话串行安排。不得根据 UI 的版本号猜测哪些对象还能删除。</summary>
    public sealed partial class RevPatchDelivery
    {
        /// <summary>离线核对历史清单。任意受保护的版本无法验签，整次清理停止。</summary>
        private async RevTask<string[]> ProtectedResourcesAsync()
        {
            var journal = _journal.Copy();
            var result = new List<string>();
            await RevPatchStore.Background(() =>
            {
                var versions = new HashSet<string>(StringComparer.Ordinal);
                foreach (string key in new[] { journal.previous, journal.pending, journal.trial })
                {
                    if (string.IsNullOrEmpty(key) || !versions.Add(key))
                    {
                        continue;
                    }
                    // 资源回到原包、纯逻辑或局域网版本都要保护安装基线上的历史组。
                    var release = key == RevPatchStore.BuiltinKey ? _trust.Builtin : _store.Open(key).Release;
                    result.Add(release.resourceVersion == _trust.Builtin.resourceVersion ? string.Empty : release.resources);
                }
            });
            return result.ToArray();
        }

        /// <summary>仅查看 AB 占用。允许存在待启用版本，不能因此使界面已显示的下载计划失效。</summary>
        public async RevTask<RevBundleCacheStats> GetCacheStatsAsync()
        {
            RequireIdle(true);
            Busy = true;
            try
            {
                var keep = await ProtectedResourcesAsync();
                return await RevBundleGroups.GetCacheStatsAsync(keep);
            }
            finally
            {
                Busy = false;
            }
        }

        /// <summary>只回收当前版和上一稳定版都不需要的资源对象，不改变任何启动指针。</summary>
        public RevTask<long> ClearUnusedAsync(Func<bool> cancel = null)
        {
            return ClearResourcesAsync(false, cancel);
        }

        /// <summary>按玩家确认撤销可选组安装意图，已有核心覆盖和用于回退的文件保持可用。</summary>
        public RevTask<long> ClearOptionalAsync(Func<bool> cancel = null)
        {
            return ClearResourcesAsync(true, cancel);
        }

        /// <summary>作废上一次下载报价，防止玩家按清理前的大小授权另一笔下载。</summary>
        private async RevTask<long> ClearResourcesAsync(bool optional, Func<bool> cancel)
        {
            RequireIdle(false);
            RevPatchTransfer.CheckCancel(cancel);
            Busy = true;
            _checked = null;
            try
            {
                var keep = await ProtectedResourcesAsync();
                RevPatchTransfer.CheckCancel(cancel);
                if (optional)
                {
                    return await RevBundleGroups.ClearOptionalAsync(keep, cancel);
                }
                var stats = await RevBundleGroups.ClearUnusedAsync(keep, cancel);
                return stats.FreedBytes;
            }
            finally
            {
                Busy = false;
            }
        }
    }
}
