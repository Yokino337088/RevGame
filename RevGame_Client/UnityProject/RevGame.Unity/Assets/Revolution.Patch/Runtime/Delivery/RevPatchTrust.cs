using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Scripting;

namespace Revolution
{
    /// <summary>维护本次安装包的信任边界。先验签原始字节，再读取任何版本、方法或地址。</summary>
    internal sealed class RevPatchTrust
    {
        /// <summary>网络和磁盘共用上限，避免损坏或意外超大的目录占满玩家内存。</summary>
        internal const int EnvelopeLimit = 2 * 1024 * 1024;
        /// <summary>固定目录模板只允许服务端填入完整 Git 提交号。</summary>
        private const string Marker = "{commit}";
        /// <summary>严格 UTF-8 解码，非法字符不可替换后继续解析。</summary>
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        /// <summary>只接受二进制载荷和签名的 Base64 编码。其它未签字段不参与任何决定。</summary>
        [Serializable, Preserve]
        private sealed class Envelope
        {
            /// <summary>未改换行、缩进或键顺序的原始 JSON 字节。</summary>
            public string payload;
            /// <summary>覆盖完整载荷的 RSA-SHA256 签名。</summary>
            public string signature;
        }

        /// <summary>构造时拷贝并排序的宿主方法表，后续按相同下标逐一检查身份。</summary>
        internal readonly RevPatchRelease Builtin;
        /// <summary>云端唯一可变指针。对象请求必须改用不可变的签名目录。</summary>
        internal readonly string Latest;
        /// <summary>发布端公钥模数，只从宿主构建参数读取。</summary>
        private readonly byte[] _publicKey;
        /// <summary>签名对象目录中提交号左侧的固定地址。</summary>
        private readonly string _prefix;
        /// <summary>签名对象目录中提交号右侧的平台和目录。</summary>
        private readonly string _suffix;
#if UNITY_EDITOR || REV_AUTOMATION
        /// <summary>预览公钥只验证局域网版本，不能验证云端清单。</summary>
        private readonly byte[] _previewKey;
        /// <summary>进一步缩小开发者允许连接的内网 IP 范围，空表示仅使用内置私网限制。</summary>
        private readonly string[] _previewHosts;
#endif

        /// <summary>正式渠道、缺少独立预览密钥或未编入测试能力时，局域网入口始终关闭。</summary>
        internal bool PreviewEnabled
        {
            get
            {
#if UNITY_EDITOR || REV_AUTOMATION
                return _previewKey != null;
#else
                return false;
#endif
            }
        }

        /// <summary>在注册完方法之后运行一次。配置和 VM 契约不一致时禁止启用远端内容。</summary>
        internal RevPatchTrust(RevPatchDeliveryConfig config)
        {
            if (config?.Builtin == null)
            {
                throw new ArgumentException("缺少 RevPatch 内置版本");
            }
            Builtin = config.Builtin.Snapshot();
            VerifyCatalog(Builtin, true);
            string registered = RevPatch.Contract;
            if (Builtin.contract != registered)
            {
                // 短摘要定位渠道或生成桥错配。不要用安装清单反向补注册方法，也不能跳过校验。
                throw new InvalidDataException("补丁注册表与安装基线不一致。预期 " + Builtin.files.Length + " 项 " +
                    Builtin.contract.Substring(0, 12) + "，实际 " + registered.Substring(0, 12) + "。" + RevPatch.Status());
            }
            _publicKey = DecodeKey(config.PublicKey);
            Latest = config.Latest;
            Uri index = ParseUrl(Latest, false);
            string template = config.RootTemplate ?? string.Empty;
            int mark = template.IndexOf(Marker, StringComparison.Ordinal);
            if (mark <= 0 || mark != template.LastIndexOf(Marker, StringComparison.Ordinal) ||
                !template.EndsWith("/", StringComparison.Ordinal) ||
                !SameOrigin(index, ParseUrl(template.Replace(Marker, new string('0', 40)), false)))
            {
                throw new InvalidDataException("补丁目录必须和版本清单同源且只含一个提交号占位符");
            }
            _prefix = template.Substring(0, mark);
            _suffix = template.Substring(mark + Marker.Length);
#if UNITY_EDITOR || REV_AUTOMATION
            if (Builtin.channel == "preview" && !string.IsNullOrWhiteSpace(config.PreviewKey))
            {
                _previewKey = DecodeKey(config.PreviewKey);
                if (Convert.ToBase64String(_previewKey) == Convert.ToBase64String(_publicKey))
                {
                    throw new InvalidDataException("局域网预览需要独立的签名密钥");
                }
                _previewHosts = (string[])config.PreviewHosts?.Clone();
            }
#endif
        }

        /// <summary>拒绝格式错误、位数不足或过大的 RSA 模数。只允许公开参数，私钥始终留在发布环境。</summary>
        private static byte[] DecodeKey(string text)
        {
            byte[] key = Convert.FromBase64String(text ?? string.Empty);
            if (key.Length < 256 || key.Length > 512 || key[0] < 128)
            {
                throw new InvalidDataException("补丁公钥应为 2048 至 4096 位 RSA 模数");
            }
            return key;
        }

        /// <summary>收到清单和冷启动恢复均经过这里。预览来源也必须验签，签名失败绝不改用另一把密钥。</summary>
        internal RevPatchDocument Read(byte[] bytes, bool preview, string requestedUrl = null)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > EnvelopeLimit)
            {
                throw new InvalidDataException("补丁清单为空或超过容量限制");
            }
            byte[] key = _publicKey;
            if (preview)
            {
                RequirePreview();
#if UNITY_EDITOR || REV_AUTOMATION
                key = _previewKey;
#endif
            }

            // 仅解码外层信封。此时还不能采信任何平台、批次、地址或文件名。
            var envelope = JsonUtility.FromJson<Envelope>(Utf8.GetString(bytes));
            if (string.IsNullOrEmpty(envelope?.payload) || string.IsNullOrEmpty(envelope.signature))
            {
                throw new InvalidDataException("补丁清单没有完整签名");
            }
            byte[] payload = Convert.FromBase64String(envelope.payload);
            byte[] signature = Convert.FromBase64String(envelope.signature);
            using (RSA rsa = RSA.Create())
            {
                rsa.ImportParameters(new RSAParameters { Modulus = key, Exponent = new byte[] { 1, 0, 1 } });
                if (signature.Length != key.Length || !rsa.VerifyData(payload, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                {
                    throw new InvalidDataException("补丁清单签名无效");
                }
            }

            // 校验的是刚才验过的同一块内存。磁盘被改写也不会改变本次解析的载荷。
            var release = JsonUtility.FromJson<RevPatchRelease>(Utf8.GetString(payload));
            VerifyCatalog(release, false);
            ValidateRoot(release, preview, requestedUrl);
            return new RevPatchDocument(release, bytes, Digest(payload), preview);
        }

        /// <summary>远端只能替换同一契约内的方法实现，不得添加 ID、修改参数或删减成员。</summary>
        private void VerifyCatalog(RevPatchRelease release, bool builtin)
        {
            if (release == null || release.schema != 1 || (release.platform != "PC" && release.platform != "Android") ||
                (release.channel != "preview" && release.channel != "release") || !IsHex(release.host, 64) ||
                !IsHex(release.contract, 64) || !IsHex(release.codeVersion, 64) || !IsHex(release.resourceVersion, 64) ||
                release.generation < (builtin ? 0L : 1L) || (!builtin && !IsHex(release.source, 40)) ||
                release.files == null || release.files.Length == 0 || release.files.Length > 512 || release.notes?.Length > 4096)
            {
                throw new InvalidDataException("补丁清单版本、身份或容量不符合协议");
            }
            if (!builtin)
            {
                if (release.platform != Builtin.platform || release.channel != Builtin.channel)
                {
                    throw new InvalidDataException("更新清单与当前平台或渠道不匹配");
                }
                if (release.host != Builtin.host || release.contract != Builtin.contract || release.files.Length != Builtin.files.Length)
                {
                    throw new InvalidDataException("基础程序或方法接口已变化，请安装新版客户端");
                }
                if (release.resourceVersion != Builtin.resourceVersion && string.IsNullOrEmpty(release.resources))
                {
                    throw new InvalidDataException("更新缺少配套的资源签名清单");
                }
            }

            // 编译器和发布脚本都按 Ordinal 排序。逐条比较而非只看数量，防止同数目的重复和替换。
            Array.Sort(release.files, (a, b) => string.CompareOrdinal(a?.id, b?.id));
            int total = 0;
            var ordered = new StringBuilder(release.files.Length * 65);
            var signatures = new StringBuilder();
            for (int i = 0; i < release.files.Length; ++i)
            {
                var file = release.files[i];
                if (file == null || string.IsNullOrEmpty(file.signature) || file.signature.Length > RevPatchFormat.MaxSignature ||
                    !IsHex(file.sha256, 64) || file.size <= 0 || file.size > 128 * 1024 || (i > 0 && file.id == release.files[i - 1].id))
                {
                    throw new InvalidDataException("补丁清单包含无效或重复的方法");
                }
                RevPatchFormat.CheckId(file.id);
                signatures.Append(file.id).Append('\n').Append(file.signature).Append('\n');
                if (!builtin)
                {
                    var basis = Builtin.files[i];
                    if (file.id != basis.id || file.signature != basis.signature ||
                        (file.sha256 == basis.sha256 && file.size != basis.size))
                    {
                        throw new InvalidDataException("补丁方法与安装包不兼容，请安装新版客户端");
                    }
                }
                total += file.size;
                ordered.Append(file.sha256).Append('\n');
            }
            if (total > 8 * 1024 * 1024 || Digest(Encoding.ASCII.GetBytes(ordered.ToString())) != release.codeVersion ||
                Digest(Utf8.GetBytes(signatures.ToString())) != release.contract)
            {
                throw new InvalidDataException("补丁总大小超限或完整方法表摘要不一致");
            }
        }

        /// <summary>只允许固定长度的小写十六进制串作为摘要、版本键或 Git 提交号。</summary>
        internal static bool IsHex(string value, int length)
        {
            if (value == null || value.Length != length)
            {
                return false;
            }
            foreach (char c in value)
            {
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>统一使用 SHA-256 小写十六进制，避免不同平台对文件内容寻址产生歧义。</summary>
        internal static string Digest(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>云端只允许使用固定提交目录。局域网只能提供代码，而且清单和文件必须来自同一台受信主机。</summary>
        private void ValidateRoot(RevPatchRelease release, bool preview, string requestedUrl)
        {
            if (preview)
            {
                var directory = PreviewUrl(release.root);
                if (!release.root.EndsWith("/", StringComparison.Ordinal) ||
                    (requestedUrl != null && !SameOrigin(PreviewUrl(requestedUrl), directory)) ||
                    release.resourceVersion != Builtin.resourceVersion || !string.IsNullOrEmpty(release.resources))
                {
                    throw new InvalidDataException("局域网只允许同源补丁和内置资源版本");
                }
                return;
            }
            string root = release.root;
            if (root == null || root.Length != _prefix.Length + 40 + _suffix.Length ||
                !root.StartsWith(_prefix, StringComparison.Ordinal) || !root.EndsWith(_suffix, StringComparison.Ordinal) ||
                !IsHex(root.Substring(_prefix.Length, 40), 40))
            {
                throw new InvalidDataException("补丁目录不是宿主指定的固定提交地址");
            }
        }

        /// <summary>在发送任何请求前阻断未经授权的预览入口。磁盘恢复同样不可绕过。</summary>
        private void RequirePreview()
        {
            if (!PreviewEnabled)
            {
                throw new InvalidOperationException("此客户端未启用签名局域网预览");
            }
        }

        /// <summary>私网预览仅允许十进制 IPv4 地址，避免域名解析变化或重定向连向外部站点。</summary>
        internal Uri PreviewUrl(string text)
        {
            RequirePreview();
#if UNITY_EDITOR || REV_AUTOMATION
            var url = ParseUrl(text, true);
            if (url.HostNameType == UriHostNameType.IPv4 && System.Net.IPAddress.TryParse(url.Host, out var ip))
            {
                var b = ip.GetAddressBytes();
                bool local = b.Length == 4 && (b[0] == 10 || b[0] == 127 || (b[0] == 192 && b[1] == 168) ||
                    (b[0] == 172 && b[1] >= 16 && b[1] <= 31));
                if (local && (_previewHosts == null || _previewHosts.Length == 0 || Array.IndexOf(_previewHosts, url.Host) >= 0))
                {
                    return url;
                }
            }
#endif
            throw new InvalidDataException("预览地址不在允许的本机或私网 IPv4 范围内");
        }

        /// <summary>限定协议与规范写法。拒绝用户信息、转义路径、查询串和片段，不接受同名变体。</summary>
        private static Uri ParseUrl(string text, bool allowHttp)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 2048 || !Uri.TryCreate(text, UriKind.Absolute, out var url) ||
                (url.Scheme != Uri.UriSchemeHttps && !(allowHttp && url.Scheme == Uri.UriSchemeHttp)) ||
                !string.IsNullOrEmpty(url.UserInfo) || !string.IsNullOrEmpty(url.Query) || !string.IsNullOrEmpty(url.Fragment) ||
                text.Contains("%") || url.AbsoluteUri != text)
            {
                throw new InvalidDataException("补丁清单或目录 URL 不符合安全限制");
            }
            return url;
        }

        /// <summary>协议、主机和端口均相同才允许共享同一发布源。</summary>
        private static bool SameOrigin(Uri first, Uri second)
        {
            return first.Scheme == second.Scheme && first.Host == second.Host && first.Port == second.Port;
        }
    }
}
