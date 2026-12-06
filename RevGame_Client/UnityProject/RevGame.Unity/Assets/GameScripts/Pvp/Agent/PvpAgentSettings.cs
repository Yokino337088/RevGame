namespace RevGame.Pvp.Agent
{
    /// <summary>运行时配置。持久化由独立存储类按平台写入本地，联机服务器无需持有 Key。</summary>
    public sealed class PvpAgentSettings
    {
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
        public bool Ready => Enabled && !string.IsNullOrWhiteSpace(Key) && !string.IsNullOrWhiteSpace(Model);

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
            Key = key;
            Model = model;
            Enabled = enabled;
            return true;
        }
    }
}
