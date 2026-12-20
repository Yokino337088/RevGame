// RevRuntimeFrameBudget.cs —— RevMCP 和 GM 使用同一个轻量帧归因窗口。
// 普通正式包裁剪，启用了页内测试桥的 WebGL 正式包支持按需采集。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
using System;
using UnityEngine;

namespace Revolution
{
    internal static partial class RevRuntimeTools
    {
        /// <summary>限定一次采样的 JSON 参数。全部可选，默认只采短窗内的主线程时间。</summary>
        [Serializable]
        private sealed class FrameBudgetOptions
        {
            /// <summary>采样窗口完整帧数，1 到 180。</summary>
            public int frames = 60;

            /// <summary>正式采样前跳过的帧数，给 RPC 和窗口分配留出恢复时间。</summary>
            public int warmupFrames = 12;

            /// <summary>仅计帧间隔，关闭逻辑/渲染准备区段采样。</summary>
            public bool baseline;

            /// <summary>是否读取主线程托管分配和采样窗口两端的托管堆大小。</summary>
            public bool allocations;

            /// <summary>是否在平台可用时额外读取原生 CPU、提交等待和 GPU 数据。</summary>
            public bool engineTimings;

            /// <summary>调用方可传入的当前轮次 ID，用于连接中断后准确收尾。</summary>
            public string runId;
        }

        /// <summary>读取或取消窗口的 JSON 参数。结果可按实际 Unity 帧号查看。</summary>
        [Serializable]
        private sealed class FrameBudgetQuery
        {
            /// <summary>窗口 ID，省略时读取当前或最近一个窗口。</summary>
            public string runId;

            /// <summary>指定 Unity 帧号，-1 返回这一轮最长帧。</summary>
            public int frame = -1;
        }

        /// <summary>把同一采样能力提供给运行时 API 和 GM；查询不会开启新采样。</summary>
        private static void RegisterFrameBudget()
        {
#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
            if (!RevWebRuntimeAutomationHost.IsRequested)
            {
                return;
            }
#endif
            const string runId = "\"runId\":{\"type\":\"string\",\"minLength\":32,\"maxLength\":32}";
            string start = Schema("\"frames\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":180}," +
                "\"warmupFrames\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":120},\"baseline\":{\"type\":\"boolean\"}," +
                "\"allocations\":{\"type\":\"boolean\"},\"engineTimings\":{\"type\":\"boolean\"}," + runId);
            RevRuntimeAutomation.Register("runtime.frame-budget.begin", "开始短窗主线程帧归因。可选帧间隔基线、托管分配和原生引擎帧时间。", start, json =>
            {
                var args = new FrameBudgetOptions();
                JsonUtility.FromJsonOverwrite(json, args);
                return RevFrameBudget.Begin(args.frames, args.warmupFrames, args.baseline, args.allocations, args.engineTimings, args.runId);
            });
            RevRuntimeAutomation.Register("runtime.frame-budget.state", "读取进度，窗口结束后返回指定帧或最长帧的开销。",
                Schema(runId + ",\"frame\":{\"type\":\"integer\",\"minimum\":-1}"), json =>
                {
                    var args = new FrameBudgetQuery();
                    JsonUtility.FromJsonOverwrite(json, args);
                    return RevFrameBudget.State(args.runId, args.frame);
                }, readOnly: true);
            RevRuntimeAutomation.Register("runtime.frame-budget.cancel", "取消指定 ID 的帧归因窗口并归还宿主。",
                "{\"type\":\"object\",\"properties\":{" + runId + "},\"required\":[\"runId\"],\"additionalProperties\":false}", json =>
                {
                    var args = JsonUtility.FromJson<FrameBudgetQuery>(json);
                    if (string.IsNullOrEmpty(args?.runId))
                    {
                        throw new ArgumentException("取消需要本轮 runId。");
                    }
                    return RevFrameBudget.Cancel(args.runId);
                });
        }

        /// <summary>独立于远程桥接注册 GM。编辑器也能发现名称，Play 每次清表后重新登记。</summary>
        [RevGMEntry("帧时间归因")]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterFrameBudgetGm()
        {
#if UNITY_WEBGL && !UNITY_EDITOR && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME
            if (!RevWebRuntimeAutomationHost.IsRequested)
            {
                return;
            }
#endif
#if UNITY_EDITOR
            // 只读桥接层计数，不通过本指令写端点或启动采集窗口。
            RevGM.Register("性能/编辑器心跳", "查看心跳入队与上次后台写盘耗时、合并及失败数",
                _ => RevAutomationJson.Write(RevFrameBudget.HeartbeatState()));
#endif
            RevGM.Register("性能/帧归因开始", "短窗采集主线程。基线跳过区段，可另开分配与原生引擎计时。",
                args => RevAutomationJson.Write(RevFrameBudget.Begin(args.Int(0, 60), args.Int(1, 12), args.Bool(2), args.Bool(3), args.Bool(4), null)),
                RevGMArg.Int("帧数", 60), RevGMArg.Int("预热帧", 12), RevGMArg.Bool("基线"), RevGMArg.Bool("托管分配"), RevGMArg.Bool("原生计时"));
            RevGM.Register("性能/帧归因结果", "读取短窗进度或指定帧耗时。帧号 -1 读取最长帧。",
                args => RevAutomationJson.Write(RevFrameBudget.State(null, args.Int(0, -1))), RevGMArg.Int("帧号", -1));
            RevGM.Register("性能/帧归因取消", "使用开始回执中的 runId 取消本轮。",
                args => RevAutomationJson.Write(RevFrameBudget.Cancel(args.Str(0))), RevGMArg.Str("runId"));
        }
    }
}
#endif
