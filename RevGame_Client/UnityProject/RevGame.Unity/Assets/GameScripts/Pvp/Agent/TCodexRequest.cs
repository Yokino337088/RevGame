using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Revolution;

namespace RevGame.Pvp.Agent
{
    /// <summary>TCodex 的本机流式传输。只连接固定回环端口，不转发任何玩家密钥。</summary>
    internal sealed class TCodexRequest : IGoAgentRequest, IGoAgentMetrics
    {
        // 限制响应大小，禁止代理、跳转、Cookie 将本机请求带出回环。
        private static readonly HttpClient Client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false, UseProxy = false, UseCookies = false
        }) { MaxResponseContentBufferSize = 4 * 1024 * 1024 };

        // 每个棋局快照独立取消。
        private readonly CancellationTokenSource _cancel = new CancellationTokenSource();
        // 仅获取目录时为空。
        private readonly PvpAgentSettings _settings;
        // 区分分析和决策。
        private readonly bool _analysis;
        // 完整回执或目录正文。
        private string _content;
        // 只向界面提供脱敏分类。
        private string _failure;
        // 完成后由主线程棋局轮询读取。
        public bool IsDone { get; private set; }
        // HTTP 状态独立于流内错误。
        public long HttpStatus { get; private set; }
        // 实际回执字节数。
        public ulong ResponseBytes { get; private set; }
        // 缓冲读取不能精确记录首字节。
        public double FirstByteSeconds => -1;
        // 通过最终 JSON 选择，不发送工具定义。
        public string SchemaJson => "";
        /// <summary>完整缓冲后统一发布统计。</summary>
        public void ObserveProgress()
        {
        }

        /// <summary>空参查询本机目录；对局使用独立会话，防止黑白棋谱互相污染。</summary>
        internal TCodexRequest(PvpAgentSettings settings = null, string source = null, bool analysis = false)
        {
            _settings = settings;
            _analysis = analysis;
            _cancel.CancelAfter(TimeSpan.FromSeconds(settings == null ? 6 : analysis ? Math.Min(12, settings.Active.timeout) : settings.Active.timeout));
            Send(source, _cancel.Token).Forget();
        }

        /// <summary>遵循本机转发器的裸路径、会话头和流式 Responses 格式。</summary>
        private async RevTask Send(string source, CancellationToken token)
        {
            try
            {
                using var request = _settings == null
                    ? new HttpRequestMessage(HttpMethod.Get, "http://127.0.0.1:6203/models")
                    : new HttpRequestMessage(HttpMethod.Post, AgentProfile.LocalGateway + "/responses");
                if (_settings != null)
                {
                    var messages = JObject.Parse(source)["messages"];
                    var body = new JObject
                    {
                        ["model"] = _settings.Model, ["store"] = false, ["stream"] = true,
                        ["instructions"] = _analysis ? GoPositionAnalysis.Prompt :
                            DeepSeekGoRequest.DecisionGoal + "只返回 JSON 对象，actionIndex 为所选整数索引。",
                        ["input"] = new JArray(new JObject
                        {
                            ["type"] = "message", ["role"] = "user",
                            ["content"] = new JArray(new JObject { ["type"] = "input_text", ["text"] = messages[1]["content"] })
                        }),
                        ["reasoning"] = new JObject { ["effort"] = "low" }
                    };
                    string json = body.ToString(Formatting.None);
                    _settings.RequestBytes = Encoding.UTF8.GetByteCount(json);
                    request.Headers.Add("session_id", Guid.NewGuid().ToString());
                    request.Headers.Add("X-Conversation-Request-ID", Guid.NewGuid().ToString());
                    request.Headers.Add("Accept", "text/event-stream");
                    request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                }
                using var response = await Client.SendAsync(request, token);
                HttpStatus = (int)response.StatusCode;
                if (!response.IsSuccessStatusCode)
                {
                    _failure = "TCodex HTTP " + HttpStatus;
                    return;
                }
                byte[] data = await response.Content.ReadAsByteArrayAsync();
                ResponseBytes = (ulong)data.Length;
                string raw = Encoding.UTF8.GetString(data);
                _content = _settings == null ? raw : Completed(raw);
            }
            catch (OperationCanceledException)
            {
                _failure = "TCodex 请求取消或超时";
            }
            catch (Exception)
            {
                _failure = _settings == null ? "请检查本机 6203 模型目录" : "请检查本机 6202 网关和登录状态";
            }
            finally
            {
                IsDone = true;
            }
        }

        /// <summary>只解析完成事件，丢弃推理片段、增量文本及不完整输出。</summary>
        internal static string Completed(string raw)
        {
            using var reader = new StringReader(raw);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (!line.StartsWith("data:", StringComparison.Ordinal) || !line.Contains("response.completed"))
                {
                    continue;
                }
                var item = JObject.Parse(line.Substring(5));
                if ((string)item["type"] == "response.completed")
                {
                    return item["response"]?.ToString(Formatting.None);
                }
            }
            return null;
        }

        /// <summary>通过公共动作校验，网关原文不进入错误提示。</summary>
        public string ReadContent()
        {
            if (_content == null)
            {
                throw new GoAgentRequestException(_failure ?? "TCodex 未返回完整结果，请检查模型权限");
            }
            if (_settings == null)
            {
                return _content;
            }
            try
            {
                return AgentWire.Read(_settings, _content, _analysis);
            }
            catch (Exception)
            {
                throw new GoAgentRequestException("TCodex 未返回有效棋局 JSON");
            }
        }

        /// <summary>切页或棋面改变后撤销上一次请求。</summary>
        public void Dispose()
        {
            if (!_cancel.IsCancellationRequested)
            {
                _cancel.Cancel();
            }
            _cancel.Dispose();
        }
    }
}
