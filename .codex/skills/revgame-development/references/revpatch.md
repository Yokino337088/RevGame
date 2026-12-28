# RevGame 逻辑热更新边界

**代码经常改，运行时很少调用，且已经登记，才考虑 RevPatch。性能敏感代码绝对禁止热更新。** 先查根 AGENTS、[框架开发技能](../../revolution-revpatch/SKILL.md) 与 [项目允许清单](../../../../tools/RevPolicy/revpatch_allowlist.json)。普通 C#、纯数值配置、资源 AB 各走自己的交付路径。

## 游戏资源也参与联合版本

**PC 和 Android 的版本检查只由玩家手动发起。** 初始化不连 GitHub、不自动查版本、不强制更新。先加载本机可用版，进入可操作大厅才确认普通试运行。设置中的检查、看明细和确认下载分开，普通更新重启生效。Lite 可选玩法仍在需要时单独准备，不能借玩法下载悄悄切换版本。 先核对 [完整资源目录与加载顺序](../../revolution-revpatch/references/catalog-v2.md)。手动检查入口是 `GameUpdates`，普通联网只读 `{平台}/updates/v2/{preview|release}/latest.json`，局域网沿用独立开发预览入口。

## 每次开工先回答的问题

先从玩家动作追到真实调用者，查最坏触发次数、循环、异步重入和复用入口。用一句话记下“调用位置、一次操作的最多调用数、谁拥有状态、能否热更、失败怎么退回”。同名方法换了调用点也要重判。代码写在 UI 或 Services 文件夹都不能单凭目录判定。**没有证据、没有登记、含副作用、只因临时预览方便，全部保持原生。**

1. 涉及逐帧更新、固定步、按实体或棋子遍历、战斗过程、连击、命中、掉血、经验、计分、刷怪、寻路、技能、AI、网络包、帧同步、重放、密集 UI、进度刷新、布局、网格生成、动画采样、粒子、渲染提交、内存池、缓存或资源加载时，使用原生实现。不能让这些路径间接调用允许的包装函数。不能依据预编译模板、零分配或某次压测快来建立例外。
2. 网络权限、支付、安全、存档格式、奖励写入、协议、随机状态和不可逆提交始终由宿主控制。已开放的奖励筛选不允许越过解锁条件。需要改固定数字时优先维护原来的 Excel 或配置表，不将其转成一段程序。
3. 低频、无状态、常调整且同时命中下表与机器清单时，才在一个真实入口使用生成桥。**不能为通过检查自行改名单。** 扩展范围需要业务理由、最坏频次、回退、同输入验证、宿主评审和明确授权。新增或改变调用点与签名都要新基础包。

## 当前只有五个业务决策

| 稳定 ID | 允许调用者 | 触发次数与不可越过的边界 |
|---|---|---|
| `Menu.Recommend` | `LevelSelectPanel.RenderChapters` | 选章页重绘时最多每张候选卡一次，目前六张。宿主先筛可用、未通关且还未推荐的章节，最多一个标记。锁定条件与点击始终原生。 |
| `Campaign.Outnumbered` | `BattleService.BuildRewards` | 章末生成候选前算一次。只返回是否取人数劣势权重，实际权重、随机、去重、领取、写档均由宿主管理。 |
| `Campaign.OfferEyeStone` | `BattleService.BuildRewards` | 章末最多一次。眼位石已经解锁才允许筛选，不能多发一项奖励。宿主负责补足候选。 |
| `Endless.OpeningOrder` | `EndlessService.OpeningHand` | 选阵预览与新局开始时每次生成一手各调用一次。只返回 0 到 5 的排列号，非法值沿用 0。宿主确定三张牌，续局读存档，不许按帧或战斗补牌时重算。 |
| `Story.ChapterIntro` | `GameFlow.ShouldPlayCampaignChapterStory` | 章前请求最多一次。原生测试包、教学、回合、进度和重播偏好检查通过后才能收窄展示条件，不能控制实际播放和存档。 |

唯一声明文件是 `RevGame_Client/UnityProject/RevGame.Unity/Assets/GameScripts/Core/Patches/GameRules.cs`。只改已审方法体，使用受支持的纯计算。不要手改 `Core/GameRulesPatch.g.cs`、临时 AOT 模板、编译器镜像、发布清单或两个框架快照。框架源在同级 RevolutionFramework 仓库。修改后先推送源提交，本体由 `tools/sync-framework.ps1` 增量同步，扩展和工具按已发布 SHA 执行 `py -3.13 -B tools/sync-revpatch.py --source <完整提交号>` 核对计划后加 `--apply`。

## 改完怎样检查

在仓库根运行下列命令，规则工具不构建 Player。命令使用本机的 Python 3.13、.NET 8 SDK。

```powershell
py -3.13 -B tools/RevPolicy/check.py --revpatch-only
$out = Join-Path $env:TEMP ("RevPatch-" + [guid]::NewGuid().ToString("N"))
py -3.13 -B tools/UnityCI/revpatch.py build --out "$out"
py -3.13 -B tools/RevPolicy/check.py
py -3.13 -B tools/RevPolicy/check.py --staged
```

- 检查真实基线、声明和调用者是否一致。REV250 表示不满足低频范围，优先删除违规入口或恢复原生实现。不能通过其他方法转发、反射、别名、手工注册、拷贝生成桥或移入其他程序集绕过。语法检查不能证明上游调用频次，人工追踪始终需要。
- 在原 Unity 工程用 RevCLI `--mode live` 完成刷新、编译、等待、回执和 Console。可用 `call patch.build` 对照桥；这是编译入口，最终以 RevPolicy 和签发工具检查为准。业务自动化默认 GitHub Actions。只有用户明确要求才运行本地回归或指定游戏出包。
- 发布按 [云端入口](github-actions.md)。PC 和 Android 的 preview/release 使用不同签名内容，正式检查只认受信清单。代码与资源共同激活。WebGL 仍用 Pages。宿主、接口、原生代码或资源访问范围不兼容时须新客户端。已登记的核心资源可按内容增量更新。原有 18 条实验规则已废弃，禁止用它们的安装基线。
- 操作入口为大厅设置 → 资源与更新 → 版本更新。检查后显示本机缺失量，下载就绪再重启。开发命令见 [GM 速查](gm-quick-reference.md)。`热更新/快速预览` 只在已配独立公钥的原生测试包生效，未确认退出会回退。开发预览不获得放开范围的权限。
