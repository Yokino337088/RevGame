using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.Scripting;

namespace Revolution
{
    /// <summary>当前安装包的事务记录。除可见历史外只保存摘要指针和发布序号，不信任磁盘里未验签的路径。</summary>
    [Serializable, Preserve]
    internal sealed class RevPatchJournal
    {
        /// <summary>事务数据格式。缺字段或未知版本时只允许回到安装包。</summary>
        public int format;
        /// <summary>上一轮成功到达大厅的完整版本，试运行期间保留不动。</summary>
        public string active;
        /// <summary>上一个可手动回退的已验证版本。空字符串表示首次安装。</summary>
        public string previous;
        /// <summary>已下载且完整验证，下次启动前不能影响本轮玩法。</summary>
        public string pending;
        /// <summary>启动前先写入，进入大厅后才清除。下次仍存在说明试运行被中断。</summary>
        public string trial;
        /// <summary>上次试运行失败的版本，禁止普通检查反复启用同一个故障版本。</summary>
        public string rejected;
        /// <summary>接受过的云端最高发布序号。手动回滚也不降低。</summary>
        public long generation;
        /// <summary>最高云端序号对应的原始签名载荷摘要键，同序号不允许替换内容。</summary>
        public string generationKey;
        /// <summary>局域网单独维护最高序号，不污染云端的发布顺序。</summary>
        public long previewGeneration;
        /// <summary>最高局域网序号对应的原始签名载荷摘要键。</summary>
        public string previewKey;
        /// <summary>最多保留最近十二次状态变化，最新记录排在第一行。</summary>
        public string history;

        /// <summary>状态只包含值类型与不可变字符串。在副本落盘成功前，调用方仍持有旧的完整状态。</summary>
        internal RevPatchJournal Copy()
        {
            return (RevPatchJournal)MemberwiseClone();
        }

        /// <summary>网络更新必须达到安装和已接受批次的下限。只允许从本机已验证历史显式回退。</summary>
        internal void CheckOrder(RevPatchDocument document, RevPatchRelease builtin)
        {
            long floor = document.Preview ? previewGeneration : generation;
            string known = document.Preview ? previewKey : generationKey;
            var release = document.Release;
            if (release.generation < Math.Max(floor, builtin.generation))
            {
                throw new InvalidDataException("远端补丁批次早于已接受版本，已阻止降级");
            }
            if ((release.generation == floor && !string.IsNullOrEmpty(known) && document.Key != known) ||
                (release.generation == builtin.generation &&
                    (release.codeVersion != builtin.codeVersion || release.resourceVersion != builtin.resourceVersion)))
            {
                throw new InvalidDataException("同一发布批次出现两份不同的补丁内容");
            }
            if (rejected == document.Key)
            {
                throw new InvalidDataException("此版本上次启动失败，已停用，请等待后续版本");
            }
        }

        /// <summary>签名、资源和方法验证全部成功后才更新防重放下限，并与待启用指针一次写入。</summary>
        internal void Accept(RevPatchDocument document)
        {
            if (document.Preview)
            {
                previewGeneration = document.Release.generation;
                previewKey = document.Key;
            }
            else
            {
                generation = document.Release.generation;
                generationKey = document.Key;
            }
        }
    }

    /// <summary>管理一次基础安装的私有目录。文件以摘要寻址，写入后不会覆盖任何不同版本的对象。</summary>
    internal sealed class RevPatchStore
    {
        /// <summary>专用本地标识，不是文件名。回退时直接使用原生逻辑和基础资源。</summary>
        internal const string BuiltinKey = "builtin";
        /// <summary>状态指针只含少量字符串和近期记录，不允许无限增长。</summary>
        private const int JournalLimit = 64 * 1024;
        /// <summary>本机缓存根。平台、渠道和内置版本都由可信包决定。</summary>
        private readonly string _root;
        /// <summary>唯一可变的事务指针。资源与代码在同一份记录里切换。</summary>
        private readonly string _journal;
        /// <summary>会话的公钥与宿主兼容检查器，用于重新打开本地旧版本。</summary>
        private readonly RevPatchTrust _trust;

        /// <summary>以实际内置内容隔离新旧安装。装了不同宿主或新版基础包后不得自动挂载旧补丁。</summary>
        internal RevPatchStore(string cacheRoot, RevPatchTrust trust)
        {
            _trust = trust;
            _root = Scope(cacheRoot, trust.Builtin);
            _journal = Path.Combine(_root, "current.json");
        }

        /// <summary>只探测本安装版本的事务指针。旧 APK 或另一渠道留下的目录不能拖慢本版的正常首屏。</summary>
        internal static bool HasJournal(string cacheRoot, RevPatchRelease basis)
        {
            return File.Exists(Path.Combine(Scope(cacheRoot, basis), "current.json"));
        }

        /// <summary>探测与实际打开必须使用相同的宿主指纹。只接受安装包内的身份，不采信外部文件提供的路径。</summary>
        private static string Scope(string cacheRoot, RevPatchRelease basis)
        {
            if (string.IsNullOrWhiteSpace(cacheRoot))
            {
                cacheRoot = Path.Combine(Application.persistentDataPath, "RevPatch");
            }
            if (!Path.IsPathRooted(cacheRoot))
            {
                throw new ArgumentException("补丁缓存应指定本机绝对目录");
            }
            string fingerprint = basis.host + basis.contract + basis.codeVersion + basis.resourceVersion;
            string scope = RevPatchTrust.Digest(Encoding.ASCII.GetBytes(fingerprint));
            return Path.Combine(Path.GetFullPath(cacheRoot), basis.platform, basis.channel, scope);
        }

        /// <summary>没有补丁时不创建目录，也不会因此要求联网或写权限。</summary>
        internal static RevPatchJournal Empty()
        {
            return new RevPatchJournal { format = 1, active = BuiltinKey };
        }

        /// <summary>只允许两个明确来源和固定长度摘要构成清单文件名，不能通过磁盘指针访问其他文件。</summary>
        private static bool IsDocumentKey(string key)
        {
            return key != null && key.Length == 65 && (key[0] == 'c' || key[0] == 'p') && RevPatchTrust.IsHex(key.Substring(1), 64);
        }

        /// <summary>有些字段允许为空或内置标识。真正读取远端目录时另行验证签名。</summary>
        private static bool IsOptionalKey(string value)
        {
            return string.IsNullOrEmpty(value) || value == BuiltinKey || IsDocumentKey(value);
        }

        /// <summary>加载启动指针。任何格式错误都交给启动层显式处理，不能把错误指针当作可信路径。</summary>
        internal RevPatchJournal Load()
        {
            if (!File.Exists(_journal))
            {
                return Empty();
            }
            var bytes = ReadBounded(_journal, JournalLimit);
            var state = JsonUtility.FromJson<RevPatchJournal>(Encoding.UTF8.GetString(bytes));
            if (state == null || state.format != 1 || string.IsNullOrEmpty(state.active) || !IsOptionalKey(state.active) ||
                !IsOptionalKey(state.previous) || !IsOptionalKey(state.pending) || !IsOptionalKey(state.trial) ||
                !IsOptionalKey(state.rejected) || (state.generation > 0 && !IsDocumentKey(state.generationKey)) ||
                (state.previewGeneration > 0 && !IsDocumentKey(state.previewKey)) ||
                state.generation < 0 || state.previewGeneration < 0 ||
                (!string.IsNullOrEmpty(state.pending) && !string.IsNullOrEmpty(state.trial)))
            {
                throw new InvalidDataException("补丁启动记录异常");
            }
            return state;
        }

        /// <summary>只对副本增加记录。读者先看到旧指针，原子替换成功后才能看到完整新指针。</summary>
        internal void Commit(RevPatchJournal state, string action)
        {
            string entry = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + action;
            string[] lines = (entry + "\n" + state.history).TrimEnd().Split('\n');
            state.history = string.Join("\n", lines, 0, Math.Min(12, lines.Length));
            byte[] data = Encoding.UTF8.GetBytes(JsonUtility.ToJson(state));
            if (data.Length > JournalLimit)
            {
                throw new InvalidDataException("补丁历史记录超出上限");
            }
            WriteAtomic(_journal, data);
        }

        /// <summary>冷启动从磁盘重新验签，核对文件名确实指向此载荷。历史版本也不能跳过平台和宿主检查。</summary>
        internal RevPatchDocument Open(string key)
        {
            if (!IsDocumentKey(key))
            {
                throw new InvalidDataException("本机补丁版本标识错误");
            }
            byte[] bytes = ReadBounded(Path.Combine(_root, key + ".json"), RevPatchTrust.EnvelopeLimit);
            var document = _trust.Read(bytes, key[0] == 'p');
            if (document.Key != key || document.Release.generation < _trust.Builtin.generation)
            {
                throw new InvalidDataException("补丁清单与本机记录不匹配或早于内置版本");
            }
            return document;
        }

        /// <summary>先保存已验签信封，再由外层写入待启用指针。中途被杀只会留下未引用的文件。</summary>
        internal void Save(RevPatchDocument document)
        {
            WriteAtomic(Path.Combine(_root, document.Key + ".json"), document.Envelope);
        }

        /// <summary>在已验证目录中仅允许使用编译产物摘要作为名称，不使用方法名或 URL 片段。</summary>
        internal string ObjectPath(RevPatchFile file)
        {
            if (!RevPatchTrust.IsHex(file.sha256, 64))
            {
                throw new InvalidDataException("补丁文件名无效");
            }
            return Path.Combine(_root, file.sha256 + ".rvp");
        }

        /// <summary>只计算已验签的差异对象。复用同一个判定检查缓存和准备 VM，恢复为内置方法时没有下载。</summary>
        internal IEnumerable<RevPatchFile> Changes(RevPatchRelease target)
        {
            for (int i = 0; i < target.files.Length; i++)
            {
                if (target.files[i].sha256 != _trust.Builtin.files[i].sha256)
                {
                    yield return target.files[i];
                }
            }
        }

        /// <summary>
        /// 仅在新一轮用户确认下载、没有待生效事务时清理。保留当前、上一个可回退版本和目标三个集合，
        /// 也给上次取消的临时对象留三天。任何旧目录无法验证时宁可本轮不回收。
        /// </summary>
        internal void Trim(RevPatchJournal state, RevPatchRelease current, RevPatchRelease target)
        {
            if (!Directory.Exists(_root) || !string.IsNullOrEmpty(state.pending) || !string.IsNullOrEmpty(state.trial))
            {
                return;
            }
            try
            {
                var keep = new HashSet<string>(StringComparer.Ordinal);
                // 活动版本和目标都必须留存，前者可能是现在唯一的离线恢复来源。
                foreach (var file in current.files)
                {
                    keep.Add(file.sha256);
                }
                foreach (var file in target.files)
                {
                    keep.Add(file.sha256);
                }
                if (IsDocumentKey(state.previous))
                {
                    var previous = Open(state.previous);
                    foreach (var file in previous.Release.files)
                    {
                        keep.Add(file.sha256);
                    }
                }
                DateTime cutoff = DateTime.UtcNow.AddDays(-3);
                foreach (string path in Directory.EnumerateFiles(_root))
                {
                    // 只处理本作用域直接拥有的摘要文件，绝不递归、绝不触碰启动指针和资源系统目录。
                    string name = Path.GetFileName(path);
                    string key = name.EndsWith(".json", StringComparison.Ordinal) ? Path.GetFileNameWithoutExtension(name) : null;
                    bool oldDocument = IsDocumentKey(key) && key != state.active && key != state.previous;
                    bool oldObject = name.Length >= 68 && (name.Substring(64) == ".rvp" || name.Substring(64) == ".rvp.part") &&
                        RevPatchTrust.IsHex(name.Substring(0, 64), 64) && !keep.Contains(name.Substring(0, 64));
                    if ((oldDocument || oldObject) && File.GetLastWriteTimeUtc(path) < cutoff)
                    {
                        File.Delete(path);
                    }
                }
            }
            catch (Exception)
            {
                // 老目录、当前磁盘权限或系统清理工具都可能导致回收失败。不得因此中断已授权的新版本下载。
            }
        }

        /// <summary>校验对象准确长度和内容。返回同一块已验证内存给 VM，避免验后第二次打开文件。</summary>
        internal byte[] ReadPatch(RevPatchFile file)
        {
            string path = ObjectPath(file);
            if (!File.Exists(path) || new FileInfo(path).Length != file.size)
            {
                return null;
            }
            byte[] bytes = ReadBounded(path, file.size);
            return bytes.Length == file.size && RevPatchTrust.Digest(bytes) == file.sha256 ? bytes : null;
        }

        /// <summary>只读取有上限的文件，同一个只读句柄从检查长度一直持有到内容拷贝完成。</summary>
        internal static byte[] ReadBounded(string path, int limit)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length <= 0 || stream.Length > limit)
            {
                throw new InvalidDataException("补丁缓存长度异常");
            }
            var bytes = new byte[(int)stream.Length];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int count = stream.Read(bytes, offset, bytes.Length - offset);
                if (count <= 0)
                {
                    throw new EndOfStreamException("读取补丁时文件被截断");
                }
                offset += count;
            }
            return bytes;
        }

        /// <summary>临时文件与目标同目录。先刷新文件内容，再原子替换或首次移入，避免先删旧指针后崩溃。</summary>
        internal static void WriteAtomic(string path, byte[] bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            if (File.Exists(path))
            {
                File.Replace(temp, path, null);
            }
            else
            {
                File.Move(temp, path);
            }
        }

        /// <summary>耗时的读写、哈希与验签移到后台。主线程等待该批完整收尾后才通知上层，取消也不会遗留写操作。</summary>
        internal static async RevTask Background(Action operation)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            await RevTask.FromException(new PlatformNotSupportedException("WebGL 沿用网页发布，不启用本地逻辑补丁"));
#else
            int finished = 0;
            Exception error = null;
            if (!ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    operation();
                }
                catch (Exception exception)
                {
                    error = exception;
                }
                finally
                {
                    Volatile.Write(ref finished, 1);
                }
            }))
            {
                throw new IOException("无法提交补丁文件操作");
            }
            while (Volatile.Read(ref finished) == 0)
            {
                await RevTaskScheduler.NextFrame();
            }
            if (error != null)
            {
                throw error;
            }
#endif
        }
    }
}
