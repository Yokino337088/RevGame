---
name: revgame-development
description: 每次先判定 RevPatch 低频代码热更新边界，性能敏感路径一律原生。新增玩法、资源或 AB 时判定 Full/Lite 首包归属、分包下载、章节预取与发布。生成和替换 RevGame 晨光棋院风格的矢量 UI 素材、SVG、PNG 和设计稿。根据用户需求处理 RevGame 的玩法、UI、资源、特效、编辑器、真机验收和远征离线规则回归。包括Android 首包无损压缩、APK 包体优化、首次启动缓存、本机平台 AB 构建、同版源码推送和 GitHub Actions 缺版补包。
---

# RevGame 项目开发

## 版本更新与离线首屏

**PC 和 Android 的版本检查只由玩家手动发起。** 初始化不连 GitHub、不自动查版本、不强制更新。先加载本机可用版，进入可操作大厅才确认普通试运行。设置中的检查、看明细和确认下载分开，普通更新重启生效。Lite 可选玩法仍在需要时单独准备，不能借玩法下载悄悄切换版本。

V2 允许 Full 和 Lite 覆盖正式 Loading、大厅、第一章、公共图集等核心 AB。最小启动保障、代码能力和信任材料随客户端。资源可换不放开任何业务代码。参考[资源目录 V2](../revolution-revpatch/references/catalog-v2.md)和[项目交付清单](references/resource-groups.md)。

## 开工第一步，确认执行频次和代码交付方式

**性能敏感代码绝对禁止热更新。** 只有开发中反复调整、运行时低频、无副作用且命中项目五项允许清单的判断才能使用 RevPatch。先确认真实调用方与上界，不能把布局、动画、战斗、计分、经验或渲染等热点改成补丁，普通业务默认原生。按[RevGame 的五项边界和禁区](references/revpatch.md)核对，再查[框架的实现与交付](../revolution-revpatch/SKILL.md)。资源分包和业务代码准入分别判断。

## 玩法和资源需求先做分包判断

**触发看改动影响。** 新玩法、新章节、换美术或音频、调整 AB、图集、预制体、场景、材质、配置、动态路径、按钮入口和预加载时，先读[新增资源如何划分首包与下载组](references/resource-groups.md)。用户没有提分包也要查。先定首次读取点和离线可玩边界，再定图集和物理 AB，最后检查 Lite 分组、下载门禁、失败恢复与实际包体。纯文案讨论和美术评审不触发资源构建。

以工作区 `AGENTS.md`、项目专题及当前源码为准。新 AB 未命中规则会进入核心，已有 AB 新增一张图也可能扩大首包。交付前给出实际分组、体积差异和证据，遵守本机单平台、云端补齐、用户手动出包的约定。

## 默认 UI 美术风格

生成 UI 素材、设计稿、矢量控件或切图时默认使用 [revgame-ui-art](../revgame-ui-art/SKILL.md)。先看随包参考册和同类 SVG，出整页 PNG 设计稿给用户拍板，确认后再拆 SVG、烘焙透明 PNG。用户指定风格、路径或明确免审时按本轮要求。

按[任务分级](../revolution-workflow/SKILL.md#按任务分级)选择范围。L0 只读查询，L1 局部修复，L2 标准功能，L3 复杂攻坚。按风险升级，分级不改变任何适用门禁。项目根约定管交付，本页管业务入口，专项技能管操作。已确认且未变化的规范同一会话只读一次。

## 最高交付规范

**按任务范围取证和交付。** 已知工程、模块或文件时直接定位，只沿本次改动的依赖和实际报错扩大范围。日常开发不默认扫描全仓、拉取历史资源、重跑无关任务或等待无关流水线。用户明确委托的审计、项目规定的编译与发布门禁、确有依赖的完整性校验仍按要求执行。

**自动化断言和回归由 GitHub Actions 默认执行。** 只有用户本轮明确要求，才在本地执行所委托的断言或回归，次数未指定时跑一轮。继续交付用例、测试接口、GM 和清理，并推荐将可重复测试接入流水线。Unity 编辑器导入、脚本编译、RevPolicy 和目标平台 AB 校验按现有规则执行。 [远征断言和流水线路由](references/github-actions.md)

**本轮验收通过并推送成功即结束。** 确认推送成功后直接交付。云端 AB 构建、校验和回写由 GitHub Actions 后台接续。只有用户本轮明确委托时，才跟进状态、同步回写提交或使用云端包复验。

**游戏出包由用户在 GitHub Actions 手动启动。** 编辑器导入、脚本编译和 Play 属于开发验收。本地生成游戏测试包或正式包，以及代用户触发游戏出包流水线，仅在用户本轮明确委托对应动作时执行。推送触发的常规 CI 检查照常运行。

**资源改动先在原 Unity 工程打本机目标 AB。** 本轮有验收目标时按该平台构建，未指定时沿用当前 Unity 构建目标。Windows Editor 验收真实资源包时使用 PC 包。用 RevCLI `--mode live` 在同一目标完成构建、映射检查和发布。构建前用 `local-input` 记录暂存资源指纹，发布后用 `stamp-local` 核对版本、清单、SHA-256 和配套 `.meta`。 [RevGame AGENTS](../../../AGENTS.md#最高交付规范) · [本机 AB 命令与验包](references/gameci-build-delivery.md#gameres-推送后自动补齐三端-ab)

**AB 交付默认只验本机目标平台。** 需要真包运行时，在该目标验证本次改动。完成本机校验后，把源码、源资源和本机平台发布产物随同版提交推送。 [本机首推与云端补包](references/gameci-build-delivery.md#gameres-推送后自动补齐三端-ab)

已存在本地工程时直接查当前源码和约定，无需访问 GitHub 或克隆其他仓库。按问题从[全栈案例](../revolution-framework/references/revgame-practice-map.md#按问题选一条实践)只选相关条目。仅远端状态、明确联网委托或本地证据不足时查相应来源。

## 开发与验收入口

整队提早试算和行军阻挡先查[下一固定步与成本反馈](../revolution-performance/references/frame-scheduling.md#下一固定步与成本反馈)。提前读取几何，正式固定步按原顺序复核，不能预扣伤害或延后反馈。

无尽密集战斗先分开看[反馈环、短期备用与 HUD](../revolution-performance/references/ui-feedback.md#无尽齐射的当帧消费与短期备用)和[空间查询诊断](../revolution-performance/references/frame-budget.md#无尽战斗反馈快照)。不得延后正式回执或更改命中顺序。

远征整队、无尽行军、九路试算与布阵预热先读[主线程动态预算与派发](../revolution-performance/references/frame-scheduling.md#自适应开窗与同帧派发)。核对 `GameBootstrap` 开窗和派发、流程层有效性检查、服务提交点与零额度回退。按[分片状态](../revolution-performance/references/frame-budget.md#区分申报与实际交付)区分等待、过期和补算。见 [CPU 实践](https://github.com/Yokino337088/RevGame/wiki/备战时先算什么，开战时怎样准时交付)。

以仓库根 [AGENTS.md](../../../AGENTS.md) 为准。开工先查 [代码搜索库](references/code-knowledge.md) 定位符号、实际目录、GM 和 action，已知所有者时直接核对本地实现，需要追踪职责时再查 [项目地图](references/project-map.md)。依据 [项目规范知识库](references/policy-knowledge.md) 加载本次命中的规则。

做局内测试或读现场时，先按自然语言目标查 [GM 指令速查表](references/gm-quick-reference.md)。同一实例已核对且命中完整命令和参数时，直接执行或组成一份 `rev_run`。首次连接、换包、域重载或查询失败时再做精准 `rev_discover`。修改高频 GM 时同步更新表里的意图、参数和读回条件。

每个需求先设计验收。明确正常操作、拒绝和退出重入等相关用例，再查现有 GM 和测试接口能否覆盖。按操作、结果和复位核对覆盖面，完整覆盖时直接交付现有命令。缺项随需求实现，通过现有注册入口补齐调用测试接口的 GM 指令。记录完整命令名、参数、前置条件、返回语义和执行示例，供用户和 AI 调用。测试夹具使用隔离数据并沿真实服务或流程入口执行。 [框架 Skill 最高开发规范](../revolution-framework/SKILL.md#最高开发规范) · [项目验收细则](references/project-acceptance.md#功能完整性与缺陷修复闭环)

Unity 编辑器操作必须用项目 RevCLI。Play 里的业务测试必须用项目 RevMCP，执行真实发现、动作、断言及清理。首次连接、换实例或域重载后精确发现。先读 `game.snapshot`，按需查专项状态，稳定步骤合并到 `rev_run`，视觉验收和关键结果仍须真实截图。禁止 AI 新写 Python 脚本驱动 Play 或直接调用运行时协议。已有 RevCLI、RevMCP、RevPolicy、导表与字体工具沿用正式入口。通道缺项优先修复连接或补受控接线。 [编译与验收细则](references/project-acceptance.md)

| 任务 | 读取入口 |
| --- | --- |
| 代码检索、模块选址、项目规范与插件钩子 | [代码搜索库](references/code-knowledge.md) · [项目规范知识库](references/policy-knowledge.md) |
| 改远征规则、离线回归失败、GitHub Actions 门禁与发布 | [远征断言和流水线路由](references/github-actions.md) 按同一提交的云端失败阶段定位，区分编译依赖、配置装配、业务断言和产物门禁。 |
| Revolution.Gal 章节背景、面板布局、剧情编辑、路线回归和自定义界面 | [Gal Skill](../revolution-gal/SKILL.md)。用户自有界面走 Gal 会话和宿主现有流程。项目既有 StoryBook 沿原入口。 |
| UI 页面、弹层、HUD 或交互动效 | 动手前先判断谁负责打开、谁持有状态、谁负责回收。按 [Panel 和 Part 选型](../revolution-framework/references/ui-and-layering.md#panel-和-part-怎么选) 查设置的 `Create`、无尽暂停的 `Attach`，再按 [项目 UI 契约](references/project-contracts.md) 实施。动效按 [UI 动画约定](#ui-动画约定) 实施。 |
| 玩法、流程或战斗 | [框架 Skill](../revolution-framework/SKILL.md) 的命中专题及 [项目契约](references/project-contracts.md)。玩法意图查本机 `RevGame_Client/策划案/玩法拓展策划案.html` 或 `RevGame_Client/策划案/无尽模式策划案_棋阵幸存者_2026-11-01.html`。 |
| 切场、域内异步、UI 命令、配置或存档的自动交付 | [框架契约](../revolution-framework/references/automatic-delivery.md) · [RevGame 实际接入](references/automatic-delivery.md) |
| 世界背景、剧情面板等表现代码要提交 Shader 参数 | [RevShader 开发规范与模板](../revolution-framework/references/revshader.md)。战斗背景见 `GamePresentation.Chapters`，剧情材质归属见 `StoryBackdrop`。 |
| Shader、材质、纹理、特效或渲染排错 | [Revolution-TA](../revolution-ta/SKILL.md)。按场景选 [Shader 索引](../revolution-ta/references/revgame-catalog.md)、现有制作配方及目标画面验收。 |
| 配置表、场景、Prefab、资源或 AB | 原工程制作和预检走 [Unity 与资源迭代](references/unity-and-assets.md) 与 [编辑器 Skill](../revolution-unity-editor/SKILL.md)，AB 按 [本机首推与云端补包](references/gameci-build-delivery.md#gameres-推送后自动补齐三端-ab) 交付。 |
| 画面与特效、RevVisualSettings、帧率、震屏与热保护 | [双档接入与 GM](../revolution-visual-settings/SKILL.md) · [项目实践](https://github.com/Yokino337088/RevGame/wiki/高清画面与低特效怎样一起生效) |
| Android 包体优化、离线首包、`--offline`、LZMA / LZ4、CRC、缓存恢复 | 先读 [项目压缩专题](references/offline-android.md) 和 [框架离线技能](../revolution-offline-bundle/SKILL.md)，再按 [GameCI](references/gameci-build-delivery.md) 核实版本、开关、原件与实际 APK。 |
| Android ARM64 出包、SDK 与 Gradle 预检、包名与手机验包 | [Android 出包和真机回归](references/android-build-and-mobile-ui.md) |
| 交付 Android、Windows 或 WebGL 测试包或正式包 | 用户在 [GitHub GameCI 出包入口](references/gameci-build-delivery.md) 手动启动，AI 按本轮明确委托处理对应的打包动作 |
| Play 验收、修 Bug、交付测试包 | [验收范围与交付](references/validation-and-delivery.md) 和命中的 [项目验收细则](references/project-acceptance.md)。缺陷闭环走 [自动化 Skill](../revolution-ai-automation/SKILL.md)。 |
| WebGL 面板首开、画布、首次特效、慢帧、飘字或背景遮挡 | [官方 WebGL 性能专题](../revolution-performance/references/webgl-performance.md) · [RevGame 入口与验收](references/web-and-gpu-performance.md)。按目标设备核对真实 AB、画面、帧间隔和反馈等待。 |
| Windows Editor、独立包或安卓真机性能 | [Windows](../revolution-performance/references/windows-performance.md) · [安卓](../revolution-performance/references/android-performance.md)。从相应平台的实包、帧间隔和退出快照核对条件。通用做法见 [CPU、GPU 与内存](../revolution-performance/references/common-performance.md)。 |
| WebGL 打包、网页打开、默认开放与浏览器排错 | [RevGame 网页版交付](references/webgl-delivery.md) · [框架 WebGL 参考](../revolution-framework/references/webgl-delivery.md) |
| 点 Play 后等待域重载、同一编辑器重复测试 | [编辑器快速 Play](references/validation-and-delivery.md#编辑器快速-play)。检查项目模式、首屏耗时和跨 Play 的资源及测试状态。 |
| 战斗、逐帧更新、密集 UI/特效、资源热路径或性能诊断 | [性能 Skill](../revolution-performance/SKILL.md) 的命中专题。从设计起核对 CPU、GPU、内存与缓存，再按 RevGame 新手指南（本地 `RevGame_Client/文档/战斗性能优化规则/RevGame性能优化实践_新手指南.html`） 选同类案例。 |
| 攻坚、高技术含量任务的复盘、Wiki 目录与发布 | 使用 Revolution 或 RevGame 插件中的 [Revolution Wiki Skill](https://github.com/Yokino337088/Revolution/blob/main/Skills/revolution-wiki/SKILL.md)。按通用或目标平台归档，零基础释词，保留实测条件和原始出处。 |

导入或打包资源前先查已有资产、逻辑路径和包归属，只导入缺少的内容。各模块复用同一份正式资产和已有 AB。按 [Unity 与资源迭代](references/unity-and-assets.md) 核对 Sprite Atlas V2 归属和目标平台的实际产物。

写、改或审查代码先读 [代码与新手注释守则](references/code-and-comments.md)。类型与接口、字段、属性、方法和回调逐项写中文契约，关键实现解释原因、先后、边界和清理。交付前检查实际 diff 和完整的新文件，补齐缺失或过期的注释。

复杂改动按需查 [实现与交付细则](references/implementation-workflow.md)。交付说明实际效果、验证证据和框架边界。

## UI 动画约定

- 悬停、按压、淡入淡出、位移和缩放等新增 UI 动画优先使用项目已有的 DOTween。沿用同类控件的节奏与缓动，分别核对动效范围和玩家实际点击区域。
- 面板或控件持有自己的 Tween 或 Sequence。状态反转时从当前值接续，关闭、禁用或回池时停止并复位。暂停时仍需响应的动效使用非缩放时间。接入框架开关窗时遵守完成回调和清理契约。
- 有特殊表现、确定性时钟、平台兼容、性能预算或现有框架契约要求时，先分析本次约束，再选择适合的实现并注明原因。
