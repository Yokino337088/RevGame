#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Revolution
{
    /// <summary>编辑器使用独立的下载目录。只有通过验签的清单才允许跨 Play 复用。</summary>
    public static partial class RevBundleGroups
    {
        /// <summary>当前预览任务的取消请求。</summary>
        private static bool _abort;
        /// <summary>只影响编辑器分包网络，断网后继续允许本机缓存命中。</summary>
        public static bool PreviewOffline { get; set; }
        /// <summary>最近请求地址和下载器错误。</summary>
        private static string _lastUrl, _error;
        /// <summary>记录上一条续传和异常，即使随后更多小包成功也能回看原因。</summary>
        private static string _resumeInfo, _failureInfo;
        /// <summary>本次 Play 的实际请求数和成功通过摘要的文件数。</summary>
        private static int _requests, _verified;
        /// <summary>最近响应、含在途数据的累计接收量和续传起点。</summary>
        private static long _http, _received, _requestedOffset;
        /// <summary>平台预览之间不共用可写文件。</summary>
        public static string PreviewPlatform { get; private set; }

        /// <summary>切换环境前归零统计，关闭域重载也不会污染下次预览。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetTrace()
        {
            _requests = _verified = 0;
            _http = _received = _requestedOffset = 0;
            _lastUrl = _error = _resumeInfo = _failureInfo = PreviewPlatform = null;
            PreviewOffline = _abort = Busy = false;
            _delivery = _builtin = null;
            Routes.Clear();
        }

        /// <summary>取消实际下载，包括设置页和自动预取，等待正常清理。</summary>
        public static void AbortPreview()
        {
            _abort = Busy;
        }

        /// <summary>校验平台、摘要、文件名和来源后才能把远端清单交给与玩家共用的下载器。</summary>
        private static Delivery PreviewCatalog(string text, string modulus, string source, string platform)
        {
            var plan = ReadSigned(text, modulus);
            if (plan == null || plan.schema < 0 || plan.schema > 1 || !RevOfflineBundles.IsHash(plan.version) || plan.files == null || plan.files.Length == 0 ||
                !plan.root.StartsWith(source, StringComparison.Ordinal) ||
                !plan.root.EndsWith("/" + platform + "/bundles/", StringComparison.Ordinal))
            {
                throw new InvalidDataException("目录平台或来源不匹配");
            }
            var names = new HashSet<string>();
            foreach (var entry in plan.files)
            {
                if (!RevOfflineBundles.IsHash(entry.sha256) || entry.size <= 0 || entry.groups == null ||
                    entry.groups.Length == 0 || !names.Add(entry.name))
                {
                    throw new InvalidDataException("存在无效资源记录");
                }
            }
            plan.modulus = modulus;
            plan.latest = source + "game-assets/" + platform + "/latest.json";
            return plan;
        }

        /// <summary>自动模式允许断网时使用之前验签的清单，强制联网检查必须拿到真实响应。</summary>
        public static async RevTask<string> OpenPreviewAsync(string source, string platform, string modulus, bool requireNetwork)
        {
            if (Busy || _activeV2 != null || (platform != "PC" && platform != "Android"))
            {
                throw new InvalidOperationException("请等待当前任务结束，平台只支持 PC 或 Android");
            }
            if (PreviewOffline)
            {
                throw new IOException("模拟断网中，请关闭模拟断网后重新连接");
            }
            string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "../Library/RevGroupPreview", platform));
            string index = Path.Combine(folder, "catalog.json");
            // Raw 分支指针可能在边缘节点缓存五分钟。预览连接每次读取新指针，AB 地址仍按内容复用。
            string url = source + "game-assets/" + platform + "/latest.json?preview=" + DateTime.UtcNow.Ticks;
            Busy = true;
            try
            {
                string text;
                string origin;
                using (var request = UnityWebRequest.Get(url))
                {
                    request.timeout = 15;
                    var operation = request.SendWebRequest();
                    while (!operation.isDone)
                    {
                        CheckCancel(null);
                        await RevTask.Yield();
                    }
                    if (request.result == UnityWebRequest.Result.Success)
                    {
                        text = request.downloadHandler.text;
                        origin = "GitHub HTTP " + request.responseCode;
                    }
                    else if (!requireNetwork && File.Exists(index))
                    {
                        text = File.ReadAllText(index);
                        origin = "离线缓存，GitHub " + request.error;
                    }
                    else
                    {
                        throw new IOException("GitHub 清单读取失败 " + request.error);
                    }
                }
                var plan = PreviewCatalog(text, modulus, source, platform);
                Directory.CreateDirectory(folder);
                File.WriteAllText(index + ".tmp", text);
                if (File.Exists(index))
                {
                    File.Replace(index + ".tmp", index, null);
                }
                else
                {
                    File.Move(index + ".tmp", index);
                }
                ResetTrace();
                _folder = folder;
                _builtin = _delivery = plan;
                PreviewPlatform = platform;
                _lastUrl = url;
                _http = origin.StartsWith("GitHub", StringComparison.Ordinal) ? 200 : 0;
                if (File.Exists(Receipt))
                {
                    try
                    {
                        var active = Verify(File.ReadAllText(Receipt));
                        if (active.generation > plan.generation)
                        {
                            _delivery = active;
                        }
                    }
                    catch (Exception error)
                    {
                        _error = error.Message;
                    }
                }
                return origin + " 验签通过 " + platform + " " + plan.version;
            }
            finally
            {
                Busy = _abort = false;
            }
        }

        /// <summary>列出实际资源组，区分文件大小统计、已验证并登记、断点和网络响应。</summary>
        public static string PreviewDetails()
        {
            if (!Enabled)
            {
                return "未启用预览";
            }
            var groups = new SortedSet<string>();
            long partial = 0;
            foreach (var file in _delivery.files)
            {
                groups.UnionWith(file.groups);
                var part = new FileInfo(Local(file) + ".part");
                if (part.Exists)
                {
                    partial += part.Length;
                }
            }
            var report = new StringBuilder();
            report.AppendLine($"模拟断网={PreviewOffline} {PreviewPlatform} {Status()} 忙={Busy} 请求={_requests} 新验收={_verified}");
            report.AppendLine($"HTTP={_http} 实收={_received} 续传起点={_requestedOffset} 断点={partial} {_error}");
            if (!string.IsNullOrEmpty(_resumeInfo))
            {
                report.AppendLine(_resumeInfo);
            }
            if (!string.IsNullOrEmpty(_failureInfo))
            {
                report.AppendLine(_failureInfo);
            }
            report.AppendLine(_lastUrl);
            report.AppendLine(_folder);
            foreach (string group in groups)
            {
                int count = 0;
                int ready = 0;
                foreach (var file in Select(group))
                {
                    count++;
                    if (Routes.ContainsKey(file.name))
                    {
                        ready++;
                    }
                }
                report.AppendLine($"{group} 缺少={MissingBytes(group)}/{TotalBytes(group)} 已登记={ready}/{count}");
            }
            return report.ToString();
        }

        /// <summary>按组复现首次下载。共用文件同时影响其他组，下一次核对会重新计算。</summary>
        public static string ClearPreviewGroup(string group)
        {
            if (Busy || PreviewPlatform == null || string.IsNullOrEmpty(group))
            {
                return "请指定空闲预览的单个组名";
            }
            int count = 0;
            foreach (var file in Select(group))
            {
                string path = Local(file);
                File.Delete(path + ".verified");
                file.verifiedTicks = 0;
                File.Delete(path);
                File.Delete(path + ".part");
                File.Delete(path + ".part.range");
                File.Delete(path + ".part.range.offset");
                Routes.Remove(file.name);
                count++;
            }
            return $"已重置 {group} 的 {count} 项，共用文件同步清除";
        }

        /// <summary>仅在预览目录内制造一个等长坏包，便于观察 SHA 校验能否修复。</summary>
        public static string DamagePreview(string group)
        {
            if (Busy || PreviewPlatform == null)
            {
                return "请先连接测试目录并等待空闲";
            }
            foreach (var file in Select(group))
            {
                string path = Local(file);
                if (File.Exists(path) && new FileInfo(path).Length == file.size)
                {
                    // 强制撤销记录，覆盖文件系统时间精度不足的等长损坏场景。
                    File.Delete(path + ".verified");
                    file.verifiedTicks = 0;
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                    int first = stream.ReadByte();
                    stream.Position = 0;
                    stream.WriteByte((byte)(first ^ 1));
                    Routes.Remove(file.name);
                    return "已模拟等长损坏 " + file.name;
                }
            }
            return "请先下载该组";
        }

        /// <summary>退出时可选择保留下载文件，以便下次 Play 验证复用。</summary>
        public static void LeavePreview(bool clear)
        {
            if (Busy)
            {
                throw new InvalidOperationException("下载停止后再退出");
            }
            if (clear)
            {
                Clear();
                if (Enabled && PreviewPlatform != null)
                {
                    File.Delete(Path.Combine(_folder, "catalog.json"));
                }
            }
            ResetTrace();
        }
    }
}
#endif
