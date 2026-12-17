# RevGame 专项约定

## 选关与断线验收

在空闲开发态大厅精确发现后通过 RevMCP 执行[选关租约计划](../../../../tools/automation/menu-recovery.json)。快照的 ready 包含当前代次面板交付，核对实际六张卡片、材质、退出与新增异常。先验冷启动，再对照立即返回、错误断言和取消。断线时重新发现，检查 menuLease 与 menuOpenCount。只释放自己持有的页面，禁止按旧状态重发打开。项目 GM `RevGame/限时选关 30` 返回编号，`RevGame/释放选关 <编号>` 提前收尾。

在途工单跨域验证需要用户委托，退出 Play 后用 RevCLI `--mode live --timeout 540 --confirm call game.recovery.reload --detach` 主动触发一次重编。用 `job <ID>` 观察 Running，`job <ID> --wait` 只领原请求。核对同一 session、不同 domainId、同一请求 ID、成功终态及回执清理。具体做法见[断线取证](../../revolution-ai-automation/references/practice-proof.md)。

## 同负载测菜单往返

从同一原工程空闲大厅开始。主计划依次查 Home、GM 打开选关、等就绪并验六卡及背景、状态 GM、再次确认、GM 返回、等首页就绪、finally 独立复核。不要用复用代替这八个独立观察与操作。每组预热后至少一百份计划，每份前另量一次相同的状态 GM。用 `timing: true` 核对计划内的 submitCount、pollCount 和 ackCount，首次发现、外层 GM 另计。线上必须走 HTTP 内存桥，按请求逐条确认。断开、取消、超时、重载和关域分别核实身份与收尾。复核 `game.lifetime.state` 中额外资源持有量，离场或显式模拟内存压力后应为零。

同一版本应区分编译后首次 Play 和重进。端到端计时和面板内部等待可重叠，不能直接相加。记录活动开关、分辨率、画面负载和帧时间，保留未达标轮。故障复验与性能采样分离。

## 交付前的自动检查

原工程相邻的 RevCLI 可用 `--project <工程> --mode live --timeout 420 editor verify-compilation` 执行下方编译步骤。成功仍核对请求号、会话和终态，失败保留原诊断，超时先确认工单。只读查询可用 `editor read editor.status scene.list editor.compilation`，旧编译结果不能替代新验收。

- 完成功能后，最后一次影响 Unity 编译的改动必须在目标在线编辑器主动完整重编译并验收，再进入 Play 或交付。先确认编辑态。用户正在运行的对局先交接。用 RevCLI 刷新导入并等待稳定，依次运行 `editor recompile`、`editor wait`、`editor compilation`。诊断的 `requestId` 必须对应重编回执的 `id`，同时满足 `finished=true`、`compiling=false`、`failed=false` 且无 Error。验收后再改脚本须重跑。
- 直接执行 `editor console --severity error --limit 50` 查 Unity Console，用 `--query` 按原文或源文件筛选。若 `editor wait` 返回非零，读取随附的同一编辑器会话诊断，再到 `editor compilation` 核对本次结果。根据文件、行列与错误信息修复任务范围内的问题，再重编并复测。

- 改代码或 Unity 资产后，在仓库根运行 `python tools/RevPolicy/check.py`，修正本次新增的违规。准备提交时用 `--staged` 检查实际暂存内容。Git hook 和 CI 使用同一个检查器。
- 材质、Shader、资产与 `.meta`、GUID、框架快照更新和部分 C# 规则可以自动检查。 PR 还会以 main 为基线检查脚本位置、原生库路径、各平台 AB 清单与文件摘要、新的外部插件和包来源。GitHub 日志中的 REV120 到 REV124 分别指向脚本、Shader、原生库、StreamingAssets 和第三方依赖。面板职责、中文注释质量、资源寿命与实际画面仍按本文件及当前专题验收。安装和诊断见 [Codex 插件与规范检查](../../../README.md)。
- 交付代码前，按 [新手注释守则](code-and-comments.md) 核对实际改动中的声明和方法内关键实现。补齐遗漏、过期和不准确的注释。自动检查器通过后仍需完成这一步。

## RevCLI 编辑器操作

- 用 `Revolution.RevCLI/rev.py --project <工程> --mode live` 完成编辑器查询、修改、AB、导表、编译、Console、构建和 Play 开关。通过 `commands --live` 检查已登记的真实编辑动作。
- 短命令可用现有 pipeline 合并。Unity 资产修改、构建和 Play 切换仍需串行。已有编辑器用 live，参数校验、资源依赖、编译错误和收尾都检查。

## RevMCP Play 业务验收

自动化断言和回归默认由 GitHub Actions 执行。以下 RevMCP 本地步骤适用于用户本轮明确委托的业务测试。 [项目最高交付规范](../../../../AGENTS.md#最高交付规范)

- Play 业务测试必须使用本项目 `RevGame_Client/UnityProject/Revolution.RevMCP` 或绑定到同一工程的 Revolution 插件。Player 端额外核对真实 `runtime.json` 对应的 Build ID 和设备。禁止自写 Python 操控 Play、直接连接运行时服务或用 RevCLI 的游戏调用替代业务验收。
- 先连接并执行真实 `rev_discover`；首次连接及编译/域重载后重新发现，再按运行期注册表通过 `rev_call` 调用完整GM名称。带断言与清理的测试计划使用 `rev_run`。
- 在对话中展示实际的 `rev_discover`、`rev_call`、`rev_run` 顺序、关键参数、目的与结果。官方 RevMCP 的 `run -` 可以接收内联计划。已有的规范检查、字体、构建与离线规则命令各自验证本身的职责。
- 连接成功不等于GM已注册或测试通过；编辑模式缺少运行期GM时如实说明。工具调用成功仍需核对业务断言与清理结果。

## 功能完整性与缺陷修复闭环

- 需求设计阶段明确每条用例的前置、真实操作、通过条件和清理方式。通过代码搜索库定位 `Bootstrap/Diagnostics` 的现有 GM 注册入口和 `Automation/Fixtures` 的隔离夹具。补齐用例所需的测试接口和调用接口的 GM 指令，并交付实际命令名、参数和示例。核对 GM 注册和调用方式。用户委托本地测试时，验证面板入口及项目 RevMCP 的同名指令。多步用例用 `finally` 回到安全状态。 [代码搜索库](code-knowledge.md) · [设计验收与交付 GM 指令](../../revolution-framework/references/automation-integration.md#2-开发前先写验收契约)
- 功能开发验收、找 Bug 与修后回归按 [缺陷闭环](../../revolution-ai-automation/references/defect-closure.md) 执行。由 Codex 等 Coding Agent 根据需求和当前源码列用例，覆盖相关主流程、拒绝、异步和退出重入。用实际业务状态、画面与清理判定各用例，标明受阻或未执行项。
- 普通业务回归先用 `game.snapshot` 或 GM `RevGame/状态快照` 同帧读取流程、隔离状态和本模式摘要，再按需查 `campaign.board`、`endless.state`、`pvp.state` 或真实 UI。按实际状态选择下一次输入并用只读查询断言变化。布局、动效或关键实测画面继续按截图规则取证。
- 发现偏差时从本次响应、活动日志和实际画面记录首轮实测，定位具体源码或资产的 `文件:行号`。写清触发条件、根因与修改建议。任务包含修复时落地证据支持的最小改动，完成目标编辑器重编译和项目检查后，原断言与相关回归默认由 CI 接续。已委托本地复测时，按原输入和本轮范围执行。已确认根因可复用报告和当前源码位置，按证据补足复现。
- 完整性审查和缺陷闭环在对话关联用例、预期与实测、代码位置、修复前后和清理结果。只有明确要求报告时才生成文件。业务修复在 RevGame，框架修复回 Revolution 源仓库，再同步所需导出。

## 自动化工单与报告

- 工具只在 Unity 工程的 `Library/RevolutionAutomation/jobs`、`activity`、`screenshots` 和 `detached-jobs` 暂存当前操作。收到结果后由消费者清理文件。实时活动窗口只在开启期间采集，读取即删。异常退出遗留可用 `storage.status` 检查，再用 `storage.prune` 预览与回收。

- 优先使用内联计划、内存回执和标准输入。确需临时工单时，保存在系统临时目录或 `.codex/work/`，最后一次读取后立即永久删除本次生成的文件。`RevGame_Client/UnityProject/Revolution.RevMCP/results/` 禁止写入运行产物。
- 自动化默认在对话汇报实测、断言、失败和清理结果。进游戏验收时，等主路径关键状态落屏后用 RevMCP 抓图，在交付回复直接展示本轮截图和对应结论。用户明确要求 HTML 报告时，指定路径用 `reportDirectory`，只要求报告时用 `report: true` 发现已有的 `RevGame_Client/文档/AI自动化测试报告/`。导出后核对 `evidencePath`。
- 文档目录只保留 HTML 与必要截图/GIF。禁止生成 ZIP，确需另存的采样数据放 `.codex/work/`。
- 2026-10-28用户更新：`.codex/skills/` 与项目协作说明需要入库；`.codex/work/` 原始测试证据、依赖缓存以及本机配置/凭据继续忽略，不提交。
- 2026-10-29用户更新：后续性能测试不导出 Profiler 录制数据（如 `.raw` / `.data` / 内存快照），不自动调用 `SaveProfile`；报告仅保留必要的性能摘要、结论与截图/GIF。

## Unity Play 与测试包交付

- 在原工程完成开发验收后，默认只验本机目标平台的 AB。需要真包运行时使用该目标的同版产物。验收通过后将本机 AB 与源码、源资源一起推送，GitHub Actions 接续补齐、校验和回写其他缺版平台。游戏测试包由用户在 GitHub Actions 手动生成。以下本机 Player 测试包步骤用于本轮明确委托的工作。Player 验收优先用覆盖本轮版本的现有包。 [最高交付规范](../../../../AGENTS.md#最高交付规范) · [AB 发布流程](gameci-build-delivery.md#gameres-推送后自动补齐三端-ab)
- 新测试包统一构建到仓库根目录 `打包测试(不入库)/<任务名>/`，按现有 `.gitignore` 排除。`.codex/work/` 用于必要的临时输入和机器证据，禁止用作测试包输出目录。
- 需要更新现有测试包时，先核对用户要验收的包及路径。适合增量交付时更新对应的 Player 程序集 DLL 和 AB。
- 先确认实际测试包、Unity版本及脚本后端。Mono 使用针对目标 Player 编译且配置兼容的业务 DLL（及必要依赖），不可直接拿含 UNITY_EDITOR 代码的编辑器程序集覆盖。替换前确认游戏已退出，备份本次覆盖文件；AB 同步必要依赖、映射和清单，验证编译结果、文件哈希及实际启动/相关业务。保留玩家本地配置、凭据和存档。
- IL2CPP 不能仅靠替换普通托管业务 DLL 更新已转为原生的代码；原生插件、后端、播放器设置或内置场景等变化也可能超出 DLL/AB 增量范围。确实无法增量交付时先说明具体原因，再确定处理方式，不默认整包重打。
