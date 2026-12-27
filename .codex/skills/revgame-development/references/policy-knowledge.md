# RevGame 项目规范知识库

仓库根 `AGENTS.md` 定每次任务的必做门禁。本页按工作场景汇总现有正式规则和工具，先按要改的东西找所属模块。

| 场景 | 必查资料 | 工作边界 |
| --- | --- | --- |
| 定位代码和分包 | [代码搜索](code-knowledge.md)、[项目地图](project-map.md) | 先看状态写入与消费者，再选源码、导表、制作配方或资源路径。索引中的静态注册与现场注册分别核对 |
| C#、Prefab 和编辑器工具 | [代码与中文注释](code-and-comments.md)、[编辑器代码](editor-code.md)、[实现与交付](implementation-workflow.md) | 项目运行时放 `Assets/GameScripts`，业务编辑器放 `Assets/Editor`。按接口和生命周期结构逐项注释，质量门禁用 RevPolicy |
| 场景、存档、面板 | [项目契约](project-contracts.md)、[自动交付](automatic-delivery.md)、[框架自动交付](../../revolution-framework/references/automatic-delivery.md) | Flow 管过场和域，Service 管玩家状态。核对异步接单、实际提交、失败恢复和 Panel/Part 归属 |
| 图片、图集、字体、AB | [Unity 与资源迭代](unity-and-assets.md)、[章节与材质](../../revolution-ta/references/revgame-integration.md) | AssetDatabase 先查已有 GUID、用途与逻辑地址。同内容一个资产，一个目标一个 AB。Sprite Atlas V2 唯一归属，跨包走真实依赖。导表或字体走现有源与生成器 |
| 设置页画质和特效 | [画面偏好](../../revolution-visual-settings/SKILL.md) | Choice 保存偏好，Effective 分配表现，GameFramePacing 独立持有同步与最高可用帧率请求 |
| Shader 和移动性能 | [TA 技能](../../revolution-ta/SKILL.md)、[性能技能](../../revolution-performance/SKILL.md) | Shader 放 `Assets/GameShader`，材质放 `Assets/GameRes/Material/<模块>`。对照 CPU、GPU、分配和资源寿命，固定负载核对画面、规则与指标 |
| APK 体积、Android 完整离线压缩 | [项目入口与排错](offline-android.md)、[框架技能](../../revolution-offline-bundle/SKILL.md) | Android Player 自动传入 `--offline`。保护原包和首屏依赖，核对还原内容、交付清单、APK 与本地缓存，回退必须披露 |
| Windows、安卓和 WebGL | [安卓实包](android-build-and-mobile-ui.md)、[WebGL 验收](webgl-delivery.md)、[GameCI](gameci-build-delivery.md) | Unity 编译、平台 AB、实际包身份分开核对。只打用户选定的测试包/正式包和目标平台，保持构建、校验、发布同目标 |
| 编译、Play 及异常 | [验收与证据](project-acceptance.md)、[故障处理](incident-playbook.md)、[缺陷闭环](../../revolution-ai-automation/references/defect-closure.md) | RevCLI 负责编辑态动作、编译、进出 Play。Play 里的业务测试走 RevMCP。稳定状态、错误和清理都从实际回执判定 |
| 代码、插件和规范交付 | [项目 Skill](../SKILL.md)、[项目资产门禁](../../../rev-policy.json)、[Git 钩子](../../../../.githooks/pre-commit) | 粗粒度原则进 AGENTS，深入资料由 Skill 路由。自动化通道由 RevGame 插件的 Codex 钩子提示和检查。已暂存的资源与代码由 RevPolicy 和 CI 检查 |

## RevPatch 与原生代码

改脚本先确认[仅五个允许的业务判断](revpatch.md)，按稳定编号、签名、文件、类型、方法及触发频次逐项核对。性能敏感路径绝不允许，不能用微基准放宽。REV250 在规则编译、常规门禁及签发链路检查声明和调用方。对上游重入、回调和间接转发仍须人工确认。

## 优先从正式入口改动的内容

- `Assets/Revolution` 是导出快照。框架逻辑回 Revolution 源码，项目资源映射用现有生成器刷新。
- `GameScripts/Generated`、导表数据、`ResMap`、Sprite Atlas 配置和字库有维护入口。读回实际输出和平台包，再审查手写与生成 diff。
- Prefab、场景和绑定经 RevCLI 操作已在线的工程。移动资产同时保留原 `.meta` 和 GUID。先找可以复用的 UI 部件和正式地址。
- `StreamingAssets` 的平台清单和文件摘要由原生 AB 构建链产生。保持清单和同批包的实际字节一致，发布前检查 Shader 变体、隐式依赖和真包冷启动。
- 公共协议、存档、原生决斗 ABI 与确定性帧规则各有现有入口。涉及兼容时使用目标版本的协议、回放和连接证据。

## 测试通道

自动化断言与回归默认由 GitHub Actions 执行。只有用户本轮明确要求时，才使用以下通道执行本地测试。日常编辑、编译、静态检查和资源校验仍按各自入口办理。 [项目最高交付规范](../../../../AGENTS.md#最高交付规范)

1. 用 RevCLI `--mode live` 做场景、对象、资源、导表、Shader、编译、构建和 Play 开关。读取真实登记和回执，联接只用于启动和构建。
2. 用项目 RevMCP `rev_discover` 找当前 Edit/Play 可用的接口。Play 业务用真实 `rev_call` 或带断言与 `finally` 的 `rev_run`。测试记录实际状态、错误和清理。
3. 禁止 AI 自写 Python 脚本驱动 Play 或自行拼运行时 HTTP、Hub 工单。现有 RevCLI、RevMCP、字体和 RevPolicy 的入口按各自职责执行。编辑态规范检查和 .NET 离线规则回归各有本身的门禁。
4. RevGame 插件在会话启动和恢复时补充规则，每次提交请求时按需求给出相关技能入口。编辑器和 Play 继续使用项目指定通道，同步工具钩子检查可识别的渠道用法。插件钩子须按 Codex 客户端流程审核信任。 [技能联动表](../../revolution-workflow/SKILL.md) · [Codex 钩子规范](https://learn.chatgpt.com/docs/hooks)
