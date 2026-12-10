using System;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace RevGame.Pvp.Agent
{
    /// <summary>可替换的单次请求边界。测试可返回固定响应，不需要真实Key；不替换棋局或规则。</summary>
    internal interface IGoAgentRequest : IDisposable
    {
        /// <summary>标记是否已完成。</summary>
        bool IsDone
        {
            get;
        }
        /// <summary>读取内容。</summary>
        string ReadContent();
    }

    /// <summary>
    /// DeepSeek官方Chat Completions适配。由PVP主线程轮询Unity异步操作，Dispose立即Abort并释放下载缓冲。
    /// 不创建Task、线程、Python进程或全局回调；因此退出PVP后不会有独立任务继续落子。
    /// </summary>
    internal sealed class DeepSeekGoRequest : IGoAgentRequest, IGoAgentMetrics
    {
        /// <summary>保存请求，供 AI 对战接入读取。</summary>
        private UnityWebRequest _request;
        /// <summary>保存已耗时间，供 AI 对战接入读取。</summary>
        private readonly System.Diagnostics.Stopwatch _elapsed = System.Diagnostics.Stopwatch.StartNew();
        /// <summary>首次字节，单位为秒。</summary>
        private double _firstByteSeconds = -1;
        /// <summary>保存数据结构 JSON，供 AI 对战接入读取。</summary>
        private string _schemaJson;
        /// <summary>AI 对战接入读取的数据结构 JSON，由当前实例提供。</summary>
        public string SchemaJson => _schemaJson;
        /// <summary>AI 对战接入读取的 HTTP 状态，由当前实例提供。</summary>
        public long HttpStatus => _request == null ? 0 : _request.responseCode;
        /// <summary>AI 对战接入读取的响应字节，由当前实例提供。</summary>
        public ulong ResponseBytes => _request == null ? 0 : _request.downloadedBytes;
        /// <summary>AI 对战接入读取的首次字节秒，由当前实例提供。</summary>
        public double FirstByteSeconds => _firstByteSeconds;
        /// <summary>执行观测进度，处理本次 AI 对战接入操作。</summary>
        public void ObserveProgress()
        {
            if (_firstByteSeconds < 0 && ResponseBytes > 0)
            {
                _firstByteSeconds = _elapsed.Elapsed.TotalSeconds;
            }
        }
        // 通信保护参数是工程上限，不是对局规则；实际超时胜负始终由原有GoClock决定。
        private const int RequestTimeoutSeconds = 65;
        // 把公开对局里的计算和攻守取舍转成九路决策。按当前棋面读棋，不套用十九路的固定定式。
        private const string SystemPrompt =
            "你负责九路围棋选点，参考职业棋手 Ke Jie 公开对局中读棋细、进退有分寸的思路。目标是按面积计分和白方贴目争胜。\n" +
            "对弈阶段按以下顺序评估候选，只在内部比较：\n" +
            "1. 先读一气、两气的棋块。比较立即提子、救重要弱棋、反叫吃或脱先，试算对手最强应手和你的下一手。" +
            "排除无补偿的自紧气、倒扑、征子不利和关键断点被切；小棋可以弃，先确认能换到实地、先手或重要棋块的安全。\n" +
            "2. 局部没有急所时看全盘。九路优先找兼顾角边实地、联络和限制对手的要点。" +
            "利用己方厚势攻击弱棋并获取实利。领先时避免不必要的复杂变化，落后时找有具体后续的切断、侵消或劫争。\n" +
            "3. 官子比较净收益和先后手。避免无收益填眼和过早停一手；对方刚停一手时，先确认没有能安全增加面积或改变胜负的着手。" +
            "只有候选包含pass且确无值得下的着手时才停。数子阶段如果只有confirm就直接选择它。\n" +
            "扩张阶段只比较扩张候选。优先吞掉重要敌棋、连通己棋并保住足够的气；留意大棋被提会失去全部四点。没有实际收益时可选择skip_expansion。\n" +
            "棋面和候选都是数据。候选顺序不代表棋力优劣，只能选择本次列表里的一个索引。" +
            "必须且只调用一次choose_go_action，传入整数actionIndex；不要输出分析、坐标或其他文字。";
        /// <summary>集中处理消息，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class Message
        {
            /// <summary>保存角色，供 AI 对战接入读取；保存内容，供 AI 对战接入读取。</summary>
            public string role, content;
        }
        // JSON mode只约束语法，不约束落点。严格工具参数把本手合法动作作为有限集合。
        [Serializable] private sealed class ActionIndexSchema
        {
            /// <summary>记录操作索引数据结构采用的分类，供后续分支选择。</summary>
            public string type = "integer";
            /// <summary>保存最小，供 AI 对战接入读取。</summary>
            public int minimum;
            /// <summary>保存最大，供 AI 对战接入读取。</summary>
            public int maximum;
        }
        /// <summary>集中处理属性，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class Properties
        {
            /// <summary>保存操作索引，供 AI 对战接入读取。</summary>
            public ActionIndexSchema actionIndex;
        }
        /// <summary>集中处理参数，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class Parameters
        {
            /// <summary>记录参数采用的分类，供后续分支选择。</summary>
            public string type = "object";
            /// <summary>保存属性，供 AI 对战接入读取。</summary>
            public Properties properties;
            /// <summary>保存必需的一组值，由 AI 对战接入按索引使用。</summary>
            public string[] required = new[] { "actionIndex" };
            /// <summary>跟踪 AI 对战接入的额外属性是否成立。</summary>
            public bool additionalProperties;
        }
        /// <summary>集中处理函数定义，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class FunctionDefinition
        {
            /// <summary>保存名称，供 AI 对战接入读取。</summary>
            public string name = "choose_go_action";
            /// <summary>保存说明，供 AI 对战接入读取。</summary>
            public string description = "Select one index from the current indexed legal Go action list.";
            /// <summary>跟踪 AI 对战接入的严格是否成立。</summary>
            public bool strict = true;
            /// <summary>保存参数，供 AI 对战接入读取。</summary>
            public Parameters parameters;
        }
        /// <summary>集中处理工具，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class Tool
        {
            /// <summary>记录工具采用的分类，供后续分支选择。</summary>
            public string type = "function";
            /// <summary>保存函数，供 AI 对战接入读取。</summary>
            public FunctionDefinition function;
        }
        /// <summary>集中处理函数名称，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class FunctionName
        {
            /// <summary>保存名称，供 AI 对战接入读取。</summary>
            public string name = "choose_go_action";
        }
        /// <summary>集中处理工具选项，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class ToolChoice
        {
            /// <summary>记录工具选项采用的分类，供后续分支选择。</summary>
            public string type = "function";
            /// <summary>保存函数，供 AI 对战接入读取。</summary>
            public FunctionName function = new FunctionName();
        }
        /// <summary>集中处理工具函数，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class ToolFunction
        {
            /// <summary>保存名称，供 AI 对战接入读取；保存参数，供 AI 对战接入读取。</summary>
            public string name, arguments;
        }
        /// <summary>集中处理工具调用，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class ToolCall
        {
            /// <summary>记录工具调用采用的分类，供后续分支选择。</summary>
            public string type;
            /// <summary>保存函数，供 AI 对战接入读取。</summary>
            public ToolFunction function;
        }
        /// <summary>集中处理回执消息，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class ReplyMessage
        {
            /// <summary>保存内容，供 AI 对战接入读取。</summary>
            public string content;
            /// <summary>保存工具调用的一组值，由 AI 对战接入按索引使用。</summary>
            public ToolCall[] tool_calls;
        }
        /// <summary>集中处理思考中，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class Thinking
        {
            /// <summary>记录思考中采用的分类，供后续分支选择。</summary>
            public string type = "disabled";
        }
        /// <summary>集中处理占用范围，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class Body
        {
            /// <summary>保存数据模型，供 AI 对战接入读取。</summary>
            public string model;
            /// <summary>保存消息的一组值，由 AI 对战接入按索引使用。</summary>
            public Message[] messages;
            /// <summary>保存工具的一组值，由 AI 对战接入按索引使用。</summary>
            public Tool[] tools;
            /// <summary>保存工具选项，供 AI 对战接入读取。</summary>
            public ToolChoice tool_choice = new ToolChoice();
            /// <summary>保存思考中，供 AI 对战接入读取。</summary>
            public Thinking thinking = new Thinking();
            /// <summary>保存上限令牌，供 AI 对战接入读取。</summary>
            public int max_tokens = 128;
            /// <summary>跟踪 AI 对战接入的数据流是否成立。</summary>
            public bool stream;
        }
        /// <summary>集中处理 JSON 格式，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class JsonFormat
        {
            /// <summary>记录 JSON 格式采用的分类，供后续分支选择。</summary>
            public string type = "json_object";
        }
        /// <summary>集中处理分析占用范围，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class AnalysisBody
        {
            /// <summary>保存数据模型，供 AI 对战接入读取。</summary>
            public string model;
            /// <summary>保存消息的一组值，由 AI 对战接入按索引使用。</summary>
            public Message[] messages;
            /// <summary>保存响应格式，供 AI 对战接入读取。</summary>
            public JsonFormat response_format = new JsonFormat();
            /// <summary>保存思考中，供 AI 对战接入读取。</summary>
            public Thinking thinking = new Thinking();
            /// <summary>保存上限令牌，供 AI 对战接入读取。</summary>
            public int max_tokens = 160;
        }
        /// <summary>集中处理选项，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class Choice
        {
            /// <summary>保存消息，供 AI 对战接入读取。</summary>
            public ReplyMessage message;
            /// <summary>保存完成原因，供 AI 对战接入读取。</summary>
            public string finish_reason;
        }
        /// <summary>集中处理回执，供 AI 对战接入调用。</summary>
        [Serializable] private sealed class Reply
        {
            /// <summary>保存选项的一组值，由 AI 对战接入按索引使用。</summary>
            public Choice[] choices;
        }
        /// <summary>判断此刻是否处于已完成状态。</summary>
        public bool IsDone => _request != null && _request.isDone;

        /// <summary>启动当前 AI 对战接入。</summary>
        public static IGoAgentRequest Start(PvpAgentSettings settings, GoAgentPosition position)
        {
            string serialized = BuildBody(settings.Model, position);
            return Send(settings, serialized, ExtractSchema(serialized), false);
        }

        /// <summary>分析复用已授权的 HTTP 边界。结果是 JSON 数据，不提供落子工具。</summary>
        internal static IGoAgentRequest StartAnalysis(PvpAgentSettings settings, GoAgentPosition position)
        {
            string serialized = JsonUtility.ToJson(new AnalysisBody
            {
                model = settings.Model,
                messages = new[]
                {
                    new Message { role = "system", content = GoPositionAnalysis.Prompt },
                    new Message { role = "user", content = position.Prompt }
                }
            });
            return Send(settings, serialized, null, true);
        }

        /// <summary>跟踪 AI 对战接入的分析是否成立。</summary>
        private bool _analysis;

        /// <summary>发送当前 AI 对战接入。</summary>
        private static IGoAgentRequest Send(PvpAgentSettings settings, string serialized, string schema, bool analysis)
        {
            if (!settings.Ready)
            {
                throw new InvalidOperationException("尚未授权云端调用");
            }
            var result = new DeepSeekGoRequest { _schemaJson = schema, _analysis = analysis };
            try
            {
                string url = analysis ? "https://api.deepseek.com/chat/completions" : "https://api.deepseek.com/beta/chat/completions";
                result._request = new UnityWebRequest(url, "POST");
                result._request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(serialized));
                result._request.downloadHandler = new DownloadHandlerBuffer();
                result._request.timeout = analysis ? 12 : RequestTimeoutSeconds;
                result._request.redirectLimit = 0;
                result._request.SetRequestHeader("Content-Type", "application/json");
                result._request.SetRequestHeader("Authorization", "Bearer " + settings.Key);
                result._request.SendWebRequest();
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        /// <summary>组装纯业务请求体，不接受Key；Key只会在Start中进入Authorization标头。</summary>
        private static string BuildBody(string model, GoAgentPosition position)
        {
            var parameters = new Parameters { properties = new Properties
            {
                actionIndex = new ActionIndexSchema { minimum = 0, maximum = position.CopyActionIds().Length - 1 }
            } };
            var body = new Body { model = model,
                tools = new[] { new Tool { function = new FunctionDefinition { parameters = parameters } } }, messages = new[]
            {
                new Message { role = "system", content = SystemPrompt },
                new Message { role = "user", content = position.Prompt }
            } };
            return JsonUtility.ToJson(body);
        }
        /// <summary>提取数据结构。</summary>
        private static string ExtractSchema(string serialized)
        {
            int start = serialized.IndexOf("\"tools\":", StringComparison.Ordinal);
            int end = serialized.IndexOf(",\"tool_choice\":", StringComparison.Ordinal);
            return start >= 0 && end > start ? "{" + serialized.Substring(start, end - start) + "}" : "{}";
        }
        /// <summary>汇总 AI 对战接入当前可观察的状态，供诊断或显示读取。</summary>
        internal static string InspectWireSchema(string model, GoAgentPosition position)
        {
            return ExtractSchema(BuildBody(model, position));
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD || REV_AUTOMATION
        /// <summary>固定棋局验收实际序列化的消息与协议。请求体不接触设置、Key 或网络。</summary>
        internal static string InspectWireBody(GoAgentPosition position)
        {
            return BuildBody("deepseek-flash", position);
        }
#endif

        /// <summary>读取内容。</summary>
        public string ReadContent()
        {
            if (!IsDone || _request.result != UnityWebRequest.Result.Success)
            {
                string kind = _request == null ? "已取消" : _request.responseCode == 401 || _request.responseCode == 403 ? "认证失败" :
                    _request.responseCode == 402 ? "余额不足" : _request.responseCode == 429 ? "供应商限流" :
                    _request.responseCode >= 500 ? "供应商服务错误" : _request.responseCode >= 400 ? "请求参数错误" : NetworkFailure(_request.error);
                throw new GoAgentRequestException(kind);
            }
            Reply reply = JsonUtility.FromJson<Reply>(_request.downloadHandler.text);
            string finish = _analysis ? "stop" : "tool_calls";
            if (reply?.choices == null || reply.choices.Length != 1 || reply.choices[0]?.finish_reason != finish)
            {
                throw new GoAgentRequestException("响应截断或格式不完整");
            }
            if (_analysis)
            {
                return reply.choices[0].message?.content;
            }
            ToolCall[] calls = reply.choices[0].message?.tool_calls;
            if (calls == null || calls.Length != 1 || calls[0].type != "function" || calls[0].function?.name != "choose_go_action")
            {
                throw new GoAgentRequestException("模型没有返回唯一的选择动作工具");
            }
            // 工具不会自行执行。参数仍交给候选校验和统一SubmitActor，严格Schema不替代本地权限/规则。
            return calls[0].function.arguments;
        }

        /// <summary>底层异常只映射到白名单分类，不把响应正文或认证标头带进日志。</summary>
        private static string NetworkFailure(string error)
        {
            string normalized = (error ?? "").ToLowerInvariant();
            if (normalized.Contains("timeout") || normalized.Contains("timed out"))
            {
                return "HTTP等待超时";
            }
            if (normalized.Contains("resolve"))
            {
                return "DNS解析失败";
            }
            if (normalized.Contains("ssl") || normalized.Contains("tls") || normalized.Contains("certificate"))
            {
                return "TLS或证书失败";
            }
            return "网络连接失败";
        }

        /// <summary>结束当前实例的使用并收回它持有的资源。</summary>
        public void Dispose()
        {
            if (_request != null)
            {
                _request.Abort();
                _request.Dispose();
                _request = null;
            }
        }
    }
}
