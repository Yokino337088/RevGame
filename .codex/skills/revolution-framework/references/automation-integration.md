# Revolution 开发与自动化验证闭环

## 1. 先识别实际能力，不猜桥接

先区分真实执行入口和协议适配：

- `RevGM`：运行期同步命令注册/执行后端，由项目实现真实动作与查询。
- `Revolution.RevCLI`：Editor CLI/文件工单，覆盖场景/对象/组件/资产/设置/构建/测试及旧 GM scenario。
- `RevRuntimeAutomation`：开发态真实业务注册表，Editor 与独立开发版 Player 共用 UI、状态、日志和截图；Player 显式开启本机 HTTP。
- `Revolution.RevMCP`：外部 Python stdio MCP，统一 Editor/game/gm/cli 的发现、调用、断言、清理和 image 证据。Unity 内入口是 RevMCP 控制台。
- 第三方 Unity MCP：可选补充连接，调用前核对目标工程，不能从包已安装推断已连接。

工程内已安装 Automation 时优先复用，不再要求项目重复建一套 GM 文件桥。未安装时发现并明确缺项；框架、CLI、项目业务命令需版本兼容。通用工具不自动提供游戏业务。

## 2. 开发前先写验收契约

每个需求开工前就列验收用例和通过条件。按本次改动选择主流程、拒绝或失败、取消、退出和重入。为每条可执行用例标明哪些准备或动作由 GM 调用，哪些结果由只读接口、实际界面或设备证据验证。先找同职责的注册入口，现有入口能覆盖就沿用。

| 用例 | 前置条件 | 真实动作与测试入口 | 结果断言 | 失败与清理 |
|---|---|---|---|---|
| 落子 | 隔离对局进入准备阶段，手牌和落点可控 | GM 准备对局，点棋盘或通过 GM 调用玩家共用的落子服务 | 查询占格、扣牌和额度变化 | 验证非法落点后手牌和额度仍为原值，结束隔离对局 |

测试接口和 GM 指令随本次需求交付。接口复用玩家共用的 Service、Logic 或流程入口。指令处理函数调用对应接口。UI 用例走实际输入，GM 可负责准备、查询和复位。

1. **准备。** 安全造局或选择已有测试数据，隔离进度、存档和外部依赖。
2. **注册指令。** 在项目登记 GM 的位置调用 `RevGM.Register` 或现有的等价封装，为缺少的动作、查询或复位提供指令。用 `RevGMArg` 声明参数，处理函数从 `RevGMArgs` 取值，核对前置条件，调用测试接口，回传结果或明确的拒绝原因。命令登记后能在项目 GM 面板或控制台中供用户调用，也能供 AI 从 RevMCP 的 `gm` 注册表查找。
3. **观察。** 用只读查询暴露可断言的业务状态。异步命令先回执接单，终态由查询报告。需要结构化字段或轮询时用 `RevRuntimeAutomation.Register` 登记实际 Schema 和 `readOnly`。
4. **验证与清理。** 为各用例写明状态变化和失败后的原值。安排幂等复位，在测试中途失败时也能归还本次对象、监听、计时器和资源。

注册限定 `UNITY_EDITOR || DEVELOPMENT_BUILD` 或项目明确授权的测试环境。由对应的模块或域负责成对注册与注销。针对纯文档、Skill 等交付物，直接验证内容、引用和分发结果。

RevGame 的 `CampaignRoundReadiness` 是实际查询接口。`RevGame/章回就绪` 的 GM 处理函数调用它。用户可在 Unity Play 的「Revolution.Tools → GM 指令面板」输入 `RevGame/章回就绪 1 1`。AI 先通过 RevMCP 的 `rev_discover` 发现同名指令，再按注册参数调用。隔离测试调用 `RevGame/跳转章回` 收到 `accepted` 后，还可轮询共用该查询的结构化动作 `campaign.round.ready`，确认目标章回已经就绪。 [GM 注册与查询接口](https://github.com/Yokino337088/RevGame/blob/47e3035ebbfafda93c869f652065f454943b144f/RevGame_Client/UnityProject/RevGame.Unity/Assets/GameScripts/Bootstrap/Diagnostics/GameGmCommands.CampaignTesting.cs) · [结构化查询](https://github.com/Yokino337088/RevGame/blob/47e3035ebbfafda93c869f652065f454943b144f/RevGame_Client/UnityProject/RevGame.Unity/Assets/GameScripts/Bootstrap/Diagnostics/StoryAutomationCommands.cs)

## 3. CI 执行与本地受委托测试

自动化断言和回归默认由 GitHub Actions 执行。交付期继续维护测试入口与用例。以下本地执行步骤仅在用户本轮明确委托时采用。 [框架最高开发规范](../SKILL.md#最高开发规范)

跨 Editor/游戏/UI/Player 的一句话任务优先加载 `revolution-ai-automation`，用 RevMCP rev_discover/rev_run 做真实验证。GM 多轮/性能 scenario 可继续用 `revolution-automation-tester`。未安装新版时先明确缺项，不把旧桥当成新能力。

1. 定位目标 Unity 工程、`Revolution.RevCLI/rev.py`、`commands.json` 和真实启动场景。始终显式传 `--project`，不能默认测框架 Demo。
2. 查询 `doctor`、`editor status`，记录原始Play/场景状态；编译中有界等待，未保存场景不得擅自覆盖，不另开占用工程。
3. Editor 游戏回归用未暂停图形 Play、`--mode live`；已有工程的资产操作也走live，不另启batch Unity。独立开发版 Player 用 runtime endpoint。资产变更退出Play后做，等待导表/编译完成再开Play。
4. 用 `rev_discover` 查询目标实例的 `gm` 和 `game` 注册表，核对指令和参数。确认用户的 GM 入口能找到并执行同名指令，交付完整命令名、用途、参数、前置条件、返回语义和调用示例。
5. 用 `rev_call` 按完整名称调用指令，或用 `rev_run` 把前置、真实动作、状态断言和 `finally` 清理连起来。维护已有 GM 循环时沿项目的 `scenario validate` 和 `scenario run`。
6. 回合间使用 `cleanup`，全场用 `teardown`。`setup`只执行一次，重复测试不能复用已被消耗的数据。
7. 同一实例串行执行；RevMCP 可调用运行时日志、UGUI 与截图。旧 scenario 执行期间不能并发停止Play或改场景。
8. 按原始状态和安全清理契约收尾，保留失败证据，禁止自动无限重试或降低断言门槛。

## 4. 场景格式和验证要求

三个格式按当前源码区分：RevMCP plan 为 name/steps/finally，步骤 target/action/arguments，可 expect/until/$ref；Automation pipeline 用 action/payload；旧 GM scenario 才是下列格式。不要混用字段。教程见 `Revolution.Document/自动化工具/RevMCP使用说明.md`。

旧 scenario 顶层为 `name/repeat/warmup/setup/steps/cleanup/teardown/stopOnFailure/failOnUnityError/thresholds`，步骤仅 `gm/wait/until/assert`。

- `until/assert.expected` 比较GM Message精确字符串，不支持包含/表达式。
- 等业务就绪用带正数超时的`until`，不靠固定等待猜资源装配时间。
- `failOnUnityError=true`；无明确性能需求则阈值为0（关闭），不能把关闭阈值说成性能达标。
- Python参数数组或UTF-8 JSON传中文，避开PowerShell编码和引号问题。
- 最终检查CLI response.success、场景data.success、completed=requested、failedIterations=0、unityErrors=0、errors为空、未取消。
- 从本次结构化响应核对终态、轮次和首个错误。需要逐轮文件时在同一次执行显式请求导出，工具随后删除临时工单和采样文件。
- Busy/重载/超时先检查当前作业与已发生的副作用，再决定是否重跑；测试自己的故障与玩法故障分别归因。

## 5. 交付与证据分级

功能需要进游戏进行自动化验收时，在关键结果稳定后截取本次运行画面。交付回复直接展示图片，逐张说明对应的场景和实测结论，并写清本次实现与实际断言。 [自动化验收证据](../../revolution-ai-automation/SKILL.md#正式业务测试的报告与证据)

分别报告：编译、纯C#断言、Automation Play、真实AB加载、MCP视觉、真机性能。一个级别通过不能替代另一个。

至少报告覆盖用例、轮数、错误、报告/作业路径、首次失败根因与修复、清理结果、未验证项及改动范围。不凭历史断言数字宣布本次通过，不把Editor帧间隔等同真机CPU/GPU耗时。

测试缺入口时，在用户要求测试/开发功能且允许编辑的范围内补最小项目侧GM/Check；涉及生产数据、破坏性操作或未获授权的框架改动须确认。受环境阻塞时如实报告，而不是只生成JSON就宣称完成。

## 6. 一句话任务分工

- “写Boss激光并测试”：本Skill指导状态/算法/数值表/事件/资源实现，测试Skill负责Play编排与证据。
- “验证面板反复开关”：检测真实打开/刷新/关闭入口，断言订阅/计时器与池的回收，MCP补画面。
- “更新参数并回归”：Automation导表→等待编译→真实业务回归；按需验证AB而不只测编辑器直读。

安装方式：工具可由 `automation` 生成分支独立获取；技能由 `skill` 生成分支分发。修改源文件在main对应目录完成，不直接编辑生成分支。安装CLI不等于安装Unity桥接。


## 真实工程闭环补充

按 [真实工程闭环补充](revgame-ai-workflow.md) 读取RevGame同类实现，核对版本、所有者、失败路径与已执行证据；不得把历史样本结果当当前项目通过。
