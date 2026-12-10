---
name: revolution-gal
description: 制作、编辑、验收 Revolution.Gal 视觉小说、剧情节点图、分支、表情背景、自定义 Gal UI 和宿主接入。通过 RevCLI 或现有工作台制作并验证。原有 StoryBook 和普通游戏过场沿项目入口。
---

# Revolution.Gal

**本地自动化断言和回归按本轮明确委托执行。** 默认由 GitHub Actions 执行已配置的测试。本技能中的本地测试步骤用于用户委托的范围。 [框架最高开发规范](../revolution-framework/SKILL.md#最高开发规范)

场景编辑、宿主接入和剧情回归可分别用编辑器、框架和业务自动化技能。参见 [技能联动表](../revolution-workflow/SKILL.md)。

宿主接入与回归先参考 [RevGame 的故事、Gal 和素材实践](../revolution-framework/references/revgame-content.md#剧情与教学)。对照项目实际场景入口、宿主动线、资产与会话所有者。以目标故事节点、分支、保存策略和素材路径适配。

1. 定位目标 Unity 工程、项目规则、已安装的 Revolution 核心和 Gal 扩展。读取目标工程的 RevAB 资源根及实际版本。RevGame 使用工程相邻的 RevCLI 和 RevMCP，项目本身的剧情由其业务入口管理。
2. 对在线编辑器显式指定 `--project <Unity 工程> --mode live`。先发现 `commands --live --query gal.` 或 RevMCP 的 `rev_discover(target="editor", query="gal.")`。用实际注册动作区分客户端过旧、Gal 未安装、编译失败和编辑器处于 Play。
3. 按请求选择参考。需要改生成器、公开契约或框架实现时，回到 Revolution 源仓库，使用该项目的编译和发布流程。

编写或修改宿主、面板、制作工具或运行时代码时，按 [新手注释规范](../revolution-framework/references/code-style.md#3-面向新手的中文注释是交付门禁) 逐项注释并在交付前核对 diff。讲清会话、舞台资源或回调由谁持有，以及取消和关闭时的清理。

| 要做的事 | 先读 |
| --- | --- |
| 把口述要求落实为节点改动，编写 CLI 批处理或读工具回执 | [自然语言与 RevCLI](references/revcli.md) |
| 第一次创建剧情或为分支保留可复跑的断言 | [快速开始和路线测试](references/quickstart-and-tests.md) |
| 写新故事或调整图、分支、变量、台词、稳定 ID 和兼容修订 | [剧情数据与控制流](references/story-model.md) |
| 只制作剧情配置、离屏试读、接入自有 UI 或游戏内叙事系统 | [自定义宿主接入](references/custom-host.md) |
| 将 Gal 接入游戏、独立会话、RevUI、宿主信号、存档、热更新 | [宿主与 Revolution 核心](references/integration.md) |
| 生成和定制面板，配置主题、字体、图集、媒体、AB | [UI 与资源](references/ui-resources.md) |
| 章节、小节切背景，或用自然语言修改控件尺寸和位置 | [章节方案与面板设计](references/stages-and-layout.md) |
| 验证编辑写回、真实 Play、资源冷启动，定位失败 | [验收与排错](references/verification.md) |

## 自然语言编辑

用户指明剧情时，先定位对应 `RevGalStory` 资产路径，用 `gal node.find` 通过关键词或精确 ID 读取节点和入边。标题可重复。以实际关系辨认所指节点，例如“开场后一句”要读取开场的 `Next`。当查询和上下文仍不足以区分多个候选时，列出候选和差异，让用户选定。

把用户要改的字段写入局部 JSON。单节点用 `node.add/update/remove`，插入对白并改线、调整多条出口等相互依赖改动用一次 `node.patch`。同一份文档可先 `--check-only`，再以查询得到的 `--expected-hash` 保存。摘要不同就重新查询并按当前资产重算目标。保存后按 ID 读回，结构改动从受影响入口试读。

- 剧情 ID、节点 ID、选项 ID、变量 ID 和收藏 ID 可能被档案、宿主代码或翻译使用。普通文案改动保留这些 ID 和其他字段。删除节点先看入边并确定用户想要的后续走向。
- 通过工作台或 Gal 导入、节点编辑动作写 SO。Unity 的未保存编辑由资产所有者处理，查询回执的 `dirty` 可辅助定位。
- 制作验收使用目标项目的真实加载模式。用户委托本地回归时，用 `story.simulate` 验证图与会话。面板、输入、资源和真实宿主信号通过 Editor Play 或任务要求的目标 Player 验证。

用户只做剧情或沿用自己的面板时，走工作台 **接入检查** 或 `gal story.contract`，并按需用 `story.export` 交付数据。自定义播放用 `RevGalPlayback` 建会话，界面负责显示、输入和关闭。只有宿主选用默认界面时才进入 `gal ui.create` 和 `RevGal.OpenAsync`。剧情背景可按节点设置 `Stage.BackgroundMaterial`，由材质资产携带 Shader 与参数。
