---
name: revolution-workflow
description: 根据自然语言为 Revolution Unity 与 RevGame 任务选用并联动技能，适用于没有点名技能、只描述现象或同时涉及业务实现、编辑器制作、技术美术、真机、性能、Fantasy、Gal、Android 离线压缩、RevPatch 逻辑补丁、RevAsset 或 Wiki 的需求。
---

# Revolution 技能联动

## 原生资源目录 V2 与手动检查

原生 PC/Android 启动只恢复本机，禁止自动查询版本或下载。玩家在空闲大厅手动检查、确认才传输。Core 始终内置且能兼容覆盖，Lite 只补已安装组。 先读[核心覆盖、启动顺序与回退](../revolution-revpatch/references/catalog-v2.md)。安装范围和可更新范围分别判断。不能把可替换的美术表现当成扩展代码白名单的理由。

## 最高执行规范

**新业务默认原生 C#。性能敏感路径一律禁止接入 RevPatch。** 仅考虑频繁改动、低频触发、无副作用且已在项目清单登记的规则。先查调用上界和状态提交点，未列或不确定时保留原生。涉及补丁时读 [RevPatch](../revolution-revpatch/SKILL.md)。

**按任务范围取证和交付。** 已知工程、模块或文件时直接定位，只沿本次改动的依赖和实际报错扩大范围。日常开发不默认扫描全仓、拉取历史资源、重跑无关任务或等待无关流水线。用户明确委托的审计、项目规定的编译与发布门禁、确有依赖的完整性校验仍按要求执行。

**自动化断言和回归默认走 GitHub Actions，只有用户本轮明确要求才本地执行。** 下表的实测入口用于已委托的测试，单次委托未指定次数时执行一轮。继续设计用例和交付测试接口，推荐把可重复测试接入项目流水线。 [框架最高开发规范](../revolution-framework/SKILL.md#最高开发规范)

**本地项目优先。** 已有目标工程时直接核对本地调用。需要先例时按症状选一条[本地项目实践](../revolution-framework/references/revgame-practice-map.md#按问题选一条实践)。案例附的 Wiki 和 GitHub 链接供按需追溯。只有要确认远端事实、用户要求或本地资料存在缺口时再联网。

遇到 `RevBurstReserve`、反馈环读写差、空间桶复用或 HUD 标签缓存，先读[无尽反馈诊断](../revolution-performance/references/frame-budget.md#无尽战斗反馈快照)，保留正式时序和原显示限额。

涉及下一固定步准备、成本分位和草稿采用率时，查[固定步与成本反馈](../revolution-performance/references/frame-scheduling.md#下一固定步与成本反馈)。

## 按任务分级

按风险选择阅读范围，不必单独写分级报告。先确定用例、通过条件和清理方式。分级只减少无关准备工作，项目要求的源码核对、中文注释、用例与 GM、最终编译、静态检查、实包、证据、Wiki 和交付门禁始终按实际改动和授权执行。

| 级别 | 判断依据 | 工作范围 |
| --- | --- | --- |
| L0 查询 | 只读定位、解释、评估 | 查目标符号与证据，说明边界。转入修改时重新分级 |
| L1 局部修改 | 单一职责内的小修复、文案或参数调整 | 核对写入点、消费者和相关失败边界。复用能验证结果和清理的接口 |
| L2 标准功能 | 新页面、玩法、服务或跨模块改动 | 跟踪入口到最终状态，覆盖拒绝、取消、重入和资源回收，补齐缺失的测试接口与 GM |
| L3 复杂攻坚 | 架构、关键性能或高风险兼容性改动 | 核对跨模块约束、恢复方案和可比证据，按攻坚要求沉淀 Wiki |

触及存档、网络协议、资源兼容、战斗结算等关键语义至少按 L2，涉及迁移、不可逆写入或全局影响按 L3。发现新依赖时立即扩大范围。改动行数不决定风险。

### 只读当前需要的资料

1. 先确认目标工程约定和本轮授权。同一会话可复用已读且未变的规范、索引和能力签名。切换项目、分支、版本或文件有更新时重查受影响部分。业务状态、工作树和本次验收结果重新取证。
2. 只选当前主技能。已知文件从本地真实入口查起，按命中职责读取专题。多阶段任务进入下一阶段再加载，已确认的入口无需沿交叉引用反复读取。
3. 实现以目标工作区为准，缺少样本时依次查本机对应框架源码、已安装插件，再按需查官方仓库。核实远端版本、用户要求联网或本地资料不足时直接查对应来源。项目根约定管交付，框架管公共契约，专项技能管操作细节。

### 按目标选择主技能

从用户要达成的结果和目标工程入手。先读目标的项目约定，确认已安装的框架、可选扩展、真实入口、平台及授权。用户点名合适的技能时优先用它，用户排除的技能或动作按要求跳过。

用下表选择负责当前工作的一个主技能。需要制作、验收或写复盘时，再打开对应技能和它需要的参考。若一句需求自然包含多个工作阶段，沿编写、装配、实际验证和交付的顺序衔接。新事实改变问题归属时再切换。已有职责清楚的任务可以直接打开相应技能。

| 用户想做的事 | 对应技能与下阶段 |
| --- | --- |
| RevPatch 逻辑热更新、规则编译、补丁发布、预览与回滚 | 读 [RevPatch](../revolution-revpatch/SKILL.md)，核对方法编号、调用场景和项目允许清单。核心或已装资源更新另读 [V2 目录](../revolution-revpatch/references/catalog-v2.md) |
| 加玩法、UI、场景交接、存档、服务和运行时数据 | 按 [框架最高开发规范](../revolution-framework/SKILL.md#最高开发规范) 先列用例，实施时交付测试接口及调用这些接口的 GM 指令。Unity 制作用编辑器技能，用户委托本地玩家路径验收时用 AI 自动化技能 |
| 摆场景、绑组件、改 Prefab、导表、编译或打包 | 用 [Unity 编辑器](../revolution-unity-editor/SKILL.md) 和 RevCLI。原生 AB 的资源归属配合框架分包专题。进入 Play 后按项目的测试通道 |
| 效果穿帮、做 Shader、处理材质、贴图、图集或粉屏 | 先读 [技术美术](../revolution-ta/SKILL.md)。实际导入或构建用编辑器技能，涉及慢帧再加载性能技能 |
| 画质和特效分档、设备推荐、震屏、热保护和帧率解耦 | 用 [画面与特效](../revolution-visual-settings/SKILL.md) 区分选择、实际预算与交帧。实测再读性能技能 |
| 单核时间片、动态预算、跨帧试算、到期补算或大批预热 | 读[主线程调度](../revolution-performance/references/frame-scheduling.md#自适应开窗与同帧派发)。先核对版本、申报和正式提交点。查等待与超支再读[派发记录](../revolution-performance/references/frame-budget.md#区分申报与实际交付)，涉及设备上限再查热保护 |
| 低端机卡顿、掉帧、显存、GC、启动或逐帧开销 | 用 [性能优化](../revolution-performance/SKILL.md) 定义固定负载和指标。真实业务采样配合自动化，安卓 App 真机连接另读安卓技能 |
| 保持画质并优化密集战斗、动态网格或背景提交 | 先用 [性能优化](../revolution-performance/references/incremental-rendering.md) 区分提交与绘制成本。技术美术核对贴图、透明顺序和同时间点的渲染，自动化验证画面、实际路径、上传量和清理 |
| 安卓手机跑 APK、ADB 身份、授权或 runtimeEndpoint | 先用 [安卓真机测试](../revolution-android-testing/SKILL.md) 核对设备、包和连接，再用业务自动化及性能技能。只制作 APK 时走项目出包或编辑器技能 |
| 从零设计角色展示、入场演出、待机或按参考复刻 | 用 [技术美术](../revolution-ta/SKILL.md) 写分镜和制作方案，再用场景模板、真实 GM 与同时间点抓帧验收 |
| 用纯代码写演出、配置镜头或热换演员 | 用 [ShowTime](../revolution-showtime/SKILL.md) 接蓝图、会话与阶段控制。进 Play 核对正式入口、样本、声音和回收 |
| 用户明确委托进 Play 验功能、复现缺陷、实测截图或跨步骤验收 | 用 [AI 自动化](../revolution-ai-automation/SKILL.md) 确认入口、断言和清理。功能验收抓取关键真实画面，交付时在对话展示截图、改动和结果 |
| 离线规则回归、GitHub Actions、发布检查或插件分发 | RevGame 查项目 `revgame-development/references/github-actions.md`，框架用 [CI 和回归参考](../revolution-framework/references/github-actions-and-regression.md) 找同一提交的失败阶段和可执行入口，项目配置优先 |
| 维护已存在的 RevCLI GM scenario、循环预热与采样 | 用 [旧场景测试](../revolution-automation-tester/SKILL.md) 理解现有计划。跨 UI、独立 Player 的业务计划走 AI 自动化，RevGame 的 Play 一律用 RevMCP |
| 写视觉小说、Gal 节点、主题或会话接入 | 用 [Gal](../revolution-gal/SKILL.md)，需要编辑和流程回归时分别转编辑器和 AI 自动化。若需求只涉及既有 StoryBook，沿项目现有剧情入口 |
| 接入 Fantasy 协议、服务器、Scene、Session 或 FTask | 用 [Fantasy](../fantasy-net/SKILL.md)。宿主确实启用 Revolution 联动时再读框架接入和实际自动化专题 |
| APK 包体优化、安装后不下载资源、`offline_android`、LZMA 转 LZ4、首包缓存 | 先读 [Android 完整离线压缩](../revolution-offline-bundle/SKILL.md)。内置 RevAB 保留原件，发行副本另验。涉及真机时接 Android 技能，业务验收走项目约定 |
| 调整已用的 RevAsset 后端，或明确评估它 | 用 [RevAsset](../revolution-revasset/SKILL.md) 确认扩展、目录、发布和退回的契约。普通 AB 沿原生 AB 链 |
| 发布攻坚、技术方案、测试复盘或维护 Wiki 目录 | 用 [Wiki](../revolution-wiki/SKILL.md) 沿项目目录写给读者。先拿对应技能产出的实际证据，按本轮授权发布 |

在 RevGame 工程内先确认根 AGENTS.md 和 `.codex/skills/revgame-development/SKILL.md`。CI、编辑器渠道、原工程本机目标 AB 及同版推送按该项目入口执行，云端接续补齐缺版平台。

同名技能优先读取目标项目已维护的副本。相对链接所在技能未随安装提供时，从 Codex 可用技能里按名称查找，或在实际已安装的同版本源码中找入口。技能指引影响做法，进入 Play、发布、推送、下载安装等动作仍按用户原有授权和工程规则。
