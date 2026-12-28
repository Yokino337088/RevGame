// ============================================================
// RevBundleStorage.cs —— 把并发续传时的临时占用也计入本次写入预算。
// 位置：Assets/Revolution/Runtime/RevResourceSystem/Core
// 输入由正式下载队列按 SHA-256 去重。纯计算方便在云端核对边界，不读取或修改磁盘。
// ============================================================
using System;
using System.IO;

namespace Revolution
{
    /// <summary>资源下载的空间上限计算。单位为字节，正式传输与离线检查使用同一套并行度及容量约定。</summary>
    public static class RevBundleStorage
    {
        /// <summary>最多三个文件同时下载和合并。修改并行度时也要调整临时文件的保守上限。</summary>
        internal const int ParallelFiles = 3;
        /// <summary>每个缺失文件为校验记录和续传偏移标记留两个 4 KiB 的分配单元。</summary>
        private const long EntryReserve = 8192;
        /// <summary>为目录、安装组记录及替换中的临时元数据保留 64 KiB，不算入网络下载量。</summary>
        private const long DirectoryReserve = 65536;

        /// <summary>按实际缺损的、已经去重的完整文件计算预算。空计划无需任何写入空间。</summary>
        public static long RequiredSpaceBytes(long[] sizes)
        {
            if (sizes == null)
            {
                throw new ArgumentNullException(nameof(sizes));
            }
            if (sizes.Length == 0)
            {
                return 0;
            }
            var largest = new long[ParallelFiles];
            try
            {
                checked
                {
                    long bytes = DirectoryReserve;
                    foreach (long size in sizes)
                    {
                        if (size <= 0)
                        {
                            throw new InvalidDataException("下载计划含有非法文件大小");
                        }
                        bytes += size + EntryReserve;
                        // 续传段合并时，旧分片与正在写入的段可能短暂并存。只加同时在途的最大几份。
                        long candidate = size;
                        for (int i = 0; i < largest.Length && candidate > 0; i++)
                        {
                            if (candidate > largest[i])
                            {
                                long previous = largest[i];
                                largest[i] = candidate;
                                candidate = previous;
                            }
                        }
                    }
                    foreach (long extra in largest)
                    {
                        bytes += extra;
                    }
                    return bytes;
                }
            }
            catch (OverflowException error)
            {
                throw new InvalidDataException("下载空间预算超过可表示范围", error);
            }
        }

        /// <summary>在第一条下载请求发出前核对目标目录的可用空间，不足时保留旧版和所有续传记录。</summary>
        public static void VerifyFreeSpace(long availableBytes, long[] sizes)
        {
            long required = RequiredSpaceBytes(sizes);
            if (required == 0)
            {
                return;
            }
            if (availableBytes < 0)
            {
                throw new InvalidDataException("无法确认资源下载目录的可用空间");
            }
            if (availableBytes < required)
            {
                throw new InvalidDataException($"资源下载空间不足，含临时文件至少需要 {required:N0} 字节，可用 {availableBytes:N0} 字节");
            }
        }
    }
}
