using System;
using System.Collections.Generic;

namespace Revolution
{
    /// <summary>宿主从可信安装包读取的发布参数。构建更新会话时复制这些值，远端不能修改密钥或下载目录。</summary>
    public sealed class RevPatchDeliveryConfig
    {
        /// <summary>与当前 Player 一起编译的完整方法表。未改动的方法直接走本地 C#。</summary>
        public RevPatchRelease Builtin;
        /// <summary>线上清单的 HTTPS 地址。更新会话不会在启动时访问它。</summary>
        public string Latest;
        /// <summary>与清单同源的 HTTPS 对象目录，包含一个 {commit} 占位符，末尾带斜线。</summary>
        public string RootTemplate;
        /// <summary>正式下载源的 RSA 公钥模数，使用 Base64 编码，指数固定为 65537。</summary>
        public string PublicKey;
        /// <summary>测试专用的第二把公钥模数。留空关闭局域网预览，正式包编译时移除该能力。</summary>
        public string PreviewKey;
        /// <summary>可进一步限定允许连接的私网 IPv4 地址。空值仅保留回环和私有网段。</summary>
        public string[] PreviewHosts;
        /// <summary>本机专用可写根目录，留空使用 persistentDataPath/RevPatch。各宿主版本继续在其下隔离。</summary>
        public string CacheRoot;
    }

    /// <summary>随安装包内置或由发布端签名的版本清单。字段名称和大小写属于线上协议。</summary>
    [Serializable, UnityEngine.Scripting.Preserve]
    public sealed class RevPatchRelease
    {
        /// <summary>协议版本，当前只接受 1。缺失时不得误判为有效。</summary>
        public int schema;
        /// <summary>实际构建平台 PC 或 Android，不能跨平台混用资源。</summary>
        public string platform;
        /// <summary>构建时确定的 preview 或 release 渠道。</summary>
        public string channel;
        /// <summary>不参与热更的宿主代码、构建约束等共同的 SHA-256 兼容摘要。</summary>
        public string host;
        /// <summary>所有可调用方法的 ID 与类型签名共同决定的摘要。</summary>
        public string contract;
        /// <summary>单调递增的发布批次。新清单必须为正，内置基线允许从零开始。</summary>
        public long generation;
        /// <summary>构建所依据的 Git 提交，仅用于追溯。更新判断以版本摘要和发布批次为准。</summary>
        public string source;
        /// <summary>完整方法表按 ID 排序后拼接文件摘要和换行得到的 SHA-256。</summary>
        public string codeVersion;
        /// <summary>与当前逻辑配套的资源目录摘要。等于内置版本时无需下载资源。</summary>
        public string resourceVersion;
        /// <summary>资源系统独立验签的完整目录信封。不同资源版本之间禁止拼装文件。</summary>
        public string resources;
        /// <summary>不可变版本的补丁目录，内部文件名只取自已验证的小写摘要。</summary>
        public string root;
        /// <summary>发布端给玩家的变更说明，展示时由 UI 按纯文本处理。</summary>
        public string notes;
        /// <summary>当前版本的完整方法表，包含继续使用内置实现的方法。</summary>
        public RevPatchFile[] files;

        /// <summary>不把验签后内部持有的可变数组交给调用方，避免检查和下载读到不同的内容。</summary>
        internal RevPatchRelease Snapshot()
        {
            var copy = (RevPatchRelease)MemberwiseClone();
            if (files != null)
            {
                copy.files = Array.ConvertAll(files, item => item?.Snapshot());
            }
            return copy;
        }
    }

    /// <summary>一个已编译方法对应一个内容寻址的 .rvp 文件。只在本地摘要不匹配时下载。</summary>
    [Serializable, UnityEngine.Scripting.Preserve]
    public sealed class RevPatchFile
    {
        /// <summary>稳定的方法 ID，不参与拼接路径。</summary>
        public string id;
        /// <summary>参数及返回类型，必须与内置注册表完全一致。</summary>
        public string signature;
        /// <summary>二进制文件的 SHA-256 小写十六进制摘要。</summary>
        public string sha256;
        /// <summary>编译成品的准确字节数，单方法最多 128 KiB。</summary>
        public int size;

        /// <summary>深拷贝清单时复制条目。字符串不可变，不需要额外复制。</summary>
        internal RevPatchFile Snapshot()
        {
            return (RevPatchFile)MemberwiseClone();
        }
    }

    /// <summary>只读更新计划。只有发起检查的会话能提交最后一次成功检查返回的计划。</summary>
    public sealed class RevPatchUpdate
    {
        /// <summary>保留服务端签发的原始字节和已验证的目标，不允许 UI 改字段后直接安装。</summary>
        internal readonly RevPatchDocument Document;
        /// <summary>用于展示的目标版本副本。重复渲染时可由 UI 缓存，不要每帧生成。</summary>
        public RevPatchRelease Target => Document.Release.Snapshot();
        /// <summary>逻辑或资源内容有变化。即使所有需要的文件都已缓存，仍需要切换整版。</summary>
        public bool Available
        {
            get;
        }
        /// <summary>相对当前运行版本有变化的方法数量，包含恢复到内置实现的情况。</summary>
        public int ChangedMethods
        {
            get;
        }
        /// <summary>检查时缺少的完整逻辑文件字节数，不包括已通过 SHA-256 校验的缓存。</summary>
        public long CodeBytes
        {
            get;
        }
        /// <summary>资源系统按当前已安装组计算出的本次缺失字节数。</summary>
        public long ResourceBytes
        {
            get;
        }
        /// <summary>确认下载时显示的合计字节数，内容已缓存时可能为零。</summary>
        public long TotalBytes => checked(CodeBytes + ResourceBytes);

        /// <summary>核心覆盖需要的新字节，完整包与精简包都必须准备。</summary>
        public long CoreBytes { get; }
        /// <summary>已安装的可选内容所缺的字节。精简包未安装的组不占用这笔预算。</summary>
        public long InstalledBytes { get; }
        /// <summary>相对当前版本有变化的方法，包括恢复为内置实现的方法。</summary>
        public IReadOnlyList<string> ChangedIds { get; }
        /// <summary>资源明细仅供显示，不能由界面修改授权范围。</summary>
        public IReadOnlyList<RevBundleChange> Changes { get; }

        /// <summary>只从验签成功、资源兼容且未被取消的计划构造，保留本次检查时的差量。</summary>
        internal RevPatchUpdate(RevPatchDocument document, bool available, List<string> changed, long codeBytes, RevBundleUpdatePlan resources)
        {
            Document = document;
            Available = available;
            ChangedIds = changed.AsReadOnly();
            ChangedMethods = changed.Count;
            CodeBytes = codeBytes;
            ResourceBytes = resources?.Bytes ?? 0;
            CoreBytes = resources?.CoreBytes ?? 0;
            InstalledBytes = resources?.InstalledBytes ?? 0;
            Changes = Array.AsReadOnly(resources?.Changes ?? Array.Empty<RevBundleChange>());
        }
    }

    /// <summary>会话内部的受信清单。磁盘上只保存原始信封，每次启用都重新验证签名。</summary>
    internal sealed class RevPatchDocument
    {
        /// <summary>载荷通过公钥校验后才能解析的完整版本。</summary>
        internal readonly RevPatchRelease Release;
        /// <summary>从网络接收到的原始信封，避免二次序列化改变已签字节。</summary>
        internal readonly byte[] Envelope;
        /// <summary>独立标识签名来源和载荷摘要，同一批次不能替换为另一份内容。</summary>
        internal readonly string Key;
        /// <summary>局域网预览与云端的批次分开比较，防止本地调试阻断正常发布。</summary>
        internal readonly bool Preview;

        /// <summary>缓存键的首字母只决定重新验签时选择的公钥，不能替代验签本身。</summary>
        internal RevPatchDocument(RevPatchRelease release, byte[] envelope, string digest, bool preview)
        {
            Release = release;
            Envelope = envelope;
            Preview = preview;
            Key = (preview ? "p" : "c") + digest;
        }
    }
}
