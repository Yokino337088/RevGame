using System;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine.Networking;

namespace RevGame.Pvp.Agent
{
    /// <summary>各协议共用候选和工具定义，只转换传输格式。</summary>
    internal static class AgentWire
    {
        /// <summary>从完整地址回推同级模型目录，保留中转站前缀。</summary>
        internal static string Endpoint(AgentProfile profile, bool models = false)
        {
            string path = profile.protocol == "Claude" ? "/messages" :
                profile.protocol == "Responses" ? "/responses" : "/chat/completions";
            string root = profile.url.TrimEnd('/');
            if (root.EndsWith(path, StringComparison.Ordinal))
            {
                root = root.Substring(0, root.Length - path.Length);
            }
            if (models)
            {
                return root + "/models";
            }
            return profile.exact ? profile.url : root + path;
        }

        /// <summary>禁止携带私钥重定向，Claude 原生与网关分别选择鉴权头。</summary>
        internal static void Authorize(UnityWebRequest request, AgentProfile profile)
        {
            request.redirectLimit = 0;
            if (profile.protocol == "Claude")
            {
                request.SetRequestHeader("anthropic-version", "2023-06-01");
                if (!profile.bearer)
                {
                    request.SetRequestHeader("x-api-key", profile.key);
                    return;
                }
            }
            if (profile.key.Length > 0)
            {
                request.SetRequestHeader("Authorization", "Bearer " + profile.key);
            }
        }

        /// <summary>分析只要结构化正文，落子按探测结果选择工具或 JSON。</summary>
        internal static string Encode(AgentProfile profile, string source, bool analysis)
        {
            var original = JObject.Parse(source);
            // 实战包含推理和动作，自动分析沿用短响应，避免重复消耗棋钟。
            int decisionLimit = analysis ? 1024 : 2048;
            bool officialOpenAI = new Uri(profile.url).Host == "api.openai.com";
            bool fastReasoning = !analysis && (officialOpenAI || profile.model == "gpt-6.2-sol") && SupportsEffort(profile.model);
            var messages = (JArray)original["messages"];
            bool tool = !analysis && profile.mode == "Tool";
            bool json = profile.mode != "Text" && !tool && !(analysis && profile.plainAnalysis);
            if (!analysis && !tool)
            {
                // 与工具请求共用相同的棋局和策略目标，仅更换输出契约。
                messages[0]["content"] = DeepSeekGoRequest.DecisionGoal + "只返回 JSON 对象，actionIndex 为所选整数索引。";
            }
            var body = new JObject { ["model"] = profile.model };
            var function = tool ? (JObject)original["tools"][0]["function"] : null;
            if (profile.protocol == "Responses")
            {
                body["input"] = messages;
                body["store"] = false;
                body["max_output_tokens"] = decisionLimit;
                if (fastReasoning)
                {
                    body["reasoning"] = new JObject { ["effort"] = "low" };
                }
                if (tool)
                {
                    function["type"] = "function";
                    body["tools"] = new JArray(function);
                    body["tool_choice"] = new JObject { ["type"] = "function", ["name"] = "choose_go_action" };
                    body["parallel_tool_calls"] = false;
                }
                else if (json)
                {
                    body["text"] = new JObject { ["format"] = original["response_format"] ?? JsonFormat() };
                }
            }
            else if (profile.protocol == "Claude")
            {
                body["system"] = messages[0]["content"];
                body["messages"] = new JArray(messages[1]);
                body["max_tokens"] = decisionLimit;
                // Claude 的自适应思考与强制函数选择不兼容。其他型号沿用供应商默认能力。
                if (!analysis && new Uri(profile.url).Host == "api.anthropic.com" &&
                    (profile.model == "claude-opus-4-6" || profile.model == "claude-sonnet-4-6"))
                {
                    body["thinking"] = new JObject { ["type"] = "adaptive" };
                }
                if (tool)
                {
                    body["tools"] = new JArray(new JObject { ["name"] = function["name"],
                        ["description"] = function["description"], ["input_schema"] = function["parameters"] });
                    body["tool_choice"] = new JObject { ["type"] = "auto",
                        ["disable_parallel_tool_use"] = true };
                }
            }
            else
            {
                body["messages"] = messages;
                if (fastReasoning)
                {
                    body["reasoning_effort"] = "low";
                }
                if (officialOpenAI)
                {
                    body["max_completion_tokens"] = decisionLimit;
                    body["store"] = false;
                }
                else
                {
                    body["max_tokens"] = decisionLimit;
                }
                if (tool)
                {
                    if (!officialOpenAI)
                    {
                        // 中转站上游可能只支持基础函数协议。去掉供应商扩展和范围关键字，
                        // 对本手候选使用整数枚举；本地仍检查索引、回合和规则。
                        function.Remove("strict");
                        var index = (JObject)function["parameters"]["properties"]["actionIndex"];
                        int maximum = (int)index["maximum"];
                        if (maximum >= 0)
                        {
                            index["enum"] = new JArray(Enumerable.Range(0, maximum + 1));
                        }
                        index.Remove("minimum");
                        index.Remove("maximum");
                    }
                    body["tools"] = original["tools"];
                    body["tool_choice"] = new JObject { ["type"] = "function",
                        ["function"] = new JObject { ["name"] = "choose_go_action" } };
                }
                else if (json)
                {
                    body["response_format"] = JsonFormat();
                }
            }
            return body.ToString(Formatting.None);
        }

        /// <summary>兼容限时快棋的推理型号，未知模型使用原生默认值。</summary>
        private static bool SupportsEffort(string model)
        {
            return model == "o3" || model == "o3-mini" || model == "o4-mini" ||
                model == "gpt-5" || model == "gpt-5-mini" || model == "gpt-5-nano" ||
                model == "gpt-5.1" || model == "gpt-5.2" || model == "gpt-5.4" ||
                model == "gpt-6.1-sol" || model == "gpt-6.2-sol" || model == "gpt-6.2-astra" ||
                model == "gpt-6.3-astra";
        }

        /// <summary>不同请求各自拥有格式节点。</summary>
        private static JObject JsonFormat()
        {
            return new JObject { ["type"] = "json_object" };
        }

        /// <summary>上游可能在错误中回显敏感数据，只输出匹配的固定参数名。</summary>
        internal static string RejectedParameter(string raw)
        {
            foreach (string field in new[] { "max_completion_tokens", "max_tokens", "max_output_tokens",
                "response_format", "tool_choice", "tools", "strict", "json_schema", "model", "messages" })
            {
                if (!string.IsNullOrEmpty(raw) && raw.IndexOf(field, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return "请求参数错误，涉及 " + field;
                }
            }
            return "请求参数错误";
        }

        /// <summary>只取单一完整输出，绝不把推理段、拒绝或截断当作动作。</summary>
        internal static string Read(PvpAgentSettings settings, string raw, bool analysis)
        {
            var reply = JObject.Parse(raw);
            var usage = reply["usage"];
            settings.InputTokens += (long?)(usage?["input_tokens"] ?? usage?["prompt_tokens"]) ?? 0;
            var details = usage?["input_tokens_details"] ?? usage?["prompt_tokens_details"];
            if (details is JObject info && info["cached_tokens"]?.Type == JTokenType.Integer)
            {
                settings.CachedTokens += (long)info["cached_tokens"];
            }
            settings.OutputTokens += (long?)(usage?["output_tokens"] ?? usage?["completion_tokens"]) ?? 0;
            bool localGateway = AgentProfile.IsTCodex(settings.Active.url);
            bool tool = !localGateway && !analysis && settings.Active.mode == "Tool";
            JToken args = null;
            if (settings.Active.protocol == "Claude" && (string)reply["stop_reason"] == (tool ? "tool_use" : "end_turn"))
            {
                var block = reply["content"].Single(item => (string)item["type"] == (tool ? "tool_use" : "text"));
                args = tool ? FunctionArgs(block, "input") : block["text"];
            }
            else if (settings.Active.protocol == "Claude" && tool && (string)reply["stop_reason"] == "end_turn" &&
                !reply["content"].Any(item => (string)item["type"] == "tool_use"))
            {
                // 自动工具模式允许模型直接给出最终 JSON。只取正文，忽略思考块。
                args = reply["content"].Single(item => (string)item["type"] == "text")["text"];
            }
            else if ((localGateway || settings.Active.protocol == "Responses") && (string)reply["status"] == "completed")
            {
                var output = reply["output"].Single(item => (string)item["type"] == (tool ? "function_call" : "message"));
                args = tool ? FunctionArgs(output, "arguments") : output["content"].Single(item => (string)item["type"] == "output_text")["text"];
            }
            else if (settings.Active.protocol == "Chat" || settings.Active.protocol == "DeepSeek")
            {
                var choice = reply["choices"].Single();
                string finish = (string)choice["finish_reason"];
                var message = choice["message"];
                var calls = message?["tool_calls"] as JArray;
                if (finish == "length")
                {
                    throw new GoAgentRequestException("模型输出达到长度上限");
                }
                // 兼容中转站把工具完成标为 stop。多调用、错误工具名和截断均拒绝。
                bool chat = settings.Active.protocol == "Chat";
                var legacy = message?["function_call"] as JObject;
                if (chat && tool && legacy != null && (finish == "function_call" || finish == "stop") &&
                    (calls == null || calls.Count == 0))
                {
                    args = FunctionArgs(legacy, "arguments");
                }
                else if (legacy == null && tool && (finish == "tool_calls" || finish == "stop") && calls?.Count == 1)
                {
                    var call = calls[0];
                    if ((string)call["type"] == "function" || (chat && call["type"] == null))
                    {
                        args = FunctionArgs(call["function"], "arguments");
                    }
                }
                else if (legacy == null && finish == "stop" && (calls == null || calls.Count == 0))
                {
                    args = message?["content"];
                    if (args is JArray blocks)
                    {
                        args = blocks.Single(block => (string)block["type"] == "text")["text"];
                    }
                }
            }
            if (!analysis && settings.Active.protocol == "Chat" && args is JObject parameters &&
                parameters.Count == 1 && parameters["actionIndex"]?.Type == JTokenType.String)
            {
                // 部分转发器把整数转成十进制字符串。只接收非负、无符号的完整数字。
                string digits = (string)parameters["actionIndex"];
                if (int.TryParse(digits, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out int number) &&
                    digits == number.ToString(System.Globalization.CultureInfo.InvariantCulture))
                {
                    parameters["actionIndex"] = number;
                }
            }
            if (args == null || args.Type == JTokenType.Null)
            {
                throw new GoAgentRequestException("模型输出不完整");
            }
            string result = args.Type == JTokenType.String ? (string)args : args.ToString(Formatting.None);
            // 仅拆除包住整个结果的 Markdown 围栏，禁止从解释段或推理中提取动作。
            result = result.Trim();
            const string fence = "```";
            if (result.StartsWith(fence, StringComparison.Ordinal) && result.EndsWith(fence, StringComparison.Ordinal))
            {
                int line = result.IndexOf('\n');
                if (line >= 3 && line < result.Length - 3)
                {
                    string type = result.Substring(3, line - 3).Trim();
                    if (type.Length == 0 || type.Equals("json", StringComparison.OrdinalIgnoreCase))
                    {
                        result = result.Substring(line + 1, result.Length - line - 4).Trim();
                    }
                }
            }
            if (!analysis && !System.Text.RegularExpressions.Regex.IsMatch(result,
                "^\\s*\\{\\s*\"actionIndex\"\\s*:\\s*(0|[1-9][0-9]*)\\s*\\}\\s*$"))
            {
                throw new GoAgentRequestException("模型必须只返回动作索引");
            }
            return result;
        }

        /// <summary>拒绝其他工具名，参数仍由棋局校验。</summary>
        private static JToken FunctionArgs(JToken call, string field)
        {
            return (string)call["name"] == "choose_go_action" ? call[field] : null;
        }
    }
}
