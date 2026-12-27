using System;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace Revolution
{
    /// <summary>只传输已限定大小的补丁信封和方法文件。大资源继续使用 RevBundleGroups 的并行下载器。</summary>
    internal static class RevPatchTransfer
    {
        /// <summary>限制连续无进展的等待时间，持续收到字节的慢速连接不会因总时长被中断。</summary>
        private const double IdleSeconds = 45;
        /// <summary>连续失败后交还 UI 重试。已保存的断点和已验证的完整方法都不会删除。</summary>
        private const int Attempts = 3;

        /// <summary>直接限制进入托管内存的字节数。远端 Content-Length 缺失或失真也不能突破本地上限。</summary>
        private sealed class Receiver : DownloadHandlerScript
        {
            /// <summary>允许的最大正文。清单使用固定上限，代码文件使用签名大小。</summary>
            private readonly int _limit;
            /// <summary>当前请求拥有的正文，只在读取结束后交出一次。</summary>
            private readonly MemoryStream _body = new MemoryStream();
            /// <summary>中止请求前记录状态，避免平台在 Abort 之后清空用于续传校验的响应信息。</summary>
            internal long Status;
            /// <summary>仅在收到 206 时保存的字节区间。</summary>
            internal string ContentRange;
            /// <summary>记录本轮等待是否已观察到取消，即使取消回调只返回一次 true 也生效。</summary>
            internal bool Cancelled;
            /// <summary>Unity 可能同时把越界标记为传输错误，调用方需优先显示越界原因。</summary>
            internal bool Overflow
            {
                get;
                private set;
            }

            /// <summary>为 Unity 的网络回调分配一块可重复使用的固定缓冲。</summary>
            internal Receiver(int limit) : base(new byte[Math.Min(16 * 1024, limit)])
            {
                _limit = limit;
            }

            /// <summary>回调只复制实际收到的部分。超过声明值就让 Unity 中止请求。</summary>
            protected override bool ReceiveData(byte[] data, int dataLength)
            {
                if (dataLength <= 0)
                {
                    return true;
                }
                if (data == null || dataLength > _limit - _body.Length)
                {
                    Overflow = true;
                    return false;
                }
                _body.Write(data, 0, dataLength);
                return true;
            }

            /// <summary>把接收内容接到有效前缀后面。服务器忽略 Range 返回 200 时，前缀必须为空。</summary>
            internal byte[] Join(byte[] prefix)
            {
                if (prefix.Length == 0)
                {
                    return _body.ToArray();
                }
                if (_body.Length > _limit - prefix.Length)
                {
                    throw new InvalidDataException("断点续传超过已签名的文件长度");
                }
                var bytes = new byte[prefix.Length + (int)_body.Length];
                Buffer.BlockCopy(prefix, 0, bytes, 0, prefix.Length);
                Buffer.BlockCopy(_body.GetBuffer(), 0, bytes, prefix.Length, (int)_body.Length);
                return bytes;
            }
        }

        /// <summary>只在主线程询问 UI 是否取消。取消属于本次请求，不改变当前运行版。</summary>
        internal static void CheckCancel(Func<bool> cancel, bool observed = false)
        {
            if (observed || cancel?.Invoke() == true)
            {
                throw new OperationCanceledException("已取消补丁更新");
            }
        }

        /// <summary>进度事件与底层网络分开。用实时时钟退避，暂停菜单中也能继续，等待期间仍可取消。</summary>
        private static async RevTask Backoff(int attempt, Func<bool> cancel)
        {
            if (attempt == 0)
            {
                return;
            }
            double end = Time.realtimeSinceStartupAsDouble + 0.5 * attempt;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                CheckCancel(cancel);
                await RevTaskScheduler.NextFrame();
            }
        }

        /// <summary>每次只向白名单中的精确地址发送 GET。拒绝重定向，防止跳转到另一个主机或协议。</summary>
        private static UnityWebRequest Create(string url, Receiver receiver, int offset)
        {
            var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET)
            {
                downloadHandler = receiver,
                redirectLimit = 0,
                timeout = 0
            };
            if (offset > 0)
            {
                request.SetRequestHeader("Range", "bytes=" + offset.ToString(CultureInfo.InvariantCulture) + "-");
            }
            return request;
        }

        /// <summary>只在进度变化时通知界面。取消或连接停滞时先停止请求，再交回调用者处理已收到的断点。</summary>
        private static async RevTask WaitAsync(UnityWebRequest request, Receiver body, int offset, int limit, Action<long> progress, Func<bool> cancel)
        {
            var operation = request.SendWebRequest();
            double changedAt = Time.realtimeSinceStartupAsDouble;
            ulong count = 0;
            while (!operation.isDone)
            {
                if (request.downloadedBytes != count)
                {
                    count = request.downloadedBytes;
                    changedAt = Time.realtimeSinceStartupAsDouble;
                    int start = request.responseCode == 206 ? offset : 0;
                    progress?.Invoke(Math.Min(limit, start + (long)count));
                }
                body.Cancelled = cancel?.Invoke() == true;
                if (body.Cancelled || Time.realtimeSinceStartupAsDouble - changedAt >= IdleSeconds)
                {
                    break;
                }
                await RevTaskScheduler.NextFrame();
            }
            body.Status = request.responseCode;
            if (body.Status == 206)
            {
                body.ContentRange = request.GetResponseHeader("Content-Range");
            }
            if (!operation.isDone)
            {
                request.Abort();
            }
        }

        /// <summary>鉴权、资源不存在和重定向错误不靠盲目重试解决。暂时断网、限速和服务端故障允许重试。</summary>
        private static void CheckResponse(Receiver receiver)
        {
            if (receiver.Overflow)
            {
                throw new InvalidDataException("服务器返回的补丁超过声明长度");
            }
            long code = receiver.Status;
            if (code >= 300 && code < 500 && code != 408 && code != 416 && code != 429)
            {
                throw new IOException("补丁服务不可用，HTTP " + code);
            }
        }

        /// <summary>清单本身是可变指针，每次都必须获取完整的同一响应，禁止拿上一次的前缀续传。</summary>
        internal static async RevTask<byte[]> IndexAsync(string url, Func<bool> cancel)
        {
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                await Backoff(attempt, cancel);
                CheckCancel(cancel);
                var body = new Receiver(RevPatchTrust.EnvelopeLimit);
                using var request = Create(url, body, 0);
                await WaitAsync(request, body, 0, RevPatchTrust.EnvelopeLimit, null, cancel);
                CheckCancel(cancel, body.Cancelled);
                CheckResponse(body);
                if (request.result == UnityWebRequest.Result.Success && request.responseCode == 200)
                {
                    return body.Join(Array.Empty<byte>());
                }
            }
            throw new IOException("暂时无法取得补丁版本，请检查网络后重试");
        }

        /// <summary>只有长度未满的断点可以使用。内容即使被改写，完成后的整文件复核也不会允许它进入 VM。</summary>
        private static byte[] ReadPartial(string path, int limit)
        {
            var file = new FileInfo(path);
            if (file.Exists && file.Length > 0 && file.Length < limit)
            {
                return RevPatchStore.ReadBounded(path, limit);
            }
            return Array.Empty<byte>();
        }

        /// <summary>只有明确的 200 全量或与请求位置完全一致的 206 分段可补齐文件，其它响应不能当作字节码。</summary>
        private static byte[] Merge(Receiver body, byte[] prefix, int size)
        {
            if (body.Status == 200)
            {
                return body.Join(Array.Empty<byte>());
            }
            if (body.Status == 206)
            {
                string expected = FormattableString.Invariant($"bytes {prefix.Length}-{size - 1}/{size}");
                if (string.Equals(body.ContentRange, expected, StringComparison.OrdinalIgnoreCase))
                {
                    return body.Join(prefix);
                }
            }
            return null;
        }

        /// <summary>一个方法一个持久断点。校验完成才写正式文件，用户取消也保留已收的有效分段。</summary>
        internal static async RevTask FetchAsync(string url, string path, RevPatchFile file, Action<long> progress, Func<bool> cancel)
        {
            string part = path + ".part";
            byte[] prefix = ReadPartial(part, file.size);
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                await Backoff(attempt, cancel);
                CheckCancel(cancel);
                var body = new Receiver(file.size);
                using var request = Create(url, body, prefix.Length);
                await WaitAsync(request, body, prefix.Length, file.size, progress, cancel);
                CheckResponse(body);

                // 服务端不支持续传或返回无效范围时丢弃旧断点。网络错误没有可用正文时保留此前的断点。
                byte[] bytes = Merge(body, prefix, file.size);
                if (body.Status == 416 || (body.Status == 206 && bytes == null))
                {
                    if (File.Exists(part))
                    {
                        File.Delete(part);
                    }
                    prefix = Array.Empty<byte>();
                }
                else if (bytes != null && bytes.Length == file.size)
                {
                    bool valid = false;
                    await RevPatchStore.Background(() =>
                    {
                        valid = RevPatchTrust.Digest(bytes) == file.sha256;
                        if (valid)
                        {
                            RevPatchStore.WriteAtomic(path, bytes);
                        }
                        if (File.Exists(part))
                        {
                            File.Delete(part);
                        }
                    });
                    CheckCancel(cancel, body.Cancelled);
                    if (valid)
                    {
                        progress?.Invoke(file.size);
                        return;
                    }
                    // 摘要错误可能源自一个损坏的旧断点。下一次从头下载，绝不反复拼接同一前缀。
                    prefix = Array.Empty<byte>();
                }
                else if (bytes != null && bytes.Length > prefix.Length)
                {
                    prefix = bytes;
                    await RevPatchStore.Background(() => RevPatchStore.WriteAtomic(part, bytes));
                }
                CheckCancel(cancel, body.Cancelled);
            }
            throw new IOException("补丁传输失败或校验不一致，重试时保留已完成方法 " + file.id);
        }
    }
}
