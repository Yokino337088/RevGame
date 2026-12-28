// ============================================================
// RevBundleCatalog.cs —— 让一份已验签的 V2 目录同时决定资源地址、依赖和使用权限。
// 位置：Assets/Revolution/Runtime/RevResourceSystem/Core
// 此处不联网、不读磁盘、不调用 Unity。校验失败时丢弃整个候选，不能把新映射和旧依赖拼在一起。
// ============================================================
using System;
using System.Collections.Generic;
using System.IO;

namespace Revolution
{
    /// <summary>目录中一个物理 AB。V1 只列可选文件，V2 同时列出核心文件和直接依赖。</summary>
    [Serializable]
    internal sealed class RevBundleFile
    {
        /// <summary>物理包名，供映射和依赖表查找，不作为下载缓存路径。</summary>
        public string name;
        /// <summary>原始发布文件的十六进制 SHA-256，也是唯一允许的本地缓存文件名主体。</summary>
        public string sha256;
        /// <summary>原始发布文件字节数，不含 APK 离线压缩或内部缓存的转换。</summary>
        public long size;
        /// <summary>可取得这个包的所有组。显式空数组表示 Lite 也必须可离线读取。</summary>
        public string[] groups;
        /// <summary>V2 的直接依赖。没有依赖也要明确提供空数组，禁止回落到旧的主清单。</summary>
        public string[] dependencies;
        /// <summary>仅在本次运行有效的校验记录，使用 UTC 文件写入时间识别磁盘上的变化。</summary>
        [NonSerialized] public long verifiedTicks;
    }

    /// <summary>一次构建、只读使用的目录索引。输入数组由反序列化这一批目录的调用方独占。</summary>
    internal sealed class RevBundleCatalog
    {
        /// <summary>按本地加载器所用的原始物理名称建立索引。新增包不能依赖旧目录的排列。</summary>
        internal readonly Dictionary<string, RevBundleFile> Files = new Dictionary<string, RevBundleFile>(StringComparer.Ordinal);
        /// <summary>用于比较能力范围和恢复已安装组，集合内只包含业务可选组。</summary>
        internal readonly SortedSet<string> Groups = new SortedSet<string>(StringComparer.Ordinal);
        /// <summary>先间接依赖、后直接依赖，同一个包在每条引用链上只需要取得一次。</summary>
        private readonly Dictionary<string, string[]> _closures = new Dictionary<string, string[]>(StringComparer.Ordinal);
        /// <summary>与本目录同一版的只读逻辑地址表。</summary>
        internal readonly RevResMap Map;
        /// <summary>区分 Android 和 Windows 的独立平台目录。</summary>
        internal readonly string Platform;
        /// <summary>压缩格式含头部最大 384 KiB。Base64 本身不能先触发无界内存分配。</summary>
        private const int MaxPackedBytes = 384 * 1024;
        /// <summary>限制展开后的映射正文大小，先检查头部，再由正式 RVMP 解码器复验。</summary>
        private const int MaxMapBytes = 8 * 1024 * 1024;
        /// <summary>限制单个候选中同时驻留的传递依赖项数，避免密集图的二次膨胀。</summary>
        private const int MaxClosureItems = 262144;

        /// <summary>构造索引时先核对图，再允许映射引用其成员。兼容比较以本机安装基线为准。</summary>
        private RevBundleCatalog(string platform, string packedMap, RevBundleFile[] files, RevBundleCatalog baseline)
        {
            if ((platform != "PC" && platform != "Android") || (baseline != null && baseline.Platform != platform))
            {
                throw new InvalidDataException("资源目录平台与安装包不匹配");
            }
            Platform = platform;
            CollectFiles(files);
            BuildDependencies(files);
            Map = ReadMap(packedMap);
            if (baseline != null)
            {
                if (!Groups.SetEquals(baseline.Groups))
                {
                    throw new InvalidDataException("已知下载组发生变化，请升级客户端");
                }
                // 允许旧逻辑地址换到另一个包，必须让原来能打开它的每个入口仍然取得完整依赖。
                baseline.Map.RequireCoverage(Map, (before, after) => Covers(Files[after].groups, baseline.Files[before].groups));
            }
        }

        /// <summary>返回完全独立的已验证候选，任何错误都抛给交付层。本方法本身不替代资源清单验签。</summary>
        internal static RevBundleCatalog Create(string platform, string packedMap, RevBundleFile[] files, RevBundleCatalog baseline = null)
        {
            return new RevBundleCatalog(platform, packedMap, files, baseline);
        }

        /// <summary>只认小写 ASCII 物理包名。组名可以有大写字母，但必须以字母开头。</summary>
        private static bool IsName(string value, bool group)
        {
            if (string.IsNullOrEmpty(value) || value.Length > (group ? 64 : 128))
            {
                return false;
            }
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if ((c >= 'a' && c <= 'z') || (group && c >= 'A' && c <= 'Z'))
                {
                    continue;
                }
                if ((group && i == 0) || ((c < '0' || c > '9') && c != '-' && c != '_'))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>只接受 SHA-256 的小写十六进制文本，禁止文件名携带路径、扩展名或字符转义。</summary>
        internal static bool IsHash(string value)
        {
            if (value == null || value.Length != 64)
            {
                return false;
            }
            foreach (char c in value)
            {
                if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f'))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>先统一验证列表顺序和容量，后面才能用序号比较和二分查找，不接受重复成员。</summary>
        private static void CheckNames(string[] names, bool group, string owner)
        {
            if (names == null || names.Length > (group ? 64 : 1024))
            {
                throw new InvalidDataException("下载组或依赖数组缺失、超限 " + owner);
            }
            for (int i = 0; i < names.Length; i++)
            {
                if (!IsName(names[i], group) || (i > 0 && string.CompareOrdinal(names[i - 1], names[i]) >= 0))
                {
                    throw new InvalidDataException("下载组或依赖名非法、重复或未排序 " + owner);
                }
            }
        }

        /// <summary>核心对所有组可用。可选依赖必须覆盖使用方的每一个组，且不能被核心反向引用。</summary>
        private static bool Covers(string[] provider, string[] required)
        {
            if (provider.Length == 0)
            {
                return true;
            }
            if (required.Length == 0)
            {
                return false;
            }
            foreach (string group in required)
            {
                if (Array.BinarySearch(provider, group, StringComparer.Ordinal) < 0)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>顺序读完全部发布记录。相同内容可以复用一份物理文件，但相同摘要不允许有两个大小。</summary>
        private void CollectFiles(RevBundleFile[] files)
        {
            if (files == null || files.Length == 0 || files.Length > 4096)
            {
                throw new InvalidDataException("资源目录缺少文件或超过 4096 个物理包");
            }
            var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
            long total = 0;
            int edges = 0;
            bool core = false;
            for (int i = 0; i < files.Length; i++)
            {
                var file = files[i];
                if (file == null || !IsName(file.name, false) || !IsHash(file.sha256) || file.size <= 0 || file.size > long.MaxValue - total
                    || (i > 0 && string.CompareOrdinal(files[i - 1].name, file.name) >= 0))
                {
                    throw new InvalidDataException("资源文件名、摘要、大小或排序错误，序号 " + i);
                }
                if (sizes.TryGetValue(file.sha256, out long size) && size != file.size)
                {
                    throw new InvalidDataException("相同摘要声明不同文件大小 " + file.name);
                }
                total += file.size;
                sizes[file.sha256] = file.size;
                CheckNames(file.groups, true, file.name);
                CheckNames(file.dependencies, false, file.name);
                core |= file.groups.Length == 0;
                Groups.UnionWith(file.groups);
                edges += file.dependencies.Length;
                if (Groups.Count > 64 || edges > 65536)
                {
                    throw new InvalidDataException("资源目录下载组或直接依赖总数超出限制");
                }
                Files.Add(file.name, file);
            }
            if (!core)
            {
                throw new InvalidDataException("完整资源目录至少要保留一个离线核心包");
            }
        }

        /// <summary>用从叶子到入口的拓扑队列展开所有直接依赖，避免深链递归耗尽调用栈或环引用死循环。</summary>
        private void BuildDependencies(RevBundleFile[] files)
        {
            var waiting = new Dictionary<string, int>(StringComparer.Ordinal);
            var parents = new Dictionary<string, List<RevBundleFile>>(StringComparer.Ordinal);
            var ready = new Queue<RevBundleFile>();
            foreach (var file in files)
            {
                waiting.Add(file.name, file.dependencies.Length);
                if (file.dependencies.Length == 0)
                {
                    ready.Enqueue(file);
                }
                foreach (string dependency in file.dependencies)
                {
                    if (!Files.TryGetValue(dependency, out var provider) || dependency == file.name)
                    {
                        throw new InvalidDataException("资源缺少直接依赖或引用自身 " + file.name + " → " + dependency);
                    }
                    if (!Covers(provider.groups, file.groups))
                    {
                        throw new InvalidDataException("直接依赖不能覆盖全部使用入口 " + file.name + " → " + dependency);
                    }
                    if (!parents.TryGetValue(dependency, out var owners))
                    {
                        owners = new List<RevBundleFile>();
                        parents.Add(dependency, owners);
                    }
                    owners.Add(file);
                }
            }

            int total = 0;
            while (ready.Count != 0)
            {
                var file = ready.Dequeue();
                var ordered = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (string dependency in file.dependencies)
                {
                    // 菱形图中两个分支共享的子包只记录一次，且一定先于两边的直接使用方。
                    foreach (string nested in _closures[dependency])
                    {
                        if (seen.Add(nested))
                        {
                            ordered.Add(nested);
                        }
                    }
                    if (seen.Add(dependency))
                    {
                        ordered.Add(dependency);
                    }
                }
                total += ordered.Count;
                if (total > MaxClosureItems)
                {
                    throw new InvalidDataException("资源传递依赖总数超出限制");
                }
                _closures.Add(file.name, ordered.ToArray());
                if (parents.TryGetValue(file.name, out var owners))
                {
                    foreach (var owner in owners)
                    {
                        if (--waiting[owner.name] == 0)
                        {
                            ready.Enqueue(owner);
                        }
                    }
                }
            }
            if (_closures.Count != Files.Count)
            {
                throw new InvalidDataException("资源目录存在循环依赖");
            }
        }

        /// <summary>读取整版 RVMP 压缩映射，沿用首包格式、正文摘要、UTF-8 和相对路径检查。</summary>
        private RevResMap ReadMap(string encoded)
        {
            if (string.IsNullOrEmpty(encoded) || encoded.Length > MaxPackedBytes / 3 * 4)
            {
                throw new InvalidDataException("V2 资源映射缺失或压缩文件超出上限");
            }
            byte[] packed;
            try
            {
                packed = Convert.FromBase64String(encoded);
            }
            catch (FormatException error)
            {
                throw new InvalidDataException("V2 资源映射不是有效的 Base64", error);
            }
            if (packed.Length < 12 || (uint)(packed[8] | packed[9] << 8 | packed[10] << 16 | packed[11] << 24) > MaxMapBytes)
            {
                throw new InvalidDataException("V2 资源映射正文长度无效");
            }
            string text = RevResMapCodec.Unpack(packed);
            var map = RevResMap.ParseLimited(text, Files.ContainsKey, 100000);
            if (map.Count == 0)
            {
                throw new InvalidDataException("V2 资源映射没有有效地址");
            }
            return map;
        }

        /// <summary>给加载器一份专属的传递依赖数组，外部修改不能影响同版本下一次加载或诊断结果。</summary>
        internal string[] Dependencies(string name)
        {
            if (!_closures.TryGetValue(name, out var dependencies))
            {
                throw new InvalidDataException("目标不在当前资源目录中 " + name);
            }
            return dependencies.Length == 0 ? Array.Empty<string>() : (string[])dependencies.Clone();
        }
    }
}
