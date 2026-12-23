using System;
using System.Collections.Generic;

namespace RevGame.Pvp.Agent
{
    /// <summary>保存协议和端点，不从模型名称猜测供应商。</summary>
    [Serializable]
    internal sealed class AgentProfile
    {
        // 一条连接可以持有多个模型，模型标识仍独立供分席绑定。
        public string providerId;
        // 玩家可编辑的服务商名称。
        public string displayName;
        // 旧版每条记录独立，缺少连接标识时沿用原模型标识。
        internal string GroupId => string.IsNullOrEmpty(providerId) ? id : providerId;
        // 只以受信任的地址和协议识别预设。
        internal string Kind => protocol == "DeepSeek" ? "DeepSeek" : Local ? "本机网关" :
            new Uri(url).Host == "api.openai.com" ? "OpenAI" :
            new Uri(url).Host == "api.anthropic.com" ? "Claude" : "中转站";
        // 连接别名只用于本机展示。
        internal string Title => string.IsNullOrWhiteSpace(displayName) ? Kind : displayName;
        // 稳定标识供黑白两方独立选择。
        public string id = "deepseek";
        // 协议决定请求体和默认鉴权。
        public string protocol = "DeepSeek";
        // 基址或完整接口地址。
        public string url = "https://api.deepseek.com";
        // 只随整份配置加密写入。
        public string key = "";
        // 保留服务商要求的原始模型名。
        public string model = "deepseek-flash";
        // 连接检测成功后保存实际使用的格式。
        public string mode = "Tool";
        // 部分网关支持工具调用却不接受分析请求的 JSON 格式参数。
        public bool plainAnalysis = false;
        // 兼容使用 Bearer 的 Claude 网关。
        public bool bearer = false;
        // 手动指定完整地址时跳过路径拼接。
        public bool exact = false;
        // 限制单次请求时间，棋钟另行约束。
        public int timeout = 65;

        /// <summary>编辑副本，取消时不影响已授权的配置。</summary>
        internal AgentProfile Copy()
        {
            return (AgentProfile)MemberwiseClone();
        }

        // 固定端口转发器直接接收 Responses，目录由同机独立服务提供。
        internal const string LocalGateway = "http://127.0.0.1:6202";

        /// <summary>只识别明确的回环基址和常见完整路径，其他端口保留普通协议。</summary>
        internal static bool IsTCodex(string address)
        {
            string root = address?.Trim().TrimEnd('/');
            return root == LocalGateway || root == LocalGateway + "/v1" ||
                root == LocalGateway + "/responses" || root == LocalGateway + "/v1/responses";
        }

        // 仅允许本机模型省略密钥。
        internal bool Local => Uri.TryCreate(url, UriKind.Absolute, out var target) && target.IsLoopback;

        /// <summary>公网只接受 HTTPS，本机回环可用 HTTP。</summary>
        internal bool ValidAddress()
        {
            return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.UserInfo.Length == 0 &&
                uri.Fragment.Length == 0 && uri.Query.Length == 0 && !url.Contains("\\") &&
                (uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback) &&
                (protocol == "DeepSeek" ? url == "https://api.deepseek.com" && !exact :
                    protocol == "Chat" || protocol == "Responses" || protocol == "Claude");
        }
    }

    /// <summary>运行时配置。持久化由独立存储类按平台写入本地，联机服务器无需持有 Key。</summary>
    public sealed class PvpAgentSettings
    {
        // 当前配置及同一加密槽内的可切换配置。
        internal AgentProfile Active { get; private set; } = new AgentProfile();
        // 只在候选配置验证通过后替换列表。
        internal List<AgentProfile> Profiles { get; private set; } = new List<AgentProfile>();
        // 统计供应商实际返回的用量。
        internal long InputTokens { get; set; }
        // 缓存命中属于输入总量的子集，不能重复累加。
        internal long CachedTokens { get; set; }
        // 最近一次实际上传的 UTF-8 正文字节数，不含鉴权头。
        internal int RequestBytes { get; set; }
        // 输出用量包括供应商计入的推理消耗。
        internal long OutputTokens { get; set; }

        // 两个标识只引用本机密文内的配置，空值表示联机托管使用当前默认模型。
        internal string BlackId { get; private set; }
        // 白方独立选用的配置标识。
        internal string WhiteId { get; private set; }

        /// <summary>恢复或更新绑定时整体校验，删除相关配置后取消旧配对。</summary>
        internal bool BindSeats(string black, string white)
        {
            bool valid = !string.IsNullOrEmpty(black) && !string.IsNullOrEmpty(white) &&
                Profiles.Exists(item => item.id == black) && Profiles.Exists(item => item.id == white);
            BlackId = valid ? black : null;
            WhiteId = valid ? white : null;
            return valid;
        }

        /// <summary>创建只含该席授权的请求快照，网络请求和统计不共用可变的当前模型。</summary>
        internal PvpAgentSettings Seat(string id)
        {
            var profile = Profiles.Find(item => item.id == id);
            if (!Ready || profile == null)
            {
                return null;
            }
            var seat = new PvpAgentSettings();
            return seat.Select(new List<AgentProfile> { profile.Copy() }, id, out _) ? seat : null;
        }

        /// <summary>旧版按模型分槽。同一实际连接共用卡片，密钥、路径或协议不同的连接仍独立。</summary>
        internal static bool SameConnection(AgentProfile left, AgentProfile right)
        {
            if (AgentProfile.IsTCodex(left.url) && AgentProfile.IsTCodex(right.url))
            {
                return true;
            }
            return left.protocol == right.protocol && left.bearer == right.bearer &&
                left.key == right.key && left.exact == right.exact &&
                string.Equals(left.url.TrimEnd('/'), right.url.TrimEnd('/'), StringComparison.Ordinal);
        }

        /// <summary>仅对已校验的解密记录做归并，旧默认和分席标识随重复模型重定向。</summary>
        internal void MergeConnections()
        {
            var merged = new List<AgentProfile>();
            foreach (var item in Profiles)
            {
                if (AgentProfile.IsTCodex(item.url))
                {
                    item.protocol = "Responses";
                    item.mode = "Text";
                    item.url = AgentProfile.LocalGateway;
                    item.key = "";
                    item.exact = false;
                    item.bearer = false;
                }
                var root = merged.Find(profile => SameConnection(profile, item));
                item.providerId = root?.GroupId ?? item.GroupId;
                if (root != null && string.IsNullOrEmpty(root.displayName))
                {
                    root.displayName = item.displayName;
                }
                var duplicate = merged.Find(profile => profile.GroupId == item.GroupId && profile.model == item.model);
                if (duplicate == null)
                {
                    merged.Add(item);
                    continue;
                }
                if (item.id == Active.id)
                {
                    duplicate.mode = item.mode;
                    duplicate.plainAnalysis = item.plainAnalysis;
                    duplicate.timeout = item.timeout;
                    Active = duplicate;
                }
                if (BlackId == item.id)
                {
                    BlackId = duplicate.id;
                }
                if (WhiteId == item.id)
                {
                    WhiteId = duplicate.id;
                }
            }
            foreach (var item in merged)
            {
                item.displayName = merged.Find(first => first.GroupId == item.GroupId).displayName;
            }
            Profiles = merged;
            Key = Active.key;
        }

        /// <summary>在独立快照中校验全部记录，防止恢复错误端点或重复标识。</summary>
        internal bool Select(List<AgentProfile> profiles, string id, out string reason)
        {
            reason = "请检查模型、地址和密钥";
            var ids = new HashSet<string>();
            foreach (var item in profiles)
            {
                if (item == null || string.IsNullOrEmpty(item.id) || !ids.Add(item.id) || !item.ValidAddress() ||
                    item.timeout < 1 || item.timeout > 120 || (item.mode != "Tool" && item.mode != "JSON" && item.mode != "Text") ||
                    !ValidFields(item))
                {
                    return false;
                }
            }
            var current = profiles.Find(item => item.id == id);
            if (current == null)
            {
                return false;
            }
            Key = current.key;
            Model = current.model;
            Enabled = true;
            reason = "";
            Profiles = profiles;
            Active = current;
            return true;
        }

        /// <summary>同一校验覆盖表单和解密恢复，密钥不可包含控制字符。</summary>
        private static bool ValidFields(AgentProfile item)
        {
            return item.key != null && item.key.Length <= 512 && (item.Local || !string.IsNullOrWhiteSpace(item.key)) &&
                !string.IsNullOrWhiteSpace(item.model) && item.model.Length <= 128 &&
                !Array.Exists(item.key.ToCharArray(), char.IsControl) && !Array.Exists(item.model.ToCharArray(), char.IsControl);
        }

        /// <summary>读取当前键，由所属对象在状态变化时更新。</summary>
        public string Key
        {
            get;
            private set;
        } = "";
        /// <summary>读取当前数据模型，由所属对象在状态变化时更新。</summary>
        public string Model
        {
            get;
            private set;
        } = "deepseek-flash";
        /// <summary>跟踪 AI 对战接入的已启用是否成立。</summary>
        public bool Enabled
        {
            get;
            private set;
        }
        /// <summary>AI 对战接入读取的就绪，由当前实例提供。</summary>
        public bool Ready => Enabled && (Active.Local || !string.IsNullOrWhiteSpace(Key)) && !string.IsNullOrWhiteSpace(Model);

        /// <summary>尝试设置当前 AI 对战接入，并通过输出参数带回本次判断所需的结果。</summary>
        public bool TrySet(string key, string model, bool enabled, out string reason)
        {
            key = (key ?? "").Trim();
            model = (model ?? "").Trim();
            reason = "";
            if (key.Length > 512 || model.Length > 128 || key.Contains("\n") || key.Contains("\r") || model.Contains("\n") || model.Contains("\r"))
            {
                reason = "Key或模型格式无效";
                return false;
            }
            if (enabled && (key.Length == 0 || model.Length == 0))
            {
                reason = "启用前请填写Key与模型";
                return false;
            }
            BlackId = WhiteId = null;
            Active = new AgentProfile { key = key, model = model };
            Profiles = new List<AgentProfile>();
            if (enabled)
            {
                Profiles.Add(Active);
            }
            Key = key;
            Model = model;
            Enabled = enabled;
            return true;
        }
    }
}
