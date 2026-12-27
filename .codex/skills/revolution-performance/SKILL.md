---
name: revolution-performance
description: 为游戏定位卡顿、反馈延迟、加载或内存问题，并验证优化收益。涵盖主线程动态预算、任务期限与跨帧试算、动态网格与 GPU 提交、Unity Jobs、Burst，以及 Windows、安卓和 WebGL 的同画质渲染。按实际玩法、画质、设备和负载选择测法与实现。
---

# Revolution 性能优化

**性能敏感路径一律禁止接入 RevPatch。** 审查实际调用链，反复触发的战斗、渲染、动画、界面刷新和逐实体操作使用原生 C#。模板命中、零分配或微基准成绩都不能放宽这一边界。仅频繁改动、低频触发、无副作用且已登记的规则可用 [RevPatch](../revolution-revpatch/SKILL.md)，其他默认原生。

单核空闲时间片、分帧试算、峰值与反馈延迟先查[按帧余量推进可暂停的计算](references/frame-scheduling.md)。先去掉重复工作，再定正式提交点和零预算回退。涉及 `BeginAdaptiveFrame`、`Offer`、`Dispatch`、热保护或到期补算时，按[自适应开窗与同帧派发](references/frame-scheduling.md#自适应开窗与同帧派发)选择调用时机并核对 `LastDispatch`。

下一固定步试算、阻挡行预读、`RevSliceCost.RecentFit` 与反复作废处理，查[下一固定步与成本反馈](references/frame-scheduling.md#下一固定步与成本反馈)。

排查齐射、敌潮死亡导致的索引重建、备用池和 HUD 重复刷新，先查[当帧消费与短期备用](references/ui-feedback.md#无尽齐射的当帧消费与短期备用)和[无尽反馈快照](references/frame-budget.md#无尽战斗反馈快照)。

按需查[普通局、压力场与网页长帧归因](references/practice-attribution.md)。

画面分档和特效预算用 [画质与特效偏好](../revolution-visual-settings/SKILL.md)。固定负载时同步记录玩家选择、有效档位、像素与热状态，分别对照自动档和手动档。

**本地自动化断言和回归按本轮明确委托执行。** 默认由 GitHub Actions 执行已配置的测试。本技能中的本地测试步骤用于用户委托的范围。 [框架最高开发规范](../revolution-framework/SKILL.md#最高开发规范)

性能目标涉及技能特效、真实 Play 或安卓连接时，按 [技能联动表](../revolution-workflow/SKILL.md) 衔接技术美术、同负载验收和真机接线。

编辑器每秒卡一下、帧间等待或心跳文件写入，查[循环间隔与后台心跳](references/frame-budget.md)。同屏齐射、特效装配与共用进度，查[战斗反馈](references/ui-feedback.md)。分清局部减负和玩家真正少等了多久。

## 从玩家说的「卡」开始

先确定**谁在什么设备上、做哪一个动作、等哪一个结果**。在目标游戏的正常入口重现，记录改前的一轮。比较顺畅和卡顿的场景，挑出一个会随场景变化的因素。在同一个场景只动这一项，再恢复原样。读数能反复跟着变化，才沿这项工作查实现。交付时打开完整画面，让相同输入走完原玩法，再量玩家实际少等了多久。

遇到新游戏、第一次制定测试计划，或局部计时改善但玩家仍然卡时，使用[从一次卡顿找到值得保留的改动](references/performance-investigation.md)。把场景、工作量、质量要求和计时工具换成目标项目自己的。已知热点时可直接进入下方相应专题。

以 [RevGame 实践与来源](references/revgame-practice.md) 为例，从性能 Wiki 的通用、设备和平台索引找到可复用做法，读取对应实测条件。实际步长、容量、入口和通过标准读取目标项目。

主验收从玩家正常入口开始，按本游戏的操作分段。RevGame 取出牌、普通交火、Boss 施法和回合交接，再用固定满盘交火找峰值。换到其它游戏，按自己的输入、场景变化和真实反馈划窗口。 [普通游玩与端侧复测](references/ordinary-play-performance.md)

固定负载可以通过 [RevMCP 性能批次](../revolution-framework/references/automatic-delivery.md#自动验收与性能对比) 预热、重复并比较回执。指标从每轮真实结果提取，按路径、工作量与设备口径核对。

只比较一个材质 Pass 时，可在 Windows DX11 走 `ta.profile` 的 GPU 时间戳。保持尺寸、素材属性、时间和绘制次数一致，检查 `available`、有效样本数和 P50/P95。场内整帧仍按目标平台采样，Unity 帧事件用于定位绘制顺序与批次。 [技术美术 GPU 测量](../revolution-ta/references/editor-tools.md)

先用短窗同步区段计时核对覆盖率，再查热点，无需启动 Unity Profiler。远征和无尽已接入 [轻量帧归因](references/frame-budget.md)。使用 `runtime.frame-budget.begin` 短录实际游玩，分别看逻辑、渲染准备、Job 汇合和未归因时间。安卓使用开发 Player，核对驱动提供的原生帧数与有效 GPU 样本数。帧归因不需要打开 Unity Profiler。

## 写性能敏感代码时

先按真实调用入口估算工作量，明确每呈现帧、每逻辑步、每次变更或加载时分别做什么，最多处理多少实体、顶点、UI 项或资源。按下面四项检查本次路径，计量与改动直接相关的成本。

| 维度 | 实现前核对 | 有效指标 |
| --- | --- | --- |
| CPU | 按规则消除重复遍历、试算与脏写，分别检查模拟、事件处理、UI 重建和渲染提交。 | 局部耗时与次数、主线程与渲染线程时间、整帧 P95/P99 |
| GPU | 保持画质与透明顺序，检查实际绘制范围、覆盖面积、过绘、采样、批次和数据传输。 | 有效 GPU 帧时、批次与 SetPass、三角形、提交字节 |
| 内存与 GC | 分清包体、加载峰值、托管分配、原生资源和常驻容量。预热或复用有界的容器与对象，明确取消、回池和切场释放。 | 分配量、GC 慢帧、同资源根的驻留字节、冷启动与重入峰值 |
| 缓存 | 按用途确定键、输入版本、失效入口、所有者和上限，核对冷路径和版本失效后的成本。 | 命中与重算次数、冷热耗时、驻留大小、逐字段一致性 |

写战斗或密集运动表现时，先确认现有逻辑步和显示帧的职责。把伤害、占格、索敌、随机与结算留在现有业务入口，显示层根据提交后的只读样本更新外观与插值。按 [逻辑帧与表现帧](references/frame-presentation.md) 设计断点、显示批次及回归。普通 UI 和资源热点同样可按数据变化更新，并沿已有生命周期回收。

## 开工

1. 读目标工程的约定、玩家报告和实际入口。明确目标设备、可接受的等待、需要保住的画面和玩法，以及能观察这些结果的工具。首次进入和持续游玩分别取样。
2. 固定包与资源版本、画质、实际像素、输入、预热和窗口。采样前后核对真实工作量。设备暂缺时先留下可复现的输入和已有证据，标出仍需在哪台设备上测哪一步。
3. 用隔离存档或可恢复的场景，记录这轮测试拥有的开关、对象和资源。收尾时恢复设置，退出并核对资源释放。
4. 使用项目现有分析器和测试入口。Revolution 工程沿公开门面实现，RevCLI 操作编辑器，RevMCP 先发现实际动作，再用业务断言和 finally 清理。其他引擎沿自己的回放、帧计时和分析工具执行同一实验。RevGame 的调用与实测见[工程实践索引](../revolution-framework/references/revgame-practice-map.md)和[性能与设备证据](../revolution-framework/references/revgame-delivery.md#性能与目标设备)。

涉及安装下载量、首次本地转码和缓存占用时，查 [Android 完整离线压缩](../revolution-offline-bundle/SKILL.md)。记录同版签名 APK、首次与二次进入大厅的时间、设备和磁盘增量。不要拿 AB 字节差推断运行内存或帧率。

## 按瓶颈读取

先读测量，按实际运行平台与症状选专题。已有瓶颈证据时，继续读相应实现与回归。

| 工作 | 读取 |
|---|---|
| 帧率波动、基线/CPU-GPU归因/目标机验收 | [测量](references/measurement.md) |
| 跨平台定位重复计算、透明过绘、加载峰值或退场增长 | [通用 CPU、GPU 与内存优化](references/common-performance.md)。沿同帧证据和资源所有权选实现 |
| Windows Editor 与独立包、核显与独显、主线程或送屏等待 | [Windows 性能优化](references/windows-performance.md)。固定同步、显示和图形条件，分开解释 Editor 与目标包 |
| 安卓冷启动、热态帧节奏、画质档或重复进出内存 | [安卓性能优化](references/android-performance.md)。分开核对验包、预览和目标真机证据 |
| WebGL 面板冷开、画布、首次特效、浏览器回调或战斗反馈 | [WebGL 定制性能优化](references/webgl-performance.md)。选首开、首次效果或持续战斗的窗口，按实际症状读取对应小节 |
| 射界/路径/棋群/AI试算、成员顺序、数据布局与并行交叉点 | [CPU与缓存](references/cpu-cache.md) |
| Unity Jobs、Burst、多线程渲染取舍、安卓与 WebGL 兼容、密集顶点或小批几何 | [Jobs 与 Burst 的选择和实测](references/jobs-and-burst.md)。先减工作量，再比较串行 C#、串行 Burst 和并行 Jobs |
| Boss 控制期限、锁定区域和批量格面预警 | [持续技能规则](references/cpu-cache.md#boss-持续技能用到期时间和静态覆盖分开减负) · [共享格面参数](references/gpu-rendering.md#同一次格面提示共用动画参数) |
| 固定步、位移跳格、快照插值、CPU 与 GPU 显示路径 | [逻辑帧与表现帧](references/frame-presentation.md) |
| HUD/Layout/TextMesh、飘字/弹道队列、Tween/闭包/回池 | [UI与反馈](references/ui-feedback.md) |
| GPU/透明过绘/合批、动态网格有效范围与提交、局部 Shader | [GPU与绘制](references/gpu-rendering.md) |
| 密集战斗的顶点局部上传、相机与图集缓存、保持原画质的跨平台路径 | [增量渲染与同画质对照](references/incremental-rendering.md) |
| 大面积背景或持续 Shader 动效，将片元计算换成预烘纹理 | [动效预烘焙的开销与复测](references/gpu-rendering.md#动效预烘焙的开销与复测) |
| 制作或修改 Shader、材质、纹理与视觉表现 | [Revolution-TA](../revolution-ta/SKILL.md) |
| 图集V2/AB/音频/状态按需、首屏白图/加载/内存增长 | [资源与生命周期](references/resources-lifecycle.md) |
| 回归/报告/百分比/失败/取消/安装与交付 | [验证](references/verification.md) |
| 找生产代码与历史来源、正负实验 | [RevGame实践](references/revgame-practice.md) |

## 实施边界

- **按正式玩法和画质验收。** 停绘、冻结、减少对象用于隔离归因。交付数据来自恢复完整内容的游戏。若改动本身是设备分档，在各档公开像素或帧率差异，并复验可读性和反馈。RevGame 同时核对占格、索引、版本、死亡、补子、换位、复活、气眼与同分顺序，预测和提交共用公式，表现层读取已经结算的事实。
- **缓存有完整契约**：键、全部影响输出的输入/版本、所有者、上限、重入、失效和退出清理。几何可缓存，HP威胁等评分实时；保容量不保无限历史对象。业务缓存命中率不冒充L1/L2计数。
- **独立工作区**：调用方缓冲/源盘私有深试盘，全可变字段覆盖，保持候选顺序；不共享全局可变草稿，不移动实棋试算，不将复用名单交异步持有。
- **公开门面与寿命**：RevPool/RevResManager/RevScope/RevTimer/RevEvent/RevTask，回池Kill(false)，先旧回调失效再回收，临时/池租约成对。业务项目不改框架快照内部；源框架改动属独立范围。
- **真实绘制成本**：共享材质/图集，避免renderer.material克隆；不破坏透明排序。instancing关键字、子Canvas、贴图少/Draw Call少都不能单独当性能成功。
- **新手可维护**：改代码按 [新手注释规范](../revolution-framework/references/code-style.md#3-面向新手的中文注释是交付门禁) 逐项注释并核对 diff。注明字段单位、所有者、上限和寿命，解释算法次序、缓存失效、深复制、字形重建、闭包与引用计数。

## 推进与完成

选择可归因的单项或紧密关联修改，记录热点/原浪费/假设；同输入复测并查规则/资源/视觉，再保留、修正或撤回。负实验保留完整轮次，不覆盖成最好样本；重大架构原型须证据支持且属于用户范围。

“尽可能优化”意味着持续处理仍有证据且可行动的热点。完成条件：授权改动完成、相关验证通过、剩余耗时/分配/未知及目标机未测明确。设备/有效计数缺失不编造，也不无限扩大重构；收益不成立不放宽验收。

## 汇总与交付

报告热点/具体文件与方法/实现/为何/验证/代价/剩余项，分开局部CPU、整帧、GPU、GC、纹理/进程内存和冷加载。耗时减少 `(前-后)/前`、速度倍数 `前/后`、FPS变化 `(后/前-1)` 只对有限且可比工作量计算，不能加局部百分比或跨设备推断。

可用离线辅助：

```text
python scripts/analyze-results.py local/result.json
python scripts/analyze-results.py before.json --after after.json
```

只读已完成 **RevGame game.perf JSON**，检查身份/时长/段数/负载/错误/清理，输出摘要、缓存率与观测差异；不运行Unity、不证明运行状态可比、不自动宣告优化成功。其它项目映射自己的真实契约，不能伪填字段。

默认在对话汇报。文件版测试报告按用户明确要求及指定路径生成，确需保留的机器证据放项目忽略目录。临时工单消费后立即永久删除。RevGame 的证据格式和清理要求见 [验证](references/verification.md)。提交、推送和安装遵循用户授权。

## 独立Player、IL2CPP与真机性能面板

涉及CLI打包到指定路径、Player启动/连接/退出、运行时GM/MCP、非开发自动化包或性能面板时，先读 [独立Player测试](references/player-testing.md)。复用现有RevRuntimeAutomation与RevMCP，项目负责隔离/业务负载，框架提供通用采样与构建；不要另造通信系统。

首次攻击慢、对象预热不足、提前开战或加载变慢，先看[有期限的预热](references/frame-scheduling.md#有期限的预热)与[首击显示准备](references/ui-feedback.md#首击显示准备)。冷启动、整备、开战至首击、首击单帧和整局分别验收。

整队、技能覆盖格、完整排名和回放编码先看[有成本预测的分片](references/frame-scheduling.md#有成本预测的分片)。核对任务失效、同分顺序和原定提交时刻。
