# RevGame 代码搜索库

查画面档位从 [画面与特效技能](../../revolution-visual-settings/SKILL.md) 入手。搜 ConfigureVisuals、PublishVisuals、ApplyManualQuality、OrdinaryProjectileCapacity、BindVisualSettings 和 GameFramePacing，区分界面、保存、有效预算与显示节奏。

先查需求涉及的状态所有者，再从真实入口追到实际写入和订阅者。下面的目录相对 Unity 的 `Assets/GameScripts`。准确的文件地址、符号行号和工具注册从当前工作区生成。

## 先判断补丁范围

查 `Core/Patches/GameRules.cs`、`GameRulesPatch.` 和 [RevPatch 准入表](revpatch.md)。只允许五个指定低频判定；对每个调用者再往上查输入频次与谁提交状态。渲染、战斗循环和任何性能敏感代码都保持原生。

## 查一个目录或符号

从仓库根运行，默认搜索 `GameScripts`。可把范围收窄到 `GameScripts/View/Board` 等目录，也可切到 `Editor/RevGame`。工具由项目现有 C# 规范检查器共享 Roslyn 和编译条件，使用 .NET 8，不依赖 Unity 生成工程。

```powershell
./tools/RevGameSearch.ps1 -Query 'RevGame/跳转章回'
./tools/RevGameSearch.ps1 -Query 'campaign.round.ready'
./tools/RevGameSearch.ps1 -Query 'SetVictoryWave' -Scope GameScripts/View/Board
./tools/RevGameSearch.ps1 -Query 'game.resources.validate' -Scope Editor/RevGame
./tools/RevGameSearch.ps1 -Mode folders
./tools/RevGameSearch.ps1 -Mode index > .codex/work/revgame-code-index.ndjson
```

在没有 PowerShell 的环境进入 `tools/RevPolicy/CSharp` 后执行 `dotnet run -- search ../../.. BattleLogic GameScripts 20`。该目录的 `global.json` 选择正确 SDK。`folders` 列出每个含 C# 的实际目录及文件数。`index` 每行输出名称、种类、所属类型、路径、行号，可作为检索库导入。两种查询直接读当前文件，索引不需要入库。

用 `rg --files` 找文件，用 `rg -n` 查调用者、动态拼接注册名或 Prefab/配置引用。静态动作索引包含直接写出的 GM、运行期 action 与编辑器属性注册。进 Play 后以 `rev_discover` 发现的实时注册为准。

## 首包体积、Android 资源压缩与缓存

从 [离线压缩代码地图](offline-android.md#从现象定位源码) 找入口。搜 `ReportOfflineProgress`、`RevOfflineBundles.PrepareAndroidAsync`、`offline_bundle.py`、`offline_delivery.py`、`revab.offline-preview`、`revab.offline-status` 和无参数 GM `资源/离线首包状态`。查云端自动压缩搜 `--offline`，查双清单搜 `sourceFiles`；离线规则测试另查 `offline-rules`。

## 用 GM 跑项目测试

在开发态 Play 按 F10 或三指打开游戏内 GM 面板，搜完整指令名。AI 先查 [GM 指令速查表](gm-quick-reference.md)。首次连接、换实例或未命中时，精确 `rev_discover` 核对当前注册。同一会话已核对的常用命令直接执行，RevMCP 仍校验实际签名。既有指令沿用原名称。补登记的各玩法动作按 `测试/玩法组/原动作 ID` 命名，例如 `测试/远征/campaign.card.legal`。面板按顺序填写参数，AI 按实时签名填写 `arg0` 等字段。可选尾参可省略，中间可选参数用 `~` 跳过，数值用半角格式，开关用 `true` 或 `false`。完整清单见 `Bootstrap/Diagnostics/GameGmCommands.TestActions.cs`。跨帧指令接单后通过 `测试/跨帧状态` 核对 `done`、`success` 与 `result`。需要取消时执行 `测试/取消跨帧`，再等状态完成。

决斗回放用隔离 Play。进入 Play 前用项目 RevCLI 执行 `call game.story.test-arm --set flags=3`。整轮结束后退出 Play，再执行 `call game.story.test-disarm`。

1. 执行 `围棋对战/决斗回放测试准备` 选本轮独立存档，再执行 `围棋对战/本地人机决斗`。新指令均无参数。
2. 在真实结算上点「保存决斗回放」，通过 `围棋对战/决斗回放测试状态` 核对 `count`、`savedFrame`、`savedResult` 和 `savedHash`。
3. 点「决斗对局回放」中的记录，播完再执行同一条状态指令，比较 `frame`、`result` 和 `hash`，核对 `error`。
4. 用结算的返回键或 `围棋对战/返回大厅` 回大厅，等状态显示 `screen=Home`、`transitioning=false`，执行 `围棋对战/决斗回放测试清理`。清理成功后状态显示 `isolated=false`、`count=0`。

## 目录、模块和修改位置

| 目录 | 模块与修改入口 | 改动边界 |
| --- | --- | --- |
| `Automation` | `Input` 真实指针适配，`Flow` 计划解析和运行，`Contracts` 受控测试输入，`Fixtures` 固定靶场/复位，`Balance` 布阵策略，`Diagnostics` 性能与测试资源检查 | 测试夹具走隔离进度和正常规则。玩家功能进入对应服务，GM 只负责接线 |
| `Battle` | `AI/Boss,Enemy,Player,Helper` 状态机和目标规划，`Hand` 手牌模型，走位、攻击区域与纯规则计算 | 模拟顺序、目标并列消解、随机数与状态转换属于玩法契约。特效修改走 View |
| `Board` | `Model` 盘面与版本，`Rules` 占格、棋群气眼、合法落点 | 粒子或棋格跳动修改 View。规则改动核对多格占用、缓存失效和预判与提交一致 |
| `Bootstrap` | `Startup` 服务装配、平台显示预算及过场准备，`Diagnostics` GM、Story、无尽、决斗等运行期注册 | 不在装配中实现伤害或 UI 业务。诊断只在开发/测试包装配，域退出后归还 |
| `Core` | `Configuration` 枚举和常量，`Events` 快照与事件，`Performance` 设备策略，坐标和值类型 | 增删枚举检查导表、序号、协议和历史数据。表现不能自行创作业务事件 |
| `Data` | `Config` 导表快照与校验，`Pieces`/`Buffs` 图鉴和属性规则输入，`Progression` 六章、Boss、奖励目录，`Story`,`Yaya`,`Endless`,`Pvp` 各模块配置 | 表中的内容改 Excel 或现有剧情制作入口。依照生成器更新产物 |
| `Diagnostics` | 独立预览场景和启动诊断，按实际子目录定位 | 常规玩法走生产 Bootstrap 与 Flow，预览不能充当最终验收 |
| `Flow` | `States` 进退场、场景异步交割、剧情和 Boss 演出；`Logic` 玩家入口、节拍和玩法域 | 用角色实际入口和交付状态驱动。不要用设置屏幕或保存标记跳过过场 |
| `Generated` | 导出后的 C# 表类型和生成的图集清单 | 修改 Excel、模板或资源生成入口，再重新导出 |
| `Pieces` | `Model` 局内棋子生命、状态与动作事实，静态定义在 `Data/Pieces` | 贴图与可视对象在 View。修改棋子需覆盖回合继承、受伤、回收和多格 |
| `Pvp` | `Core` 九路围棋规则，`Duel` 原生决斗桥接、帧提交与回放，Agent 与棋谱查询沿实际子目录 | C++ 核心留在 `RevGame_Client/RevGameCore`。帧协议改动核对两端、录像和检查点 |
| `Services` | `Battle` 六章战斗服务；`Endless` 无尽；`Pvp` 九路围棋和决斗、LAN/Fantasy；`Progression` 剧情、局外存档和计分 | 规则和状态只由所属 Service 提交。远征、无尽、决斗使用各自的配置、随机状态与存档 |
| `UI` | `Panels/Battle,Endless,Pvp,Lobby,Story,Shared` 各模式 UI，Panel/Part 接现有加载、域和回池 | UI 图、结构和绑定改 Prefab 或相应编辑器配方。UI 点击沿 Logic/Service；不要把棋盘规则写进画面 |
| `View` | `Board/Cells,Boss,Feedback,Magic,Helper` 格面和棋盘；`Pieces` 棋子角色；`Combat/Effects` 弹道与 Boss FX；`Audio` 音频；`Scene` 章背景与视口；`Resources` 图集/池；`Endless` 无尽表现 | 用业务快照驱动，效果失败不补伤害。帧内不分配实例材质或扫描全场，回池清延迟与绑定 |

`Services/Battle` 的细分按职责选择。`Preparation` 管手牌、落点和换位，`Simulation` 管战斗步进与盘面事实，`AI` 管策略接线，`Progression` 管回合和奖励，`Scoring` 管积分，`Support` 管复用的伤害、反馈与帮手入口，`Diagnostics` 放对应诊断。`View/Board` 的起落遮挡问题从 `BoardCellView.Victory`、`BoardView.BackgroundDepth` 和 `GamePresentation` 读起。Boss FX 先查 `BossSkillFxView`、`BossSkillVisualStyle`、`BossSkill.shader` 与两种几何目录，并确认快照是否被多个模式复用。

更多准确入口、资源选址和跨端路径见 [状态所有者与项目地图](project-map.md)。需要区分规则、编辑工具、导出快照或生成资源时，配合 [项目规范知识库](policy-knowledge.md)。

## 世界和剧情的 Shader 参数

远征世界背景由 `View/Scene/GamePresentation.Chapters.cs` 订阅现有进回合事件。按当前章节资源合同填写 `RevShaderBlock` 后集中提交，退场先清 Renderer 和本地缓冲，再释放 AB 租约。剧情 `View/Scene/StoryBackdrop.cs` 通过 `RevShader.OwnMaterial` 管理 RawImage 的专用材质，关闭先解绑再释放。参数名、默认值和单位跟随现有项目 Shader。 [框架参数规范](../../revolution-framework/references/revshader.md)

## 当前各源码目录

下表列出实际含 C# 的目录，包括只有程序集入口的根目录。对照上表选修改边界，按 `-Mode folders` 核对工作区新增、改名或移动的目录。

| 路径 | 主要内容 |
| --- | --- |
| `.` | 游戏程序集声明与内部可见性 |
| `Automation/Balance` | 平衡测试用的手牌与布阵策略 |
| `Automation/Contracts` | 测试输入、配置与限制 |
| `Automation/Diagnostics` | 自动化检查、性能探针与测试资源观测 |
| `Automation/Fixtures` | 隔离测试的固定对局准备与回收 |
| `Automation/Flow` | 测试接入、计划执行、交付与清理 |
| `Automation/Input` | 测试动作到现有输入接口的适配 |
| `Battle` | 共享战斗上下文与规则基础 |
| `Battle/AI/Boss` | Boss 决策、阶段、招式与攻击几何 |
| `Battle/AI/Enemy` | 敌方单位选取动作、移动和出手 |
| `Battle/AI/Formation` | 布阵候选与站位评价 |
| `Battle/AI/Helper` | 帮手决策和目标筛选 |
| `Battle/AI/Player` | 我方单位战斗决策与移动 |
| `Battle/AI/Shared` | 双方复用的状态和目标计算 |
| `Battle/Hand` | 手牌、牌槽及抽取模型 |
| `Battle/Rules` | 战斗几何和纯规则计算 |
| `Board/Model` | 棋盘、格子和版本状态 |
| `Board/Rules` | 棋群、气眼、占格与合法性 |
| `Bootstrap/Diagnostics` | 远征、剧情、设备与 GM 注册 |
| `Bootstrap/Diagnostics/Endless` | 无尽的测试和观测入口 |
| `Bootstrap/Diagnostics/Pvp` | 围棋、决斗与双端测试入口 |
| `Bootstrap/Diagnostics/Yaya` | 瑶瑶功能的开发态注册 |
| `Bootstrap/Startup` | 原生启动、性能配置、服务与资源装配 |
| `Core` | 跨模块共用定义和肖像分组 |
| `Core/Board` | 格坐标与新手棋盘布局 |
| `Core/Configuration` | 公共枚举和常量 |
| `Core/Events` | 攻击、受伤、Boss、帮手及瑶瑶事件快照 |
| `Core/Flow` | 游戏业务域 |
| `Core/Performance` | 设备分档与版面预算 |
| `Data/Buffs` | Buff 规则与数值定义 |
| `Data/Config` | 表快照、读取与导入校验 |
| `Data/Endless` | 无尽的波次与成长配置 |
| `Data/Pieces` | 棋种图鉴、基础属性与棋类定义 |
| `Data/Progression` | 章节、回合、Boss 和奖励目录 |
| `Data/ProjectOpenSource` | 开源项目介绍配置 |
| `Data/Pvp` | 围棋和决斗对局配置 |
| `Data/Story` | 剧情内容、引用和制作数据 |
| `Data/Yaya` | 瑶瑶反应、记忆与配套材料的数据 |
| `Diagnostics/CharacterPreview` | 棋子和角色预览工具 |
| `Flow/Loading` | 场景资源预热 |
| `Flow/Logic` | 远征、教程与玩家操作入口 |
| `Flow/Logic/Endless` | 无尽的 UI 到业务操作接线 |
| `Flow/Logic/Pvp` | 围棋和决斗的玩家操作接线 |
| `Flow/Logic/Yaya` | 战斗事实到瑶瑶反应的编排 |
| `Flow/States` | 进退场、场景、各玩法、剧情和回放交割 |
| `Flow/States/Boss` | Boss 预览、入场、胜利及开发态演出 |
| `Generated` | 导表与图集清单的生成产物 |
| `Pieces/Model` | 对局棋子的血量、状态与动作 |
| `Pvp` | 围棋和决斗程序集入口 |
| `Pvp/Agent` | 围棋局面分析、战术搜索、可选模型请求 |
| `Pvp/Core` | 九路围棋规则、状态和时钟 |
| `Pvp/Duel` | 原生决斗桥、布阵、预测、帧提交与回放 |
| `Pvp/Protocol` | 对局消息、路由及操作号 |
| `Services/Battle` | 远征战斗服务的状态与主入口 |
| `Services/Battle/AI/Boss` | Boss 具体出招、伤害和阶段接线 |
| `Services/Battle/AI/Enemy` | 敌方调度、寻位与行动接线 |
| `Services/Battle/AI/Formation` | 敌阵或测试布阵的组装与提交 |
| `Services/Battle/AI/Player` | 我方自治行动的运行接线 |
| `Services/Battle/Contracts` | 对游戏、UI 和测试暴露的战斗契约 |
| `Services/Battle/Diagnostics/Balance` | 固定负载的平衡检查 |
| `Services/Battle/Diagnostics/Boss` | Boss 独立能力和流程检查 |
| `Services/Battle/Diagnostics/Combat` | 出手、伤害与交火检查 |
| `Services/Battle/Diagnostics/General` | 通用战斗检查 |
| `Services/Battle/Diagnostics/Helper` | 帮手技能与保护检查 |
| `Services/Battle/Diagnostics/Performance` | 战斗性能与压力观测 |
| `Services/Battle/Diagnostics/Preparation` | 手牌、落子与准备流程检查 |
| `Services/Battle/Diagnostics/Rules` | 棋盘及战斗规则检查 |
| `Services/Battle/Diagnostics/Scoring` | 积分与奖励规则检查 |
| `Services/Battle/Preparation` | 手牌提交、落点、换位与开战许可 |
| `Services/Battle/Progression` | 回合准备、推进、奖励和结束 |
| `Services/Battle/Scoring` | 分数、奖励条件与结算数据 |
| `Services/Battle/Simulation` | 战斗步进、战斗时钟与盘面更新 |
| `Services/Battle/Support` | 伤害、攻击事件、补兵、气眼收益和战斗节拍 |
| `Services/Battle/Support/Helper` | 帮手逻辑、保护与风暴伤害 |
| `Services/Endless` | 无尽波次、成长和运行状态 |
| `Services/Endless/Diagnostics` | 无尽玩法的固定负载和检查 |
| `Services/Endless/Ecs` | 无尽局内实体与系统 |
| `Services/Progression` | 远征进度、故事、成绩与存档 |
| `Services/Pvp` | 围棋和决斗对局、联机与机器人接线 |
| `Services/Pvp/Networking/Fantasy` | Fantasy 联机服务适配 |
| `Services/Pvp/Networking/Lan` | 局域网对局通讯适配 |
| `UI/Effects` | UI 材质坐标与图集绑定 |
| `UI/Items/Cards` | 可复用的手牌项 |
| `UI/Layout` | 大厅、战斗、移动端布局和确认框 |
| `UI/Panels` | 公共面板与跨玩法界面部件 |
| `UI/Panels/Battle/Boss` | Boss 预览、血条和章节首领 UI |
| `UI/Panels/Battle/Hud` | 战斗抬头信息及交互 |
| `UI/Panels/Battle/Preparation` | 远征布阵和准备面板 |
| `UI/Panels/Battle/Results` | 回合与章节结算面板 |
| `UI/Panels/Diagnostics` | 开发态检查面板 |
| `UI/Panels/Endless` | 无尽 HUD、升级和结算 |
| `UI/Panels/Loading` | 加载与过渡面板 |
| `UI/Panels/Lobby` | 大厅入口、设置与选关 |
| `UI/Panels/ProjectOpenSource` | 开源项目介绍页 |
| `UI/Panels/Pvp` | 围棋与决斗大厅、房间和基础界面 |
| `UI/Panels/Pvp/DuelHud` | 决斗 HUD、比分和操作显示 |
| `UI/Panels/Pvp/DuelPreparation` | 决斗选牌与布阵 |
| `UI/Panels/Story` | 剧情展示与推进 UI |
| `UI/Panels/YayaMemories` | 瑶瑶回忆面板 |
| `View/Audio` | 大厅、战斗、技能的音频表现 |
| `View/Audio/Diagnostics` | 音频播放和素材检查 |
| `View/Board` | 棋盘建格、相机、背景遮挡与画面交接 |
| `View/Board/Boss` | Boss 美术显示与棋盘演出 |
| `View/Board/Cells` | 格面、反馈、跳跃与对象回池 |
| `View/Board/Feedback` | 棋盘战斗节拍与区域提示 |
| `View/Board/Helper` | 帮手相关棋盘表现 |
| `View/Board/Magic` | 魔法在棋盘上的表现 |
| `View/Combat` | 战斗事件到镜头、特效与可视对象的协调 |
| `View/Combat/Diagnostics` | 真实射击和命中特效检查 |
| `View/Combat/Effects` | 弹道、攻击范围、投影与分数光效 |
| `View/Combat/Effects/Boss` | Boss 预警、命中、形态和格片预算 |
| `View/Combat/Feedback` | 战斗反馈的可读性约束与缓冲 |
| `View/Combat/Helper` | 帮手攻击、治愈、风暴与本体表现 |
| `View/Combat/Notices` | 战斗事件的画面通知 |
| `View/Combat/Yaya` | 瑶瑶战斗反应的界面桥与表现 |
| `View/Endless` | 无尽战斗、单位和投射物绘制 |
| `View/Endless/Diagnostics` | 无尽表现检查 |
| `View/Pieces` | 棋子外观、动作和血量显示 |
| `View/Pieces/Boss` | Boss 精灵帧和动作切换 |
| `View/Pvp` | 围棋与决斗的棋盘与动作展示 |
| `View/Resources` | 运行时图集、对象池和资源租约 |
| `View/Scene` | 章节原画、场景背景与可视边界 |
| `View/Text` | 字体和文字表现工具 |
