using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Revolution
{
    /// <summary>读取发行包内的可选资源清单。内置资源仍由 RevAB 和 Android 离线缓存负责。</summary>
    public static partial class RevBundleGroups
    {
        /// <summary>只读取 BuildManifest 中的分包字段，完整包没有该字段。</summary>
        [Serializable]
        private sealed class Manifest
        {
            /// <summary>随客户端签名保护的清单。</summary>
            public Delivery delivery;
        }

        /// <summary>当前客户端认可的一套资源，下载时不追随分支移动。</summary>
        [Serializable]
        private sealed class Delivery
        {
            /// <summary>不可变目录摘要。</summary>
            public string version;
            /// <summary>主包、资源映射及依赖图的联合摘要。</summary>
            public string compatibility;
            /// <summary>随安装包交付的 RSA 模数。</summary>
            public string modulus;
            /// <summary>手动检查更新时使用的索引地址。</summary>
            public string latest;
            /// <summary>发行批次，拒绝从已安装的新版本回退到旧清单。</summary>
            public long generation;
            /// <summary>精确提交的 HTTPS 目录。</summary>
            public string root;
            /// <summary>已从安装包剥离的文件。</summary>
            public Entry[] files;
        }

        /// <summary>签名覆盖原始清单字节，先验签再解析任何下载地址。</summary>
        [Serializable]
        private sealed class Envelope
        {
            /// <summary>Base64 编码的清单。</summary>
            public string payload;
            /// <summary>RSA SHA-256 签名。</summary>
            public string signature;
        }

        /// <summary>安装包内的信任根，远端不能覆盖。</summary>
        private static Delivery _builtin;
        /// <summary>手动更新后保存到安装目录，下一次启动才允许切换。</summary>
        private static string Receipt => Path.Combine(_folder, "active.json");

        /// <summary>每个物理文件只存一份，可被多个入口引用。</summary>
        [Serializable]
        private sealed class Entry
        {
            /// <summary>Unity 主清单中的逻辑包名。</summary>
            public string name;
            /// <summary>文件内容摘要，同时用作安全文件名。</summary>
            public string sha256;
            /// <summary>原始下载字节数。</summary>
            public long size;
            /// <summary>需要此包的入口列表。</summary>
            public string[] groups;
            /// <summary>当前目录中通过摘要校验的文件时间，只在本次运行中有效。</summary>
            [NonSerialized] public long verifiedTicks;
        }

        /// <summary>只有整组通过复核才写入主线程路由。</summary>
        private static readonly Dictionary<string, string> Routes = new Dictionary<string, string>();
        /// <summary>空表示完整发行或编辑器。</summary>
        private static Delivery _delivery;
        /// <summary>平台指定的本地目录。</summary>
        private static string _folder;
        /// <summary>先前的离线缓存或自定义加载器。</summary>
        private static Func<string, string> _previous;
        /// <summary>同一时刻只允许一个进度窗口拥有临时文件。</summary>
        public static bool Busy { get; private set; }
        /// <summary>是否包含可下载内容。</summary>
        public static bool Enabled => _delivery?.files?.Length > 0;

        /// <summary>由框架决定可写目录，Windows 仅使用可执行文件旁边的 HotUpdate 目录。</summary>
        public static async RevTask InitializePlayerAsync()
        {
            if (Application.platform == RuntimePlatform.WindowsPlayer)
            {
                await InitializeAsync("PC", Path.Combine(Path.GetDirectoryName(Application.dataPath), "HotUpdate", "PC"));
            }
            else if (Application.platform == RuntimePlatform.Android)
            {
                await InitializeAsync("Android", Path.Combine(Application.persistentDataPath, "HotUpdate", "Android"));
            }
        }

        /// <summary>在离线缓存准备后安装一次。完整包不建立下载目录，也不访问网络。</summary>
        public static async RevTask InitializeAsync(string platform, string folder)
        {
            if (Enabled || Application.isEditor || Application.platform == RuntimePlatform.WebGLPlayer)
            {
                return;
            }
            string path = Application.streamingAssetsPath.TrimEnd('/') + "/" + platform + "/BuildManifest.json";
            string json;
            if (Application.platform == RuntimePlatform.Android)
            {
                using var read = UnityWebRequest.Get(path);
                var operation = read.SendWebRequest();
                while (!operation.isDone)
                {
                    await RevTask.Yield();
                }
                if (read.result != UnityWebRequest.Result.Success)
                {
                    throw new IOException("无法读取安装包资源清单");
                }
                json = read.downloadHandler.text;
            }
            else
            {
                json = File.ReadAllText(path);
            }
            var plan = JsonUtility.FromJson<Manifest>(json)?.delivery;
            if (plan?.files == null || plan.files.Length == 0)
            {
                return;
            }
            if (!RevOfflineBundles.IsHash(plan.version) || !Uri.TryCreate(plan.root, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps || !plan.root.EndsWith("/", StringComparison.Ordinal))
            {
                throw new InvalidDataException("分包版本或下载目录异常");
            }
            foreach (var file in plan.files)
            {
                if (file == null || !RevOfflineBundles.IsHash(file.sha256) || file.size <= 0 ||
                    string.IsNullOrEmpty(file.name) || file.groups == null || file.groups.Length == 0)
                {
                    throw new InvalidDataException("分包文件记录异常");
                }
            }
            _folder = Path.GetFullPath(folder);
            _builtin = _delivery = plan;
            if (File.Exists(Receipt))
            {
                try
                {
                    var cached = Verify(File.ReadAllText(Receipt));
                    if (cached.generation >= plan.generation)
                    {
                        _delivery = cached;
                    }
                }
                catch (Exception error)
                {
                    // 损坏、升级不兼容或验签失败时退回安装版，始终允许玩家进入离线核心。
                    RevLog.Warn("使用内置资源目录：" + error.Message, "Res");
                }
            }
            _previous = RevABLoader.BundlePathResolver;
            RevABLoader.BundlePathResolver = Resolve;
        }

        /// <summary>只允许替换已知分组的内容，不允许远端增加文件名或改变依赖关系。</summary>
        private static Delivery Verify(string json)
        {
            var plan = ReadSigned(json, _builtin.modulus);
            if (plan.compatibility != _builtin.compatibility || plan.files.Length != _builtin.files.Length)
            {
                throw new InvalidDataException("核心资源已更新，请安装新版客户端");
            }
            for (int i = 0; i < plan.files.Length; i++)
            {
                Entry item = plan.files[i];
                if (item.name != _builtin.files[i].name || !RevOfflineBundles.IsHash(item.sha256) || item.size <= 0)
                {
                    throw new InvalidDataException("资源目录不兼容");
                }
                item.groups = _builtin.files[i].groups;
            }
            return plan;
        }

        /// <summary>先验原始字节签名，再读取清单，编辑器和玩家共用相同的信任检查。</summary>
        private static Delivery ReadSigned(string json, string modulus)
        {
            var envelope = JsonUtility.FromJson<Envelope>(json);
            byte[] bytes = Convert.FromBase64String(envelope.payload);
            using var rsa = RSA.Create();
            rsa.ImportParameters(new RSAParameters
            {
                Modulus = Convert.FromBase64String(modulus),
                Exponent = new byte[] { 1, 0, 1 }
            });
            if (!rsa.VerifyData(bytes, Convert.FromBase64String(envelope.signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            {
                throw new InvalidDataException("资源清单签名无效");
            }
            return JsonUtility.FromJson<Delivery>(Encoding.UTF8.GetString(bytes));
        }

        /// <summary>只有设置页主动请求才访问最新索引。旧路由持续有效，重启后启用新版本。</summary>
        public static async RevTask<bool> UpdateAsync(Action<long, long> progress, Func<bool> cancel)
        {
            if (!Enabled || Busy)
            {
                return false;
            }
            Busy = true;
            try
            {
#if UNITY_EDITOR
                if (PreviewOffline)
                {
                    throw new IOException("模拟断网，无法查询更新");
                }
#endif
                using var request = UnityWebRequest.Get(_builtin.latest);
                request.timeout = 20;
                var operation = request.SendWebRequest();
                while (!operation.isDone)
                {
                    CheckCancel(cancel);
                    await RevTask.Yield();
                }
                if (request.result != UnityWebRequest.Result.Success)
                {
                    throw new IOException("无法访问资源服务");
                }
                string json = request.downloadHandler.text;
                var next = Verify(json);
                if (next.version == _delivery.version || next.generation <= _delivery.generation)
                {
                    return false;
                }
                long total = 0;
                var pending = new List<Entry>();
                await RevOfflineBundles.DiskAsync(() =>
                {
                    foreach (var file in next.files)
                    {
                        if (!ReuseOrVerify(Local(file), file))
                        {
                            total += file.size;
                            pending.Add(file);
                        }
                    }
                });
                Directory.CreateDirectory(_folder);
                long done = 0;
                foreach (var file in pending)
                {
                    await FetchAsync(next.root, file, done, total, progress, cancel);
                    done += file.size;
                }
                CheckCancel(cancel);
                // 先完整落盘再替换指针。中途被杀时，旧目录和旧文件仍可读取。
                string temp = Receipt + ".tmp";
                File.WriteAllText(temp, json);
                if (File.Exists(Receipt))
                {
                    File.Replace(temp, Receipt, null);
                }
                else
                {
                    File.Move(temp, Receipt);
                }
                return true;
            }
            finally
            {
                Busy = false;
#if UNITY_EDITOR
                _abort = false;
#endif
            }
        }

        /// <summary>查不到分包时回到启动阶段安装的解析器。</summary>
        private static string Resolve(string name)
        {
            return Routes.TryGetValue(name, out string path) ? path : _previous?.Invoke(name);
        }

        /// <summary>按内容复用历史缓存，禁止将远端逻辑路径直接拼入本机目录。</summary>
        private static string Local(Entry file)
        {
            return Path.Combine(_folder, file.sha256 + ".ab");
        }

        /// <summary>空组名代表所有可选文件。</summary>
        private static IEnumerable<Entry> Select(string group)
        {
            if (!Enabled)
            {
                yield break;
            }
            foreach (var file in _delivery.files)
            {
                if (string.IsNullOrEmpty(group) || Array.IndexOf(file.groups, group) >= 0)
                {
                    yield return file;
                }
            }
        }

        /// <summary>按安装版或已激活的更新目录统计，供下载页区分总量和缺失量。</summary>
        public static long TotalBytes(string group)
        {
            long total = 0;
            foreach (var file in Select(group))
            {
                total += file.size;
            }
            return total;
        }

#if UNITY_EDITOR
        /// <summary>编辑器预览只使用独立目录，不挂载下载文件，也不改变原工程的加载器。</summary>
        public static void PreviewGroups(string json)
        {
            if (Busy)
            {
                throw new InvalidOperationException("请先结束下载");
            }
            EndPreview();
            var plan = JsonUtility.FromJson<Manifest>(json).delivery;
            foreach (var file in plan.files)
            {
                if (!RevOfflineBundles.IsHash(file.sha256))
                {
                    throw new InvalidDataException("预览摘要无效");
                }
            }
            _folder = Path.Combine(Application.temporaryCachePath, "RevGroupPreview", Guid.NewGuid().ToString("N"));
            _builtin = _delivery = plan;
            Routes.Clear();
        }

        /// <summary>结束预览时只回收本次临时目录。</summary>
        public static void EndPreview()
        {
            if (Busy || !Enabled)
            {
                return;
            }
            if (PreviewPlatform != null)
            {
                LeavePreview(false);
                return;
            }
            Clear();
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder);
            }
            _builtin = _delivery = null;
            ResetTrace();
        }
#endif

        /// <summary>只有当前目录已挂载且文件未变化时，玩法入口才能直接使用整组资源。</summary>
        public static bool IsGroupReady(string group)
        {
            bool found = false;
            foreach (var file in Select(group))
            {
                found = true;
                if (!Routes.TryGetValue(file.name, out string path) || path != Local(file) || !IsVerified(path, file))
                {
                    return false;
                }
            }
            return found;
        }

        /// <summary>用文件长度与写入时间识别缓存失效，跨组共享文件复用首次校验结果。</summary>
        private static bool IsVerified(string path, Entry file)
        {
            var info = new FileInfo(path);
            return file.verifiedTicks != 0 && info.Exists && info.Length == file.size &&
                info.LastWriteTimeUtc.Ticks == file.verifiedTicks;
        }

        /// <summary>预估未下载的字节数，实际启用前还要检查内容摘要。</summary>
        public static long MissingBytes(string group)
        {
            long remaining = 0;
            foreach (var file in Select(group))
            {
                var local = new FileInfo(Local(file));
                if (!local.Exists || local.Length != file.size)
                {
                    remaining += file.size;
                }
            }
            return remaining;
        }

        /// <summary>提供设置页和 GM 可读的版本、存储位置与空间信息。</summary>
        public static string Status()
        {
            if (!Enabled)
            {
                return "完整资源已内置";
            }
            long total = 0;
            foreach (var file in _delivery.files)
            {
                total += file.size;
            }
            return $"已下载 {(total - MissingBytes(null)) / 1000000f:F1} / {total / 1000000f:F1} MB";
        }

        /// <summary>校验、下载并一次提交路由。失败时保留已经验收的文件以便重试。</summary>
        public static async RevTask EnsureGroupAsync(string group, Action<long, long> progress, Func<bool> cancel)
        {
            if (!Enabled)
            {
                return;
            }
            if (Busy)
            {
                throw new InvalidOperationException("正在下载另一组资源");
            }
            Busy = true;
            try
            {
                var entries = new List<Entry>(Select(group));
                if (entries.Count == 0)
                {
                    throw new ArgumentException("未知资源组 " + group);
                }
                var pending = new List<Entry>();
                long total = 0;
                await RevOfflineBundles.DiskAsync(() =>
                {
                    foreach (var file in entries)
                    {
                        string path = Local(file);
                        // 同一摘要的文件可跨玩法、跨启动复用。
                        if (!ReuseOrVerify(path, file))
                        {
                            pending.Add(file);
                            total += file.size;
                        }
                    }
                });
                long done = 0;
                foreach (var file in pending)
                {
                    CheckCancel(cancel);
                    Directory.CreateDirectory(_folder);
                    await FetchAsync(_delivery.root, file, done, total, progress, cancel);
                    done += file.size;
                }
                CheckCancel(cancel);
                foreach (var file in entries)
                {
                    Routes[file.name] = Local(file);
                }
                progress?.Invoke(total, total);
            }
            finally
            {
                Busy = false;
#if UNITY_EDITOR
                _abort = false;
#endif
            }
        }

        /// <summary>摘要已包含在文件名中。只对旧缓存或发生变化的文件重新计算 SHA-256。</summary>
        private static bool ReuseOrVerify(string path, Entry file)
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != file.size)
            {
                file.verifiedTicks = 0;
                return false;
            }
            long ticks = info.LastWriteTimeUtc.Ticks;
            if (file.verifiedTicks == ticks)
            {
                return true;
            }
            file.verifiedTicks = 0;
            try
            {
                if (File.Exists(path + ".verified") && File.ReadAllText(path + ".verified") == ticks.ToString())
                {
                    file.verifiedTicks = ticks;
                    return true;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                // 记录不可读时按旧版缓存处理，仍可离线使用完好的包。
            }
            if (!Valid(path, file))
            {
                return false;
            }
            RememberVerified(path, file, ticks);
            return true;
        }

        /// <summary>只在摘要通过后记录写入时间，记录写入失败时本次运行仍可复用。</summary>
        private static void RememberVerified(string path, Entry file, long ticks)
        {
            file.verifiedTicks = ticks;
            try
            {
                File.WriteAllText(path + ".verified", ticks.ToString());
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                // 只读安装目录无需为保存加速记录而重复下载。
            }
        }

        /// <summary>在后台线程按流校验，避免把大包读进托管堆。</summary>
        private static bool Valid(string path, Entry file)
        {
            return File.Exists(path) && new FileInfo(path).Length == file.size &&
                RevOfflineBundles.ComputeHash(path) == file.sha256;
        }

        /// <summary>只有由窗口发起的取消才按正常退出处理。</summary>
        private static void CheckCancel(Func<bool> cancel)
        {
#if UNITY_EDITOR
            if (_abort)
            {
                throw new OperationCanceledException();
            }
#endif
            if (cancel?.Invoke() == true)
            {
                throw new OperationCanceledException();
            }
        }

        /// <summary>使用独立临时段兼容忽略 Range 的镜像。只有校验成功才将文件改为正式名。</summary>
        private static async RevTask FetchAsync(string root, Entry file, long done, long total, Action<long, long> progress, Func<bool> cancel)
        {
            string final = Local(file);
            string part = final + ".part";
            string segment = part + ".range";
            for (int attempt = 0; attempt < 3; attempt++)
            {
                CheckCancel(cancel);
                long offset = File.Exists(part) ? new FileInfo(part).Length : 0;
                if (offset >= file.size)
                {
                    offset = 0;
                }
                long response;
                bool append;
#if UNITY_EDITOR
                if (PreviewOffline)
                {
                    throw new IOException("模拟断网，缺少 " + file.name);
                }
                _lastUrl = root + file.sha256 + ".ab";
                _requestedOffset = offset;
                _requests++;
#endif
                using (var request = new UnityWebRequest(root + file.sha256 + ".ab", "GET"))
                {
                    request.timeout = 90;
                    if (offset > 0)
                    {
                        request.SetRequestHeader("Range", "bytes=" + offset + "-");
                    }
                    request.downloadHandler = new DownloadHandlerFile(segment);
                    var operation = request.SendWebRequest();
                    while (!operation.isDone)
                    {
                        bool stop = cancel?.Invoke() == true;
#if UNITY_EDITOR
                        stop |= _abort || PreviewOffline;
                        _inFlight = (long)request.downloadedBytes;
#endif
                        if (stop || request.downloadedBytes > (ulong)file.size)
                        {
                            request.Abort();
                            break;
                        }
                        long received = (long)request.downloadedBytes + (request.responseCode == 206 ? offset : 0);
                        progress?.Invoke(done + received, total);
                        await RevTask.Yield();
                    }
                    response = request.responseCode;
#if UNITY_EDITOR
                    _received += (long)request.downloadedBytes;
                    _inFlight = 0;
                    _http = response;
                    _error = request.error;
                    if (offset > 0)
                    {
                        _resumeInfo = $"上次续传 {file.name} 起点={offset} HTTP={response}";
                    }
                    if (response != 200 && response != 206)
                    {
                        _failureInfo = $"上次异常 {file.name} 第{attempt + 1}次 HTTP={response} {_error}";
                    }
#endif
                    append = response == 206 && offset > 0 &&
                        (request.GetResponseHeader("Content-Range") ?? "").StartsWith("bytes " + offset + "-", StringComparison.Ordinal);
                }
                bool installed = false;
                await RevOfflineBundles.DiskAsync(() =>
                {
                    if (File.Exists(segment) && (response == 200 || append))
                    {
                        using (var target = new FileStream(part, append ? FileMode.Append : FileMode.Create, FileAccess.Write))
                        using (var source = File.OpenRead(segment))
                        {
                            source.CopyTo(target);
                        }
                    }
                    File.Delete(segment);
                    if (Valid(part, file))
                    {
                        File.Delete(final);
                        File.Move(part, final);
                        // 临时文件已通过 SHA-256，原子改名后直接记录最终文件的时间。
                        RememberVerified(final, file, File.GetLastWriteTimeUtc(final).Ticks);
                        installed = true;
                    }
                    else if (response == 416 || File.Exists(part) && new FileInfo(part).Length >= file.size)
                    {
                        File.Delete(part);
                    }
                });
#if UNITY_EDITOR
                if (installed)
                {
                    _verified++;
                }
#endif
                CheckCancel(cancel);
                if (installed)
                {
                    return;
                }
                // 临时限流或源站不可用时退避，等待期间仍响应开战取消。
                if (attempt < 2 && (response == 429 || response >= 500 || response == 0))
                {
                    float retryAt = Time.realtimeSinceStartup + (1 << attempt);
                    while (Time.realtimeSinceStartup < retryAt)
                    {
                        CheckCancel(cancel);
                        await RevTask.Yield();
                    }
                }
            }
            throw new IOException("下载或校验失败 " + file.name);
        }

        /// <summary>只清理本模块按摘要命名的文件。调用方必须先离开相关玩法。</summary>
        public static void Clear()
        {
            if (Busy || !Enabled || !Directory.Exists(_folder))
            {
                return;
            }
            File.Delete(Receipt);
            _delivery = _builtin;
            foreach (var file in _delivery.files)
            {
                file.verifiedTicks = 0;
            }
            Routes.Clear();
            foreach (string path in Directory.GetFiles(_folder))
            {
                string name = Path.GetFileName(path);
                if (name.Length > 64 && RevOfflineBundles.IsHash(name.Substring(0, 64)) &&
                    (name.Substring(64) == ".ab" || name.Substring(64) == ".ab.verified" || name.Substring(64) == ".ab.part" || name.Substring(64) == ".ab.part.range"))
                {
                    File.Delete(path);
                }
            }
        }
    }
}
