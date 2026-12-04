using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Revolution;
using Unity.Profiling;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Profiling;

namespace RevGame.Editor
{
    /// <summary>采集原编辑器 Play 的主线程分配，报告真实调用栈。运行时只在主动诊断期间打开 Profiler。</summary>
    internal static class GameBattleAllocationChecks
    {
        /// <summary>固定采 90 帧，结果直接回传给调用方。</summary>
        private const string EmptySchema = "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}";
        /// <summary>Editor 回调拥有的动作与 GM 名称。</summary>
        private const string CommandName = "性能/战斗托管分配";
        /// <summary>独立于战斗样本的分配探针标记。</summary>
        private static readonly ProfilerMarker Control = new ProfilerMarker("RevGame.Memory.AllocationControl");
        /// <summary>当前作业。只允许一个采样窗口占用全局 Profiler 开关。</summary>
        private static Capture _active;

        /// <summary>域加载时接入编辑器 Play 的开始和退出。</summary>
        [InitializeOnLoadMethod]
        private static void Initialize()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        /// <summary>Play 注册采样入口，退出或取消时归还借用的分析器开关。</summary>
        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                RevRuntimeAutomation.Register("game.memory.allocations", "在当前 Play 采90帧主线程分配栈，只返回内存摘要", EmptySchema, _ => Begin());
                RevRuntimeAutomation.Register("game.memory.scene-storage", "读取远征预热组和空闲渲染节点的实际数量", EmptySchema, _ => SceneStorage(), readOnly: true);
                RevGM.Register(CommandName, "在当前 Play 采90帧主线程分配样本并写一条摘要到控制台", _ =>
                {
                    Begin(true);
                    return "已开始采样，请查看本轮控制台摘要";
                });
            }
            else if (state == PlayModeStateChange.ExitingPlayMode)
            {
                _active?.Dispose();
                RevRuntimeAutomation.Unregister("game.memory.allocations");
                RevRuntimeAutomation.Unregister("game.memory.scene-storage");
                RevGM.Unregister(CommandName);
            }
        }

        /// <summary>只在采样窗外核对池对象。FindObjectsOfType 包含本场暂停或回池的实例，与预制体资产分开。</summary>
        private static object SceneStorage()
        {
            var groups = UnityEngine.Object.FindObjectsOfType<RevGame.View.BossSkillFxView>(true);
            int slots = 0;
            foreach (var group in groups)
            {
                slots += group.GetComponentsInChildren<SpriteRenderer>(true).Length;
            }
            return new Dictionary<string, object>
            {
                ["bossFxGroups"] = groups.Length,
                ["bossFxSpriteRenderers"] = slots
            };
        }

        /// <summary>拒绝重叠作业和深度分析，保留当前编辑器的设置及历史帧。</summary>
        private static Capture Begin(bool fromGm = false)
        {
            if (_active != null || ProfilerDriver.deepProfiling)
            {
                throw new InvalidOperationException("请等本轮结束并关闭 Deep Profile 后采样");
            }
            _active = new Capture();
            if (fromGm)
            {
                EditorApplication.update += ReadGmResult;
            }
            return _active;
        }

        /// <summary>GM 面板没有直接返回跨帧结果的通道，结果完成后只打印一次。</summary>
        private static void ReadGmResult()
        {
            if (_active == null)
            {
                EditorApplication.update -= ReadGmResult;
                return;
            }
            Capture capture = _active;
            if (capture.Tick())
            {
                EditorApplication.update -= ReadGmResult;
                Debug.Log("战斗托管分配：" + capture.Summary);
            }
        }

        /// <summary>Profiler 内存窗口。将校准放在窗口中间，给 Profiler 足够的时间提交完整帧。</summary>
        private sealed class Capture : RevRuntimeOperation
        {
            /// <summary>请求的有效帧上限，受 Unity 正常保留的帧历史约束。</summary>
            private const int WindowFrames = 90;
            /// <summary>本轮取得 Profiler 前的录制状态。</summary>
            private readonly bool _wasEnabled = ProfilerDriver.enabled;
            /// <summary>本轮取得 Profiler 前的分配调用栈状态。</summary>
            private readonly bool _wasCapturingStacks = Profiler.enableAllocationCallstacks;
            /// <summary>作业开始所在的游戏帧。</summary>
            private readonly int _start = Time.frameCount;
            /// <summary>让已知分配在完整采样窗内保持存活，结束后马上归还引用。</summary>
            private byte[] _controlBytes;
            /// <summary>采样工单可能由 Editor 更新泵执行，校准固定由 Play 的晚更新执行。</summary>
            private readonly Action _checkCalibration;
            /// <summary>已归还全局开关。跨帧工单释放时可能重复调用。</summary>
            private bool _disposed;
            /// <summary>便于从普通 GM 面板执行时读到本轮摘要。</summary>
            public string Summary { get; private set; }

            /// <summary>只改全局分析器的两个开关，不修改游戏规则或资源。</summary>
            public Capture()
            {
                _checkCalibration = CheckCalibration;
                ProfilerDriver.enabled = true;
                Profiler.enableAllocationCallstacks = true;
                RevMono.AddLateUpdate(_checkCalibration, owner: this);
            }

            /// <summary>采样时只等帧推进。窗口结束后再建立调用栈字典和统计列表。</summary>
            public override bool Tick()
            {
                int elapsedFrames = Time.frameCount - _start;
                if (elapsedFrames < WindowFrames + 6)
                {
                    return false;
                }

                try
                {
                    ReadFrames();
                    return true;
                }
                finally
                {
                    Dispose();
                }
            }

            /// <summary>只在本轮的游戏主循环中间注入一次。校准不会混进最终业务字节。</summary>
            private void CheckCalibration()
            {
                if (_controlBytes == null && Time.frameCount >= _start + WindowFrames / 2)
                {
                    AllocateControl();
                }
            }

            /// <summary>创建已知大小的托管对象，使用明确的调用栈方法名识别它的样本。</summary>
            [MethodImpl(MethodImplOptions.NoInlining)]
            private void AllocateControl()
            {
                using (Control.Auto())
                {
                    _controlBytes = new byte[4096];
                }
            }

            /// <summary>从 Unity 的内存帧历史读 PlayerLoop 下的分配，校准样本单列。</summary>
            private void ReadFrames()
            {
                var totals = new Dictionary<string, long>();
                var frames = new List<long>(WindowFrames);
                var addresses = new List<ulong>(32);
                var names = new List<string>(12);
                long controlBytes = 0;
                int last = ProfilerDriver.lastFrameIndex;
                int first = Math.Max(ProfilerDriver.firstFrameIndex, last - WindowFrames + 1);
                for (int frame = first; frame <= last; frame++)
                {
                    using (var view = ProfilerDriver.GetRawFrameDataView(frame, 0))
                    {
                        if (!view.valid)
                        {
                            continue;
                        }
                        int player = view.GetMarkerId("PlayerLoop");
                        int control = view.GetMarkerId("RevGame.Memory.AllocationControl");
                        int allocation = view.GetMarkerId("GC.Alloc");
                        int playerEnd = -1;
                        int controlEnd = -1;
                        long used = 0;
                        bool hasPlayer = false;
                        for (int sample = 0; sample < view.sampleCount; sample++)
                        {
                            int marker = view.GetSampleMarkerId(sample);
                            if (player >= 0 && marker == player)
                            {
                                playerEnd = sample + view.GetSampleChildrenCountRecursive(sample);
                                hasPlayer = true;
                            }
                            else if (control >= 0 && marker == control)
                            {
                                controlEnd = sample + view.GetSampleChildrenCountRecursive(sample);
                            }
                            else if (allocation >= 0 && marker == allocation && view.GetSampleMetadataCount(sample) > 0)
                            {
                                long bytes = view.GetSampleMetadataAsLong(sample, 0);
                                string site = bytes >= 4096 || sample <= playerEnd ? DescribeSite(view, sample, addresses, names) : null;
                                if (sample <= controlEnd || (bytes >= 4096 && site.Contains("AllocateControl")))
                                {
                                    controlBytes += bytes;
                                }
                                else if (sample <= playerEnd)
                                {
                                    used += bytes;
                                    totals.TryGetValue(site, out long value);
                                    totals[site] = value + bytes;
                                }
                            }
                        }
                        if (hasPlayer)
                        {
                            frames.Add(used);
                        }
                    }
                }
                long total = frames.Sum();
                Summary = frames.Count + " 帧，合计 " + total + " 字节，校准 " + controlBytes + " 字节";
                Success = frames.Count > 0 && controlBytes >= 4096;
                Message = Success ? "已取得可用的分配调用栈" : "分配采样不可用：" + Summary + "。Profiler 帧索引 " + first + "～" + last;
                Result = new Dictionary<string, object>
                {
                    ["frames"] = frames.Count,
                    ["controlBytes"] = controlBytes,
                    ["totalBytes"] = total,
                    ["nonZeroFrames"] = frames.Count(bytes => bytes != 0),
                    ["maxBytes"] = frames.Count == 0 ? 0 : frames.Max(),
                    ["yayaOverlapBytes"] = totals.Where(pair => pair.Key.StartsWith("RevGame.Runtime.dll!RevGame.View::YayaReactionPresenter.HasOverlap", StringComparison.Ordinal)).Sum(pair => pair.Value),
                    ["classCountBytes"] = totals.Where(pair => pair.Key.Contains("BattleService.ClassBonus")).Sum(pair => pair.Value),
                    ["poolTickSnapshotBytes"] = totals.Where(pair => pair.Key.Contains("RevGameObjectPools.Snapshot") && pair.Key.Contains("RevGameObjectPools.Tick")).Sum(pair => pair.Value),
                    ["top"] = totals.OrderByDescending(pair => pair.Value).Take(24)
                        .Select(pair => new Dictionary<string, object> { ["bytes"] = pair.Value, ["stack"] = pair.Key }).ToArray()
                };
            }

            /// <summary>合并同一分配路径。保留靠近分配点的符号供源码定位。</summary>
            private static string DescribeSite(UnityEditor.Profiling.RawFrameDataView view, int sample, List<ulong> addresses, List<string> names)
            {
                addresses.Clear();
                names.Clear();
                view.GetSampleCallstack(sample, addresses);
                for (int i = 0; i < addresses.Count && names.Count < 12; i++)
                {
                    string name = view.ResolveMethodInfo(addresses[i]).methodName;
                    if (!string.IsNullOrEmpty(name))
                    {
                        names.Add(name);
                    }
                }
                return names.Count == 0 ? "GC.Alloc（没有符号）" : string.Join(" ← ", names);
            }

            /// <summary>取消跨帧采集时立刻恢复设置，避免把 Profiler 留在录制状态。</summary>
            public override void Cancel()
            {
                base.Cancel();
                Dispose();
            }

            /// <summary>作业结束、被取消或退出 Play 时归还同一组分析器开关。</summary>
            public override void Dispose()
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                RevMono.RemoveLateUpdate(_checkCalibration);
                _controlBytes = null;
                Profiler.enableAllocationCallstacks = _wasCapturingStacks;
                ProfilerDriver.enabled = _wasEnabled;
                _active = null;
                EditorApplication.update -= ReadGmResult;
            }
        }
    }
}
