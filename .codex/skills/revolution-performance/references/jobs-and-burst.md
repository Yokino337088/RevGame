# Unity Jobs 与 Burst 的选择和实测

## 先确认哪一段值得动

用真实操作和固定负载拆开玩法、脚本绘制准备、Unity 渲染线程、GPU 与帧间等待。用 `SystemInfo.renderingThreadingMode` 回读目标 Player 的引擎模式，分别记录图形接口和采样有效性。引擎的多线程渲染、Graphics Jobs、C# Job System 与着色器在各自阶段工作。已有引擎渲染线程时，脚本整理数据或展开顶点仍可能占主线程。GPU 或送屏等待主导时，继续查对应阶段。 [Unity 2022.3 渲染线程模式](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Rendering.RenderingThreadingMode.html)

先裁范围、按变化重算、让同一份结果供多个消费者使用。把便宜的串行方案做成兼容路径。重复数值计算适合试串行 Burst；大量同构、互相独立的输入适合在此基础上试 Jobs。只有实测出现稳定交叉点才引入负载门槛。需要上手示例时看 [Unity 的 MeshApiExamples](https://github.com/Unity-Technologies/MeshApiExamples) 和 [RevGame 的四个数字练习](https://github.com/Yokino337088/RevGame/wiki/无尽敌潮怎样用Jobs和Burst并行准备顶点)。

| 候选 | 实现边界 | 优先测 |
| --- | --- | --- |
| 裁边、复用结果、普通 C# 串行 | 保留输入顺序、动画相位、结果寿命和规则 | 候选访问、调用次数、分配、结束时清理 |
| 串行 Burst | 复用同一纯数值内核，用支持的静态直接调用或经验证的串行方式。计入参数打包和调用开销 | 暖态、首次调用、是否执行 Burst、托管回退 |
| Jobs + Burst | 快照只读，各索引独立写入。主线程负责对象和最终提交 | 规模与成员变化率、准备和复制、调度、主线程等待、合并与提交 |

## 先做公平的三路对照

1. 固定输入、随机种子、技能阶段、渲染量、画质、分辨率、同步方式和实际平台。记录模拟步、实际演员或候选数、输出顺序、渲染提交字节。诊断可冻结或造负载，正式验证回到完整画面和真实玩法。
2. 分开看算法减少工作量、Burst 编译和 Jobs 调度。保留旧路径和优化后的同算法串行路径，再比串行 Burst 与并行 Burst。对比整段从同一份输入开始，双方都纳入查询构造、复制、等待、合并和最终提交。只量内核时把边界写在结果旁边。用逐项输出或校验和抵御漏算，用逐项比对确认等价。
3. 预热各条路径，交替先后顺序并重复。分别量首次编译或分配、稳定规模、稀疏批次、连续高负载、成员或目标频繁改变。挑目标设备上多轮领先且尾部可接受的最小业务规模，记录低于门槛时的回退。批次大小是调度粒度，实际工作线程由引擎和设备决定。
4. 单独报告工作量、局部 P50、整帧 P95/P99、最长帧、GC、原生常驻内存、绘制与提交。耗时减少用 `(旧-新)/旧`，同时给单位和原始值。只提高局部微秒就交付局部收益。保留不变、变慢和不等负载的轮次，分别说明是否能用于归因。 [测量](measurement.md) · [轻量帧归因与 Job 汇合占用](frame-budget.md)

## 实现和退场

- **把输入做成值快照。** 保留局次、代次、段号、顺序、范围和影响输出的版本。数据稳定时复用，只在样本变化或有效范围扩大时补拷贝。Unity 对象、材质、Mesh API 与实际规则提交在主线程或项目规定的入口。任务勿跟踪会移动、销毁或回池的对象引用。
- **证明各写各的。** 首选每个索引写一个结构体或一行输出。四顶点布局若采用 `quad * 4 + corner`，核对下标不重叠和容量，再考虑放宽并行下标限制。保留原索引、深度、颜色、UV 与透明顺序，按目标后端核对浮点误差或逐值一致。纯整数覆盖直接逐格比较。
- **让主线程先做独立工作。** 在数据就绪时安排任务，回收结果前处理同帧其他工作。到读写原生缓冲、上传 Mesh、回池或销毁前完成或正确串接依赖。用同帧 `finally` 或所属域清理吸收异常和中断。通过数量、输入版本、插值系数和租约验证结果归属，再交给原入口。确需跨帧时明确显示延迟并检查晚到弃用。
- **保留低密度和平台回退。** 有界分配失败时走已验证的串行路径，避免每帧反复重试。所有者负责成对释放原生内存，即使中途取消或退出。回归覆盖空输入、边缘、扩大/缩小、同帧数据失效、GPU/CPU 模式切换、反复进出、任务未完成的退出以及两种实现的画面。
- **验证实际编译。** `[BurstCompile]`、包已安装和 `BurstCompiler.IsEnabled` 分别描述声明、依赖和全局状态。对直接调用可用 `[BurstDiscard]` 标记托管回退，或用已确认的 Inspector/Profiler 证据读回实际执行。保留 Editor 暖态和 Player 提前编译（AOT）的区别。 [Burst 静态直接调用](https://docs.unity3d.com/Packages/com.unity.burst@1.8/manual/csharp-calling-burst-code.html)

## 按目标实际支持选择

| 目标 | 核对与选择 |
| --- | --- |
| Windows | 区分 Editor 与同版 Player。分别检查实际图形接口、工作线程数、Burst 编译、显示同步与 GPU/CPU 路径。把 Editor 交叉点作为目标机测试起点。 |
| Android | Burst 1.8 有 Android ARM AOT 支持。核对 Unity、Burst、构建 ABI、实际设备调度和热态。短窗重复后，再看持续战斗的 P95/P99、温升/降频与资源压力。缺目标设备时保留串行或已验证的路径，用开发态对照为后续接线留入口。 [Burst 的构建支持](https://docs.unity3d.com/Packages/com.unity.burst@1.8/manual/building-projects.html) · [安卓测量](android-performance.md) |
| WebGL | RevGame 当轮锁定 Unity 2022.3.15f1c1 / Burst 1.8.11。Unity 2022.3 的 Web Player 使用单一 C# 线程，原生 C/C++ 线程选项不能开启该版 C# Jobs 并行。用相同公式的串行路径缩范围和复用，按实际 Player 分支编译及验收。其他 Unity/Burst 版本重新查官方支持、构建选项和浏览器运行环境。 [Unity 2022.3 Web 线程说明](https://docs.unity3d.com/2022.3/Documentation/Manual/webgl-technical-overview.html#multithreading-support) · [WebGL 测量](webgl-performance.md) |

## RevGame 案例与证据边界

两轮局部数据取自 2026-12-08 的 Windows Editor、Unity 2022.3.15f1c1、i7-13700 / RTX 4060、DX11。单位为微秒，最后两列分别给兼容 C# 和 Jobs 的决策依据。

| 负载与计时范围 | 结果 | 可复用判断 |
| --- | --- | --- |
| 无尽同一批 1,024 个四边形，CPU 准备位置和提交 | 串行 57.90 → 并行 19.26 µs，少约 67%。实战整帧 P95 前后约 5 ms | 按顺序从既有轨迹展开四角，任务与光环/护盾更新重叠，同帧收回后提交。该 Windows 路径以 512 个实际入网格的方块作门槛，256 档部分并行组更慢。小批、GPU 插值与回池都需核对。 |
| 普通远征 4×4 区域选格 | 候选 81 → 16。范围计算 0.473 → 0.041 µs，少 91.4% | 棋盘与矩形取交集，保留原坐标、边缘与延迟序号。C# 各端复用，1,125 组裁边对照。 |
| Boss 一段命中，两份表现读取范围 | 旧 3.300 → 共享 C# 0.932 µs（少 71.8%）→ 共享串行 Burst 0.580 µs（较旧少 82.4%）；分行 Jobs 5.330 µs | 每段生成一份按值复制的覆盖位图，由波浪和网格复用。按行排任务的成本盖过 81 格计算。 |
| Boss 三段预警并集 | 旧 2.301 → 共享 C# 1.533 µs（少 33.4%）→ 共享串行 Burst 0.756 µs（较旧少 67.1%）；分行 Jobs 3.956 µs | 预警取各段并集、命中只取当前段。522 组 Boss 快照逐格等价。第六章十招、下一圈首招与音效通过；实战短窗 P95 4.79 → 4.84 ms。 |

本轮 Android 与 WebGL 代码分支有编译检查，局部 C# 数据来自 Windows Editor。真实手机和浏览器的同版收益需各自测量。使用 RevGame 的 `campaign.ground-geometry-check` 或 `endless.horde-geometry-benchmark` 前发现当前目标的注册和使用条件。记录 `nativeCompiled`、实际 CPU/GPU 路径、提交次数、帧时间和业务收尾。 [无尽完整对照](https://github.com/Yokino337088/RevGame/wiki/无尽敌潮怎样用Jobs和Burst并行准备顶点) · [远征与 Boss 的逐行实现和方法](https://github.com/Yokino337088/RevGame/wiki/远征和Boss危险格怎样少算一遍)
