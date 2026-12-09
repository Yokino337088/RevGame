# RevGame 的 Codex 插件与规范检查

根 `AGENTS.md` 是本项目约定。项目技能在 `.codex/skills/revgame-development`，通用技能从 Revolution 源仓库的 `Skills` 同步。原始证据留在忽略目录 `.codex/work`，测试报告按项目约定保留 HTML 和必要的截图或 GIF。

## 安装

在 Codex 桌面端打开并信任 RevGame 仓库根目录。插件目录的 **RevGame** 来源会列出 **Revolution** 和 **RevGame**，项目配置默认启用这两个插件。首次打开时，若插件仍显示为未安装，可在该来源安装，或按[换机部署文档](../RevGame_Client/文档/规范/RevGame换机部署与合并检查.md)执行 CLI 安装。本机从源码开发插件时可使用 Revolution 仓库的 **Revolution** 来源。安装后打开新会话，在 Codex 的 **Review hooks** 中审核会话钩子。更新钩子后按 Codex 提示重新审核。

插件的 Unity MCP 需要 PATH 上的 Python 3.10+，例如 Windows 上通过 `python --version` 确认。先用 `rev_bind` 绑定 `RevGame_Client/UnityProject/RevGame.Unity` 的绝对路径，再用 `rev_discover` 查询实时注册。已有同工程的常驻 RevMCP 可直接复用。做场景、Prefab、导表或构建时使用项目 RevCLI。只有实际调用并核对断言与清理，才能记录业务通过。

说清要做的事即可开始。例如“修 Boss 特效，在安卓真机上跑一遍并写 Wiki”，会按需联动技术美术、真机接线、业务验证和 Wiki。需要采指标时再用性能技能。点名技能、排除扩展和限制动作以本轮请求为准。 [技能联动表](skills/revolution-workflow/SKILL.md)

RevGame 会话由项目插件统一补充本轮的技能候选，优先链接项目内 `.codex/skills`。编辑器操作用 RevCLI，Play 业务验证用 RevMCP。保留根 `AGENTS.md` 的编译、资源和交付门禁。 [项目验收细则](skills/revgame-development/references/project-acceptance.md)

开发功能从设计验收开始。可执行需求交付测试接口和调用这些接口的 GM 指令，并给出完整命令名、参数、前置条件和执行示例。用户在 GM 面板执行，AI 通过 RevMCP 调用同名指令。 [框架 Skill 最高开发规范](skills/revolution-framework/SKILL.md#最高开发规范)

资源改动先在原工程打本机目标平台的 AB。构建前记录暂存资源指纹，同一目标依次执行 `ab build-incremental`、`ab check-map` 和 `ab publish-incremental`。默认只验该平台的包，通过即可随同版源码推送。GitHub Actions 补建并自动校验其他缺版平台。 [AB 构建与验包命令](skills/revgame-development/references/gameci-build-delivery.md#gameres-推送后自动补齐三端-ab)

RevCLI 默认返回摘要。长结果的 `detailsPath` 指向完整 JSON，可用全局 `--output <文件>` 指定证据路径，或用 `--full` 查看完整终端输出。RevMCP 从 `structuredContent` 取回执，详细证据在 `reportPath`。需要完整回执时传 `full: true`。验收计划的断言、跨步骤引用和清理使用完整数据。

游戏功能验收、找 Bug 与修复交给现有 Coding Agent。例如“验证远征过场的首进、连点、返回和重入，找到缺陷后定位源码、修复并复测”。项目技能按需求列用例，保留失败时的预期、实测和 `code_refs`，在任务授权内修复并复跑原用例及受影响的回归。原始记录放 `.codex/work/`。 [项目验收与交付](skills/revgame-development/references/validation-and-delivery.md)

## 检查

从仓库根运行以下命令。检查器依赖 Python 3.10+、Git。涉及手写 C# 变更时还需要 .NET 8 SDK。

```powershell
python tools/RevPolicy/check.py
python tools/RevPolicy/check.py --staged
python tools/RevPolicy/check.py --base origin/main
```

默认检查工作区，含新建文件。`--staged` 读取 Git 索引。`--base` 比较与指定提交的共同祖先至当前 HEAD。退出码 0 通过，1 发现违规，2 检查无法完成。

GitHub Actions 使用 `--format github` 生成原生注解。PR 的 **Checks → revgame-policy** 可查看违规文件与修复提示，落在 PR 差异内的代码行也会在 **Files changed** 中标记。插件市场清单的 JSON 语法错误也会标出文件、行和列。代码诊断使用提交中从 1 起算的行和列，GUID 问题尽量标到 `.meta` 的 `guid:` 行，目录和缺失文件问题按资产路径显示。重复 GUID 会标在变更的 `.meta` 上，并列出冲突路径。全部诊断同时保留在作业日志中。

启用随仓库分发的 Git hook 前，用 `git config --get core.hooksPath` 查看已有设置。没有现有 hook 时可运行 `git config --local core.hooksPath .githooks`，否则在现有 pre-commit 中接入同一条 `--staged` 命令。GitHub Actions 的 `revgame-policy` 检查推送和 PR。要让失败的检查阻止合并，由仓库管理员将其设为 `main` 的必需状态检查。

| 规则 | 检查范围 |
|---|---|
| REV100–103 | 资源目录，文件和目录的 `.meta` 配对，原 GUID，新增或修改的 GUID 是否重复 |
| REV110 | 变更框架快照时是否同步有效的上游包提交锚点 |
| REV200 | 手写业务和项目 Editor 代码的 `if`、`else if`、`else` 格式 |
| REV201–206 | 业务异步 API、已登记框架内部类型、直接加载资源、初始化入口、切场景和面板销毁自身 |

规范检查只报本次涉及的资产和新增代码诊断。Unity 继续负责 `GameResourceUsage.Validate`、实际引用、图集与 AB，业务验收继续核对 Play 中的状态。注释的解释质量、FSM/Scope 归属、参数是否应入表等需要结合代码审查。

## 同步来源

通用技能基线来自 Revolution 的 `skill` 发布提交 `0ac0d40`。框架的多画幅 UI 约定同步自 `skill` 发布提交 `a5717c1`。`revolution-wiki` 的逐小节截图/GIF 规范同步自 Revolution `5bc0cdd`，对应 `skill` 发布 `9d979e8`。技能联动来自 Revolution `e1279a7`。需求设计、测试接口和 GM 指令交付规范来自 Revolution `128fc08`。游戏验收截图交付规范来自 Revolution `7f86772`，对应 `skill` 发布 `ce3acf4`。验收后推送、用户手动出包和平台 AB 交付规范同步自 Revolution `ab648d6`。角色展示与技术美术自动验收来自 Revolution `1b9ee34`。RevGame 专用技能由本仓库维护。

项目市场在 `.agents/plugins/marketplace.json` 跟踪 Revolution 的 `codex-plugin` 发布分支。通过 Codex 更新插件时会取该分支最新发布。已安装的两个插件可用 `codex plugin add revolution@revgame-project` 与 `codex plugin add revgame@revgame-project` 刷新，再用 `codex plugin list --marketplace revgame-project` 核对版本。新会话加载更新后的技能。 [Revolution 插件发布](https://github.com/Yokino337088/Revolution/tree/codex-plugin/Plugin/revolution) · [RevGame 插件发布](https://github.com/Yokino337088/Revolution/tree/codex-plugin/Plugin/revgame)

密集战斗渲染专题同步自 Revolution `7e63cb0`，从插件 `0.9.59` 起随包分发，项目内技能入口保留 RevGame 的 Play 验收渠道。 [局部顶点上传与画面验收](skills/revolution-performance/references/incremental-rendering.md)

Jobs 与 Burst 性能专题同步自 Revolution `57bc775` 与独立 `skill` 发布 `f6a5d51`，从 Revolution 插件 `0.9.57` 起随包分发。 [项目性能专题](skills/revolution-performance/references/jobs-and-burst.md)

Wiki 最高宪法和写作样板同步自 Revolution `73146bd`、独立 `skill` 发布 `817945f`。新手教程和技术实践复盘默认按讲解顺序、核心代码逐行注释、有效正文和可复用方法论验收。 [项目 Wiki 最高宪法](skills/revolution-wiki/SKILL.md#最高宪法)

`tools/RevPolicy` 是 Revolution 插件检查器的源码副本。`tools/RevPolicy/SOURCE.txt` 记录来源提交。更新时从同一个 Revolution 提交同步检查器及框架技能，保留项目自己的 `.codex/rev-policy.json`。
