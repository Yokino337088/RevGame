# GitHub Actions 的回归与交付

自动化断言和回归通过项目 GitHub Actions 默认执行。推荐用版本化的测试入口接上 push/PR 工作流，保留失败退出码与同一 SHA 的日志。只有用户本轮明确要求时，才本地执行所委托的测试，次数未指定时执行一轮。没有 CI 覆盖的用例如实注明。 [框架最高开发规范](../SKILL.md#最高开发规范)

发布、分支或运行状态需要当下的远端证据。定位实现和检查规则时先在目标项目的 `.github/workflows` 找当前入口。核对触发事件、路径过滤、目标 SHA、runner、SDK、任务依赖和失败条件。对照同一个 SHA 的步骤日志和发布回执。已委托本地复现时，将其实测和 CI 日志对照。`success`、`failure`、`skipped` 与 `cancelled` 各有含义。保留原始非零退出码，恢复后再取目标版本的新结果。 [Actions 表达式](https://docs.github.com/en/actions/reference/workflows-and-actions/expressions#status-check-functions)

## Android 可选离线出包

用 [Android 完整离线压缩](../../revolution-offline-bundle/SKILL.md) 区分入库 AB、交付副本和本地缓存。参考 RevGame 的 `offline_android`，普通包不改验收，启用时验源文件、还原内容和最终 APK，异常收尾归还原件。只有候选准备阶段的可回退异常且原件复验通过时才退回普通包，实际成品损坏不得放行。

## 设计可调配置的规则回归

1. 用项目真实程序集或链接的生产源码运行规则，宿主只提供测试环境缺失的 API。框架公共接口变更时搜索离线项目、兼容夹具和插件导出，核对编译符号、声明与行为。适配日志时保留源类型、严重级别、退出行为，不为测试另写战斗算法。
2. 把配置加载与业务断言接起来。期望从独立的策划输入、规格公式、预期事件或未缓存参考入口得出。读取同一输入之后，比较真实输出、提交和顺序。期望不要直接取自正在测试的结果。一项有意改过的参数由真实配置和明确规则决定。
3. 固定可复现的局面、种子、时间步和初始状态。按真实事件判断阶段，按显式配置推导有截止的等待。把章号、技能、序号、当前阶段、实际模型时间、期望和实测写进失败信息。帧率和机器时钟不做规则正确性的替身。
4. 核对正例、拒绝、空集与清理。配置调整后用另一套合法输入复跑，并选能证明检测力的反例。在 CI 保留默认全量，单项入口用于已委托的定向诊断。退出测试时归还事件、状态机与数据作用域。
5. 当实现有缓存等优化，按相同输入对照参考实现的业务结果和稳定顺序。耗时、分配、硬件及基准单独测。保留用于发现真正语义错误的断言。

RevGame 实例中，技能归属和冷却倍率来自真实导表，状态机必须按本章顺序预警、蓄力并按段结算，合法调参不要求固定旧截图或固定循环步数。它的离线测试在无 Unity 的 .NET 宿主里直接链接框架状态机与业务代码。状态机统一日志后，已有 Unity 桥的程序集能找到 `RevLogLevel`，旧的离线项目则要补齐同一个类型与方法。修复后的控制台继续把错误转为失败。在 Play 检查镜头、输入、池化显示与实际产物时使用 RevMCP 及项目已有接口。 [RevGame 离线回归与工作流](https://github.com/Yokino337088/RevGame/blob/main/.codex/skills/revgame-development/references/github-actions.md) · [日志接口失配案例](https://github.com/Yokino337088/RevGame/commit/047381a0bcbbd1718f70df1c51d5630aa45a92e2)

## 组织检查、构建和可验证的产物

| 阶段 | 谁做什么 | 应核对的证据 |
| --- | --- | --- |
| 规范和编译 | 普通推送和 PR 执行代码/资产检查、离线构建与断言。Unity 脚本导入使用项目指定版本，如适用留 PR 基线 | 完整 SHA、测试项目、实际 SDK、首个失败步骤。离线入口和 Unity 导入结论分别取证 |
| 多项独立回归 | checkout 和 SDK 成功后，尽量让互不依赖的回归都给出结果。RevGame 保留 `offline-rules` job 名，显式分出远征编译和执行，前一组失败时围棋仍可验证 | 每一步的状态和退出码。独立步骤失败后整体仍失败。使用 `!cancelled()` 配合明确的环境前置 |
| 平台或兼容矩阵 | 构建原生库、导入框架包或生成 AB。固定同源 SHA 和各自版本、平台、ABI、映射、可复用工作流来源 | 矩阵真实完成、各平台清单、依赖和内容哈希。从生产实际入口验打包产物 |
| 汇合与回写 | 机器人将匹配的资源/原生库合并回目标分支。实际发布仓库安排是否由同步通知重新触发同版本常规检查 | 来源 SHA、实际回写 SHA、通知负载与消费者的提交校验。缓存和旧的成功日志仅供诊断 |
| 出包与发布 | 可复用工作流统一参数、构建和验包，具体平台或总入口负责授权、编排、上传。正式包读取该提交已有的有效门禁 | 提交、目标、包型、资源版本、Build ID、哈希、下载附件与必要的真实首屏。依目标项目的发布权限执行 |

借用 RevGame 的布局时，迁移职责、失败传播和取证办法。具体测试命令、要求的 job 名、触发分支、AB 归属、手动出包权限和允许的服务端发布入口沿用目标项目。不同项目可选独立 Job 或显式步骤前置，改公共 job 名称前查分支保护和发布门禁的消费者。 [可复用工作流](https://docs.github.com/en/actions/how-tos/reuse-automations/reuse-workflows) · [RevGame 实际 CI 入口](https://github.com/Yokino337088/RevGame/tree/main/.github/workflows)

## 技能与插件的发布

修改 Revolution 源 `Skills/` 和需要更新的插件路由，运行 `python Plugin/package_plugins.py` 导出，随后用 `--check` 核对导出副本。宿主入口的 `python -m unittest discover -s Plugin/tests` 由插件 CI 执行。RevGame 插件的项目技能入口在 `Plugin/revgame/skills/revgame-workflow`，完整项目规范由 RevGame 仓库维护。按原有语义版本递增发生变化的清单，验证导出，控制台合约回归交给已配置的 CI。

推送后从 `sync-codex-plugin-branch.yml` 确认实际发布提交与来源 SHA。若目标项目 marketplace 固定 SHA，核对其固定版本包含本次插件和上次需要的变更，再更新目标项目的 pin。验证框架插件、项目插件的安装路径、版本及技能引用从发布分支均可解析。编辑本地源、插件发布、目标项目 pin 三件事各有可验证的提交。 [插件导出与发布](https://github.com/Yokino337088/Revolution/blob/main/Plugin/README.md) · [插件分支同步](https://github.com/Yokino337088/Revolution/blob/main/.github/workflows/sync-codex-plugin-branch.yml)
