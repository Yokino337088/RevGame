using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using UnityEngine;
using UnityEngine.Networking;

namespace Revolution
{
    /// <summary>Android 完整离线包的启动准备。安装包中的 LZMA 本身可加载，缓存只用于加快后续读取。</summary>
    public static class RevOfflineBundles
    {
        /// <summary>仅识别随包发行工具写入的清单。常规 RevAB 不带该字段。</summary>
        public const string Format = "revab-lzma-1";

        /// <summary>读取首包所需的最少字段，忽略发行工具的其它审计信息。</summary>
        [Serializable]
        public sealed class Catalog
        {
            /// <summary>目标平台名须与正在使用的安装包一致。</summary>
            public string platform;
            /// <summary>离线封装版本。</summary>
            public string offlineFormat;
            /// <summary>每个原生 AB 一条记录，未压缩的条目没有 offlineCrc。</summary>
            public Entry[] bundles;
        }

        /// <summary>只接受单层本地包名。缓存按随包文件 SHA-256 命名，避免升级后误用旧版。</summary>
        [Serializable]
        public sealed class Entry
        {
            /// <summary>RevAB 逻辑包名，保持 Unity 依赖关系不变。</summary>
            public string name;
            /// <summary>随包 LZMA 的 SHA-256。</summary>
            public string sha256;
            /// <summary>随包文件的字节数。</summary>
            public long size;
            /// <summary>Unity 原始未压缩内容 CRC，零表示不转换。</summary>
            public long offlineCrc;
        }

        /// <summary>本次会话状态，重复调用不会在战斗中换包。</summary>
        private static string _state = "idle";
        /// <summary>本次清单中需要转换的数量。</summary>
        private static int _total;
        /// <summary>本次复用和新生成的数量分开统计。</summary>
        private static int _reused, _created;
        /// <summary>已发布的缓存路径，只有整批就绪后才切换读取入口。</summary>
        private static Dictionary<string, string> _paths;

        /// <summary>新会话的资源入口由 RevResBootstrap 复位，这里只清自身记录。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            _state = "idle";
            _total = _reused = _created = 0;
            _paths = null;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_ANDROID && REV_AUTOMATION)
        /// <summary>在开发环境通过同一只读入口查看缓存命中、首次转换和回退情况。</summary>
        [RevGMEntry("离线资源")]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterGm()
        {
            RevGM.Register("资源/离线首包状态", "读取离线封装模式与本地缓存数量", args => Status());
        }
#endif

        /// <summary>供 GM 只读查询。fallback 表示继续读取安装包，不能将其记作缓存命中。</summary>
        public static string Status()
        {
            return $"offline={_state} total={_total} reused={_reused} created={_created} active={_paths?.Count ?? 0}";
        }

        /// <summary>在首个加载遮罩下等待准备完成。不接管热更解析器，出错时保留 APK 内的完整资源。</summary>
        public static async RevTask PrepareAndroidAsync(Action<float> progress = null, RevCancellationToken token = null)
        {
            if (Application.platform != RuntimePlatform.Android || _state != "idle" || RevABLoader.BundlePathResolver != null)
            {
                return;
            }
            _state = "preparing";
            try
            {
                string root = Application.streamingAssetsPath.TrimEnd('/') + "/Android/";
                if (!root.StartsWith("jar:file:", StringComparison.OrdinalIgnoreCase))
                {
                    _state = "builtin";
                    return;
                }
                Catalog catalog;
                using (var request = UnityWebRequest.Get(root + "BuildManifest.json"))
                {
                    await ReadLocalAsync(request, token);
                    catalog = JsonUtility.FromJson<Catalog>(request.downloadHandler.text);
                }
                if (catalog == null || catalog.offlineFormat != Format)
                {
                    _state = "builtin";
                    return;
                }
                List<Entry> entries = Select(catalog);
                _total = entries.Count;
                string folder = Path.Combine(Application.persistentDataPath, "RevOffline", "lz4-v1");
                var paths = new Dictionary<string, string>(StringComparer.Ordinal);
                // 缓存逐项验摘要，读盘和计算移到工作线程，Unity 接口始终在主线程调用。
                await DiskAsync(() => InspectCache(folder, entries, paths));
                token?.ThrowIfCancelled();
                _reused = paths.Count;
                progress?.Invoke((float)_reused / _total);
                foreach (Entry entry in entries)
                {
                    if (paths.ContainsKey(entry.name))
                    {
                        continue;
                    }
                    string destination = Path.Combine(folder, entry.sha256 + ".ab");
                    await InstallAsync(root, entry, destination, token);
                    paths.Add(entry.name, destination);
                    _created++;
                    progress?.Invoke((float)paths.Count / _total);
                }
                token?.ThrowIfCancelled();
                if (RevABLoader.BundlePathResolver != null)
                {
                    throw new InvalidOperationException("准备期间已有其它资源后端接管读取路径");
                }
                _paths = paths;
                RevABLoader.BundlePathResolver = Resolve;
                _state = "ready";
            }
            catch (RevOperationCanceledException)
            {
                _state = "idle";
                _total = _reused = _created = 0;
                throw;
            }
            catch (Exception error)
            {
                _state = "fallback";
                RevLog.Warn("离线缓存未激活，沿用安装包原生资源：" + error.Message, "Res");
            }
        }

        /// <summary>验证已转换条目的路径和身份。不把清单字符串当任意 URL 或文件路径。</summary>
        public static List<Entry> Select(Catalog catalog)
        {
            if (catalog == null || catalog.platform != "Android" || catalog.offlineFormat != Format || catalog.bundles == null)
            {
                throw new InvalidDataException("无效的离线包版本或平台");
            }
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var hashes = new HashSet<string>(StringComparer.Ordinal);
            var entries = new List<Entry>();
            foreach (Entry entry in catalog.bundles)
            {
                if (entry == null || string.IsNullOrEmpty(entry.name) || !names.Add(entry.name))
                {
                    throw new InvalidDataException("离线包条目无效或重名");
                }
                if (entry.offlineCrc == 0)
                {
                    continue;
                }
                if (entry.offlineCrc < 0 || entry.offlineCrc > uint.MaxValue || entry.size <= 0 || entry.size > 67108864 ||
                    entry.name.StartsWith(".", StringComparison.Ordinal) || !IsHash(entry.sha256) || !hashes.Add(entry.sha256))
                {
                    throw new InvalidDataException("离线包身份无效");
                }
                foreach (char c in entry.name)
                {
                    if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_' || c == '.'))
                    {
                        throw new InvalidDataException("离线包名包含非法字符");
                    }
                }
                entries.Add(entry);
            }
            if (entries.Count == 0)
            {
                throw new InvalidDataException("离线清单中没有转换条目");
            }
            return entries;
        }

        /// <summary>仅重定向本次转换的业务包，主包、加载遮罩等仍按内置路径读取。</summary>
        private static string Resolve(string name)
        {
            return _paths != null && _paths.TryGetValue(name, out string path) ? path : null;
        }

        /// <summary>从 APK 的 jar:file 路径异步提取，取消时由调用方释放请求和临时文件。</summary>
        private static async RevTask ReadLocalAsync(UnityWebRequest request, RevCancellationToken token)
        {
            token?.ThrowIfCancelled();
            request.redirectLimit = 0;
            var op = request.SendWebRequest();
            while (!op.isDone)
            {
                if (token != null && token.IsCancelled)
                {
                    request.Abort();
                    token.ThrowIfCancelled();
                }
                await RevTask.Yield();
            }
            token?.ThrowIfCancelled();
            if (request.result != UnityWebRequest.Result.Success)
            {
                throw new IOException(request.error);
            }
        }

        /// <summary>每次只处理一个包。原生转码不能中途释放输入，等操作结束再响应退出。</summary>
        private static async RevTask InstallAsync(string root, Entry entry, string destination, RevCancellationToken token)
        {
            string source = destination + ".input";
            string pending = destination + ".part";
            try
            {
                using (var request = new UnityWebRequest(root + entry.name, UnityWebRequest.kHttpVerbGET))
                {
                    request.downloadHandler = new DownloadHandlerFile(source) { removeFileOnAbort = true };
                    await ReadLocalAsync(request, token);
                }
                await DiskAsync(() =>
                {
                    if (new FileInfo(source).Length != entry.size || ComputeHash(source) != entry.sha256)
                    {
                        throw new InvalidDataException("随包文件摘要不符：" + entry.name);
                    }
                });
                token?.ThrowIfCancelled();
                var job = AssetBundle.RecompressAssetBundleAsync(source, pending, BuildCompression.LZ4Runtime, (uint)entry.offlineCrc);
                while (!job.isDone)
                {
                    await RevTask.Yield();
                }
                token?.ThrowIfCancelled();
                if (!job.success)
                {
                    throw new IOException(entry.name + " 转码失败：" + job.humanReadableResult);
                }
                await DiskAsync(() =>
                {
                    string digest = ComputeHash(pending);
                    File.Move(pending, destination);
                    // 中途断电若只留下文件而没有摘要，下次按未完成处理。
                    File.WriteAllText(destination + ".sha256", digest);
                });
            }
            finally
            {
                File.Delete(source);
                File.Delete(pending);
            }
        }

        /// <summary>只删除离线模块专用目录中符合自身命名约定的过期副本、临时文件与损坏缓存。</summary>
        private static void InspectCache(string folder, List<Entry> entries, Dictionary<string, string> paths)
        {
            Directory.CreateDirectory(folder);
            var current = new HashSet<string>(StringComparer.Ordinal);
            foreach (Entry entry in entries)
            {
                current.Add(entry.sha256);
            }
            foreach (string file in Directory.GetFiles(folder))
            {
                string name = Path.GetFileName(file);
                if (name.Length <= 64 || !IsHash(name.Substring(0, 64)))
                {
                    continue;
                }
                string suffix = name.Substring(64);
                if (suffix == ".ab.input" || suffix == ".ab.part" ||
                    ((suffix == ".ab" || suffix == ".ab.sha256") && !current.Contains(name.Substring(0, 64))))
                {
                    File.Delete(file);
                }
            }
            foreach (Entry entry in entries)
            {
                string file = Path.Combine(folder, entry.sha256 + ".ab");
                string receipt = file + ".sha256";
                if (File.Exists(file) && File.Exists(receipt) && new FileInfo(receipt).Length == 64 &&
                    File.ReadAllText(receipt) == ComputeHash(file))
                {
                    paths.Add(entry.name, file);
                }
                else
                {
                    File.Delete(receipt);
                    File.Delete(file);
                }
            }
        }

        /// <summary>只允许 64 位小写十六进制摘要作为缓存文件名。</summary>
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

        /// <summary>以流方式计算磁盘文件 SHA-256，不将整包复制到托管堆。</summary>
        internal static string ComputeHash(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var hash = SHA256.Create())
            {
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            }
        }

        /// <summary>后台只做磁盘读写。通过易失读写发布完成状态，回到 RevTask 主线程后再传递异常。</summary>
        internal static async RevTask DiskAsync(Action action)
        {
            Exception failure = null;
            int finished = 0;
            if (!ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    action();
                }
                catch (Exception error)
                {
                    failure = error;
                }
                finally
                {
                    Volatile.Write(ref finished, 1);
                }
            }))
            {
                throw new IOException("无法提交离线文件校验");
            }
            while (Volatile.Read(ref finished) == 0)
            {
                await RevTask.Yield();
            }
            if (failure != null)
            {
                throw failure;
            }
        }
    }
}
