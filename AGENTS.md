# AGENTS.md · RevGame（围棋大作战）

RevGame 用真实业务验证 Revolution 框架。Unity 工程为 `RevGame_Client/UnityProject/RevGame.Unity`。业务使用框架公开门面，异步用 `RevTask`，资源用逻辑路径。`Assets/Revolution` 是导出快照，框架修改回 Revolution 源仓库。

## 开工先分清手动更新与本机启动

**PC 和 Android 的版本检查只由玩家手动发起。** 初始化不连 GitHub、不自动查版本、不强制更新。先加载本机可用版，进入可操作大厅才确认普通试运行。设置中的检查、看明细和确认下载分开，普通更新重启生效。Lite 可选玩法仍在需要时单独准备，不能借玩法下载悄悄切换版本。

V2 允许 Full 和 Lite 覆盖正式 Loading、大厅、第一章、公共图集等核心 AB。原生首装先开内置 Loading，再准备同版分包与更新服务。本机已有版本记录才需要在资源初始化前恢复，启动和打开设置均禁止自动查远端。保留首个失败的阶段、类型与原因。最小启动保障、代码能力和信任材料随客户端。资源可换不放开任何业务代码。参考[资源目录 V2](.codex/skills/revolution-revpatch/references/catalog-v2.md)和[项目交付清单](.codex/skills/revgame-development/references/resource-groups.md)。

## 每次开工先判定逻辑能否热更新

**性能敏感代码绝对禁止热更新。未列默认原生 C#。** 先查真实触发点、上游最坏调用频次、状态归属和失败回退。只有开发中频繁调整、运行时低频触发、无副作用、命中指定 ID 与调用方法的业务决策才允许 RevPatch。模板命中、低耗时、零分配、仅测试或改成间接调用都不例外。改业务代码或流程前看[项目范围](.codex/skills/revgame-development/references/revpatch.md)、[RevPatch 开发技能](.codex/skills/revolution-revpatch/SKILL.md)和[机器白名单](tools/RevPolicy/revpatch_allowlist.json)。

- 当前仅五项。选关推荐 `Menu.Recommend`、章末奖励劣势判定 `Campaign.Outnumbered`、已解锁眼位石筛选 `Campaign.OfferEyeStone`、新局三牌排列 `Endless.OpeningOrder`、章前对白筛选 `Story.ChapterIntro`。不开放整个模块，业务准入、数值计算与真正的状态写入仍归原生宿主。
- 逐帧、固定步、战斗循环、经验、伤害、计分、刷怪、技能、AI、逐实体、布局、动画、特效、网格、渲染、热缓存、网络和帧同步不可接入。存档、经济发放、协议、权限与签名不得交给补丁。接口、调用点或用途变化先重新评审，未经明确授权不得扩围。
- 只改 `Assets/GameScripts/Core/Patches/GameRules.cs` 中已登记方法体才可能单独发逻辑补丁。禁止手改生成桥和扩展快照。使用 `py -3.13 -B tools/RevPolicy/check.py --revpatch-only` 核对全体入口，连同常规工作区和暂存检查执行。回复说清本次是否需要新客户端、能更新的范围和实际验证边界。

## 新增玩法或资源先判定首包归属

**即使需求只说加玩法、换图、补配音或改入口，也要先判断资源交付范围。** 涉及正式资源、AB、图集、预制体、场景、动态引用、预加载或玩法入口时，改动前先读[分包下载规范](.codex/skills/revgame-development/references/resource-groups.md)。先列清首次使用者、最早读取时机、共享依赖、预期物理 AB、Lite 归属和下载完成前的拦截位置，再动资源。纯设计稿按美术审批流程处理，正式接入时执行本节。

- **Lite 从最小可玩范围出发。** 启动、大厅、基础公共资源、第一章和确需离线读取的共享依赖内置。其余玩法专属内容优先按需交付，含入口面板背后的图集、角色、场景表现、音频和数据。可选组间共享同一物理包。Full 全量内置，断网可启动并玩本地内容。WebGL 沿用 Pages。
- **每个新 AB 都要明确判定。** 先按 `tools/UnityCI/resource_ownership.json` 登记，再对照 `tools/UnityCI/resource_groups.py` 的 `catalog()` 和 `audit()`。用 `python tools/RevPolicy/check.py --ownership` 核对资源和平台依赖链。未匹配的包及核心传递依赖会进入首包。核对实际清单中的 `groups` 和引用链，发现专属内容被公共引用带回时先拆引用。新增组同步下载页、全部入口、校验和回归；旧版兼容或需升级客户端要有明确结论。
- **交付说明列出本机目标、变更包名、所属组、首包与按需字节变化及验证边界。** 首包增加须解释哪条启动或共用依赖必须保留。只在可选组准备成功后加载或提交玩法状态，战斗阶段禁止下载。发布由现有流水线维护 `game-assets`，遵循下方本机验收和推送规则。

## 最高交付规范

**自动化断言和回归默认由 GitHub Actions 执行。** 现有远征、围棋和决斗等回归由项目流水线接续。只有用户本轮明确要求时，才在本地运行所委托的断言和回归，次数未指定时跑一轮。用例、测试接口和 GM 仍随功能交付，推荐将可重复执行的测试接入流水线。编辑器导入、脚本编译、RevPolicy 和目标平台 AB 校验按现有规则执行。 [远征断言和流水线路由](.codex/skills/revgame-development/references/github-actions.md)

**本轮验收通过并推送成功即结束。** 完成本轮约定的验收和仓库检查后，确认推送成功即可交付并结束任务。云端 AB 构建、校验和回写由 GitHub Actions 后台接续，跟进云端状态、同步回写提交或使用云端包复验仅在本轮明确委托时执行。

**游戏出包由用户在 GitHub Actions 手动启动。** 编辑器导入、脚本编译和 Play 属于开发验收。本地生成游戏测试包或正式包，以及代用户触发游戏出包流水线，仅在用户本轮明确委托对应动作时执行。推送触发的常规 CI 检查照常运行。

**资源改动先在原工程打本机目标平台的 AB。** 本机编辑、验收和构建使用原始 RevGame Unity 工程。编辑、构建及进出 Play 用项目 RevCLI `--mode live`，Play 业务验收用项目 RevMCP。按本轮要验收的目标平台构建，未指定时沿用当前 Unity 构建目标。目标为 PC 时可用 Windows Editor 验收真包。禁止为打 AB 另开 Unity 工程、复制工程或创建临时 Git 检出。

**AB 交付默认只验本机目标平台。** 读出待提交资源的版本后构建，核对该平台的包内容、构建清单、资源映射、SHA-256 和配套 `.meta`。本轮需要真包运行时，在同一目标平台验证本次改动。确有明确委托时才增加其他平台的人工验收。

**本机验收通过即可随同版源码推送。** 将本次源码、源资源与本机所打平台的发布产物一起提交并推送到 `main`，保留其他本地工作。平台发布目录为 `Assets/StreamingAssets/{PC,Android,WebGL}`。

**Android 出包自动执行完整离线压缩。** 处理首包体积、APK 瘦身、`--offline`、LZMA 转 LZ4 和启动缓存时，先读 [项目离线压缩专题](.codex/skills/revgame-development/references/offline-android.md) 和 [Revolution 技能](.codex/skills/revolution-offline-bundle/SKILL.md)。无需选择压缩开关，出包仍按本轮授权。保留同版原始 AB 与加载页依赖，交付副本不得回写 StreamingAssets。分别核对源文件、还原内容、实际签名 APK 和真机缓存，资源目录大小不能当作 APK 大小。

**云端只补缺少同版产物的平台。** GitHub Actions 的「RevGame 自动补齐三端资源包」按 `GameRes`、`GameShader` 及其目录 `.meta` 的版本复核入库包，复用验过的本机产物。其他平台缺包、损坏或落后时，从同一源码提交补齐，自动合验后由机器人回写本轮云端构建的产物。 [GameCI 交付流程](.codex/skills/revgame-development/references/gameci-build-delivery.md#gameres-推送后自动补齐三端-ab)

## UI 素材默认风格与交付

生成、补画或替换 UI 素材时，默认以 `RevGame_Client/美术/6.3astra生成素材/矢量作图/03_PNG素材` 和同级 `02_矢量源稿` 为美术基准。默认使用 [revgame-ui-art](.codex/skills/revgame-ui-art/SKILL.md) 和随包参考册，先比对同类控件，再用矢量绘制青绿与奶油白、圆角单描边、短高光和轻下沿。按用户指定路径交付可编辑 SVG、烘焙透明 PNG 和设计稿，未指定路径时归入该矢量作图目录的对应模块。用户另指定风格、格式或路径时以本轮要求为准。默认先展示可编辑整页设计稿及 PNG 预览，等待用户拍板后再拆分并烘焙正式素材。用户明确免审或已经确认指定稿时直接制作，替换正式资源按本轮授权。

## 项目开发约定

- 编写和修改 Unity 源码时，在原始 RevGame Git 工作区操作。需要英文路径时使用指向原工程的既有目录联接。
- Codex 在 RevGame 直接使用已有的 `main` 分支进行本仓库任务。不要为任务新建 Git 分支。
- 根据用户要达成的结果自动选择本轮技能。涉及多个阶段时按 [技能联动表](.codex/skills/revolution-workflow/SKILL.md) 读取适用入口。用户点名、排除和授权按本轮要求处理。
- 每个需求开工前先确定验收用例、通过条件和清理方式。可执行需求交付测试接口及调用这些接口的 GM 指令，供用户通过 GM 面板、AI 通过项目 RevMCP 调用同名指令。交付完整命令名、参数和示例。明确委托本地测试时，按实际注册、业务结果和清理验收。 [框架 Skill 最高开发规范](.codex/skills/revolution-framework/SKILL.md#最高开发规范)
- 开工先用 [代码搜索库](.codex/skills/revgame-development/references/code-knowledge.md) 定位模块所有者、符号与注册入口，再查相关源码和实际能力。按 [项目 Skill](.codex/skills/revgame-development/SKILL.md) 选专题，保留已有工作区及暂存改动。
- 改动前查 [项目规范知识库](.codex/skills/revgame-development/references/policy-knowledge.md)。其中汇总脚本选址、生成文件来源、编辑器代码、资源、性能和交付门禁的正式入口。
- 新增场景、页面命令和启动依赖优先沿用 [业务自动交付契约](.codex/skills/revolution-framework/references/automatic-delivery.md)。项目提供实际玩法许可、首屏、提交点、快照和恢复策略。第一章交接与存档回归可复用 [真实 AB 交付计划](tools/automation/first-chapter-delivery.json)。
- 新增或修改手写代码时，按 [新手注释守则](.codex/skills/revgame-development/references/code-and-comments.md) 在类型和接口、字段和属性、方法和回调旁逐项写中文注释。关键实现写清原因、顺序、边界和收尾。简单行为一句话，复杂契约分段说明。交付前核对实际 diff 和新文件，方法体有改动时也检查声明注释。
- 类、方法、属性和 `if` / `else if` / `else` 的大括号各占一行，方法参数与左括号同一行。移动 Unity 资产保留原 `.meta` 和 GUID。
- 新增或调整 UI 动画优先使用项目已有的 DOTween。动画由对应面板或控件持有和回收，快速切换时从当前状态接续，离场或回池时停止并复位。涉及特殊表现、时钟、目标平台或框架生命周期要求时，按本轮实际需求分析并选择方案。 [UI 动画约定](.codex/skills/revgame-development/SKILL.md#ui-动画约定)
- 修改 Shader、材质、纹理和渲染特效时读 [Revolution-TA](.codex/skills/revolution-ta/SKILL.md)。Shader 位于 `Assets/GameShader`，材质位于 `Assets/GameRes/Material/<模块>`。按实际管线、纹理用途与目标 AB 验证画面和资源归属。
- 编写、修改或审查战斗、逐帧更新、密集 UI/特效及其它性能敏感代码时，核对 CPU 逻辑与提交、GPU、内存与 GC、缓存失效与所有权。有本轮实测委托时，按相同负载验证受影响的规则、画面与收益。 [性能 Skill](.codex/skills/revolution-performance/SKILL.md) · [RevGame 新手指南](RevGame_Client/文档/战斗性能优化规则/RevGame性能优化实践_新手指南.html)
- 画质、特效分档和设备保护先读 [画面设置技能](.codex/skills/revolution-visual-settings/SKILL.md)。只保存玩家选择，保护上限只影响生效值，帧率请求独立管理。
- 两个 Wiki 永久停用过曝光的无尽旧版声音设置动图及其衍生画面。按 [Wiki 最高宪法](.codex/skills/revolution-wiki/SKILL.md#最高宪法) 只处理本次内容。已获授权时写完直接提交推送，不扫描全库或历史资源，不补拉无关媒体。
- 攻坚和高技术含量任务交付时，新建或实质更新 [RevGame Wiki](https://github.com/Yokino337088/RevGame/wiki) 的对应案例。使用 [Revolution Wiki Skill](https://github.com/Yokino337088/Revolution/blob/main/Skills/revolution-wiki/SKILL.md)，写清问题、定位过程、取舍、实测和边界，按任务已有授权发布。
- 导入前先在 AssetDatabase 核对已有资产、逻辑路径和包归属，只补项目缺少的资源。相同内容复用一份正式资产，打包时同一目标平台只归一个 AB，在用 Sprite 只归一个 Sprite Atlas V2。跨包通过依赖复用，发布前核对实际依赖、清单和包体。见 [Unity 与资源迭代](.codex/skills/revgame-development/references/unity-and-assets.md)。
- 最后一次影响 Unity 编译的改动后，在目标在线编辑器确认编辑态，依次刷新导入、`editor.recompile`、`editor wait`、`editor.compilation`。确认 `requestId` 对应、`finished=true`、无 Error 后再进 Play 或交付。用户对局先交接，验收后改脚本须重跑。
- 改代码或资产运行 `python tools/RevPolicy/check.py`，提交前用 `--staged`。本轮明确委托的本地业务验收走正常入口，核对实际状态、错误和清理。资产变更做项目资源预检与本轮约定的实际验证。需要新版 AB 冷启动时，默认核对本机目标平台的实包确实包含本次改动。
- PR 使用目标分支的 RevPolicy 规则。业务编辑器代码、运行时代码、Shader 分别放入 `Assets/Editor`、`Assets/GameScripts`、`Assets/GameShader`。原生决斗库按已登记平台路径导入，`StreamingAssets` 按各自平台的构建清单发布。未经主分支纳入基线的外部插件、Unity 包及包来源不得随 PR 引入。
- 用户明确委托本地业务自动化时，默认在原工程的 Unity Editor Play 执行。用户本轮明确委托本机出包时走 RevCLI，新测试包输出到仓库根目录 `打包测试(不入库)/` 下的任务子目录。
- 用户手动出包时按平台和包型选择 [GitHub GameCI 出包流程](.codex/skills/revgame-development/references/gameci-build-delivery.md)。从包含目标平台同版已验 AB 的提交出包。交接写明出包源码和目标 AB 来源。使用云端回写的 AB 时，注明对应 Actions 和回写提交。包体交付按流程核对提交、Build ID、包内资源摘要和下载产物。WebGL 网页发布走现有发布流程。目标为 `main` 的 PR 仍须通过云端 `Unity 脚本编译`。
- 安卓普通远征以真实选关、手牌、战斗回合和 Boss 为主验收。低端机平均至少 45 FPS，整帧 P95 严格低于 40 ms，优先争取低于 35 ms。81 棋和其他固定压力用于容量、峰值和回归。
- Unity 编辑器操作必须使用项目 RevCLI，在线实例用 `--mode live`。场景、资源、导表、Shader、编译、编辑态设置、构建和进入/退出 Play 都走这条渠道。进入 Play 后的业务自动化必须使用项目 RevMCP。首次连接或域重载后执行 `rev_discover`，再用真实 `rev_call` 或带断言及 `finally` 清理的 `rev_run`。禁止 AI 自写 Python 脚本驱动 Play、直接发运行时工单或替代 RevMCP。项目已有 RevCLI、RevMCP、RevPolicy、字体和资源工具按各自正式入口运行。详见 [验收与证据细则](.codex/skills/revgame-development/references/project-acceptance.md)。
- `.codex/skills` 和项目协作说明入库。确需另存的机器证据留 `.codex/work`，禁止 ZIP 与 Profiler 原始录制。Unity 缓存、生成工程文件、外部 AB 和安装包按 `.gitignore` 排除。
- 自动化默认在对话汇报。功能涉及进游戏验收时截取关键真实画面，交付回复直接展示截图，写明改动和图中对应的实测结果。需要保留的截图放 `.codex/work`。计划和响应优先走内存，确需临时工单时放系统临时目录或项目忽略目录，消费后立即永久删除。`RevGame_Client/UnityProject/Revolution.RevMCP/results/` 禁止运行输出。
- 用户明确要求才生成自动化测试报告。用 `reportDirectory` 写入用户指定的项目文档路径。只要求出报告时设 `report: true`，优先沿用 `RevGame_Client/文档/AI自动化测试报告/`。正式报告只保留 HTML 和必要截图/GIF。
