---
name: revolution-framework
description: 使用或维护 Revolution Unity 框架时选择公开门面、FSM、RevScope、UI、资源和开发态自动化契约。用于功能实现、UI 预制体和面板自适应、框架改动、RevAB 离线首包压缩、排错和代码审查。
---

# Revolution 框架开发

按需查[立项、首个可玩流程与状态恢复](references/practice-vertical.md)。

涉及跨帧提交、作用域关闭、UI 复用、对象归还或重连时按需查[异步交付与退出检查](references/async-ownership.md)。

**业务默认原生 C#。性能敏感路径一律禁止接入 RevPatch。** 仅开发中频繁改动、运行时低频触发、无副作用且在项目允许清单中的业务规则可接入。沿调用方检查最坏频次、原生资格检查和提交边界。未列规则保留原生。见 [RevPatch 选型与执行](../revolution-revpatch/SKILL.md)。

## 在 RevGame 适配资源目录 V2

**PC 和 Android 的版本检查只由玩家手动发起。** 初始化不连 GitHub、不自动查版本、不强制更新。先加载本机可用版，进入可操作大厅才确认普通试运行。设置中的检查、看明细和确认下载分开，普通更新重启生效。Lite 可选玩法仍在需要时单独准备，不能借玩法下载悄悄切换版本。 先读[资源目录 V2](../revolution-revpatch/references/catalog-v2.md)。

## 最高开发规范

**按任务范围取证和交付。** 已知工程、模块或文件时直接定位，只沿本次改动的依赖和实际报错扩大范围。日常开发不默认扫描全仓、拉取历史资源、重跑无关任务或等待无关流水线。用户明确委托的审计、项目规定的编译与发布门禁、确有依赖的完整性校验仍按要求执行。

**自动化断言与回归默认交由 GitHub Actions 执行，本地运行须由用户在本轮明确要求。** 开发、修复和交付时，自动触发的 CI 负责已配置的离线断言、业务流程和回归。用户明确要求本地执行时，按所委托的范围执行，次数未指定时跑一轮。该规则覆盖 Unity Play、RevMCP、RevCLI scenario、独立 Player 以及 .NET、Python 等离线测试入口。

**用例与测试接口随实现交付。** 继续维护断言、测试数据、清理以及 GM 注册，推荐把可重复执行的测试接入项目的 GitHub Actions。CI 未覆盖的用例如实注明。脚本编译、静态规范检查、资源导入和 AB 产物校验按项目原有规则执行。汇报时只引用能对应当前提交的真实 CI 结果，状态未核实时写明由流水线接续。

**手写代码必须同步写面向新手的中文注释，注释也是交付门禁。** 新建或修改类型、接口成员、字段、属性、常量、方法、构造函数、重载、事件和回调时逐项写清职责与约定，私有成员和只改方法体的入口同样覆盖。类型说明谁创建、谁持有状态和何时回收。字段说明用途和适用的单位、取值、默认值或更新时机。接口与方法说明何时能调用、调用后怎样判断完成，以及失败后留下什么状态。

简单转发或读写用一句话交代用途。分阶段的流程和重要算法在实现旁解释关键步骤为什么这样排、哪些边界要守住，失败、取消或退出时怎么收尾。以真实调用方、当前实现和可观察结果为依据，使用同事初读就能理解的业务词。

交付前逐文件读实际 diff 和完整的新文件，从声明检查到核心实现，发现遗漏或过期就在本轮补齐。盘点存量模块时，用源码索引或语法树定位缺口，再读具体实现核对注释。可控的生成代码通过模板或生成器补注释。 [新手注释规范](references/code-style.md#3-面向新手的中文注释是交付门禁)

**验收通过后直接推送，游戏出包由用户在 GitHub Actions 手动启动。** 完成本轮约定的验收和仓库检查后，按已有授权提交并推送。编辑器导入、脚本编译和 Play 属于开发验收。本地生成游戏测试包或正式包，以及代用户触发游戏出包流水线，仅在用户本轮明确委托对应动作时执行。推送触发的常规 CI 检查照常运行。

**AB 按目标工程的发布流程交付。** RevGame 在原工程先构建并校验本机目标 AB，将产物和同版源码、源资源一起推送。其他缺版平台由 GitHub Actions 接续。使用云端回写时按[项目交付规范](../revgame-development/references/gameci-build-delivery.md)核对来源。

**每个需求都要先想清楚怎么测。可执行需求必须同时交付测试接口和已注册的 GM 指令。** 动手前列出本次要验证的主流程、失败或拒绝、取消及重入等相关用例，写清前置条件、真实操作、通过条件和清理方式。

按用例将操作、可观察的后置条件和复位逐项对应到现有测试接口及已注册 GM。完整覆盖时交付现有命令及示例，不为同一行为另建别名。只补缺失的操作、查询或清理，复用时同样核对签名、前置条件和业务结果。

测试接口复用玩家实际使用的业务入口。用 `RevGM.Register` 把用例所需的操作、查询或复位注册为命令，由命令处理函数调用对应测试接口。让用户通过项目的 GM 面板或控制台执行，让 AI 通过 RevMCP 发现并调用同名命令。交付时写清完整命令名、用途、参数、前置条件和结果，给出一条可执行示例。现有接口和指令能覆盖就复用，缺项随需求补齐。

命令只在开发或项目授权的测试环境开放。异步结果和结构化状态可通过 `RevRuntimeAutomation.Register` 补充只读查询。交付前核对注册声明和用户入口。用户明确要求本地运行时，核对目标实例的实际注册、业务结果与复位。文档、Skill 等改动按交付物验证。 [设计验收与交付 GM 指令](references/automation-integration.md#2-开发前先写验收契约)

**用户委托进游戏进行自动化验收时，必须截取关键的真实画面，并在交付回复中直接展示截图。** 在测试达到对应结果、画面稳定后，用目标实例的 `runtime.screenshot` 或项目正式截图入口取证。回复写清做了哪些改动、实际验证了哪些结果，并为每张图标明用例和图中可核对的内容。业务条件继续用状态断言核对。 [自动化验收证据](../revolution-ai-automation/SKILL.md#正式业务测试的报告与证据)

需要编辑器装配、性能预算或真业务回归时，从 [技能联动表](../revolution-workflow/SKILL.md) 进入对应阶段。业务状态与资源所有权沿当前工程已有契约。

先读 [RevGame 工程实践索引](references/revgame-practice-map.md) 中与当前任务相近的真实路径。用项目自己的目标版本、规则、平台和资源归属决定适配。涉及切场、UI 命令、初始化、保存和跨帧所有权时，优先用 [业务自动交付契约](references/automatic-delivery.md) 接现有框架能力。

实现或审查项目功能时，先看项目 `AGENTS.md`、已安装的框架版本和同类代码。使用实际存在的公开 API。项目可用 [RevGame 实现索引](references/revgame-engineering.md) 找到同职责例子；项目版本决定签名与生命周期契约。编写业务时按任务读 [官方编程架构规范](https://github.com/Yokino337088/Revolution/blob/main/Revolution.Document/编程范式/Revolution官方编程架构规范.md) 的对应部分。

## 先选相关专题

| 任务 | 资料 |
|---|---|
| RevVisualSettings、画质与特效偏好、设备保护 | [画面与特效](../revolution-visual-settings/SKILL.md) 先定位偏好所有者，再查实际表现与帧率请求 |
| 框架选型、API 存不存在 | [决策与不存在清单](references/decision-guide.md)。签名不明确就定位公开定义和同类调用 |
| 启动、场景与生命周期 | [启动与平台](references/startup-and-platform.md)、[核心门面](references/modules-core.md) 的 RevScene 和 RevScope |
| 业务只声明条件，框架执行切场、异步、UI、启动、存档与交付 | [业务自动交付契约](references/automatic-delivery.md) |
| 域内自动归属、预加载保留、退场诊断 | [域所有权和自动回收](references/domain-lifetime.md) |
| UI 预制体、面板、屏幕适配与动画 | [UI 与分层](references/ui-and-layering.md) · [多画幅自适应布局](references/ui-and-layering.md#多画幅自适应布局) |
| 页面交割、域内面板缓存、虚拟列表、弹窗调度 | [大型 UI 实现与验收](references/large-ui.md) |
| C# 状态驱动 Shader 参数、共材质隔离、回池复位 | [RevShader 开发规范](references/revshader.md) |
| Shader、材质、纹理与着色问题 | [Revolution-TA](../revolution-ta/SKILL.md)，按管线、采样方式和目标平台选制作或排错流程 |
| 资源、分包与 Editor Play 粉屏 | [资源和 AB](references/resource-and-ab.md)，平台误选看 §2.1 |
| 完整离线 APK、首包体积、`RevOfflineBundles`、缓存失败 | [Android 完整离线压缩](../revolution-offline-bundle/SKILL.md)。保留加载页依赖，发行副本验内容、运行缓存验接管、签名 APK 单独计量 |
| RevAsset 后端、分包规则与签名发版 | [RevAsset](../revolution-revasset/SKILL.md)，先查询实际项目装配的后端 |
| WebGL 出包、浏览器启动、兼容性与发布排错 | [WebGL 构建与交付](references/webgl-delivery.md)，按加载器、构建器、框架运行时定位 |
| 策划数值与 Excel | [实现配方](references/playbooks.md) 的 R22，含生成和装配校验 |
| 编辑器与项目制作配方 | [Revolution 编辑器技能](../revolution-unity-editor/SKILL.md) 和 [Editor 职责](references/revgame-editor-practice.md) |
| 进入 Play 慢、关闭域重载后启动失败或状态残留 | [高频踩坑集第 5 节](references/pitfalls.md) 的计时、静态复位与真 AB 重入 |
| GM、RevMCP、功能完整性与缺陷回归 | [自动化接入](references/automation-integration.md) 和 [实际测试技能](../revolution-ai-automation/SKILL.md) |
| GitHub Actions、远征离线规则断言或云端出包门禁 | [RevGame 的断言和工作流索引](../revgame-development/references/github-actions.md) |
| 战斗、逐帧更新、密集 UI/特效与性能敏感代码 | [性能技能](../revolution-performance/SKILL.md)，从设计起核对 CPU、GPU、内存与缓存 |
| 真机与 Player | [Player 测试](references/player-testing.md) 与 [移动端](references/android-runtime-and-layout.md) |
| 资源热更 | [RevHotUpdate](references/hot-update.md) |
| 业务逻辑补丁、调用桥、增量发版与回滚 | [RevPatch](../revolution-revpatch/SKILL.md) |
| 排错、审查与交付 | [症状索引](references/troubleshooting.md)、[审查指南](REFERENCE_GUIDELINES.md)、[验证与交付](references/verify-and-test.md) |

## 编写时守住的契约

- 一次初始化用 `RevInitialize.Initialize()`。业务以公开门面为入口，FSM 管阶段，`RevScope` 管域和回收，域内无界面业务用 `RevLogicBase`。服务、事件、定时器、异步和对象池明确 owner 与清理。失败返回项目可诊断的原因。
- 资源通过 `RevResPath.*` 或两段式逻辑路径加载，引用成对释放。首次真机加载用异步。普通业务异步用 `RevTask`；过场、冷启动和资源验证采用目标项目的实际加载模式。
- 导入前先查项目已有资源。相同资源沿用原资产、逻辑路径和 AB，每个目标平台只保留一份包体。确实缺少的资源才导入。按 [资源复用与单包归属](references/resource-and-ab.md#61-资源复用与单包归属) 检查图集及隐式依赖。
- `RevUIPanel` 的 `OnBindView` 装配，`OnRefreshView` 落屏，点击回调转发业务。关闭自身用 `CloseSelf()`，业务侧用 `SetData` 送数据。原地改数据后需要 `RefreshView()`。
- 新建或修改 UI 预制体、面板和控件布局时，默认完成目标画幅的适配。优先用 `RevUIAdaptiveLayout` 实现内容区约束，用 `RevUIArtworkLayout` 实现背景等比布局。结合项目实际版本和构图，按 [框架布局组件](references/ui-and-layering.md#使用框架布局组件) 实施。
- 策划数值按项目现有配置链管理。Excel 业务沿用导表、强类型读取和装配校验。代码使用独立大括号。
- 写代码前读 [新手注释规范](references/code-style.md#3-面向新手的中文注释是交付门禁)。新增或修改的类、接口、字段、属性及方法逐项写中文契约，私有成员、构造函数及回调也覆盖。方法内关键步骤解释原因、顺序、边界与清理。简单行为一句话，复杂契约分段说明。
- 完整约定见 [技术规则](references/technical-rules.md) 和 [代码与注释](references/code-style.md)。涉及框架源码时，先查安装版与源仓库的差异、CHANGELOG 和 [历史故障](references/pitfalls.md)。从框架源仓库维护，再同步生成分支和项目快照。

## 验收

- 日常 Unity 编辑器操作、编译和 Console 使用 [RevCLI](../revolution-unity-editor/SKILL.md)，本轮委托的本地玩家路径和断言回归使用 [RevMCP](../revolution-ai-automation/SKILL.md)。能力缺项时沿本框架诊断或补受控接线。桌面控制仅用于用户另行明确要求的任务。
- 交付代码前逐文件读实际 diff 和新文件，核对受改动影响的声明及关键实现。注释缺失、过期或漏掉失败契约时直接补齐，再按 [审查清单](REFERENCE_GUIDELINES.md#新手注释检查) 复查。
- 完成功能后，凡改动会影响 Unity 脚本编译，最后一次写入后必须在目标编辑器主动完整重编译并验证通过，再进入 Play 或交付。已有 Play 先结束本次测试并退出；用户正在进行的对局需先交接。按 [编辑器技能](../revolution-unity-editor/SKILL.md) 核对本次编译工单。

- 项目有 `.codex/rev-policy.json` 时，通过项目入口检查本次 diff，按文件行号和规则 ID 修复。长任务恢复时重读项目 `AGENTS.md` 与当前专题。插件与规范检查见 [项目规范检查](references/project-policy.md)。
- 玩法和跨帧场景按用例维护 GM 注册及其调用入口。已执行的测试对照用例核对真实结果与复位，资源和设备按本轮交付目标核对。见 [RevGame 交付实践](references/revgame-ai-workflow.md)。
- UI 布局改动核对基准画幅及项目支持的较宽、较窄或带内缩的画幅。在正式入口确认控件落在所属区域、文字实际绘制、点按命中。验收口径见 [排查文字与越界](references/ui-and-layering.md#排查文字与越界)。
- 功能验收和修 Bug 使用 [缺陷闭环](../revolution-ai-automation/references/defect-closure.md)。按需求明确覆盖，失败用实测和当前源码定位。任务包含修复时落实最小改动。原失败断言和受影响的回归默认由 CI 接续，用户明确委托本地复测时按本轮范围执行。
- 开发态工具临时文件在最后一次读取后删除。日常调试通过结果和实时活动视图查证，正式导出按用户指定路径。详见 [自动化临时文件规则](../revolution-ai-automation/SKILL.md#临时文件用完即删)。
- 修改框架公开行为时同步模块使用说明和架构文档的 Markdown/HTML。按现有源仓库工作流导出 `package`、`demo`、`hotupdate`、`skill` 或自动化工具分支。只在用户要求时提交或发布。

## 基础模块总览（新增开发态 RevAutomation 见自动化接入参考）

> "我想做 X → 用哪个门面"。签名与最小示例在对应参考文件里；没有合适门面时先按生存期选面板、域 Logic 或服务，不为单个业务新造框架系统。

| 我想… | 门面 | 一句话 | 速查位置 |
|---|---|---|---|
| 启动游戏、初始化框架 | `RevInitialize` | 启动入口调一次，装配资源系统策略 | `startup-and-platform.md` §1 |
| 切后台 / 回前台处理 | `RevAppLifecycle` | `Paused` / `Resumed` / `Quitting` 事件 + 后台时长 | `startup-and-platform.md` §2 |
| 确认代码裁剪没误伤 | `RevStripGuard` | 真机启动自检关键类型，缺了报人话 | `startup-and-platform.md` §3 |
| 打日志 | `RevLog` | 五级 + tag + 重复抑制 + 环形缓冲 | `modules-core.md` §1 |
| 多久之后 / 每隔多久 | `RevTimer` | 四时间域，owner/scope 防泄漏 | `modules-core.md` §2 |
| 纯 C# 类要每帧回调 / 协程 | `RevMono` | 不摆物体拿 Update/LateUpdate/FixedUpdate | `modules-core.md` §3 |
| 频繁创建销毁的对象 | `RevPool` / `RevRefPool` | GameObject 池（可 `[RevPoolPrefab]` 按类型取）/ 纯 C# 池 | `modules-core.md` §4 |
| 一对多解耦通知 | `RevEvent` | 字符串事件名，派发中可安全增删 | `modules-core.md` §5 |
| 跨界面共享的业务能力（注册 / 取用 / 用完注销） | `RevServices`（默认）/ `RevServiceLocator`（作用域·进阶） | 一行 `Register`、一行 `GetRequired`、一行 `Unregister`；每局一份才用 Builder | `modules-core.md` §6 |
| 主线程分片、动态预算与期限排序 | `RevFrameScheduler`、`RevSliceCost`、`IRevFrameWork.Step` | 唯一宿主开窗。需同帧排序的任务用 `Offer` 和 `Dispatch`，即用即算的工作保留直接入口。业务持有游标并按原时刻提交 | [预算、派发与失效](../revolution-performance/references/frame-scheduling.md#自适应开窗与同帧派发) |
| await 一帧 / 等待 / 取消 | `RevTask` | 轻量单线程异步（框架唯一异步基建） | `modules-core.md` §7 |
| 切场景 | `RevScene` | 进度永远 0~1，切前按约定清理 | `modules-core.md` §8 |
| 键鼠 / 触屏 / 手柄 / 手势 | `RevInput` | 动作名绑定 + 屏蔽栈 | `modules-core.md` §9 |
| 播音效 / BGM | `RevSound` | 一行播放，2D/3D/BGM，音量总线 | `modules-content.md` §1 |
| 状态切换（流程 / AI） | `RevLightFSM` / `RevLightStackFSM` / `RevHeavyFSM` | 类型名统一 `FSM`；宿主驱动 | `modules-content.md` §2 |
| 游戏域与无界面业务单元 | `RevScope` / `RevLogic` / `RevLogicBase` | 自定义字符串域、统一回收；FSM 管状态，域管生命周期 | `modules-core.md` §12、`playbooks.md` R19 |
| 加载资源 | `RevResManager` | 逻辑路径 + 引用计数 + 分组卸载 | `modules-content.md` §3、`resource-and-ab.md` |
| 单例 | `RevSingleton*` | 三个基类（优先服务定位器） | `modules-content.md` §4 |
| 做界面 | `RevUI` / `RevUIPanel` | 声明式面板、数据单向流、动画库 | `modules-content.md` §5、`ui-and-layering.md` |
| 一串动作（播放→等待→并行） | `RevSequence` | 不可变蓝图 + 取消收尾契约 | `modules-content.md` §6 |
| 关键业务测试接口 | `RevGM.Register` / `RevRuntimeAutomation.Register` | 项目真实业务入口，经 RevMCP 开放给 Agent；Editor 与开发版 Player 共用注册表 | `automation-integration.md`、`playbooks.md` R21 |
| 读配置表 | `RevDataTableManager` | 表也是资源，走资源系统 | `modules-content.md` §8 |
| 玩法数值/文案/概率放哪（血攻、倍率、冷却、奖励、关卡） | Excel 导表 | 策划数值进表、代码只读；启动时统一校验 | `playbooks.md` R22 |
| 低频纯业务规则热更（扩展包） | `RevPatch` | 受限 C#、固定桥、已验补丁快照和内置回退 | [接入范围](../revolution-revpatch/SKILL.md) |
| 资源热更（扩展包） | `RevHotUpdate` | 清单 + 差量下载 + 版本目录 | `modules-content.md` §9、`hot-update.md` |
