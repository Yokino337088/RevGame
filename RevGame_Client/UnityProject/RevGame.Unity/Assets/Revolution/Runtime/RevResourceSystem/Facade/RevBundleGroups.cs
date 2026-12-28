using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Revolution
{
    /// <summary>管理手动下载的可选资源和已验证的联合更新目录。V2 在首次装配前同时确定映射、依赖和来源。</summary>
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
            /// <summary>旧目录省略版本或声明 1。V2 是全量目录，只能随联合版本激活。</summary>
            public int schema;
            /// <summary>V2 目标平台，必须匹配实际安装包。</summary>
            public string platform;
            /// <summary>V2 当前完整 RVMP 映射副本的 Base64，和文件清单一起由资源密钥签名。</summary>
            public string map;
            /// <summary>不可变目录摘要。</summary>
            public string version;
            /// <summary>V1 冻结原有依赖及文件结构，V2 绑定稳定的宿主能力和组名约定。</summary>
            public string compatibility;
            /// <summary>随安装包交付的 RSA 模数。</summary>
            public string modulus;
            /// <summary>手动检查更新时使用的索引地址。</summary>
            public string latest;
            /// <summary>发行批次，拒绝从已安装的新版本回退到旧清单。</summary>
            public long generation;
            /// <summary>精确提交的 HTTPS 目录。</summary>
            public string root;
            /// <summary>V1 只含可选文件，V2 为按物理包名升序排列的全部文件。</summary>
            public RevBundleFile[] files;
            /// <summary>只在本机通过完整检查后构建，绝不从网络反序列化运行时状态。</summary>
            [NonSerialized] internal RevBundleCatalog Catalog;
            /// <summary>曾经整组下载完成的入口。缺损时保留安装意图供手动修复，不代表当前可直接进入。</summary>
            [NonSerialized] internal HashSet<string> Installed;
            /// <summary>本次启动核对通过的本地文件，完整组以外的散件不能接入加载器。</summary>
            [NonSerialized] internal Dictionary<string, string> Mounted;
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

        /// <summary>只有整组通过复核才写入主线程路由。</summary>
        private static Dictionary<string, string> Routes = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>空表示完整发行或编辑器。</summary>
        private static Delivery _delivery;
        /// <summary>平台指定的本地目录。</summary>
        private static string _folder;
        /// <summary>先前的离线缓存或自定义加载器。</summary>
        private static Func<string, string> _previous;
        /// <summary>同一时刻只允许一个进度窗口拥有临时文件。</summary>
        public static bool Busy { get; private set; }
        /// <summary>完整包不显示玩法下载页，V2 的核心条目不计入客户端可选择下载的资源。</summary>
        public static bool Enabled => _delivery != null && (_delivery.Catalog != null ? _delivery.Catalog.Groups.Count > 0 : _delivery.files?.Length > 0);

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
            if (_builtin != null || Application.isEditor || Application.platform == RuntimePlatform.WebGLPlayer)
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
            if (plan?.schema == 2)
            {
                await InitializeLiteCatalogAsync(plan, platform, folder);
                return;
            }
            if (plan != null && (plan.schema < 0 || plan.schema > 1))
            {
                throw new InvalidDataException("不支持的内置资源目录版本");
            }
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

        /// <summary>以安装包内资源公钥验签。V1 保持旧的同名目录，V2 验证全部地址的访问范围及依赖图。</summary>
        private static Delivery Verify(string json)
        {
            var plan = ReadSigned(json, _builtin.modulus);
            if (_builtin.schema == 2)
            {
                BuildCatalog(plan, _builtin.platform, _builtin, true);
                return plan;
            }
            if (plan == null || plan.schema < 0 || plan.schema > 1 || plan.compatibility != _builtin.compatibility
                || plan.files == null || plan.files.Length != _builtin.files.Length)
            {
                throw new InvalidDataException("核心资源已更新，请安装新版客户端");
            }
            for (int i = 0; i < plan.files.Length; i++)
            {
                RevBundleFile item = plan.files[i];
                if (item == null || item.name != _builtin.files[i].name || !RevOfflineBundles.IsHash(item.sha256) || item.size <= 0)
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
            if (string.IsNullOrEmpty(json) || json.Length > 2 * 1024 * 1024)
            {
                throw new InvalidDataException("资源清单为空或超过容量限制");
            }
            var envelope = JsonUtility.FromJson<Envelope>(json);
            if (string.IsNullOrEmpty(envelope?.payload) || string.IsNullOrEmpty(envelope.signature))
            {
                throw new InvalidDataException("资源签名信封不完整");
            }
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

        /// <summary>清单和分包共用无进展重连策略，慢速传输只要持续收到字节就继续等待。</summary>
        private const double IdleSeconds = 45;

        /// <summary>用实时时钟退避，尊重源站返回的等待秒数，暂停游戏时也能响应取消。</summary>
        private static async RevTask RetryDelayAsync(int failures, int retryAfter, Func<bool> cancel)
        {
            double retryAt = Time.realtimeSinceStartupAsDouble + Math.Max(retryAfter, Math.Min(30, 1 << failures));
            while (Time.realtimeSinceStartupAsDouble < retryAt)
            {
                CheckCancel(cancel);
                await RevTask.Yield();
            }
        }

        /// <summary>手动更新时断网自动恢复。清单很小，每次重新获取整份签名数据。</summary>
        private static async RevTask<string> ReadIndexAsync(string url, Func<bool> cancel)
        {
            int failures = 0;
            while (true)
            {
                CheckCancel(cancel);
                int retryAfter;
                using (var request = UnityWebRequest.Get(url))
                {
                    request.timeout = 0;
                    var operation = request.SendWebRequest();
                    double lastChange = Time.realtimeSinceStartupAsDouble;
                    ulong previous = 0;
                    while (!operation.isDone)
                    {
                        CheckCancel(cancel);
                        if (request.downloadedBytes != previous)
                        {
                            previous = request.downloadedBytes;
                            lastChange = Time.realtimeSinceStartupAsDouble;
                        }
                        if (Time.realtimeSinceStartupAsDouble - lastChange >= IdleSeconds)
                        {
                            request.Abort();
                            break;
                        }
                        await RevTask.Yield();
                    }
                    if (request.result == UnityWebRequest.Result.Success)
                    {
                        return request.downloadHandler.text;
                    }
                    if (request.responseCode == 404 || request.responseCode == 410 || request.responseCode == 401)
                    {
                        throw new IOException("资源目录不可用 HTTP=" + request.responseCode);
                    }
                    int.TryParse(request.GetResponseHeader("Retry-After"), out retryAfter);
                }
                failures = Math.Min(5, failures + 1);
                await RetryDelayAsync(failures, retryAfter, cancel);
            }
        }

        /// <summary>只有设置页主动请求才访问最新索引。旧路由持续有效，重启后启用新版本。</summary>
        public static async RevTask<bool> UpdateAsync(Action<long, long> progress, Func<bool> cancel)
        {
            if (_builtin?.schema == 2)
            {
                throw new InvalidOperationException("请通过资源与代码联合更新检查版本");
            }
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
                string json = await ReadIndexAsync(_builtin.latest, cancel);
                var next = Verify(json);
                if (next.version == _delivery.version || next.generation <= _delivery.generation)
                {
                    return false;
                }
                long total = 0;
                var pending = new List<RevBundleFile>();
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
                await FetchBatchAsync(next.root, pending, total, progress, cancel);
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

        /// <summary>V2 只允许复用内容相同的安装包来源。未就绪的新版文件不能混读旧包或触发隐式下载。</summary>
        private static string Resolve(string name)
        {
            if (Routes.TryGetValue(name, out string path))
            {
                // 只在首次实际取得物理包路径时核对文件属性。已丢失或变动的缓存不能交给 Unity。
                if (_activeV2 != null && !IsVerified(path, _activeV2.Catalog.Files[name]))
                {
                    throw new InvalidDataException("当前版本文件已变化，请在大厅修复资源 " + name);
                }
                return path;
            }
            // 平台主包只供引擎完成引导，真实业务包的完整依赖已经来自本次快照。
            if (_activeV2 != null && name != _activeV2.platform
                && (!_activeV2.Catalog.Files.TryGetValue(name, out var file) || !UsesBuiltin(file)))
            {
                throw new InvalidDataException("当前资源目录尚未准备好该包 " + name);
            }
            return BuiltinPath(name);
        }

        /// <summary>Android 首启离线缓存如果在核对后被清走，仍可让加载器回到安装包中相同内容的原始来源。</summary>
        private static string BuiltinPath(string name)
        {
            string path = _previous?.Invoke(name);
            if (_activeV2 != null && !string.IsNullOrEmpty(path) && Path.IsPathRooted(path) && !File.Exists(path))
            {
                return null;
            }
            return path;
        }

        /// <summary>按内容复用历史缓存，禁止将远端逻辑路径直接拼入本机目录。</summary>
        private static string Local(RevBundleFile file)
        {
            return Path.Combine(_folder, file.sha256 + ".ab");
        }

        /// <summary>空组名代表所有可选文件。</summary>
        private static IEnumerable<RevBundleFile> Select(string group)
        {
            if (!Enabled)
            {
                yield break;
            }
            foreach (var file in _delivery.files)
            {
                if (file.groups.Length != 0 && (string.IsNullOrEmpty(group) || Array.IndexOf(file.groups, group) >= 0))
                {
                    yield return file;
                }
            }
        }

        /// <summary>按安装版或已激活的更新目录统计，供下载页区分总量和缺失量。</summary>
        public static long TotalBytes(string group)
        {
            long total = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in Select(group))
            {
                if (seen.Add(file.sha256))
                {
                    total = checked(total + file.size);
                }
            }
            return total;
        }

#if UNITY_EDITOR
        /// <summary>编辑器预览只使用独立目录，不挂载下载文件，也不改变原工程的加载器。</summary>
        public static void PreviewGroups(string json)
        {
            if (Busy || _activeV2 != null)
            {
                throw new InvalidOperationException("请先结束下载");
            }
            EndPreview();
            var plan = JsonUtility.FromJson<Manifest>(json).delivery;
            if (plan == null || plan.schema < 0 || plan.schema > 1)
            {
                throw new InvalidOperationException("独立分包预览只接受旧版可选目录");
            }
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
            if (_activeV2 != null && (string.IsNullOrEmpty(group)
                ? _activeV2.Installed.Count != _activeV2.Catalog.Groups.Count : !_activeV2.Installed.Contains(group)))
            {
                return false;
            }
            bool found = false;
            foreach (var file in Select(group))
            {
                found = true;
                if (_activeV2 != null && UsesBuiltin(file))
                {
                    continue;
                }
                if (!Routes.TryGetValue(file.name, out string path) || path != Local(file) || !IsVerified(path, file))
                {
                    return false;
                }
            }
            return found;
        }

        /// <summary>用文件长度与写入时间识别缓存失效，跨组共享文件复用首次校验结果。</summary>
        private static bool IsVerified(string path, RevBundleFile file)
        {
            try
            {
                var info = new FileInfo(path);
                return file.verifiedTicks != 0 && info.Exists && info.Length == file.size &&
                    info.LastWriteTimeUtc.Ticks == file.verifiedTicks;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                // 文件被清理或无法读取时只报告缺损，玩法入口重新检查后再放行。
                return false;
            }
        }

        /// <summary>V2 经摘要去重后只计算未验证的真实缺口。等长损坏也不能伪装成无需下载。</summary>
        public static long MissingBytes(string group)
        {
            long remaining = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in Select(group))
            {
                if ((_activeV2 != null && UsesBuiltin(file)) || !seen.Add(file.sha256))
                {
                    continue;
                }
                string path = Local(file);
                if (_activeV2 != null)
                {
                    if (!HasVerification(path, file))
                    {
                        remaining = checked(remaining + file.size);
                    }
                }
                else
                {
                    var local = new FileInfo(path);
                    if (!local.Exists || local.Length != file.size)
                    {
                        remaining = checked(remaining + file.size);
                    }
                }
            }
            return remaining;
        }

        /// <summary>提供设置页和 GM 可读的版本、存储位置与空间信息。</summary>
        public static string Status()
        {
            if (!Enabled)
            {
                return _activeV2 != null && !ReferenceEquals(_activeV2, _builtin)
                    ? "完整包，当前资源 " + _activeV2.version.Substring(0, 8) : "完整资源已内置";
            }
            long total = TotalBytes(null);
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
                var entries = new List<RevBundleFile>(Select(group));
                if (entries.Count == 0)
                {
                    throw new ArgumentException("未知资源组 " + group);
                }
                if (_activeV2 != null)
                {
                    await EnsureCatalogGroupAsync(group, entries, progress, cancel);
                    return;
                }
                var pending = new List<RevBundleFile>();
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
                await FetchBatchAsync(_delivery.root, pending, total, progress, cancel);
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

        /// <summary>旧版保留时间戳格式。V2 额外绑定文件身份和长度，不能把另一份同长度文件的记录直接挪来使用。</summary>
        private static string VerificationStamp(RevBundleFile file, long ticks)
        {
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            return file.dependencies == null ? ticks.ToString(culture)
                : "RVAB2 " + file.sha256 + " " + file.size.ToString(culture) + " " + ticks.ToString(culture);
        }

        /// <summary>只接受当前内容对应的有限长度校验记录。删除、截断或改动的记录要求下次常规校验重新计算摘要。</summary>
        private static bool HasStamp(string path, RevBundleFile file, long ticks)
        {
            var receipt = new FileInfo(path + ".verified");
            return receipt.Exists && receipt.Length <= 256 && (receipt.Attributes & FileAttributes.ReparsePoint) == 0
                && File.ReadAllText(receipt.FullName) == VerificationStamp(file, ticks);
        }

        /// <summary>面板与诊断只看可复用的验证证据，不在主线程计算文件摘要或激活任何路由。</summary>
        private static bool HasVerification(string path, RevBundleFile file)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length != file.size)
                {
                    return false;
                }
                long ticks = info.LastWriteTimeUtc.Ticks;
                return (ticks != 0 && file.verifiedTicks == ticks) || HasStamp(path, file, ticks);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>按文件身份复用摘要记录。只对旧缓存、未通过验证或发生变化的文件重新计算 SHA-256。</summary>
        private static bool ReuseOrVerify(string path, RevBundleFile file)
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != file.size)
            {
                file.verifiedTicks = 0;
                return false;
            }
            long ticks = info.LastWriteTimeUtc.Ticks;
            if (ticks != 0 && file.verifiedTicks == ticks)
            {
                return true;
            }
            file.verifiedTicks = 0;
            try
            {
                if (HasStamp(path, file, ticks))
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
        private static void RememberVerified(string path, RevBundleFile file, long ticks)
        {
            file.verifiedTicks = ticks;
            try
            {
                File.WriteAllText(path + ".verified", VerificationStamp(file, ticks));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                // 只读安装目录无需为保存加速记录而重复下载。
            }
        }

        /// <summary>在后台线程按流校验，避免把大包读进托管堆。</summary>
        private static bool Valid(string path, RevBundleFile file)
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

        /// <summary>同一摘要只写一次。三个请求共享队列，大包优先，避免最后只剩大包独占慢连接。</summary>
        private static async RevTask FetchBatchAsync(string root, List<RevBundleFile> pending, long total, Action<long, long> progress, Func<bool> cancel)
        {
            if (pending.Count == 0)
            {
                return;
            }
            Directory.CreateDirectory(_folder);
            var hashes = new HashSet<string>();
            pending.RemoveAll(file => !hashes.Add(file.sha256));
            pending.Sort((left, right) => right.size.CompareTo(left.size));
            CheckDownloadSpace(pending);
            long bytes = 0;
            foreach (var item in pending)
            {
                bytes += item.size;
            }
            int next = 0;
            long received = total - bytes;
            Exception failure = null;
            // 所有队列和进度操作都在 Unity 线程完成。失败后等在途请求保存断点再交还 Busy。
            bool Stopped() => failure != null || cancel?.Invoke() == true;
            async RevTask Worker()
            {
                try
                {
                    while (next < pending.Count)
                    {
                        CheckCancel(Stopped);
                        var file = pending[next++];
                        long previous = 0;
                        // 以当前文件的有效位置替换旧值，重试与续传不会重复累计字节。
                        void Report(long position)
                        {
                            received += position - previous;
                            previous = position;
                            progress?.Invoke(received, total);
                        }
                        await FetchAsync(root, file, Report, Stopped);
                        Report(file.size);
                    }
                }
                catch (Exception error)
                {
                    failure ??= error;
                }
            }
            var workers = new RevTask[Math.Min(RevBundleStorage.ParallelFiles, pending.Count)];
            for (int i = 0; i < workers.Length; i++)
            {
                workers[i] = Worker();
            }
            await RevTask.WhenAll(workers);
            if (failure != null)
            {
                throw failure;
            }
        }

        /// <summary>只接受与请求起点及签名清单长度一致的响应。服务器忽略 Range 时按完整文件处理。</summary>
        private static long ResponseStart(UnityWebRequest request, long offset, long size)
        {
            if (request.responseCode == 200)
            {
                return 0;
            }
            if (request.responseCode == 206 && request.GetResponseHeader("Content-Range") == $"bytes {offset}-{size - 1}/{size}")
            {
                return offset;
            }
            return -1;
        }

        /// <summary>合并已确认起点的临时段。中途退出后从已落盘长度继续，重复合并时跳过已写部分。</summary>
        private static bool CommitSegment(string final, RevBundleFile file, long start)
        {
            string part = final + ".part";
            string segment = part + ".range";
            long length = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (start >= 0 && start <= length && File.Exists(segment))
            {
                long end = start + new FileInfo(segment).Length;
                if (end > length && end <= file.size)
                {
                    if (start == 0)
                    {
                        File.Delete(part);
                        File.Move(segment, part);
                    }
                    else
                    {
                        using var source = File.OpenRead(segment);
                        source.Position = length - start;
                        using var target = new FileStream(part, FileMode.Append, FileAccess.Write);
                        source.CopyTo(target);
                    }
                }
            }
            File.Delete(segment);
            File.Delete(segment + ".offset");
            if (Valid(part, file))
            {
                File.Delete(final);
                File.Move(part, final);
                RememberVerified(final, file, File.GetLastWriteTimeUtc(final).Ticks);
                return true;
            }
            if (File.Exists(part) && new FileInfo(part).Length >= file.size)
            {
                File.Delete(part);
            }
            return false;
        }

        /// <summary>传输没有总时限。只有无字节进展时重连，掉线后持续退避，玩家取消时保留已收到的内容。</summary>
        private static async RevTask FetchAsync(string root, RevBundleFile file, Action<long> progress, Func<bool> cancel)
        {
            string final = Local(file);
            string part = final + ".part";
            string segment = part + ".range";
            string marker = segment + ".offset";
            string url = root + file.sha256 + ".ab";
            bool installed = false;
            // 上次进程被系统关闭时，已确认响应头的临时段仍可接续。
            if (File.Exists(segment) || File.Exists(marker) || File.Exists(part) && new FileInfo(part).Length >= file.size)
            {
                await RevOfflineBundles.DiskAsync(() =>
                {
                    long start = File.Exists(marker) && long.TryParse(File.ReadAllText(marker), out long saved) ? saved : -1;
                    installed = CommitSegment(final, file, start);
                });
            }
            int failures = 0;
            while (!installed)
            {
                CheckCancel(cancel);
                long offset = File.Exists(part) ? new FileInfo(part).Length : 0;
                // 等首字节时也要显示真实下载的取消入口，断网不会困住玩家。
                progress(offset);
                CheckCancel(cancel);
                long start = -1;
                long response;
                bool stopped = false;
                bool diskError;
                int retryAfter;
#if UNITY_EDITOR
                if (PreviewOffline)
                {
                    throw new IOException("模拟断网，缺少 " + file.name);
                }
                _lastUrl = url;
                _requestedOffset = offset;
                _requests++;
#endif
                using (var request = new UnityWebRequest(url, "GET"))
                {
                    request.timeout = 0;
                    if (offset > 0)
                    {
                        request.SetRequestHeader("Range", "bytes=" + offset + "-");
                    }
                    request.downloadHandler = new DownloadHandlerFile(segment) { removeFileOnAbort = false };
                    var operation = request.SendWebRequest();
                    double lastChange = Time.realtimeSinceStartupAsDouble;
                    long previous = 0;
                    while (!operation.isDone)
                    {
                        long current = (long)request.downloadedBytes;
                        if (current > previous)
                        {
                            lastChange = Time.realtimeSinceStartupAsDouble;
#if UNITY_EDITOR
                            _received += current - previous;
#endif
                            previous = current;
                            if (start < 0)
                            {
                                start = ResponseStart(request, offset, file.size);
                                if (start >= 0)
                                {
                                    File.WriteAllText(marker, start.ToString());
                                }
                            }
                            if (start >= 0)
                            {
                                progress(Math.Max(offset, Math.Min(file.size, start + current)));
                            }
                        }
                        stopped = cancel?.Invoke() == true;
#if UNITY_EDITOR
                        stopped |= _abort || PreviewOffline;
#endif
                        if (stopped || current > file.size || Time.realtimeSinceStartupAsDouble - lastChange >= IdleSeconds)
                        {
                            request.Abort();
                            break;
                        }
                        await RevTask.Yield();
                    }
                    response = request.responseCode;
                    if (start < 0)
                    {
                        start = ResponseStart(request, offset, file.size);
                    }
                    diskError = request.result == UnityWebRequest.Result.DataProcessingError;
                    int.TryParse(request.GetResponseHeader("Retry-After"), out retryAfter);
#if UNITY_EDITOR
                    _received += Math.Max(0, (long)request.downloadedBytes - previous);
                    _http = response;
                    _error = request.error;
                    if (offset > 0)
                    {
                        _resumeInfo = $"上次续传 {file.name} 起点={offset} HTTP={response}";
                    }
                    if (start < 0)
                    {
                        _failureInfo = $"上次异常 {file.name} HTTP={response} {_error}";
                    }
#endif
                }
                // 先释放下载句柄再合并，取消也保存断点。完整包只有通过摘要校验才可安装。
                await RevOfflineBundles.DiskAsync(() =>
                {
                    installed = CommitSegment(final, file, start);
                    if (!installed && response == 416)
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
                // 错误地址和本地写盘失败需要调用方处理。限流、断网、网关错误则自动恢复。
                if (diskError || response == 404 || response == 410 || response == 401)
                {
                    throw new IOException($"资源下载失败 {file.name} HTTP={response}");
                }
                long savedBytes = File.Exists(part) ? new FileInfo(part).Length : 0;
                failures = savedBytes > offset ? 0 : Math.Min(5, failures + 1);
                await RetryDelayAsync(failures, retryAfter, cancel);
            }
        }

        /// <summary>只清理本模块按摘要命名的文件。调用方必须先离开相关玩法。</summary>
        public static void Clear()
        {
            if (_activeV2 != null)
            {
                throw new InvalidOperationException("V2 目录清理需要先保护核心和可回退版本");
            }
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
                    (name.Substring(64) == ".ab" || name.Substring(64) == ".ab.verified" || name.Substring(64) == ".ab.part" || name.Substring(64) == ".ab.part.range.offset" || name.Substring(64) == ".ab.part.range"))
                {
                    File.Delete(path);
                }
            }
        }
    }
}
