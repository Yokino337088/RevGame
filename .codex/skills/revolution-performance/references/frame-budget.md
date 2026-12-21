# 轻量帧归因

在正常场景复现慢帧，量逻辑、CPU 画面准备和显式等待。先看 `selected.coveragePercent` 和 `phases.unmeasured`，再用 `hotspots` 定位具体方法。项目没有探针、引擎或系统不提供读数时，保留缺测。

## 在 Editor 或开发 Player 取一段

进入真实玩法。Editor 用 RevCLI 进出 Play，玩法和采样走项目 RevMCP。Android 开发 Player 用现有的真机 runtimeEndpoint，先核对 `runtime.identity`。框架只需现场启用运行时工具，无需连接 Unity Profiler。除 Editor 与开发包外，显式编入 `REV_AUTOMATION` 的普通浏览器 WebGL 正式包也可用。先通过已授权的 Edge 绑定正式网页并进入隔离文档，再让测试画布保持可见。普通访客不会启动采样，隐藏或切走后窗口作废。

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

WebGL 正式包沿用关闭 Unity 原生帧统计的构建设置。浏览器用 `web.frames.start` / `stop` / `cancel` 采集可见回调间隔、CPU 回调工作、绘制次数和可选纹理提交次数。传 `measureGpu: true` 时，支持 `EXT_disjoint_timer_query_webgl2` 的驱动会异步返回该 Unity WebGL 回调提交的 GPU 命令时间，缺测为 null。这个时间不含浏览器合成，也不与 C# 区段回执拼成同一个帧号。GPU 开关由更新后的 Revolution Edge 扩展传给网页。

## 先把一秒一次的停顿与持续掉速分开

1. 用同一机器、场景、真实输入和固定步终点收旧版与新版。先测不交火的大厅，再测普通交火与固定齐射。控制台和截图留在计时窗外。帧率受系统执行能力影响，保留各窗焦点、画质、实际分辨率、CPU 频率与负载。系统平均频率不能当作某条线程的频率。
2. 详细模式的 `loopTiming` 记录本次早期 Update 到根循环末尾的 `tailMs`、下一轮入口前的 `betweenMs` 和入口至下次早期 Update 的 `headMs`。三段和应等于同一帧 `selected.wallMs`。检查 `matched`，缺测为负一。基线不装探针，取消、完成和销毁时只移走本轮探针。若外部重设循环导致未配对，保留原始间隔。
3. `windowWork` 只累计有效帧的独占区段，按名称返回调用数、累计毫秒、最重单帧毫秒与帧号。`loopTiming.scheduledMs` 记录共享调度器的工作块，用 `schedulerFrames` 核对有预算记录的帧数。这是同一段时间的另一种划分，不能再与逻辑、反馈或墙钟相加。
4. 编辑器用无参 GM `性能/编辑器心跳` 读同一脚本域的累计次数。主线程生成不可变快照并入队，`mainMs` 为最近这段耗时。`previousWorkerMs` 是上一次已上报的后台文件工作，可能跨越几帧。两者都不代表选中的慢帧。核对 `published`、`committed`、`merged`、`failed`，重载后重新发现。不要把某帧碰巧覆盖文件事件当作同步等待的证明。
5. 带基线、详细采样和不开窗对照，保留不利结果。若只有极慢帧随心跳消失，P95 却仍然偏高，继续量正常帧、设备状态和密集反馈。固定步对照要比较同一终点的事件顺序、画面和等待。异步写盘后，文件操作本身仍可能很慢。

### 两个常见误判

- 同步写端点改成后台发布以后，一次写入可以横跨多张画面。比较写入开始所在的帧、原生帧时间和主线程提交耗时。文件通知只给时间关系，不能直接当作文件函数独占耗时。用真实空闲场景做负对照，同时检查重载、退出和心跳推进。
- 单次齐射耗时与整个窗口的 P95 可能方向不同。固定队形、逻辑终点和画质，按 A → B → B → A 交替，先查每类实际启动数量和终局指纹，再分别看同帧请求数、装配耗时、整帧长尾和退出归还。保留首次昂贵或频率偏低的样本。

## 接入项目

在真实的模拟入口、画面准备入口、明确的同步等待点放少量固定名称。只量同步代码。不要跨 `await`、线程或游戏帧持有租约，也不要在单个单位、顶点和像素循环里加探针。单帧最多接收 96 个区段，超过或嵌套失配时仍返回帧间隔，归因标记为无效。

```csharp
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using var frameBudget = RevFrameBudget.Measure(RevFramePhase.Logic, "Game.Battle.Simulate");
#endif
SimulateFixedStep();
```

空闲时不会读取时钟或创建采样对象。仅在短窗内更新预分配的值类型数组。关闭归因后才汇总、排序和返回 JSON。若需要查具体 Draw 或 Shader Pass，另取一轮使用现有渲染诊断，并单独记录该轮的画面条件。

## 区分申报与实际交付

仅在本轮委托的本地验证范围内执行 GM。先核对目标版本和已注册命令，分别保留窗口、业务采用和最终时序三类证据。

- `性能/调度自检` 无参数，在独立实例验证升降档、同帧重开、迟帧停工、排序、去重、过期与异常释放。预期 `passed=true`、`trace=123`、`light≈2`、`reduced≈0.25`。内部自动关闭，不用清理共享时钟。合成值不能当作设备实测。
- RevGame 的 `性能/分片状态` 无参数。读取可能早于派发，`frame/steps/spentMs` 是查询时刻。`dispatchFrame` 对应 `LastDispatch`，派发字段缺席表示尚无完整样本。按同一个派发帧核对 `offered`、`dispatchSteps`、`dispatchMs`、`limitMs`、`peakBlockMs`、`overruns`。步数含直接领取，申请数只计队列。超支可发生在局部上限或实时窗口，不能只和整帧上限比。
- `invalidated` 高先查切场和输入变化。`missed` 和 `longestWait` 高查停工、紧急档、同帧先占与成本估值。`Deferred` 只代表成本预测拒绝，不能和空等数相加。快照不累计历史，跨窗口比较用同一局、同一固定步范围的业务计数差值。
- 远征 `formationPartial` 是 `formationUsed` 中仍须补尾的次数，`formationExpired` 查过期。无尽 `marchUsed` 加 `marchImmediate` 是实际交付的槽数，`marchRejected` 另列。编辑器围棋 `searchWidth` 是当前分块点数，`lastSearchNeededTail` 也包括没有提前启动的同步搜索。核对预告、命中与实际提交时间，再对照总 CPU、渲染提交、分配和温度。

## 无尽战斗反馈快照

明确委托实局复验时，先核对注册。`测试/无尽/endless.feedback` 无参数，`sampleFrame` 是查询时刻，`arena.feedbackFrame` 是最近完成三类读取的帧。比较根级 deathWritten、impactWritten、damageWritten 与 arena 下对应 Read 序号，结合固定步与查询先后判断。deathPeak、impactPeak、damagePeak 是读前最大序号差，ringOverwritten 是超出环容量的序号数，textPeak 是旧文字队列的峰值。refilled 是额外补入数，不等于复用收益。顶层 labelFormats 是本面板三个标签格式化总数，缺面板不能当零。

`测试/无尽/endless.ecs-rules` 无参数。死亡槽允许暂留旧桶链，内外场候选都必须检查 `IsAlive`，复活、新活槽、跨桶、清空重建，不能遗漏链表头后的存活成员。对照相同输入下 spatialBuilds、候选扫描量、受击顺序和战果。隔离场景清理后在编辑器读 `性能/分片状态` 的 volleyHeld。

## 下一步试算观测

`性能/调度自检` 的 history 核对合成分位、连续作废及重置。编辑器 `性能/分片状态` 中，formation 与 march 前缀分别读取 P95Ms、RecentFit、Risk、Probe、AcceptedBatches、DiscardedBatches。批次数不要与采用槽数相加。blockerSteps 表示尝试块数。仅在授权的隔离环境用 `性能/单核固定输入` 比较整队与失效反馈，用 `测试/无尽/endless.march-blockers-check` 逐格比对阻挡、死亡、移动和移除。以上命令均无参数。

## 准备成本与正式补算

`RevSliceCost.WorkMs` 记录实际提前计算的累计毫秒，`DiscardedMs` 是其中被业务明确丢弃的部分，不能再加一次。未开始或主动取消用 `CancelBatch` 截断归属，换局 `Reset`。在正式入口用单调时钟测剩余工作，调用 `RecordTail`。不要在热路径重跑全量对照。相同输入的两版要对比正式入口耗时、总计算与整帧长尾，单独看采用率不能得出净收益。

## 活跃特效统一寿命检查

同类超时保险可由唯一宿主向 `RevMono.AddLateUpdate` 登记一次。只登记有期限的活跃对象，保持原游戏时间和超时阈值。先摘旧租约再允许复借，遍历时追加的任务下帧再查，回池、隐藏、销毁均须注销。正常动画完成继续走原回调，不能把命中或回收转交可暂停队列。

## 共享字体版本与飘字缓存失效

字体图集重建只递增对应字体的版本。复借配置时确认字体，屏幕矩形、同批占位命中前先比版本，原生字形测量后再检查。退出清理最后一个引用与静态事件。字体重建频率、同批次排版耗时和首次反馈须分别记录。

## 驻场棋子增量同步

按名单版本与图集代次清理缓存。静态驻守单位在提交前比较身份、定义、格子、尺寸、血量、锁定和驻眼。异步交付、超容量、换绑、外场移动与需要恢复显隐的敌人保留完整路径。只跳过不变的模型提交，保持视图动画正常采样。

## 无尽手牌按槽刷新

同帧手牌变化按最终显示输入复核，比较棋种、可用状态、图集代次、手牌数量和出牌序号。首次、前移、换绑、图标未就绪与周期复核走完整绑定。保留触摸选中切换和定时提示。等级变化更新经验需求，动画仍由原面板推进。重进清空所有槽记录。

## 无尽密集渲染分层采样

在 Windows DX11 编辑器隔离布阵场景复用实际网格、材质、属性与主相机矩阵，离屏轮转量剑气、环绕盾、敌群、血条和组合批次。每组预热四次后取二十四样本，每批四次重绘折算单次。图层计时不含完整场景，覆盖网格只估算剑气圆重叠。

## 剑气外圈按贡献计算

先核对原混合和光环权重，仅在环权重大于零时计算极角、余弦和短划线。共用剑刃、拖尾与能量场不可一起跳过。按相同相位核对 RGB、Alpha、有效覆盖和设备计时，分支收益需实测。

## 剑气外切几何对照

外切多边形同时映射原中心、半径和 UV，保留原材质。核对顶点成本、边界误差、固定相位差图和原路径恢复。几何面积减少不能直接当作 GPU 收益，未达标时仅保留隔离对照。

## 敌群图集透明边界实测

按真实图集 UV 读取各帧透明度，先保留双线性过滤边，再核对插值起终点的等量偏移与 UV 缩放。图集更新后失效，缺样、多级纹理和无安全留白保留整图。仅在隔离对照中进行同步读回，避免正式帧引入 GPU 等待。

## 无尽敌群视口保守裁剪

仅对单正交相机和一致坐标系启用。用整个插值区间的两端、身体和血条合并边界，预留最大相机震动余量。任一部分可能可见就保留，画幅变化必须重建。测试要核对完整提交与裁剪后的像素、实例数、GPU 时间和正式战斗结果，不能把跳过数量换算为加速百分比。

## 剑刃缓存与能量场分层对照

在相同负载下比较原图、双通道预合成、四向独立通道。首次缓存生成单列 bakeMs，稳态按同一相位和闪光量比较 GPU P50、P95。旋转后再插值与先插值再合并可能产生差异，四向旋转也受长时间浮点精度影响。检查 RGB 与 Alpha 的差异数量和最大值。长相位未通过时仅保留编辑器实验。

## 逐刃独立方向与长相位验收

核对 `productionR8`、原图通道与硬件规格。Windows DX11 在模板满足 256 方形、无多级纹理、双线性和钳制时，缓存原图透明度至线性 R8，显式保留每刃和两道尾迹各自的角度与原混合顺序。256 四向共用坐标仅作实验，不能把旧实验收益算到正式路径。测试相邻相位、0/50/100 闪光、一小时和两小时，反序复验差异，分别报告像素、GPU 中位数和实战回执。

## 真实交火的相机与图层计时

编辑器在内置前向主相机上用 RevGpuBatchTimer.ObserveCamera 从 BeforeForwardOpaque 到 AfterEverything 计时，下一帧读回或取消时解除事件。分组仅是离屏逐个重绘的估计，不能相加或等同于引擎实际合批。记录渲染器数量、引擎调用数、有效样本和缺测，带探针数据不能用作正常帧率。

## 透明绘制的连续分段与复用

用 `RevOrderedDraw` 做编辑器保序离屏实验，先明确排序层、顺序、队列、深度和同分来源，再按相邻材质、图集页和参数区域合并。跨无关渲染器调用 Break。先 Upload 再 Draw，等 GPU 返回后才 Begin，退出 Dispose。相同排序键不能据此认定实机透明顺序相同。

## 三层弹道同帧合批对照

在隔离交火帧读取实际 Sprite 变换、图集页、UV 和分层材质。线性项目按原顶点色转换后用 Color32 量化。跨外部图层断开。原绘制和候选交替先后，只有两次计时均完成才计样。核对像素与组装时间，未达标只保留实验。
