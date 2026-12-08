# 轻量帧归因

在正常场景复现慢帧，量逻辑、CPU 画面准备和显式等待。先看 `selected.coveragePercent` 和 `phases.unmeasured`，再用 `hotspots` 定位具体方法。项目没有探针、引擎或系统不提供读数时，保留缺测。

## 在 Editor 或开发 Player 取一段

进入真实玩法。Editor 用 RevCLI 进出 Play，玩法和采样走项目 RevMCP。Android 开发 Player 用现有的真机 runtimeEndpoint，先核对 `runtime.identity`。框架只需现场启用运行时工具，无需连接 Unity Profiler。运行时动作和 GM 都限 Editor 或 `DEVELOPMENT_BUILD`。普通正式包即使定义 `REV_AUTOMATION` 也不包含这项新能力。

| 操作 | 参数与回执 |
| --- | --- |
| `runtime.frame-budget.begin` | 默认 60 帧、预热 12 帧。`frames` 为 1–180，`warmupFrames` 为 0–120。读取回执的 `runId`，或传入调用方生成的 32 位 GUID。`baseline` 基线只量帧间隔。`allocations` 和 `engineTimings` 按需打开，默认关闭。 |
| `runtime.frame-budget.state` | 传 `runId` 查询。以 `finished=true` 和 `status=completed` 为成功，根据 `frameTimes` 和 `p95Frame` 选帧。仅传 ID 返回最慢帧，传 `frame` 返回实际 Unity 帧号的明细。 |
| `runtime.frame-budget.cancel` | 传本轮 `runId`。取消或完成后临时宿主自动销毁。旧 ID 不会取消新一轮。 |

GM 对应 `性能/帧归因开始`、`性能/帧归因结果` 和 `性能/帧归因取消`。如 `性能/帧归因开始 60 12 false false false`。运行时工具等待采样时避免高频查询或截图。场景、焦点、画质、单位数量和波次应在 A/B 两侧保持一致。用 `baseline=true` 与常规归因交替跑，再单独对照两个可选开关的影响。

## 读数字

- `wallMs` 从本帧早期 Update 到下帧的同一位置。每帧逻辑、CPU 渲染准备、显式等待和未测项的 `percentOfFrame` 用这个间隔作分母。`logicPercentOfMeasuredWork` 与 `renderPercentOfMeasuredWork` 的分母只含已测量的两类工作，须同时报覆盖率。没有被测逻辑或渲染准备时，这两个值为 `-1`。
- `hotspots` 是同一帧按名字合并的区段独占耗时。逻辑调用画面准备或渲染准备等 Job 时，显式子区段从父区段扣除。标签之外的动画、引擎提交、驱动和等待进入 `unmeasured`。同步区段是在主线程上经过的时间，线程被系统中断或发生 GC 时也会占用这个间隔。无覆盖时无从判断要先改哪里。
- `nativeTimings.frames` 是可选 `FrameTimingManager` 的独立引擎帧。按原生时间戳去重，可查看同一个原生样本的主线程、渲染线程、Present 等待与 GPU 毫秒。Unity 会延迟回传，`matchedToUnityFrame=false` 时不与 `selected.frame` 拼接。CPU 与 GPU 并行，不能把两条时间线与主线程归因相加。缺测为 `-1` 或 `unsupported` / `no-samples`。[Unity 原生帧计时](https://docs.unity3d.com/2022.3/Documentation/Manual/frame-timing-manager.html)
- `allocatedBytes` 是可用时的本帧主线程托管分配量。开窗前先验证计数确实会变化。`managedHeapBeforeBytes` / `managedHeapAfterBytes` 是窗两端的托管堆数，原生内存、显存和其他线程不在这两个口径里。Android 进程 PSS 或热态沿 `runtime.android.device` 在窗外量。

Unity 2021 LTS 保留主线程区段归因，以及平台提供的引擎整帧 CPU/GPU 读数。原生线程拆分与主线程分配缺测。Unity 2022 LTS 支持按实际驱动和脚本后端能力读回这些指标。

## 接入项目

在真实的模拟入口、画面准备入口、明确的同步等待点放少量固定名称。只量同步代码。不要跨 `await`、线程或游戏帧持有租约，也不要在单个单位、顶点和像素循环里加探针。单帧最多接收 96 个区段，超过或嵌套失配时仍返回帧间隔，归因标记为无效。

```csharp
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using var frameBudget = RevFrameBudget.Measure(RevFramePhase.Logic, "Game.Battle.Simulate");
#endif
SimulateFixedStep();
```

空闲时不会读取时钟或创建采样对象。仅在短窗内更新预分配的值类型数组。关闭归因后才汇总、排序和返回 JSON。若需要查具体 Draw 或 Shader Pass，另取一轮使用现有渲染诊断，并单独记录该轮的画面条件。
