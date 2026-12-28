// ============================================================
// RevBundleGroups.Storage.cs —— 检查实际写入卷的可用容量，清理时只操作当前下载目录内能确认为资源的文件。
// 位置：Assets/Revolution/Runtime/RevResourceSystem/Facade
// 清理从联合版本管理器取得受保护目录，不能用文件日期或已有磁盘大小猜测哪个版本仍在使用。
// ============================================================
using System;
using System.Collections.Generic;
using System.IO;

namespace Revolution
{
    /// <summary>资源下载目录统计，不包含安装包、离线转码缓存、代码文件或玩家存档。</summary>
    public sealed class RevBundleCacheStats
    {
        /// <summary>当前管理的 AB、校验记录和断点文件合计字节数。清理后返回剩余量。</summary>
        public readonly long Bytes;
        /// <summary>断点、传输段及其偏移记录所占的字节，已计入总量。</summary>
        public readonly long PartialBytes;
        /// <summary>排除活动、回退和待启用目录后，可按未引用缓存清理的完整文件与校验记录字节。</summary>
        public readonly long ReclaimableBytes;
        /// <summary>本次实际移除的文件长度合计，不等于文件系统分配块数或整个卷的空闲增量。</summary>
        public readonly long FreedBytes;

        /// <summary>只公开汇总值，不允许外部利用待清理路径操作文件。</summary>
        internal RevBundleCacheStats(long bytes, long partial, long reclaimable, long freed)
        {
            Bytes = bytes;
            PartialBytes = partial;
            ReclaimableBytes = reclaimable;
            FreedBytes = freed;
        }
    }

    /// <summary>正式下载、手动修复和设置页清理共享同一把资源操作锁。</summary>
    public static partial class RevBundleGroups
    {
#if UNITY_5_3_OR_NEWER && (UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR))
        /// <summary>按真实目录查询当前 Windows 用户可用字节，支持卷挂载点及用户配额。</summary>
        [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = System.Runtime.InteropServices.CharSet.Unicode,
            ExactSpelling = true, SetLastError = true)]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool GetDiskFreeSpace(string directory, out ulong available, out ulong total, out ulong free);
#endif

        /// <summary>检查刚刚建好的实际目标目录，不能拿工作目录、系统盘或全机总盘容量代替可写卷。</summary>
        private static long AvailableBytes(string directory)
        {
#if UNITY_5_3_OR_NEWER && UNITY_ANDROID && !UNITY_EDITOR
            using (var stat = new UnityEngine.AndroidJavaObject("android.os.StatFs", directory))
            {
                return stat.Call<long>("getAvailableBytes");
            }
#elif UNITY_5_3_OR_NEWER && (UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR))
            if (!GetDiskFreeSpace(directory, out ulong available, out _, out _))
            {
                throw new IOException("无法读取下载目录的可用空间，Windows 错误 " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            }
            return available > long.MaxValue ? long.MaxValue : (long)available;
#else
            // 非 Windows 编辑器及工具环境选择实际路径所在的最长挂载点，避免跨卷误算。
            DriveInfo selected = null;
            string path = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var drive in DriveInfo.GetDrives())
            {
                string prefix = drive.Name.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (path.StartsWith(prefix, StringComparison.Ordinal) && (selected == null || selected.Name.Length < drive.Name.Length))
                {
                    selected = drive;
                }
            }
            return selected?.AvailableFreeSpace ?? -1;
#endif
        }

        /// <summary>下载队列已经排除已验证文件并按摘要去重，只有这些缺口进入总量与临时空间预算。</summary>
        private static void CheckDownloadSpace(List<RevBundleFile> pending)
        {
            var sizes = new long[pending.Count];
            for (int i = 0; i < sizes.Length; i++)
            {
                sizes[i] = pending[i].size;
            }
            RevBundleStorage.VerifyFreeSpace(AvailableBytes(_folder), sizes);
        }

        /// <summary>工作线程在资源操作锁内建立一次扫描结果，清理前仍会重读文件属性。</summary>
        private sealed class CacheSelection
        {
            /// <summary>普通清理只选未被引用的完整缓存，可选组清理只选玩家本次明确移除的内容。</summary>
            internal readonly List<FileInfo> Files = new List<FileInfo>();
            /// <summary>保留的安装意图。普通历史清理不会改写此记录。</summary>
            internal HashSet<string> Remaining;
            /// <summary>扫描到的本模块管理字节数。</summary>
            internal long Bytes;
            /// <summary>续传中的文件和偏移标记只统计，不在此处回收。</summary>
            internal long Partial;
            /// <summary>列入本轮操作的文件大小合计。</summary>
            internal long Selected;
        }

        /// <summary>计算活动版以外仍有引用的内容。空字符串明确代表内置版本，缺失或损坏的保护信息会拒绝清理。</summary>
        private static HashSet<string> ProtectedFiles(string[] catalogs)
        {
            if (catalogs == null)
            {
                throw new InvalidDataException("缺少待启用和可回退版本的保护信息");
            }
            var protectedFiles = new HashSet<string>(StringComparer.Ordinal);
            foreach (string envelope in catalogs)
            {
                if (envelope == null)
                {
                    throw new InvalidDataException("受保护的版本目录不可读取");
                }
                // 保护信息来自上层已验证的联合日志，资源信封仍要独立验签并核对协议。
                var plan = envelope.Length == 0 ? _updateBase : Verify(envelope);
                foreach (var file in plan.files)
                {
                    protectedFiles.Add(file.sha256);
                }
            }
            return protectedFiles;
        }

        /// <summary>只认下载器自己生成的文件名。未知后缀和链接均不跟随，也不递归访问子目录。</summary>
        private static bool ManagedCacheFile(FileInfo file, out string hash, out bool partial)
        {
            hash = null;
            partial = false;
            if (file.Name.Length <= 64 || (file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            {
                return false;
            }
            string suffix = file.Name.Substring(64);
            partial = suffix == ".ab.part" || suffix == ".ab.part.range" || suffix == ".ab.part.range.offset";
            if (!partial && suffix != ".ab" && suffix != ".ab.verified")
            {
                return false;
            }
            hash = file.Name.Substring(0, 64);
            return RevBundleCatalog.IsHash(hash);
        }

        /// <summary>拒绝通过缓存目录的符号链接或目录联接把清理引到下载区之外。</summary>
        private static void RequireCacheDirectory(DirectoryInfo directory)
        {
            directory.Refresh();
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0 ||
                (directory.Parent != null && (directory.Parent.Attributes & FileAttributes.ReparsePoint) != 0))
            {
                throw new IOException("资源缓存目录为链接，已停止清理");
            }
        }

        /// <summary>确定本次可移除的内容。按摘要保护共享文件，即使同一内容在新旧目录使用了不同的包名。</summary>
        private static CacheSelection SelectCache(string[] catalogs, bool removeOptional)
        {
            var selected = new CacheSelection();
            var plan = _activeV2;
            var keep = ProtectedFiles(catalogs);
            var removable = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in plan.files)
            {
                // 普通清理保护当前目录的所有文件。玩家主动移除可选组时，核心、跨组共享包仍须保留。
                if (removeOptional && file.groups.Length == 1 && !UsesBuiltin(file))
                {
                    removable.Add(file.sha256);
                }
                else
                {
                    keep.Add(file.sha256);
                }
            }
            if (removeOptional)
            {
                removable.ExceptWith(keep);
                selected.Remaining = new HashSet<string>(plan.Installed, StringComparer.Ordinal);
                foreach (var file in plan.files)
                {
                    if (removable.Contains(file.sha256))
                    {
                        selected.Remaining.ExceptWith(file.groups);
                    }
                }
            }
            var directory = new DirectoryInfo(_folder);
            if (!directory.Exists)
            {
                return selected;
            }
            RequireCacheDirectory(directory);
            foreach (var file in directory.EnumerateFiles())
            {
                if (!ManagedCacheFile(file, out string hash, out bool partial))
                {
                    continue;
                }
                selected.Bytes = checked(selected.Bytes + file.Length);
                if (partial)
                {
                    selected.Partial = checked(selected.Partial + file.Length);
                    continue;
                }
                if (removeOptional ? removable.Contains(hash) : !keep.Contains(hash))
                {
                    selected.Files.Add(file);
                    selected.Selected = checked(selected.Selected + file.Length);
                }
            }
            return selected;
        }

        /// <summary>只清理扫描时已确认且未发生变化的普通文件。临时传输段、当前版本和受保护版本均不触碰。</summary>
        private static long RemoveSelected(CacheSelection selection)
        {
            long freed = 0;
            if (selection.Files.Count == 0)
            {
                return freed;
            }
            RequireCacheDirectory(new DirectoryInfo(_folder));
            foreach (var file in selection.Files)
            {
                long length = file.Length;
                long ticks = file.LastWriteTimeUtc.Ticks;
                file.Refresh();
                if (!file.Exists || file.Length != length || file.LastWriteTimeUtc.Ticks != ticks ||
                    !ManagedCacheFile(file, out _, out bool partial) || partial)
                {
                    continue;
                }
                file.Delete();
                freed = checked(freed + length);
            }
            return freed;
        }

        /// <summary>只读统计当前下载区。调用者必须提供回退、待启用、试运行版本的资源信封，空数组表示没有额外引用。</summary>
        public static async RevTask<RevBundleCacheStats> GetCacheStatsAsync(string[] protectedCatalogs)
        {
            BeginCatalogOperation();
            try
            {
                CacheSelection selection = null;
                await RevOfflineBundles.DiskAsync(() => selection = SelectCache(protectedCatalogs, false));
                return new RevBundleCacheStats(selection.Bytes, selection.Partial, selection.Selected, 0);
            }
            finally
            {
                Busy = false;
            }
        }

        /// <summary>按最新保护信息回收无引用的完整缓存。在实际删除开始之前允许取消，开始后等待清理收尾再返回。</summary>
        public static async RevTask<RevBundleCacheStats> ClearUnusedAsync(string[] protectedCatalogs, Func<bool> cancel)
        {
            BeginCatalogOperation();
            try
            {
                CheckCancel(cancel);
                CacheSelection selection = null;
                await RevOfflineBundles.DiskAsync(() => selection = SelectCache(protectedCatalogs, false));
                CheckCancel(cancel);
                long freed = 0;
                await RevOfflineBundles.DiskAsync(() => freed = RemoveSelected(selection));
                return new RevBundleCacheStats(selection.Bytes - freed, selection.Partial, selection.Selected - freed, freed);
            }
            finally
            {
                Busy = false;
            }
        }

        /// <summary>只供稳定且空闲的 Lite 会话调用。先撤回受影响组的安装意图和路由，再回收非共享、非保护的可选文件。</summary>
        public static async RevTask<long> ClearOptionalAsync(string[] protectedCatalogs, Func<bool> cancel)
        {
            BeginCatalogOperation();
            try
            {
                if (_updateFull)
                {
                    throw new InvalidOperationException("完整包不能清除运行所需的可选资源");
                }
                CheckCancel(cancel);
                CacheSelection selection = null;
                await RevOfflineBundles.DiskAsync(() => selection = SelectCache(protectedCatalogs, true));
                CheckCancel(cancel);
                var plan = _activeV2;
                if (!plan.Installed.SetEquals(selection.Remaining))
                {
                    var remaining = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var file in plan.files)
                    {
                        if (Required(file, false, selection.Remaining) && Routes.TryGetValue(file.name, out string path))
                        {
                            remaining.Add(file.name, path);
                        }
                    }
                    // 从此处起按一次用户操作收尾。先完整保存意图，写入失败不能触发删除。
                    await RevOfflineBundles.DiskAsync(() => SaveGroups(plan, selection.Remaining));
                    plan.Installed = selection.Remaining;
                    plan.Mounted = remaining;
                    Routes = remaining;
                }
                long freed = 0;
                await RevOfflineBundles.DiskAsync(() => freed = RemoveSelected(selection));
                return freed;
            }
            finally
            {
                Busy = false;
            }
        }
    }
}
