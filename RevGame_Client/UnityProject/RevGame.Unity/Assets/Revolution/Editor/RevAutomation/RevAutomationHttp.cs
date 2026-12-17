// RevAutomationHttp —— Editor 的本机内存传输，业务执行完全复用 RevAutomationBridge，不复制动作实现。
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Revolution.Editor
{
    [InitializeOnLoad]
    internal static class RevAutomationHttp
    {
        [Serializable] private sealed class Checkpoint { public string sessionId; public RevAutomationMemoryJobs.Job[] jobs; }
        private static readonly RevAutomationMemoryJobs Jobs = new RevAutomationMemoryJobs();
        private static readonly object SubmissionGate = new object();
        private static HttpListener _listener;
        private static Thread _thread;
        /// <summary>脚本域离开时唤醒旧连接上的等待者，由客户端在新域继续查原工单。</summary>
        private static CancellationTokenSource _shutdown;
        private static string _token, _url, _session;
        private static bool _stopping;
        private static int _connections;
        /// <summary>Unity 会话内跨脚本域重载保留 HTTP 工单，退出 Editor 后由 Unity 释放。</summary>
        private const string RecoveryKey = "Revolution.RevAutomation.Http.Checkpoint";
        public static string Url => _url;
        public static bool Available => _listener != null && _listener.IsListening;

        /// <summary>Unity 主线程在启动监听时提供的调度上下文。接收线程只投递通知。</summary>
        private static SynchronizationContext _main;
        /// <summary>合并并发的唤醒请求，避免每次提交都产生多次更新。</summary>
        private static int _posted;
        /// <summary>每个游戏帧最多额外接收一个白名单快照，保留原有 Update 兜底。</summary>
        private static int _lastReadFrame = -1;

        /// <summary>唤醒预检只读动作名，避免为每个请求反序列化整套编辑器选项。</summary>
        [Serializable]
        private sealed class ReadHint
        {
            /// <summary>来自请求的候选名称，必须再查实际注册表，权限由正式入口复核。</summary>
            public string runtimeAction = "";
        }

        /// <summary>队首若已被消费或换成写操作，立即退出。只在原主线程按原协议执行。</summary>
        private static void WakeRead(object state)
        {
            Interlocked.Exchange(ref _posted, 0);
            if (_stopping || !RevAutomationBridge.CanReadNow || _lastReadFrame == Time.frameCount)
            {
                return;
            }
            var first = Jobs.Peek();
            if (first == null || first.action != "runtime.call")
            {
                return;
            }
            ReadHint options;
            try { options = JsonUtility.FromJson<ReadHint>(first.payload); }
            catch (ArgumentException) { return; }
            if (options == null || !RevRuntimeAutomation.IsBoundSnapshot(options.runtimeAction))
            {
                return;
            }
            _lastReadFrame = Time.frameCount;
            Pump();
        }

        static RevAutomationHttp()
        {
            AssemblyReloadEvents.beforeAssemblyReload += BeforeReload;
            EditorApplication.quitting += Quit;
        }
        /// <summary>启动新的本机监听器，复用 Unity 进程会话并恢复跨域工单身份。</summary>
        public static void Start(string session)
        {
            if (Application.isBatchMode || Available) { return; }
            _session = session; _stopping = false;
            _main = SynchronizationContext.Current;
            if (_main?.GetType().FullName != "UnityEngine.UnitySynchronizationContext")
            {
                _main = null;
            }
            _token = SessionState.GetString("RevAutomation.Http.Token", "");
            if (_token.Length == 0) { _token = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"); SessionState.SetString("RevAutomation.Http.Token", _token); }
            int port = SessionState.GetInt("RevAutomation.Http.Port", 0);
            for (int attempt = 0; attempt < 12; attempt++)
            {
                if (port == 0 || attempt > 0) { port = new System.Random(Guid.NewGuid().GetHashCode()).Next(20000, 60000); }
                var listener = new HttpListener();
                try { listener.Prefixes.Add("http://127.0.0.1:" + port + "/"); listener.Start(); _listener = listener; break; }
                catch (HttpListenerException) { listener.Close(); }
            }
            if (_listener == null) { return; }
            _shutdown = new CancellationTokenSource();
            SessionState.SetInt("RevAutomation.Http.Port", port); _url = "http://127.0.0.1:" + port;
            Restore();
            _thread = new Thread(Accept) { IsBackground = true, Name = "RevAutomation.EditorHTTP" }; _thread.Start();
        }
        /// <summary>向本机客户端发布连接凭据和外部临时路径，凭据不进入心跳、界面或报告。</summary>
        public static void WriteCredentials()
        {
            if (!Available) { return; }
            RevAutomationBridge.WriteJson(Path.Combine(RevAutomationBridge.Root, "editor-http.json"), new Credentials
            { protocol = 1, url = _url, token = _token, sessionId = _session, project = Path.GetFullPath("."), pid = System.Diagnostics.Process.GetCurrentProcess().Id,
                workRoot = RevAutomationBridge.HttpWorkRoot, activityBatch = true, completionWait = true,
                submitWait = true, persistentConnections = true });
        }
        /// <summary>本机客户端用于确认会话与定位临时产物的连接信息。</summary>
        [Serializable]
        private sealed class Credentials
        {
            public int protocol, pid;
            public string url, token, sessionId, project;
            /// <summary>系统临时目录下属于当前 Editor 会话的工单产物目录。</summary>
            public string workRoot;
            /// <summary>新版发送端可使用批量活动 HTTP 路由。旧客户端读取同一凭据时忽略此字段。</summary>
            public bool activityBatch;
            /// <summary>新版客户端可直接提交，并为原工单建立有期限的 HTTP 完成等待。</summary>
            public bool completionWait;
            /// <summary>短操作可以在原提交的 HTTP 响应中直接返回终态。</summary>
            public bool submitWait;
            /// <summary>客户端可以在同一会话串行复用 HTTP 连接。</summary>
            public bool persistentConnections;
        }

        /// <summary>同一窗口订阅的一批 Agent 活动，解析后沿用单条发布的字段校验与脱敏。</summary>
        [Serializable]
        private sealed class ActivityBatch
        {
            /// <summary>客户端捕获活动时的脚本域标识。</summary>
            public string domainId;
            /// <summary>客户端捕获活动时的窗口订阅编号。</summary>
            public int generation;
            /// <summary>最多八条有序事件，开始与终态可共用同一个活动 ID。</summary>
            public RevAutomationActivityEntry[] entries;
        }

        /// <summary>读取认证后的日志批次。旧域或旧窗口的事件直接忽略，业务工单通道不参与。</summary>
        private static void HandleActivityBatch(HttpListenerContext context)
        {
            var request = context.Request;
            if (request.ContentLength64 <= 0 || request.ContentLength64 > 1024 * 1024)
            {
                throw new ArgumentException("活动批次缺少长度或超过 1 MiB");
            }
            if (request.InputStream.CanTimeout)
            {
                request.InputStream.ReadTimeout = 1000;
            }
            using (var reader = new StreamReader(request.InputStream, Encoding.UTF8))
            {
                var batch = JsonUtility.FromJson<ActivityBatch>(reader.ReadToEnd());
                if (batch?.entries == null || batch.entries.Length == 0 || batch.entries.Length > 8)
                {
                    throw new ArgumentException("活动批次需要 1 至 8 条事件");
                }
                if (!RevAutomationActivity.IsRecording || batch.domainId != RevAutomationBridge.DomainId ||
                    batch.generation != RevAutomationActivity.RecordingGeneration)
                {
                    Send(context, 200, "{\"success\":true,\"recording\":false}");
                    return;
                }
                foreach (var entry in batch.entries)
                {
                    RevAutomationActivity.PublishAgent(entry, batch.generation);
                }
            }
            Send(context, 200, "{\"success\":true}");
        }

        /// <summary>接收 HTTP 请求并限制并发。等待工单期间异步让出处理线程。</summary>
        private static void Accept()
        {
            var shutdown = _shutdown.Token;
            while (!_stopping)
            {
                HttpListenerContext context;
                try { context = _listener.GetContext(); }
                catch (Exception e) when (e is HttpListenerException || e is ObjectDisposedException) { return; }
                if (Interlocked.Increment(ref _connections) > 16) { Interlocked.Decrement(ref _connections); Send(context, 503, "{\"success\":false,\"error\":\"Busy\"}"); continue; }
                ThreadPool.QueueUserWorkItem(async _ =>
                {
                    try { await Handle(context, shutdown).ConfigureAwait(false); }
                    finally { Interlocked.Decrement(ref _connections); }
                });
            }
        }
        /// <summary>检查本机身份与会话后分发请求，活动上报直接入账，无需创建 Unity 工单。</summary>
        private static async Task Handle(HttpListenerContext context, CancellationToken shutdown)
        {
            try
            {
                var request = context.Request;
                if (!IPAddress.IsLoopback(request.RemoteEndPoint.Address) || !string.IsNullOrEmpty(request.Headers["Origin"]) ||
                    request.Headers["Authorization"] != "Bearer " + _token) { Send(context, 401, "{\"success\":false,\"error\":\"Unauthorized\"}"); return; }
                if (request.Headers["X-Rev-Session"] != _session) { Send(context, 409, "{\"success\":false,\"error\":\"SessionChanged\"}"); return; }
                string path = request.Url.AbsolutePath;
                if (path == "/activity/batch" && request.HttpMethod == "POST")
                {
                    HandleActivityBatch(context);
                    return;
                }
                if (path == "/health" && request.HttpMethod == "GET") { Send(context, 200, "{\"success\":true,\"transport\":\"http-memory\"}"); return; }
                if (path == "/activity" && request.HttpMethod == "POST")
                {
                    if (!RevAutomationActivity.IsRecording)
                    {
                        Send(context, 200, "{\"success\":true,\"recording\":false}");
                        return;
                    }
                    if (request.ContentLength64 <= 0 || request.ContentLength64 > 128 * 1024)
                    {
                        throw new ArgumentException("活动事件缺少长度或超过 128 KiB");
                    }
                    if (request.InputStream.CanTimeout)
                    {
                        request.InputStream.ReadTimeout = 1000;
                    }
                    using (var reader = new StreamReader(request.InputStream, Encoding.UTF8))
                    {
                        RevAutomationActivity.PublishAgent(JsonUtility.FromJson<RevAutomationActivityEntry>(reader.ReadToEnd()));
                    }
                    Send(context, 200, "{\"success\":true}");
                    return;
                }
                if (path == "/call" && request.HttpMethod == "POST")
                {
                    int wait = RevAutomationMemoryJobs.ParseWait(request.QueryString["waitMs"]);
                    if (request.ContentLength64 < 0 || request.ContentLength64 > 4 * 1024 * 1024) { throw new ArgumentException("请求超过 4MiB 或没有长度"); }
                    if (_stopping) { throw new InvalidOperationException("Editor 正在重载，请等待同一请求结果，不要重发变更"); }
                    if (request.InputStream.CanTimeout) { request.InputStream.ReadTimeout = 2000; }
                    string body; using (var reader = new StreamReader(request.InputStream, Encoding.UTF8)) { body = reader.ReadToEnd(); }
                    var data = RevAutomationJson.Object(RevAutomationJson.Parse(body));
                    if (data.Keys.Except(new[] { "protocol", "id", "action", "payloadJson", "confirm", "sessionId", "timeoutSeconds", "deadlineUtc" }).Any())
                    { throw new ArgumentException("未知请求字段"); }
                    string id = data["id"] as string, action = data["action"] as string;
                    if (id == null || id.Length != 32 || !id.All(Uri.IsHexDigit) || string.IsNullOrWhiteSpace(action) || (data["sessionId"] as string) != _session)
                    { throw new ArgumentException("工单身份无效"); }
                    if (!DateTimeOffset.TryParse(data["deadlineUtc"] as string, out DateTimeOffset deadline) || deadline <= DateTimeOffset.UtcNow || deadline > DateTimeOffset.UtcNow.AddDays(7))
                    { throw new ArgumentException("Expired：请求期限无效"); }
                    if (!(data["confirm"] is bool confirm) || !(data["payloadJson"] is string payload) || !(data["protocol"] is double protocol) || protocol != 1)
                    { throw new ArgumentException("请求类型或协议无效"); }
                    RevAutomationJson.Object(RevAutomationJson.Parse(payload));
                    lock (SubmissionGate)
                    {
                        // 在写检查点前冻结收件。已获准的请求一定在快照里。
                        if (_stopping)
                        {
                            Send(context, 503, "{\"success\":false,\"error\":\"Reloading\"}");
                            return;
                        }
                        Jobs.Add(new RevAutomationMemoryJobs.Job { id = id, action = action, payload = payload, confirm = confirm,
                            fingerprint = RevAutomationMemoryJobs.Fingerprint(body), deadlineTicks = deadline.UtcDateTime.Ticks, expirable = true }, DateTime.UtcNow);
                    }
                    // 主线程额外调度只服务已声明的只读快照。失败时由正常 Update 领取原 ID。
                    if (action == "runtime.call" && _main != null && Interlocked.Exchange(ref _posted, 1) == 0)
                    {
                        try { _main.Post(WakeRead, null); }
                        catch (Exception) { Interlocked.Exchange(ref _posted, 0); }
                    }
                    if (wait > 0)
                    {
                        // 在提交锁外等待。到期限仍未完成时保留同一工单，供客户端继续查原 ID。
                        string result = await Jobs.WaitResponse(id, _session, wait, shutdown, includePending: false).ConfigureAwait(false);
                        if (shutdown.IsCancellationRequested)
                        {
                            return;
                        }
                        if (result != null)
                        {
                            Send(context, 200, result);
                            return;
                        }
                    }
                    Send(context, 202, "{\"success\":true,\"id\":\"" + id + "\"}"); return;
                }
                if (path.StartsWith("/jobs/", StringComparison.Ordinal))
                {
                    string id = path.Substring(6); bool ack = id.EndsWith("/ack", StringComparison.Ordinal);
                    if (ack) { id = id.Substring(0, id.Length - 4); }
                    if (ack && request.HttpMethod == "POST") { Send(context, 200, RevAutomationJson.Write(new Dictionary<string, object> { ["success"] = Jobs.Ack(id) })); return; }
                    if (request.HttpMethod == "DELETE") { Send(context, 200, RevAutomationJson.Write(new Dictionary<string, object> { ["success"] = Jobs.Cancel(id) })); return; }
                    if (request.HttpMethod == "GET")
                    {
                        int wait = RevAutomationMemoryJobs.ParseWait(request.QueryString["waitMs"]);
                        string result = await Jobs.WaitResponse(id, _session, wait, shutdown).ConfigureAwait(false);
                        if (!shutdown.IsCancellationRequested)
                        {
                            Send(context, result == null ? 404 : 200, result ?? "{\"success\":false,\"error\":\"JobNotFound\"}");
                        }
                        return;
                    }
                }
                Send(context, 404, "{\"success\":false,\"error\":\"RouteNotFound\"}");
            }
            catch (Exception e) { Send(context, 400, RevAutomationJson.Write(new Dictionary<string, object> { ["success"] = false, ["error"] = e.GetType().Name, ["message"] = e.Message })); }
        }
        private static void Send(HttpListenerContext context, int status, string result)
        {
            try { byte[] data = Encoding.UTF8.GetBytes(result); context.Response.StatusCode = status; context.Response.ContentType = "application/json; charset=utf-8";
                context.Response.ContentLength64 = data.Length; context.Response.OutputStream.Write(data, 0, data.Length); }
            catch (Exception e) when (e is IOException || e is HttpListenerException || e is ObjectDisposedException) { }
            finally { try { context.Response.Close(); } catch (ObjectDisposedException) { } }
        }
        public static bool Pump()
        {
            var job = Jobs.Take(); if (job == null) { return false; }
            RevAutomationBridge.Begin(new RevAutomationRequest { id = job.id, action = job.action, payloadJson = job.payload,
                confirm = job.confirm, sessionId = _session, timeoutSeconds = Math.Max(1, (job.deadlineTicks - DateTime.UtcNow.Ticks) / (double)TimeSpan.TicksPerSecond),
                deadlineUtc = new DateTime(job.deadlineTicks, DateTimeKind.Utc).ToString("O"), memoryTransport = true });
            return true;
        }
        public static bool Cancelled(string id) => Jobs.Find(id)?.cancelled == true;
        public static void Publish(RevAutomationRequest request, RevAutomationResponse response)
        { Jobs.Complete(request.id, JsonUtility.ToJson(response)); }
        /// <summary>暂停接单，把现有工单保存到 Unity 会话，允许客户端重连查询同一个 ID。</summary>
        private static void BeforeReload()
        {
            if (!Available) { return; }
            lock (SubmissionGate)
            {
                _stopping = true;
            }
            _shutdown?.Cancel();
            _listener.Close(); _thread?.Join(500); _listener = null;
            RevAutomationBridge.StopObservations();
            var jobs = Jobs.Snapshot();
            int responseBudget = 256 * 1024;
            foreach (var job in jobs)
            {
                // 运行中的动作从 ActiveRequest 恢复，排队中的动作会结束，恢复账本无需再保存请求正文。
                job.payload = null;
                // 已确认的响应已经释放；未确认的大结果超出恢复预算时，重载后明确返回 ResultExpired。
                if (job.response != null)
                {
                    try { job.response = RevAutomationEvidence.WithoutImages(job.response); }
                    catch (ArgumentException)
                    {
                        // 单条损坏结果可以过期，但不能让其它工单的身份从检查点消失。
                        job.response = null;
                        job.acknowledged = true;
                        continue;
                    }
                    responseBudget -= job.response.Length;
                    if (responseBudget < 0) { job.response = null; job.acknowledged = true; }
                }
            }
            SessionState.SetString(RecoveryKey, JsonUtility.ToJson(new Checkpoint { jobs = jobs, sessionId = _session }));
        }
        /// <summary>取回本会话的账本，回收升级前的旧检查点，并标明哪些排队请求因重载而结束。</summary>
        private static void Restore()
        {
            string json = SessionState.GetString(RecoveryKey, "");
            SessionState.EraseString(RecoveryKey);
            string legacy = Path.Combine(RevAutomationBridge.Root, "http-recovery.json");
            if (File.Exists(legacy))
            {
                if (json.Length == 0)
                {
                    json = File.ReadAllText(legacy);
                }
                File.Delete(legacy);
            }
            if (json.Length == 0)
            {
                return;
            }
            var checkpoint = JsonUtility.FromJson<Checkpoint>(json);
            if (checkpoint == null || checkpoint.sessionId != _session) { return; }
            Jobs.Restore(checkpoint.jobs);
            foreach (var job in checkpoint.jobs ?? Array.Empty<RevAutomationMemoryJobs.Job>())
            {
                if (job.finishedTicks == 0 && job.id != RevAutomationBridge.ActiveRequestId)
                { Jobs.Complete(job.id, JsonUtility.ToJson(new RevAutomationResponse { id = job.id, success = false, error = "InterruptedByReload", message = "排队请求被重载中断，没有自动重放" })); }
            }
        }
        /// <summary>退出时结束已有 HTTP 等待并回收本进程的连接凭据。</summary>
        private static void Quit()
        {
            _shutdown?.Cancel();
            _stopping = true; _listener?.Close(); _thread?.Join(500);
            string credential = Path.Combine(RevAutomationBridge.Root, "editor-http.json");
            if (File.Exists(credential)) { File.Delete(credential); }
        }
    }
}
