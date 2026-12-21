// RevRuntimeFrameBudget.cs —— RevMCP 和 GM 使用同一个轻量帧归因窗口。
// 普通正式包裁剪，启用了页内测试桥的 WebGL 正式包支持按需采集。
#if UNITY_EDITOR || DEVELOPMENT_BUILD || (UNITY_WEBGL && REV_AUTOMATION && !UNITY_WEIXINMINIGAME && !UNITY_BYTEDANCE_MINIGAME && !UNITY_BYTEDANCEMINIGAME)
using System;
using UnityEngine;

namespace Revolution
{
    internal static partial class RevRuntimeTools
    {
        /// <summary>只供独立调度自检使用，记录派发顺序，绝不触碰共享时钟。</summary>
        private sealed class ScheduleProbe : IRevFrameWork
        {
            /// <summary>测试给定的记录动作，每次领取时同步执行一次。</summary>
            internal Action Record;

            /// <summary>一块即完成，方便核对保序与重复派发。</summary>
            public bool Step()
            {
                Record();
                return true;
            }
        }

        /// <summary>用独立窗口检查收缩、失效、期限排序和异常释放，失败直接报告所在阶段。</summary>
        internal static object CheckFrameSchedule()
        {
            var scheduler = new RevFrameScheduler();
            int trace = 0;
            var far = new ScheduleProbe { Record = () => trace = trace * 10 + 3 };
            var near = new ScheduleProbe { Record = () => trace = trace * 10 + 2 };
            var due = new ScheduleProbe { Record = () => trace = trace * 10 + 1 };
            var fault = new ScheduleProbe { Record = () => throw new InvalidOperationException("故障样本") };
            var cost = new RevSliceCost();
            try
            {
                // 用宽窗口隔离普通设备抖动。合成数值仅验证调度决策，不能代表设备耗时。
                for (int i = 0; i <= 8; i++)
                {
                    scheduler.BeginAdaptiveFrame(i, 1000, 1000, 500, 2);
                    scheduler.Dispatch(i);
                }
                double light = scheduler.LimitMs;
                scheduler.BeginAdaptiveFrame(9, 1000, 1120, 500, 2);
                scheduler.BeginAdaptiveFrame(9, 1000, 0, 0, 2);
                double reduced = scheduler.LimitMs;
                scheduler.BeginAdaptiveFrame(10, 1000, 1120, 500, 2);
                scheduler.Offer(10, fault, cost, RevFramePriority.Due, 1, 1, 1, 100);
                scheduler.Dispatch(10);
                if (Math.Abs(light - 2) > .001 || Math.Abs(reduced - .25) > .001 || scheduler.LimitMs != 0 || cost.WaitingFrames != 1)
                {
                    throw new InvalidOperationException("轻载放宽、同帧重复或连续迟帧保护异常");
                }
                // 过期任务不执行。反序申报、重复申报和重复派发仍然只能得到一次 123。
                scheduler.BeginFrame(11, 1000, 0, 0, 500);
                scheduler.Offer(11, fault, cost, RevFramePriority.Due, 1, 1, 1, 100);
                scheduler.BeginFrame(12, 1000, 0, 0, 500);
                scheduler.Offer(12, far, cost, RevFramePriority.Preparation, 6, 1, 1, 100);
                bool duplicate = scheduler.Offer(12, far, cost, RevFramePriority.Due, 1, 1, 1, 100);
                scheduler.Offer(12, near, new RevSliceCost(), RevFramePriority.Preparation, 2, 1, 1, 100);
                scheduler.Offer(12, fault, new RevSliceCost(), RevFramePriority.Due, 1, 1, 1, 100, () => false);
                scheduler.Offer(12, due, new RevSliceCost(), RevFramePriority.Due, 1, 1, 1, 100);
                scheduler.Dispatch(12);
                scheduler.Dispatch(12);
                if (duplicate || trace != 123 || scheduler.Invalidated != 1)
                {
                    throw new InvalidOperationException("期限排序、去重或过期清理异常");
                }
                scheduler.BeginFrame(13, 1000, 0, 0, 500);
                scheduler.Offer(13, fault, cost, RevFramePriority.Due, 1, 1, 1, 100);
                bool caught = false;
                try
                {
                    scheduler.Dispatch(13);
                }
                catch (InvalidOperationException error) when (error.Message == "故障样本")
                {
                    caught = true;
                }
                scheduler.BeginFrame(14, 1000, 0, 0, 500);
                scheduler.Dispatch(14);
                if (!caught || scheduler.Steps != 0)
                {
                    throw new InvalidOperationException("异常派发未释放");
                }
                // 峰值只影响随后八帧。已有备用抵扣实际需求，换帧不能累计旧债。
                var reserve = new RevBurstReserve();
                reserve.Miss(20, 2);
                reserve.Miss(20, 2);
                reserve.Miss(20, 2);
                if (reserve.Demand(20, 0, 8) != 0 || reserve.Demand(21, 1, 8) != 1 ||
                    reserve.Demand(28, 0, 1) != 1 || reserve.Demand(29, 0, 8) != 0)
                {
                    throw new InvalidOperationException("同帧抢占、备用上限或过期处理异常");
                }
                reserve.Miss(30, 4);
                reserve.Reset();
                if (reserve.Demand(31, 0, 4) != 0)
                {
                    throw new InvalidOperationException("换局后仍有备用请求");
                }
                // 以已知刻度检查第十九顺位、连续作废后的限步和成功恢复。
                var history = new RevSliceCost();
                for (int i = 1; i <= 20; i++)
                {
                    history.Observe(i);
                }
                history.RecordOutcome(false);
                history.RecordOutcome(false);
                history.RecordOutcome(false);
                if (!history.Probing || Math.Abs(history.P95Ms * System.Diagnostics.Stopwatch.Frequency / 1000d - 19) > .001)
                {
                    throw new InvalidOperationException("分片长尾或作废保护异常");
                }
                history.RecordOutcome(true);
                if (history.Probing || history.Used != 1 || history.Discarded != 3)
                {
                    throw new InvalidOperationException("采用后未恢复正常领取");
                }
                // 第一批失效只计一次。主动取消后的刻度不能被下一批重复认领。
                history.RecordTail(15);
                history.Observe(12);
                history.CancelBatch();
                history.RecordOutcome(false);
                if (Math.Abs(history.DiscardedMs * System.Diagnostics.Stopwatch.Frequency / 1000d - 210) > .001 ||
                    history.TailMs <= 0 || history.WorkMs <= history.DiscardedMs)
                {
                    throw new InvalidOperationException("准备、取消或补算重复计费");
                }
                history.Reset();
                if (history.WorkMs != 0 || history.DiscardedMs != 0 || history.TailMs != 0 || history.P95Ms != 0 || history.Blocks != 0 || history.ExpectedMs != 0)
                {
                    throw new InvalidOperationException("成本历史跨局残留");
                }
                // GM 序列化器只直接展开字典；匿名属性交给 JsonUtility 会丢失回执。
                return new System.Collections.Generic.Dictionary<string, object>
                {
                    ["passed"] = true, ["reserve"] = true, ["history"] = true, ["costs"] = true, ["trace"] = trace, ["light"] = light, ["reduced"] = reduced
                };
            }
            finally
            {
                scheduler.Close();
            }
        }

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
            // 独立合成任务只验证排队与清理，不参与业务窗口。
            RevGM.Register("性能/调度自检", "独立检查动态上限、排序、零额度、过期与异常清理",
                _ => RevAutomationJson.Write(CheckFrameSchedule()));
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
